using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RoomAcoustics.Core
{
    /// <summary>An acoustic finish with random-incidence absorption coefficients per octave band.</summary>
    public class AcousticMaterial
    {
        public string Id;
        public string Name;
        public string Category;
        public double[] Alpha = new double[Bands.Count];
        public string Keywords = "";   // semicolon separated, lower-case, used to match Revit material names

        public AcousticMaterial() { }

        public AcousticMaterial(string id, string name, string category, double[] alpha, string keywords)
        {
            Id = id; Name = name; Category = category; Keywords = keywords ?? "";
            Alpha = (double[])alpha.Clone();
        }

        public double Mid { get { return Bands.Mid(Alpha); } }
    }

    /// <summary>Editable absorption coefficient library with Revit-name matching.</summary>
    public class MaterialLibrary
    {
        public readonly List<AcousticMaterial> Items = new List<AcousticMaterial>();

        /// <summary>User overrides: Revit material name (lower-case) to library id.</summary>
        public readonly Dictionary<string, string> UserMap = new Dictionary<string, string>();

        public const string FallbackFloor = "floor_hard";
        public const string FallbackCeiling = "ceil_gypsum";
        public const string FallbackWall = "plaster_solid";
        public const string FallbackDoor = "door_timber";
        public const string FallbackWindow = "glass";
        public const string Furnishings = "furnishings";

        public AcousticMaterial Find(string id)
        {
            if (id == null) return null;
            foreach (var m in Items) if (string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }

        /// <summary>
        /// Resolve a Revit material name (or other source name) to a library id.
        /// Order: user map, exact library name/id, keyword match (longest keyword wins), then fallback id.
        /// </summary>
        public string Match(string revitName, string fallbackId, out bool matched)
        {
            matched = false;
            string key = (revitName ?? "").Trim().ToLowerInvariant();
            string id;
            if (key.Length > 0 && UserMap.TryGetValue(key, out id) && Find(id) != null) { matched = true; return id; }
            if (key.Length > 0)
            {
                foreach (var m in Items)
                    if (m.Name.ToLowerInvariant() == key || m.Id.ToLowerInvariant() == key) { matched = true; return m.Id; }
                string best = null; int bestLen = 0;
                foreach (var m in Items)
                {
                    foreach (var kw in m.Keywords.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var k = kw.Trim().ToLowerInvariant();
                        if (k.Length > bestLen && key.Contains(k)) { best = m.Id; bestLen = k.Length; }
                    }
                }
                if (best != null) { matched = true; return best; }
            }
            return fallbackId;
        }

        /// <summary>Assign library ids to every surface from its SourceName, using the user map first.</summary>
        public void Resolve(RoomInput room)
        {
            foreach (var s in room.Surfaces)
            {
                if (s.IsAdded && !string.IsNullOrEmpty(s.MaterialId) && string.IsNullOrEmpty(s.SourceName)) continue;
                bool matched;
                s.MaterialId = Match(s.SourceName, string.IsNullOrEmpty(s.FallbackId) ? FallbackWall : s.FallbackId, out matched);
                s.Matched = matched;
            }
        }

        // ---------------------------------------------------------------- CSV

        public void SaveCsv(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("id,name,category,a125,a250,a500,a1000,a2000,a4000,keywords");
            foreach (var m in Items)
            {
                sb.Append(Csv.Esc(m.Id)).Append(',').Append(Csv.Esc(m.Name)).Append(',').Append(Csv.Esc(m.Category));
                for (int i = 0; i < Bands.Count; i++) sb.Append(',').Append(m.Alpha[i].ToString("0.00", CultureInfo.InvariantCulture));
                sb.Append(',').Append(Csv.Esc(m.Keywords)).AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static MaterialLibrary LoadCsv(string path)
        {
            var lib = new MaterialLibrary();
            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                var f = Csv.Split(lines[i]);
                if (f.Count < 10) continue;
                var m = new AcousticMaterial { Id = f[0], Name = f[1], Category = f[2], Keywords = f[9] };
                for (int b = 0; b < Bands.Count; b++)
                    m.Alpha[b] = double.Parse(f[3 + b], CultureInfo.InvariantCulture);
                lib.Items.Add(m);
            }
            return lib;
        }

        public void SaveMap(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("revit_material,library_id");
            foreach (var kv in UserMap) sb.Append(Csv.Esc(kv.Key)).Append(',').AppendLine(Csv.Esc(kv.Value));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public void LoadMap(string path)
        {
            UserMap.Clear();
            if (!File.Exists(path)) return;
            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                var f = Csv.Split(lines[i]);
                if (f.Count >= 2 && f[0].Length > 0) UserMap[f[0].ToLowerInvariant()] = f[1];
            }
        }

        // ---------------------------------------------------------------- defaults

        /// <summary>
        /// Typical published random-incidence coefficients (generic textbook / manufacturer-range values).
        /// They are starting points only: replace with tested data for the actual products on a project.
        /// </summary>
        public static MaterialLibrary Default()
        {
            var l = new MaterialLibrary();
            Action<string, string, string, double[], string> a = (id, name, cat, al, kw) =>
                l.Items.Add(new AcousticMaterial(id, name, cat, al, kw));

            a("concrete", "Concrete, bare or painted", "Wall/Floor", new[] { .01, .01, .02, .02, .02, .03 }, "concrete;cast-in;precast;screed;slab");
            a("brick", "Brick / blockwork, painted", "Wall", new[] { .02, .02, .03, .03, .04, .05 }, "brick;block;masonry;cmu");
            a("plaster_solid", "Plaster / render on solid wall", "Wall", new[] { .01, .02, .02, .03, .04, .05 }, "plaster;render;stucco;paint");
            a("gypsum_wall", "Gypsum board on studs (12.5 mm)", "Wall", new[] { .29, .10, .05, .04, .07, .09 }, "gypsum;drywall;plasterboard;gwb;gyp");
            a("glass", "Glass, large pane", "Window", new[] { .35, .25, .18, .12, .07, .04 }, "glass;glazing;glazed;curtain;window");
            a("door_timber", "Timber door / panel on frame", "Door", new[] { .15, .11, .10, .07, .06, .07 }, "door;timber door;wood door");
            a("wood_panel", "Timber panelling on battens", "Wall", new[] { .28, .22, .17, .09, .10, .11 }, "wood panel;timber panel;veneer;plywood;mdf");
            a("stone_clad", "Stone / marble / ceramic cladding", "Wall/Floor", new[] { .01, .01, .01, .02, .02, .02 }, "marble;granite;stone;ceramic;porcelain;tile");
            a("metal", "Metal sheet / cladding", "Wall/Ceiling", new[] { .05, .05, .04, .03, .03, .03 }, "metal;steel;aluminium;aluminum;acm;cladding");
            a("floor_hard", "Hard floor (vinyl, tile, screed)", "Floor", new[] { .02, .02, .03, .03, .03, .02 }, "vinyl;linoleum;epoxy;terrazzo;floor finish;resin");
            a("floor_timber", "Timber / parquet floor", "Floor", new[] { .04, .04, .07, .06, .06, .07 }, "parquet;timber floor;wood floor;laminate;hardwood");
            a("carpet_thin", "Carpet, thin, on concrete", "Floor", new[] { .02, .06, .14, .37, .60, .65 }, "carpet tile;carpet - thin;thin carpet");
            a("carpet_heavy", "Carpet, heavy, with underlay", "Floor", new[] { .08, .24, .57, .69, .71, .73 }, "carpet;rug;underlay");
            a("ceil_gypsum", "Gypsum board ceiling (suspended)", "Ceiling", new[] { .20, .15, .10, .08, .07, .07 }, "gypsum ceiling;plasterboard ceiling;gyp ceiling;ceiling board");
            a("ceil_mineral", "Mineral fibre tile (suspended, NRC about 0.7)", "Ceiling", new[] { .50, .55, .65, .75, .80, .80 }, "acoustic ceiling;mineral fib;ceiling tile;act;acoustic tile;armstrong");
            a("ceil_perf_gyp", "Perforated gypsum ceiling + mineral wool", "Ceiling", new[] { .35, .55, .70, .70, .60, .45 }, "perforated;gyptone;rigitone;perf gyp");
            a("wall_absorber", "Fabric-wrapped absorptive wall panel 50 mm", "Wall", new[] { .15, .50, .90, 1.0, 1.0, .95 }, "acoustic panel;absorber;fabric panel;wall panel acoustic;mineral wool");
            a("curtain", "Heavy curtain, draped", "Wall", new[] { .07, .31, .49, .75, .70, .60 }, "curtain;drape;fabric");
            a("seating", "Audience seating, occupied (per m2 of seated area)", "Added", new[] { .60, .74, .88, .96, .93, .85 }, "seating;audience");
            // Occupancy: use as an 'Object' extra line where the AREA column is the NUMBER OF PEOPLE. Values are equivalent absorption area per person (m2 sabins), typical and approximate.
            a("person_seated", "Person, seated (area column = number of people)", "Added", new[] { .20, .30, .40, .45, .50, .50 }, "");
            a("person_standing", "Person, standing (area column = number of people)", "Added", new[] { .15, .30, .45, .50, .50, .45 }, "");
            a("furnishings", "Furnishings allowance (per m2 floor, soft furnishings)", "Added", new[] { .10, .20, .30, .35, .40, .40 }, "furnish;furniture");

            // Added from the General RT sheet (values from the RT_2928 sheet). No keywords, so they never change automatic Revit-name matching: pick them in the manual lines.
            a("rt_01", "Hard floor: resilient / porcelain marble / vinyl", "Floor", new[] { .02, .03, .03, .03, .03, .02 }, "");
            a("rt_02", "Occupants, 20% of floor occupied (NRC 0.25)", "Floor", new[] { .15, .19, .22, .39, .38, .30 }, "");
            a("rt_03", "Carpet / sport floor (NRC 0.25)", "Floor", new[] { .01, .04, .09, .22, .34, .42 }, "");
            a("rt_04", "Emulsion paint on plaster / gypsum", "Wall", new[] { .12, .10, .06, .05, .04, .04 }, "");
            a("rt_05", "Perforated aluminium metal ceiling (NRC 0.75)", "Ceiling", new[] { .30, .72, .90, .68, .73, .69 }, "");
            a("rt_06", "Gypsum board / paint finish (125 Hz 0.29)", "Wall/Ceiling", new[] { .29, .10, .06, .05, .04, .04 }, "");
            a("rt_07", "Gypsum board (125 Hz 0.20)", "Wall/Ceiling", new[] { .20, .15, .10, .05, .05, .05 }, "");
            a("rt_08", "Acoustic fabric panel 50 mm (NRC 0.95; sheet value, 500 Hz above 1)", "Wall", new[] { .89, .89, 1.12, 1.05, 1.04, 1.04 }, "");
            a("rt_09", "Tensile fabric (NRC 0.8)", "Wall/Ceiling", new[] { .65, .71, .82, .86, .76, .62 }, "");
            a("rt_10", "Porcelain tiles / epoxy paint (hard glazed)", "Wall/Floor", new[] { .01, .01, .01, .01, .02, .02 }, "");
            a("rt_11", "PVC wall padding", "Wall", new[] { .01, .01, .02, .02, .02, .02 }, "");
            a("rt_12", "Marble", "Wall/Floor", new[] { .03, .04, .05, .05, .06, .06 }, "");
            a("rt_13", "Paint / wallpaper", "Wall", new[] { .05, .05, .06, .07, .09, .08 }, "");
            a("rt_14", "Wood / metal / glass finish (sheet generic set)", "Wall", new[] { .13, .11, .07, .08, .03, .02 }, "");
            a("rt_15", "Solid wall with paint", "Wall", new[] { .01, .01, .02, .02, .02, .03 }, "");
            a("rt_16", "Fabric curtain on glazing / door finish", "Window", new[] { .01, .04, .09, .15, .20, .25 }, "");
            a("rt_17", "Microperforated wooden panel (NRC 0.55)", "Wall", new[] { .40, .90, .80, .50, .40, .30 }, "");
            a("rt_18", "Wallpaper", "Wall", new[] { .15, .13, .07, .04, .08, .07 }, "");
            a("rt_19", "Fabric padded panel (NRC 0.4)", "Wall", new[] { .05, .12, .35, .48, .38, .36 }, "");
            a("rt_20", "Fabric padded panel (NRC 0.4, 125 Hz 0.10)", "Wall", new[] { .10, .12, .35, .48, .38, .36 }, "");
            a("rt_21", "Fabric cushioned furniture", "Added", new[] { .19, .37, .56, .67, .61, .59 }, "");
            a("rt_22", "Furniture, general", "Added", new[] { .01, .04, .09, .22, .23, .31 }, "");
            a("rt_23", "Metal (sheet, 125 Hz 0.80)", "Wall", new[] { .80, .10, .06, .05, .04, .04 }, "");
            return l;
        }
    }

    internal static class Csv
    {
        public static string Esc(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static List<string> Split(string line)
        {
            var r = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                    else sb.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { r.Add(sb.ToString()); sb.Length = 0; }
                else sb.Append(c);
            }
            r.Add(sb.ToString());
            return r;
        }
    }
}
