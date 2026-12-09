using System;

namespace RoomAcoustics.Core
{
    /// <summary>
    /// Simplified STI (IEC 60268-16 method, male speech weighting) from reverberation time,
    /// source-receiver distance and optional signal-to-noise ratio. No auditory masking, no
    /// level-dependent term. Intended for screening, not for verification measurements.
    /// </summary>
    public static class Sti
    {
        static readonly double[] Fm = { 0.63, 0.8, 1.0, 1.25, 1.6, 2.0, 2.5, 3.15, 4.0, 5.0, 6.3, 8.0, 10.0, 12.5 };
        static readonly double[] Alpha = { 0.085, 0.127, 0.230, 0.233, 0.309, 0.224, 0.173 };
        static readonly double[] Beta = { 0.085, 0.078, 0.065, 0.011, 0.047, 0.095 };

        /// <param name="T">Reverberation time per octave 125..8k (7 values), s</param>
        /// <param name="A">Total equivalent absorption area per octave 125..8k (7 values), m2 (includes air)</param>
        /// <param name="distance">Source to receiver distance, m</param>
        /// <param name="Q">Source directivity factor</param>
        /// <param name="snrDb">Optional SNR per octave (7 values) or null</param>
        public static double Compute(double[] T, double[] A, double distance, double Q, double[] snrDb)
        {
            double[] mti = new double[7];
            for (int k = 0; k < 7; k++)
            {
                double direct = Q / (4.0 * Math.PI * distance * distance);
                double reverb = A[k] > 0 ? 4.0 / A[k] : 1e9;
                double dr = direct / reverb;
                double sum = 0;
                for (int j = 0; j < Fm.Length; j++)
                {
                    double mRev = 1.0 / Math.Sqrt(1.0 + Math.Pow(2.0 * Math.PI * Fm[j] * T[k] / 13.8, 2));
                    double m = (dr + mRev) / (dr + 1.0);
                    if (snrDb != null) m *= 1.0 / (1.0 + Math.Pow(10.0, -snrDb[k] / 10.0));
                    m = Math.Min(m, 0.99999);
                    double snr = 10.0 * Math.Log10(m / (1.0 - m));
                    snr = Math.Max(-15.0, Math.Min(15.0, snr));
                    sum += (snr + 15.0) / 30.0;
                }
                mti[k] = sum / Fm.Length;
            }
            return Combine(mti);
        }

        static double Combine(double[] mti)
        {
            double sti = 0;
            for (int k = 0; k < 7; k++) sti += Alpha[k] * mti[k];
            for (int k = 0; k < 6; k++) sti -= Beta[k] * Math.Sqrt(mti[k] * mti[k + 1]);
            return Math.Max(0.0, Math.Min(1.0, sti));
        }

        /// <summary>
        /// STI from measured or simulated impulse-response energy (h squared) per octave 125..8k (7 arrays, one value per time bin of dt seconds).
        /// Uses the modulation transfer function (Schroeder). Optional SNR per band; no auditory masking.
        /// </summary>
        public static double FromEnergyResponse(double[][] h2, double dt, double[] snrDb)
        {
            double[] mti = new double[7];
            for (int k = 0; k < 7; k++)
            {
                double tot = 0;
                for (int i = 0; i < h2[k].Length; i++) tot += h2[k][i];
                double sum = 0;
                for (int j = 0; j < Fm.Length; j++)
                {
                    double w = 2.0 * Math.PI * Fm[j], re = 0, im = 0;
                    for (int i = 0; i < h2[k].Length; i++)
                    {
                        double ph = w * (i + 0.5) * dt;
                        re += h2[k][i] * Math.Cos(ph); im += h2[k][i] * Math.Sin(ph);
                    }
                    double m = tot > 0 ? Math.Sqrt(re * re + im * im) / tot : 0;
                    if (snrDb != null) m *= 1.0 / (1.0 + Math.Pow(10.0, -snrDb[k] / 10.0));
                    m = Math.Max(1e-6, Math.Min(m, 0.99999));
                    double snr = 10.0 * Math.Log10(m / (1.0 - m));
                    snr = Math.Max(-15.0, Math.Min(15.0, snr));
                    sum += (snr + 15.0) / 30.0;
                }
                mti[k] = sum / Fm.Length;
            }
            return Combine(mti);
        }

        public static string Rating(double sti)
        {
            if (double.IsNaN(sti)) return "";
            if (sti > 0.75) return "Excellent";
            if (sti > 0.60) return "Good";
            if (sti > 0.45) return "Fair";
            if (sti > 0.30) return "Poor";
            return "Bad";
        }
    }
}
