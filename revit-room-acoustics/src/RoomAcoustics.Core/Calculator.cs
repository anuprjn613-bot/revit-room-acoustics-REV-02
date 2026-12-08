using System;
using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    public static class Calculator
    {
        public const double SabineK = 0.161; // 55.3 / c at 20 C

        // Sum of surfaces labelled as floor (best effort: label starts with "Floor").
        static double floorSum(RoomInput room)
        {
            double s = 0;
            foreach (var x in room.Surfaces)
                if (!x.IsAdded && x.Area > 0 && x.Label != null && x.Label.StartsWith("Floor", StringComparison.OrdinalIgnoreCase)) s += x.Area;
            return s;
        }

        public static RoomResult Analyse(RoomInput room, MaterialLibrary lib, CriteriaSet criteria, CalcOptions opt)
        {
            var r = new RoomResult { Room = room };
            if (room.Volume <= 0.0) { r.Warnings.Add("Room volume is zero or missing."); }

            var byMat = new Dictionary<string, MaterialBreakdown>();
            double envelope = 0, added = 0;

            Action<Surface> add = s =>
            {
                var m = lib.Find(s.MaterialId);
                if (m == null) { r.Warnings.Add("Unknown material id '" + s.MaterialId + "' on " + s.Label); return; }
                if (s.Area < 0) { r.Warnings.Add("Negative area ignored on " + s.Label + ": check that finishes do not overlap or exceed the surface."); return; }
                if (s.Area == 0) return;
                MaterialBreakdown mb;
                if (!byMat.TryGetValue(m.Id, out mb))
                {
                    mb = new MaterialBreakdown { MaterialId = m.Id, MaterialName = m.Name };
                    byMat[m.Id] = mb; r.Breakdown.Add(mb);
                }
                mb.Area += s.Area;
                for (int b = 0; b < Bands.Count; b++)
                {
                    double sab = s.Area * m.Alpha[b];
                    mb.Sabins[b] += sab; r.AbsorptionSabins[b] += sab;
                }
                if (s.IsAdded) added += s.Area; else envelope += s.Area;
            };

            foreach (var s in room.Surfaces) add(s);

            if (opt.FurnishingsFraction > 0 && room.FloorArea > 0)
            {
                add(new Surface
                {
                    Label = "Furnishings allowance", SourceName = "allowance", MaterialId = MaterialLibrary.Furnishings,
                    Area = room.FloorArea * opt.FurnishingsFraction, IsAdded = true
                });
            }

            r.TotalArea = envelope;
            if (room.FloorArea > 0 && Math.Abs(floorSum(room) - room.FloorArea) > 0.02 * room.FloorArea && floorSum(room) > 0)
                r.Warnings.Add("Floor finishes total " + floorSum(room).ToString("0.0") + " m2 but the floor area is " + room.FloorArea.ToString("0.0") + " m2.");
            if (envelope <= 0) { r.Warnings.Add("No bounding surface area found."); return r; }

            for (int b = 0; b < Bands.Count; b++)
            {
                double A = r.AbsorptionSabins[b];
                // Mean alpha is for the envelope only; added absorbers count as extra sabins.
                double alpha = Math.Min(A / envelope, 0.999);
                r.MeanAlpha[b] = A / envelope;
                double air = 4.0 * Bands.AirM(b, opt.IncludeAir) * room.Volume;
                double V = room.Volume;
                r.Sabine[b] = V > 0 ? SabineK * V / (A + air) : 0;
                double denom = -envelope * Math.Log(1.0 - alpha) + air;
                r.Eyring[b] = V > 0 ? SabineK * V / denom : 0;
                r.Selected[b] = opt.Formula == Formula.Sabine ? r.Sabine[b] : r.Eyring[b];
            }

            r.MidSabine = Bands.Mid(r.Sabine, opt.Mid);
            r.MidEyring = Bands.Mid(r.Eyring, opt.Mid);
            r.MidSelected = Bands.Mid(r.Selected, opt.Mid);
            r.LowToMidRatio = r.MidSelected > 0 ? r.Selected[0] / r.MidSelected : 0;

            if (r.MeanAlpha[Bands.Idx500] > 0.5)
                r.Warnings.Add("Mean absorption above 0.5: Sabine over-predicts RT. Eyring is the better estimate.");
            if (room.Volume > 0 && room.Volume < 20)
                r.Warnings.Add("Small room (below 20 m3): diffuse-field formulae are unreliable at low frequencies (modal behaviour).");

            // Criteria
            r.Criteria = criteria != null ? criteria.Find(room.RoomTypeKey) : null;
            if (r.Criteria != null)
            {
                r.Status = r.Criteria.Evaluate(r.MidSelected);
                double aMid = Bands.Mid(r.AbsorptionSabins, opt.Mid);
                if (r.Status == "Too live" && r.Criteria.MaxRt > 0)
                {
                    double airMid = 4.0 * 0.5 * (Bands.AirM(Bands.Idx500, opt.IncludeAir) + Bands.AirM(Bands.Idx1000, opt.IncludeAir)) * room.Volume;
                    double need = SabineK * room.Volume / r.Criteria.MaxRt - airMid;
                    r.AdditionalSabinsToMax = Math.Max(0, need - aMid);
                }
            }

            if (r.MidSabine > 0)
                r.CriticalDistance = 0.057 * Math.Sqrt(opt.SourceDirectivityQ * room.Volume / r.MidSabine);

            // Speech intelligibility (reverberation only unless SNR given)
            double[] T7 = new double[7];
            for (int b = 0; b < Bands.Count; b++) { T7[b] = r.Selected[b]; }
            // 8 kHz: extrapolate from 4 kHz absorption plus 8 kHz air loss
            double A8 = r.AbsorptionSabins[5];
            double alpha8 = Math.Min(A8 / envelope, 0.999);
            double air8 = 4.0 * Bands.AirM8k(opt.IncludeAir) * room.Volume;
            T7[6] = room.Volume > 0
                ? (opt.Formula == Formula.Sabine ? SabineK * room.Volume / (A8 + air8)
                                                 : SabineK * room.Volume / (-envelope * Math.Log(1.0 - alpha8) + air8))
                : 0;
            double[] aAbs7 = new double[7];
            for (int b = 0; b < Bands.Count; b++) aAbs7[b] = r.AbsorptionSabins[b] + 4.0 * Bands.AirM(b, opt.IncludeAir) * room.Volume;
            aAbs7[6] = A8 + air8;
            if (room.Volume > 0)
            {
                r.Sti = Sti.Compute(T7, aAbs7, opt.SourceReceiverDistance, opt.SourceDirectivityQ, opt.SnrDb);
                r.StiRating = Sti.Rating(r.Sti);
            }
            return r;
        }
    }
}
