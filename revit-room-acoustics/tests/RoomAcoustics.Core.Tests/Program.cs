using System;
using System.IO;
using System.Collections.Generic;
using RoomAcoustics.Core;

// Dependency-free test runner so it works with `dotnet run` or a plain mcs/csc build.
static class Program
{
    static int pass, fail;

    static void Check(bool ok, string name)
    {
        if (ok) pass++; else { fail++; Console.WriteLine("FAIL: " + name); }
    }

    static void Near(double actual, double expected, double tol, string name)
    {
        Check(Math.Abs(actual - expected) <= tol, name + " (got " + actual.ToString("0.0000") + ", expected " + expected.ToString("0.0000") + ")");
    }

    static RoomInput Shoebox(double l, double w, double h, string floor, string wall, string ceil)
    {
        var r = new RoomInput { Name = "Box", Number = "1", Volume = l * w * h, FloorArea = l * w };
        r.Surfaces.Add(new Surface { Label = "Floor", MaterialId = floor, Area = l * w });
        r.Surfaces.Add(new Surface { Label = "Ceiling", MaterialId = ceil, Area = l * w });
        r.Surfaces.Add(new Surface { Label = "Walls", MaterialId = wall, Area = 2 * (l + w) * h });
        return r;
    }


    static List<ReceiverResult> RayBox(double alpha, double scatter, int rays, bool air, out RayScene scene, out Vec3 src)
    {
        var m = new RayMaterial { Id = "t", Name = "t", Alpha = new[] { alpha, alpha, alpha, alpha, alpha, alpha }, Scatter = scatter };
        scene = RayScene.Shoebox(10, 8, 3, m, m, m);
        src = new Vec3(2, 4, 1.5);
        var rx = new List<Vec3>(); var rnd = new Random(5);
        for (int i = 0; i < 12; i++) rx.Add(new Vec3(1 + 8 * rnd.NextDouble(), 1 + 6 * rnd.NextDouble(), 1.2));
        return RayEngine.Run(scene, src, rx, new RayOptions { Rays = rays, Air = air, Seed = 7 }, null);
    }

    static double Avg(List<ReceiverResult> l, Func<ReceiverResult, double> f) { double s = 0; foreach (var r in l) s += f(r); return s / l.Count; }

