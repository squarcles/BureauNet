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
        static ImageSource wallpaper, live; static Size liveSize; static Brush back;
        static event Action WallpaperChanged; static bool capturing; static DateTime captured;

        /// <summary>
        /// Lit le fond réellement affiché, y compris ceux de Wallpaper Engine ou Lively. Seule la fenêtre du bureau est lue,
        /// jamais les autres fenêtres.
        /// </summary>
        public static async void CaptureWallpaper(List<Int32Rect> icons)
        {
            if (capturing || (DateTime.Now - captured).TotalSeconds < 5) return;
            capturing = true; var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            try
            {
                ImageSource img = null;
                for (int i = 0; i < 3 && img == null; i++) // le fond peut être en train de changer
                {
                    if (i > 0) await System.Threading.Tasks.Task.Delay(1200);
                    try { img = await System.Threading.Tasks.Task.Run(() => Capture(icons)); } catch (Exception) { }
                }
                await ui.BeginInvoke(new Action(() => { live = img; if (WallpaperChanged != null) WallpaperChanged(); }));
            }
            catch (Exception) { }
            finally { capturing = false; captured = DateTime.Now; }
        }

        static IntPtr WallpaperWindow()
        {
            IntPtr w = Native.FindWindowEx(Native.FindWindow("Progman", null), IntPtr.Zero, "WorkerW", null); // Windows 11 récent
            if (w != IntPtr.Zero) return w;
            for (IntPtr h = IntPtr.Zero; (h = Native.FindWindowEx(IntPtr.Zero, h, "WorkerW", null)) != IntPtr.Zero;) // versions précédentes
                if (Native.IsWindowVisible(h) && Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero && Native.FindWindowEx(h, IntPtr.Zero, null, null) != IntPtr.Zero) return h;
            return IntPtr.Zero;
        }

        // L'image lue contient aussi les icônes : on les efface en prolongeant les couleurs qui les entourent
        static void Erase(int[] px, int w, int h, List<Int32Rect> zones)
        {
            var mask = new bool[w * h];
            foreach (var z in zones)
                for (int y = Math.Max(0, z.Y / 2 - 1); y <= Math.Min(h - 1, (z.Y + z.Height) / 2 + 1); y++)
                    for (int x = Math.Max(0, z.X / 2 - 1); x <= Math.Min(w - 1, (z.X + z.Width) / 2 + 1); x++) mask[y * w + x] = true;
            // Pour chaque point caché, on mélange les premiers points visibles à gauche, à droite, en haut et en bas
            var sum = new float[w * h * 3]; var weight = new float[w * h];
            Action<int, int, int> walk = (start, step, count) =>
            {
                int from = -1, dist = 0;
                for (int i = 0, p = start; i < count; i++, p += step)
                {
                    if (!mask[p]) { from = p; dist = 0; continue; }
                    if (from < 0) continue;
                    float k = 1f / ++dist; weight[p] += k;
                    for (int c = 0; c < 3; c++) sum[p * 3 + c] += (px[from] >> (8 * c) & 255) * k;
                }
            };
            for (int y = 0; y < h; y++) { walk(y * w, 1, w); walk(y * w + w - 1, -1, w); }
            for (int x = 0; x < w; x++) { walk(x, w, h); walk((h - 1) * w + x, -w, h); }
            for (int p = 0; p < px.Length; p++)
                if (mask[p] && weight[p] > 0) px[p] = (int)(sum[p * 3] / weight[p]) | (int)(sum[p * 3 + 1] / weight[p]) << 8 | (int)(sum[p * 3 + 2] / weight[p]) << 16;
        }

        static ImageSource Capture(List<Int32Rect> hide)
        {
            IntPtr h = WallpaperWindow(); RECT r;
            if (h == IntPtr.Zero || !Native.GetWindowRect(h, out r) || r.Right - r.Left < 200 || r.Bottom - r.Top < 200) return null;
            int w = r.Right - r.Left, t = r.Bottom - r.Top;
            using (var b = new System.Drawing.Bitmap(w, t, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) { var dc = g.GetHdc(); try { if (!Native.PrintWindow(h, dc, 2)) return null; } finally { g.ReleaseHdc(dc); } }
                int first = b.GetPixel(w / 7, t / 7).ToArgb(); bool flat = true;
                for (int i = 1; i < 40 && flat; i++) for (int j = 1; j < 24; j++) if (b.GetPixel(i * w / 40, j * t / 24).ToArgb() != first) { flat = false; break; }
                if (flat) return null; // fond uni ou capture impossible
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, w, t), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
                try
                {
                    var full = BitmapSource.Create(w, t, 96, 96, PixelFormats.Bgr32, null, d.Scan0, d.Stride * t, d.Stride);
                    var small = new TransformedBitmap(full, new ScaleTransform(0.5, 0.5)); int sw = small.PixelWidth, sh = small.PixelHeight;
                    var px = new int[sw * sh]; small.CopyPixels(px, sw * 4, 0);
                    Erase(px, sw, sh, hide);
                    var clean = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, px, sw * 4); clean.Freeze();
                    liveSize = new Size(w, t); return clean;
                }
                finally { b.UnlockBits(d); }
            }
        }

        // Mode dessin
        public bool Drawing, Large;
        public string Tool = "pen";                  // pen, line, rect, oval, erase
        public List<List<Point>> Strokes = new List<List<Point>>(); // centrés, en hauteurs d'écran
        public event Action StrokesChanging, StrokesChanged;
        List<Point> stroke; Point anchor; bool erasing;

        // Déplacement du motif à la souris, en fraction de l'écran
        public bool Movable; public event Action<double, double> Moved; Point? grab;

        public DesktopPreview() { Loaded += delegate { WallpaperChanged += InvalidateVisual; }; Unloaded += delegate { WallpaperChanged -= InvalidateVisual; }; ClipToBounds = true; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); }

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
            if (Large)
            {
                double k = Math.Min(a.Width / screen.Width, a.Height / screen.Height); return double.IsInfinity(k) ? new Size(640, 360) : new Size(screen.Width * k, screen.Height * k);
            }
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
            if (live != null) dc.DrawImage(live, new Rect(r.X - screen.X * s, r.Y - screen.Y * s, liveSize.Width * s, liveSize.Height * s));
            else if (wallpaper != null)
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
            if (Drawing)
                foreach (var l in stroke == null ? Strokes : Strokes.Concat(new[] { stroke }))
                {
                    var q = l.Select(ToScreen).ToList();
                    if (q.Count == 1) { dc.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), q[0], 4, 4); continue; }
                    var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(q[0], false, false); c.PolyLineTo(q.Skip(1).ToList(), true, true); }
                    foreach (var pen in new[] { new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 5), new Pen(Brushes.White, 2.5) })
                    {
                        pen.StartLineCap = pen.EndLineCap = PenLineCap.Round; pen.LineJoin = PenLineJoin.Round; dc.DrawGeometry(null, pen, g);
                    }
                }
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(70, 128, 128, 128)), 1), r, 7, 7);
        }

        Point ToScreen(Point p) { var r = Frame; return new Point(r.X + r.Width / 2 + p.X * r.Height, r.Y + r.Height / 2 + p.Y * r.Height); }
        Point FromScreen(Point p)
        {
            var r = Frame; double x = Math.Max(r.Left, Math.Min(r.Right, p.X)), y = Math.Max(r.Top, Math.Min(r.Bottom, p.Y));
            return new Point((x - r.X - r.Width / 2) / r.Height, (y - r.Y - r.Height / 2) / r.Height);
        }

        // Accroche l'extrémité d'une ligne à celles qui existent déjà, pour fermer une forme facilement
        Point Snap(Point p)
        {
            var near = Strokes.SelectMany(s => new[] { s[0], s[s.Count - 1] }).OrderBy(q => (q - p).Length).ToList();
            return near.Count > 0 && (near[0] - p).Length * Frame.Height < 12 ? near[0] : p;
        }

        public void Down(Point m)
        {
            if (!Drawing) return;
            if (StrokesChanging != null) StrokesChanging();
            if (Tool == "erase") { erasing = true; Erase(FromScreen(m)); return; }
            anchor = FromScreen(m); if (Tool == "line") anchor = Snap(anchor);
            stroke = new List<Point> { anchor }; InvalidateVisual();
        }

        public void Move(Point m, bool regular)
        {
            var p = FromScreen(m);
            if (erasing) { Erase(p); return; }
            if (stroke == null) return;
            var d = p - anchor;
            if (Tool == "pen") { if ((p - stroke[stroke.Count - 1]).Length * Frame.Height > 2) stroke.Add(p); }
            else if (Tool == "line")
            {
                if (regular) { double a = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 12)) * Math.PI / 12; p = anchor + new Vector(Math.Cos(a), Math.Sin(a)) * d.Length; } else p = Snap(p);
                stroke = new List<Point> { anchor, p };
            }
            else
            {
                if (regular) { double k = Math.Max(Math.Abs(d.X), Math.Abs(d.Y)); d = new Vector(d.X < 0 ? -k : k, d.Y < 0 ? -k : k); p = anchor + d; }
                if (Tool == "rect") stroke = new List<Point> { anchor, new Point(p.X, anchor.Y), p, new Point(anchor.X, p.Y), anchor };
                else
                {
                    stroke = Enumerable.Range(0, 73).Select(i => new Point(anchor.X + d.X / 2 * (1 + Math.Cos(i * Math.PI / 36)), anchor.Y + d.Y / 2 * (1 + Math.Sin(i * Math.PI / 36)))).ToList();
                    stroke[72] = stroke[0];
                }
            }
            InvalidateVisual();
        }

        public void Up()
        {
            bool was = erasing; erasing = false;
            if (stroke != null)
            {
                double len = 0; for (int i = 1; i < stroke.Count; i++) len += (stroke[i] - stroke[i - 1]).Length;
                // Un tracé au crayon qui revient à son départ devient une forme fermée
                if (Tool == "pen" && len > 0.15 && (stroke[0] - stroke[stroke.Count - 1]).Length < 0.04) stroke.Add(stroke[0]);
                if (Tool == "pen" || len > 0.01) Strokes.Add(stroke);
                stroke = null; was = true; InvalidateVisual();
            }
            if (was && StrokesChanged != null) StrokesChanged();
        }

        void Erase(Point p)
        {
            double tol = 9 / Frame.Height;
            int n = Strokes.RemoveAll(s => s.Count == 1 ? (s[0] - p).Length < tol : Enumerable.Range(1, s.Count - 1).Any(i => Distance(p, s[i - 1], s[i]) < tol));
            if (n > 0) InvalidateVisual();
        }
        static double Distance(Point p, Point a, Point b)
        {
            var d = b - a; double t = d.LengthSquared < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (p - a) * d / d.LengthSquared)); return (p - (a + d * t)).Length;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
            if (Drawing) { CaptureMouse(); Down(e.GetPosition(this)); }
            else if (Movable) { CaptureMouse(); grab = e.GetPosition(this); }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = !Drawing ? (Movable ? Cursors.SizeAll : null) : Tool == "pen" ? Cursors.Pen : Tool == "erase" ? Cursors.Hand : Cursors.Cross;
            if (grab != null)
            {
                var p = e.GetPosition(this); var d = p - grab.Value; grab = p; var f = Frame;
                if (Moved != null && f.Width > 0) Moved(d.X / f.Width, d.Y / f.Height);
            }
            if (Drawing) Move(e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { grab = null; Up(); ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { grab = null; Up(); }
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
