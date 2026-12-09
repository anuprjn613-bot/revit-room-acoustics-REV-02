using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Microsoft.Win32;
using Grid = System.Windows.Controls.Grid;
using Binding = System.Windows.Data.Binding;
using Control = System.Windows.Controls.Control;
using Color = System.Windows.Media.Color;
using RoomAcoustics.Core;

namespace RoomAcoustics.Revit
{
    /// <summary>Row shown in the results grid.</summary>
    public class RoomRow
    {
        public RoomInput Input;
        public RoomResult Result;

        public string Number { get { return Input.Number; } }
        public string Name { get { return Input.Name; } }
        public string Level { get { return Input.Level; } }
        public string Volume { get { return Input.Volume.ToString("0.0"); } }
        public string Area { get { return Input.FloorArea.ToString("0.0"); } }
        public string Sabine { get { return Result.MidSabine.ToString("0.00"); } }
        public string Eyring { get { return Result.MidEyring.ToString("0.00"); } }
        public string Target { get { return Result.Criteria != null ? Result.Criteria.RangeText() : "-"; } }
        public string Status { get { return Result.Status; } }
        public string Extra { get { return Math.Abs(Result.AbsorptionChangeSabins) > 0.05 ? Result.AbsorptionChangeSabins.ToString("+0.0;-0.0") : ""; } }
        public string Sti { get { return double.IsNaN(Result.Sti) ? "" : Result.Sti.ToString("0.00") + " " + Result.StiRating; } }
        public string Flags { get { return Result.Warnings.Count + Input.Notes.Count > 0 ? (Result.Warnings.Count + Input.Notes.Count) + " note(s)" : ""; } }

        /// <summary>Bound two-way to the room type combo box.</summary>
        public string PendingTypeName { get; set; }
    }

    /// <summary>One user-typed extra surface line (panel, glass, baffles, furniture). Saved to manual_surfaces.csv.</summary>
    public class ManualRow
    {
        public string Room { get; set; }          // room number
        public string Zone { get; set; }          // Floor / Wall / Ceiling / Object
        public string Description { get; set; }
        public string Material { get; set; }      // library material NAME
        public double Area { get; set; }
        public bool Deduct { get; set; }          // takes the place of existing surface in the same zone
    }

    public class MapRow
    {
        public string RevitName { get; set; }
        public string Area { get; set; }
        public string Library { get; set; }
    }

    public class MainWindow : Window
    {
        readonly UIApplication _uiapp;
        readonly Document _doc;
        readonly MaterialLibrary _lib;
        readonly CriteriaSet _criteria;

