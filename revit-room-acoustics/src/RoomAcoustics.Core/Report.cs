using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RoomAcoustics.Core
{
    public static class Report
    {
        static string F(double v, string fmt) { return v.ToString(fmt, CultureInfo.InvariantCulture); }

        /// <summary>One row per room, summary columns plus RT per band.</summary>
        public static string SummaryCsv(IList<RoomResult> results, Formula formula)
        {
            var sb = new StringBuilder();
            sb.Append("Number,Name,Level,Room type,Volume m3,Floor area m2,Envelope m2,");
            sb.Append("RT mid Sabine s,RT mid Eyring s,Target,Status,Extra absorption to reach max (m2 Sabins),Absorption change to reach nearest limit (m2 + add / - remove),Critical distance m,STI,STI rating");
            for (int b = 0; b < Bands.Count; b++) sb.Append(",RT ").Append(formula).Append(' ').Append(Bands.Label(b)).Append(" s");
            for (int b = 0; b < Bands.Count; b++) sb.Append(",Mean alpha ").Append(Bands.Label(b));
            sb.Append(",Warnings").AppendLine();
            foreach (var r in results)
            {
                var rm = r.Room;
                sb.Append(Csv.Esc(rm.Number)).Append(',').Append(Csv.Esc(rm.Name)).Append(',').Append(Csv.Esc(rm.Level)).Append(',');
                sb.Append(Csv.Esc(r.Criteria != null ? r.Criteria.Name : "")).Append(',');
                sb.Append(F(rm.Volume, "0.0")).Append(',').Append(F(rm.FloorArea, "0.0")).Append(',').Append(F(r.TotalArea, "0.0")).Append(',');
                sb.Append(F(r.MidSabine, "0.00")).Append(',').Append(F(r.MidEyring, "0.00")).Append(',');
                sb.Append(Csv.Esc(r.Criteria != null ? r.Criteria.RangeText() : "")).Append(',').Append(Csv.Esc(r.Status)).Append(',');
                sb.Append(F(r.AdditionalSabinsToMax, "0.0")).Append(',').Append(F(r.AbsorptionChangeSabins, "0.0")).Append(',').Append(F(r.CriticalDistance, "0.0")).Append(',');
                sb.Append(double.IsNaN(r.Sti) ? "" : F(r.Sti, "0.00")).Append(',').Append(r.StiRating);
                for (int b = 0; b < Bands.Count; b++) sb.Append(',').Append(F(r.Selected[b], "0.00"));
                for (int b = 0; b < Bands.Count; b++) sb.Append(',').Append(F(r.MeanAlpha[b], "0.00"));
                sb.Append(',').Append(Csv.Esc(string.Join("; ", r.Warnings))).AppendLine();
            }
            return sb.ToString();
        }

        /// <summary>One row per room and material: area and absorption contribution, for audit trail.</summary>
        public static string BreakdownCsv(IList<RoomResult> results)
        {
            var sb = new StringBuilder();
            sb.Append("Number,Name,Material,Area m2");
            for (int b = 0; b < Bands.Count; b++) sb.Append(",Sabins ").Append(Bands.Label(b));
            sb.AppendLine();
            foreach (var r in results)
                foreach (var m in r.Breakdown)
                {
                    sb.Append(Csv.Esc(r.Room.Number)).Append(',').Append(Csv.Esc(r.Room.Name)).Append(',').Append(Csv.Esc(m.MaterialName)).Append(',').Append(F(m.Area, "0.00"));
                    for (int b = 0; b < Bands.Count; b++) sb.Append(',').Append(F(m.Sabins[b], "0.00"));
                    sb.AppendLine();
                }
            return sb.ToString();
        }

        public static void Save(string path, string content)
        {
            File.WriteAllText(path, content, new UTF8Encoding(true)); // BOM so Excel reads UTF-8
        }
    }
}
