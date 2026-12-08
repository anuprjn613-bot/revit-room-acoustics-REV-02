using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RoomAcoustics.Core
{
    /// <summary>Target mid-frequency reverberation time range for a room type.</summary>
    public class RoomTypeCriteria
    {
        public string Key;
        public string Name;
        public double MinRt;   // s, 0 = no lower limit
        public double MaxRt;   // s, 0 = no upper limit
        public string Basis;   // where the number comes from
        public string Keywords = ""; // for guessing from Revit room names

        public string Evaluate(double rtMid)
        {
            const double tol = 0.005;
            if (MaxRt > 0 && rtMid > MaxRt + tol) return "Too live";
            if (MinRt > 0 && rtMid < MinRt - tol) return "Too dead";
            return "Pass";
        }

        public string RangeText()
        {
            if (MinRt > 0 && MaxRt > 0) return MinRt.ToString("0.0#", CultureInfo.InvariantCulture) + " - " + MaxRt.ToString("0.0#", CultureInfo.InvariantCulture) + " s";
            if (MaxRt > 0) return "<= " + MaxRt.ToString("0.0#", CultureInfo.InvariantCulture) + " s";
            if (MinRt > 0) return ">= " + MinRt.ToString("0.0#", CultureInfo.InvariantCulture) + " s";
            return "-";
        }
    }

    public class CriteriaSet
    {
        public readonly List<RoomTypeCriteria> Items = new List<RoomTypeCriteria>();

        public RoomTypeCriteria Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (var c in Items) if (string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)) return c;
            return null;
        }

        /// <summary>Guess a room type key from a Revit room name; returns "" if nothing matches.</summary>
        public string Guess(string roomName)
        {
            string n = (roomName ?? "").ToLowerInvariant();
            string best = ""; int bestLen = 0;
            foreach (var c in Items)
                foreach (var kw in c.Keywords.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var k = kw.Trim().ToLowerInvariant();
                    if (k.Length > bestLen && n.Contains(k)) { best = c.Key; bestLen = k.Length; }
                }
            return best;
        }

        public void SaveCsv(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine("key,name,min_rt_s,max_rt_s,basis,keywords");
            foreach (var c in Items)
                sb.Append(Csv.Esc(c.Key)).Append(',').Append(Csv.Esc(c.Name)).Append(',')
                  .Append(c.MinRt.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                  .Append(c.MaxRt.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Csv.Esc(c.Basis)).Append(',').AppendLine(Csv.Esc(c.Keywords));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static CriteriaSet LoadCsv(string path)
        {
            var set = new CriteriaSet();
            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                var f = Csv.Split(lines[i]);
                if (f.Count < 6) continue;
                set.Items.Add(new RoomTypeCriteria
                {
                    Key = f[0], Name = f[1],
                    MinRt = double.Parse(f[2], CultureInfo.InvariantCulture),
                    MaxRt = double.Parse(f[3], CultureInfo.InvariantCulture),
                    Basis = f[4], Keywords = f[5]
                });
            }
            return set;
        }

        /// <summary>
        /// Indicative defaults only. Project criteria come from the client brief, local authority
        /// or the governing standard (e.g. BB93, DIN 18041, ANSI S12.60, hotel brand standards).
        /// Edit criteria.csv to match the project.
        /// </summary>
        public static CriteriaSet Default()
        {
            var s = new CriteriaSet();
            Action<string, string, double, double, string, string> a = (k, n, mn, mx, basis, kw) =>
                s.Items.Add(new RoomTypeCriteria { Key = k, Name = n, MinRt = mn, MaxRt = mx, Basis = basis, Keywords = kw });
            string ind = "Indicative default, confirm against project brief";
            a("guestroom", "Hotel guest room / bedroom", 0.3, 0.6, ind, "guest room;guestroom;bedroom;suite;key;bed room");
            a("corridor", "Corridor / circulation", 0, 1.0, ind, "corridor;lobby corridor;circulation;passage");
            a("lobby", "Lobby / reception / atrium", 0.8, 1.5, ind, "lobby;reception;foyer;atrium;entrance");
            a("restaurant", "Restaurant / dining / cafe", 0.6, 1.0, ind, "restaurant;dining;cafe;coffee;bar;lounge;buffet");
            a("ballroom", "Ballroom / multipurpose hall", 1.0, 1.6, ind, "ballroom;banquet;multipurpose;multi-purpose;function hall");
            a("meeting", "Meeting / conference room", 0.4, 0.7, ind, "meeting;conference;boardroom;board room");
            a("office_cell", "Cellular office", 0.4, 0.7, ind, "office;cabin");
            a("office_open", "Open-plan office", 0.4, 0.8, ind, "open office;open plan;open-plan;workspace");
            a("classroom", "Classroom / teaching", 0.4, 0.6, "BB93-style, small teaching room; indicative", "classroom;class room;teaching;training;seminar");
            a("lecture", "Lecture hall (speech)", 0.6, 0.9, ind, "lecture;auditorium;theatre;theater");
            a("library", "Library / study", 0.6, 1.0, ind, "library;study;reading");
            a("gym", "Gym / fitness studio", 0, 1.2, ind, "gym;fitness;studio;exercise;aerobic");
            a("sports_hall", "Sports hall", 0, 1.5, "BB93-style, indicative", "sports hall;sport hall;court;squash");
            a("pool", "Swimming pool hall", 0, 2.0, ind, "pool;natatorium;swimming");
            a("prayer", "Prayer hall (speech priority)", 1.0, 1.8, "Indicative, depends on volume and use", "prayer;mosque;musalla;masjid");
            a("patient", "Patient room / ward", 0.4, 0.8, ind, "patient;ward;treatment;clinic;consult");
            a("retail", "Retail / mall unit", 0.6, 1.2, ind, "retail;shop;store;mall;showroom");
            a("kitchen", "Commercial kitchen", 0, 1.0, ind, "kitchen;pantry;servery");
            a("cinema", "Cinema / home theatre", 0.3, 0.6, ind, "cinema;home theatre;media room;screening");
            return s;
        }
    }
}
