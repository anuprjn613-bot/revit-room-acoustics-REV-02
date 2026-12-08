using System;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace RoomAcoustics.Revit
{
    public class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            const string tab = "Acoustics";
            try { app.CreateRibbonTab(tab); } catch { /* tab already exists */ }
            RibbonPanel panel = app.CreateRibbonPanel(tab, "Room acoustics");
            string asm = Assembly.GetExecutingAssembly().Location;
            var btn = new PushButtonData("RoomAcousticsAnalyse", "Room\nAcoustics", asm,
                typeof(AnalyseCommand).FullName)
            {
                ToolTip = "Calculate RT60 (Sabine / Eyring), compare with targets, estimate STI, and write results to room parameters."
            };
            panel.AddItem(btn);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) { return Result.Succeeded; }
    }
}
