using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RoomAcoustics.Core;
using Surface = RoomAcoustics.Core.Surface;

namespace RoomAcoustics.Revit
{
    /// <summary>
    /// Reads a Revit Room into a RoomInput (metric units) using SpatialElementGeometryCalculator,
    /// which returns each bounding element's sub-face of the room envelope.
    /// </summary>
    public class RoomExtractor
    {
        const double Ft = 0.3048, Ft2 = Ft * Ft, Ft3 = Ft * Ft * Ft;

        readonly Document _doc;
        readonly SpatialElementGeometryCalculator _calc;
        readonly CriteriaSet _criteria;

        public RoomExtractor(Document doc, CriteriaSet criteria)
        {
            _doc = doc;
            _criteria = criteria;
            var opts = new SpatialElementBoundaryOptions
            {
                SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
            };
            _calc = new SpatialElementGeometryCalculator(doc, opts);
        }

        /// <summary>Floor / Ceiling / Wall from the face normal (room solid faces point out of the room: up = ceiling, down = floor).</summary>
        static string ZoneOf(XYZ n)
        {
            return n.Z > 0.5 ? "Ceiling" : (n.Z < -0.5 ? "Floor" : "Wall");
        }

        public RoomInput Extract(Room room)
        {
            var input = new RoomInput
            {
                ElementId = room.Id.Value,
                Number = room.Number ?? "",
                Name = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "",
                Level = room.Level != null ? room.Level.Name : "",
                FloorArea = room.Area * Ft2
            };

            Parameter typeParam = room.LookupParameter(ParameterWriter.RoomTypeName);
            string saved = typeParam != null ? typeParam.AsString() : null;
            input.RoomTypeKey = !string.IsNullOrEmpty(saved) && _criteria.Find(saved) != null
                ? saved : _criteria.Guess(input.Name);

            SpatialElementGeometryResults results;
            try { results = _calc.CalculateSpatialElementGeometry(room); }
            catch (Exception ex)
            {
                input.Notes.Add("Geometry calculation failed: " + ex.Message);
                return input;
            }

            Solid solid = results.GetGeometry();
            input.Volume = solid.Volume * Ft3;
            if (room.Volume > 0 && Math.Abs(room.Volume * Ft3 - input.Volume) > 0.02 * input.Volume)
                input.Notes.Add("Room.Volume and computed solid volume differ by more than 2 percent.");

            double assignedTotal = 0;
            var merged = new Dictionary<string, Surface>();

            foreach (Face face in solid.Faces)
            {
                XYZ n = FaceNormal(face);
                double faceArea = face.Area * Ft2;
                double assigned = 0;
                IList<SpatialElementBoundarySubface> subs = results.GetBoundaryFaceInfo(face);
                foreach (SpatialElementBoundarySubface sub in subs)
                {
                    double a = sub.GetSubface().Area * Ft2;
                    if (a <= 1e-6) continue;
                    assigned += a;
                    Element el; Document owner;
                    ResolveElement(sub.SpatialBoundaryElement, out el, out owner);
                    string cat, typeName, matName, fallback;
                    Describe(owner, el, sub.GetBoundingElementFace(), n, out cat, out typeName, out matName, out fallback);
                    string label = cat + (typeName.Length > 0 ? ": " + typeName : "");
                    string zone = ZoneOf(n);
                    string key = label + "|" + matName + "|" + fallback + "|" + zone;
                    Surface s;
                    if (!merged.TryGetValue(key, out s))
                    {
                        s = new Surface { Label = label, SourceName = matName, FallbackId = fallback, Zone = ZoneOf(n) };
                        merged[key] = s; input.Surfaces.Add(s);
                    }
                    s.Area += a;
                }
                assignedTotal += assigned;
                double left = faceArea - assigned;
                if (left > 0.05)
                {
                    string fb = n.Z > 0.5 ? MaterialLibrary.FallbackCeiling : (n.Z < -0.5 ? MaterialLibrary.FallbackFloor : MaterialLibrary.FallbackWall);
                    string key = "Unbounded|" + fb + "|" + ZoneOf(n);
                    Surface s;
                    if (!merged.TryGetValue(key, out s))
                    {
                        s = new Surface { Label = "Unbounded face (no bounding element, default assumed)", SourceName = "", FallbackId = fb, Zone = ZoneOf(n) };
                        merged[key] = s; input.Surfaces.Add(s);
                    }
                    s.Area += left;
                }
            }

            double envelope = solid.SurfaceArea * Ft2;
            if (envelope > 0 && assignedTotal < 0.9 * envelope)
                input.Notes.Add(string.Format("Only {0:0}% of the room envelope area was attributed to bounding elements; the rest uses defaults.", 100 * assignedTotal / envelope));
            return input;
        }


