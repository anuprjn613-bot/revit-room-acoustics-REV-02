using System;

namespace RoomAcoustics.Core
{
    /// <summary>Octave-band definitions used throughout the library.</summary>
    public static class Bands
    {
        /// <summary>Octave band centres, Hz (125 Hz to 4 kHz).</summary>
        public static readonly int[] Centres = { 125, 250, 500, 1000, 2000, 4000 };
        public const int Count = 6;
        public const int Idx500 = 2;
        public const int Idx1000 = 3;

        /// <summary>Air absorption, dB/km at 20 C, 50 % RH (ISO 9613-1), plus 8 kHz for STI.</summary>
        public static readonly double[] AirDbPerKm = { 0.4, 1.0, 1.9, 3.7, 9.7, 32.8 };
        public const double AirDbPerKm8k = 117.0;

        /// <summary>Energy air-attenuation exponent m (1/m) for a band.</summary>
        public static double AirM(int band, bool enabled)
        {
            if (!enabled) return 0.0;
            return AirDbPerKm[band] / (1000.0 * 10.0 * Math.Log10(Math.E));
        }

        public static double AirM8k(bool enabled)
        {
            return enabled ? AirDbPerKm8k / (1000.0 * 10.0 * Math.Log10(Math.E)) : 0.0;
        }

        public static string Label(int band)
        {
            return Centres[band] >= 1000 ? (Centres[band] / 1000) + "k" : Centres[band].ToString();
        }

        /// <summary>Mid-frequency value: arithmetic mean of the 500 Hz and 1 kHz bands.</summary>
        public static double Mid(double[] v)
        {
            return 0.5 * (v[Idx500] + v[Idx1000]);
        }
    }
}
