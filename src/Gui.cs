using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Sh = System.Windows.Shapes;

namespace DiskBench
{
    static class Gui
    {
        public static int Run(bool admin, GuiOptions go)
        {
            if (go.Lang != null) L.SetLanguage(go.Lang);
            bool dark = go.Theme != null ? go.Theme == "dark" : Settings.Dark;
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Program.LogCrash(e.Exception, "interface");
                MessageBox.Show(L.T("Unexpected error:") + "\n\n" + e.Exception.Message + "\n\n" + L.T("Details were saved in Reports\\errors.txt"),
                    "DiskBench", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            var mw = new MainWindow(go.Demo || admin, go, dark);
            return app.Run(mw.Window);
        }
    }

    // ---------------------------------------------------------------- theme
    static class Theme
    {
        public static bool Dark;

        static SolidColorBrush B(string hex) { return UX.Br(hex); }

        public static void Apply(bool dark, ResourceDictionary res)
        {
            if (!dark)
            {
                UX.Text = B("#1D1D1F"); UX.Text2 = B("#6E6E73"); UX.Text3 = B("#86868B");
                UX.Line = B("#E8E8ED"); UX.Fill = B("#F5F5F7"); UX.Row = B("#FAFAFC"); UX.CardBg = B("#FFFFFF");
                UX.Accent = B("#0071E3"); UX.AccentSoft = B("#E8F1FC"); UX.WarnSoft = B("#FFF4E5"); UX.OkSoft = B("#EAF7EE");
                UX.Green = B("#34C759"); UX.GreenText = B("#248A3D"); UX.Orange = B("#FF9F0A"); UX.OrangeText = B("#C93400");
                UX.Red = B("#FF3B30"); UX.RedText = B("#D70015"); UX.Gray = B("#AEAEB2"); UX.Indigo = B("#5E5CE6");
                UX.ShadowOpacity = 0.07;
            }
            else
            {
                UX.Text = B("#F5F5F7"); UX.Text2 = B("#AEAEB2"); UX.Text3 = B("#8E8E93");
                UX.Line = B("#3A3A3C"); UX.Fill = B("#3A3A3C"); UX.Row = B("#333336"); UX.CardBg = B("#2C2C2E");
                UX.Accent = B("#0A84FF"); UX.AccentSoft = B("#1C2F47"); UX.WarnSoft = B("#3A2B14"); UX.OkSoft = B("#1C3324");
                UX.Green = B("#30D158"); UX.GreenText = B("#30D158"); UX.Orange = B("#FF9F0A"); UX.OrangeText = B("#FFB340");
                UX.Red = B("#FF453A"); UX.RedText = B("#FF6961"); UX.Gray = B("#636366"); UX.Indigo = B("#7D7AFF");
                UX.ShadowOpacity = 0.25;
            }
            Dark = dark;
            if (res == null) return;
            res["WinBg"] = B(dark ? "#1C1C1E" : "#F5F5F7");
            res["SideBg"] = B(dark ? "#242426" : "#ECECF0");
            res["Fg"] = UX.Text; res["Fg2"] = UX.Text2; res["Fg3"] = UX.Text3;
            res["SegBg"] = B(dark ? "#3A3A3C" : "#E3E3E8");
            res["SegOn"] = B(dark ? "#636366" : "#FFFFFF");
            res["SecondaryBg"] = B(dark ? "#3A3A3C" : "#E8E8ED");
            res["HoverBr"] = B(dark ? "#14FFFFFF" : "#0D000000");
            res["SelBr"] = B(dark ? "#26FFFFFF" : "#1C000000");
            res["AccentBr"] = UX.Accent;
            res["WarnSoftBr"] = UX.WarnSoft;
            res["OrangeTextBr"] = UX.OrangeText;
            res["ThumbBr"] = B(dark ? "#5A5A5E" : "#C7C7CC");
            res["TrackBr"] = B(dark ? "#48484A" : "#E5E5EA");
            res["BorderBr"] = B(dark ? "#40FFFFFF" : "#33000000");
            res["SideLineBr"] = B(dark ? "#1FFFFFFF" : "#1A000000");
            res["SwitchOn"] = UX.Green;
        }
    }

    // ---------------------------------------------------------------- style helpers
    static class UX
    {
        public static SolidColorBrush Br(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        public static SolidColorBrush Text, Text2, Text3, Line, Fill, Row, CardBg, Accent, AccentSoft, WarnSoft, OkSoft,
            Indigo, Green, GreenText, Orange, OrangeText, Red, RedText, Gray;
        public static double ShadowOpacity = 0.07;   // all brushes are set by Theme.Apply before the window is built

        public static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");

        public static TextBlock T(string s, double size = 13, FontWeight? w = null, Brush fg = null)
        {
            var t = new TextBlock { Text = s ?? "", FontSize = size, Foreground = fg ?? Text, TextTrimming = TextTrimming.CharacterEllipsis };
            if (w.HasValue) t.FontWeight = w.Value;
            if (size >= 18) t.FontFamily = Display;
            return t;
        }

        public static TextBlock Wrap(string s, double size = 13, Brush fg = null)
        {
            return new TextBlock { Text = s ?? "", FontSize = size, Foreground = fg ?? Text, TextWrapping = TextWrapping.Wrap };
        }

        public static Border Card(UIElement child, double pad = 24)
        {
            return new Border
            {
                Background = CardBg,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(pad),
                Margin = new Thickness(0, 0, 0, 18),
                Child = child,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 1, Direction = 270, Opacity = ShadowOpacity }
            };
        }

        public static Border Soft(UIElement child, Brush bg)
        {
            return new Border { Background = bg, CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 0, 0, 14), Child = child };
        }

        public static TextBlock Title(string s)
        {
            var t = T(s, 17, FontWeights.SemiBold);
            t.Margin = new Thickness(0, 0, 0, 14);
            return t;
        }

        public static StackPanel V(params UIElement[] items)
        {
            var s = new StackPanel();
            foreach (var i in items) if (i != null) s.Children.Add(i);
            return s;
        }