        /// <summary>
        /// Triangulated room envelope for ray tracing. Where the bounding-element sub-faces cover the room face
        /// (97 percent or more) each sub-face is used, so doors and windows keep their own material. Otherwise the
        /// room face is used with the material of its largest sub-face (or a default from the face direction).
        /// </summary>
        public RayScene BuildRayScene(Room room, MaterialLibrary lib, double scatter, List<string> notes)
        {
            SpatialElementGeometryResults results = _calc.CalculateSpatialElementGeometry(room);
            Solid solid = results.GetGeometry();
            var raw = new List<XYZ[]>();
            var rawGroup = new List<int>();
            var groups = new List<RayGroup>();
            var index = new Dictionary<string, int>();
            int fallbackFaces = 0;

            foreach (Face face in solid.Faces)
            {
                XYZ n = FaceNormal(face);
                double faceArea = face.Area * Ft2;
                IList<SpatialElementBoundarySubface> subs = results.GetBoundaryFaceInfo(face);
                double covered = 0;
                foreach (SpatialElementBoundarySubface sub in subs) covered += sub.GetSubface().Area * Ft2;

                if (subs.Count > 0 && covered >= 0.97 * faceArea)
                {
                    foreach (SpatialElementBoundarySubface sub in subs)
                    {
                        if (sub.GetSubface().Area * Ft2 <= 1e-6) continue;
                        int g = GroupFor(sub, n, lib, groups, index);
                        AddMesh(sub.GetSubface(), g, raw, rawGroup);
                    }
                }
                else
                {
                    fallbackFaces++;
                    SpatialElementBoundarySubface best = null; double bestA = 0;
                    foreach (SpatialElementBoundarySubface sub in subs)
                    {
                        double a = sub.GetSubface().Area;
                        if (a > bestA) { bestA = a; best = sub; }
                    }
                    int g = best != null ? GroupFor(best, n, lib, groups, index) : DefaultGroup(n, lib, groups, index);
                    AddMesh(face, g, raw, rawGroup);
                }
            }
            if (fallbackFaces > 0)
                notes.Add(fallbackFaces + " room face(s) are not fully covered by bounding elements; they use the main bounding material or a default.");
            if (raw.Count == 0) throw new InvalidOperationException("The room has no usable geometry.");

            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            foreach (XYZ[] t in raw) foreach (XYZ p in t)
            { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); minZ = Math.Min(minZ, p.Z); }

            var scene = new RayScene { Origin = new Vec3(minX * Ft, minY * Ft, minZ * Ft) };
            foreach (RayGroup g in groups)
            {
                scene.Groups.Add(g);
                scene.AddMaterial(new RayMaterial { Id = g.LibraryId, Scatter = scatter });
            }
            for (int i = 0; i < raw.Count; i++)
            {
                XYZ[] t = raw[i];
                scene.AddTriangle(ToLocal(t[0], minX, minY, minZ), ToLocal(t[1], minX, minY, minZ), ToLocal(t[2], minX, minY, minZ),
                                  rawGroup[i], groups[rawGroup[i]].Label);
            }
            foreach (Tri t in scene.Tris) groups[t.Mat].Area += t.Area;
            scene.Finish();
            scene.ApplyLibrary(lib, scatter);
            return scene;
        }

        static Vec3 ToLocal(XYZ p, double minX, double minY, double minZ)
        {
            return new Vec3((p.X - minX) * Ft, (p.Y - minY) * Ft, (p.Z - minZ) * Ft);
        }

        static void AddMesh(Face face, int group, List<XYZ[]> raw, List<int> rawGroup)
        {
            Mesh mesh = face.Triangulate();
            if (mesh == null) return;
            for (int i = 0; i < mesh.NumTriangles; i++)
            {
                MeshTriangle mt = mesh.get_Triangle(i);
                raw.Add(new XYZ[] { mt.get_Vertex(0), mt.get_Vertex(1), mt.get_Vertex(2) });
                rawGroup.Add(group);
            }
        }

        int GroupFor(SpatialElementBoundarySubface sub, XYZ n, MaterialLibrary lib, List<RayGroup> groups, Dictionary<string, int> index)
        {
            Element el; Document owner;
            ResolveElement(sub.SpatialBoundaryElement, out el, out owner);
            string cat, typeName, matName, fallback;
            Describe(owner, el, sub.GetBoundingElementFace(), n, out cat, out typeName, out matName, out fallback);
            string label = cat + (typeName.Length > 0 ? ": " + typeName : "");
            string zone = ZoneOf(n);
            string key = label + "|" + matName + "|" + fallback + "|" + zone;
            int g;
            if (index.TryGetValue(key, out g)) return g;
            bool matched;
            string id = lib.Match(matName, fallback, out matched);
            groups.Add(new RayGroup { Label = label + " (" + zone + ")", SourceName = matName, Zone = zone, LibraryId = id, Matched = matched });
            index[key] = groups.Count - 1;
            return groups.Count - 1;
        }

