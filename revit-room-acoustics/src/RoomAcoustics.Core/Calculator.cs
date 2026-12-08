using System;
using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    public static class Calculator
    {
        public const double SabineK = 0.161; // 55.3 / c at 20 C

        public static RoomResult Analyse(RoomInput room, MaterialLibrary lib, CriteriaSet criteria, CalcOptions opt)
        {
            var r = new RoomResult { Room = room };
            if (room.Volume <= 0.0) { r.Warnings.Add("Room volume is zero or missing."); }

            var byMat = new Dictionary<string, MaterialBreakdown>();
            double envelope = 0, added = 0, floorEff = 0;

            Action<Surface, double> add = (s, areaIn) =>
            {
                double area = areaIn;
                var m = lib.Find(s.MaterialId);
                if (m == null) { r.Warnings.Add("Unknown material id '" + s.MaterialId + "' on " + s.Label); return; }
                if (area < 0) { r.Warnings.Add("Negative area ignored on " + s.Label + ": check that finishes do not overlap or exceed the surface."); return; }
                if (area == 0) return;
                MaterialBreakdown mb;
                if (!byMat.TryGetValue(m.Id, out mb))
                {
                    mb = new MaterialBreakdown { MaterialId = m.Id, MaterialName = m.Name };
                    byMat[m.Id] = mb; r.Breakdown.Add(mb);
                }
                mb.Area += area;
                for (int b = 0; b < Bands.Count; b++)
                {
                    double sab = area * m.Alpha[b];
                    mb.Sabins[b] += sab; r.AbsorptionSabins[b] += sab;
                }
                if (s.IsAdded) added += area;
                else
                {
                    envelope += area;
                    if (s.Zone == "Floor" || (s.Label != null && s.Label.StartsWith("Floor", StringComparison.OrdinalIgnoreCase))) floorEff += area;
                }
            };

            // Manual lines flagged "takes the place of existing surface" shrink the Revit-derived surfaces of the same zone.
            var factor = new Dictionary<string, double>();
            foreach (var zone in new[] { "Floor", "Wall", "Ceiling" })
            {
                double deduct = 0, zoneTotal = 0;
                foreach (var ms in room.Manual) if (ms.Deduct && ms.Zone == zone && ms.Area > 0) deduct += ms.Area;
                if (deduct <= 0) continue;
                foreach (var x in room.Surfaces) if (!x.IsAdded && x.Zone == zone && x.Area > 0) zoneTotal += x.Area;
                if (zoneTotal <= 0) { r.Warnings.Add("Manual " + zone.ToLowerInvariant() + " lines are set to replace existing surface, but no " + zone.ToLowerInvariant() + " surface was found to deduct from."); continue; }
                if (deduct > zoneTotal + 1e-9) r.Warnings.Add("Manual " + zone.ToLowerInvariant() + " lines (" + deduct.ToString("0.0") + " m2) are larger than the " + zone.ToLowerInvariant() + " area found in the model (" + zoneTotal.ToString("0.0") + " m2).");
                factor[zone] = Math.Max(0.0, 1.0 - deduct / zoneTotal);
            }
            foreach (var s in room.Surfaces)
            {
                double f;
                add(s, (!s.IsAdded && s.Zone != null && factor.TryGetValue(s.Zone, out f)) ? s.Area * f : s.Area);
            }
            foreach (var ms in room.Manual)
            {
                add(new Surface
                {
                    Label = (ms.Zone == "Object" ? "Object" : ms.Zone) + " (manual): " + ms.Description,
                    SourceName = "(manual line)", MaterialId = ms.MaterialId, Area = ms.Area,
                    IsAdded = ms.Zone == "Object", Zone = ms.Zone
                }, ms.Area);
            }

            if (opt.FurnishingsFraction > 0 && room.FloorArea > 0)
            {
                add(new Surface
                {
                    Label = "Furnishings allowance", SourceName = "allowance", MaterialId = MaterialLibrary.Furnishings,
                    Area = room.FloorArea * opt.FurnishingsFraction, IsAdded = true
                }, room.FloorArea * opt.FurnishingsFraction);
            }

            r.TotalArea = envelope;
            if (room.FloorArea > 0 && Math.Abs(floorEff - room.FloorArea) > 0.02 * room.FloorArea && floorEff > 0)
                r.Warnings.Add("Floor finishes total " + floorEff.ToString("0.0") + " m2 but the floor area is " + room.FloorArea.ToString("0.0") + " m2.");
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
                var airA = new double[Bands.Count];
                for (int b = 0; b < Bands.Count; b++) airA[b] = 4.0 * Bands.AirM(b, opt.IncludeAir) * room.Volume;
                double airMid3 = Bands.Mid(airA, opt.Mid);
                double target = r.Status == "Too live" ? r.Criteria.MaxRt : (r.Status == "Too dead" ? r.Criteria.MinRt : 0);
                if (target > 0 && room.Volume > 0)
                {
                    double needA = SabineK * room.Volume / target - airMid3;   // Sabine
                    if (opt.Formula == Formula.Eyring && envelope > 0) needA = envelope * (1.0 - Math.Exp(-needA / envelope));
                    r.AbsorptionChangeSabins = needA - aMid;
                }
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
