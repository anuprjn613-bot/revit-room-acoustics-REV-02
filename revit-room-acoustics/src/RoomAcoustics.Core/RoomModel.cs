using System.Collections.Generic;

namespace RoomAcoustics.Core
{
    /// <summary>One bounding surface (or added absorber) of a room.</summary>
    public class Surface
    {
        public string Label;        // e.g. "Wall - Basic Wall: Interior 100"
        public string SourceName;   // Revit material name the id was derived from
        public string MaterialId;   // library id (set by MaterialLibrary.Resolve)
        public string FallbackId;   // library id to use when SourceName matches nothing
        public double Area;         // m2
        public bool IsAdded;        // true for furnishings / seating (not part of the bounding envelope)
        public string Zone = "";    // "Floor", "Wall", "Ceiling" or "Object"; empty when unknown
        public bool Matched = true; // false when MaterialId came from a category fallback
    }

    /// <summary>Everything the calculator needs to know about one room. Units: metres, m2, m3.</summary>
    public class RoomInput
    {
        public long ElementId;
        public string Number = "";
        public string Name = "";
        public string Level = "";
        public string RoomTypeKey = "";
        public double Volume;
        public double FloorArea;
        public List<Surface> Surfaces = new List<Surface>();
        public List<string> Notes = new List<string>();
        /// <summary>Extra surface lines typed in by the user (panels, baffles, furniture, glass...). Kept apart from the Revit extraction so a re-analyse does not lose them.</summary>
        public List<ManualSurface> Manual = new List<ManualSurface>();

        public double EnvelopeArea
        {
            get { double s = 0; foreach (var x in Surfaces) if (!x.IsAdded) s += x.Area; return s; }
        }
    }

    public enum Formula { Sabine, Eyring }

    public class CalcOptions
    {
        public bool IncludeAir = true;
        public Formula Formula = Formula.Sabine;
        /// <summary>Which bands make up the single "mid" RT used for the criterion. Default 500 Hz + 1 kHz; the RT_2928 sheet uses 500 Hz to 2 kHz.</summary>
        public MidDefinition Mid = MidDefinition.Mean500And1k;
        /// <summary>Furnishings allowance as a fraction of floor area (0 to 1+). 0 disables.</summary>
        public double FurnishingsFraction = 0.0;
        // Speech intelligibility inputs
        public double SourceReceiverDistance = 4.0; // m
        public double SourceDirectivityQ = 2.0;
        /// <summary>Signal-to-noise ratio per octave 125..8k (7 values) in dB, or null for noise-free.</summary>
        public double[] SnrDb = null;
    }

    public class MaterialBreakdown
    {
        public string MaterialId;
        public string MaterialName;
        public double Area;
        public double[] Sabins = new double[Bands.Count]; // alpha * S per band
    }

    public class RoomResult
    {
        public RoomInput Room;
        public double TotalArea;                 // envelope + added areas used in the sum
        public double[] AbsorptionSabins = new double[Bands.Count]; // A incl. surfaces (no air)
        public double[] MeanAlpha = new double[Bands.Count];
        public double[] Sabine = new double[Bands.Count];
        public double[] Eyring = new double[Bands.Count];
        public double[] Selected = new double[Bands.Count];  // per CalcOptions.Formula
        public double MidSabine, MidEyring, MidSelected;
        public double LowToMidRatio;             // RT(125)/RTmid, selected formula
        public RoomTypeCriteria Criteria;        // may be null
        public string Status = "No criterion";   // Pass / Too live / Too dead / No criterion
        public double AdditionalSabinsToMax;
        public double AbsorptionChangeSabins;    // + add / - remove mid-band absorption to reach the nearest target limit (0 when passing); uses the selected formula     // extra mid-freq absorption needed to reach the max, 0 if none
        public double CriticalDistance;          // m, mid-freq
        public double Sti = double.NaN;
        public string StiRating = "";
        public List<MaterialBreakdown> Breakdown = new List<MaterialBreakdown>();
        public List<string> Warnings = new List<string>();
    }
}
