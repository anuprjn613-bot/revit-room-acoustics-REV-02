using System;
using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec3 operator *(Vec3 a, double s) { return new Vec3(a.X * s, a.Y * s, a.Z * s); }
        public static double Dot(Vec3 a, Vec3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static Vec3 Cross(Vec3 a, Vec3 b) { return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
        public Vec3 Unit() { double l = Length; return l > 0 ? new Vec3(X / l, Y / l, Z / l) : this; }
        public override string ToString() { return X.ToString("0.00") + ", " + Y.ToString("0.00") + ", " + Z.ToString("0.00"); }
    }

    /// <summary>Surface for ray tracing: random-incidence absorption per octave band plus a scattering coefficient.</summary>
    public class RayMaterial
    {
        public string Id = "";
        public string Name = "";
        public double[] Alpha = new double[Bands.Count];
        /// <summary>Fraction of reflected energy that is scattered diffusely (0 = mirror, 1 = Lambert).</summary>
        public double Scatter = 0.2;
        public double Mid { get { return Bands.Mid(Alpha); } }
    }

    /// <summary>A set of triangles sharing one finish (for example "Wall: Basic Wall 200 / Plaster"). Index matches RayScene.Mats.</summary>
    public class RayGroup
    {
        public string Label = "";       // element type, e.g. "Walls: Interior 100"
        public string SourceName = "";  // Revit material name
        public string Zone = "";        // Floor / Wall / Ceiling
        public string LibraryId = "";   // acoustic library id used for absorption
        public double Area;             // m2
        public bool Matched = true;
    }

    public class Tri
    {
        public Vec3 A, B, C, N, E1, E2;
        public int Mat;
        public string Label = "";
        public double Area;
    }

    /// <summary>Triangulated room surface used by the ray tracer. Units: metres.</summary>
    public class RayScene
    {
        public readonly List<Tri> Tris = new List<Tri>();
        public readonly List<RayMaterial> Mats = new List<RayMaterial>();
        public readonly List<RayGroup> Groups = new List<RayGroup>();
        public Vec3 Min, Max;
        public double Volume, TotalArea;
        /// <summary>
        /// Extra absorption in the room volume (furniture, people, panels not in the model), equivalent absorption area in m2 (sabins) per band.
        /// The ray tracer spreads it evenly through the room, like air absorption: no shadowing, no position dependence.
        /// </summary>
        public double[] ExtraSabins = new double[Bands.Count];

        /// <summary>
        /// Convert the user's extra lines, furnishings allowance and people into ExtraSabins. Lines that replace model surface
        /// count only the difference to the average finish of that zone. People: library materials 'person_seated' and 'person_standing',
        /// where the line's area is the number of people. Returns notes to show the user.
        /// </summary>
        public List<string> SetExtras(IEnumerable<ManualSurface> manual, MaterialLibrary lib, double furnishingsFraction)
        {
            var notes = new List<string>();
            var a = new double[Bands.Count];
            var zoneA = new Dictionary<string, double>(); var zoneS = new Dictionary<string, double[]>();
            foreach (var g in Groups)
            {
                AcousticMaterial m = lib.Find(g.LibraryId); if (m == null) continue;
                if (!zoneA.ContainsKey(g.Zone)) { zoneA[g.Zone] = 0; zoneS[g.Zone] = new double[Bands.Count]; }
                zoneA[g.Zone] += g.Area;
                for (int b = 0; b < Bands.Count; b++) zoneS[g.Zone][b] += g.Area * m.Alpha[b];
            }
            int people = 0; double lines = 0;
            if (manual != null)
                foreach (var ms in manual)
                {
                    if (ms.Area <= 0) continue;
                    AcousticMaterial m = lib.Find(ms.MaterialId); if (m == null) continue;
                    if (ms.MaterialId == "person_seated" || ms.MaterialId == "person_standing") people += (int)Math.Round(ms.Area);
                    lines += 1;
                    for (int b = 0; b < Bands.Count; b++)
                    {
                        double alpha = m.Alpha[b];
                        if (ms.Deduct && ms.Zone != "Object" && zoneA.ContainsKey(ms.Zone) && zoneA[ms.Zone] > 0)
                            alpha -= zoneS[ms.Zone][b] / zoneA[ms.Zone];
                        a[b] += ms.Area * alpha;
                    }
                }
            double floor = zoneA.ContainsKey("Floor") ? zoneA["Floor"] : 0;
            AcousticMaterial fm = lib.Find(MaterialLibrary.Furnishings);
            if (furnishingsFraction > 0 && fm != null && floor > 0)
            {
                for (int b = 0; b < Bands.Count; b++) a[b] += floor * furnishingsFraction * fm.Alpha[b];
                notes.Add("Furnishings allowance " + (furnishingsFraction * 100).ToString("0") + "% of floor included.");
            }
            for (int b = 0; b < Bands.Count; b++) a[b] = Math.Max(0, a[b]);
            ExtraSabins = a;
            if (lines > 0) notes.Add(lines + " extra line(s) included" + (people > 0 ? ", " + people + " people" : "") + ": " + a[Bands.Idx500].ToString("0.0") + " m2 sabins at 500 Hz, spread evenly through the room.");
            return notes;
        }

        /// <summary>Model coordinates (m) of the scene's local origin; scene points are model points minus Origin.</summary>
        public Vec3 Origin;

        /// <summary>Copy absorption from the library into each group's ray material (call again after changing a group's LibraryId).</summary>
        public void ApplyLibrary(MaterialLibrary lib, double scatter)
        {
            for (int i = 0; i < Groups.Count && i < Mats.Count; i++)
            {
                AcousticMaterial am = lib.Find(Groups[i].LibraryId);
                if (am == null) continue;
                Mats[i].Id = am.Id; Mats[i].Name = am.Name;
                Mats[i].Alpha = (double[])am.Alpha.Clone();
                Mats[i].Scatter = scatter;
            }
        }

        public int AddMaterial(RayMaterial m) { Mats.Add(m); return Mats.Count - 1; }

        public void AddTriangle(Vec3 a, Vec3 b, Vec3 c, int mat, string label)
        {
            var t = new Tri { A = a, B = b, C = c, Mat = mat, Label = label ?? "" };
            t.E1 = b - a; t.E2 = c - a;
            Vec3 cr = Vec3.Cross(t.E1, t.E2);
            t.Area = 0.5 * cr.Length;
            if (t.Area < 1e-9) return;
            t.N = cr.Unit();
            Tris.Add(t);
        }

        public void AddQuad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, int mat, string label)
        {
            AddTriangle(a, b, c, mat, label);
            AddTriangle(a, c, d, mat, label);
        }

        /// <summary>Call after all triangles are added: bounds, area and volume (divergence theorem).</summary>
        public void Finish()
        {
            Min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            Max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            TotalArea = 0;
            foreach (var t in Tris)
            {
                foreach (Vec3 p in new[] { t.A, t.B, t.C })
                {
                    Min = new Vec3(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y), Math.Min(Min.Z, p.Z));
                    Max = new Vec3(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y), Math.Max(Max.Z, p.Z));
                }
                TotalArea += t.Area;
            }
            // Make every normal point out of the room, so mixed triangle winding does not matter.
            foreach (var t in Tris)
            {
                Vec3 c = (t.A + t.B + t.C) * (1.0 / 3.0);
                if (IsInside(c + t.N * 1e-3)) { t.N = t.N * -1.0; Vec3 tmp = t.B; t.B = t.C; t.C = tmp; t.E1 = t.B - t.A; t.E2 = t.C - t.A; }
            }
            double vol = 0;
            foreach (var t in Tris) vol += Vec3.Dot((t.A + t.B + t.C) * (1.0 / 3.0), t.N) * t.Area / 3.0;
            Volume = Math.Abs(vol);
        }

        public static RayScene Shoebox(double l, double w, double h, RayMaterial floor, RayMaterial wall, RayMaterial ceiling)
        {
            var s = new RayScene();
            int f = s.AddMaterial(floor), wl = s.AddMaterial(wall), c = s.AddMaterial(ceiling);
            Vec3 p000 = new Vec3(0, 0, 0), p100 = new Vec3(l, 0, 0), p110 = new Vec3(l, w, 0), p010 = new Vec3(0, w, 0);
            Vec3 p001 = new Vec3(0, 0, h), p101 = new Vec3(l, 0, h), p111 = new Vec3(l, w, h), p011 = new Vec3(0, w, h);
            s.AddQuad(p000, p100, p110, p010, f, "Floor");
            s.AddQuad(p001, p101, p111, p011, c, "Ceiling");
            s.AddQuad(p000, p100, p101, p001, wl, "Wall S");
            s.AddQuad(p010, p110, p111, p011, wl, "Wall N");
            s.AddQuad(p000, p010, p011, p001, wl, "Wall W");
            s.AddQuad(p100, p110, p111, p101, wl, "Wall E");
            s.Finish();
            return s;
        }

        /// <summary>Nearest hit along a unit direction. skip = triangle index to ignore (the one just left), or -1.</summary>
        public bool Intersect(Vec3 o, Vec3 d, double tmax, int skip, out int tri, out double tHit)
        {
            tri = -1; tHit = tmax;
            for (int i = 0; i < Tris.Count; i++)
            {
                if (i == skip) continue;
                Tri t = Tris[i];
                Vec3 p = Vec3.Cross(d, t.E2);
                double det = Vec3.Dot(t.E1, p);
                if (det > -1e-12 && det < 1e-12) continue;
                double inv = 1.0 / det;
                Vec3 tv = o - t.A;
                double u = Vec3.Dot(tv, p) * inv;
                if (u < -1e-9 || u > 1 + 1e-9) continue;
                Vec3 q = Vec3.Cross(tv, t.E1);
                double v = Vec3.Dot(d, q) * inv;
                if (v < -1e-9 || u + v > 1 + 1e-9) continue;
                double tt = Vec3.Dot(t.E2, q) * inv;
                if (tt > 1e-7 && tt < tHit) { tHit = tt; tri = i; }
            }
            return tri >= 0;
        }

        /// <summary>True when nothing in the scene blocks the straight line a to b.</summary>
        public bool Visible(Vec3 a, Vec3 b, int skipA, int skipB)
        {
            Vec3 d = b - a; double len = d.Length;
            if (len < 1e-9) return true;
            d = d * (1.0 / len);
            for (int i = 0; i < Tris.Count; i++)
            {
                if (i == skipA || i == skipB) continue;
                Tri t = Tris[i];
                Vec3 p = Vec3.Cross(d, t.E2);
                double det = Vec3.Dot(t.E1, p);
                if (det > -1e-12 && det < 1e-12) continue;
                double inv = 1.0 / det;
                Vec3 tv = a - t.A;
                double u = Vec3.Dot(tv, p) * inv; if (u < 0 || u > 1) continue;
                Vec3 q = Vec3.Cross(tv, t.E1);
                double v = Vec3.Dot(d, q) * inv; if (v < 0 || u + v > 1) continue;
                double tt = Vec3.Dot(t.E2, q) * inv;
                if (tt > 1e-6 && tt < len - 1e-6) return false;
            }
            return true;
        }

        /// <summary>Point-in-room test by counting surface crossings of a slightly tilted upward ray.</summary>
        public bool IsInside(Vec3 p)
        {
            Vec3 d = new Vec3(0.0123, 0.0071, 1.0).Unit();
            int count = 0; Vec3 o = p; int skip = -1;
            for (int k = 0; k < 64; k++)
            {
                int tri; double th;
                if (!Intersect(o, d, 1e6, skip, out tri, out th)) break;
                count++; o = o + d * th; skip = tri;
            }
            return (count & 1) == 1;
        }

        /// <summary>Sabine reverberation time per band from the scene's own surfaces (no air). Used to size the trace.</summary>
        public double[] SabineT()
        {
            var a = new double[Bands.Count];
            foreach (var t in Tris) for (int b = 0; b < Bands.Count; b++) a[b] += t.Area * Mats[t.Mat].Alpha[b];
            for (int b = 0; b < Bands.Count; b++) a[b] += ExtraSabins[b];
            var T = new double[Bands.Count];
            for (int b = 0; b < Bands.Count; b++) T[b] = a[b] > 1e-9 ? 0.161 * Volume / a[b] : 10;
            return T;
        }
    }
}
