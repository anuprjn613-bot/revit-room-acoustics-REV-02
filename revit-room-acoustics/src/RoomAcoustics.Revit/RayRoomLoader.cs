using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RoomAcoustics.Core;

namespace RoomAcoustics.Revit
{
    public class RoomRef
    {
        public long Id;
        public string Label;
        public string Key;   // room number (or name), the key used by the Extra surfaces lines
        public override string ToString() { return Label; }
    }

    /// <summary>Reads Revit rooms into a triangulated RayScene (metres, origin at the room's bounding-box corner).</summary>
    public static class RayRoomLoader
    {
        const double Ft = 0.3048;

        public static List<RoomRef> ListRooms(Document doc)
        {
            var list = new List<RoomRef>();
            var rooms = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Cast<Room>();
            foreach (Room r in rooms)
            {
                if (r.Area <= 0) continue;
                string name = r.get_Parameter(BuiltInParameter.ROOM_NAME) != null ? r.get_Parameter(BuiltInParameter.ROOM_NAME).AsString() : "";
                string lvl = r.Level != null ? r.Level.Name : "";
                list.Add(new RoomRef { Id = r.Id.Value, Key = string.IsNullOrEmpty(r.Number) ? (name ?? "") : r.Number, Label = (r.Number ?? "") + " - " + name + " (" + lvl + ")" });
            }
            return list.OrderBy(x => x.Label).ToList();
        }

        public static RayScene Load(Document doc, CriteriaSet criteria, MaterialLibrary lib, long roomId, double scatter, List<string> notes)
        {
            var room = doc.GetElement(new ElementId(roomId)) as Room;
            if (room == null) throw new InvalidOperationException("Room not found.");
            var ex = new RoomExtractor(doc, criteria);
            return ex.BuildRayScene(room, lib, scatter, notes);
        }
    }
}