        readonly List<RoomRow> _rows = new List<RoomRow>();
        readonly DataGrid _grid = new DataGrid();
        readonly DataGrid _mapGrid = new DataGrid();
        readonly DataGrid _manualGrid = new DataGrid();
        readonly ObservableCollection<ManualRow> _manual = new ObservableCollection<ManualRow>();
        DataGridComboBoxColumn _manualRoomCol;
        readonly TextBox _detail = new TextBox();
        readonly ComboBox _scope = new ComboBox();
        readonly ComboBox _formula = new ComboBox();
        readonly ComboBox _mid = new ComboBox();
        readonly CheckBox _air = new CheckBox { Content = "Air absorption", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        readonly TextBox _furn = new TextBox { Text = "0", Width = 40, Margin = new Thickness(4, 0, 0, 0) };
        readonly TextBox _dist = new TextBox { Text = "4", Width = 40, Margin = new Thickness(4, 0, 0, 0) };
        readonly TextBlock _status = new TextBlock { Margin = new Thickness(8, 4, 8, 4) };

        public MainWindow(UIApplication uiapp)
        {
            _uiapp = uiapp;
            _doc = uiapp.ActiveUIDocument.Document;
            _lib = Settings.LoadLibrary();
            _criteria = Settings.LoadCriteria();

            Title = "Room Acoustics";
            Width = 1200; Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            LoadManual();
            Content = BuildUi();
        }

        // ------------------------------------------------------------------ UI

        UIElement BuildUi()
        {
            var root = new DockPanel();

            var bar = new WrapPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(bar, Dock.Top);
            bar.Children.Add(new TextBlock { Text = "Rooms:", VerticalAlignment = VerticalAlignment.Center });
            _scope.ItemsSource = new[] { "Selected rooms (or all if none)", "Rooms visible in active view", "All placed rooms" };
            _scope.SelectedIndex = 0; _scope.Margin = new Thickness(4, 0, 12, 0); _scope.MinWidth = 220;
            bar.Children.Add(_scope);
            bar.Children.Add(new TextBlock { Text = "Formula:", VerticalAlignment = VerticalAlignment.Center });
            _formula.ItemsSource = new[] { "Sabine", "Eyring" };
            _formula.SelectedIndex = 0; _formula.Margin = new Thickness(4, 0, 0, 0); _formula.MinWidth = 80;
            bar.Children.Add(_formula);
            bar.Children.Add(new TextBlock { Text = "Mid RT:", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            _mid.ItemsSource = new[] { "500 + 1k Hz", "500, 1k, 2k Hz (RT sheet)" };
            _mid.SelectedIndex = 0; _mid.Margin = new Thickness(4, 0, 0, 0); _mid.MinWidth = 150;
            bar.Children.Add(_mid);
            bar.Children.Add(_air);
            bar.Children.Add(new TextBlock { Text = "Furnishings % of floor:", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(_furn);
            bar.Children.Add(new TextBlock { Text = "STI distance m:", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            bar.Children.Add(_dist);
            bar.Children.Add(Button("Analyse", (s, e) => Analyse(true)));
            bar.Children.Add(Button("Recalculate", (s, e) => Recalculate()));
            bar.Children.Add(Button("Write to Revit", (s, e) => WriteToRevit()));
            bar.Children.Add(Button("Export CSV", (s, e) => ExportCsv()));
            bar.Children.Add(Button("Edit materials", (s, e) => OpenFile(Settings.MaterialsPath)));
            bar.Children.Add(Button("Edit targets", (s, e) => OpenFile(Settings.CriteriaPath)));
            bar.Children.Add(Button("Reload libraries", (s, e) => ReloadLibraries()));
            root.Children.Add(bar);

            DockPanel.SetDock(_status, Dock.Bottom);
            _status.Text = "Choose a scope and click Analyse. Results are screening-level (diffuse-field) estimates.";
            root.Children.Add(_status);

            var tabs = new TabControl();

            // Results tab
            var resultsGrid = new Grid();
            resultsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            resultsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            ConfigureResultsGrid();
            Grid.SetRow(_grid, 0);
            resultsGrid.Children.Add(_grid);
            _detail.IsReadOnly = true; _detail.FontFamily = new FontFamily("Consolas"); _detail.FontSize = 12;
            _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            Grid.SetRow(_detail, 1);
            resultsGrid.Children.Add(_detail);
            tabs.Items.Add(new TabItem { Header = "Rooms", Content = resultsGrid });

            // Mapping tab
            ConfigureMapGrid();
            tabs.Items.Add(new TabItem { Header = "Material mapping", Content = _mapGrid });

            // Extra surfaces tab
            ConfigureManualGrid();
            var manualPanel = new DockPanel();
            var mbar = new WrapPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(mbar, Dock.Top);
            mbar.Children.Add(new TextBlock { Text = "Add panels, glass, baffles, furniture or people that are not in the Revit model. Pick the room, zone, material and area. Tick 'Replaces' to take the area out of the model surface of the same zone (like entering walls net in the Excel sheet).", TextWrapping = TextWrapping.Wrap, MaxWidth = 900, VerticalAlignment = VerticalAlignment.Center });
            mbar.Children.Add(Button("Add line", (s, e) => AddManualLine()));
            mbar.Children.Add(Button("Delete selected line", (s, e) => DeleteManualLine()));
            manualPanel.Children.Add(mbar);
            manualPanel.Children.Add(_manualGrid);
            tabs.Items.Add(new TabItem { Header = "Extra surfaces", Content = manualPanel });

            // Ray analysis tab
            var rayPanel = new RayPanel(
                () => RayRoomLoader.ListRooms(_doc),
                (id, scatter, notes) => RayRoomLoader.Load(_doc, _criteria, _lib, id, scatter, notes),
                _lib, ManualFor, SetManualLine);
            tabs.Items.Add(new TabItem { Header = "Ray analysis", Content = rayPanel });

            root.Children.Add(tabs);
            return root;
        }

        static Button Button(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
            b.Click += click;
            return b;
        }

        void ConfigureResultsGrid()
        {
            _grid.AutoGenerateColumns = false;
            _grid.CanUserAddRows = false;
            _grid.IsReadOnly = false;
            _grid.SelectionMode = DataGridSelectionMode.Single;
            _grid.SelectionChanged += (s, e) => ShowDetail();

            Action<string, string, double> col = (h, path, w) =>
                _grid.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Binding(path) { Mode = BindingMode.OneWay }, Width = w, IsReadOnly = true });
            col("No.", "Number", 60); col("Name", "Name", 160); col("Level", "Level", 80);

            var typeCol = new DataGridComboBoxColumn
            {
                Header = "Room type (editable)",
                ItemsSource = new[] { "" }.Concat(_criteria.Items.Select(c => c.Name)).ToList(),
                SelectedItemBinding = new Binding("PendingTypeName") { Mode = BindingMode.TwoWay },
                Width = 190
            };
            _grid.Columns.Add(typeCol);
            col("Vol m3", "Volume", 60); col("Floor m2", "Area", 65);
            col("RT mid Sabine", "Sabine", 90); col("RT mid Eyring", "Eyring", 90);
            col("Target", "Target", 90); col("Status", "Status", 80);
            col("Absorption change m2 (+add / -remove)", "Extra", 200); col("STI", "Sti", 100); col("Notes", "Flags", 70);

            _grid.CellEditEnding += (s, e) =>
            {
                var row = e.Row.Item as RoomRow;
                if (row == null || e.Column != typeCol) return;
                var combo = e.EditingElement as ComboBox;
                string name = combo != null ? (combo.SelectedItem as string ?? "") : "";
                var c = _criteria.Items.FirstOrDefault(x => x.Name == name);
                row.Input.RoomTypeKey = c != null ? c.Key : "";
                _grid.Dispatcher.BeginInvoke(new Action(Recalculate));
            };

            var style = new Style(typeof(DataGridRow));
            style.Setters.Add(new Setter(Control.BackgroundProperty, new Binding("Status") { Converter = new StatusBrush() }));
            _grid.RowStyle = style;
        }

        class StatusBrush : IValueConverter
        {
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c)
            {
                switch (v as string)
                {
                    case "Pass": return new SolidColorBrush(Color.FromRgb(0xE3, 0xF4, 0xE6));
                    case "Too live": return new SolidColorBrush(Color.FromRgb(0xFB, 0xE4, 0xE0));
                    case "Too dead": return new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0xD6));
                    default: return Brushes.White;
                }
            }
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) { throw new NotSupportedException(); }
        }

        void ConfigureManualGrid()
        {
            _manualGrid.AutoGenerateColumns = false;
            _manualGrid.CanUserAddRows = false;
            _manualGrid.ItemsSource = _manual;
            _manualRoomCol = new DataGridComboBoxColumn { Header = "Room no.", SelectedItemBinding = new Binding("Room"), Width = 90, ItemsSource = new List<string>() };
            _manualGrid.Columns.Add(_manualRoomCol);
            _manualGrid.Columns.Add(new DataGridComboBoxColumn { Header = "Zone", SelectedItemBinding = new Binding("Zone"), Width = 90, ItemsSource = ManualSurface.Zones });
            _manualGrid.Columns.Add(new DataGridTextColumn { Header = "Description", Binding = new Binding("Description"), Width = 220 });
            _manualGrid.Columns.Add(new DataGridComboBoxColumn { Header = "Material", SelectedItemBinding = new Binding("Material"), Width = 340, ItemsSource = _lib.Items.Select(m => m.Name).ToList() });
            _manualGrid.Columns.Add(new DataGridTextColumn { Header = "Area m2", Binding = new Binding("Area"), Width = 80 });
            _manualGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "Replaces model surface", Binding = new Binding("Deduct"), Width = 150 });
            _manualGrid.CellEditEnding += (s, e) => _manualGrid.Dispatcher.BeginInvoke(new Action(ManualChanged));
        }

