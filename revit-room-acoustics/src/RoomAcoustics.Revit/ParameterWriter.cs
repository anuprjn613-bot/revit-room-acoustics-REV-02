using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using RoomAcoustics.Core;

namespace RoomAcoustics.Revit
{
    /// <summary>
    /// Creates (once per project) and fills instance shared parameters on Rooms.
    /// GUIDs are fixed so the parameters are identical in every project and for every user.
    /// Uses the Revit 2024 API (ForgeTypeId / GroupTypeId).
    /// </summary>
    public static class ParameterWriter
    {
        public const string RoomTypeName = "AC_RoomType";

        class Def { public string Name; public Guid Id; public bool IsText; }

        static readonly Def[] Defs =
        {
            new Def { Name = RoomTypeName,           Id = new Guid("f25dd910-7eda-4b4a-81e7-33ea5319fcb0"), IsText = true },
            new Def { Name = "AC_RT60_Mid_s",        Id = new Guid("e771abfd-caaf-483b-8f85-13ed8446e170") },
            new Def { Name = "AC_RT60_Sabine_Mid_s", Id = new Guid("886b340e-8085-46d7-9c27-38df26fd9f80") },
            new Def { Name = "AC_RT60_Eyring_Mid_s", Id = new Guid("862a84bc-f2f3-4f59-8f3b-69d25c929598") },
            new Def { Name = "AC_RT60_Target",       Id = new Guid("7190c06b-8700-4ca9-9169-8df974758c31"), IsText = true },
            new Def { Name = "AC_RT60_Status",       Id = new Guid("0b610b08-d0b7-496f-8d04-cf951e1cec98"), IsText = true },
            new Def { Name = "AC_STI",               Id = new Guid("295cc25d-5de6-4666-a8a9-1997b534fa16") },
            new Def { Name = "AC_Extra_Absorption_m2", Id = new Guid("07568fa3-31ad-43ea-9aaf-fb5ad172b7d2") },
        };

        const string GroupName = "Room Acoustics";

        /// <summary>Must be called inside an open transaction.</summary>
        public static void EnsureParameters(Document doc, Application app)
        {
            string original = app.SharedParametersFilename;
            string tmp = Path.Combine(Settings.Dir, "RoomAcoustics_SharedParameters.txt");
            if (!File.Exists(tmp))
                File.WriteAllText(tmp,
                    "# This is a Revit shared parameter file.\r\n# Do not edit manually.\r\n" +
                    "*META\tVERSION\tMINVERSION\r\nMETA\t2\t1\r\n*GROUP\tID\tNAME\r\n*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n");
            try
            {
                app.SharedParametersFilename = tmp;
                DefinitionFile file = app.OpenSharedParameterFile();
                DefinitionGroup group = file.Groups.get_Item(GroupName) ?? file.Groups.Create(GroupName);

                CategorySet cats = app.Create.NewCategorySet();
                cats.Insert(doc.Settings.Categories.get_Item(BuiltInCategory.OST_Rooms));

                foreach (Def d in Defs)
                {
                    Definition def = group.Definitions.get_Item(d.Name);
                    if (def == null)
                    {
                        var opt = new ExternalDefinitionCreationOptions(d.Name, d.IsText ? SpecTypeId.String.Text : SpecTypeId.Number)
                        {
                            GUID = d.Id, Visible = true, UserModifiable = true
                        };
                        def = group.Definitions.Create(opt);
                    }
                    if (!doc.ParameterBindings.Contains(def))
                        doc.ParameterBindings.Insert(def, app.Create.NewInstanceBinding(cats), GroupTypeId.Data);
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(original)) app.SharedParametersFilename = original;
            }
        }

        public static void Write(Document doc, Autodesk.Revit.DB.Architecture.Room room, RoomResult r)
        {
            SetText(room, RoomTypeName, r.Room.RoomTypeKey);
            SetNum(room, "AC_RT60_Mid_s", r.MidSelected);
            SetNum(room, "AC_RT60_Sabine_Mid_s", r.MidSabine);
            SetNum(room, "AC_RT60_Eyring_Mid_s", r.MidEyring);
            SetText(room, "AC_RT60_Target", r.Criteria != null ? r.Criteria.RangeText() : "");
            SetText(room, "AC_RT60_Status", r.Status);
            if (!double.IsNaN(r.Sti)) SetNum(room, "AC_STI", r.Sti);
            SetNum(room, "AC_Extra_Absorption_m2", r.AdditionalSabinsToMax);
        }

        static void SetNum(Autodesk.Revit.DB.Element e, string name, double v)
        {
            Parameter p = e.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(Math.Round(v, 3));
        }

        static void SetText(Autodesk.Revit.DB.Element e, string name, string v)
        {
            Parameter p = e.LookupParameter(name);
            if (p != null && !p.IsReadOnly) p.Set(v ?? "");
        }
    }
}