        public static StackPanel H(params UIElement[] items)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) if (i != null) s.Children.Add(i);
            return s;
        }

        public static T M<T>(T e, double l, double t, double r, double b) where T : FrameworkElement
        {
            e.Margin = new Thickness(l, t, r, b);
            return e;
        }

        public static Sh.Ellipse Dot(Brush b, double size = 8)
        {
            return new Sh.Ellipse { Width = size, Height = size, Fill = b, VerticalAlignment = VerticalAlignment.Center };
        }

        public static void Health(int level, out string label, out Brush fill, out Brush text)
        {
            switch (level)
            {
                case 0: label = L.T("Good"); fill = Green; text = GreenText; break;
                case 1: label = L.T("Caution"); fill = Orange; text = OrangeText; break;
                case 2: label = L.T("Critical"); fill = Red; text = RedText; break;
                default: label = L.T("Unknown"); fill = Gray; text = Text2; break;
            }
        }

        // progress ring
        public static Grid Ring(double frac, Brush color, UIElement center, double size, double thick)
        {
            var g = new Grid { Width = size, Height = size };
            g.Children.Add(new Sh.Ellipse { Stroke = Line, StrokeThickness = thick });
            frac = Math.Max(0, Math.Min(1, frac));
            double r = size / 2 - thick / 2, c = size / 2;
            if (frac >= 0.999) g.Children.Add(new Sh.Ellipse { Stroke = color, StrokeThickness = thick });
            else if (frac > 0.001)
            {
                double a = frac * 2 * Math.PI;
                var fig = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
                fig.Segments.Add(new ArcSegment(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0,
                    frac > 0.5, SweepDirection.Clockwise, true));
                var geo = new PathGeometry();
                geo.Figures.Add(fig);
                g.Children.Add(new Sh.Path
                {
                    Data = geo, Stroke = color, StrokeThickness = thick,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                });
            }
            var fe = center as FrameworkElement;
            if (fe != null) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; }
            g.Children.Add(center);
            g.Opacity = 0;
            g.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(450)));
            return g;
        }

        // rounded horizontal bar with animated fill
        public static Grid Bar(double frac, Brush color, double height, out ScaleTransform scale)
        {
            var g = new Grid { Height = height };
            g.Children.Add(new Border { Background = Line, CornerRadius = new CornerRadius(height / 2) });
            scale = new ScaleTransform(0, 1);
            g.Children.Add(new Border
            {
                Background = color, CornerRadius = new CornerRadius(height / 2),
                RenderTransform = scale, RenderTransformOrigin = new Point(0, 0.5)
            });
            Animate(scale, frac);
            return g;
        }

        public static void Animate(ScaleTransform s, double to)
        {
            s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(Math.Max(0, Math.Min(1, to)), TimeSpan.FromMilliseconds(650))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        public static void FadeIn(FrameworkElement e)
        {
            var tt = new TranslateTransform(0, 10);
            e.RenderTransform = tt;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        }

        public static void Pulse(UIElement e, bool on)
        {
            if (on)
                e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            else e.BeginAnimation(UIElement.OpacityProperty, null);
        }

        // key/value table, Settings style
        public static UIElement KeyValues(IList<KeyValuePair<string, UIElement>> rows, double keyWidth)
        {
            var s = new StackPanel();
            for (int i = 0; i < rows.Count; i++)
            {
                var g = new Grid { MinHeight = 36 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(keyWidth) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var k = T(rows[i].Key, 13, null, Text2);
                k.VerticalAlignment = VerticalAlignment.Center;
                k.ToolTip = rows[i].Key;
                g.Children.Add(k);
                var v = rows[i].Value as FrameworkElement;
                if (v != null) v.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(rows[i].Value, 1);
                g.Children.Add(rows[i].Value);
                var b = new Border { Child = g, Padding = new Thickness(0, 6, 0, 6) };
                if (i < rows.Count - 1) { b.BorderBrush = Line; b.BorderThickness = new Thickness(0, 0, 0, 1); }
                s.Children.Add(b);
            }
            return s;
        }

        public static KeyValuePair<string, UIElement> KV(string k, string v, Brush fg = null)
        {
            var t = T(string.IsNullOrEmpty(v) ? "—" : v, 13, null, fg);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.ToolTip = v;
            return new KeyValuePair<string, UIElement>(k, t);
        }

        public static KeyValuePair<string, UIElement> KV(string k, UIElement v)
        {
            return new KeyValuePair<string, UIElement>(k, v);
        }

        // two columns side by side
        public static Grid TwoColumns(UIElement a, UIElement b, double gap = 40)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(a);
            Grid.SetColumn(b, 2);
            g.Children.Add(b);
            return g;
        }

        public static FrameworkElement DriveIcon(DiskRecord d, double w = 30, double h = 24)
        {
            Color c1, c2;
            if (d.BusType == 7) { c1 = (Color)ColorConverter.ConvertFromString("#FFB340"); c2 = (Color)ColorConverter.ConvertFromString("#FF8A00"); }
            else if (d.IsNvme) { c1 = (Color)ColorConverter.ConvertFromString("#8E8E93"); c2 = (Color)ColorConverter.ConvertFromString("#48484A"); }
            else { c1 = (Color)ColorConverter.ConvertFromString("#D1D1D6"); c2 = (Color)ColorConverter.ConvertFromString("#A1A1A6"); }
            var g = new Grid { Width = w, Height = h };
            g.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(h * 0.22),
                Background = new LinearGradientBrush(c1, c2, 90),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
                BorderThickness = new Thickness(0.5)
            });
            g.Children.Add(new Border
            {
                Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, h * 0.3, 4, 0)
            });
            g.Children.Add(new Sh.Ellipse
            {
                Width = h * 0.16, Height = h * 0.16, Fill = Br("#30D158"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, h * 0.2, h * 0.2)
            });
            return g;
        }
    }

    class Cell
    {
        public TextBlock Value, Sub, Note;
        public ScaleTransform Scale;
    }

    // ---------------------------------------------------------------- main window
    class MainWindow
    {
        public Window Window;
        readonly bool admin, demo;
        readonly GuiOptions options;
        List<DiskRecord> disks = new List<DiskRecord>();
        DiskRecord sel;
        int selNumber = -1;
        string logPath;
        readonly object logLock = new object();
        readonly List<BenchSession> sessions = new List<BenchSession>();
        bool maximized;
        Rect restore;

        ListBox DiskList;
        TextBlock HdrTitle, HdrSub, LoadingText;
        ContentControl Page;
        Grid Loading, Outer;
        RadioButton TabOverview, TabSmart, TabBench, TabRepair;
        readonly List<MaintEntry> maint = new List<MaintEntry>();
        readonly Dictionary<int, FrameworkElement> repairPages = new Dictionary<int, FrameworkElement>();
        bool maintRunning;
        Border Root, ShadowBorder, Sidebar, AdminBanner;
        ScrollViewer Scroll;
        Button BtnRefresh;
        StackPanel PrefsHost;

        // benchmark
        FrameworkElement benchPage;
        StackPanel benchControls;
        RadioButton[] sizeR, runsR, timeR, profR;
        CheckBox readOnlyBox;
        Button startBtn;
        ProgressBar prog;
        TextBlock statusText;
        Button statusLink;
        ContentControl resultsHost;
        Border expectHost;
        TextBlock liveText;
        Expectation benchExp;      // expected speeds of the disk under test (fixed when the test starts)
        Dictionary<string, Cell> cells = new Dictionary<string, Cell>();
        volatile bool benchCancel;
        bool benchRunning, closeAfterBench, refreshAfterBench;
        System.Windows.Threading.DispatcherTimer devTimer;

        T F<T>(string n) where T : class { return (T)Window.FindName(n); }
        void UI(Action a) { Window.Dispatcher.BeginInvoke(a); }

        public MainWindow(bool admin, GuiOptions go, bool dark)
        {
            this.admin = admin;
            this.demo = go.Demo;
            this.options = go;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DiskBench.MainWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Theme.Apply(dark, Window.Resources);

            DiskList = F<ListBox>("DiskList");
            HdrTitle = F<TextBlock>("HdrTitle");
            HdrSub = F<TextBlock>("HdrSub");
            LoadingText = F<TextBlock>("LoadingText");
            Page = F<ContentControl>("Page");
            Loading = F<Grid>("Loading");
            Outer = F<Grid>("Outer");
            TabOverview = F<RadioButton>("TabOverview");
            TabSmart = F<RadioButton>("TabSmart");
            TabBench = F<RadioButton>("TabBench");
            TabRepair = F<RadioButton>("TabRepair");
            Root = F<Border>("Root");
            ShadowBorder = F<Border>("ShadowBorder");
            Sidebar = F<Border>("Sidebar");
            AdminBanner = F<Border>("AdminBanner");
            Scroll = F<ScrollViewer>("Scroll");
            BtnRefresh = F<Button>("BtnRefresh");
            PrefsHost = F<StackPanel>("PrefsHost");

            try { F<System.Windows.Controls.Image>("AppIcon").Source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location).Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); } catch { }
            AdminBanner.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
            ApplyTexts();
            BuildPrefs();

            F<Button>("BtnClose").Click += (s, e) => Window.Close();
            F<Button>("BtnMin").Click += (s, e) => Window.WindowState = WindowState.Minimized;
            F<Button>("BtnMax").Click += (s, e) => ToggleMax();
            Window.StateChanged += (s, e) =>
            {
                if (Window.WindowState == WindowState.Maximized)
                    UI(() => { Window.WindowState = WindowState.Normal; if (!maximized) ToggleMax(); });
            };
            F<Button>("BtnElevate").Click += (s, e) =>
            {
                if (benchRunning || maintRunning) return;
                Program.ReleaseInstance();
                if (Program.Elevate(new[] { "--elevated" })) Application.Current.Shutdown();
                else Program.ReacquireInstance();   // UAC cancelled: keep running as before
            };
            BtnRefresh.Click += (s, e) => LoadDisks();
            F<Button>("BtnOpenLog").Click += (s, e) => { if (!demo && File.Exists(logPath)) Program.OpenFile(logPath); };
            F<Button>("BtnOpenFolder").Click += (s, e) =>
            {
                if (demo) return;
                try
                {
                    if (File.Exists(logPath)) Process.Start("explorer.exe", "/select," + Program.Quote(logPath));
                    else Process.Start("explorer.exe", Program.Quote(Program.ReportsFolder()));
                }
                catch { }
            };
            DiskList.SelectionChanged += (s, e) =>
            {
                var it = DiskList.SelectedItem as ListBoxItem;
                if (it == null) return;
                sel = (DiskRecord)it.Tag;
                selNumber = sel.Number;
                ShowPage();
            };

            // refresh automatically when a disk is plugged in or removed
            devTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            devTimer.Tick += (s, e) =>
            {
                devTimer.Stop();
                if (benchRunning || maintRunning) { refreshAfterBench = true; return; }
                if (Loading.Visibility == Visibility.Visible) { devTimer.Start(); return; }
                LoadDisks();
            };
            if (!demo)
                Window.SourceInitialized += (s, e) =>
                {
                    var src = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
                    if (src != null) src.AddHook(WndProc);
                };
            TabOverview.Checked += (s, e) => ShowPage();
            TabSmart.Checked += (s, e) => ShowPage();
            TabBench.Checked += (s, e) => ShowPage();
            TabRepair.Checked += (s, e) => ShowPage();
            if (go.Tab == "smart") TabSmart.IsChecked = true;
            else if (go.Tab == "bench") TabBench.IsChecked = true;
            else if (go.Tab == "repair") TabRepair.IsChecked = true;
            Window.Closing += (s, e) =>
            {
                if (!benchRunning) return;
                var r = MessageBox.Show(Window, L.T("A speed test is running. Stop it and close DiskBench?"), "DiskBench",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                e.Cancel = true;
                if (r == MessageBoxResult.Yes) { benchCancel = true; closeAfterBench = true; }
            };

            logPath = Program.NewLogPath(null);
            Window.Loaded += (s, e) => LoadDisks();
        }

        // WM_DEVICECHANGE: a volume arrived (0x8000) or was removed (0x8004) -> reload the list after 3 s
        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0219)
            {
                long ev = wParam.ToInt64();
                if (ev == 0x8000 || ev == 0x8004) { devTimer.Stop(); devTimer.Start(); }
            }
            return IntPtr.Zero;
        }

        // texts defined in the XAML layout
        void ApplyTexts()
        {
            F<TextBlock>("SideDisksLabel").Text = L.T("Disks");
            F<TextBlock>("AdminTitle").Text = L.T("Limited mode");
            F<TextBlock>("AdminText").Text = L.T("Without administrator rights the SMART data cannot be read.");
            F<Button>("BtnElevate").Content = L.T("Restart as administrator");
            BtnRefresh.Content = "↻   " + L.T("Refresh disks");
            F<Button>("BtnOpenLog").Content = "☰   " + L.T("Open report");
            F<Button>("BtnOpenFolder").Content = "▢   " + L.T("Reports folder");
            F<TextBlock>("LoadingTitle").Text = L.T("Scanning disks");
            LoadingText.Text = L.T("Reading information...");
            TabOverview.Content = L.T("Overview");
            TabBench.Content = L.T("Benchmark");
            TabRepair.Content = L.T("Repair");
            F<Button>("BtnMin").ToolTip = L.T("Minimize");
            F<Button>("BtnMax").ToolTip = maximized ? L.T("Restore") : L.T("Maximize");
            F<Button>("BtnClose").ToolTip = L.T("Close");
            F<TextBlock>("VersionText").Text = "DiskBench " + Program.Version + (demo ? "  ·  demo" : admin ? "  ·  " + L.T("administrator") : "");
        }

        // language and dark mode, at the bottom of the sidebar
        void BuildPrefs()
        {
            PrefsHost.Children.Clear();
            RadioButton[] langs;
            int cur = Array.IndexOf(L.Languages, L.Lang);
            var seg = Segmented("lang", L.Languages.Select(x => x.ToUpperInvariant()).ToArray(), L.Languages.Cast<object>().ToArray(), cur < 0 ? 0 : cur, out langs);
            for (int i = 0; i < langs.Length; i++) { langs[i].MinWidth = 44; langs[i].ToolTip = L.LanguageNames[i]; }
            var darkBox = new CheckBox { Style = (Style)Window.FindResource("Switch"), IsChecked = Theme.Dark, Content = UX.T(L.T("Dark mode"), 13), VerticalAlignment = VerticalAlignment.Center };
            PrefsHost.Children.Add(UX.M(UX.T(L.T("Language"), 11.5, FontWeights.SemiBold, UX.Text3), 0, 0, 0, 6));
            PrefsHost.Children.Add(seg);
            PrefsHost.Children.Add(UX.M(darkBox, 0, 12, 0, 0));
            foreach (var r in langs)
            {
                var rb = r;
                rb.Checked += (s, e) => ApplyPrefs((string)rb.Tag, Theme.Dark);
            }
            darkBox.Checked += (s, e) => ApplyPrefs(L.Lang, true);
            darkBox.Unchecked += (s, e) => ApplyPrefs(L.Lang, false);
        }

        void ApplyPrefs(string lang, bool dark)
        {
            if (lang == L.Lang && dark == Theme.Dark) return;
            if (benchRunning || maintRunning)
            {
                MessageBox.Show(Window, L.T("Wait until the current operation is finished."), "DiskBench");
                UI(BuildPrefs);
                return;
            }
            bool langChanged = lang != L.Lang;
            L.SetLanguage(lang);
            Theme.Apply(dark, Window.Resources);
            if (!demo) { Settings.Language = lang; Settings.Dark = dark; Settings.Save(); }
            ApplyTexts();
            UI(BuildPrefs);
            benchPage = null; benchViews.Clear(); benchDisk = -1; repairPages.Clear(); cells.Clear();
            if (langChanged) LoadDisks();     // engine texts (health, notes) are rebuilt in the new language
            else PopulateList();
        }

        void ToggleMax()
        {
            var bm = F<Button>("BtnMax");
            if (!maximized)
            {
                restore = new Rect(Window.Left, Window.Top, Window.Width, Window.Height);
                var wa = SystemParameters.WorkArea;
                Window.Left = wa.Left; Window.Top = wa.Top; Window.Width = wa.Width; Window.Height = wa.Height;
                Outer.Margin = new Thickness(0);
                Root.CornerRadius = new CornerRadius(0);
                Sidebar.CornerRadius = new CornerRadius(0);
                ShadowBorder.Visibility = Visibility.Collapsed;
                maximized = true;
                bm.Tag = "M2.5,0.5 L9.5,0.5 L9.5,7.5 M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z"; bm.ToolTip = L.T("Restore");
            }
            else
            {
                Window.Left = restore.Left; Window.Top = restore.Top; Window.Width = restore.Width; Window.Height = restore.Height;
                Outer.Margin = new Thickness(18);
                Root.CornerRadius = new CornerRadius(12);
                Sidebar.CornerRadius = new CornerRadius(12, 0, 0, 12);
                ShadowBorder.Visibility = Visibility.Visible;
                maximized = false;
                bm.Tag = "M0.5,0.5 L9.5,0.5 L9.5,9.5 L0.5,9.5 Z"; bm.ToolTip = L.T("Maximize");
            }
        }

        // ------------------------------------------------ disks
        void LoadDisks()
        {
            if (benchRunning || maintRunning) return;
            if (demo)
            {
                disks = Demo.Disks();
                Loading.Visibility = Visibility.Collapsed;
                PopulateList();
                return;
            }
            Loading.Visibility = Visibility.Visible;
            BtnRefresh.IsEnabled = false;
            var t = new Thread(() =>
            {
                List<DiskRecord> list = null;
                string err = null;
                try { list = DiskInfo.Collect(m => UI(() => LoadingText.Text = m)); }
                catch (Exception ex) { err = ex.Message; }
                UI(() =>
                {
                    BtnRefresh.IsEnabled = true;
                    Loading.Visibility = Visibility.Collapsed;
                    if (err != null) { MessageBox.Show(Window, L.T("The scan failed:") + " " + err, "DiskBench"); return; }
                    disks = list;
                    PopulateList();
                    WriteLogAsync();
                });
            }) { IsBackground = true };
            t.Start();
        }

        void PopulateList()
        {
            DiskList.Items.Clear();
            ListBoxItem first = null, match = null;
            foreach (var d in disks)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var icon = UX.DriveIcon(d);
                icon.Margin = new Thickness(0, 0, 11, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(icon);
                string letters = string.Join(" ", d.Partitions.Where(p => p.Letter != '\0').Select(p => p.Letter + ":").ToArray());
                var txt = UX.V(UX.T(d.Model, 13, FontWeights.Medium),
                               UX.T(Fmt.Bytes(d.Size) + "  ·  " + d.BusName + (letters != "" ? "  ·  " + letters : ""), 11.5, null, UX.Text2));
                Grid.SetColumn(txt, 1);
                g.Children.Add(txt);
                string label; Brush fill, tc;
                UX.Health(d.HealthLevel, out label, out fill, out tc);
                var dot = UX.Dot(fill, 9);
                dot.Margin = new Thickness(8, 0, 2, 0);
                dot.ToolTip = L.T("Health:") + " " + label;
                Grid.SetColumn(dot, 2);
                g.Children.Add(dot);
                var it = new ListBoxItem { Content = g, Tag = d };
                DiskList.Items.Add(it);
                if (first == null) first = it;
                if (d.Number == selNumber) match = it;
            }
            var toSelect = match ?? first;
            if (toSelect != null) { DiskList.SelectedItem = null; DiskList.SelectedItem = toSelect; }
            else ShowPage();
        }

        // ------------------------------------------------ navigation
        void ShowPage()
        {
            FrameworkElement page;
            if (TabBench.IsChecked == true)
            {
                if (benchPage == null) benchPage = BuildBench();
                // the test runs on the disk selected in the left column
                var target = BenchTarget(sel);
                HdrTitle.Text = sel != null ? sel.Model : L.T("Benchmark");
                HdrSub.Text = sel == null ? L.T("Select a disk in the left column")
                    : target != null ? L.F("Speed test  ·  disk {0}  ·  drive {1}:  ·  {2} free", sel.Number, target.Letter, Fmt.Bytes(target.Free))
                    : L.T("This disk has no volume with a drive letter, so it cannot be tested (format it or assign a letter in Disk Management)");
                if (!benchRunning)
                {
                    SwitchBenchDisk(sel);
                    UpdateExpectation(sel);
                    startBtn.IsEnabled = target != null;
                }
                page = benchPage;
            }
            else if (sel == null)
            {
                HdrTitle.Text = "DiskBench";
                HdrSub.Text = L.T("No disks found");
                page = UX.Card(UX.Wrap(L.T("No disks were found. Press \"Refresh disks\" to try again."), 14, UX.Text2));
            }
            else if (TabRepair.IsChecked == true)
            {
                HdrTitle.Text = sel.Model;
                HdrSub.Text = L.F("Safe checks and repairs  ·  disk {0}  ·  your files are not touched", sel.Number);
                page = GetRepairPage(sel);
            }
            else
            {
                HdrTitle.Text = sel.Model;
                HdrSub.Text = L.F("Disk {0}  ·  {1}  ·  {2}  ·  {3}", sel.Number, Fmt.Bytes(sel.Size), sel.BusName, sel.MediaName);
                page = TabSmart.IsChecked == true ? BuildSmart(sel) : BuildOverview(sel);
            }
            Page.Content = page;
            Scroll.ScrollToTop();
            UX.FadeIn(Page);
        }

        // ------------------------------------------------ overview
        FrameworkElement BuildOverview(DiskRecord d)
        {
            var root = new StackPanel();
            string label; Brush fill, tc;
            UX.Health(d.HealthLevel, out label, out fill, out tc);

            // main card with the ring
            double frac = d.LifePercent.HasValue ? d.LifePercent.Value / 100.0 : (d.HealthLevel >= 0 ? 1 : 0);
            var center = UX.V(UX.T(label, 26, FontWeights.SemiBold, tc),
                              UX.T(d.LifePercent.HasValue ? L.F("Remaining life {0}%", d.LifePercent) : L.T("Health status"), 12, null, UX.Text2));
            foreach (TextBlock t in ((StackPanel)center).Children) t.HorizontalAlignment = HorizontalAlignment.Center;
            var ring = UX.Ring(frac, fill, center, 176, 14);
            ring.VerticalAlignment = VerticalAlignment.Top;

            var right = new StackPanel { Margin = new Thickness(36, 4, 0, 0) };
            right.Children.Add(UX.T(L.T("Health status"), 17, FontWeights.SemiBold));
            if (d.HealthLevel == 0 && d.HealthReasons.Count == 0)
                right.Children.Add(UX.M(UX.Wrap(!d.HealthFromWindowsOnly ? L.T("No problems found: all SMART values are within the normal range.")
                    : L.T("Windows considers the disk healthy, but the SMART data cannot be read."), 13.5, UX.Text2), 0, 6, 0, 0));
            else if (d.HealthLevel < 0)
                right.Children.Add(UX.M(UX.Wrap(L.T("The health status cannot be determined: SMART data not available."), 13.5, UX.Text2), 0, 6, 0, 0));
            foreach (var r in d.HealthReasons)
            {
                var row = UX.H(UX.M(UX.Dot(fill, 7), 0, 0, 9, 0), UX.Wrap(r, 13.5));
                row.Margin = new Thickness(0, 6, 0, 0);
                right.Children.Add(row);
            }
            var tiles = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
            Brush tempBrush = UX.Text;
            if (d.TemperatureC.HasValue)
            {
                int lim = d.IsSsd ? 70 : 55;
                if (d.TemperatureC.Value >= lim) tempBrush = UX.RedText;
                else if (d.TemperatureC.Value >= lim - 10) tempBrush = UX.OrangeText;
            }
            tiles.Children.Add(Tile(L.T("Temperature"), d.TemperatureC.HasValue ? d.TemperatureC + " °C" : "—",
                d.TemperatureMaxC.HasValue ? L.F("highest {0} °C", d.TemperatureMaxC) : null, tempBrush));
            tiles.Children.Add(Tile(L.T("Power-on hours"), d.PowerOnHours.HasValue ? d.PowerOnHours.Value.ToString("N0") + " h" : "—",
                d.PowerOnHours.HasValue ? L.F("about {0:0.#} days", d.PowerOnHours.Value / 24.0) : null, UX.Text));
            tiles.Children.Add(Tile(L.T("Power cycles"), d.PowerCycles.HasValue ? d.PowerCycles.Value.ToString("N0") : "—", null, UX.Text));
            if (d.IsSsd || d.LifePercent.HasValue)
                tiles.Children.Add(Tile(L.T("Remaining life"), d.LifePercent.HasValue ? d.LifePercent + "%" : "—", null,
                    d.LifePercent.HasValue && d.LifePercent <= 10 ? UX.OrangeText : UX.Text));
            tiles.Children.Add(Tile(L.T("Data written"), d.HostWrittenBytes.HasValue ? Fmt.Bytes(d.HostWrittenBytes.Value) : "—",
                d.HostWrittenNote != "" ? L.T("estimate") : null, UX.Text));
            tiles.Children.Add(Tile(L.T("Data read"), d.HostReadBytes.HasValue ? Fmt.Bytes(d.HostReadBytes.Value) : "—", null, UX.Text));
            right.Children.Add(tiles);

            var hero = new Grid();
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition());
            hero.Children.Add(ring);
            Grid.SetColumn(right, 1);
            hero.Children.Add(right);
            root.Children.Add(UX.Card(hero, 28));

            // information
            var left = new List<KeyValuePair<string, UIElement>>
            {
                UX.KV(L.T("Model"), d.Model), UX.KV(L.T("Serial number"), d.Serial), UX.KV(L.T("Firmware"), d.Firmware),
                UX.KV(L.T("Capacity"), Fmt.Bytes(d.Size) + "  (" + Fmt.BytesBin(d.Size) + ")"),
                UX.KV(L.T("Interface"), d.BusName), UX.KV(L.T("Type"), d.MediaName)
            };
            var rightKv = new List<KeyValuePair<string, UIElement>>
            {
                UX.KV(L.T("Sectors"), L.F("{0} B logical  ·  {1}", d.LogicalSector, d.PhysicalSector > 0 ? L.F("{0} B physical", d.PhysicalSector) : "—")),
                UX.KV(L.T("Partitions"), d.PartitionStyle == 1 ? "MBR" : d.PartitionStyle == 2 ? "GPT" : d.PartitionStyle == 0 ? L.T("Not initialized") : "—"),
                UX.KV(L.T("System disk"), d.IsSystem || d.IsBoot ? L.T("Yes") : L.T("No")),
                UX.KV(L.T("Windows status"), Report.WindowsHealth(d), d.HealthStatus == 1 ? UX.OrangeText : d.HealthStatus == 2 ? UX.RedText : null),
                UX.KV(L.T("Operational status"), d.OperationalStatus),
                UX.KV(L.T("SMART source"), d.Smart != null ? ShortSource(d.Smart.Source) : L.T("Not available"))
            };
            root.Children.Add(UX.Card(UX.V(UX.Title(L.T("Information")),
                UX.TwoColumns(UX.KeyValues(left, 140), UX.KeyValues(rightKv, 140)))));

            // volumes
            var vols = new StackPanel();
            vols.Children.Add(UX.Title(L.T("Volumes")));
            var lettered = d.Partitions.Where(p => p.Letter != '\0').ToList();
            var hidden = d.Partitions.Where(p => p.Letter == '\0').ToList();
            if (d.Partitions.Count == 0) vols.Children.Add(UX.T(L.T("No partitions"), 13, null, UX.Text2));
            foreach (var p in lettered) vols.Children.Add(VolumeRow(p));
            if (hidden.Count > 0)
            {
                var hs = string.Join("   ·   ", hidden.Select(p => (p.Kind != "" ? p.Kind : L.F("Partition {0}", p.Number)) + "  " + Fmt.Bytes(p.Size)).ToArray());
                vols.Children.Add(UX.M(UX.Wrap(L.T("Partitions without a letter:") + "  " + hs, 12, UX.Text3), 0, lettered.Count > 0 ? 6 : 0, 0, 0));
            }
            root.Children.Add(UX.Card(vols));

            if (d.Notes.Count > 0)
            {
                var n = new StackPanel();
                n.Children.Add(UX.Title(L.T("Diagnostics")));
                foreach (var s in d.Notes) n.Children.Add(UX.M(UX.Wrap("•  " + s, 12.5, UX.Text2), 0, 0, 0, 5));
                root.Children.Add(UX.Card(n));
            }
            return root;
        }

        static string ShortSource(string s)
        {
            if (s.StartsWith("NVMe")) return "NVMe Health Log";
            if (s.StartsWith("ATA")) return "ATA pass-through";
            if (s.StartsWith("SCSI")) return L.T("SAT (USB enclosure)");
            if (s.StartsWith("WMI")) return "WMI";
            return s;
        }

        static Border Tile(string label, string value, string sub, Brush valueBrush)
        {
            var s = UX.V(UX.T(label, 11.5, null, UX.Text2), UX.M(UX.T(value, 20, FontWeights.SemiBold, valueBrush), 0, 2, 0, 0));
            if (sub != null) s.Children.Add(UX.T(sub, 11, null, UX.Text3));
            return new Border
            {
                Background = UX.Fill, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 10, 10), MinWidth = 138, Child = s
            };
        }

        static FrameworkElement VolumeRow(PartitionInfo p)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var badge = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = UX.AccentSoft,
                Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = p.Letter + ":", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = UX.Accent,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            g.Children.Add(badge);

            var info = new StackPanel();
            var top = new Grid();
            top.Children.Add(UX.T(p.Label != "" ? p.Label : L.F("Volume {0}:", p.Letter), 14, FontWeights.Medium));
            var free = UX.T(p.Total > 0 ? L.F("{0} free of {1}", Fmt.Bytes(p.Free), Fmt.Bytes(p.Total)) : Fmt.Bytes(p.Size), 12.5, null, UX.Text2);
            free.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(free);
            info.Children.Add(top);
            double used = p.Total > 0 ? (double)(p.Total - p.Free) / p.Total : 0;
            ScaleTransform sc;
            var bar = UX.Bar(used, used >= 0.9 ? UX.Orange : UX.Accent, 8, out sc);
            bar.Margin = new Thickness(0, 8, 0, 6);
            info.Children.Add(bar);
            info.Children.Add(UX.T((p.FileSystem != "" ? p.FileSystem : "—") + "  ·  " + (p.Kind != "" ? p.Kind : L.F("Partition {0}", p.Number)) + "  ·  " + L.F("{0:0}% used", used * 100),
                11.5, null, UX.Text3));
            Grid.SetColumn(info, 1);
            g.Children.Add(info);
            return g;
        }

        // ------------------------------------------------ SMART
        FrameworkElement BuildSmart(DiskRecord d)
        {
            var root = new StackPanel();
            var s = d.Smart;
            if (s == null)
            {
                var c = new StackPanel();
                c.Children.Add(UX.T(L.T("SMART data not available"), 17, FontWeights.SemiBold));
                c.Children.Add(UX.M(UX.Wrap(!admin
                    ? L.T("DiskBench is running without administrator rights. Use \"Restart as administrator\" in the sidebar to read SMART data.")
                    : L.T("The disk or the controller does not expose SMART data (this happens with some USB enclosures, RAID controllers and virtual disks)."), 13.5, UX.Text2), 0, 6, 0, 10));
                foreach (var n in d.Notes) c.Children.Add(UX.M(UX.Wrap("•  " + n, 12, UX.Text3), 0, 0, 0, 4));
                root.Children.Add(UX.Card(c));
            }
            else if (s.Nvme != null)
            {
                var n = s.Nvme;
                Brush ok = UX.GreenText;
                var a = new List<KeyValuePair<string, UIElement>>
                {
                    UX.KV("Critical Warning", n.CriticalWarning == 0 ? L.T("None") : "0x" + n.CriticalWarning.ToString("X2"), n.CriticalWarning == 0 ? ok : UX.RedText),
                    UX.KV(L.T("Temperature"), n.TemperatureC + " °C"),
                    UX.KV(L.T("Available spare"), L.F("{0}%  (threshold {1}%)", n.AvailableSpare, n.SpareThreshold), n.AvailableSpare < n.SpareThreshold ? UX.RedText : null),
                    UX.KV(L.T("Percentage used"), n.PercentUsed + "%", n.PercentUsed >= 90 ? UX.OrangeText : null),
                    UX.KV(L.T("Data read"), Fmt.Bytes(n.DataUnitsRead * 512000.0) + "  (" + L.F("{0:N0} units", n.DataUnitsRead) + ")"),
                    UX.KV(L.T("Data written"), Fmt.Bytes(n.DataUnitsWritten * 512000.0) + "  (" + L.F("{0:N0} units", n.DataUnitsWritten) + ")"),
                    UX.KV(L.T("Read commands"), n.HostReadCommands.ToString("N0")),
                    UX.KV(L.T("Write commands"), n.HostWriteCommands.ToString("N0")),
                    UX.KV(L.T("Controller busy time"), n.BusyMinutes.ToString("N0") + " min")
                };
                var b = new List<KeyValuePair<string, UIElement>>
                {
                    UX.KV(L.T("Power cycles"), n.PowerCycles.ToString("N0")),
                    UX.KV(L.T("Power-on hours"), n.PowerOnHours.ToString("N0") + " h"),
                    UX.KV(L.T("Unsafe shutdowns"), n.UnsafeShutdowns.ToString("N0")),
                    UX.KV(L.T("Integrity errors"), n.MediaErrors.ToString("N0"), n.MediaErrors > 0 ? UX.RedText : ok),
                    UX.KV(L.T("Error log entries"), n.ErrorLogEntries.ToString("N0")),
                    UX.KV(L.T("Time above warning temp."), n.WarningTempMinutes.ToString("N0") + " min"),
                    UX.KV(L.T("Time above critical temp."), n.CriticalTempMinutes.ToString("N0") + " min", n.CriticalTempMinutes > 0 ? UX.OrangeText : null)
                };
                for (int i = 0; i < n.Sensors.Count; i++) b.Add(UX.KV(L.F("Temperature sensor {0}", i + 1), n.Sensors[i] + " °C"));
                root.Children.Add(UX.Card(UX.V(UX.Title("NVMe  ·  SMART / Health Information"),
                    UX.TwoColumns(UX.KeyValues(a, 180), UX.KeyValues(b, 200)))));
            }
            else
            {
                root.Children.Add(UX.Card(UX.V(UX.Title(L.T("SMART attributes") + (s.ChecksumOk ? "" : "  ·  " + L.T("invalid checksum"))), AtaTable(s)), 24));
            }

            if (d.Reliability.Count > 0)
            {
                var kv = d.Reliability.Select(x => UX.KV(x.Key, x.Value)).ToList();
                int half = (kv.Count + 1) / 2;
                root.Children.Add(UX.Card(UX.V(UX.Title(L.T("Windows reliability counters")),
                    UX.TwoColumns(UX.KeyValues(kv.Take(half).ToList(), 190), UX.KeyValues(kv.Skip(half).ToList(), 190)))));
            }
            if (s != null) root.Children.Add(UX.M(UX.T(L.T("Source:") + " " + s.Source, 11.5, null, UX.Text3), 4, 0, 0, 0));
            return root;
        }

        static UIElement AtaTable(SmartData s)
        {
            var g = new Grid();
            double[] widths = { 28, 46, -1, 80, 80, 70, 150 };
            foreach (var w in widths)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            string[] head = { "", "ID", L.T("Attribute"), L.T("Current"), L.T("Worst"), L.T("Threshold"), L.T("Raw value") };
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            for (int c = 0; c < head.Length; c++)
            {
                var t = UX.T(head[c], 11.5, FontWeights.SemiBold, UX.Text3);
                t.VerticalAlignment = VerticalAlignment.Center;
                if (c >= 3) t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(t, c);
                g.Children.Add(t);
            }
            int row = 1;
            foreach (var a in s.Attributes)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
                var bg = new Border { Background = row % 2 == 1 ? UX.Row : Brushes.Transparent, CornerRadius = new CornerRadius(6) };
                Grid.SetRow(bg, row);
                Grid.SetColumnSpan(bg, widths.Length);
                g.Children.Add(bg);
                bool warn = (a.Id == 0x05 || a.Id == 0xC5 || a.Id == 0xC6) && (a.Raw & 0xFFFFFFFF) > 0;
                Brush st = a.Failing ? UX.Red : warn ? UX.Orange : UX.Green;
                var dot = UX.Dot(st, 8);
                dot.HorizontalAlignment = HorizontalAlignment.Center;
                dot.ToolTip = a.Failing ? L.T("Below threshold") : warn ? L.T("Caution") : "OK";
                string hex = "";
                for (int b = 5; b >= 0; b--) hex += a.RawBytes[b].ToString("X2");
                var cellsTxt = new[] { a.Id.ToString("X2"), a.Name, a.Current.ToString(), a.Worst.ToString(),
                                       a.HasThreshold ? a.Threshold.ToString() : "—", a.Raw.ToString("N0") };
                Grid.SetRow(dot, row);
                g.Children.Add(dot);
                for (int c = 0; c < cellsTxt.Length; c++)
                {
                    var t = UX.T(cellsTxt[c], 13, c == 1 ? (FontWeight?)FontWeights.Medium : null,
                        c == 0 ? UX.Text2 : (a.Failing && c >= 2 && c <= 4) ? UX.RedText : UX.Text);
                    t.VerticalAlignment = VerticalAlignment.Center;
                    if (c >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
                    if (c == 5) { t.ToolTip = "Hex: " + hex; t.Margin = new Thickness(0, 0, 6, 0); }
                    if (c == 1) t.ToolTip = a.Name + (a.Prefail ? "  (pre-fail)" : "");
                    Grid.SetRow(t, row);
                    Grid.SetColumn(t, c + 1);
                    g.Children.Add(t);
                }
                row++;
            }
            return g;
        }

        // ------------------------------------------------ repair (safe checks and maintenance)
        FrameworkElement GetRepairPage(DiskRecord d)
        {
            FrameworkElement p;
            string key = d.Serial + "|" + d.Model;
            if (repairPages.TryGetValue(d.Number, out p) && (string)p.Tag == key) return p;
            p = BuildRepair(d);
            p.Tag = key;
            repairPages[d.Number] = p;
            return p;
        }

        void SetBusy(bool busy)
        {
            maintRunning = busy;
            DiskList.IsEnabled = !busy && !benchRunning;
            BtnRefresh.IsEnabled = !busy && !benchRunning;
            PrefsHost.IsEnabled = !busy && !benchRunning;
            if (!busy && refreshAfterBench) { refreshAfterBench = false; devTimer.Stop(); devTimer.Start(); }
        }

        void AddMaint(DiskRecord d, string title, IEnumerable<string> lines)
        {
            var e = new MaintEntry { Disk = d.Number, Model = d.Model, Title = title };
            e.Lines.AddRange(lines);
            maint.Add(e);
            WriteLogAsync();
        }

        static Brush LevelBrush(FindingLevel l)
        {
            return l == FindingLevel.Ok ? UX.Green : l == FindingLevel.Warn ? UX.Orange : l == FindingLevel.Problem ? UX.Red : UX.Accent;
        }

        static string LevelMark(FindingLevel l)
        {
            return l == FindingLevel.Ok ? "OK" : l == FindingLevel.Warn ? L.T("WARNING") : l == FindingLevel.Problem ? L.T("PROBLEM") : "INFO";
        }

        void Busy() { MessageBox.Show(Window, L.T("Wait until the current operation is finished."), "DiskBench"); }

        FrameworkElement BuildRepair(DiskRecord d)
        {
            var root = new StackPanel();

            // safety promises, always visible
            root.Children.Add(new Border
            {
                Background = UX.OkSoft, CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 16, 22, 16), Margin = new Thickness(0, 0, 0, 18),
                Child = UX.V(UX.T(L.T("Your files are safe"), 15, FontWeights.SemiBold, UX.GreenText),
                    UX.M(UX.Wrap("•  " + L.T("DiskBench does not delete, move or change your files, and it never formats or changes partitions.") + "\n" +
                                 "•  " + L.T("Disk and file system checks are read-only; fixes that could touch your data are only suggested, never run automatically.") + "\n" +
                                 "•  " + L.T("No data leaves the PC: DiskBench does not use the internet and does not upload anything. Official websites open in your browser only if you click them.") + "\n" +
                                 "•  " + L.T("Firmware is never downloaded or installed: DiskBench only tells you whether an update is recommended and where to get it."), 12.5, UX.Text), 0, 6, 0, 0))
            });

            if (!admin)
                root.Children.Add(UX.M(UX.Soft(UX.Wrap(L.T("Without administrator rights many checks and the surface scan are not available. Use \"Restart as administrator\" in the sidebar."), 12.5, UX.OrangeText), UX.WarnSoft), 0, 0, 0, 4));

            // ---- check and repair
            var findingsHost = new StackPanel();
            var checkStatus = UX.T(L.T("The check covers health, TRIM, file system (read-only), free space, alignment and firmware."), 12.5, null, UX.Text2);
            checkStatus.TextWrapping = TextWrapping.Wrap;
            var checkBtn = new Button { Style = (Style)Window.FindResource("Primary"), Content = L.T("Start check"), MinWidth = 170 };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(UX.V(UX.Title(L.T("Check and repair")), UX.M(checkStatus, 0, -6, 20, 0)));
            Grid.SetColumn(checkBtn, 1);
            checkBtn.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(checkBtn);
            root.Children.Add(UX.Card(UX.V(head, UX.M(findingsHost, 0, 10, 0, 0))));

            checkBtn.Click += (s, e) =>
            {
                if (benchRunning || maintRunning) { Busy(); return; }
                SetBusy(true);
                checkBtn.IsEnabled = false;
                findingsHost.Children.Clear();
                var t = new Thread(() =>
                {
                    List<Finding> list = null; string err = null;
                    try
                    {
                        if (demo) { Thread.Sleep(600); list = Demo.Findings(d); }
                        else list = Repair.Analyze(d, admin, m => UI(() => checkStatus.Text = m));
                    }
                    catch (Exception ex) { err = ex.Message; Program.LogCrash(ex, "check"); }
                    UI(() =>
                    {
                        SetBusy(false);
                        checkBtn.IsEnabled = true;
                        checkBtn.Content = L.T("Check again");
                        if (err != null) { checkStatus.Text = L.T("The check failed:") + " " + err; checkStatus.Foreground = UX.RedText; return; }
                        int probs = list.Count(x => x.Level == FindingLevel.Problem), warns = list.Count(x => x.Level == FindingLevel.Warn);
                        checkStatus.Text = L.F("Check completed at {0:HH:mm}  ·  problems: {1}  ·  warnings: {2}", DateTime.Now, probs, warns);
                        checkStatus.Foreground = probs > 0 ? UX.RedText : warns > 0 ? UX.OrangeText : UX.GreenText;
                        for (int i = 0; i < list.Count; i++) findingsHost.Children.Add(FindingRow(d, list[i], i == list.Count - 1));
                        AddMaint(d, L.F("Check: problems {0}, warnings {1}", probs, warns),
                            list.Select(x => "[" + LevelMark(x.Level) + "] " + x.Title + (x.Level == FindingLevel.Ok ? "" : " — " + x.Detail)));
                    });
                }) { IsBackground = true };
                t.Start();
            };

            // ---- surface scan (read-only)
            var scanBtn = new Button { Style = (Style)Window.FindResource("Secondary"), Content = L.T("Start scan"), MinWidth = 150 };
            var scanProg = new ProgressBar { Minimum = 0, Maximum = 1, Margin = new Thickness(0, 14, 0, 6), Visibility = Visibility.Collapsed };
            var scanStats = UX.T("", 12.5, null, UX.Text2);
            var scanVerdict = UX.Wrap("", 13.5);
            var scanDesc = UX.Wrap(L.F("Reads the whole disk, from start to end, to find unreadable or very slow areas. It is read-only: it writes nothing and does not touch your files. On big or slow disks it can take a long time (about {0} at 300 MB/s); you can stop it whenever you want.",
                SurfaceScan.Duration(d.Size / 300e6)), 12.5, UX.Text2);
            var sh = new Grid();
            sh.ColumnDefinitions.Add(new ColumnDefinition());
            sh.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sh.Children.Add(UX.V(UX.Title(L.T("Surface scan (read only)")), UX.M(scanDesc, 0, -6, 20, 0)));
            Grid.SetColumn(scanBtn, 1);
            scanBtn.VerticalAlignment = VerticalAlignment.Center;
            sh.Children.Add(scanBtn);
            root.Children.Add(UX.Card(UX.V(sh, scanProg, scanStats, UX.M(scanVerdict, 0, 8, 0, 0))));

            bool scanCancel = false, scanning = false;
            scanBtn.Click += (s, e) =>
            {
                if (scanning) { scanCancel = true; scanBtn.IsEnabled = false; scanStats.Text = L.T("Stopping..."); return; }
                if (benchRunning || maintRunning) { Busy(); return; }
                if (!admin) { MessageBox.Show(Window, L.T("The scan requires DiskBench to run as administrator."), "DiskBench"); return; }
                if (d.HealthLevel == 2 && MessageBox.Show(Window, L.T("The disk is in CRITICAL condition: reading all of it puts it under stress and could make it worse.\n\nCopy your important data first. Start the scan anyway?"),
                        "DiskBench", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                scanning = true; scanCancel = false;
                SetBusy(true);
                scanBtn.Content = L.T("Stop");
                scanProg.Visibility = Visibility.Visible; scanProg.Value = 0;
                scanVerdict.Text = ""; scanStats.Foreground = UX.Text2;
                var t = new Thread(() =>
                {
                    SurfaceResult res = null; string err = null;
                    Action<SurfaceResult, double> progress = (r, frac) => UI(() =>
                    {
                        scanProg.Value = frac;
                        double eta = frac > 0.001 ? r.Seconds / frac - r.Seconds : 0;
                        scanStats.Text = L.F("{0:0.0}%  ·  {1} of {2}  ·  {3:N0} MB/s  ·  unreadable areas {4}  ·  slow areas {5}  ·  about {6} left",
                            frac * 100, Fmt.Bytes(r.BytesRead), Fmt.Bytes(r.Total), r.AvgMBps, r.BadOffsets.Count, r.SlowBlocks, SurfaceScan.Duration(eta));
                    });
                    try
                    {
                        res = demo ? Demo.Surface(d, progress, () => scanCancel)
                                   : SurfaceScan.Run(d.Number, (long)d.Size, d.LogicalSector, 0, progress, () => scanCancel);
                    }
                    catch (Exception ex) { err = DiskErrors.Describe(ex, L.T("while starting the scan")); }
                    UI(() =>
                    {
                        scanning = false;
                        SetBusy(false);
                        scanBtn.IsEnabled = true; scanBtn.Content = L.T("Start scan");
                        scanProg.Visibility = Visibility.Collapsed;
                        if (err != null) { scanVerdict.Text = err; scanVerdict.Foreground = UX.RedText; AddMaint(d, L.T("Surface scan not run"), new[] { err }); return; }
                        scanStats.Text = SurfaceScan.Summary(res);
                        scanVerdict.Text = SurfaceScan.Verdict(res);
                        bool bad = res.Error != null || res.BadOffsets.Count > 0;
                        scanVerdict.Foreground = bad ? UX.RedText : res.SlowBlocks > 20 ? UX.OrangeText : UX.GreenText;
                        var lines = new List<string> { SurfaceScan.Summary(res), SurfaceScan.Verdict(res) };
                        if (res.BadOffsets.Count > 0)
                            lines.Add(L.T("Unreadable areas at:") + " " + string.Join(", ", res.BadOffsets.Take(20).Select(o => Fmt.Bytes(o)).ToArray()) + (res.BadOffsets.Count > 20 ? " ..." : ""));
                        AddMaint(d, L.T("Surface scan (read only)"), lines);
                    });
                }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                t.Start();
            };
            return root;
        }

        UIElement FindingRow(DiskRecord d, Finding f, bool last)
        {
            var g = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = UX.Dot(LevelBrush(f.Level), 10);
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.Margin = new Thickness(0, 5, 14, 0);
            g.Children.Add(dot);
            var result = UX.Wrap("", 12.5);
            result.Visibility = Visibility.Collapsed;
            var text = UX.V(UX.T(f.Title, 14, FontWeights.SemiBold), UX.M(UX.Wrap(f.Detail, 12.5, UX.Text2), 0, 3, 0, 0), UX.M(result, 0, 6, 0, 0));
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            if (f.Action != null)
            {
                var b = new Button { Style = (Style)Window.FindResource("Secondary"), Content = f.Action.Label, MinWidth = 130 };
                if (!admin) { b.IsEnabled = false; b.ToolTip = L.T("DiskBench must be run as administrator."); }
                var action = f.Action;
                b.Click += (s, e) =>
                {
                    if (benchRunning || maintRunning) { Busy(); return; }
                    if (MessageBox.Show(Window, action.Confirm + "\n\n" + L.T("Do you want to continue?"), "DiskBench - " + action.Label, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    SetBusy(true);
                    b.IsEnabled = false;
                    result.Visibility = Visibility.Visible; result.Foreground = UX.Text2; result.Text = L.T("Working...");
                    var t = new Thread(() =>
                    {
                        string msg; bool ok;
                        try { msg = demo ? Demo.Action(action) : action.Run(); ok = true; }
                        catch (Exception ex) { msg = L.T("Failed:") + " " + ex.Message; ok = false; }
                        UI(() =>
                        {
                            SetBusy(false);
                            b.IsEnabled = !ok;
                            result.Text = msg; result.Foreground = ok ? UX.GreenText : UX.RedText;
                            AddMaint(d, action.Label + " — " + (ok ? L.T("done") : L.T("failed")), new[] { msg });
                        });
                    }) { IsBackground = true };
                    t.Start();
                };
                buttons.Children.Add(b);
            }
            if (f.Link != null)
            {
                var l = new Button { Style = (Style)Window.FindResource("SideAction"), Content = f.LinkLabel ?? L.T("Official website"), HorizontalAlignment = HorizontalAlignment.Right };
                string url = f.Link;
                l.ToolTip = url + "  (" + L.T("opens in the browser; DiskBench sends no data") + ")";
                l.Click += (s, e) => { try { Process.Start(url); } catch { } };
                buttons.Children.Add(l);
            }
            Grid.SetColumn(buttons, 2);
            g.Children.Add(buttons);

            var row = new Border { Child = g };
            if (!last) { row.BorderBrush = UX.Line; row.BorderThickness = new Thickness(0, 0, 0, 1); }
            return row;
        }

        // ------------------------------------------------ benchmark
        Border Segmented(string group, string[] labels, object[] tags, int selected, out RadioButton[] buttons)
        {
            var box = new Border { Style = (Style)Window.FindResource("SegBox") };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            buttons = new RadioButton[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                var r = new RadioButton
                {
                    Content = labels[i], Tag = tags[i], GroupName = group, IsChecked = i == selected,
                    Style = (Style)Window.FindResource("Seg")
                };
                buttons[i] = r;
                sp.Children.Add(r);
            }
            box.Child = sp;
            return box;
        }

        static T Checked<T>(RadioButton[] rs, T def)
        {
            foreach (var r in rs) if (r.IsChecked == true) return (T)r.Tag;
            return def;
        }

        UIElement ControlRow(string label, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var t = UX.T(label, 13, null, UX.Text2);
            t.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(t);
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        // volume of the disk chosen on the left where the test runs: the one with the most free space
        static PartitionInfo BenchTarget(DiskRecord d)
        {
            if (d == null) return null;
            return d.Partitions.Where(p => p.Letter != '\0' && p.Total > 0).OrderByDescending(p => p.Free).FirstOrDefault();
        }

        // results and status are kept per disk, so switching disks does not lose them
        class BenchView { public object Content; public string Status; public Brush StatusBrush; public Visibility Link; public string Live; public Brush LiveBrush; public Visibility LiveVis; }
        readonly Dictionary<int, BenchView> benchViews = new Dictionary<int, BenchView>();
        int benchDisk = -1;

        void SwitchBenchDisk(DiskRecord d)
        {
            int n = d != null ? d.Number : -1;
            if (n == benchDisk) return;
            if (benchDisk >= 0)
                benchViews[benchDisk] = new BenchView { Content = resultsHost.Content, Status = statusText.Text, StatusBrush = statusText.Foreground, Link = statusLink.Visibility,
                                                        Live = liveText.Text, LiveBrush = liveText.Foreground, LiveVis = liveText.Visibility };
            benchDisk = n;
            BenchView v;
            if (n >= 0 && benchViews.TryGetValue(n, out v))
            {
                resultsHost.Content = null;
                resultsHost.Content = v.Content;
                statusText.Text = v.Status; statusText.Foreground = v.StatusBrush; statusLink.Visibility = v.Link;
                liveText.Text = v.Live; liveText.Foreground = v.LiveBrush; liveText.Visibility = v.LiveVis;
                return;
            }
            // new disk: profile suited to the disk type, read-only for critical disks
            if (d != null)
            {
                profR[d.IsNvme ? 1 : 0].IsChecked = true;
                readOnlyBox.IsChecked = d.HealthLevel == 2;
            }
            BuildResults();
            statusText.Text = L.T("Ready"); statusText.Foreground = UX.Text2; statusLink.Visibility = Visibility.Collapsed;
            liveText.Visibility = Visibility.Collapsed;
        }

        static TextBlock Hint(string s)
        {
            var t = UX.Wrap(s, 11.5, UX.Text3);
            t.Margin = new Thickness(130, -8, 0, 14);
            return t;
        }

        // "Expected speed" panel: built-in list + disk type + connection limit. No internet access.
        void UpdateExpectation(DiskRecord d)
        {
            if (expectHost == null) return;
            var e = Specs.For(d);
            if (d == null || e == null) { expectHost.Visibility = Visibility.Collapsed; return; }
            expectHost.Visibility = Visibility.Visible;
            var search = new Button { Style = (Style)Window.FindResource("SideAction"), Content = L.T("Search specs online"), Margin = new Thickness(-10, 4, 0, -6), HorizontalAlignment = HorizontalAlignment.Left };
            string url = Specs.SearchUrl(d);
            search.ToolTip = L.T("Opens the browser and searches for the model name only. The serial number and your data are not sent.");
            search.Click += (s, ev) => { try { Process.Start(url); } catch { } };
            expectHost.Child = UX.V(
                UX.T(L.T("Expected speed"), 13, FontWeights.SemiBold, UX.Accent),
                UX.M(UX.Wrap(e.Text, 12.5, UX.Text), 0, 4, 0, 0),
                UX.M(UX.Wrap(e.ExpRead > 0 ? L.T("During the test, the deep-queue sequential results are compared live with these values.")
                                           : L.T("Without a reference value the live comparison is not available."), 11.5, UX.Text3), 0, 4, 0, 0),
                search);
        }

        static bool IsReferenceTest(TestSpec s) { return s.Sequential && s.BlockSize == (1 << 20) && s.Queue * s.Threads > 1; }

        // live comparison of a run with the expected speed and with the previous runs
        void LiveCompare(TestSpec spec, bool write, RunResult r, double best, double first, int count, Cell c)
        {
            var notes = new List<string>();
            int level = -1;
            if (benchExp != null && IsReferenceTest(spec))
            {
                double exp = write ? benchExp.ExpWrite : benchExp.ExpRead;
                if (exp > 0)
                {
                    int l;
                    string j = Specs.Judge(best, exp, write, out l);
                    level = l;
                    string line = L.F("{0:0}% of expected (~{1:N0} MB/s)  ·  {2}", best / exp * 100, exp, j);
                    notes.Add(line);
                    liveText.Text = (write ? L.T("Sequential write") : L.T("Sequential read")) + ": " + best.ToString("N0") + " MB/s  ·  " + line;
                    liveText.Foreground = l == 0 ? UX.GreenText : l == 1 ? UX.OrangeText : UX.RedText;
                    liveText.Visibility = Visibility.Visible;
                }
            }
            if (count >= 2)
            {
                if (write && r.MBps < first * 0.6)
                { notes.Add(L.T("writing slows down: disk cache full or overheating")); level = Math.Max(level, 1); }
                else if (r.MBps < best * 0.6)
                { notes.Add(L.T("speed is unstable from one run to the next")); level = Math.Max(level, 1); }
            }
            if (r.LatMaxUs > 2e6) { notes.Add(L.F("stalls up to {0}: the disk paused for a moment", Fmt.Us(r.LatMaxUs))); level = Math.Max(level, 1); }
            if (notes.Count == 0) return;
            c.Note.Text = string.Join("  ·  ", notes.ToArray());
            c.Note.Foreground = level == 0 ? UX.GreenText : level == 1 ? UX.OrangeText : level == 2 ? UX.RedText : UX.Text2;
            c.Note.Visibility = Visibility.Visible;
        }

        FrameworkElement BuildBench()
        {
            var root = new StackPanel();

            var sizeSeg = Segmented("size", new[] { "256 MB", "1 GB", "4 GB", "16 GB" },
                new object[] { 256L << 20, 1L << 30, 4L << 30, 16L << 30 }, 1, out sizeR);
            var runsSeg = Segmented("runs", new[] { "1", "3", "5", "9" }, new object[] { 1, 3, 5, 9 }, 2, out runsR);
            var timeSeg = Segmented("time", new[] { "3 s", "5 s", "10 s" }, new object[] { 3.0, 5.0, 10.0 }, 1, out timeR);
            var profSeg = Segmented("prof", new[] { L.T("Standard"), "NVMe" }, new object[] { "default", "nvme" }, 0, out profR);
            foreach (var r in profR) r.Checked += (s, e) => { if (!benchRunning) BuildResults(); };
            readOnlyBox = new CheckBox { Style = (Style)Window.FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
            readOnlyBox.Checked += (s, e) => { if (!benchRunning) BuildResults(); };
            readOnlyBox.Unchecked += (s, e) => { if (!benchRunning) BuildResults(); };

            benchControls = UX.V(
                ControlRow(L.T("Test file"), sizeSeg),
                Hint(L.T("The bigger the file, the less the disk's internal cache matters. 1 GB is fine almost always.")),
                ControlRow(L.T("Runs"), runsSeg),
                Hint(L.T("How many times each test is repeated: the best result is kept.")),
                ControlRow(L.T("Duration"), timeSeg),
                ControlRow(L.T("Profile"), profSeg),
                Hint(L.T("Standard: the 4 classic CrystalDiskMark tests, fine for any disk. NVMe: deeper queues and 16 threads to push fast NVMe SSDs (on USB disks or HDDs it slows the PC down a lot). It is picked automatically for the selected disk.")),
                ControlRow(L.T("Read only"), readOnlyBox),
                Hint(L.T("On: the disk is only read and nothing is written (apart from the initial test file). Useful for critical disks or disks you do not want to stress. It turns on by itself for critical disks.")));
            benchControls.Margin = new Thickness(0, 0, 0, -14);

            startBtn = new Button { Style = (Style)Window.FindResource("Primary"), Content = L.T("Start"), MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
            startBtn.Click += (s, e) => StartOrStop();
            var hint = UX.Wrap(L.T("A temporary file is created and deleted at the end. The data already on the disk is not touched."), 11.5, UX.Text3);
            hint.Width = 190; hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 12, 0, 0);
            var startCol = UX.V(startBtn, hint);
            startCol.VerticalAlignment = VerticalAlignment.Center;

            var cg = new Grid();
            cg.ColumnDefinitions.Add(new ColumnDefinition());
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cg.Children.Add(benchControls);
            Grid.SetColumn(startCol, 1);
            cg.Children.Add(startCol);
            root.Children.Add(UX.Card(cg));

            // status
            prog = new ProgressBar { Minimum = 0, Maximum = 1, Value = 0, Margin = new Thickness(0, 8, 0, 0) };
            statusText = UX.T(L.T("Ready"), 13, FontWeights.Medium, UX.Text2);
            statusLink = new Button { Style = (Style)Window.FindResource("SideAction"), Content = L.T("Open report"), Visibility = Visibility.Collapsed, Margin = new Thickness(10, -7, 0, -7) };
            statusLink.Click += (s, e) => { if (!demo && File.Exists(logPath)) Program.OpenFile(logPath); };
            liveText = UX.T("", 13, FontWeights.SemiBold, UX.Text2);
            liveText.Visibility = Visibility.Collapsed;
            var statusPanel = UX.V(UX.H(statusText, statusLink), UX.M(liveText, 0, 4, 0, 0), prog);
            statusPanel.Margin = new Thickness(4, 0, 4, 18);
            prog.Visibility = Visibility.Collapsed;
            root.Children.Add(statusPanel);

            expectHost = UX.Soft(null, UX.AccentSoft);
            root.Children.Add(expectHost);
            resultsHost = new ContentControl();
            root.Children.Add(resultsHost);
            root.Children.Add(UX.M(UX.Wrap(L.T("1 MB/s = 1,000,000 bytes/s  ·  the value shown is the best run  ·  Windows cache disabled  ·  random, incompressible data"), 11.5, UX.Text3), 4, 0, 0, 0));
            BuildResults();
            return root;
        }

        BenchOptions ReadOptions()
        {
            var o = new BenchOptions();
            var target = BenchTarget(sel);
            if (target == null) return null;
            o.Drive = target.Letter;
            o.FileSize = Checked(sizeR, 1L << 30);
            o.Runs = Checked(runsR, 5);
            o.Seconds = Checked(timeR, 5.0);
            o.Profile = Checked(profR, "default");
            o.ReadOnly = readOnlyBox.IsChecked == true;
            o.PauseSeconds = 2;
            return o;
        }

        static string SpecKey(TestSpec s, bool write) { return s.Name + (write ? "|W" : "|R"); }
        static string SpecName(TestSpec s) { return Regex.Replace(s.Name.Trim(), @"\s+", " "); }

        void BuildResults()
        {
            string profile = Checked(profR, "default");
            bool ro = readOnlyBox.IsChecked == true;
            var specs = TestSpec.Profile(profile);
            cells.Clear();
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var hr = UX.H(UX.M(UX.Dot(UX.Accent, 9), 0, 0, 8, 0), UX.T(L.T("Read"), 13, FontWeights.SemiBold, UX.Text2));
            var hw = UX.H(UX.M(UX.Dot(UX.Indigo, 9), 0, 0, 8, 0), UX.T(L.T("Write"), 13, FontWeights.SemiBold, UX.Text2));
            hr.Margin = hw.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetColumn(hr, 1); Grid.SetColumn(hw, 3);
            g.Children.Add(hr); g.Children.Add(hw);
            int row = 1;
            foreach (var sp in specs)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var sep = new Border { BorderBrush = UX.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
                Grid.SetRow(sep, row); Grid.SetColumnSpan(sep, 4);
                g.Children.Add(sep);
                string desc = L.F(sp.Sequential ? "Sequential  ·  block {0}  ·  queue {1}  ·  {2} thread(s)" : "Random  ·  block {0}  ·  queue {1}  ·  {2} thread(s)",
                    Fmt.BytesBin(sp.BlockSize).Replace(",0 ", " ").Replace(".0 ", " "), sp.Queue, sp.Threads);
                var lab = UX.V(UX.T(SpecName(sp), 17, FontWeights.SemiBold), UX.M(UX.T(desc, 11.5, null, UX.Text2), 0, 3, 0, 0));
                lab.Margin = new Thickness(0, 18, 12, 18);
                lab.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(lab, row);
                g.Children.Add(lab);
                for (int w = 0; w < 2; w++)
                {
                    bool write = w == 1;
                    var cell = new Cell();
                    cell.Value = UX.T("—", 30, FontWeights.SemiBold, write && ro ? UX.Gray : UX.Text);
                    var unit = UX.T("MB/s", 13, null, UX.Text2);
                    unit.VerticalAlignment = VerticalAlignment.Bottom;
                    unit.Margin = new Thickness(6, 0, 0, 6);
                    var top = UX.H(cell.Value, unit);
                    var bar = UX.Bar(0, write ? UX.Indigo : UX.Accent, 6, out cell.Scale);
                    bar.Margin = new Thickness(0, 6, 0, 6);
                    cell.Sub = UX.T(write && ro ? L.T("not run (read only)") : " ", 11.5, null, UX.Text2);
                    cell.Note = UX.T("", 11.5, FontWeights.SemiBold, UX.Text2);
                    cell.Note.Visibility = Visibility.Collapsed;
                    var v = UX.V(top, bar, cell.Sub, UX.M(cell.Note, 0, 3, 0, 0));
                    v.VerticalAlignment = VerticalAlignment.Center;
                    v.Margin = new Thickness(0, 12, 0, 12);
                    Grid.SetRow(v, row);
                    Grid.SetColumn(v, write ? 3 : 1);
                    g.Children.Add(v);
                    cells[SpecKey(sp, write)] = cell;
                }
                row++;
            }
            resultsHost.Content = UX.Card(g, 26);
        }

        static double LogFrac(double mbps)
        {
            return Math.Min(1, Math.Log10(1 + mbps) / Math.Log10(1 + 8000));
        }

        void StartOrStop()
        {
            if (benchRunning)
            {
                benchCancel = true;
                startBtn.IsEnabled = false;
                statusText.Text = L.T("Stopping...");
                return;
            }
            if (maintRunning) { Busy(); return; }
            var o = ReadOptions();
            if (o == null) return;
            var disk = sel;
            if (!demo)
            {
                string spaceErr = Bench.CheckSpace(o.Drive, o.FileSize);
                if (spaceErr != null)
                {
                    statusText.Text = L.F("Cannot start the test: not enough free space on drive {0}:", o.Drive);
                    statusText.Foreground = UX.RedText;
                    statusLink.Visibility = Visibility.Collapsed;
                    MessageBox.Show(Window, spaceErr, "DiskBench - " + L.T("not enough space"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }
            if (o.Profile == "nvme" && disk != null && !disk.IsNvme)
            {
                if (MessageBox.Show(Window, L.T("The NVMe profile uses 16 threads with queue depth 32: on USB, SATA or HDD disks it can slow the PC down a lot for the whole test.\n\nThe Standard profile is recommended for this disk. Continue anyway?"),
                        "DiskBench", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            if (disk != null && disk.HealthLevel == 2)
            {
                if (MessageBox.Show(Window, L.T("The disk is in CRITICAL condition. A benchmark with writes could make it worse.\n\nContinue anyway?"),
                        "DiskBench", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }

            BuildResults();
            benchRunning = true;
            benchCancel = false;
            benchControls.IsEnabled = false;
            DiskList.IsEnabled = false;     // the disk cannot be changed during the test
            BtnRefresh.IsEnabled = false;
            PrefsHost.IsEnabled = false;
            startBtn.Content = L.T("Stop");
            startBtn.Background = UX.Red;
            statusLink.Visibility = Visibility.Collapsed;
            statusText.Foreground = UX.Text2;
            statusText.Text = L.T("Preparing the test file...");
            int phases = o.ReadOnly ? 1 : 2;
            prog.Maximum = TestSpec.Profile(o.Profile).Count * phases * o.Runs + 1;
            prog.Value = 0;
            prog.Visibility = Visibility.Visible;
            var started = DateTime.Now;
            benchExp = Specs.For(disk);
            liveText.Visibility = Visibility.Collapsed;

            var t = new Thread(() =>
            {
                List<TestResult> results = null;
                string err = null;
                try
                {
                    var cb = new Bench.Callbacks
                    {
                        Prepare = p => UI(() =>
                        {
                            prog.Value = p;
                            statusText.Text = L.F("Preparing the test file on {0}:  ·  {1:0}%", o.Drive, p * 100);
                        }),
                        RunStarted = (tr, i) => UI(() =>
                        {
                            Cell c;
                            if (!cells.TryGetValue(SpecKey(tr.Spec, tr.Write), out c)) return;
                            c.Value.Foreground = tr.Write ? UX.Indigo : UX.Accent;
                            if (tr.Runs.Count == 0) c.Value.Text = "···";
                            UX.Pulse(c.Value, true);
                            c.Sub.Text = L.F("Run {0} of {1}...", i + 1, o.Runs);
                            statusText.Text = SpecName(tr.Spec) + "  ·  " + (tr.Write ? L.T("write") : L.T("read")) + "  ·  " + L.F("run {0} of {1}", i + 1, o.Runs);
                        }),
                        RunDone = (tr, r, i) =>
                        {
                            // values read here, in the test thread, before the next run starts
                            double best = tr.Best.MBps, first = tr.Runs[0].MBps;
                            int count = tr.Runs.Count;
                            UI(() =>
                            {
                                prog.Value = Math.Min(prog.Maximum, prog.Value + 1);
                                Cell c;
                                if (!cells.TryGetValue(SpecKey(tr.Spec, tr.Write), out c)) return;
                                c.Value.Text = best.ToString("N2");
                                UX.Animate(c.Scale, LogFrac(best));
                                LiveCompare(tr.Spec, tr.Write, r, best, first, count, c);
                            });
                        },
                        TestDone = tr => UI(() =>
                        {
                            Cell c;
                            if (!cells.TryGetValue(SpecKey(tr.Spec, tr.Write), out c)) return;
                            UX.Pulse(c.Value, false);
                            c.Value.Foreground = UX.Text;
                            var b = tr.Best;
                            if (tr.Error != null)
                            {
                                c.Value.Text = L.T("Error"); c.Value.Foreground = UX.RedText;
                                c.Sub.Text = tr.Error; c.Sub.Foreground = UX.RedText;
                            }
                            else if (b != null)
                            {
                                c.Value.Text = b.MBps.ToString("N2");
                                c.Sub.Text = L.F("{0:N0} IOPS  ·  latency {1}", b.Iops, Fmt.Us(b.LatAvgUs));
                            }
                            else { c.Value.Text = "—"; c.Sub.Text = L.T("stopped"); }
                        }),
                        Cancelled = () => benchCancel
                    };
                    results = demo ? Demo.RunAll(o, disk, cb) : Bench.RunAll(o, cb, out err);
                }
                catch (Exception ex) { Program.LogCrash(ex, "benchmark"); err = ex.Message; }
                int resets = demo ? 0 : Bench.StorageResets(started);
                UI(() => BenchFinished(o, disk, results, err, DateTime.Now - started, resets));
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            t.Start();
        }

        void BenchFinished(BenchOptions o, DiskRecord disk, List<TestResult> results, string err, TimeSpan elapsed, int resets)
        {
            benchRunning = false;
            benchControls.IsEnabled = true;
            DiskList.IsEnabled = true;
            BtnRefresh.IsEnabled = true;
            PrefsHost.IsEnabled = true;
            startBtn.IsEnabled = true;
            startBtn.Content = L.T("Start");
            startBtn.ClearValue(Control.BackgroundProperty);
            prog.Visibility = Visibility.Collapsed;
            foreach (var c in cells.Values) { UX.Pulse(c.Value, false); }

            if (err != null)
            {
                // the disk stopped responding or was disconnected: record it in the report and explain it
                sessions.Add(new BenchSession { O = o, Disk = disk, Results = results ?? new List<TestResult>(), Failure = err, Resets = resets });
                WriteLogAsync();
                statusText.Text = err.Split('\n')[0];
                statusText.Foreground = UX.RedText;
                statusLink.Visibility = Visibility.Visible;
                MessageBox.Show(Window, err + "\n\n" + L.T("The result was saved in the report. Reconnect the disk and press \"Refresh disks\" before trying again."),
                    "DiskBench - " + L.T("test stopped"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (results != null && results.Count > 0)
            {
                var sess = new BenchSession { O = o, Disk = disk, Results = results, Cancelled = benchCancel, Resets = resets };
                sessions.Add(sess);
                WriteLogAsync();
                // final line: read and write compared with the expected speed
                if (benchExp != null && benchExp.ExpRead > 0)
                {
                    var parts = new List<string>();
                    int worst = 0;
                    foreach (bool w in new[] { false, true })
                    {
                        var tr = results.FirstOrDefault(x => IsReferenceTest(x.Spec) && x.Write == w && x.Best != null);
                        if (tr == null) continue;
                        double exp = w ? benchExp.ExpWrite : benchExp.ExpRead;
                        int l;
                        string j = Specs.Judge(tr.Best.MBps, exp, w, out l);
                        worst = Math.Max(worst, l);
                        parts.Add(L.F(w ? "Write {0:N0} MB/s ({1:0}% of expected, {2})" : "Read {0:N0} MB/s ({1:0}% of expected, {2})", tr.Best.MBps, tr.Best.MBps / exp * 100, j));
                    }
                    if (parts.Count > 0)
                    {
                        liveText.Text = string.Join("  ·  ", parts.ToArray());
                        liveText.Foreground = worst == 0 ? UX.GreenText : worst == 1 ? UX.OrangeText : UX.RedText;
                        liveText.Visibility = Visibility.Visible;
                    }
                }
                // plain-language verdict above the results table (the same one as in the report)
                string verdict = Report.RatingFor(sess);
                if (verdict != null && resultsHost.Content is UIElement)
                {
                    var card = (UIElement)resultsHost.Content;
                    resultsHost.Content = null;     // detach it before putting it into the new container
                    bool warn = verdict.Contains(L.T("WARNING")) || verdict.Contains("UASP") || verdict.Contains(L.T("below expectations")) || verdict.Contains(L.T("well below expectations"));
                    var box = UX.Soft(UX.V(UX.T(L.T("Verdict"), 13, FontWeights.SemiBold, warn ? UX.OrangeText : UX.Accent),
                                           UX.M(UX.Wrap(verdict, 13, UX.Text), 0, 4, 0, 0)), warn ? UX.WarnSoft : UX.AccentSoft);
                    resultsHost.Content = UX.V(box, card);
                }
                statusText.Foreground = benchCancel || resets > 0 ? UX.OrangeText : UX.GreenText;
                statusText.Text = (benchCancel ? L.T("Stopped") : L.T("Completed")) + " " + L.F("in {0} min {1:00} s", (int)elapsed.TotalMinutes, elapsed.Seconds)
                    + (resets > 0 ? "  ·  " + L.F("WARNING: {0} USB/disk connection resets", resets) : "")
                    + (demo ? "" : "  ·  " + L.T("results saved in the report"));
                statusLink.Visibility = demo ? Visibility.Collapsed : Visibility.Visible;
                if (resets > 0)
                    MessageBox.Show(Window, Report.ResetText(resets), "DiskBench - " + L.T("unstable connection"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                statusText.Text = L.T("Stopped");
                statusText.Foreground = UX.OrangeText;
            }
            if (closeAfterBench) { Window.Close(); return; }
            // a disk was plugged in/removed during the test (or was lost because of an error): reload the list
            if (refreshAfterBench || err != null) { refreshAfterBench = false; devTimer.Stop(); devTimer.Start(); }
        }

        // ------------------------------------------------ report
        void WriteLogAsync()
        {
            if (demo) return;   // the demo never writes files
            var ds = disks.ToList();
            var ss = sessions.ToList();
            var mm = maint.ToList();
            string path = logPath;
            var t = new Thread(() =>
            {
                lock (logLock)
                {
                    try { Report.Write(path, admin, ds, ss, mm); }
                    catch { }
                }
            }) { IsBackground = true };
            t.Start();
        }
    }
}