        void RefreshManualRooms()
        {
            if (_manualRoomCol != null) _manualRoomCol.ItemsSource = _rows.Select(r => ManualSurface.KeyOf(r.Input)).ToList();
        }

        void AddManualLine()
        {
            var sel = _grid.SelectedItem as RoomRow;
            _manual.Add(new ManualRow
            {
                Room = sel != null ? ManualSurface.KeyOf(sel.Input) : (_rows.Count > 0 ? ManualSurface.KeyOf(_rows[0].Input) : ""),
                Zone = "Wall", Description = "", Material = _lib.Items.Count > 0 ? _lib.Items[0].Name : "", Area = 0
            });
            ManualChanged();
        }

        void DeleteManualLine()
        {
            var m = _manualGrid.SelectedItem as ManualRow;
            if (m != null) { _manual.Remove(m); ManualChanged(); }
        }

        void ManualChanged()
        {
            SaveManual();
            if (_rows.Count > 0) Recalculate();
        }

        void LoadManual()
        {
            _manual.Clear();
            try
            {
                foreach (var m in ManualSurface.Load(Settings.ManualPath))
                {
                    var mat = _lib.Find(m.MaterialId);
                    _manual.Add(new ManualRow { Room = m.RoomKey, Zone = m.Zone, Description = m.Description, Material = mat != null ? mat.Name : "", Area = m.Area, Deduct = m.Deduct });
                }
            }
            catch { }
        }

