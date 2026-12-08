using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RoomAcoustics.Core
{
    /// <summary>
    /// One extra surface line typed in by the user for a room: an acoustic panel, glass, baffles, furniture, people.
    /// Mirrors a line of the Excel RT sheet surface table (zone, description, material, area).
    /// </summary>
    public class ManualSurface
    {
        public static readonly string[] Zones = { "Floor", "Wall", "Ceiling", "Object" };

        public string RoomKey = "";      // room number (falls back to room name)
        public string Zone = "Wall";     // Floor, Wall, Ceiling or Object (free-standing, adds absorption but not Eyring surface S)
        public string Description = "";
        public string MaterialId = "";   // library id
        public double Area;              // m2
        /// <summary>When true the area is taken out of the Revit-derived surfaces of the same zone (like entering walls "net" in the sheet).</summary>
        public bool Deduct;

        public static string KeyOf(RoomInput r)
        {
            return string.IsNullOrEmpty(r.Number) ? (r.Name ?? "") : r.Number;
        }

        public static void Save(string path, IEnumerable<ManualSurface> items)
        {
            var sb = new StringBuilder();
            sb.AppendLine("room,zone,description,material_id,area_m2,replaces_existing");
            foreach (var m in items)
                sb.Append(Csv.Esc(m.RoomKey)).Append(',').Append(Csv.Esc(m.Zone)).Append(',').Append(Csv.Esc(m.Description)).Append(',')
                  .Append(Csv.Esc(m.MaterialId)).Append(',').Append(m.Area.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                  .AppendLine(m.Deduct ? "yes" : "no");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static List<ManualSurface> Load(string path)
        {
            var list = new List<ManualSurface>();
            if (!File.Exists(path)) return list;
            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                var f = Csv.Split(lines[i]);
                if (f.Count < 6) continue;
                double a;
                if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) continue;
                string zone = "Wall";
                foreach (var z in Zones) if (string.Equals(z, f[1].Trim(), StringComparison.OrdinalIgnoreCase)) zone = z;
                list.Add(new ManualSurface
                {
                    RoomKey = f[0], Zone = zone, Description = f[2], MaterialId = f[3], Area = a,
                    Deduct = f[5].Trim().ToLowerInvariant() == "yes" || f[5].Trim().ToLowerInvariant() == "true"
                });
            }
            return list;
        }
    }
}
