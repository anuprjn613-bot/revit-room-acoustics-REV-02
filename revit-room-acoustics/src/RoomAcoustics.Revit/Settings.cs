using System;
using System.IO;
using RoomAcoustics.Core;

namespace RoomAcoustics.Revit
{
    /// <summary>User-editable libraries kept in %APPDATA%\RoomAcoustics so they survive add-in updates.</summary>
    public static class Settings
    {
        public static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RoomAcoustics");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string MaterialsPath { get { return Path.Combine(Dir, "materials.csv"); } }
        public static string CriteriaPath { get { return Path.Combine(Dir, "criteria.csv"); } }
        public static string ManualPath { get { return Path.Combine(Dir, "manual_surfaces.csv"); } }
        public static string MapPath { get { return Path.Combine(Dir, "material_map.csv"); } }

        public static MaterialLibrary LoadLibrary()
        {
            if (!File.Exists(MaterialsPath)) MaterialLibrary.Default().SaveCsv(MaterialsPath);
            MaterialLibrary lib;
            try { lib = MaterialLibrary.LoadCsv(MaterialsPath); }
            catch { lib = MaterialLibrary.Default(); }
            // Guarantee the ids the extractor falls back to always exist.
            var def = MaterialLibrary.Default();
            foreach (var m in def.Items) if (lib.Find(m.Id) == null) lib.Items.Add(m);
            lib.LoadMap(MapPath);
            return lib;
        }

        public static CriteriaSet LoadCriteria()
        {
            if (!File.Exists(CriteriaPath)) CriteriaSet.Default().SaveCsv(CriteriaPath);
            try { return CriteriaSet.LoadCsv(CriteriaPath); }
            catch { return CriteriaSet.Default(); }
        }
    }
}