        void SaveManual()
        {
            try
            {
                var list = _manual.Select(m =>
                {
                    var mat = _lib.Items.FirstOrDefault(x => x.Name == m.Material);
                    return new ManualSurface { RoomKey = m.Room ?? "", Zone = m.Zone ?? "Wall", Description = m.Description ?? "", MaterialId = mat != null ? mat.Id : "", Area = m.Area, Deduct = m.Deduct };
                }).ToList();
                ManualSurface.Save(Settings.ManualPath, list);
            }
            catch (Exception ex) { _status.Text = "Could not save extra surface lines: " + ex.Message; }
        }

        List<ManualSurface> ManualFor(string key)
        {
            var list = new List<ManualSurface>();
            foreach (var m in _manual)
            {
                if (m.Room != key || m.Area <= 0) continue;
                var mat = _lib.Items.FirstOrDefault(x => x.Name == m.Material);
                if (mat == null) continue;
                list.Add(new ManualSurface { RoomKey = key, Zone = m.Zone ?? "Wall", Description = m.Description ?? "", MaterialId = mat.Id, Area = m.Area, Deduct = m.Deduct });
            }
            return list;
        }

        /// <summary>Create, update or remove one 'Object' line for a room (used for people counts).</summary>
        void SetManualLine(string roomKey, string description, string materialId, double area)
        {
            var mat = _lib.Find(materialId);
            if (mat == null) return;
            var existing = _manual.FirstOrDefault(x => x.Room == roomKey && x.Description == description && x.Zone == "Object");
            if (existing != null) _manual.Remove(existing);
            if (area > 0)
                _manual.Add(new ManualRow { Room = roomKey, Zone = "Object", Description = description, Material = mat.Name, Area = area, Deduct = false });
            ManualChanged();
        }

