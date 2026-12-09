using System;
using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    public class RayOptions
    {
        public int Rays = 20000;
        public double ReceiverRadius = 0.5;     // m, detection sphere
        public double BinMs = 1.0;
        public double MaxTime = 0;              // s, 0 = automatic from the room's Sabine times
        public bool Air = true;
        public int Seed = 1;
        /// <summary>Source sound power level per band 125..4k, dB re 1 pW. Default 94 dB flat.</summary>
        public double[] SourceLw = { 94, 94, 94, 94, 94, 94 };
        public double[] SnrDb = null;           // 7 values for STI, or null
        public bool KeepResponse = false;
    }

    public class EarlyReflection
    {
        public string Surface = "";
        public double DelayMs;      // after the direct sound
        public double LevelDb;      // relative to the direct sound, mid-band
        public Vec3 Point;          // bounce point
    }

    public class ReceiverResult
    {
        public string Name = "";
        public Vec3 Pos;
        public double Distance;                  // source to receiver, m
        public bool DirectVisible = true;
        public double[] EDT = new double[Bands.Count], T20 = new double[Bands.Count], T30 = new double[Bands.Count];
        public double[] C50 = new double[Bands.Count], C80 = new double[Bands.Count], D50 = new double[Bands.Count];
        public double[] Ts = new double[Bands.Count];    // centre time, ms
        public double[] DRR = new double[Bands.Count];   // dB
        public double[] Lp = new double[Bands.Count];    // dB, steady state for the source Lw
        public double[] G = new double[Bands.Count];     // sound strength, dB
        public double LpTotal, LpA;
        public double Sti = double.NaN; public string StiRating = "";
        /// <summary>(T125 + T250) / (T500 + T1k): above about 1.2 the room sounds boomy.</summary>
        public double BassRatio;
        public double DirectDelayMs;
        public double FirstReflectionDelayMs = double.NaN, FirstReflectionLevelDb = double.NaN;
        public List<EarlyReflection> Early = new List<EarlyReflection>();
        public float[][] Response;   // energy per bin per band (only if KeepResponse)
        public double BinSeconds;

        public static double Mid(double[] v) { return Bands.Mid(v); }
        public double EdtMid { get { return Bands.Mid(EDT); } }
        public double T20Mid { get { return Bands.Mid(T20); } }
        public double T30Mid { get { return Bands.Mid(T30); } }
        public double C50Mid { get { return Bands.Mid(C50); } }
        public double C80Mid { get { return Bands.Mid(C80); } }
        public double D50Mid { get { return Bands.Mid(D50); } }
        public double GMid { get { return Bands.Mid(G); } }
        public double TsMid { get { return Bands.Mid(Ts); } }
        public double DrrMid { get { return Bands.Mid(DRR); } }
    }

    public class RayPath
    {
        public List<Vec3> Points = new List<Vec3>();
        public List<double> Dist = new List<double>();   // cumulative path length at each point
    }

    /// <summary>
    /// Stochastic ray tracer with energy detection spheres (geometric acoustics): specular + diffuse
    /// reflection, per-band absorption, air absorption. The direct sound and first-order reflection
    /// timing are computed analytically. No wave effects (diffraction, modes, interference).
    /// </summary>
    public static class RayEngine
    {
        public const double C = 343.0, RhoC2 = 1.2 * 343.0 * 343.0;
        public static readonly double[] AWeight = { -16.1, -8.6, -3.2, 0.0, 1.2, 1.0 };

        sealed class Rng
        {
            ulong s;
            public Rng(int seed) { s = (ulong)(seed * 2654435761L + 88172645463325252L); if (s == 0) s = 1; Next(); Next(); }
            public double Next()
            {
                s ^= s << 13; s ^= s >> 7; s ^= s << 17;
                return (s >> 11) * (1.0 / 9007199254740992.0);
            }
        }

        static Vec3 RandomSphere(Rng r)
        {
            double z = 2 * r.Next() - 1, ph = 2 * Math.PI * r.Next(), rho = Math.Sqrt(Math.Max(0, 1 - z * z));
            return new Vec3(rho * Math.Cos(ph), rho * Math.Sin(ph), z);
        }

        static Vec3 Lambert(Vec3 n, Rng r)
        {
            double u1 = r.Next(), u2 = r.Next();
            double rr = Math.Sqrt(u1), ph = 2 * Math.PI * u2;
            double x = rr * Math.Cos(ph), y = rr * Math.Sin(ph), z = Math.Sqrt(Math.Max(0, 1 - u1));
            Vec3 a = Math.Abs(n.X) > 0.9 ? new Vec3(0, 1, 0) : new Vec3(1, 0, 0);
            Vec3 t = Vec3.Cross(n, a).Unit(), b = Vec3.Cross(n, t);
            return (t * x + b * y + n * z).Unit();
        }

        static double AutoMaxTime(RayScene scene)
        {
            double tm = 0; foreach (double t in scene.SabineT()) tm = Math.Max(tm, t);
            return Math.Max(1.0, Math.Min(8.0, 1.5 * tm + 0.3));
        }

        public static List<ReceiverResult> Run(RayScene scene, Vec3 source, IList<Vec3> receivers, RayOptions opt, Action<double> progress)
        {
            int nb = Bands.Count, nr = receivers.Count;
            double dt = opt.BinMs / 1000.0;
            double tmax = opt.MaxTime > 0 ? opt.MaxTime : AutoMaxTime(scene);
            int bins = (int)(tmax / dt) + 1;
            double rad = opt.ReceiverRadius, vs = 4.0 / 3.0 * Math.PI * rad * rad * rad;
            double[] airM = new double[nb];
            for (int b = 0; b < nb; b++) airM[b] = Bands.AirM(b, opt.Air) + (scene.Volume > 0 ? scene.ExtraSabins[b] / (4.0 * scene.Volume) : 0.0);

            // energy density per band per bin per receiver, for a unit-energy pulse
            var ir = new float[nr][][];
            for (int r = 0; r < nr; r++) { ir[r] = new float[nb][]; for (int b = 0; b < nb; b++) ir[r][b] = new float[bins]; }
            var rc = new Vec3[nr]; for (int r = 0; r < nr; r++) rc[r] = receivers[r];

            var rng = new Rng(opt.Seed);
            double maxPath = tmax * C;
            double[] e = new double[nb];
            double w0 = 1.0 / opt.Rays;
            for (int ray = 0; ray < opt.Rays; ray++)
            {
                if (progress != null && (ray & 255) == 0) progress((double)ray / opt.Rays);
                Vec3 o = source, d = RandomSphere(rng);
                for (int b = 0; b < nb; b++) e[b] = 1.0;
                double path = 0; int skip = -1, seg = 0;
                while (path < maxPath)
                {
                    int tri; double th;
                    bool hit = scene.Intersect(o, d, maxPath - path, skip, out tri, out th);
                    double len = hit ? th : (maxPath - path);
                    if (seg > 0) // segment 0 is the direct sound, handled analytically
                    {
                        Vec3 end = o + d * len;
                        double x0 = Math.Min(o.X, end.X) - rad, x1 = Math.Max(o.X, end.X) + rad;
                        double y0 = Math.Min(o.Y, end.Y) - rad, y1 = Math.Max(o.Y, end.Y) + rad;
                        double z0 = Math.Min(o.Z, end.Z) - rad, z1 = Math.Max(o.Z, end.Z) + rad;
                        for (int r = 0; r < nr; r++)
                        {
                            Vec3 c = rc[r];
                            if (c.X < x0 || c.X > x1 || c.Y < y0 || c.Y > y1 || c.Z < z0 || c.Z > z1) continue;
                            Vec3 oc = o - c;
                            double bq = Vec3.Dot(oc, d), cc = Vec3.Dot(oc, oc) - rad * rad;
                            double disc = bq * bq - cc;
                            if (disc <= 0) continue;
                            double sq = Math.Sqrt(disc);
                            double t0 = Math.Max(0, -bq - sq), t1 = Math.Min(len, -bq + sq);
                            if (t1 <= t0) continue;
                            double chord = t1 - t0, tm = path + 0.5 * (t0 + t1);
                            int bin = (int)(tm / C / dt);
                            if (bin >= bins) continue;
                            double k = w0 * chord / (C * dt * vs);
                            for (int b = 0; b < nb; b++)
                                ir[r][b][bin] += (float)(k * e[b] * Math.Exp(-airM[b] * (tm - path + 0)));
                        }
                    }
                    if (!hit) break;
                    path += len;
                    Tri t = scene.Tris[tri];
                    RayMaterial m = scene.Mats[t.Mat];
                    double emax = 0;
                    for (int b = 0; b < nb; b++)
                    {
                        e[b] *= Math.Exp(-airM[b] * len) * (1.0 - m.Alpha[b]);
                        if (e[b] > emax) emax = e[b];
                    }
                    if (emax < 1e-9) break;
                    Vec3 n = t.N; if (Vec3.Dot(n, d) > 0) n = n * -1.0;
                    o = o + d * len;
                    if (rng.Next() < m.Scatter) d = Lambert(n, rng);
                    else d = d - n * (2 * Vec3.Dot(d, n));
                    skip = tri; seg++;
                }
            }
            if (progress != null) progress(1.0);

            var results = new List<ReceiverResult>();
            for (int r = 0; r < nr; r++)
                results.Add(RayMetrics.Analyse(scene, source, rc[r], ir[r], dt, opt, "R" + (r + 1)));
            return results;
        }

        /// <summary>Sampled ray paths for animation: the first bounces of a few rays, with cumulative length.</summary>
        public static List<RayPath> TracePaths(RayScene scene, Vec3 source, int count, double maxTimeSeconds, int seed)
        {
            var rng = new Rng(seed);
            var list = new List<RayPath>();
            double maxPath = maxTimeSeconds * C;
            for (int i = 0; i < count; i++)
            {
                var p = new RayPath();
                Vec3 o = source, d = RandomSphere(rng);
                double path = 0; int skip = -1;
                p.Points.Add(o); p.Dist.Add(0);
                for (int k = 0; k < 40 && path < maxPath; k++)
                {
                    int tri; double th;
                    if (!scene.Intersect(o, d, maxPath - path, skip, out tri, out th))
                    {
                        o = o + d * (maxPath - path); path = maxPath;
                        p.Points.Add(o); p.Dist.Add(path); break;
                    }
                    o = o + d * th; path += th;
                    p.Points.Add(o); p.Dist.Add(path);
                    Tri t = scene.Tris[tri];
                    Vec3 n = t.N; if (Vec3.Dot(n, d) > 0) n = n * -1.0;
                    RayMaterial m = scene.Mats[t.Mat];
                    d = rng.Next() < m.Scatter ? Lambert(n, rng) : d - n * (2 * Vec3.Dot(d, n));
                    skip = tri;
                }
                list.Add(p);
            }
            return list;
        }

        /// <summary>First-order specular reflections (image sources) heard at the receiver, earliest first.</summary>
        public static List<EarlyReflection> FirstOrder(RayScene scene, Vec3 source, Vec3 rx)
        {
            var list = new List<EarlyReflection>();
            double direct = (rx - source).Length;
            for (int i = 0; i < scene.Tris.Count; i++)
            {
                Tri t = scene.Tris[i];
                double ds = Vec3.Dot(source - t.A, t.N);
                double dr = Vec3.Dot(rx - t.A, t.N);
                if (ds * dr <= 0) continue;                    // opposite sides of the plane
                Vec3 img = source - t.N * (2 * ds);
                Vec3 dir = rx - img; double len = dir.Length; if (len < 1e-9) continue;
                dir = dir * (1.0 / len);
                double den = Vec3.Dot(dir, t.N); if (Math.Abs(den) < 1e-9) continue;
                double s = Vec3.Dot(t.A - img, t.N) / den;
                if (s <= 0 || s >= len) continue;
                Vec3 pt = img + dir * s;
                // inside triangle?
                Vec3 v0 = t.E1, v1 = t.E2, v2 = pt - t.A;
                double d00 = Vec3.Dot(v0, v0), d01 = Vec3.Dot(v0, v1), d11 = Vec3.Dot(v1, v1);
                double d20 = Vec3.Dot(v2, v0), d21 = Vec3.Dot(v2, v1);
                double dd = d00 * d11 - d01 * d01; if (Math.Abs(dd) < 1e-12) continue;
                double bv = (d11 * d20 - d01 * d21) / dd, bw = (d00 * d21 - d01 * d20) / dd;
                if (bv < 0 || bw < 0 || bv + bw > 1) continue;
                if (!scene.Visible(source, pt, i, -1) || !scene.Visible(pt, rx, i, -1)) continue;
                double a = scene.Mats[t.Mat].Mid;
                double rel = 10 * Math.Log10(Math.Max(1e-12, (1 - a) * (direct * direct) / (len * len)));
                list.Add(new EarlyReflection { Surface = t.Label, DelayMs = (len - direct) / C * 1000.0, LevelDb = rel, Point = pt });
            }
            list.Sort((x, y) => x.DelayMs.CompareTo(y.DelayMs));
            return list;
        }

        /// <summary>Regular grid of receiver points inside the room at a given height, for heat maps.</summary>
        public static List<Vec3> GridPoints(RayScene scene, double height, double spacing, double wallMargin)
        {
            var pts = new List<Vec3>();
            for (double x = scene.Min.X + spacing / 2; x < scene.Max.X; x += spacing)
                for (double y = scene.Min.Y + spacing / 2; y < scene.Max.Y; y += spacing)
                {
                    Vec3 p = new Vec3(x, y, height);
                    if (!scene.IsInside(p)) continue;
                    bool ok = true;
                    foreach (Vec3 q in new[] { new Vec3(wallMargin, 0, 0), new Vec3(-wallMargin, 0, 0), new Vec3(0, wallMargin, 0), new Vec3(0, -wallMargin, 0) })
                        if (!scene.IsInside(p + q)) { ok = false; break; }
                    if (ok) pts.Add(p);
                }
            return pts;
        }
    }
}
