using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RoomAcoustics.Core;
using Binding = System.Windows.Data.Binding;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using Grid = System.Windows.Controls.Grid;
using Color = System.Windows.Media.Color;
using Button = System.Windows.Controls.Button;

namespace RoomAcoustics.Revit
{
    public class RxRow
    {
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public class MatRow
    {
        public string Surface { get; set; }
        public string Area { get; set; }
        public string Library { get; set; }
        public int Index;
    }

    public class ResRow
    {
        public string Rx { get; set; }
        public string Dist { get; set; }
        public string EDT { get; set; }
        public string T20 { get; set; }
        public string T30 { get; set; }
        public string BR { get; set; }
        public string C50 { get; set; }
        public string C80 { get; set; }
        public string D50 { get; set; }
        public string Ts { get; set; }
        public string DRR { get; set; }
        public string Lp { get; set; }
        public string LpA { get; set; }
        public string G { get; set; }
        public string STI { get; set; }
        public string FirstRefl { get; set; }
        public ReceiverResult Result;
    }

    /// <summary>
    /// "Ray analysis" tab: pick a room, place a source and receivers on a plan, run the ray tracer,
    /// read the parameters per receiver, show a heat map and animated reflections.
    /// The ray tracer itself (RoomAcoustics.Core) does not touch Revit, so it runs on a background thread.
    /// </summary>
    public class RayPanel : Grid
    {
        readonly Func<List<RoomRef>> _listRooms;
        readonly Func<long, double, List<string>, RayScene> _load;
        readonly MaterialLibrary _lib;
        readonly Func<string, List<ManualSurface>> _manualFor;
        readonly Action<string, string, string, double> _setLine;
        string _roomKey = "";

        RayScene _scene;
        readonly ComboBox _room = new ComboBox { MinWidth = 260 };
        readonly TextBox _sx = Num("2"), _sy = Num("2"), _sz = Num("1.5");
        readonly ComboBox _lw = new ComboBox();
        readonly ObservableCollection<RxRow> _rx = new ObservableCollection<RxRow>();
        readonly DataGrid _rxGrid = new DataGrid();
        readonly ObservableCollection<MatRow> _mats = new ObservableCollection<MatRow>();
        readonly DataGrid _matGrid = new DataGrid();
        readonly TextBox _seated = Num("0"), _standing = Num("0"), _furn = Num("0");
        readonly TextBox _rays = Num("20000"), _scatter = Num("0.2"), _radius = Num("0.5"), _spacing = Num("1.0"), _rxHeight = Num("1.2");
        readonly CheckBox _air = new CheckBox { Content = "Air absorption", IsChecked = true, Margin = new Thickness(0, 4, 0, 0) };
        readonly ComboBox _heat = new ComboBox();
        readonly ComboBox _band = new ComboBox();
        readonly RadioButton _placeSrc = new RadioButton { Content = "Source", IsChecked = true, Margin = new Thickness(0, 0, 12, 0) };
        readonly RadioButton _placeRx = new RadioButton { Content = "Receiver" };
        readonly Canvas _plan = new Canvas { Background = Brushes.White, ClipToBounds = true };
        readonly TextBlock _legend = new TextBlock { Margin = new Thickness(4) };
        readonly TextBlock _status = new TextBlock { Margin = new Thickness(6, 4, 6, 4), TextWrapping = TextWrapping.Wrap };
        readonly DataGrid _resGrid = new DataGrid();
        readonly TextBox _detail = new TextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12 };

        List<Vec3> _gridPts = new List<Vec3>();
        List<ReceiverResult> _gridRes = new List<ReceiverResult>();
        List<ReceiverResult> _rxRes = new List<ReceiverResult>();
        List<RayPath> _paths;
        DispatcherTimer _timer;
        double _animT;
        readonly List<Ellipse> _dots = new List<Ellipse>();

        static readonly double[][] LwPresets =
        {
            new double[] { 94, 94, 94, 94, 94, 94 },
            new double[] { 55, 63, 66, 59, 53, 47 },   // normal-effort speech, approximate, about 65 dB(A)
            new double[] { 60, 68, 71, 64, 58, 52 }    // raised voice, approximate
        };

        static TextBox Num(string t) { return new TextBox { Text = t, Width = 60, Margin = new Thickness(2, 0, 6, 0) }; }

        public RayPanel(Func<List<RoomRef>> listRooms, Func<long, double, List<string>, RayScene> load, MaterialLibrary lib,
                        Func<string, List<ManualSurface>> manualFor, Action<string, string, string, double> setLine)
        {
            _listRooms = listRooms; _load = load; _lib = lib; _manualFor = manualFor; _setLine = setLine;
            BuildUi();
        }