    static int Main()
    {
        var lib = MaterialLibrary.Default();
        var crit = CriteriaSet.Default();

        // --- Hand-calculated reference: 10 x 8 x 3 m room, uniform alpha 0.2, no air
        lib.Items.Add(new AcousticMaterial("flat20", "Flat 0.2", "Test", new[] { .2, .2, .2, .2, .2, .2 }, ""));
        var box = Shoebox(10, 8, 3, "flat20", "flat20", "flat20");
        var opt = new CalcOptions { IncludeAir = false };
        var res = Calculator.Analyse(box, lib, crit, opt);
        Near(box.Volume, 240, 1e-9, "volume");
        Near(res.TotalArea, 268, 1e-9, "envelope area");
        Near(res.Sabine[2], 0.161 * 240 / (268 * 0.2), 1e-9, "Sabine 500 Hz equals hand calc 0.721 s");
        Near(res.Sabine[2], 0.7209, 1e-3, "Sabine value 0.721");
        Near(res.Eyring[2], 0.161 * 240 / (-268 * Math.Log(0.8)), 1e-9, "Eyring 500 Hz equals hand calc");
        Near(res.Eyring[2], 0.646, 2e-3, "Eyring value 0.646");
        Check(res.Eyring[2] < res.Sabine[2], "Eyring shorter than Sabine for alpha 0.2");

        // --- Air absorption lengthens absorption and shortens RT, mostly at 4 kHz
        var withAir = Calculator.Analyse(box, lib, crit, new CalcOptions { IncludeAir = true });
        Check(withAir.Sabine[5] < res.Sabine[5], "air absorption shortens RT at 4 kHz");
        Near(withAir.Sabine[0], res.Sabine[0], 0.01, "air absorption negligible at 125 Hz");
        double m4k = 32.8 / (1000 * 4.3429448);
        Near(withAir.Sabine[5], 0.161 * 240 / (268 * 0.2 + 4 * m4k * 240), 1e-6, "4 kHz Sabine with 4mV term");

        // --- Sabine and Eyring converge at low absorption
        lib.Items.Add(new AcousticMaterial("flat02", "Flat 0.02", "Test", new[] { .02, .02, .02, .02, .02, .02 }, ""));
        var live = Calculator.Analyse(Shoebox(10, 8, 3, "flat02", "flat02", "flat02"), lib, crit, opt);
        Near(live.Sabine[2] / live.Eyring[2], 1.0, 0.015, "Sabine ~ Eyring at alpha 0.02");

        // --- Added absorption (furnishings) shortens RT
        var fur = Calculator.Analyse(box, lib, crit, new CalcOptions { IncludeAir = false, FurnishingsFraction = 0.5 });
        Check(fur.Sabine[2] < res.Sabine[2], "furnishings allowance reduces RT");
        Near(fur.AbsorptionSabins[2] - res.AbsorptionSabins[2], 80 * 0.5 * 0.30, 1e-9, "furnishings sabins = 0.5 x floor x alpha");

        // --- Criteria and status
        box.RoomTypeKey = "guestroom";
        var r1 = Calculator.Analyse(box, lib, crit, opt);
        Check(r1.Status == "Too live", "RT 0.72 s in guest room (max 0.6) is Too live");
        // extra absorption needed: A_req = 0.161 V / 0.6 - A
        Near(r1.AdditionalSabinsToMax, 0.161 * 240 / 0.6 - 268 * 0.2, 1e-6, "additional sabins to reach target");
        // Apply exactly that absorption as added area of alpha=1 material and confirm RT = target
        lib.Items.Add(new AcousticMaterial("full", "Full", "Test", new[] { 1.0, 1, 1, 1, 1, 1 }, ""));
        var fixedBox = Shoebox(10, 8, 3, "flat20", "flat20", "flat20");
        fixedBox.RoomTypeKey = "guestroom";
        fixedBox.Surfaces.Add(new Surface { Label = "Treatment", MaterialId = "full", Area = r1.AdditionalSabinsToMax, IsAdded = true });
        var r2 = Calculator.Analyse(fixedBox, lib, crit, opt);
        Near(r2.Sabine[2], 0.6, 1e-6, "adding the recommended absorption hits the target exactly");
        Check(r2.Status == "Pass", "status passes after treatment");

        var dead = Shoebox(10, 8, 3, "full", "full", "full"); dead.RoomTypeKey = "guestroom";
        Check(Calculator.Analyse(dead, lib, crit, opt).Status == "Too dead", "anechoic room flagged Too dead");

        var untyped = Shoebox(10, 8, 3, "flat20", "flat20", "flat20");
        Check(Calculator.Analyse(untyped, lib, crit, opt).Status == "No criterion", "no criterion when no room type");

        // --- Mid-frequency definition is mean of 500 and 1 kHz
        var mixed = Shoebox(10, 8, 3, "carpet_heavy", "gypsum_wall", "ceil_mineral");
        var rm = Calculator.Analyse(mixed, lib, crit, opt);
        Near(rm.MidSabine, 0.5 * (rm.Sabine[2] + rm.Sabine[3]), 1e-12, "mid = mean(500,1k)");
        Check(rm.Sabine[0] > rm.Sabine[3], "gypsum wall makes 125 Hz longer than 1 kHz");

        // --- Matching of Revit names
        bool matched;
        var l2 = MaterialLibrary.Default();
        Check(l2.Match("Carpet Tile - Grey", "x", out matched) == "carpet_thin" && matched, "match carpet tile (longest keyword)");
        Check(l2.Match("Gypsum Wall Board", "x", out matched) == "gypsum_wall" && matched, "match gypsum wall board");
        Check(l2.Match("Acoustic Ceiling Tile 600x600", "x", out matched) == "ceil_mineral" && matched, "match acoustic ceiling tile");
        Check(l2.Match("Zebra Unobtainium", "fallback", out matched) == "fallback" && !matched, "unknown name falls back and is flagged");
        l2.UserMap["zebra unobtainium"] = "metal";
        Check(l2.Match("Zebra Unobtainium", "fallback", out matched) == "metal" && matched, "user map wins");

        // --- Resolve surfaces from source names
        var rin = new RoomInput { Volume = 50 };
        rin.Surfaces.Add(new Surface { SourceName = "Carpet Tile", FallbackId = "floor_hard", Area = 10 });
        rin.Surfaces.Add(new Surface { SourceName = "Mystery", FallbackId = "floor_hard", Area = 10 });
        l2.Resolve(rin);
        Check(rin.Surfaces[0].MaterialId == "carpet_thin" && rin.Surfaces[0].Matched, "resolve matched name");
        Check(rin.Surfaces[1].MaterialId == "floor_hard" && !rin.Surfaces[1].Matched, "resolve fallback flagged unmatched");

        // --- Room type guessing
        Check(crit.Guess("GUEST ROOM 1204") == "guestroom", "guess guest room");
        Check(crit.Guess("Open Plan Office") == "office_open", "guess open plan (longest keyword)");
        Check(crit.Guess("Plant Room") == "", "unknown name gives empty");

        // --- CSV round trips
        string dir = Path.Combine(Path.GetTempPath(), "ra_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var lp = Path.Combine(dir, "m.csv"); lib.SaveCsv(lp);
        var lib2 = MaterialLibrary.LoadCsv(lp);
        Check(lib2.Items.Count == lib.Items.Count, "library round trip count");
        Near(lib2.Find("carpet_heavy").Alpha[3], 0.69, 1e-9, "library round trip alpha");
        var cp = Path.Combine(dir, "c.csv"); crit.SaveCsv(cp);
        var crit2 = CriteriaSet.LoadCsv(cp);
        Check(crit2.Items.Count == crit.Items.Count && crit2.Find("guestroom").MaxRt == 0.6, "criteria round trip");
        var mp = Path.Combine(dir, "map.csv"); l2.SaveMap(mp);
        var l3 = MaterialLibrary.Default(); l3.LoadMap(mp);
        Check(l3.UserMap["zebra unobtainium"] == "metal", "mapping round trip");
        string csv = Report.SummaryCsv(new[] { r1 }, Formula.Sabine);
        Check(csv.Split('\n').Length >= 2 && csv.Contains("Too live"), "summary csv has status");
        Check(Report.BreakdownCsv(new[] { r1 }).Contains("Flat 0.2"), "breakdown csv lists material");
        Directory.Delete(dir, true);

        // --- STI behaviour
        var nearBox = Shoebox(10, 8, 3, "flat20", "flat20", "flat20");
        var o1 = new CalcOptions { IncludeAir = true, SourceReceiverDistance = 2 };
        var o2 = new CalcOptions { IncludeAir = true, SourceReceiverDistance = 12 };
        double stiNear = Calculator.Analyse(nearBox, lib, crit, o1).Sti;
        double stiFar = Calculator.Analyse(nearBox, lib, crit, o2).Sti;
        Check(stiNear > stiFar, "STI falls with distance");
        var deadSti = Calculator.Analyse(Shoebox(10, 8, 3, "full", "full", "full"), lib, crit, o2).Sti;
        Check(deadSti > 0.90, "very dead room STI > 0.90 (got " + deadSti.ToString("0.00") + ")");
        var echoey = Calculator.Analyse(Shoebox(40, 30, 15, "concrete", "concrete", "concrete"), lib, crit, o2).Sti;
        Check(echoey < 0.45, "large reverberant hall STI < 0.45 at 12 m (got " + echoey.ToString("0.00") + ")");
        var noisy = Calculator.Analyse(nearBox, lib, crit, new CalcOptions { SourceReceiverDistance = 2, SnrDb = new double[] { 0, 0, 0, 0, 0, 0, 0 } }).Sti;
        Check(noisy < stiNear, "background noise reduces STI");
        Near(Sti.Compute(new double[7], new double[] { 1, 1, 1, 1, 1, 1, 1 }, 1, 2, null), 1.0, 1e-6, "STI of zero-RT system = 1.0");
        Check(Sti.Rating(0.8) == "Excellent" && Sti.Rating(0.5) == "Fair" && Sti.Rating(0.2) == "Bad", "STI rating bands");

        // --- RT_2928 sheet regression: "library pos" tab with the sheet's own coefficients, no air, Sabine
        var sh = MaterialLibrary.Default();
        sh.Items.Add(new AcousticMaterial("s_floor", "Resilient floor", "Floor", new[] { .02, .03, .03, .03, .03, .02 }, ""));
        sh.Items.Add(new AcousticMaterial("s_people", "People 20%", "Floor", new[] { .15, .19, .22, .39, .38, .30 }, ""));
        sh.Items.Add(new AcousticMaterial("s_paint", "Emulsion paint", "Wall", new[] { .12, .10, .06, .05, .04, .04 }, ""));
        sh.Items.Add(new AcousticMaterial("s_perf", "Perforated aluminium ceiling", "Ceiling", new[] { .30, .72, .90, .68, .73, .69 }, ""));
        sh.Items.Add(new AcousticMaterial("s_gyp", "Gypsum board", "Ceiling", new[] { .29, .10, .06, .05, .04, .04 }, ""));
        var sheetRoom = new RoomInput { Name = "library pos", Number = "x", Volume = 691.3, FloorArea = 172.825 };
        Action<string, double, string> add = (lab, a, m) => sheetRoom.Surfaces.Add(new Surface { Label = lab, MaterialId = m, Area = a });
        add("Floor", 138.26, "s_floor"); add("Floor people", 34.565, "s_people"); add("Wall", 213.2, "s_paint");
        add("Ceiling perforated", 102.825, "s_perf"); add("Ceiling gypsum", 70.0, "s_gyp");
        var sheetOpt = new CalcOptions { IncludeAir = false, Mid = MidDefinition.Mean500To2k };
        var rb = Calculator.Analyse(sheetRoom, sh, crit, sheetOpt);
        Near(rb.MidSabine, 1.0285, 0.002, "RT_2928 library tab mid 500-2k matches sheet (1.0285 s)");
        Near(rb.Sabine[0], 1.314, 0.002, "RT_2928 library tab 125 Hz matches sheet (1.314 s)");
        Near(Bands.Mid(rb.Sabine, MidDefinition.Mean500And1k), 0.5 * (rb.Sabine[2] + rb.Sabine[3]), 1e-12, "500+1k mid still available");
        var neg = new RoomInput { Name = "neg", Number = "y", Volume = 76.8, FloorArea = 24 };
        neg.Surfaces.Add(new Surface { Label = "Floor marble", MaterialId = "flat20", Area = -3.6 });
        neg.Surfaces.Add(new Surface { Label = "Floor carpet", MaterialId = "flat20", Area = 16 });
        neg.Surfaces.Add(new Surface { Label = "Walls", MaterialId = "flat20", Area = 64 });
        var rn = Calculator.Analyse(neg, lib, crit, opt);
        Check(rn.Warnings.Exists(w => w.StartsWith("Negative area")), "negative finish area is flagged");
        Check(rn.Warnings.Exists(w => w.StartsWith("Floor finishes total")), "floor finishes not matching floor area are flagged");


        // --- Library aligned with the General RT sheet
        var lib44 = MaterialLibrary.Default();
        Check(lib44.Items.Count == 45, "library has the 20 add-in + 23 RT_2928 + 2 person materials (got " + lib44.Items.Count + ")");
        var seen = new System.Collections.Generic.HashSet<string>();
        bool uniq = true;
        foreach (var m in lib44.Items) { if (!seen.Add(m.Name.ToLowerInvariant())) uniq = false; if (m.Name.IndexOfAny(new[] { '~', '*', '?' }) >= 0) uniq = false; }
        Check(uniq, "material names unique ignoring case and free of ~ * ? (Excel MATCH rules)");
        bool mm;
        Check(lib44.Match("Marble", "x", out mm) == "rt_12" && mm, "sheet material found by exact name");
        Check(lib44.Match("Gypsum Wall Board", "x", out mm) == "gypsum_wall", "new materials do not disturb Revit name matching");

        // --- Manual surface lines (panels, baffles, furniture)
        var mroom = Shoebox(10, 8, 3, "flat20", "flat20", "flat20");
        foreach (var sf in mroom.Surfaces) sf.Zone = sf.Label == "Floor" ? "Floor" : (sf.Label == "Ceiling" ? "Ceiling" : "Wall");
        var mopt = new CalcOptions { IncludeAir = false };
        var m0 = Calculator.Analyse(mroom, lib, crit, mopt);
        // Object line: adds absorption, not envelope (Eyring S unchanged)
        mroom.Manual.Add(new ManualSurface { Zone = "Object", Description = "baffles", MaterialId = "wall_absorber", Area = 20 });
        var m1 = Calculator.Analyse(mroom, lib, crit, mopt);
        Near(m1.TotalArea, 268, 1e-9, "object line does not change envelope S");
        Near(m1.AbsorptionSabins[2], m0.AbsorptionSabins[2] + 20 * 0.90, 1e-9, "object line adds area x alpha at 500 Hz");
        Check(m1.Sabine[2] < m0.Sabine[2], "object line shortens RT");
        // Wall panel that replaces 30 m2 of wall
        mroom.Manual.Clear();
        mroom.Manual.Add(new ManualSurface { Zone = "Wall", Description = "panel", MaterialId = "wall_absorber", Area = 30, Deduct = true });
        var m2 = Calculator.Analyse(mroom, lib, crit, mopt);
        Near(m2.TotalArea, 268, 1e-9, "replacing line keeps envelope area equal to the geometry");
        Near(m2.AbsorptionSabins[2], 268 * 0.2 + 30 * (0.90 - 0.2), 1e-9, "replacing line swaps alpha on the deducted area");
        // Same line without Replace adds to the envelope (double counts, as typing it gross would in the sheet)
        mroom.Manual[0].Deduct = false;
        Near(Calculator.Analyse(mroom, lib, crit, mopt).TotalArea, 298, 1e-9, "non-replacing wall line adds to envelope");
        // Deduct larger than the zone warns
        mroom.Manual[0].Deduct = true; mroom.Manual[0].Area = 500;
        Check(Calculator.Analyse(mroom, lib, crit, mopt).Warnings.Exists(w => w.Contains("larger than the wall area")), "oversize replacing line warns");
        // Unknown material id is warned, not crashed
        mroom.Manual[0].MaterialId = "nope"; mroom.Manual[0].Area = 5; mroom.Manual[0].Deduct = false;
        Check(Calculator.Analyse(mroom, lib, crit, mopt).Warnings.Exists(w => w.Contains("Unknown material")), "unknown material on manual line warns");
        // CSV round trip
        string manPath = System.IO.Path.GetTempFileName();
        ManualSurface.Save(manPath, new[] { new ManualSurface { RoomKey = "R,1", Zone = "Ceiling", Description = "cloud \"A\"", MaterialId = "rt_05", Area = 12.5, Deduct = true } });
        var back = ManualSurface.Load(manPath);
        Check(back.Count == 1 && back[0].RoomKey == "R,1" && back[0].Zone == "Ceiling" && back[0].Description == "cloud \"A\"" && back[0].MaterialId == "rt_05" && back[0].Deduct, "manual lines CSV round trip");
        Near(back[0].Area, 12.5, 1e-9, "manual line area round trip");

        // --- Absorption change (+add / -remove), sheet style
        var liveRoom = Shoebox(10, 8, 3, "flat20", "flat20", "flat20"); liveRoom.RoomTypeKey = "guestroom";
        var rl = Calculator.Analyse(liveRoom, lib, crit, mopt);
        Check(rl.Status == "Too live" && rl.AbsorptionChangeSabins > 0, "too live gives a positive absorption change");
        Near(rl.AbsorptionChangeSabins, rl.AdditionalSabinsToMax, 1e-9, "Sabine absorption change equals the legacy extra-to-max figure");
        // Adding exactly that absorption (as an object at alpha 1) brings Sabine mid RT to the limit
        var fix = Shoebox(10, 8, 3, "flat20", "flat20", "flat20"); fix.RoomTypeKey = "guestroom";
        lib.Items.Add(new AcousticMaterial("full", "Full absorber", "Added", new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 }, ""));
        fix.Manual.Add(new ManualSurface { Zone = "Object", Description = "fix", MaterialId = "full", Area = rl.AbsorptionChangeSabins });
        Near(Calculator.Analyse(fix, lib, crit, mopt).MidSabine, 0.6, 0.002, "adding the suggested absorption lands on the upper limit");
        var dead2 = Shoebox(10, 8, 3, "flat20", "flat20", "flat20"); dead2.RoomTypeKey = "guestroom";
        foreach (var sf in dead2.Surfaces) sf.MaterialId = "full";
        var rd = Calculator.Analyse(dead2, lib, crit, mopt);
        Check(rd.Status == "Too dead" && rd.AbsorptionChangeSabins < 0, "too dead gives a negative absorption change");
        var passRoom = Shoebox(10, 8, 3, "flat20", "flat20", "flat20"); passRoom.RoomTypeKey = "gym";
        Near(Calculator.Analyse(passRoom, lib, crit, mopt).AbsorptionChangeSabins, 0, 1e-12, "passing room needs no change");
        var eyOpt = new CalcOptions { IncludeAir = false, Formula = Formula.Eyring };
        var re = Calculator.Analyse(liveRoom, lib, crit, eyOpt);
        Check(re.AbsorptionChangeSabins > 0, "Eyring sizing also positive for a liveRoom room");

        // --- Warnings
        var tiny = Shoebox(2, 2, 2.4, "flat20", "flat20", "flat20");
        Check(Calculator.Analyse(tiny, lib, crit, opt).Warnings.Count > 0, "small room warning");
        var empty = new RoomInput { Volume = 50 };
        Check(Calculator.Analyse(empty, lib, crit, opt).Warnings.Count > 0, "empty room warning, no crash");

        // --- Ray tracing engine (geometric acoustics) in a 10 x 8 x 3 m box
        {
            RayScene sc; Vec3 src;
            double eyr = 0.161 * 240 / (-268 * Math.Log(0.8)), sab = 0.161 * 240 / (268 * 0.2);
            var rr = RayBox(0.2, 1.0, 20000, false, out sc, out src);
            Near(sc.Volume, 240, 1e-6, "ray scene volume");
            Near(sc.TotalArea, 268, 1e-6, "ray scene area");
            Near(Avg(rr, r => r.EDT[3]), eyr, 0.08 * eyr, "diffuse box EDT agrees with Eyring (8%)");
            Near(Avg(rr, r => r.T20[3]), eyr, 0.10 * eyr, "diffuse box T20 agrees with Eyring (10%)");
            Near(Avg(rr, r => r.T30[3]), eyr, 0.12 * eyr, "diffuse box T30 agrees with Eyring (12%)");
            double gAvg = 10 * Math.Log10(Avg(rr, r => Math.Pow(10, r.G[3] / 10)));
            double gExp = 10 * Math.Log10(Avg(rr, r => 100 / (r.Distance * r.Distance) + 5027 / (-268 * Math.Log(0.8))));
            Near(gAvg, gExp, 0.7, "sound strength G agrees with direct + diffuse theory (0.7 dB)");
            Near(Avg(rr, r => r.Lp[3]) - 94, Avg(rr, r => r.G[3]) - 31, 0.3, "Lp = Lw + G - 31 for each receiver");
            Check(Avg(rr, r => r.T30[0]) > 0 && !double.IsNaN(Avg(rr, r => r.BassRatio)), "bass ratio computed");
            Near(Avg(rr, r => r.BassRatio), 1.0, 0.1, "flat absorption gives bass ratio near 1");
            Near(Avg(rr, r => r.Ts[3]), eyr / 13.8 * 1000, 0.25 * eyr / 13.8 * 1000, "centre time about T/13.8");

            // a more absorbent room is nearer to Eyring than to Sabine
            double eyr5 = 0.161 * 240 / (-268 * Math.Log(0.5)), sab5 = 0.161 * 240 / (268 * 0.5);
            var r5 = RayBox(0.5, 1.0, 20000, false, out sc, out src);
            double edt5 = Avg(r5, r => r.EDT[3]);
            // Geometric acoustics with a spread of free-path lengths lies between Eyring and Sabine at high absorption.
            Check(edt5 > 0.9 * eyr5 && edt5 < 1.1 * sab5, "alpha 0.5: EDT between Eyring and Sabine (got " + edt5.ToString("0.000") + ", Eyring " + eyr5.ToString("0.000") + ", Sabine " + sab5.ToString("0.000") + ")");
            Check(Avg(r5, r => r.T20[3]) < Avg(rr, r => r.T20[3]), "changing the material to a more absorbent one shortens T20");
            Check(Avg(r5, r => r.C80[3]) > Avg(rr, r => r.C80[3]), "more absorbent room has higher C80");
            Check(Avg(r5, r => r.D50[3]) > Avg(rr, r => r.D50[3]), "more absorbent room has higher D50");
            Check(Avg(r5, r => r.Sti) > Avg(rr, r => r.Sti), "more absorbent room has higher STI");

            // scattering 0.2 (mostly specular) still conserves the level
            var rs = RayBox(0.2, 0.2, 20000, false, out sc, out src);
            Near(10 * Math.Log10(Avg(rs, r => Math.Pow(10, r.G[3] / 10))), gExp, 1.0, "specular-dominated box keeps G within 1 dB");

            // same seed, same answer
            var rr2 = RayBox(0.2, 1.0, 20000, false, out sc, out src);
            Near(rr2[0].T30[3], rr[0].T30[3], 1e-12, "ray trace is repeatable for a fixed seed");

            // air absorption shortens the 4 kHz decay and lowers the level
            var air = RayBox(0.2, 1.0, 20000, true, out sc, out src);
            Check(Avg(air, r => r.T20[5]) < Avg(rr, r => r.T20[5]) - 0.01, "air absorption shortens T20 at 4 kHz");
            Near(Avg(air, r => r.T20[2]), Avg(rr, r => r.T20[2]), 0.04, "air absorption barely changes 500 Hz");

            // free field (alpha 1): level = direct only, 6 dB per doubling, clarity very high
            var ff = RayBox(1.0, 0.0, 4000, false, out sc, out src);
            foreach (var r in ff)
            {
                Near(r.G[3], 10 * Math.Log10(100 / (r.Distance * r.Distance)), 0.05, "free-field G follows inverse square at " + r.Distance.ToString("0.0") + " m");
                Check(r.C50[3] > 30 && r.D50[3] > 0.99, "free field clarity very high");
            }
            Check(Avg(ff, r => r.Sti) > 0.95, "free field STI above 0.95 (got " + Avg(ff, r => r.Sti).ToString("0.000") + ")");

            // first reflection timing: the floor reflection is the earliest for source (2,4,1.5) -> receiver (6,4,1.2)
            var one = RayEngine.FirstOrder(sc, new Vec3(2, 4, 1.5), new Vec3(6, 4, 1.2));
            Check(one.Count == 6, "six first-order reflections in a shoebox, got " + one.Count);
            Near(one[0].DelayMs, (Math.Sqrt(16 + 2.7 * 2.7) - Math.Sqrt(16 + 0.09)) / 343.0 * 1000, 0.01, "first reflection delay (floor) matches geometry");
            Check(one[0].Surface == "Floor", "earliest reflection is the floor");

            // diffuse-field STI from the simulation is in the same range as the simple formula-based STI
            var tr = RayBox(0.2, 1.0, 20000, false, out sc, out src);
            double[] T7 = new double[7], A7 = new double[7];
            for (int k = 0; k < 7; k++) { T7[k] = eyr; A7[k] = -268 * Math.Log(0.8); }
            double stiAvg = Avg(tr, r => r.Sti), stiFormula = Avg(tr, r => Sti.Compute(T7, A7, r.Distance, 1.0, null));
            Near(stiAvg, stiFormula, 0.08, "ray STI within 0.08 of formula STI (ray " + stiAvg.ToString("0.00") + ", formula " + stiFormula.ToString("0.00") + ")");

            // grid and inside test
            Check(sc.IsInside(new Vec3(5, 4, 1.5)) && !sc.IsInside(new Vec3(11, 4, 1.5)) && !sc.IsInside(new Vec3(5, 4, 3.5)), "inside test");
            Near(RayEngine.GridPoints(sc, 1.2, 1.0, 0.4).Count, 80, 0, "heat map grid covers the floor (80 points)");

            // an L-shaped room: volume and inside test
            var lm = new RayMaterial { Alpha = new[] { .2, .2, .2, .2, .2, .2 } };
            var L = new RayScene(); int mi = L.AddMaterial(lm);
            Vec3[] poly = { new Vec3(0, 0, 0), new Vec3(6, 0, 0), new Vec3(6, 3, 0), new Vec3(3, 3, 0), new Vec3(3, 6, 0), new Vec3(0, 6, 0) };
            double h = 2.5;
            // floor and ceiling as fans from vertex 0 would fail for concave shapes; split into two rectangles
            L.AddQuad(new Vec3(0, 0, 0), new Vec3(6, 0, 0), new Vec3(6, 3, 0), new Vec3(0, 3, 0), mi, "Floor");
            L.AddQuad(new Vec3(0, 3, 0), new Vec3(3, 3, 0), new Vec3(3, 6, 0), new Vec3(0, 6, 0), mi, "Floor");
            L.AddQuad(new Vec3(0, 0, h), new Vec3(6, 0, h), new Vec3(6, 3, h), new Vec3(0, 3, h), mi, "Ceiling");
            L.AddQuad(new Vec3(0, 3, h), new Vec3(3, 3, h), new Vec3(3, 6, h), new Vec3(0, 6, h), mi, "Ceiling");
            for (int i = 0; i < poly.Length; i++)
            {
                Vec3 a = poly[i], b = poly[(i + 1) % poly.Length];
                L.AddQuad(a, b, new Vec3(b.X, b.Y, h), new Vec3(a.X, a.Y, h), mi, "Wall");
            }
            L.Finish();
            Near(L.Volume, 27 * h, 1e-6, "L-shaped room volume");
            Check(L.IsInside(new Vec3(1, 5, 1)) && !L.IsInside(new Vec3(5, 5, 1)), "L-shaped inside test");
            var lr = RayEngine.Run(L, new Vec3(1, 1, 1.5), new List<Vec3> { new Vec3(1, 5, 1.2), new Vec3(5, 1, 1.2) }, new RayOptions { Rays = 5000, Air = false }, null);
            Check(lr[0].T20[3] > 0.3 && lr[0].T20[3] < 1.5, "L-shaped room gives a sensible T20 (" + lr[0].T20[3].ToString("0.00") + ")");

            // Schroeder analysis on a synthetic exponential decay with T = 1.0 s
            double dtt = 0.001; var ex = new double[3000];
            for (int i = 0; i < ex.Length; i++) ex[i] = Math.Exp(-13.8155 * (i + 0.5) * dtt / 1.0);
            Near(RayMetrics.Decay(ex, dtt, -5, -25), 1.0, 0.01, "T20 of a synthetic decay");
            Near(RayMetrics.Decay(ex, dtt, -5, -35), 1.0, 0.01, "T30 of a synthetic decay");
            Near(RayMetrics.Decay(ex, dtt, 0, -10), 1.0, 0.02, "EDT of a synthetic decay");
        }

        // --- Extras (furniture, people, panels) and non-rectangular rooms in the ray model
        {
            RayScene sc; Vec3 src;
            double S = 268, Aey = -S * Math.Log(0.8);
            RayBox(0.2, 1.0, 100, false, out sc, out src);
            var libx = MaterialLibrary.Default();
            // 40 seated people + 10 m2 of panel on top of the walls
            var lines = new List<ManualSurface>
            {
                new ManualSurface { Zone = "Object", MaterialId = "person_seated", Area = 40 },
                new ManualSurface { Zone = "Object", MaterialId = "wall_absorber", Area = 10 }
            };
            sc.Groups.Add(new RayGroup { Zone = "Floor", LibraryId = "flat20", Area = 80 });
            libx.Items.Add(new AcousticMaterial("flat20", "Flat 0.2", "Test", new[] { .2, .2, .2, .2, .2, .2 }, ""));
            sc.SetExtras(lines, libx, 0);
            double expect500 = 40 * libx.Find("person_seated").Alpha[2] + 10 * libx.Find("wall_absorber").Alpha[2];
            Near(sc.ExtraSabins[2], expect500, 1e-9, "people and panel lines become extra sabins");
            // replacing line only counts the difference to the zone average (alpha 0.2 floor)
            sc.SetExtras(new List<ManualSurface> { new ManualSurface { Zone = "Floor", MaterialId = "wall_absorber", Area = 10, Deduct = true } }, libx, 0);
            Near(sc.ExtraSabins[2], 10 * (libx.Find("wall_absorber").Alpha[2] - 0.2), 1e-9, "replacing line counts only the difference");
            sc.SetExtras(new List<ManualSurface>(), libx, 0.5);
            Near(sc.ExtraSabins[2], 80 * 0.5 * libx.Find("furnishings").Alpha[2], 1e-9, "furnishings allowance uses the floor area");

            // 20 sabins of extra absorption in the 10 x 8 x 3 box: decay follows Eyring with the extra added
            var m = new RayMaterial { Alpha = new[] { .2, .2, .2, .2, .2, .2 }, Scatter = 1.0 };
            var bx = RayScene.Shoebox(10, 8, 3, m, m, m);
            bx.ExtraSabins = new[] { 20.0, 20, 20, 20, 20, 20 };
            var rx = new List<Vec3>(); var rnd = new Random(5);
            for (int i = 0; i < 12; i++) rx.Add(new Vec3(1 + 8 * rnd.NextDouble(), 1 + 6 * rnd.NextDouble(), 1.2));
            var withX = RayEngine.Run(bx, new Vec3(2, 4, 1.5), rx, new RayOptions { Rays = 20000, Air = false }, null);
            double tx = 0.161 * 240 / (Aey + 20), t0 = 0.161 * 240 / Aey;
            Near(Avg(withX, r => r.EDT[3]), tx, 0.10 * tx, "extra absorption shortens EDT as Eyring predicts (10%)");
            Check(Avg(withX, r => r.EDT[3]) < 0.85 * t0, "extra absorption clearly shortens the decay");
            Near(Avg(withX, r => r.T20[3]), tx, 0.12 * tx, "extra absorption: T20 within 12% of Eyring");
        }
        {
            // L-shaped room, alpha 0.2, fully diffuse: Eyring T = 0.161 V / (-S ln(1-a))
            var lm = new RayMaterial { Alpha = new[] { .2, .2, .2, .2, .2, .2 }, Scatter = 1.0 };
            var L = new RayScene(); int mi = L.AddMaterial(lm); double h = 2.5;
            Vec3[] poly = { new Vec3(0, 0, 0), new Vec3(6, 0, 0), new Vec3(6, 3, 0), new Vec3(3, 3, 0), new Vec3(3, 6, 0), new Vec3(0, 6, 0) };
            L.AddQuad(new Vec3(0, 0, 0), new Vec3(6, 0, 0), new Vec3(6, 3, 0), new Vec3(0, 3, 0), mi, "Floor");
            L.AddQuad(new Vec3(0, 3, 0), new Vec3(3, 3, 0), new Vec3(3, 6, 0), new Vec3(0, 6, 0), mi, "Floor");
            L.AddQuad(new Vec3(0, 0, h), new Vec3(6, 0, h), new Vec3(6, 3, h), new Vec3(0, 3, h), mi, "Ceiling");
            L.AddQuad(new Vec3(0, 3, h), new Vec3(3, 3, h), new Vec3(3, 6, h), new Vec3(0, 6, h), mi, "Ceiling");
            for (int i = 0; i < poly.Length; i++) { Vec3 a = poly[i], b = poly[(i + 1) % poly.Length]; L.AddQuad(a, b, new Vec3(b.X, b.Y, h), new Vec3(a.X, a.Y, h), mi, "Wall"); }
            L.Finish();
            double S = L.TotalArea, V = L.Volume, eyr = 0.161 * V / (-S * Math.Log(0.8));
            var rx = new List<Vec3> { new Vec3(1, 5, 1.2), new Vec3(2, 4.5, 1.2), new Vec3(5, 1, 1.2), new Vec3(4, 2, 1.2), new Vec3(1, 1, 1.2), new Vec3(2.5, 2, 1.2) };
            var lr = RayEngine.Run(L, new Vec3(1, 5.5, 1.5), rx, new RayOptions { Rays = 20000, Air = false }, null);
            Near(Avg(lr, r => r.EDT[3]), eyr, 0.15 * eyr, "L-shaped room EDT within 15% of Eyring (got " + Avg(lr, r => r.EDT[3]).ToString("0.000") + ", Eyring " + eyr.ToString("0.000") + ")");
            Near(Avg(lr, r => r.T20[3]), eyr, 0.15 * eyr, "L-shaped room T20 within 15% of Eyring");
            Check(lr[0].DirectVisible && !lr[2].DirectVisible, "receiver round the corner has no line of sight");
            Check(lr[2].C50[3] < lr[1].C50[3] - 3, "no line of sight gives lower clarity than a visible position at similar distance");
            Check(lr[2].Sti < lr[1].Sti, "no line of sight gives lower STI");
        }

        Console.WriteLine(pass + " passed, " + fail + " failed");
        return fail == 0 ? 0 : 1;
    }
}