        int DefaultGroup(XYZ n, MaterialLibrary lib, List<RayGroup> groups, Dictionary<string, int> index)
        {
            string fb = FallbackFromNormal(n), zone = ZoneOf(n);
            string key = "Default|" + fb + "|" + zone;
            int g;
            if (index.TryGetValue(key, out g)) return g;
            groups.Add(new RayGroup { Label = "Unbounded face, default (" + zone + ")", SourceName = "", Zone = zone, LibraryId = fb, Matched = false });
            index[key] = groups.Count - 1;
            return groups.Count - 1;
        }

        static XYZ FaceNormal(Face f)
        {
            try
            {
                var pf = f as PlanarFace;
                if (pf != null) return pf.FaceNormal;
                BoundingBoxUV bb = f.GetBoundingBox();
                return f.ComputeNormal((bb.Min + bb.Max) * 0.5);
            }
            catch { return XYZ.BasisX; }
        }

        void ResolveElement(LinkElementId id, out Element el, out Document owner)
        {
            owner = _doc; el = null;
            if (id.HostElementId != ElementId.InvalidElementId) { el = _doc.GetElement(id.HostElementId); return; }
            var link = _doc.GetElement(id.LinkInstanceId) as RevitLinkInstance;
            Document ld = link != null ? link.GetLinkDocument() : null;
            if (ld != null) { owner = ld; el = ld.GetElement(id.LinkedElementId); }
        }

        /// <summary>
        /// Work out a label and the best material name for the element face the room sees.
        /// Priority: face material, then the room-side layer of the compound structure, then type name.
        /// </summary>
        void Describe(Document d, Element el, Face boundFace, XYZ outN,
                      out string cat, out string typeName, out string matName, out string fallback)
        {
            cat = "Element"; typeName = ""; matName = ""; fallback = MaterialLibrary.FallbackWall;
            if (el == null) { fallback = FallbackFromNormal(outN); return; }

            cat = el.Category != null ? el.Category.Name : "Element";
            ElementType et = d.GetElement(el.GetTypeId()) as ElementType;
            typeName = et != null ? et.Name : el.Name;

            BuiltInCategory bic = el.Category != null ? (BuiltInCategory)(int)el.Category.Id.Value : BuiltInCategory.INVALID;
            switch (bic)
            {
                case BuiltInCategory.OST_Doors: fallback = MaterialLibrary.FallbackDoor; break;
                case BuiltInCategory.OST_Windows:
                case BuiltInCategory.OST_CurtainWallPanels: fallback = MaterialLibrary.FallbackWindow; break;
                case BuiltInCategory.OST_Floors: fallback = MaterialLibrary.FallbackFloor; break;
                case BuiltInCategory.OST_Ceilings:
                case BuiltInCategory.OST_Roofs: fallback = MaterialLibrary.FallbackCeiling; break;
                case BuiltInCategory.OST_Walls: fallback = MaterialLibrary.FallbackWall; break;
                default: fallback = FallbackFromNormal(outN); break;
            }

            // 1. material on the bounding face itself
            try
            {
                if (boundFace != null && boundFace.MaterialElementId != ElementId.InvalidElementId)
                {
                    var m = d.GetElement(boundFace.MaterialElementId) as Material;
                    if (m != null) { matName = m.Name; return; }
                }
            }
            catch { /* fall through */ }

            // 2. compound structure layer on the room side
            var host = et as HostObjAttributes;
            CompoundStructure cs = host != null ? host.GetCompoundStructure() : null;
            if (cs != null)
            {
                IList<CompoundStructureLayer> layers = cs.GetLayers();
                bool lastFirst; // true = iterate from last layer inward
                var wall = el as Wall;
                if (wall != null) lastFirst = outN.DotProduct(wall.Orientation) > 0;   // room on interior side
                else lastFirst = outN.Z > 0;                                             // underside of a floor/roof above
                IEnumerable<CompoundStructureLayer> order = lastFirst ? layers.Reverse() : layers;
                foreach (var l in order)
                {
                    if (l.MaterialId == ElementId.InvalidElementId || l.Width < 1e-6) continue;
                    if (l.Function == MaterialFunctionAssignment.Membrane) continue;
                    var m = d.GetElement(l.MaterialId) as Material;
                    if (m != null) { matName = m.Name; return; }
                }
            }

            // 3. materials used by a family instance, else the type name
            var fi = el as FamilyInstance;
            if (fi != null)
            {
                foreach (ElementId id in fi.GetMaterialIds(false))
                {
                    var m = d.GetElement(id) as Material;
                    if (m != null) { matName = m.Name; return; }
                }
            }
            matName = typeName;
        }

        static string FallbackFromNormal(XYZ n)
        {
            return n.Z > 0.5 ? MaterialLibrary.FallbackCeiling : (n.Z < -0.5 ? MaterialLibrary.FallbackFloor : MaterialLibrary.FallbackWall);
        }
    }
}