        // ---------------------------------------------------------------- UI

        Button _run, _anim;

        void BuildUi()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(370) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });

            // left column: controls
            var left = new StackPanel { Margin = new Thickness(6) };
            left.Children.Add(Label("1. Room"));
            var rrow = new StackPanel { Orientation = Orientation.Horizontal };
            rrow.Children.Add(_room);
            rrow.Children.Add(Btn("Load", (s, e) => LoadRoom()));
            rrow.Children.Add(Btn("Refresh", (s, e) => RefreshRooms()));
            left.Children.Add(rrow);

            left.Children.Add(Label("2. Sound source (m from the room's lower-left corner; click the plan to move it)"));
            var srow = new StackPanel { Orientation = Orientation.Horizontal };
            srow.Children.Add(new TextBlock { Text = "X" }); srow.Children.Add(_sx);
            srow.Children.Add(new TextBlock { Text = "Y" }); srow.Children.Add(_sy);
            srow.Children.Add(new TextBlock { Text = "Z" }); srow.Children.Add(_sz);
            left.Children.Add(srow);
            var lrow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            lrow.Children.Add(new TextBlock { Text = "Source level: ", VerticalAlignment = VerticalAlignment.Center });
            _lw.ItemsSource = new[] { "Flat 94 dB per band (omni)", "Speech, normal effort (approx.)", "Speech, raised voice (approx.)" };
            _lw.SelectedIndex = 0; lrow.Children.Add(_lw);
            left.Children.Add(lrow);

            left.Children.Add(Label("3. Listening positions (click the plan to add one, or edit the table)"));
            var mode = new StackPanel { Orientation = Orientation.Horizontal };
            mode.Children.Add(new TextBlock { Text = "A click on the plan places: ", VerticalAlignment = VerticalAlignment.Center });
            mode.Children.Add(_placeSrc); mode.Children.Add(_placeRx);
            left.Children.Add(mode);
            var hrow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            hrow.Children.Add(new TextBlock { Text = "Receiver height m", VerticalAlignment = VerticalAlignment.Center }); hrow.Children.Add(_rxHeight);
            hrow.Children.Add(Btn("Delete selected", (s, e) => DeleteReceiver()));
            hrow.Children.Add(Btn("Clear all", (s, e) => { _rx.Clear(); Redraw(); }));
            left.Children.Add(hrow);
            _rxGrid.AutoGenerateColumns = false; _rxGrid.CanUserAddRows = false; _rxGrid.Height = 110;
            _rxGrid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding("Name"), Width = 70 });
            _rxGrid.Columns.Add(new DataGridTextColumn { Header = "X m", Binding = new Binding("X"), Width = 70 });
            _rxGrid.Columns.Add(new DataGridTextColumn { Header = "Y m", Binding = new Binding("Y"), Width = 70 });
            _rxGrid.Columns.Add(new DataGridTextColumn { Header = "Z m", Binding = new Binding("Z"), Width = 70 });
            _rxGrid.ItemsSource = _rx;
            _rxGrid.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(Redraw));
            left.Children.Add(_rxGrid);

            left.Children.Add(Label("4. People and furniture"));
            var occ = new WrapPanel();
            occ.Children.Add(new TextBlock { Text = "People seated", VerticalAlignment = VerticalAlignment.Center }); occ.Children.Add(_seated);
            occ.Children.Add(new TextBlock { Text = "standing", VerticalAlignment = VerticalAlignment.Center }); occ.Children.Add(_standing);
            occ.Children.Add(Btn("Save people", (s, e) => SavePeople()));
            occ.Children.Add(new TextBlock { Text = "Furnishings % of floor", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            occ.Children.Add(_furn);
            left.Children.Add(occ);
            left.Children.Add(new TextBlock { Text = "People and any lines in the 'Extra surfaces' tab for this room (panels, furniture, glass) are added to the ray model as absorption spread evenly through the room. They do not block or scatter rays.", FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });

            left.Children.Add(Label("5. Settings"));
            var set = new WrapPanel();
            set.Children.Add(new TextBlock { Text = "Rays", VerticalAlignment = VerticalAlignment.Center }); set.Children.Add(_rays);
            set.Children.Add(new TextBlock { Text = "Scattering 0-1", VerticalAlignment = VerticalAlignment.Center }); set.Children.Add(_scatter);
            set.Children.Add(new TextBlock { Text = "Receiver sphere m", VerticalAlignment = VerticalAlignment.Center }); set.Children.Add(_radius);
            set.Children.Add(new TextBlock { Text = "Heat map grid m", VerticalAlignment = VerticalAlignment.Center }); set.Children.Add(_spacing);
            set.Children.Add(_air);
            left.Children.Add(set);
            var hm = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            hm.Children.Add(new TextBlock { Text = "Heat map: ", VerticalAlignment = VerticalAlignment.Center });
            _heat.ItemsSource = new[] { "None", "C50 speech clarity (dB)", "C80 music clarity (dB)", "D50 speech definition (%)", "STI", "SPL A-weighted (dB)", "SPL overall (dB)", "Sound strength G (dB)", "T30 (s)", "EDT (s)" };
            _heat.SelectedIndex = 1; _heat.SelectionChanged += (s, e) => Redraw();
            hm.Children.Add(_heat);
            hm.Children.Add(new TextBlock { Text = "  Band: ", VerticalAlignment = VerticalAlignment.Center });
            _band.ItemsSource = new[] { "Mid (500+1k)", "125", "250", "500", "1k", "2k", "4k" };
            _band.SelectedIndex = 0; _band.SelectionChanged += (s, e) => Redraw();
            hm.Children.Add(_band);
            left.Children.Add(hm);

            var go = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
            _run = Btn("Run analysis", (s, e) => Run()); go.Children.Add(_run);
            _anim = Btn("Show reflections", (s, e) => ToggleAnimation()); go.Children.Add(_anim);
            go.Children.Add(Btn("Export CSV", (s, e) => ExportCsv()));
            left.Children.Add(go);

            left.Children.Add(Label("6. Surface materials (change one, then Run again)"));
            _matGrid.AutoGenerateColumns = false; _matGrid.CanUserAddRows = false; _matGrid.Height = 170;
            _matGrid.Columns.Add(new DataGridTextColumn { Header = "Surface", Binding = new Binding("Surface") { Mode = BindingMode.OneWay }, Width = 160, IsReadOnly = true });
            _matGrid.Columns.Add(new DataGridTextColumn { Header = "m2", Binding = new Binding("Area") { Mode = BindingMode.OneWay }, Width = 45, IsReadOnly = true });
            _matGrid.Columns.Add(new DataGridComboBoxColumn
            {
                Header = "Acoustic material",
                ItemsSource = _lib.Items.Select(m => m.Name).ToList(),
                SelectedItemBinding = new Binding("Library") { Mode = BindingMode.TwoWay },
                Width = 150
            });
            _matGrid.ItemsSource = _mats;
            _matGrid.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(ApplyMaterialEdits));
            left.Children.Add(_matGrid);

            var scroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            SetRow(scroll, 0); SetColumn(scroll, 0); SetRowSpan(scroll, 2);
            Children.Add(scroll);

            // centre top: plan
            var planPanel = new DockPanel();
            DockPanel.SetDock(_legend, Dock.Bottom);
            planPanel.Children.Add(_legend);
            DockPanel.SetDock(_status, Dock.Top);
            planPanel.Children.Add(_status);
            var border = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = _plan };
            planPanel.Children.Add(border);
            SetRow(planPanel, 0); SetColumn(planPanel, 1);
            Children.Add(planPanel);
            _plan.SizeChanged += (s, e) => Redraw();
            _plan.MouseLeftButtonDown += PlanClick;

            // centre bottom: results
            var bottom = new Grid();
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            _resGrid.AutoGenerateColumns = false; _resGrid.CanUserAddRows = false; _resGrid.IsReadOnly = true;
            string[][] cols =
            {
                new[] { "Rx", "Rx" }, new[] { "Dist m", "Dist" }, new[] { "EDT s", "EDT" }, new[] { "T20 s", "T20" }, new[] { "T30 s", "T30" },
                new[] { "Bass ratio", "BR" }, new[] { "C50 dB", "C50" }, new[] { "C80 dB", "C80" }, new[] { "D50 %", "D50" }, new[] { "Ts ms", "Ts" },
                new[] { "DRR dB", "DRR" }, new[] { "SPL dB", "Lp" }, new[] { "SPL dB(A)", "LpA" }, new[] { "G dB", "G" }, new[] { "STI", "STI" }, new[] { "1st refl. ms", "FirstRefl" }
            };
            foreach (var c in cols)
                _resGrid.Columns.Add(new DataGridTextColumn { Header = c[0], Binding = new Binding(c[1]) { Mode = BindingMode.OneWay }, Width = c[1] == "Rx" ? 50 : 62 });
            _resGrid.SelectionChanged += (s, e) => ShowDetail();
            SetColumn(_resGrid, 0); bottom.Children.Add(_resGrid);
            _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _detail.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            SetColumn(_detail, 1); bottom.Children.Add(_detail);
            SetRow(bottom, 1); SetColumn(bottom, 1);
            Children.Add(bottom);

            _status.Text = "Choose a room and click Load. The ray model uses the room geometry and each surface's acoustic material. Geometric acoustics: no diffraction or room modes, so low-frequency results are indicative only.";
            RefreshRooms();
        }

        static TextBlock Label(string t)
        {
            return new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 3), TextWrapping = TextWrapping.Wrap };
        }

        static Button Btn(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2) };
            b.Click += click; return b;
        }

        static double Parse(TextBox t, double def)
        {
            double v;
            if (double.TryParse(t.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out v)) return v;
            if (double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        static string F(double v, string fmt)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? "-" : v.ToString(fmt, CultureInfo.CurrentCulture);
        }

        // ---------------------------------------------------------------- room

        void RefreshRooms()
        {
            try { _room.ItemsSource = _listRooms(); if (_room.Items.Count > 0 && _room.SelectedIndex < 0) _room.SelectedIndex = 0; }
            catch (Exception ex) { _status.Text = "Could not list rooms: " + ex.Message; }
        }

        void LoadRoom()
        {
            var rr = _room.SelectedItem as RoomRef;
            if (rr == null) { _status.Text = "Pick a room first."; return; }
            try
            {
                var notes = new List<string>();
                _roomKey = rr.Key ?? "";
                _scene = _load(rr.Id, Parse(_scatter, 0.2), notes);
                LoadPeople();
                _mats.Clear();
                for (int i = 0; i < _scene.Groups.Count; i++)
                {
                    var g = _scene.Groups[i];
                    AcousticMaterial am = _lib.Find(g.LibraryId);
                    _mats.Add(new MatRow { Index = i, Surface = g.Label + (g.Matched ? "" : " *"), Area = g.Area.ToString("0.0"), Library = am != null ? am.Name : g.LibraryId });
                }
                _rx.Clear(); _gridPts.Clear(); _gridRes.Clear(); _rxRes.Clear(); _resGrid.ItemsSource = null; _detail.Text = ""; _paths = null; StopAnimation();
                Vec3 sz = _scene.Max - _scene.Min;
                _sx.Text = (sz.X * 0.25).ToString("0.00"); _sy.Text = (sz.Y * 0.5).ToString("0.00"); _sz.Text = Math.Min(1.5, sz.Z * 0.6).ToString("0.00");
                _status.Text = string.Format("Loaded: {0} triangles, volume {1:0.0} m3, surface {2:0.0} m2, {3} surface types. Materials marked * were guessed from the element category. {4}",
                    _scene.Tris.Count, _scene.Volume, _scene.TotalArea, _scene.Groups.Count, string.Join(" ", notes));
                Redraw();
            }
            catch (Exception ex) { _status.Text = "Could not read the room: " + ex.Message; }
        }

        void LoadPeople()
        {
            double se = 0, st = 0;
            foreach (ManualSurface m in _manualFor(_roomKey))
            {
                if (m.MaterialId == "person_seated") se += m.Area;
                if (m.MaterialId == "person_standing") st += m.Area;
            }
            _seated.Text = Math.Round(se).ToString(); _standing.Text = Math.Round(st).ToString();
        }

        void SavePeople()
        {
            if (_scene == null) { _status.Text = "Load a room first."; return; }
            _setLine(_roomKey, "People, seated", "person_seated", Math.Max(0, Math.Round(Parse(_seated, 0))));
            _setLine(_roomKey, "People, standing", "person_standing", Math.Max(0, Math.Round(Parse(_standing, 0))));
            _status.Text = "People saved as lines in the Extra surfaces tab for this room. They are used by Run analysis and by the Rooms RT table.";
        }

        void ApplyMaterialEdits()
        {
            if (_scene == null) return;
            foreach (MatRow m in _mats)
            {
                AcousticMaterial am = _lib.Items.FirstOrDefault(x => x.Name == m.Library);
                if (am != null) _scene.Groups[m.Index].LibraryId = am.Id;
            }
            _status.Text = "Material changed. Click Run analysis to recalculate.";
        }

        // ---------------------------------------------------------------- plan drawing

        double _scale, _ox, _oy;

        Point ToCanvas(double x, double y)
        {
            return new Point(_ox + (x - _scene.Min.X) * _scale, _plan.ActualHeight - _oy - (y - _scene.Min.Y) * _scale);
        }

        void PlanClick(object sender, MouseButtonEventArgs e)
        {
            if (_scene == null || _scale <= 0) return;
            Point p = e.GetPosition(_plan);
            double x = _scene.Min.X + (p.X - _ox) / _scale;
            double y = _scene.Min.Y + (_plan.ActualHeight - _oy - p.Y) / _scale;
            if (x < _scene.Min.X || x > _scene.Max.X || y < _scene.Min.Y || y > _scene.Max.Y) return;
            if (_placeSrc.IsChecked == true) { _sx.Text = x.ToString("0.00"); _sy.Text = y.ToString("0.00"); }
            else _rx.Add(new RxRow { Name = "R" + (_rx.Count + 1), X = Math.Round(x, 2), Y = Math.Round(y, 2), Z = Parse(_rxHeight, 1.2) });
            Redraw();
        }

        void DeleteReceiver()
        {
            var r = _rxGrid.SelectedItem as RxRow;
            if (r != null) { _rx.Remove(r); Redraw(); }
        }

        static Color Ramp(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            double[][] st = { new double[] { 68, 1, 84 }, new double[] { 59, 82, 139 }, new double[] { 33, 145, 140 }, new double[] { 94, 201, 98 }, new double[] { 253, 231, 37 } };
            double f = t * (st.Length - 1); int i = Math.Min((int)f, st.Length - 2); double u = f - i;
            return Color.FromRgb((byte)(st[i][0] + (st[i + 1][0] - st[i][0]) * u), (byte)(st[i][1] + (st[i + 1][1] - st[i][1]) * u), (byte)(st[i][2] + (st[i + 1][2] - st[i][2]) * u));
        }

        int BandIndex() { return _band.SelectedIndex - 1; }   // -1 = mid

        double Pick(double[] v) { int b = BandIndex(); return b < 0 ? Bands.Mid(v) : v[b]; }

        bool HeatValue(ReceiverResult r, out double v)
        {
            switch (_heat.SelectedIndex)
            {
                case 1: v = Pick(r.C50); break;
                case 2: v = Pick(r.C80); break;
                case 3: v = Pick(r.D50) * 100; break;
                case 4: v = r.Sti; break;
                case 5: v = r.LpA; break;
                case 6: v = r.LpTotal; break;
                case 7: v = Pick(r.G); break;
                case 8: v = Pick(r.T30); break;
                case 9: v = Pick(r.EDT); break;
                default: v = double.NaN; break;
            }
            return !(double.IsNaN(v) || double.IsInfinity(v));
        }

        void Redraw()
        {
            _plan.Children.Clear(); _dots.Clear();
            if (_scene == null || _plan.ActualWidth < 20 || _plan.ActualHeight < 20) return;
            double w = _scene.Max.X - _scene.Min.X, h = _scene.Max.Y - _scene.Min.Y;
            if (w <= 0 || h <= 0) return;
            double margin = 24;
            _scale = Math.Min((_plan.ActualWidth - 2 * margin) / w, (_plan.ActualHeight - 2 * margin) / h);
            _ox = (_plan.ActualWidth - w * _scale) / 2; _oy = (_plan.ActualHeight - h * _scale) / 2;

            // floor
            foreach (Tri t in _scene.Tris)
            {
                if (t.N.Z > -0.5) continue;
                var poly = new Polygon { Fill = new SolidColorBrush(Color.FromRgb(238, 238, 238)) };
                poly.Points.Add(ToCanvas(t.A.X, t.A.Y)); poly.Points.Add(ToCanvas(t.B.X, t.B.Y)); poly.Points.Add(ToCanvas(t.C.X, t.C.Y));
                _plan.Children.Add(poly);
            }

            // heat map
            string legend = "";
            if (_heat.SelectedIndex > 0 && _gridRes.Count > 0)
            {
                var vals = new List<double>(); var pos = new List<Vec3>();
                for (int i = 0; i < _gridRes.Count; i++) { double v; if (HeatValue(_gridRes[i], out v)) { vals.Add(v); pos.Add(_gridPts[i]); } }
                if (vals.Count > 0)
                {
                    double lo = vals.Min(), hi = vals.Max(); if (hi - lo < 1e-9) hi = lo + 1;
                    double cell = Parse(_spacing, 1.0) * _scale;
                    for (int i = 0; i < vals.Count; i++)
                    {
                        Point p = ToCanvas(pos[i].X, pos[i].Y);
                        var rect = new Rectangle { Width = cell + 1, Height = cell + 1, Fill = new SolidColorBrush(Ramp((vals[i] - lo) / (hi - lo))), Opacity = 0.85 };
                        Canvas.SetLeft(rect, p.X - cell / 2); Canvas.SetTop(rect, p.Y - cell / 2);
                        _plan.Children.Add(rect);
                    }
                    legend = string.Format("{0}, band {1}:  low {2:0.00} (purple)  to  high {3:0.00} (yellow).  {4} points.", _heat.SelectedItem, _band.SelectedItem, lo, hi, vals.Count);
                }
            }
            _legend.Text = legend;

            // wall outline: bottom edges of wall triangles
            double zmin = _scene.Min.Z;
            foreach (Tri t in _scene.Tris)
            {
                if (Math.Abs(t.N.Z) > 0.5) continue;
                Vec3[] v = { t.A, t.B, t.C };
                for (int i = 0; i < 3; i++)
                {
                    Vec3 a = v[i], b = v[(i + 1) % 3];
                    if (a.Z > zmin + 0.01 || b.Z > zmin + 0.01) continue;
                    Point pa = ToCanvas(a.X, a.Y), pb = ToCanvas(b.X, b.Y);
                    _plan.Children.Add(new Line { X1 = pa.X, Y1 = pa.Y, X2 = pb.X, Y2 = pb.Y, Stroke = Brushes.Black, StrokeThickness = 2 });
                }
            }

            // reflections (static paths, animated dots)
            if (_paths != null)
            {
                foreach (RayPath rp in _paths)
                {
                    var pl = new Polyline { Stroke = new SolidColorBrush(Color.FromArgb(70, 220, 40, 40)), StrokeThickness = 1 };
                    foreach (Vec3 q in rp.Points) pl.Points.Add(ToCanvas(q.X, q.Y));
                    _plan.Children.Add(pl);
                    var dot = new Ellipse { Width = 6, Height = 6, Fill = Brushes.OrangeRed };
                    _plan.Children.Add(dot); _dots.Add(dot);
                }
                MoveDots();
            }

            // source and receivers
            Point sp = ToCanvas(Parse(_sx, 0), Parse(_sy, 0));
            var src = new Ellipse { Width = 16, Height = 16, Fill = Brushes.Red, Stroke = Brushes.White, StrokeThickness = 2 };
            Canvas.SetLeft(src, sp.X - 8); Canvas.SetTop(src, sp.Y - 8); _plan.Children.Add(src);
            var st = new TextBlock { Text = "S", Foreground = Brushes.Red, FontWeight = FontWeights.Bold };
            Canvas.SetLeft(st, sp.X + 9); Canvas.SetTop(st, sp.Y - 18); _plan.Children.Add(st);
            foreach (RxRow r in _rx)
            {
                Point p = ToCanvas(r.X, r.Y);
                var d = new Rectangle { Width = 11, Height = 11, Fill = Brushes.DodgerBlue, Stroke = Brushes.White, StrokeThickness = 1.5 };
                Canvas.SetLeft(d, p.X - 5.5); Canvas.SetTop(d, p.Y - 5.5); _plan.Children.Add(d);
                var tb = new TextBlock { Text = r.Name, Foreground = Brushes.DarkBlue, FontSize = 11, FontWeight = FontWeights.SemiBold };
                Canvas.SetLeft(tb, p.X + 7); Canvas.SetTop(tb, p.Y - 16); _plan.Children.Add(tb);
            }
        }

        // ---------------------------------------------------------------- reflections animation

        void ToggleAnimation()
        {
            if (_timer != null) { StopAnimation(); return; }
            if (_scene == null) { _status.Text = "Load a room first."; return; }
            Vec3 src = new Vec3(Parse(_sx, 0), Parse(_sy, 0), Parse(_sz, 1.5));
            _scene.ApplyLibrary(_lib, Parse(_scatter, 0.2));
            _paths = RayEngine.TracePaths(_scene, src, 70, 0.20, 3);
            _animT = 0;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            _timer.Tick += (s, e) => { _animT += 0.0012; if (_animT > 0.20) _animT = 0; MoveDots(); };
            _timer.Start();
            _anim.Content = "Stop reflections";
            Redraw();
            _status.Text = "Animation: 70 rays leave the source in slow motion (plan view). Dots turn where a ray hits a surface; scattering sends some rays off in random directions.";
        }

        void StopAnimation()
        {
            if (_timer != null) { _timer.Stop(); _timer = null; }
            if (_anim != null) _anim.Content = "Show reflections";
            _paths = null; _dots.Clear();
            if (_scene != null) Redraw();
        }

        void MoveDots()
        {
            if (_paths == null) return;
            double d = _animT * RayEngine.C;
            for (int i = 0; i < _paths.Count && i < _dots.Count; i++)
            {
                RayPath rp = _paths[i];
                Vec3 pos = rp.Points[rp.Points.Count - 1];
                for (int k = 1; k < rp.Points.Count; k++)
                {
                    if (rp.Dist[k] >= d)
                    {
                        double seg = rp.Dist[k] - rp.Dist[k - 1];
                        double u = seg > 0 ? (d - rp.Dist[k - 1]) / seg : 0;
                        pos = rp.Points[k - 1] + (rp.Points[k] - rp.Points[k - 1]) * u;
                        break;
                    }
                }
                Point p = ToCanvas(pos.X, pos.Y);
                Canvas.SetLeft(_dots[i], p.X - 3); Canvas.SetTop(_dots[i], p.Y - 3);
            }
        }

        // ---------------------------------------------------------------- run

        void Run()
        {
            if (_scene == null) { _status.Text = "Load a room first."; return; }
            ApplyMaterialEdits();
            double scatter = Math.Max(0, Math.Min(1, Parse(_scatter, 0.2)));
            _scene.ApplyLibrary(_lib, scatter);
            List<string> exNotes = _scene.SetExtras(_manualFor(_roomKey), _lib, Math.Max(0, Parse(_furn, 0)) / 100.0);
            var src = new Vec3(Parse(_sx, 0), Parse(_sy, 0), Parse(_sz, 1.5));
            if (!_scene.IsInside(src)) { _status.Text = "The source is outside the room. Click inside the plan or change X, Y, Z."; return; }
            var pts = new List<Vec3>();
            foreach (RxRow r in _rx) pts.Add(new Vec3(r.X, r.Y, r.Z));
            int nUser = pts.Count;
            _gridPts = new List<Vec3>();
            if (_heat.SelectedIndex > 0)
            {
                double sp = Math.Max(0.25, Parse(_spacing, 1.0));
                _gridPts = RayEngine.GridPoints(_scene, Parse(_rxHeight, 1.2), sp, 0.3);
                while (_gridPts.Count > 700) { sp *= 1.25; _gridPts = RayEngine.GridPoints(_scene, Parse(_rxHeight, 1.2), sp, 0.3); }
                _spacing.Text = sp.ToString("0.00");
            }
            pts.AddRange(_gridPts);
            if (pts.Count == 0) { _status.Text = "Add at least one receiver (click the plan with 'Receiver' selected) or choose a heat map."; return; }
            var opt = new RayOptions
            {
                Rays = (int)Math.Max(1000, Math.Min(500000, Parse(_rays, 20000))),
                ReceiverRadius = Math.Max(0.1, Parse(_radius, 0.5)),
                Air = _air.IsChecked == true,
                SourceLw = LwPresets[Math.Max(0, _lw.SelectedIndex)],
                Seed = 1
            };
            _run.IsEnabled = false;
            _status.Text = "Running " + opt.Rays + " rays to " + pts.Count + " points...";
            RayScene scene = _scene;
            Dispatcher disp = Dispatcher;
            int lastPct = -1;
            Task.Run(() => RayEngine.Run(scene, src, pts, opt, p =>
            {
                int pct = (int)(p * 100);
                if (pct != lastPct) { lastPct = pct; disp.BeginInvoke(new Action(() => _status.Text = "Tracing rays... " + pct + "%")); }
            })).ContinueWith(t =>
            {
                disp.BeginInvoke(new Action(() =>
                {
                    _run.IsEnabled = true;
                    if (t.IsFaulted) { _status.Text = "Analysis failed: " + (t.Exception != null ? t.Exception.GetBaseException().Message : ""); return; }
                    List<ReceiverResult> all = t.Result;
                    _rxRes = all.Take(nUser).ToList();
                    for (int i = 0; i < _rxRes.Count; i++) _rxRes[i].Name = _rx[i].Name;
                    _gridRes = all.Skip(nUser).ToList();
                    ShowResults();
                    Redraw();
                    _status.Text = string.Format("Done: {0} rays, {1} receivers and {2} heat-map points. Ray tracing is statistical: more rays give smoother values. T30 shows '-' where the decay was too short to measure. " + string.Join(" ", exNotes), opt.Rays, nUser, _gridRes.Count);
                }));
            });
        }

        void ShowResults()
        {
            var rows = new List<ResRow>();
            foreach (ReceiverResult r in _rxRes)
                rows.Add(new ResRow
                {
                    Rx = r.Name, Dist = F(r.Distance, "0.0"), EDT = F(r.EdtMid, "0.00"), T20 = F(r.T20Mid, "0.00"), T30 = F(r.T30Mid, "0.00"),
                    BR = F(r.BassRatio, "0.00"), C50 = F(r.C50Mid, "0.0"), C80 = F(r.C80Mid, "0.0"), D50 = F(r.D50Mid * 100, "0"), Ts = F(r.TsMid, "0"),
                    DRR = F(r.DrrMid, "0.0"), Lp = F(r.LpTotal, "0.0"), LpA = F(r.LpA, "0.0"), G = F(r.GMid, "0.0"), STI = F(r.Sti, "0.00") + (r.StiRating.Length > 0 ? " " + r.StiRating : ""),
                    FirstRefl = F(r.FirstReflectionDelayMs, "0.0"), Result = r
                });
            _resGrid.ItemsSource = rows;
            if (rows.Count > 0) _resGrid.SelectedIndex = 0;
        }

        void ShowDetail()
        {
            var row = _resGrid.SelectedItem as ResRow;
            if (row == null) { _detail.Text = ""; return; }
            ReceiverResult r = row.Result;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("{0}  at {1}   distance {2:0.0} m, direct sound {3:0.0} ms{4}", r.Name, r.Pos, r.Distance, r.DirectDelayMs, r.DirectVisible ? "" : "  (BLOCKED)"));
            sb.AppendLine("Band   EDT   T20   T30   C50   C80  D50%   Ts   DRR   SPL     G");
            for (int b = 0; b < Bands.Count; b++)
                sb.AppendLine(string.Format("{0,-5}{1,6}{2,6}{3,6}{4,6}{5,6}{6,6}{7,6}{8,6}{9,6}{10,6}", Bands.Label(b),
                    F(r.EDT[b], "0.00"), F(r.T20[b], "0.00"), F(r.T30[b], "0.00"), F(r.C50[b], "0.0"), F(r.C80[b], "0.0"), F(r.D50[b] * 100, "0"),
                    F(r.Ts[b], "0"), F(r.DRR[b], "0.0"), F(r.Lp[b], "0.0"), F(r.G[b], "0.0")));
            sb.AppendLine(string.Format("Overall SPL {0:0.0} dB, A-weighted {1:0.0} dB(A); STI {2} {3}; bass ratio {4}", r.LpTotal, r.LpA, F(r.Sti, "0.00"), r.StiRating, F(r.BassRatio, "0.00")));
            sb.AppendLine("Early reflections (first order, after the direct sound):");
            if (r.Early.Count == 0) sb.AppendLine("  none found");
            foreach (EarlyReflection er in r.Early)
                sb.AppendLine(string.Format("  +{0,5:0.0} ms  {1,6:0.0} dB  {2}", er.DelayMs, er.LevelDb, er.Surface));
            _detail.Text = sb.ToString();
        }

        void ExportCsv()
        {
            if (_rxRes.Count == 0) { _status.Text = "Run an analysis first."; return; }
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "ray_analysis.csv" };
            if (dlg.ShowDialog() != true) return;
            var sb = new StringBuilder();
            sb.AppendLine("Receiver,X,Y,Z,Band,EDT_s,T20_s,T30_s,C50_dB,C80_dB,D50_pct,Ts_ms,DRR_dB,SPL_dB,G_dB,STI,SPL_total_dB,SPL_dBA");
            var inv = CultureInfo.InvariantCulture;
            foreach (ReceiverResult r in _rxRes)
                for (int b = 0; b < Bands.Count; b++)
                    sb.AppendLine(string.Join(",", new[] {
                        r.Name, r.Pos.X.ToString("0.00", inv), r.Pos.Y.ToString("0.00", inv), r.Pos.Z.ToString("0.00", inv), Bands.Label(b),
                        r.EDT[b].ToString("0.000", inv), r.T20[b].ToString("0.000", inv), r.T30[b].ToString("0.000", inv),
                        r.C50[b].ToString("0.00", inv), r.C80[b].ToString("0.00", inv), (r.D50[b] * 100).ToString("0.0", inv), r.Ts[b].ToString("0.0", inv),
                        r.DRR[b].ToString("0.00", inv), r.Lp[b].ToString("0.0", inv), r.G[b].ToString("0.00", inv),
                        r.Sti.ToString("0.000", inv), r.LpTotal.ToString("0.0", inv), r.LpA.ToString("0.0", inv) }));
            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
            _status.Text = "Saved " + dlg.FileName;
        }
    }
}