        void ApplyManual()
        {
            foreach (var row in _rows)
            {
                string key = ManualSurface.KeyOf(row.Input);
                row.Input.Manual.Clear();
                foreach (var m in _manual)
                {
                    if (m.Room != key || m.Area <= 0) continue;
                    var mat = _lib.Items.FirstOrDefault(x => x.Name == m.Material);
                    if (mat == null) continue;
                    row.Input.Manual.Add(new ManualSurface { RoomKey = key, Zone = m.Zone ?? "Wall", Description = m.Description ?? "", MaterialId = mat.Id, Area = m.Area, Deduct = m.Deduct });
                }
            }
        }

        void ConfigureMapGrid()
        {
            _mapGrid.AutoGenerateColumns = false;
            _mapGrid.CanUserAddRows = false;
            _mapGrid.Columns.Add(new DataGridTextColumn { Header = "Revit material / type name", Binding = new Binding("RevitName"), IsReadOnly = true, Width = 320 });
            _mapGrid.Columns.Add(new DataGridTextColumn { Header = "Total area m2", Binding = new Binding("Area"), IsReadOnly = true, Width = 100 });
            _mapGrid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Acoustic material (pick to override)",
                ItemsSource = _lib.Items.Select(m => m.Name).ToList(),
                SelectedItemBinding = new Binding("Library") { Mode = BindingMode.TwoWay },
                Width = 380
            });
            _mapGrid.CellEditEnding += (s, e) =>
            {
                var row = e.Row.Item as MapRow;
                var combo = e.EditingElement as ComboBox;
                if (row == null || combo == null || row.RevitName.StartsWith("(no material")) return;
                var m = _lib.Items.FirstOrDefault(x => x.Name == (combo.SelectedItem as string));
                if (m == null) return;
                _lib.UserMap[row.RevitName.ToLowerInvariant()] = m.Id;   // only the row the user edited
                _lib.SaveMap(Settings.MapPath);
                _mapGrid.Dispatcher.BeginInvoke(new Action(Recalculate));
            };
        }

        // ------------------------------------------------------------------ actions

        CalcOptions Options()
        {
            double f; double d;
            double.TryParse(_furn.Text, out f); double.TryParse(_dist.Text, out d);
            return new CalcOptions
            {
                IncludeAir = _air.IsChecked == true,
                Formula = _formula.SelectedIndex == 1 ? Formula.Eyring : Formula.Sabine,
                Mid = _mid.SelectedIndex == 1 ? MidDefinition.Mean500To2k : MidDefinition.Mean500And1k,
                FurnishingsFraction = Math.Max(0, f) / 100.0,
                SourceReceiverDistance = d > 0 ? d : 4.0
            };
        }

        IList<Room> CollectRooms()
        {
            var uidoc = _uiapp.ActiveUIDocument;
            IEnumerable<Room> all;
            switch (_scope.SelectedIndex)
            {
                case 1:
                    all = new FilteredElementCollector(_doc, _doc.ActiveView.Id).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Cast<Room>();
                    break;
                case 2:
                    all = new FilteredElementCollector(_doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Cast<Room>();
                    break;
                default:
                    var sel = uidoc.Selection.GetElementIds().Select(id => _doc.GetElement(id)).OfType<Room>().ToList();
                    all = sel.Count > 0 ? sel
                        : new FilteredElementCollector(_doc).OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().Cast<Room>();
                    break;
            }
            return all.Where(r => r.Area > 0).OrderBy(r => r.Level != null ? r.Level.Elevation : 0).ThenBy(r => r.Number).ToList();
        }

        void Analyse(bool reextract)
        {
            Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                var rooms = CollectRooms();
                if (rooms.Count == 0) { _status.Text = "No placed rooms found in that scope."; return; }
                var extractor = new RoomExtractor(_doc, _criteria);
                _rows.Clear();
                int i = 0, failed = 0;
                foreach (Room r in rooms)
                {
                    i++;
                    _status.Text = string.Format("Extracting room {0} of {1}: {2}", i, rooms.Count, r.Number);
                    try
                    {
                        var input = extractor.Extract(r);
                        _rows.Add(new RoomRow { Input = input });
                    }
                    catch (Exception ex) { failed++; Debug.WriteLine("Room " + r.Number + ": " + ex); }
                }
                Recalculate();
                _status.Text = string.Format("{0} room(s) analysed{1}. Check the Material mapping tab for unmatched names.",
                    _rows.Count, failed > 0 ? ", " + failed + " failed to extract" : "");
            }
            finally { Cursor = System.Windows.Input.Cursors.Arrow; }
        }

        void Recalculate()
        {
            var opt = Options();
            ApplyManual();
            RefreshManualRooms();
            foreach (var row in _rows)
            {
                _lib.Resolve(row.Input);
                row.Result = Calculator.Analyse(row.Input, _lib, _criteria, opt);
                row.PendingTypeName = row.Result.Criteria != null ? row.Result.Criteria.Name : "";
            }
            _grid.ItemsSource = null;
            _grid.ItemsSource = _rows;
            RebuildMap();
            ShowDetail();
        }

        void RebuildMap()
        {
            var groups = new Dictionary<string, double>();
            var libOf = new Dictionary<string, string>();
            foreach (var row in _rows)
                foreach (var s in row.Input.Surfaces)
                {
                    string k = string.IsNullOrEmpty(s.SourceName) ? "(no material: " + s.Label + ")" : s.SourceName;
                    double a; groups.TryGetValue(k, out a); groups[k] = a + s.Area;
                    var m = _lib.Find(s.MaterialId);
                    if (m != null) libOf[k] = m.Name;
                }
            var list = new List<MapRow>();
            foreach (var kv in groups.OrderByDescending(x => x.Value))
                list.Add(new MapRow { RevitName = kv.Key, Area = kv.Value.ToString("0.0"), Library = libOf.ContainsKey(kv.Key) ? libOf[kv.Key] : "" });
            _mapGrid.ItemsSource = list;
        }

        void ShowDetail()
        {
            var row = _grid.SelectedItem as RoomRow;
            if (row == null) { _detail.Text = ""; return; }
            var r = row.Result; var sb = new StringBuilder();
            sb.AppendLine(string.Format("{0} {1}   V = {2:0.0} m3   S = {3:0.0} m2   RTmid {4}: {5:0.00} s", row.Number, row.Name, row.Input.Volume, r.TotalArea, _formula.SelectedItem, r.MidSelected));
            sb.AppendLine();
            sb.Append("Band (Hz)      "); foreach (int c in Bands.Centres) sb.Append(c.ToString().PadLeft(7)); sb.AppendLine();
            sb.Append("RT Sabine (s)  "); foreach (double v in r.Sabine) sb.Append(v.ToString("0.00").PadLeft(7)); sb.AppendLine();
            sb.Append("RT Eyring (s)  "); foreach (double v in r.Eyring) sb.Append(v.ToString("0.00").PadLeft(7)); sb.AppendLine();
            sb.Append("Mean alpha     "); foreach (double v in r.MeanAlpha) sb.Append(v.ToString("0.00").PadLeft(7)); sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("Surfaces (area m2, material, matched?)");
            foreach (var s in row.Input.Surfaces.OrderByDescending(x => x.Area))
            {
                var m = _lib.Find(s.MaterialId);
                sb.AppendLine(string.Format("  {0,8:0.00}  {1,-48} -> {2}{3}", s.Area, Trunc(s.Label + " / " + s.SourceName, 48), m != null ? m.Name : "?", s.Matched ? "" : "   [default, check mapping]"));
            }
            foreach (var ms in row.Input.Manual)
                sb.AppendLine(string.Format("  {0,8:0.00}  {1,-48} -> {2}   [extra line{3}]", ms.Area, Trunc(ms.Zone + ": " + ms.Description, 48), (_lib.Find(ms.MaterialId) ?? new AcousticMaterial { Name = "?" }).Name, ms.Deduct ? ", replaces model surface" : ""));
            if (r.Criteria != null)
            {
                sb.AppendLine();
                sb.AppendLine(string.Format("Criterion: {0}  {1}  ({2})", r.Criteria.Name, r.Criteria.RangeText(), r.Criteria.Basis));
                if (r.Status == "Too dead" && r.AbsorptionChangeSabins < 0)
                    sb.AppendLine(string.Format("To reach the lower limit remove about {0:0.0} m2 Sabins of mid-frequency absorption.", -r.AbsorptionChangeSabins));
                if (r.AdditionalSabinsToMax > 0)
                    sb.AppendLine(string.Format("To reach the upper limit add about {0:0.0} m2 Sabins at mid frequencies (e.g. {1:0.0} m2 of a material with alpha 0.9, less the area it replaces).", r.AdditionalSabinsToMax, r.AdditionalSabinsToMax / 0.9));
            }
            if (!double.IsNaN(r.Sti))
                sb.AppendLine(string.Format("STI at {0} m (Q=2, diffuse-field screening): {1:0.00} {2}.   Critical distance {3:0.0} m.", Options().SourceReceiverDistance, r.Sti, r.StiRating, r.CriticalDistance));
            foreach (var w in row.Input.Notes.Concat(r.Warnings)) sb.AppendLine("Note: " + w);
            _detail.Text = sb.ToString();
        }

        static string Trunc(string s, int n) { return s.Length <= n ? s : s.Substring(0, n - 1) + "~"; }

        void WriteToRevit()
        {
            if (_rows.Count == 0) { _status.Text = "Nothing to write. Analyse first."; return; }
            try
            {
                using (var t = new Transaction(_doc, "Room acoustics results"))
                {
                    t.Start();
                    ParameterWriter.EnsureParameters(_doc, _uiapp.Application);
                    t.Commit();
                }
                // Parameters must exist before values can be written, so use a second transaction.
                using (var t = new Transaction(_doc, "Write room acoustics values"))
                {
                    t.Start();
                    foreach (var row in _rows)
                    {
                        var room = _doc.GetElement(new ElementId(row.Input.ElementId)) as Room;
                        if (room != null) ParameterWriter.Write(_doc, room, row.Result);
                    }
                    t.Commit();
                }
                _status.Text = "Wrote AC_* shared parameters to " + _rows.Count + " room(s). Add them to a room schedule to review.";
            }
            catch (Exception ex) { _status.Text = "Write failed: " + ex.Message; }
        }

        void ExportCsv()
        {
            if (_rows.Count == 0) { _status.Text = "Nothing to export. Analyse first."; return; }
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "room_acoustics_summary.csv" };
            if (dlg.ShowDialog() != true) return;
            var results = _rows.Select(r => r.Result).ToList();
            Report.Save(dlg.FileName, Report.SummaryCsv(results, Options().Formula));
            string bp = Path.Combine(Path.GetDirectoryName(dlg.FileName), Path.GetFileNameWithoutExtension(dlg.FileName) + "_breakdown.csv");
            Report.Save(bp, Report.BreakdownCsv(results));
            _status.Text = "Exported " + dlg.FileName + " and " + Path.GetFileName(bp);
        }

        void OpenFile(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { _status.Text = "Could not open " + path + ": " + ex.Message; }
            _status.Text = "Edit and save the file, then click Reload libraries.";
        }

        void ReloadLibraries()
        {
            var fresh = Settings.LoadLibrary();
            _lib.Items.Clear(); _lib.Items.AddRange(fresh.Items);
            _lib.UserMap.Clear();
            foreach (var kv in fresh.UserMap) _lib.UserMap[kv.Key] = kv.Value;
            var c = Settings.LoadCriteria();
            _criteria.Items.Clear(); _criteria.Items.AddRange(c.Items);
            Recalculate();
            _status.Text = "Libraries reloaded (re-open the dialog to refresh the room type drop-down list).";
        }
    }
}
