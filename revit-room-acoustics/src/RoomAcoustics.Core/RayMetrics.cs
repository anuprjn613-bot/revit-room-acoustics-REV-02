using System;
using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    /// <summary>Room-acoustic parameters (ISO 3382-1 definitions) from a simulated energy response.</summary>
    public static class RayMetrics
    {
        public static ReceiverResult Analyse(RayScene scene, Vec3 source, Vec3 rx, float[][] ir, double dt, RayOptions opt, string name)
        {
            int nb = Bands.Count, bins = ir[0].Length;
            var res = new ReceiverResult { Name = name, Pos = rx, BinSeconds = dt };
            double dist = Math.Max(0.1, (rx - source).Length);
            res.Distance = dist;
            res.DirectVisible = scene.Visible(source, rx, -1, -1);
            double tDir = dist / RayEngine.C;
            res.DirectDelayMs = tDir * 1000.0;
            int idir = Math.Min(bins - 1, (int)(tDir / dt));

            var h = new double[nb][];
            var eDirect = new double[nb];
            for (int b = 0; b < nb; b++)
            {
                h[b] = new double[bins];
                for (int i = 0; i < bins; i++) h[b][i] = ir[b][i];
                double dEn = res.DirectVisible
                    ? Math.Exp(-Bands.AirM(b, opt.Air) * dist) / (4 * Math.PI * dist * dist * RayEngine.C) : 0.0;
                eDirect[b] = dEn;           // integral of energy density over time
                h[b][idir] += dEn / dt;
            }

            double ldA = 0, ld = 0;
            int n50 = (int)Math.Round(0.050 / dt), n80 = (int)Math.Round(0.080 / dt);
            for (int b = 0; b < nb; b++)
            {
                double tot = 0, early50 = 0, early80 = 0, moment = 0;
                for (int i = 0; i < bins; i++) tot += h[b][i] * dt;
                for (int i = idir; i < bins; i++)
                {
                    double en = h[b][i] * dt;
                    if (i < idir + n50) early50 += en;
                    if (i < idir + n80) early80 += en;
                    moment += (i + 0.5 - idir) * dt * en;
                }
                double W = 1e-12 * Math.Pow(10.0, opt.SourceLw[b] / 10.0);
                res.Lp[b] = 10 * Math.Log10(Math.Max(1e-30, RayEngine.RhoC2 * W * tot / 4e-10));
                res.G[b] = 10 * Math.Log10(Math.Max(1e-30, tot * 4 * Math.PI * 100.0 * RayEngine.C));
                double late50 = Math.Max(1e-30, tot - early50), late80 = Math.Max(1e-30, tot - early80);
                res.C50[b] = 10 * Math.Log10(Math.Max(1e-30, early50) / late50);
                res.C80[b] = 10 * Math.Log10(Math.Max(1e-30, early80) / late80);
                res.D50[b] = tot > 0 ? early50 / tot : 0;
                res.Ts[b] = tot > 0 ? moment / tot * 1000.0 : 0;
                double rev = Math.Max(1e-30, tot - eDirect[b]);
                res.DRR[b] = eDirect[b] > 0 ? 10 * Math.Log10(eDirect[b] / rev) : double.NegativeInfinity;

                res.EDT[b] = Decay(h[b], dt, 0, -10);
                res.T20[b] = Decay(h[b], dt, -5, -25);
                res.T30[b] = Decay(h[b], dt, -5, -35);

                ld += Math.Pow(10.0, res.Lp[b] / 10.0);
                ldA += Math.Pow(10.0, (res.Lp[b] + RayEngine.AWeight[b]) / 10.0);
            }
            res.LpTotal = 10 * Math.Log10(ld);
            res.LpA = 10 * Math.Log10(ldA);

            double lf = Pick(res.T30[0], res.T20[0]) + Pick(res.T30[1], res.T20[1]);
            double mf = Pick(res.T30[2], res.T20[2]) + Pick(res.T30[3], res.T20[3]);
            res.BassRatio = mf > 0 ? lf / mf : double.NaN;

            // STI from the simulated response; 8 kHz is taken from 4 kHz with extra air absorption
            var h7 = new double[7][];
            for (int b = 0; b < 6; b++) h7[b] = h[b];
            h7[6] = new double[bins];
            double extra = Bands.AirM8k(opt.Air) - Bands.AirM(5, opt.Air);
            for (int i = 0; i < bins; i++) h7[6][i] = h[5][i] * Math.Exp(-extra * (i + 0.5) * dt * RayEngine.C);
            res.Sti = Sti.FromEnergyResponse(h7, dt, opt.SnrDb);
            res.StiRating = Sti.Rating(res.Sti);

            var all = RayEngine.FirstOrder(scene, source, rx);
            foreach (var er in all) if (er.DelayMs <= 100 && res.Early.Count < 12) res.Early.Add(er);
            if (all.Count > 0) { res.FirstReflectionDelayMs = all[0].DelayMs; res.FirstReflectionLevelDb = all[0].LevelDb; }

            if (opt.KeepResponse)
            {
                res.Response = new float[nb][];
                for (int b = 0; b < nb; b++) { res.Response[b] = new float[bins]; for (int i = 0; i < bins; i++) res.Response[b][i] = (float)h[b][i]; }
            }
            return res;
        }

        static double Pick(double a, double b) { return double.IsNaN(a) ? b : a; }

        /// <summary>Reverberation time from the Schroeder curve between two levels (dB), extrapolated to 60 dB. NaN if the curve does not reach the lower level.</summary>
        public static double Decay(double[] h, double dt, double fromDb, double toDb)
        {
            int n = h.Length;
            var sch = new double[n];
            double acc = 0;
            for (int i = n - 1; i >= 0; i--) { acc += h[i]; sch[i] = acc; }
            if (sch[0] <= 0) return double.NaN;
            double sx = 0, sy = 0, sxx = 0, sxy = 0; int cnt = 0; bool reached = false;
            for (int i = 0; i < n; i++)
            {
                if (sch[i] <= 0) break;
                double L = 10 * Math.Log10(sch[i] / sch[0]);
                if (L > fromDb) continue;
                if (L < toDb) { reached = true; break; }
                double x = (i + 0.5) * dt;
                sx += x; sy += L; sxx += x * x; sxy += x * L; cnt++;
            }
            if (!reached || cnt < 3) return double.NaN;
            double den = cnt * sxx - sx * sx;
            if (Math.Abs(den) < 1e-18) return double.NaN;
            double slope = (cnt * sxy - sx * sy) / den;      // dB per second, negative
            return slope < 0 ? -60.0 / slope : double.NaN;
        }
    }
}
