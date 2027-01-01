using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BureauNet
{
    /// <summary>Ligne de réglage à la manière des Paramètres de Windows 11.</summary>
    public class SettingRow : ContentControl
    {
        public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register("Glyph", typeof(string), typeof(SettingRow), new PropertyMetadata(""));
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register("Title", typeof(string), typeof(SettingRow), new PropertyMetadata(""));
        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register("Description", typeof(string), typeof(SettingRow), new PropertyMetadata(""));
        public string Glyph { get { return (string)GetValue(GlyphProperty); } set { SetValue(GlyphProperty, value); } }
        public string Title { get { return (string)GetValue(TitleProperty); } set { SetValue(TitleProperty, value); } }
        public string Description { get { return (string)GetValue(DescriptionProperty); } set { SetValue(DescriptionProperty, value); } }
    }

    /// <summary>Miniature de l'écran avec les vraies icônes.</summary>
    public class DesktopPreview : FrameworkElement
    {
        Rect screen = new Rect(0, 0, 16, 9);
        List<DeskIcon> icons = new List<DeskIcon>();
        Dictionary<string, Point> from = new Dictionary<string, Point>(), to = new Dictionary<string, Point>();
        List<Zone> zones = new List<Zone>();
        int size = 48; DateTime start; bool running;
        static ImageSource wallpaper; static Brush back;

        public bool Drawing;
        public event Action<List<double[]>> Drawn;
        List<Point> stroke;

        public DesktopPreview() { ClipToBounds = true; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

        public static void LoadWallpaper()
        {
            wallpaper = null; back = new SolidColorBrush(Color.FromRgb(0, 60, 110));
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors"))
                {
                    var c = ((string)k.GetValue("Background", "0 60 110")).Split(' ').Select(byte.Parse).ToArray();
                    back = new SolidColorBrush(Color.FromRgb(c[0], c[1], c[2]));
                }
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    string p = k.GetValue("WallPaper", "") as string;
                    if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
                    var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 900; b.UriSource = new Uri(p); b.EndInit(); b.Freeze();
                    wallpaper = b;
                }
            }
            catch (Exception) { }
        }

        public void Show(Rect scr, List<DeskIcon> list, Func<DeskIcon, POINT?> pos, int iconSize, List<Zone> z, bool animate)
        {
            bool same = scr == screen;
            var now = Current(); screen = scr; icons = list; size = iconSize; zones = z ?? new List<Zone>();
            to = new Dictionary<string, Point>();
            foreach (var i in list) { var p = pos(i); if (p != null) to[i.Id] = new Point(p.Value.X, p.Value.Y); }
            from = animate && same && IsVisible ? now : new Dictionary<string, Point>();
            start = DateTime.Now;
            if (from.Count > 0 && !running) { running = true; CompositionTarget.Rendering += Tick; }
            InvalidateMeasure(); InvalidateVisual();
        }

        double T { get { return Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 260); } }
        Dictionary<string, Point> Current()
        {
            double t = T, e = 1 - Math.Pow(1 - t, 3); var d = new Dictionary<string, Point>();
            foreach (var p in to) { Point f; d[p.Key] = from.TryGetValue(p.Key, out f) ? f + (p.Value - f) * e : p.Value; }
            return d;
        }
        void Tick(object s, EventArgs e)
        {
            if (T >= 1) { running = false; CompositionTarget.Rendering -= Tick; }
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size a)
        {
            double h = double.IsNaN(Height) ? 200 : Height; return new Size(Math.Min(h * screen.Width / screen.Height, 480), h);
        }

        double Scale { get { return Math.Min(ActualWidth / screen.Width, ActualHeight / screen.Height); } }
        Rect Frame { get { double s = Scale, w = screen.Width * s, h = screen.Height * s; return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h); } }

        protected override void OnRender(DrawingContext dc)
        {
            var r = Frame; double s = Scale;
            if (r.Width < 4) return;
            dc.PushClip(new RectangleGeometry(r, 7, 7));
            dc.DrawRectangle(back ?? Brushes.Black, null, r);
            if (wallpaper != null)
            {
                double k = Math.Max(r.Width / wallpaper.Width, r.Height / wallpaper.Height), w = wallpaper.Width * k, h = wallpaper.Height * k;
                dc.DrawImage(wallpaper, new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
            }
            foreach (var z in zones) FramesWindow.DrawZone(dc, new Rect(r.X + (z.X - screen.X) * s, r.Y + (z.Y - screen.Y) * s, z.W * s, z.H * s), z, s, 1);
            double isz = Math.Max(4, size * s);
            var cur = Current();
            foreach (var i in icons)
            {
                Point p; if (!cur.TryGetValue(i.Id, out p)) continue;
                var q = new Rect(r.X + (p.X - screen.X) * s, r.Y + (p.Y - screen.Y) * s, isz, isz);
                if (i.Image != null) dc.DrawImage(i.Image, q); else dc.DrawRoundedRectangle(Brushes.LightGray, null, q, 1, 1);
            }
            if (Drawing && stroke == null && to.Count == 0)
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, r);
            if (stroke != null && stroke.Count > 1)
            {
                var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(stroke[0], false, false); c.PolyLineTo(stroke.Skip(1).ToList(), true, true); }
                dc.DrawGeometry(null, new Pen(Brushes.White, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
            }
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)), 1), r, 7, 7);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!Drawing) return;
            stroke = new List<Point> { e.GetPosition(this) }; CaptureMouse(); InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = Drawing ? Cursors.Pen : null;
            if (stroke == null) return;
            var p = e.GetPosition(this); if ((p - stroke[stroke.Count - 1]).Length > 2) { stroke.Add(p); InvalidateVisual(); }
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { FinishStroke(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { FinishStroke(); }
        void FinishStroke()
        {
            if (stroke == null) return;
            var s = stroke; stroke = null; ReleaseMouseCapture(); InvalidateVisual();
            if (Drawn != null) Drawn(s.Select(p => new[] { Math.Round(p.X / ActualHeight, 4), Math.Round(p.Y / ActualHeight, 4) }).ToList());
        }
    }

    /// <summary>Cadres affichés sur le bureau : au-dessus du fond d'écran, sous toutes les fenêtres, et transparents aux clics.</summary>
    public class FramesWindow : Window
    {
        readonly List<Zone> zones; readonly Rect px;

        public FramesWindow(List<Zone> z, POINT origin)
        {
            zones = z;
            double x0 = z.Min(q => q.X), y0 = z.Min(q => q.Y), x1 = z.Max(q => q.X + q.W), y1 = z.Max(q => q.Y + q.H);
            px = new Rect(x0, y0, x1 - x0, y1 - y0);
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false; Title = "Cadres Bureau Net";
            WindowStartupLocation = WindowStartupLocation.Manual; Left = x0 + origin.X; Top = y0 + origin.Y; Width = 10; Height = 10;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                long ex = Native.GetWindowLongPtr(h, -20).ToInt64();
                Native.SetWindowLongPtr(h, -20, new IntPtr(ex | 0x20 | 0x80 | 0x08000000)); // TRANSPARENT, TOOLWINDOW, NOACTIVATE
                Native.SetWindowLongPtr(h, -8, Native.FindWindow("Progman", null));         // reste visible avec « Afficher le bureau »
                Place(h, origin);
            };
            Loaded += delegate { Place(new WindowInteropHelper(this).Handle, origin); InvalidateVisual(); };
        }

        void Place(IntPtr h, POINT o) { Native.SetWindowPos(h, new IntPtr(1), (int)px.X + o.X, (int)px.Y + o.Y, (int)px.Width, (int)px.Height, 0x10); }

        protected override void OnRender(DrawingContext dc)
        {
            double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            foreach (var z in zones) DrawZone(dc, new Rect((z.X - px.X) / s, (z.Y - px.Y) / s, z.W / s, z.H / s), z, 1 / s, s);
        }

        public static void DrawZone(DrawingContext dc, Rect r, Zone z, double scale, double dpi)
        {
            if (r.Width < 3 || r.Height < 3) return;
            var c = (Color)ColorConverter.ConvertFromString(z.Color);
            r.Inflate(-0.5, -0.5);
            double rad = Math.Max(2, 8 * scale), bar = 28 * scale;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(26, 160, 160, 160)), new Pen(new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B)), Math.Max(0.6, scale)), r, rad, rad);
            dc.PushClip(new RectangleGeometry(r, rad, rad));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(205, c.R, c.G, c.B)), null, new Rect(r.X, r.Y, r.Width, bar));
            dc.Pop();
            if (bar < 9) return;
            var t = new FormattedText(L.T(z.Title), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13 * scale, Brushes.White, dpi);
            t.MaxTextWidth = Math.Max(1, r.Width - 16 * scale); t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(t, new Point(r.X + 10 * scale, r.Y + (bar - t.Height) / 2));
        }
    }

    static class Theme
    {
        static object Reg(string key, string name) { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\" + key, name, null); }

        public static void Apply(Window w, string mode)
        {
            bool dark = mode == "dark" || mode != "light" && Equals(Reg(@"CurrentVersion\Themes\Personalize", "AppsUseLightTheme"), 0);
            Color accent = dark ? C("#4CC2FF") : C("#005FB8");
            var pal = Reg(@"CurrentVersion\Explorer\Accent", "AccentPalette") as byte[];
            if (pal != null && pal.Length >= 32) { int o = dark ? 4 : 16; accent = Color.FromRgb(pal[o], pal[o + 1], pal[o + 2]); }
            double lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
            string[] v = dark
                ? new[] { "Bg", "#202020", "CardBg", "#2B2B2B", "CardStroke", "#1C1C1C", "Text", "#FFFFFF", "Text2", "#C8C8C8", "Ctl", "#373737", "CtlHover", "#3F3F3F", "CtlStroke", "#484848", "NavSel", "#2F2F2F", "Popup", "#2C2C2C", "TrackBg", "#9A9A9A" }
                : new[] { "Bg", "#F3F3F3", "CardBg", "#FBFBFB", "CardStroke", "#E5E5E5", "Text", "#1B1B1B", "Text2", "#5D5D5D", "Ctl", "#FEFEFE", "CtlHover", "#F4F4F4", "CtlStroke", "#D2D2D2", "NavSel", "#E8E8E8", "Popup", "#FFFFFF", "TrackBg", "#8A8A8A" };
            for (int i = 0; i < v.Length; i += 2) w.Resources[v[i]] = B(C(v[i + 1]));
            w.Resources["Accent"] = B(accent); w.Resources["OnAccent"] = B(lum > 0.55 ? Colors.Black : Colors.White);
            // Une couleur d'accent trop proche du fond serait illisible en texte
            w.Resources["AccentText"] = B(dark ? (lum < 0.4 ? C("#FFFFFF") : accent) : (lum > 0.55 ? C("#1B1B1B") : accent));
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int on = dark ? 1 : 0; if (Native.DwmSetWindowAttribute(h, 20, ref on, 4) != 0) Native.DwmSetWindowAttribute(h, 19, ref on, 4);
            int cap = dark ? 0x202020 : 0xF3F3F3; Native.DwmSetWindowAttribute(h, 35, ref cap, 4);
        }
        static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    }
}
