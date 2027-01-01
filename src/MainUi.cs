using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace BureauNet
{
    public class IconVm
    {
        readonly DeskIcon i; readonly MainUi ui;
        public IconVm(DeskIcon icon, MainUi u) { i = icon; ui = u; }
        public ImageSource Image { get { return i.Image; } }
        public string Name { get { return i.Name; } }
        public string Detail { get { return i.IsSystem ? L.T("Élément de Windows") : i.IsFolder ? L.T("Dossier") : i.Target.Length > 0 ? i.Target : Cleaner.SizeText(i.Size); } }
        public Category[] Cats { get { return Categories.All; } }
        public Category Cat
        {
            get { return Categories.Get(i.Category); }
            set { if (value != null && value.Id != i.Category) ui.SetCategory(i, value.Id); }
        }
        public bool Locked { get { return i.Locked; } set { if (value != i.Locked) ui.SetLocked(i, value); } }
    }

    public class MainUi
    {
        /// <summary>La fenêtre n'existe qu'une fois ouverte : en arrière-plan, l'application reste légère.</summary>
        public Window W { get; private set; }
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        bool Shown { get { return W != null && W.IsVisible; } }
        public readonly Engine E; public readonly Config C;
        bool loading, loaded, quitting; FramesWindow frames; Forms.NotifyIcon tray; IntPtr hwnd;
        readonly DispatcherTimer toastTimer = new DispatcherTimer(), previewTimer = new DispatcherTimer(), newTimer = new DispatcherTimer(), screenTimer = new DispatcherTimer(), clock = new DispatcherTimer(), namesTimer = new DispatcherTimer(), updateTimer = new DispatcherTimer();
        Action toastClick; TaskCompletionSource<bool> dialog;
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        HashSet<string> known = new HashSet<string>();
        string page = "Home";
        static readonly string[] PageNames = { "Home", "Tidy", "Shape", "Icons", "Clean", "Saved", "Auto", "Settings" };

        T F<T>(string n) where T : class
        {
            var o = W.FindName(n) as T; if (o == null) throw new InvalidOperationException("Élément manquant : " + n); return o;
        }
        Style S(string n) { return (Style)W.FindResource(n); }

        public MainUi(Config c)
        {
            C = c; E = new Engine(c);
            var src = new HwndSource(new HwndSourceParameters("BureauNet") { ParentWindow = new IntPtr(-3) }); // reçoit les raccourcis clavier, jamais affichée
            src.AddHook(Hook); hwnd = src.Handle; keys = src;
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // la carte graphique n'est utile que fenêtre ouverte
        }

        /// <summary>Crée la fenêtre au premier besoin.</summary>
        public void EnsureWindow()
        {
            if (W != null) return;
            RenderOptions.ProcessRenderMode = RenderMode.Default; E.KeepImages = true;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml")) using (var r = new StreamReader(s)) W = (Window)XamlReader.Parse(L.Xaml(r.ReadToEnd()));
            W.Height = Math.Min(W.Height, SystemParameters.WorkArea.Height - 20); W.Width = Math.Min(W.Width, SystemParameters.WorkArea.Width - 20);
            W.SourceInitialized += delegate { Theme.Apply(W, C.Theme); };
            Theme.Apply(W, C.Theme); owner = new WindowInteropHelper(W).EnsureHandle();
            using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(AppPath))
            {
                var img = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); img.Freeze(); W.Icon = img;
            }
            DesktopPreview.LoadWallpaper();
            Shapes.Load(C.Customs); BuildShapeList(); Wire(); LoadValues(); NameRows(W);
            W.Closing += OnClosing;
            W.Activated += delegate { if (loaded && !E.Busy) Try(RefreshAll); };
            F<RadioButton>("NavHome").IsChecked = true;
            if (loaded) { FillScreens(); RefreshAll(); }
        }
        readonly HwndSource keys; IntPtr owner;

        // ----- Démarrage, zone de notification, arrière-plan -----

        public void Start(bool inTray, bool resumed)
        {
            Shapes.Load(C.Customs);
            tray = new Forms.NotifyIcon { Text = "Bureau Net", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Visible = true };
            var m = new Forms.ContextMenuStrip();
            m.Items.Add(L.T("Ouvrir Bureau Net"), null, delegate { ShowWindow(); });
            m.Items.Add(new Forms.ToolStripSeparator());
            m.Items.Add(L.T("Ranger maintenant"), null, delegate { Run(() => Tidy(C.LastMode)); });
            m.Items.Add(L.T("Annuler la dernière action"), null, delegate { Run(Undo); });
            m.Items.Add(L.T("Masquer ou afficher les icônes"), null, delegate { Try(ToggleIcons); });
            m.Items.Add(L.T("Masquer ou afficher les noms"), null, delegate { Try(ToggleNames); });
            m.Items.Add(new Forms.ToolStripSeparator());
            m.Items.Add(L.T("Quitter"), null, delegate { Quit(); });
            tray.ContextMenuStrip = m;
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };

            ApplyHotkeys(false);
            foreach (var dir in new[] { Engine.UserDesktop, Engine.PublicDesktop })
                try
                {
                    var fw = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                    FileSystemEventHandler h = delegate { ui.BeginInvoke(new Action(() => Restart(newTimer, 2500))); };
                    fw.Created += h; fw.Deleted += h; fw.Renamed += delegate { ui.BeginInvoke(new Action(() => Restart(newTimer, 2500))); };
                    fw.EnableRaisingEvents = true; watchers.Add(fw);
                }
                catch (Exception) { }
            newTimer.Tick += delegate { newTimer.Stop(); Run(OnDesktopChanged); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { ui.BeginInvoke(new Action(() => Restart(screenTimer, 4000))); };
            screenTimer.Tick += delegate { screenTimer.Stop(); Run(OnScreenChanged); };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += delegate { ui.BeginInvoke(new Action(() => { if (W == null) return; Theme.Apply(W, C.Theme); DesktopPreview.LoadWallpaper(); if (loaded && Shown) Try(RefreshPage); })); };
            clock.Interval = TimeSpan.FromMinutes(1);
            clock.Tick += delegate { if (C.AutoMinutes > 0 && (DateTime.UtcNow - C.LastAuto.ToUniversalTime()).TotalMinutes >= C.AutoMinutes) Run(AutoTidy); };
            if (C.LastAuto.Year < 2000) C.LastAuto = DateTime.UtcNow;
            clock.Start();
            if (C.NamesHiddenNow == null) C.NamesHiddenNow = C.LastMode == "shape" && C.ShapeHideNames && C.History.Count > 0;
            namesTimer.Interval = TimeSpan.FromMilliseconds(80);
            namesTimer.Tick += delegate
            {
                try { E.KeepNames(); namesTimer.Interval = TimeSpan.FromMilliseconds(80); }
                catch (Exception) { namesTimer.Interval = TimeSpan.FromSeconds(3); } // Explorateur en cours de redémarrage
            };
            namesTimer.Start();
            try { Startup.Repair(); Installer.RecordVersion(); } catch (Exception) { }
            Updater.CleanOld(AppPath);
            updateTimer.Interval = TimeSpan.FromSeconds(inTray ? 60 : 15);
            updateTimer.Tick += delegate { updateTimer.Interval = TimeSpan.FromHours(12); if (C.AutoUpdate) Run(AutoUpdate); };
            updateTimer.Start();

            if (!inTray) ShowWindow();
            ui.BeginInvoke(new Action(() => Run(async () =>
            {
                if (inTray && !resumed) await Task.Delay(8000); // laisse l'Explorateur finir de charger le bureau
                FirstLoad(); await E.UpdateBlank();
                if (inTray && !resumed && C.AutoStart) await AutoTidy();
                if (inTray && resumed && !C.TrayHintShown)
                {
                    C.TrayHintShown = true; Save(); tray.ShowBalloonTip(5000, L.T("Bureau Net reste ouvert"), L.T("L'application est à côté de l'horloge. Clic droit sur l'icône pour quitter."), Forms.ToolTipIcon.Info);
                }
            })), DispatcherPriority.Background);
        }

        /// <summary>Lit le bureau et remplit l'interface (utilisé aussi par les tests).</summary>
        public void FirstLoad()
        {
            E.Scan(); known = new HashSet<string>(E.Icons.Select(i => i.Id)); loaded = true;
            FillScreens(); if (W != null) RefreshAll(); UpdateFrames();
        }

        static void Restart(DispatcherTimer t, int ms) { t.Stop(); t.Interval = TimeSpan.FromMilliseconds(ms); t.Start(); }

        public void ShowWindow()
        {
            EnsureWindow(); W.Show(); if (W.WindowState == WindowState.Minimized) W.WindowState = WindowState.Normal;
            W.Activate();
        }

        void OnClosing(object s, CancelEventArgs e)
        {
            if (quitting || tray == null) return;
            if (!C.TrayOnClose) { Quit(); return; }
            e.Cancel = true; W.Hide();
            ui.BeginInvoke(new Action(() => Run(GoLight)));
        }

        // Une fenêtre fermée garde ses dizaines de Mo : on repart sur un processus neuf, sans fenêtre
        async Task GoLight()
        {
            while (E.Busy || updating || dialog != null) await Task.Delay(300);
            if (Shown || quitting) return; // rouverte entre-temps
            Save();
            try { Updater.Relaunch(AppPath, true); } catch (Exception) { return; } // tant pis : on continue ainsi
            Quit();
        }

        public void Quit()
        {
            quitting = true; Save(); UnregisterKeys();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            CloseFrames(); keys.Dispose(); Application.Current.Shutdown();
        }

        async Task OnDesktopChanged()
        {
            if (!loaded) return;
            if (E.Busy) { Restart(newTimer, 1500); return; }
            await E.UpdateBlank(); E.Scan(); var now = new HashSet<string>(E.Icons.Select(i => i.Id));
            bool changed = !now.SetEquals(known); known = now;
            if (changed && C.AutoNew) await AutoTidy(); else if (Shown) RefreshPage();
        }

        async Task OnScreenChanged()
        {
            if (!loaded) return;
            FillScreens(); E.Scan();
            if (C.AutoScreen) await AutoTidy(); else UpdateFrames();
            if (Shown) RefreshPage();
        }

        async Task AutoTidy() { C.LastAuto = DateTime.UtcNow; await E.Apply(C.LastMode, C.Animate); AfterChange(); }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x312)
            {
                handled = true; int id = w.ToInt32();
                if (id == 1) Run(() => Tidy(C.LastMode)); else if (id == 2) Try(ToggleIcons); else if (id == 3) Run(Undo); else if (id == 4) Try(ToggleNames);
            }
            return IntPtr.Zero;
        }
        void UnregisterKeys() { for (int i = 1; i <= 4; i++) Native.UnregisterHotKey(hwnd, i); }
        void ApplyHotkeys(bool tell)
        {
            UnregisterKeys();
            if (!C.Hotkeys) return;
            bool ok = true; uint[] keys = { 0x52, 0x48, 0x5A, 0x4E };
            for (int i = 0; i < 4; i++) ok &= Native.RegisterHotKey(hwnd, i + 1, 0x4003, keys[i]); // CTRL+ALT, sans répétition
            if (!ok && tell) Toast(L.T("Un des raccourcis est déjà utilisé par un autre programme."), null, null);
        }

        // ----- Erreurs, messages, dialogues -----

        void Save() { try { C.Save(); } catch (Exception e) { Toast(L.T("Réglages non enregistrés : ") + e.Message, null, null); } }
        void Try(Action a) { try { a(); } catch (Exception e) { Fail(e); } }
        async void Run(Func<Task> a) { try { await a(); } catch (Exception e) { Fail(e); } }
        void Fail(Exception e)
        {
            try { Directory.CreateDirectory(Config.Dir); File.AppendAllText(System.IO.Path.Combine(Config.Dir, "erreurs.log"), DateTime.Now.ToString("s") + " " + e + Environment.NewLine); } catch (Exception) { }
            Toast(e is System.Runtime.InteropServices.COMException ? L.T("Le bureau Windows n'a pas répondu. Réessayez dans quelques secondes.") : e.Message, null, null);
        }

        void Toast(string text, string action, Action click)
        {
            if (W == null) return;
            F<TextBlock>("ToastText").Text = text; var b = F<Button>("ToastAction");
            b.Content = action; b.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible; toastClick = click;
            F<Border>("Toast").Visibility = Visibility.Visible; Restart(toastTimer, 7000);
        }

        async Task<bool> Ask(string title, string text, string ok, string input)
        {
            if (dialog != null) return false;
            F<TextBlock>("DlgTitle").Text = title; F<TextBlock>("DlgText").Text = text; F<Button>("DlgOk").Content = ok;
            F<TextBlock>("DlgText").Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            var t = F<TextBox>("DlgInput"); t.Visibility = input == null ? Visibility.Collapsed : Visibility.Visible; t.Text = input ?? "";
            F<Grid>("Overlay").Visibility = Visibility.Visible;
            if (input != null) { t.Focus(); t.SelectAll(); } else F<Button>("DlgCancel").Focus();
            dialog = new TaskCompletionSource<bool>();
            bool r = await dialog.Task; dialog = null;
            F<Grid>("Overlay").Visibility = Visibility.Collapsed; return r;
        }
        void EndDialog(bool r) { if (dialog != null) dialog.TrySetResult(r); }

        // ----- Liaison des réglages -----

        void Combo(string name, Func<string> get, Action<string> set)
        {
            var c = F<ComboBox>(name); loaders.Add(() => c.SelectedItem = c.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == get()) ?? c.Items.Cast<ComboBoxItem>().FirstOrDefault());
            c.SelectionChanged += delegate { var i = c.SelectedItem as ComboBoxItem; if (!loading && i != null) { set((string)i.Tag); Changed(); } };
        }
        void Check(string name, Func<bool> get, Action<bool> set)
        {
            var c = F<CheckBox>(name); loaders.Add(() => c.IsChecked = get());
            c.Click += delegate { Try(() => set(c.IsChecked == true)); Changed(); };
        }
        void Slide(string name, string label, Func<double> get, Action<double> set, Func<double, string> fmt)
        {
            var s = F<Slider>(name); var t = F<TextBlock>(label); loaders.Add(() => { s.Value = get(); t.Text = fmt(s.Value); });
            s.ValueChanged += delegate { t.Text = fmt(s.Value); if (!loading) { set(s.Value); Changed(); } };
        }
        readonly List<Action> loaders = new List<Action>();
        void LoadValues() { if (W == null) return; loading = true; foreach (var l in loaders) l(); loading = false; }
        void Changed() { Restart(previewTimer, 50); }

        void Wire()
        {
            foreach (var n in PageNames) { string p = n; F<RadioButton>("Nav" + n).Checked += delegate { Go(p); }; }
            toastTimer.Tick += delegate { toastTimer.Stop(); F<Border>("Toast").Visibility = Visibility.Collapsed; };
            F<Button>("ToastAction").Click += delegate { F<Border>("Toast").Visibility = Visibility.Collapsed; if (toastClick != null) toastClick(); };
            F<Button>("DlgOk").Click += delegate { EndDialog(true); }; F<Button>("DlgCancel").Click += delegate { EndDialog(false); };
            W.PreviewKeyDown += (s, e) =>
            {
                if (dialog == null) { EditorKey(e); return; }
                if (e.Key == Key.Escape) { EndDialog(false); e.Handled = true; }
                else if (e.Key == Key.Enter && F<TextBox>("DlgInput").IsKeyboardFocused) { EndDialog(true); e.Handled = true; }
            };
            previewTimer.Tick += delegate { previewTimer.Stop(); Save(); Try(RefreshPreviews); };

            F<Button>("HomeTidy").Click += delegate { Run(() => Tidy(C.LastMode)); };
            F<Button>("HomeUndo").Click += delegate { Run(Undo); };
            F<Button>("HomeHide").Click += delegate { Try(ToggleIcons); };
            F<Button>("HomeNames").Click += delegate { Try(ToggleNames); };
            Check("SetNames", () => C.NamesHiddenNow == true, SetNames);
            Check("SetUpdate", () => C.AutoUpdate, v => C.AutoUpdate = v); F<Button>("UpdateBtn").Click += delegate { Run(UpdateClick); };
            F<TextBlock>("VersionText").Text = "Bureau Net " + Updater.Current;
            CheckAsync("SetBlank", () => C.BlankNames, SetBlank); CheckAsync("SetBlankAll", () => C.BlankAll, SetBlankAll); CheckAsync("SetArrow", () => Arrow.Hidden, SetArrow);
            F<Button>("TidyApply").Click += delegate { Run(() => Tidy("tidy")); };
            F<Button>("ShapeApply").Click += delegate { Run(() => Tidy("shape")); };

            var style = F<ListBox>("TidyStyle");
            loaders.Add(() => style.SelectedItem = style.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == C.Presentation));
            style.SelectionChanged += delegate { var i = style.SelectedItem as ListBoxItem; if (!loading && i != null) { C.Presentation = (string)i.Tag; Changed(); } };
            Combo("TidySort", () => C.SortBy, v => C.SortBy = v); Check("TidyDesc", () => C.Descending, v => C.Descending = v);
            Combo("TidySide", () => C.Side, v => C.Side = v); Combo("TidySize", () => C.TidyIconSize.ToString(), v => C.TidyIconSize = int.Parse(v));
            Combo("TidyScreen", () => C.Screen, SetScreen); Combo("ShapeScreen", () => C.Screen, SetScreen);
            Slide("TidySpace", "TidySpaceText", () => C.Spacing, v => C.Spacing = v, v => v.ToString(L.T("0 %")));
            loaders.Add(BuildOrder);

            foreach (var name in new[] { "ShapeList", "ShapeCustom" })
            {
                var sl = F<ListBox>(name);
                loaders.Add(() => { sl.SelectedItem = sl.Items.Cast<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == C.Shape); ShapeRows(); });
                sl.SelectionChanged += delegate { var i = sl.SelectedItem as ListBoxItem; if (!loading && i != null) { C.Shape = (string)i.Tag; LoadValues(); Changed(); } };
            }
            var tx = F<TextBox>("ShapeText"); loaders.Add(() => tx.Text = C.ShapeText);
            tx.TextChanged += delegate { if (!loading) { C.ShapeText = tx.Text; Changed(); } };
            Slide("ShapeSize", "ShapeSizeText", () => C.ShapeSize, v => C.ShapeSize = v, v => v.ToString(L.T("0 %")));
            Slide("ShapeRot", "ShapeRotText", () => C.ShapeRotation, v => C.ShapeRotation = v, v => v.ToString("0") + "°");
            Slide("ShapeX", "ShapeXText", () => C.ShapeX, v => { C.ShapeX = v; ShapeRows(); }, v => (v * 100).ToString("+0.0;-0.0;0"));
            Slide("ShapeY", "ShapeYText", () => C.ShapeY, v => { C.ShapeY = v; ShapeRows(); }, v => (v * 100).ToString("+0.0;-0.0;0"));
            F<Button>("ShapeCenter").Click += delegate { C.ShapeX = C.ShapeY = 0; LoadValues(); Changed(); };
            var sp = F<DesktopPreview>("ShapePreview"); sp.Movable = true;
            sp.Moved += (dx, dy) =>
            {
                C.ShapeX = Math.Max(-0.5, Math.Min(0.5, C.ShapeX + dx)); C.ShapeY = Math.Max(-0.5, Math.Min(0.5, C.ShapeY + dy));
                LoadValues(); Try(() => ShowShape(false)); Changed();
            };
            Slide("ShapeMax", "ShapeMaxText", () => C.ShapeMax == 0 ? F<Slider>("ShapeMax").Maximum : C.ShapeMax, v => C.ShapeMax = v >= F<Slider>("ShapeMax").Maximum ? 0 : (int)v, v => v >= F<Slider>("ShapeMax").Maximum ? L.T("Toutes") : v.ToString("0"));
            Check("ShapeHide", () => C.ShapeHideNames, v => C.ShapeHideNames = v);
            Combo("ShapeSort", () => C.ShapeSort, v => C.ShapeSort = v); Combo("ShapeIcon", () => C.ShapeIconSize.ToString(), v => C.ShapeIconSize = int.Parse(v));
            WireEditor();
            F<Button>("ShapeRandom").Click += delegate
            {
                var r = new Random(); var ids = Shapes.All.Select(x => x.Id).Where(x => x != "text" && !x.StartsWith("custom:") && x != C.Shape).ToList();
                C.Shape = ids[r.Next(ids.Count)]; C.ShapeRotation = r.Next(3) == 0 ? r.Next(24) * 15 : 0; C.ShapeSize = 0.7 + r.Next(7) * 0.05; C.ShapeSort = r.Next(3) == 0 ? "type" : "color";
                LoadValues(); Changed();
            };

            F<TextBox>("IconSearch").TextChanged += delegate { Try(FillIcons); };
            F<ComboBox>("IconFilter").SelectionChanged += delegate { if (!loading) Try(FillIcons); };

            F<Button>("SaveLayout").Click += delegate { Run(SaveLayout); };

            Check("AutoNew", () => C.AutoNew, v => C.AutoNew = v); Check("AutoStart", () => C.AutoStart, v => { C.AutoStart = v; if (v && !Startup.Enabled) { Startup.Enabled = true; LoadValues(); } });
            Check("AutoScreen", () => C.AutoScreen, v => C.AutoScreen = v); Combo("AutoMinutes", () => C.AutoMinutes.ToString(), v => { C.AutoMinutes = int.Parse(v); C.LastAuto = DateTime.UtcNow; });
            Check("AutoRun", () => Startup.Enabled, v => { Startup.Enabled = v; if (!v && C.AutoStart) { C.AutoStart = false; LoadValues(); } });
            Check("AutoTray", () => C.TrayOnClose, v => C.TrayOnClose = v); Check("AutoKeys", () => C.Hotkeys, v => { C.Hotkeys = v; ApplyHotkeys(true); });

            Combo("SetLang", () => C.Language, v => { C.Language = v; Save(); Updater.Relaunch(AppPath, false); Quit(); });
            Combo("SetTheme", () => C.Theme, v => { C.Theme = v; Theme.Apply(W, v); }); Check("SetAnim", () => C.Animate, v => C.Animate = v);
            F<Button>("SetFolder").Click += delegate { Try(() => { Save(); System.Diagnostics.Process.Start("explorer.exe", "\"" + Config.Dir + "\""); }); };
            F<Button>("SetReset").Click += delegate { Run(Reset); }; F<Button>("SetQuit").Click += delegate { Quit(); };
        }

        void SetScreen(string v) { C.Screen = v; LoadValues(); }

        async Task Reset()
        {
            if (!await Ask(L.T("Réinitialiser les réglages ?"), L.T("Le tri, les motifs, les groupes modifiés et les icônes verrouillées reviennent à leur état d'origine. Vos dispositions et l'historique sont conservés."), L.T("Réinitialiser"), null)) return;
            var d = new Config();
            foreach (var p in typeof(Config).GetProperties().Where(p => p.CanWrite && !new[] { "Saved", "History", "Zones", "LastMoves", "TrayHintShown", "Language", "NamesHiddenNow", "HideNames", "BlankNames", "BlankAll", "BlankFiles", "SystemNames", "Customs" }.Contains(p.Name))) p.SetValue(C, p.GetValue(d, null), null);
            C.CategoryOrder = Categories.All.Select(c => c.Id).ToList();
            E.RefreshCategories(); Theme.Apply(W, C.Theme); ApplyHotkeys(false); Save(); LoadValues(); RefreshAll(); Toast(L.T("Réglages réinitialisés."), null, null);
        }

        // Nom lisible par les lecteurs d'écran : celui de la ligne de réglage
        static void NameRows(DependencyObject o)
        {
            foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
            {
                var r = c as SettingRow;
                if (r != null)
                {
                    var list = r.Content is Panel ? ((Panel)r.Content).Children.OfType<Control>() : new[] { r.Content as Control }.Where(x => x != null);
                    foreach (var x in list) if (!(x is Button) && AutomationProperties.GetName(x) == "" && !(x is CheckBox && ((CheckBox)x).Content != null)) AutomationProperties.SetName(x, r.Title);
                }
                NameRows(c);
            }
        }

        // ----- Navigation et contenu -----

        public void Go(string p)
        {
            page = p;
            foreach (var n in PageNames) F<FrameworkElement>("Page" + n).Visibility = n == p ? Visibility.Visible : Visibility.Collapsed;
            var nav = F<RadioButton>("Nav" + p); if (nav.IsChecked != true) nav.IsChecked = true;
            if (loaded) Try(RefreshPage);
        }

        void RefreshAll() { E.Scan(); DesktopPreview.CaptureWallpaper(E.IconRects()); RefreshPage(); }

        void RefreshPage()
        {
            if (W == null) return;
            if (page == "Home") FillHome(); else if (page == "Icons") FillIconPage(); else if (page == "Clean") FillClean(); else if (page == "Saved") FillSaved();
            else if (page == "Auto") F<TextBlock>("AutoInfo").Text = L.T("Les rangements automatiques utilisent votre dernier choix : ") + ModeText() + ".";
            var max = F<Slider>("ShapeMax"); int n = Math.Max(4, E.Icons.Count(i => !i.Locked));
            if (max.Maximum != n) { loading = true; max.Maximum = n; loading = false; LoadValues(); }
            RefreshPreviews();
        }

        string ModeText()
        {
            if (C.LastMode == "shape") return L.T("motif « ") + Shapes.Get(C.Shape).Name + L.T(" »");
            return C.Presentation == "simple" ? L.T("icônes à la suite") : C.Presentation == "zones" ? L.T("groupes dans des cadres") : L.T("icônes par groupes");
        }

        void RefreshPreviews()
        {
            if (!loaded) return;
            var area = ScreenRect();
            if (page == "Home")
                F<DesktopPreview>("HomePreview").Show(area, E.Icons, i => E.IconsVisible ? i.Pos : (POINT?)null, E.IconSize, E.IconsVisible ? C.Zones : null, false);
            else if (page == "Tidy")
            {
                var r = E.Compute("tidy"); ShowResult("TidyPreview", r, E.MetricsFor(C.TidyIconSize, false).Icon); F<TextBlock>("TidyNote").Text = r.Note;
            }
            else if (page == "Shape") ShowShape(true);
        }

        void ShowShape(bool animate)
        {
            {
                var r = E.Compute("shape");
                F<DesktopPreview>("ShapePreview").Show(ScreenRect(), E.Icons, i => { POINT p; return r.Pos.TryGetValue(i.Id, out p) ? p : i.Pos; }, E.MetricsFor(C.ShapeIconSize, false).Icon, r.Zones, animate);
                F<TextBlock>("ShapeTitle").Text = Shapes.Get(C.Shape).Name; F<TextBlock>("ShapeNote").Text = r.Note; F<Button>("ShapeApply").IsEnabled = r.InShape > 0;
            }
        }
        Rect ScreenRect() { var b = E.CurrentScreen.Bounds; return new Rect(b.X - E.Origin.X, b.Y - E.Origin.Y, b.Width, b.Height); }
        void ShowResult(string name, LayoutResult r, int size)
        {
            F<DesktopPreview>(name).Show(ScreenRect(), E.Icons, i => { POINT p; return r.Pos.TryGetValue(i.Id, out p) ? p : i.Pos; }, size, r.Zones, true);
        }

        void FillScreens()
        {
            if (W == null) return;
            loading = true;
            var all = Forms.Screen.AllScreens;
            foreach (var n in new[] { "TidyScreen", "ShapeScreen" })
            {
                var c = F<ComboBox>(n); c.Items.Clear();
                foreach (var s in all.OrderByDescending(x => x.Primary))
                    c.Items.Add(new ComboBoxItem { Tag = s.Primary ? "" : s.DeviceName, Content = (s.Primary ? L.T("Écran principal") : L.T("Écran ") + s.DeviceName.Replace(@"\\.\DISPLAY", "")) + " (" + s.Bounds.Width + " × " + s.Bounds.Height + ")" });
                F<SettingRow>(n + "Row").Visibility = all.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            loading = false; LoadValues();
        }

        TextBlock Glyph(string g, string color, double size)
        {
            var t = new TextBlock { Text = g, Style = S("Glyph"), FontSize = size }; if (color != null) t.Foreground = (Brush)new BrushConverter().ConvertFromString(color); return t;
        }

        void FillHome()
        {
            int n = E.Icons.Count;
            F<TextBlock>("HomeCount").Text = n + (n > 1 ? L.T(" icônes sur le bureau") : L.T(" icône sur le bureau"));
            F<TextBlock>("HomeMode").Text = L.T("Rangement choisi : ") + ModeText() + ".";
            F<Button>("HomeUndo").IsEnabled = C.History.Count > 0;
            F<Button>("HomeHide").Content = E.IconsVisible ? L.T("Masquer les icônes") : L.T("Afficher les icônes");
            F<Button>("HomeNames").Content = C.NamesHiddenNow == true ? L.T("Afficher les noms") : L.T("Masquer les noms");
            var p = F<WrapPanel>("HomeCats"); p.Children.Clear();
            foreach (var id in C.CategoryOrder)
            {
                int k = E.Icons.Count(i => i.Category == id); if (k == 0) continue;
                var cat = Categories.Get(id); string cid = id;
                var sp = new StackPanel { Orientation = Orientation.Horizontal }; sp.Children.Add(Glyph(cat.Glyph, null, 15));
                sp.Children.Add(new TextBlock { Text = cat.Name, Margin = new Thickness(9, 0, 9, 0) }); sp.Children.Add(new TextBlock { Text = k.ToString(), FontWeight = FontWeights.SemiBold });
                var b = new Button { Content = sp, Margin = new Thickness(0, 0, 6, 6), Height = 34, Padding = new Thickness(12, 0, 12, 0) };
                AutomationProperties.SetName(b, cat.Name + " : " + k);
                b.Click += delegate { Go("Icons"); var f = F<ComboBox>("IconFilter"); f.SelectedItem = f.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cid) ?? f.Items[0]; };
                p.Children.Add(b);
            }
            var tips = F<StackPanel>("HomeTips"); tips.Children.Clear();
            int br = Cleaner.Broken(E.Icons).Count, du = Cleaner.Duplicates(E.Icons).Count, fi = Cleaner.Plan(E.Icons, C.FileTarget, Engine.UserDesktop).Count;
            if (br > 0) Tip(tips, "\uE7BA", br == 1 ? L.T("1 raccourci ne fonctionne plus") : br + L.T(" raccourcis ne fonctionnent plus"), L.T("Le programme a été désinstallé ou déplacé"));
            if (du > 0) Tip(tips, "\uE8C8", du == 1 ? L.T("1 raccourci en double") : du + L.T(" raccourcis en double"), L.T("Deux icônes ouvrent la même chose"));
            if (fi > 0) Tip(tips, "\uE8B7", fi == 1 ? L.T("1 fichier posé sur le bureau") : fi + L.T(" fichiers posés sur le bureau"), L.T("Ils peuvent être rangés dans des dossiers"));
            if (tips.Children.Count == 0) tips.Children.Add(new SettingRow { Glyph = "\uE73E", Title = L.T("Rien à signaler"), Description = L.T("Aucun raccourci cassé, aucun doublon") });
        }
        void Tip(Panel p, string g, string t, string d)
        {
            var b = new Button { Content = L.T("Voir") }; AutomationProperties.SetName(b, L.T("Voir : ") + t); b.Click += delegate { Go("Clean"); }; p.Children.Add(new SettingRow { Glyph = g, Title = t, Description = d, Content = b });
        }

        void BuildOrder()
        {
            var p = F<StackPanel>("TidyOrder"); p.Children.Clear();
            for (int k = 0; k < C.CategoryOrder.Count; k++)
            {
                int i = k; var cat = Categories.Get(C.CategoryOrder[i]);
                var g = new DockPanel { Height = 38 };
                foreach (int d in new[] { 1, -1 })
                {
                    int dd = d; var b = new Button { Style = S("IconBtn"), Content = d < 0 ? "\uE70E" : "\uE70D", FontSize = 12, IsEnabled = i + d >= 0 && i + d < C.CategoryOrder.Count };
                    AutomationProperties.SetName(b, (d < 0 ? L.T("Monter ") : L.T("Descendre ")) + cat.Name); DockPanel.SetDock(b, Dock.Right);
                    b.Click += delegate { var id = C.CategoryOrder[i]; C.CategoryOrder.RemoveAt(i); C.CategoryOrder.Insert(i + dd, id); BuildOrder(); Changed(); };
                    g.Children.Add(b);
                }
                var gl = Glyph(cat.Glyph, null, 16); gl.Width = 32; g.Children.Add(gl); g.Children.Add(new TextBlock { Text = cat.Name, VerticalAlignment = VerticalAlignment.Center }); p.Children.Add(g);
            }
        }

        void BuildShapeList()
        {
            var demo = new Config { ShapeText = "ABC" };
            F<ListBox>("ShapeList").Items.Clear(); F<ListBox>("ShapeCustom").Items.Clear();
            foreach (var s in Shapes.All.Select(x => x.Aspect > 0 ? new ShapeDef { Id = x.Id, Key = x.Key, Make = x.Make } : x)) // miniature recadrée
            {
                var cv = new Canvas { Width = 40, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var st in Shapes.Strokes(s, demo, s.Id == "spiral" ? 3 : s.Id == "wave" || s.Id == "zigzag" ? 2 : s.Id == "rainbow" ? 3 : 1, 1, s.Id == "frame" ? 40 : 36, 30, 7, 7))
                {
                    var pl = new Polyline { StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Points = new PointCollection(st.Select(q => new Point(q.X + 20, q.Y + 17))) };
                    pl.SetResourceReference(Shape.StrokeProperty, "AccentText"); cv.Children.Add(pl);
                }
                var sp = new StackPanel { Width = 74 }; sp.Children.Add(cv); sp.Children.Add(new TextBlock { Text = s.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
                var it = new ListBoxItem { Tag = s.Id, Content = sp }; AutomationProperties.SetName(it, s.Name); F<ListBox>(s.Id.StartsWith("custom:") ? "ShapeCustom" : "ShapeList").Items.Add(it);
            }
        }
        void ShapeRows()
        {
            F<SettingRow>("ShapeTextRow").Visibility = C.Shape == "text" ? Visibility.Visible : Visibility.Collapsed;
            F<SettingRow>("ShapeRotRow").Visibility = C.Shape == "wave" || C.Shape == "frame" ? Visibility.Collapsed : Visibility.Visible;
            F<StackPanel>("ShapeMine").Visibility = C.Customs.Any(c => c.Id == C.Shape) ? Visibility.Visible : Visibility.Collapsed;
            F<Button>("ShapeCenter").Visibility = C.ShapeX != 0 || C.ShapeY != 0 ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("ShapeMineTitle").Visibility = C.Customs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ----- Éditeur de dessin -----

        CustomShape editing; readonly List<List<List<Point>>> undo = new List<List<List<Point>>>();

        void WireEditor()
        {
            var cv = F<DesktopPreview>("DrawCanvas"); cv.Drawing = cv.Large = true;
            cv.StrokesChanging += () => undo.Add(cv.Strokes.ToList());
            cv.StrokesChanged += () =>
            {
                var last = undo.Count > 0 ? undo[undo.Count - 1] : null;
                if (last != null && last.Count == cv.Strokes.Count && last.SequenceEqual(cv.Strokes)) undo.RemoveAt(undo.Count - 1); // rien n'a changé
                Try(RefreshEditor);
            };
            var tools = F<ListBox>("DrawTools"); tools.SelectedIndex = 0; tools.SelectionChanged += delegate { var i = tools.SelectedItem as ListBoxItem; if (i != null) cv.Tool = (string)i.Tag; };
            F<Button>("ShapeNew").Click += delegate { OpenEditor(null); };
            F<Button>("ShapeEdit").Click += delegate { OpenEditor(C.Customs.FirstOrDefault(c => c.Id == C.Shape)); };
            F<Button>("ShapeDelete").Click += delegate { Run(DeleteShape); };
            F<Button>("DrawUndo").Click += delegate { UndoStroke(); };
            F<Button>("DrawClear").Click += delegate { undo.Add(cv.Strokes.ToList()); cv.Strokes.Clear(); Try(RefreshEditor); };
            F<Button>("DrawCancel").Click += delegate { CloseEditor(); };
            F<Button>("DrawSave").Click += delegate { Try(SaveShape); };
        }

        void OpenEditor(CustomShape s)
        {
            editing = s; undo.Clear(); var cv = F<DesktopPreview>("DrawCanvas");
            cv.Strokes = s == null ? new List<List<Point>>() : s.Strokes.Select(l => l.Select(p => new Point(p[0], p[1])).ToList()).ToList();
            F<TextBox>("DrawName").Text = s == null ? L.T("Mon motif ") + (C.Customs.Count + 1) : s.Name;
            F<ListBox>("DrawTools").SelectedIndex = 0;
            F<Grid>("DrawPage").Visibility = Visibility.Visible; Try(RefreshEditor);
        }
        void CloseEditor() { F<Grid>("DrawPage").Visibility = Visibility.Collapsed; Shapes.Load(C.Customs); }
        void UndoStroke()
        {
            if (undo.Count == 0) return;
            F<DesktopPreview>("DrawCanvas").Strokes = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); Try(RefreshEditor);
        }
        void EditorKey(KeyEventArgs e)
        {
            if (F<Grid>("DrawPage").Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape) { CloseEditor(); e.Handled = true; }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && !F<TextBox>("DrawName").IsKeyboardFocused) { UndoStroke(); e.Handled = true; }
        }

        CustomShape Draft(string id, string name)
        {
            var r = ScreenRect();
            return new CustomShape { Id = id, Name = name, Aspect = r.Width / r.Height, Strokes = F<DesktopPreview>("DrawCanvas").Strokes.Select(l => l.Select(p => new[] { Math.Round(p.X, 4), Math.Round(p.Y, 4) }).ToList()).ToList() };
        }

        // Montre tout de suite où iront les icônes
        void RefreshEditor()
        {
            var cv = F<DesktopPreview>("DrawCanvas"); bool any = cv.Strokes.Count > 0;
            F<Button>("DrawUndo").IsEnabled = undo.Count > 0; F<Button>("DrawClear").IsEnabled = any; F<Button>("DrawSave").IsEnabled = any;
            string shape = C.Shape; double size = C.ShapeSize, rot = C.ShapeRotation, ox = C.ShapeX, oy = C.ShapeY; LayoutResult r = null;
            if (any)
            {
                Shapes.Load(new[] { Draft("custom:draft", "") });
                C.Shape = "custom:draft"; C.ShapeSize = 1; C.ShapeRotation = C.ShapeX = C.ShapeY = 0;
                try { r = E.Compute("shape"); } finally { C.Shape = shape; C.ShapeSize = size; C.ShapeRotation = rot; C.ShapeX = ox; C.ShapeY = oy; Shapes.Load(C.Customs); }
            }
            cv.Show(ScreenRect(), E.Icons, i => { POINT p; return r != null && r.Pos.TryGetValue(i.Id, out p) ? p : (POINT?)null; }, E.MetricsFor(C.ShapeIconSize, false).Icon, null, false);
            F<TextBlock>("DrawNote").Text = any ? r.Note : L.T("Dessinez avec la souris. Maj : ligne droite, carré ou cercle parfait.");
        }

        void SaveShape()
        {
            string name = F<TextBox>("DrawName").Text.Trim(); var d = Draft(editing == null ? "custom:" + Guid.NewGuid().ToString("N") : editing.Id, name.Length == 0 ? L.T("Sans nom") : name);
            int at = editing == null ? -1 : C.Customs.IndexOf(editing);
            if (at >= 0) C.Customs[at] = d; else C.Customs.Add(d);
            C.Shape = d.Id; C.ShapeSize = 1; C.ShapeRotation = C.ShapeX = C.ShapeY = 0; Save(); CloseEditor(); BuildShapeList(); LoadValues(); RefreshPreviews();
        }

        async Task DeleteShape()
        {
            var s = C.Customs.FirstOrDefault(c => c.Id == C.Shape); if (s == null) return;
            if (!await Ask(L.T("Supprimer « ") + s.Name + L.T(" » ?"), L.T("Ce motif ne pourra pas être récupéré."), L.T("Supprimer"), null)) return;
            C.Customs.Remove(s); C.Shape = "heart"; Save(); Shapes.Load(C.Customs); BuildShapeList(); LoadValues(); RefreshPreviews();
        }

        void FillIconPage()
        {
            var f = F<ComboBox>("IconFilter"); var cur = f.SelectedItem as ComboBoxItem; string tag = cur == null ? "" : (string)cur.Tag;
            loading = true; f.Items.Clear(); f.Items.Add(new ComboBoxItem { Tag = "", Content = L.T("Tous les groupes") });
            foreach (var c in Categories.All) { int n = E.Icons.Count(i => i.Category == c.Id); if (n > 0) f.Items.Add(new ComboBoxItem { Tag = c.Id, Content = c.Name + " (" + n + ")" }); }
            f.SelectedItem = f.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? f.Items[0]; loading = false;
            FillIcons();
        }
        void FillIcons()
        {
            string q = F<TextBox>("IconSearch").Text.Trim(); var f = F<ComboBox>("IconFilter").SelectedItem as ComboBoxItem; string cat = f == null ? "" : (string)f.Tag;
            F<ListBox>("IconList").ItemsSource = E.Icons.Where(i => (cat == "" || i.Category == cat) && i.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).Select(i => new IconVm(i, this)).ToList();
        }
        public void SetCategory(DeskIcon i, string cat)
        {
            if (cat == i.AutoCategory) C.Overrides.Remove(i.Id); else C.Overrides[i.Id] = cat;
            i.Category = cat; Save();
        }
        public void SetLocked(DeskIcon i, bool v) { C.Locked.Remove(i.Id); if (v) C.Locked.Add(i.Id); i.Locked = v; Save(); }

        // ----- Nettoyage -----

        void FillClean()
        {
            var body = F<StackPanel>("CleanBody"); body.Children.Clear();
            CleanSection(body, L.T("Raccourcis qui ne fonctionnent plus"), L.T("Le programme ou le fichier visé n'existe plus."), Cleaner.Broken(E.Icons));
            CleanSection(body, L.T("Raccourcis en double"), L.T("Plusieurs icônes ouvrent exactement la même chose. Une seule est gardée."), Cleaner.Duplicates(E.Icons));

            body.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("Fichiers posés sur le bureau") });
            var combo = new ComboBox { Width = 290 }; combo.Items.Add(new ComboBoxItem { Tag = "folders", Content = L.T("Dossier « Mes fichiers » sur le bureau") }); combo.Items.Add(new ComboBoxItem { Tag = "libraries", Content = L.T("Documents, Images, Vidéos, Musique") });
            combo.SelectedIndex = C.FileTarget == "libraries" ? 1 : 0;
            combo.SelectionChanged += delegate { C.FileTarget = (string)((ComboBoxItem)combo.SelectedItem).Tag; Save(); FillClean(); };
            body.Children.Add(new SettingRow { Glyph = "\uE8DE", Title = L.T("Ranger les fichiers dans"), Description = L.T("Documents, images, vidéos, musique et archives. Les programmes et raccourcis ne sont pas touchés."), Content = combo });
            var plan = Cleaner.Plan(E.Icons, C.FileTarget, Engine.UserDesktop);
            var b = new Button { Style = S("AccentBtn"), IsEnabled = plan.Count > 0, Content = plan.Count == 0 ? L.T("Rien à ranger") : plan.Count == 1 ? L.T("Ranger 1 fichier") : L.T("Ranger ") + plan.Count + L.T(" fichiers") };
            b.Click += delegate { Run(() => MoveFiles(plan)); };
            string names = string.Join(", ", plan.Take(4).Select(x => x.Key.Name)) + (plan.Count > 4 ? "…" : "");
            body.Children.Add(new SettingRow { Glyph = "\uE8A5", Title = plan.Count == 0 ? L.T("Aucun fichier à ranger") : plan.Count + (plan.Count > 1 ? L.T(" fichiers concernés") : L.T(" fichier concerné")), Description = names, Content = b });
            if (C.LastMoves.Count > 0)
            {
                var u = new Button { Content = L.T("Remettre sur le bureau") }; u.Click += delegate { Try(UndoFiles); };
                body.Children.Add(new SettingRow { Glyph = "\uE7A7", Title = L.T("Dernier rangement de fichiers"), Description = C.LastMoves.Count + (C.LastMoves.Count > 1 ? L.T(" fichiers déplacés") : L.T(" fichier déplacé")), Content = u });
            }
            CleanSection(body, L.T("Fichiers anciens ou volumineux"), L.T("Non modifiés depuis six mois, ou de plus de 200 Mo. À vous de voir s'ils servent encore."), Cleaner.Old(E.Icons));
        }

        void CleanSection(Panel body, string title, string desc, List<CleanItem> items)
        {
            body.Children.Add(new TextBlock { Style = S("H2"), Text = title });
            if (items.Count == 0) { body.Children.Add(new SettingRow { Glyph = "\uE73E", Title = L.T("Rien à signaler") }); return; }
            var p = new StackPanel(); var boxes = new List<KeyValuePair<CheckBox, CleanItem>>();
            p.Children.Add(new TextBlock { Style = S("Sub"), Text = desc, Margin = new Thickness(0, 2, 0, 6) });
            var del = new Button { Content = L.T("Mettre à la Corbeille"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 4) };
            Action upd = () => del.IsEnabled = boxes.Any(x => x.Key.IsChecked == true);
            foreach (var it in items)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(new Image { Source = it.Icon.Image, Width = 26, Height = 26, Margin = new Thickness(4, 0, 12, 0) });
                var tx = new StackPanel(); tx.Children.Add(new TextBlock { Text = it.Icon.Name }); tx.Children.Add(new TextBlock { Text = it.Reason, Style = S("Sub"), MaxWidth = 660, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.Reason }); row.Children.Add(tx);
                var c = new CheckBox { Content = row, IsChecked = it.Suggested, Margin = new Thickness(0, 5, 0, 5) }; AutomationProperties.SetName(c, it.Icon.Name); c.Click += delegate { upd(); };
                boxes.Add(new KeyValuePair<CheckBox, CleanItem>(c, it)); p.Children.Add(c);
            }
            upd(); p.Children.Add(del);
            del.Click += delegate
            {
                Run(async () =>
                {
                    var sel = boxes.Where(x => x.Key.IsChecked == true).Select(x => x.Value.Icon).ToList();
                    string list = string.Join("\n", sel.Take(8).Select(i => "•  " + i.Name)) + (sel.Count > 8 ? L.T("\net ") + (sel.Count - 8) + L.T(" autres") : "");
                    if (!await Ask(sel.Count == 1 ? L.T("Mettre cet élément à la Corbeille ?") : L.T("Mettre ces ") + sel.Count + L.T(" éléments à la Corbeille ?"), list, L.T("Mettre à la Corbeille"), null)) return;
                    int ok = Cleaner.Recycle(sel.Select(i => E.RealName(i.Id)).ToList(), owner);
                    RefreshAll();
                    Toast(ok == sel.Count ? (ok == 1 ? L.T("1 élément mis à la Corbeille.") : ok + L.T(" éléments mis à la Corbeille.")) : ok + L.T(" sur ") + sel.Count + L.T(" mis à la Corbeille. Les autres n'ont pas pu être supprimés."), null, null);
                });
            };
            body.Children.Add(new Border { Style = S("Card"), Child = p });
        }

        async Task MoveFiles(List<KeyValuePair<DeskIcon, string>> plan)
        {
            string where = string.Join("\n", plan.GroupBy(p => p.Value).Select(g => "•  " + g.Count() + (g.Count() > 1 ? L.T(" fichiers vers ") : L.T(" fichier vers ")) + g.Key));
            if (!await Ask(L.T("Ranger les fichiers du bureau ?"), where + L.T("\n\nVous pourrez les remettre sur le bureau ensuite."), L.T("Ranger"), null)) return;
            var errors = new List<string>(); var done = Cleaner.Execute(plan, errors);
            if (done.Count > 0) { C.LastMoves = done; Save(); }
            RefreshAll();
            Toast(done.Count + (done.Count > 1 ? L.T(" fichiers rangés.") : L.T(" fichier rangé.")) + (errors.Count > 0 ? " " + errors.Count + L.T(" non déplacé(s), par exemple ") + errors[0] : ""), done.Count > 0 ? L.T("Annuler") : null, () => Try(UndoFiles));
        }
        void UndoFiles()
        {
            C.LastMoves = Cleaner.UndoMoves(C.LastMoves); Save(); RefreshAll();
            Toast(C.LastMoves.Count == 0 ? L.T("Fichiers remis sur le bureau.") : C.LastMoves.Count + L.T(" fichier(s) n'ont pas pu être remis."), null, null);
        }

        // ----- Dispositions -----

        async Task SaveLayout()
        {
            if (!await Ask(L.T("Enregistrer la disposition"), null, L.T("Enregistrer"), L.T("Disposition ") + (C.Saved.Count + 1))) return;
            string n = F<TextBox>("DlgInput").Text.Trim(); C.Saved.Insert(0, E.Take(n.Length == 0 ? L.T("Sans nom") : n)); Save(); FillSaved(); Toast(L.T("Disposition enregistrée."), null, null);
        }

        void FillSaved()
        {
            var p = F<StackPanel>("SavedList"); p.Children.Clear();
            foreach (var s in C.Saved) p.Children.Add(SnapRow(s, C.Saved));
            if (C.Saved.Count == 0) p.Children.Add(new SettingRow { Glyph = "\uE946", Title = L.T("Aucune disposition enregistrée") });
            p = F<StackPanel>("HistoryList"); p.Children.Clear();
            foreach (var s in C.History) p.Children.Add(SnapRow(s, C.History));
            if (C.History.Count == 0) p.Children.Add(new SettingRow { Glyph = "\uE946", Title = L.T("L'historique est vide") });
        }

        UIElement SnapRow(Snapshot s, List<Snapshot> list)
        {
            var d = new DockPanel();
            var prev = new DesktopPreview { Height = 62, Margin = new Thickness(0, 0, 16, 0) };
            var rect = s.Screen != null && s.Screen.Length == 4 && s.Screen[2] > 0 ? new Rect(s.Screen[0], s.Screen[1], s.Screen[2], s.Screen[3]) : ScreenRect();
            prev.Show(rect, E.Icons, i => { int[] q; return s.Icons.TryGetValue(i.Id, out q) ? new POINT(q[0], q[1]) : (POINT?)null; }, s.IconSize, s.Zones, false);
            d.Children.Add(prev);
            var del = new Button { Style = S("IconBtn"), Content = "\uE74D", Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("Supprimer") }; AutomationProperties.SetName(del, L.T("Supprimer ") + s.Name); DockPanel.SetDock(del, Dock.Right);
            del.Click += delegate { Run(async () => { if (list == C.Saved && !await Ask(L.T("Supprimer « ") + s.Name + L.T(" » ?"), L.T("Cette disposition ne pourra pas être récupérée. Vos icônes ne bougent pas."), L.T("Supprimer"), null)) return; list.Remove(s); Save(); FillSaved(); }); };
            d.Children.Add(del);
            var go = new Button { Content = L.T("Restaurer"), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(go, L.T("Restaurer ") + s.Name); DockPanel.SetDock(go, Dock.Right);
            go.Click += delegate { Run(async () => { await E.Restore(s, C.Animate, true); AfterChange(); Done(L.T("Disposition restaurée.")); }); };
            d.Children.Add(go);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(new TextBlock { Text = s.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            t.Children.Add(new TextBlock { Style = S("Sub"), Text = s.Date.ToLocalTime().ToString(L.T("d MMMM yyyy 'à' HH:mm")) + "  ·  " + s.Icons.Count + L.T(" icônes") }); d.Children.Add(t);
            return new Border { Style = S("Card"), Padding = new Thickness(12, 9, 12, 9), Child = d };
        }

        // ----- Actions -----

        async Task Tidy(string mode)
        {
            var r = await E.Apply(mode, C.Animate); if (r == null) return;
            AfterChange(); Done(mode == "shape" ? L.T("Motif appliqué.") : L.T("Bureau rangé."));
        }
        async Task Undo()
        {
            if (!await E.Undo(C.Animate)) { Toast(L.T("Rien à annuler."), null, null); return; }
            AfterChange(); Toast(L.T("Le bureau est revenu comme avant."), null, null);
        }
        void Done(string text) { Toast(text, L.T("Annuler"), () => Run(Undo)); }
        void AfterChange() { known = new HashSet<string>(E.Icons.Select(i => i.Id)); UpdateFrames(); LoadValues(); Save(); if (Shown) RefreshPage(); }
        void CheckAsync(string name, Func<bool> get, Func<bool, Task> set)
        {
            var c = F<CheckBox>(name); loaders.Add(() => c.IsChecked = get());
            c.Click += delegate
            {
                bool v = c.IsChecked == true;
                Run(async () => { c.IsEnabled = false; try { await set(v); } finally { c.IsEnabled = true; LoadValues(); } });
            };
        }

        async Task SetBlank(bool hide)
        {
            C.BlankNames = hide; int failed = await E.SyncNames(true); AfterChange();
            Toast(failed > 0 ? failed + (failed > 1 ? L.T(" éléments n'ont") : L.T(" élément n'a")) + L.T(" pas pu être renommé : en cours d'utilisation, ou autorisation refusée.")
                : hide ? L.T("Noms rendus invisibles. Les vrais noms sont archivés.") : L.T("Les vrais noms sont de retour."), null, null);
        }

        async Task SetBlankAll(bool all)
        {
            if (all && !await Ask(L.T("Inclure les dossiers et les fichiers ?"), L.T("Ils seront vraiment renommés. Un programme ou un raccourci qui utilise l'un d'eux ne le trouvera plus tant que l'option est active.\n\nLes vrais noms reviennent quand vous désactivez."), L.T("Inclure"), null)) return;
            C.BlankAll = all; Save(); if (C.BlankNames) await SetBlank(true);
        }

        async Task SetArrow(bool hide)
        {
            if (!await Ask(hide ? L.T("Retirer la flèche des raccourcis ?") : L.T("Remettre la flèche des raccourcis ?"),
                L.T("Windows va demander une autorisation d'administrateur, car ce réglage concerne tous les utilisateurs du PC.\n\nL'Explorateur redémarre ensuite : l'écran clignote un instant et vos fenêtres de dossiers ouvertes se ferment."), hide ? L.T("Retirer la flèche") : L.T("Remettre la flèche"), null)) return;
            if (!await Elevated.Run(hide ? "arrow-hide" : "arrow-show")) { Toast(L.T("Rien n'a changé : l'autorisation a été refusée."), null, null); return; }
            CloseFrames(); await E.RestartExplorer(); AfterChange();
            Toast(hide ? L.T("Flèche retirée.") : L.T("Flèche remise."), null, null);
        }

        // ----- Mises à jour -----

        static string AppPath { get { return Assembly.GetExecutingAssembly().Location; } }
        bool updating; UpdateInfo ready;

        void UpdateText(string t) { if (W != null) F<SettingRow>("UpdateRow").Description = t; }

        async Task AutoUpdate()
        {
            if (updating) return;
            try
            {
                if (ready == null) ready = await Updater.Check();
                if (ready == null) { UpdateText(L.T("Vous avez la dernière version.")); return; }
            }
            catch (InvalidOperationException) { return; } // pas de connexion : on réessaiera plus tard
            if (!Shown && !E.Busy && dialog == null) await InstallUpdate();
            else { ShowReady(); Toast(L.T("La version ") + ready.Version + L.T(" est disponible."), L.T("Mettre à jour"), () => Run(InstallUpdate)); }
        }
        void ShowReady() { UpdateText(L.T("La version ") + ready.Version + L.T(" est disponible.")); F<Button>("UpdateBtn").Content = L.T("Mettre à jour"); }

        async Task UpdateClick()
        {
            if (updating) return;
            if (ready != null) { await InstallUpdate(); return; }
            var b = F<Button>("UpdateBtn"); b.IsEnabled = false; UpdateText(L.T("Recherche en cours…"));
            try { ready = await Updater.Check(); if (ready != null) ShowReady(); else UpdateText(L.T("Vous avez la dernière version.")); }
            catch (Exception e) { UpdateText(e.Message); }
            finally { b.IsEnabled = true; }
        }

        async Task InstallUpdate()
        {
            if (updating || ready == null) return;
            updating = true; var b = W == null ? new Button() : F<Button>("UpdateBtn"); b.IsEnabled = false; UpdateText(L.T("Téléchargement et vérification…"));
            try
            {
                await Updater.Install(ready, AppPath);
                while (E.Busy) await Task.Delay(200);
                Updater.Relaunch(AppPath, !Shown); Quit();
            }
            catch (Exception e) { ready = null; b.Content = L.T("Rechercher"); UpdateText(e.Message); throw; }
            finally { updating = false; b.IsEnabled = true; }
        }

        void ToggleNames() { SetNames(C.NamesHiddenNow != true); }
        void SetNames(bool hide)
        {
            E.SetNames(hide); Save(); LoadValues(); if (Shown && loaded) RefreshPage();
            if (hide) Toast(L.T("Noms masqués. Ils le restent tant que Bureau Net est ouvert, même à côté de l'horloge."), null, null);
            else Toast(L.T("Noms affichés. S'ils se chevauchent, rangez le bureau."), L.T("Ranger"), () => Run(() => Tidy("tidy")));
        }
        void ToggleIcons() { E.ToggleVisible(); UpdateFrames(); if (Shown && loaded) RefreshPage(); }

        void CloseFrames() { if (frames != null) { try { frames.Close(); } catch (Exception) { } frames = null; } }
        void UpdateFrames()
        {
            CloseFrames();
            if (C.Zones.Count == 0 || !E.IconsVisible || tray == null) return;
            frames = new FramesWindow(C.Zones, E.Origin); frames.Show();
        }
    }
}
