using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace BureauNet
{
    public class Engine
    {
        public Config Cfg;
        public List<DeskIcon> Icons = new List<DeskIcon>();
        public POINT Origin; public POINT Spacing; public int IconSize; public bool IconsVisible = true, NamesHidden;
        double textWidth = 94, textHeight = 50;
        public bool Busy { get; private set; }

        /// <summary>Vrai quand la fenêtre est ouverte : les images des icônes sont alors gardées en mémoire.</summary>
        public bool KeepImages;
        readonly Dictionary<string, DeskIcon> cache = new Dictionary<string, DeskIcon>(StringComparer.OrdinalIgnoreCase);

        public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public static readonly string PublicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        public Engine(Config c) { Cfg = c; }

        // ----- Lecture du bureau -----

        public void Scan() { using (var v = new DesktopView()) Scan(v); }

        void Scan(DesktopView v)
        {
            Origin = v.Origin; Spacing = v.Spacing; IconSize = v.IconSize; IconsVisible = v.IconsVisible;
            NamesHidden = (v.Flags & DesktopView.HIDENAMES) != 0;
            if (!NamesHidden) { textHeight = Spacing.Y - IconSize; if (IconSize <= 48) textWidth = Spacing.X; }
            var list = new List<DeskIcon>();
            foreach (var id in v.Ids)
            {
                DeskIcon i;
                DateTime stamp = DateTime.MinValue;
                bool isPath = !id.StartsWith("::");
                if (isPath) try { stamp = File.GetLastWriteTime(id); } catch (Exception) { }
                if (!cache.TryGetValue(id, out i) || i.Date != stamp) { i = Read(v, id, isPath, stamp, Cfg); cache[id] = i; }
                try { i.Pos = v.GetPos(id); } catch (COMException) { continue; }
                if (KeepImages && i.Image == null) try { LoadImage(i, v.Pidl(id)); } catch (Exception) { }
                list.Add(i);
            }
            Icons = list;
            RefreshCategories();
        }

        public void RefreshCategories()
        {
            foreach (var i in Icons)
            {
                string o; i.Category = Cfg.Overrides.TryGetValue(i.Id, out o) && Categories.All.Any(c => c.Id == o) ? o : i.AutoCategory;
                i.Locked = Cfg.Locked.Contains(i.Id);
            }
        }

        static DeskIcon Read(DesktopView v, string id, bool isPath, DateTime stamp, Config cfg)
        {
            string shown = v.DisplayName(id), real = null;
            if (!isPath) { string n; if (BlankNames.IsBlank(shown)) shown = cfg.SystemNames.TryGetValue(id, out n) ? n : L.T("Élément de Windows"); }
            else
            {
                var rec = cfg.BlankFiles.FirstOrDefault(r => r.To.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (rec != null) { real = Path.GetFileName(rec.From); shown = BlankNames.IsShortcut(real) ? real.Substring(0, real.Length - 4) : real; }
            }
            var i = new DeskIcon { Id = id, Name = shown, RealFile = real ?? (isPath ? Path.GetFileName(id) : ""), IsSystem = !isPath, Date = stamp };
            if (isPath)
            {
                i.IsPublic = id.StartsWith(PublicDesktop + "\\", StringComparison.OrdinalIgnoreCase);
                if (Directory.Exists(id)) i.IsFolder = true;
                else
                {
                    i.Ext = Path.GetExtension(id).ToLowerInvariant();
                    try { i.Size = new FileInfo(id).Length; } catch (Exception) { }
                    if (i.Ext == ".lnk") { i.IsLink = true; LinkReader.Read(id, out i.Target, out i.Args); }
                    else if (i.Ext == ".url")
                    {
                        i.IsUrl = true;
                        try { i.Target = (File.ReadLines(id).FirstOrDefault(l => l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) ?? "URL=").Substring(4).Trim(); } catch (Exception) { }
                    }
                }
            }
            i.AutoCategory = Categories.Classify(i);
            return i;
        }

        // Le tri par couleur a besoin des images, mais seulement le temps de les analyser
        void ReadColors(DesktopView v)
        {
            foreach (var i in Icons.Where(i => !i.Colored && v.Has(i.Id)))
            {
                try { LoadImage(i, v.Pidl(i.Id)); } catch (Exception) { }
                if (!KeepImages) i.Image = null;
            }
        }

        static IImageList imageList;
        static void LoadImage(DeskIcon i, IntPtr pidl)
        {
            if (imageList == null) { var g = typeof(IImageList).GUID; Native.SHGetImageList(2, ref g, out imageList); }
            var fi = new SHFILEINFO();
            Native.SHGetFileInfo(pidl, 0, ref fi, Marshal.SizeOf(fi), 0x8 | 0x4000); // PIDL | SYSICONINDEX
            IntPtr h; imageList.GetIcon(fi.iIcon, 1, out h);
            if (h == IntPtr.Zero) return;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze(); i.Image = src; i.Colored = true;
                var px = new byte[src.PixelWidth * src.PixelHeight * 4];
                src.CopyPixels(px, src.PixelWidth * 4, 0);
                double sx = 0, sy = 0, sat = 0, lum = 0, n = 0;
                for (int k = 0; k < px.Length; k += 4)
                {
                    double a = px[k + 3] / 255.0; if (a < 0.3) continue;
                    double b = px[k], g2 = px[k + 1], r = px[k + 2], mx = Math.Max(r, Math.Max(g2, b)), mn = Math.Min(r, Math.Min(g2, b)), d = mx - mn;
                    double s = mx > 0 ? d / mx : 0, w = a * s * mx / 255;
                    if (d > 0)
                    {
                        double hue = mx == r ? (g2 - b) / d : mx == g2 ? 2 + (b - r) / d : 4 + (r - g2) / d;
                        sx += w * Math.Cos(hue * Math.PI / 3); sy += w * Math.Sin(hue * Math.PI / 3);
                    }
                    sat += w; lum += a * mx / 255; n += a;
                }
                if (n > 0) { i.Sat = sat / n; i.Lum = lum / n; i.Hue = (Math.Atan2(sy, sx) * 180 / Math.PI + 375) % 360; }
            }
            finally { Native.DestroyIcon(h); }
        }

        /// <summary>Surface occupée à l'écran par chaque icône, avec son nom s'il est affiché.</summary>
        public List<Int32Rect> IconRects()
        {
            if (!IconsVisible) return new List<Int32Rect>();
            return Icons.Select(i => NamesHidden || IsRecorded(i.Id) ? new Int32Rect(i.Pos.X - 2, i.Pos.Y - 2, IconSize + 4, IconSize + 4)
                : new Int32Rect(i.Pos.X - (Spacing.X - IconSize) / 2 + 1, i.Pos.Y - 1, Spacing.X - 2, Spacing.Y - 2)).ToList();
        }

        // ----- Écrans et calculs -----

        public Forms.Screen CurrentScreen
        {
            get { return Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Cfg.Screen) ?? Forms.Screen.PrimaryScreen; }
        }

        /// <summary>Zone utilisable de l'écran choisi, dans le repère des icônes.</summary>
        public Rect Area(Forms.Screen s)
        {
            var w = s.WorkingArea; return new Rect(w.X - Origin.X, w.Y - Origin.Y, w.Width, w.Height);
        }

        public Metrics MetricsFor(int size, bool hideNames)
        {
            int ic = size > 0 ? size : IconSize;
            // La largeur dépend surtout du texte ; la hauteur suit la taille de l'icône
            double cw = Math.Max(textWidth, ic + 20), ch = ic + textHeight;
            if (!NamesHidden && ic == IconSize) { cw = Spacing.X; ch = Spacing.Y; }
            if (hideNames) { cw = ic + 14; ch = ic + 12; }
            return new Metrics { Cw = cw, Ch = ch, Icon = ic };
        }

        public LayoutResult Compute(string mode)
        {
            var area = Area(CurrentScreen); var b = CurrentScreen.Bounds;
            return mode == "shape"
                ? Layout.Shape(Icons, Cfg, area, MetricsFor(Cfg.ShapeIconSize, Cfg.ShapeHideNames || Cfg.HideNames || Cfg.BlankNames), new Rect(b.X - Origin.X, b.Y - Origin.Y, b.Width, b.Height))
                : Layout.Tidy(Icons, Cfg, area, MetricsFor(Cfg.TidyIconSize, Cfg.HideNames || Cfg.BlankNames));
        }

        // ----- Application -----

        public async Task<LayoutResult> Apply(string mode, bool animate)
        {
            if (Busy) return null;
            Busy = true;
            try
            {
                using (var v = new DesktopView())
                {
                    Scan(v);
                    PushHistory(mode == "shape" ? L.T("Avant le motif « ") + Shapes.Get(Cfg.Shape).Name + L.T(" »") : L.T("Avant le rangement"), v);
                    if (!v.IconsVisible) { v.ToggleIcons(); IconsVisible = true; }
                    bool hide = Cfg.HideNames || mode == "shape" && Cfg.ShapeHideNames;
                    Cfg.NamesHiddenNow = hide;
                    uint mask = DesktopView.AUTOARRANGE | DesktopView.SNAP | DesktopView.HIDENAMES;
                    v.SetFlags(mask, hide ? DesktopView.HIDENAMES : 0);
                    int size = mode == "shape" ? Cfg.ShapeIconSize : Cfg.TidyIconSize;
                    if (size > 0 && size != v.IconSize) { v.IconSize = size; await Task.Delay(250); }
                    Scan(v);
                    if ((mode == "shape" ? Cfg.ShapeSort : Cfg.SortBy) == "color") ReadColors(v);
                    var res = Compute(mode);
                    await Animate(v, res.Pos, animate);
                    Cfg.Zones = res.Zones; Cfg.LastMode = mode; Cfg.Save();
                    Scan(v);
                    return res;
                }
            }
            finally { Busy = false; }
        }

        static async Task Animate(DesktopView v, Dictionary<string, POINT> target, bool animate)
        {
            var ids = target.Keys.Where(v.Has).ToList();
            var from = ids.Select(v.GetPos).ToList(); var to = ids.Select(i => target[i]).ToList();
            if (animate)
            {
                var sw = Stopwatch.StartNew(); const double ms = 450;
                while (sw.ElapsedMilliseconds < ms)
                {
                    double t = sw.ElapsedMilliseconds / ms, e = 1 - Math.Pow(1 - t, 3);
                    v.Move(ids, from.Select((p, i) => new POINT((int)(p.X + (to[i].X - p.X) * e), (int)(p.Y + (to[i].Y - p.Y) * e))).ToList());
                    await Task.Delay(12);
                }
            }
            v.Move(ids, to);
        }

        public Snapshot Take(string name) { using (var v = new DesktopView()) { Scan(v); return Take(name, v); } }

        Snapshot Take(string name, DesktopView v)
        {
            var b = CurrentScreen.Bounds;
            var s = new Snapshot { Name = name, Date = DateTime.Now, IconSize = v.IconSize, Flags = v.Flags, Zones = Cfg.Zones.ToList(), Screen = new[] { b.X - Origin.X, b.Y - Origin.Y, b.Width, b.Height } };
            foreach (var p in v.AllPositions()) s.Icons[p.Key] = new[] { p.Value.X, p.Value.Y };
            return s;
        }

        void PushHistory(string name, DesktopView v)
        {
            Cfg.History.Insert(0, Take(name, v));
            if (Cfg.History.Count > 15) Cfg.History.RemoveRange(15, Cfg.History.Count - 15);
        }

        public async Task<int> Restore(Snapshot s, bool animate, bool keepHistory)
        {
            if (Busy) return -1;
            Busy = true;
            try
            {
                using (var v = new DesktopView())
                {
                    if (keepHistory) PushHistory(L.T("Avant « ") + s.Name + L.T(" »"), v);
                    if (!v.IconsVisible) v.ToggleIcons();
                    uint mask = DesktopView.AUTOARRANGE | DesktopView.SNAP | DesktopView.HIDENAMES;
                    v.SetFlags(mask, s.Flags & DesktopView.HIDENAMES);
                    if (s.IconSize > 0 && s.IconSize != v.IconSize) { v.IconSize = s.IconSize; await Task.Delay(250); }
                    var target = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in s.Icons) target[p.Key] = new POINT(p.Value[0], p.Value[1]);
                    await Animate(v, target, animate);
                    uint end = s.Flags & mask; if (Cfg.HideNames) end |= DesktopView.HIDENAMES;
                    v.SetFlags(mask, end); Cfg.NamesHiddenNow = (end & DesktopView.HIDENAMES) != 0;
                    Cfg.Zones = s.Zones.ToList(); Cfg.Save();
                    Scan(v);
                    return s.Icons.Keys.Count(v.Has);
                }
            }
            finally { Busy = false; }
        }

        public async Task<bool> Undo(bool animate)
        {
            if (Busy || Cfg.History.Count == 0) return false;
            var s = Cfg.History[0];
            await Restore(s, animate, false);
            Cfg.History.Remove(s); Cfg.Save();
            return true;
        }

        // ----- Noms des icônes -----

        /// <summary>Affiche ou masque les noms tout de suite, sans déplacer les icônes.</summary>
        public void SetNames(bool hide)
        {
            Cfg.HideNames = hide; Cfg.NamesHiddenNow = hide;
            using (var v = new DesktopView())
            {
                var pos = v.AllPositions(); uint f = v.Flags;
                // La grille de Windows change de taille avec les noms : sans cela, les icônes sauteraient
                if ((f & DesktopView.AUTOARRANGE) == 0) v.SetFlags(DesktopView.SNAP | DesktopView.HIDENAMES, hide ? DesktopView.HIDENAMES : 0);
                else v.SetFlags(DesktopView.HIDENAMES, hide ? DesktopView.HIDENAMES : 0);
                if ((f & DesktopView.AUTOARRANGE) == 0) v.Move(pos.Keys.ToList(), pos.Values.ToList());
                Scan(v);
            }
        }

        static readonly string[] Desktops = { UserDesktop, PublicDesktop };
        bool Wanted(string path, bool loose) { return Cfg.BlankNames && (BlankNames.IsShortcut(path) || loose && Cfg.BlankAll); }
        bool IsRecorded(string path) { return Cfg.BlankFiles.Any(r => r.To.Equals(path, StringComparison.OrdinalIgnoreCase)); }

        /// <summary>
        /// Met les noms du bureau en accord avec les réglages. Renvoie le nombre d'éléments qui n'ont pas pu être changés.
        /// interactive = faux : ne touche qu'aux raccourcis et ne demande jamais d'autorisation.
        /// </summary>
        public async Task<int> SyncNames(bool interactive)
        {
            if (Busy) return 0;
            Busy = true;
            try
            {
                Snapshot before;
                using (var v = new DesktopView()) { Scan(v); before = Take("noms", v); if (interactive) BlankNames.System(v, Cfg.BlankNames, Cfg.SystemNames); }
                // Élément rangé dans un dossier entre-temps : s'il revient, ce sera sous son vrai nom
                foreach (var r in Cfg.BlankFiles.Where(r => !BlankNames.Exists(r.To)))
                    foreach (var m in Cfg.LastMoves.Where(m => m.From.Equals(r.To, StringComparison.OrdinalIgnoreCase))) m.From = r.From;
                Cfg.BlankFiles.RemoveAll(r => !BlankNames.Exists(r.To));

                var plan = new List<MoveRecord>(); var back = new List<MoveRecord>();
                var used = new HashSet<string>(Cfg.BlankFiles.Select(r => Path.GetFileNameWithoutExtension(r.To)));
                foreach (var r in Cfg.BlankFiles.Where(r => interactive && !Wanted(r.From, true)).ToList()) back.Add(r);
                foreach (var f in Desktops.SelectMany(BlankNames.Visible).Where(f => Wanted(f, interactive) && !IsRecorded(f)).ToList())
                {
                    var known = Cfg.BlankFiles.FirstOrDefault(r => r.From.Equals(f, StringComparison.OrdinalIgnoreCase));
                    if (known != null && BlankNames.IsShortcut(f))
                    {
                        // Un programme a recréé son raccourci en se mettant à jour : on remplace l'ancien, comme Windows l'aurait fait
                        try { File.Copy(f, known.To, true); File.Delete(f); } catch (Exception) { }
                        continue;
                    }
                    plan.Add(new MoveRecord { From = f, To = BlankNames.NewName(f, used) });
                }
                if (plan.Count == 0 && back.Count == 0) { Cfg.Save(); return 0; }
                if (plan.Count > 0 && interactive) ArchiveNames();
                Cfg.BlankFiles.AddRange(plan); Cfg.Save();   // l'archive est écrite AVANT de renommer

                var jobs = plan.Select(r => new { Rec = r, From = r.From, To = r.To, Hide = true })
                    .Concat(back.Select(r => new { Rec = r, From = r.To, To = Cleaner.FreeName(r.From), Hide = false })).ToList();
                var denied = jobs.Where(j => false).ToList();
                foreach (var j in jobs)
                    try { BlankNames.Rename(j.From, j.To); }
                    catch (UnauthorizedAccessException) { if (Path.GetDirectoryName(j.From).Equals(PublicDesktop, StringComparison.OrdinalIgnoreCase)) denied.Add(j); }
                    catch (IOException) { } // élément en cours d'utilisation
                if (denied.Count > 0 && interactive)
                {
                    string list = Path.Combine(Config.Dir, "renommages.txt"); File.WriteAllLines(list, denied.Select(j => j.From + "\t" + j.To));
                    await Elevated.Run("names:" + list); File.Delete(list);
                }
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); int failed = 0;
                foreach (var j in jobs)
                {
                    bool ok = BlankNames.Exists(j.To) && !BlankNames.Exists(j.From);
                    if (ok) map[j.From] = j.To; else failed++;
                    if (ok != j.Hide) Cfg.BlankFiles.Remove(j.Rec);
                }
                foreach (var p in map)
                {
                    // Seul le nom du fichier a changé : inutile de relire l'icône
                    DeskIcon ic; if (!cache.TryGetValue(p.Key, out ic)) continue;
                    cache.Remove(p.Key);
                    if (IsRecorded(p.Value) || Path.GetFileName(p.Value) == ic.RealFile) { ic.Id = p.Value; cache[p.Value] = ic; }
                }
                Remap(map); before.Icons = before.Icons.ToDictionary(p => map.ContainsKey(p.Key) ? map[p.Key] : p.Key, p => p.Value);
                Cfg.Save();

                for (int i = 0; i < 25; i++)
                {
                    await Task.Delay(200);
                    using (var v = new DesktopView()) if (map.Values.All(v.Has)) break; // l'Explorateur a vu les nouveaux noms
                }
                using (var v = new DesktopView())
                {
                    if ((before.Flags & DesktopView.AUTOARRANGE) == 0)
                    {
                        var ids = before.Icons.Keys.ToList(); var pts = before.Icons.Values.Select(p => new POINT(p[0], p[1])).ToList();
                        v.SetFlags(DesktopView.SNAP, 0); v.Move(ids, pts); v.SetFlags(DesktopView.SNAP, before.Flags & DesktopView.SNAP);
                    }
                    Scan(v);
                }
                return failed;
            }
            finally { Busy = false; }
        }

        // Les réglages et dispositions désignent les icônes par leur chemin : ils doivent suivre le renommage
        void Remap(Dictionary<string, string> map)
        {
            Func<string, string> f = k => { string n; return map.TryGetValue(k, out n) ? n : k; };
            var o = new Dictionary<string, string>(); foreach (var p in Cfg.Overrides) o[f(p.Key)] = p.Value; Cfg.Overrides = o;
            Cfg.Locked = Cfg.Locked.Select(f).Distinct().ToList();
            foreach (var s in Cfg.Saved.Concat(Cfg.History)) { var d = new Dictionary<string, int[]>(); foreach (var p in s.Icons) d[f(p.Key)] = p.Value; s.Icons = d; }
        }

        /// <summary>Traite les raccourcis arrivés depuis l'activation.</summary>
        public async Task UpdateBlank()
        {
            if (Cfg.BlankNames && Desktops.SelectMany(BlankNames.Visible).Any(f => BlankNames.IsShortcut(f) && !IsRecorded(f))) await SyncNames(false);
        }

        /// <summary>Redonne son vrai nom à un élément avant de le mettre à la Corbeille.</summary>
        public string RealName(string id)
        {
            var r = Cfg.BlankFiles.FirstOrDefault(x => x.To.Equals(id, StringComparison.OrdinalIgnoreCase)); if (r == null) return id;
            try { string to = Cleaner.FreeName(r.From); BlankNames.Rename(id, to); Cfg.BlankFiles.Remove(r); Cfg.Save(); return to; } catch (Exception) { return id; }
        }

        // Copie lisible des noms et des fichiers d'origine, par sécurité
        void ArchiveNames()
        {
            string dir = Path.Combine(Config.Dir, "Archive des noms", DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")); Directory.CreateDirectory(dir);
            File.WriteAllLines(Path.Combine(dir, "noms.txt"), Icons.OrderBy(i => i.Name).Select(i => i.RealFile.Length > 0 ? Path.Combine(Path.GetDirectoryName(i.Id), i.RealFile) : i.Name), System.Text.Encoding.UTF8);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        /// <summary>Redémarre l'Explorateur puis remet les icônes à leur place.</summary>
        public async Task RestartExplorer()
        {
            var before = Take("redémarrage"); uint pid; GetWindowThreadProcessId(Native.FindWindow("Progman", null), out pid);
            Busy = true;
            try
            {
                using (var p = Process.GetProcessById((int)pid)) { p.Kill(); await Task.Run(() => p.WaitForExit(5000)); }
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(500);
                    if (i == 8 && Native.FindWindow("Progman", null) == IntPtr.Zero) Process.Start("explorer.exe"); // Windows le relance d'habitude tout seul
                    try { using (var v = new DesktopView()) if (v.Ids.Count >= before.Icons.Count) break; } catch (Exception) { }
                }
                await Task.Delay(1000);
            }
            finally { Busy = false; }
            bool? hidden = Cfg.NamesHiddenNow; await Restore(before, false, false); Cfg.NamesHiddenNow = hidden;
        }

        IntPtr watched;
        /// <summary>Windows réaffiche les noms à chaque clic droit sur le bureau : on les remasque. Renvoie vrai si c'était nécessaire.</summary>
        public bool KeepNames()
        {
            if (Busy || Cfg.NamesHiddenNow != true) return false;
            IntPtr style;
            // Simple question à la liste des icônes (très légère) ; échoue si l'Explorateur a redémarré
            if (watched != IntPtr.Zero && Native.SendMessageTimeout(watched, 0x1037, IntPtr.Zero, IntPtr.Zero, 2, 200, out style) != IntPtr.Zero
                && (style.ToInt64() & DesktopView.HIDENAMES) != 0) return false;
            using (var v = new DesktopView())
            {
                watched = v.ListView;
                if ((v.Flags & DesktopView.HIDENAMES) != 0) return false;
                v.SetFlags(DesktopView.HIDENAMES, DesktopView.HIDENAMES);
                return true;
            }
        }

        public void ToggleVisible()
        {
            using (var v = new DesktopView()) { v.ToggleIcons(); IconsVisible = v.IconsVisible; }
        }
    }

    // ================= NETTOYAGE =================

    public class CleanItem { public DeskIcon Icon; public string Reason; public bool Suggested; }

    public static class Cleaner
    {
        static bool TargetMissing(DeskIcon i)
        {
            if (!i.IsLink || i.Target.Length < 3 || i.Target[1] != ':') return false; // réseau et raccourcis spéciaux : dans le doute, on ne dit rien
            try
            {
                var d = new DriveInfo(i.Target.Substring(0, 1));
                if (d.DriveType != DriveType.Fixed || !d.IsReady) return false;        // clé USB débranchée ≠ raccourci cassé
                if (File.Exists(i.Target) || Directory.Exists(i.Target)) return false;
                string alt = i.Target.Replace(@"\Program Files (x86)\", @"\Program Files\");
                return !File.Exists(alt) && !Directory.Exists(alt) && !Unreadable(i.Target);
            }
            catch (Exception) { return false; }
        }

        // Un dossier protégé (WindowsApps par ex.) donne « introuvable » alors que le programme existe
        static bool Unreadable(string path)
        {
            string p = Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(p))
            {
                if (Directory.Exists(p))
                {
                    try { Directory.GetFileSystemEntries(p); return false; } catch (Exception) { return true; }
                }
                p = Path.GetDirectoryName(p);
            }
            return false;
        }

        public static List<CleanItem> Broken(List<DeskIcon> icons)
        {
            return icons.Where(TargetMissing).Select(i => new CleanItem { Icon = i, Suggested = true, Reason = L.T("Programme ou fichier introuvable : ") + i.Target }).ToList();
        }

        public static List<CleanItem> Duplicates(List<DeskIcon> icons)
        {
            var res = new List<CleanItem>();
            foreach (var g in icons.Where(i => (i.IsLink || i.IsUrl) && i.Target.Length > 0).GroupBy(i => (i.Target + "|" + i.Args).ToLowerInvariant()).Where(g => g.Count() > 1))
            {
                // On garde de préférence celui commun à tous les utilisateurs (sa suppression demande des droits d'administrateur)
                var keep = g.OrderByDescending(i => i.IsPublic).ThenBy(i => i.Name.Length).First();
                foreach (var i in g.Where(i => i != keep)) res.Add(new CleanItem { Icon = i, Suggested = true, Reason = L.T("Ouvre la même chose que « ") + keep.Name + L.T(" »") });
            }
            return res;
        }

        public static List<CleanItem> Old(List<DeskIcon> icons)
        {
            return icons.Where(i => i.IsLooseFile && (DateTime.Now - i.Date).TotalDays > 180 || i.IsLooseFile && i.Size > 200L << 20)
                .OrderByDescending(i => i.Size)
                .Select(i => new CleanItem { Icon = i, Reason = SizeText(i.Size) + L.T(", modifié le ") + i.Date.ToString(L.T("d MMMM yyyy")) }).ToList();
        }

        public static string SizeText(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + L.T(" Go");
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + L.T(" Mo");
            return Math.Max(1, b >> 10) + L.T(" Ko");
        }

        /// <summary>Envoie à la Corbeille ; Windows prévient si un fichier est trop gros pour y aller.</summary>
        public static int Recycle(IEnumerable<string> paths, IntPtr owner)
        {
            int ok = 0;
            foreach (var p in paths)
            {
                var op = new SHFILEOPSTRUCT { hwnd = owner, func = 3, from = p + "\0", flags = 0x40 | 0x10 | 0x4000 }; // ALLOWUNDO, NOCONFIRMATION, WANTNUKEWARNING
                if (Native.SHFileOperation(ref op) == 0 && !op.aborted && !File.Exists(p) && !Directory.Exists(p)) ok++;
            }
            return ok;
        }

        // ----- Ranger les fichiers dans des dossiers -----

        static readonly string[] Movable = { "documents", "images", "videos", "music", "archives" };

        public static List<KeyValuePair<DeskIcon, string>> Plan(List<DeskIcon> icons, string mode, string desktop)
        {
            var res = new List<KeyValuePair<DeskIcon, string>>();
            foreach (var i in icons.Where(x => x.IsLooseFile && !x.Locked && !x.IsPublic && Movable.Contains(x.Category)))
            {
                string dir = Path.Combine(desktop, L.T("Mes fichiers"), Categories.Get(i.Category).Name);
                if (mode == "libraries")
                    dir = Environment.GetFolderPath(i.Category == "images" ? Environment.SpecialFolder.MyPictures : i.Category == "videos" ? Environment.SpecialFolder.MyVideos
                        : i.Category == "music" ? Environment.SpecialFolder.MyMusic : Environment.SpecialFolder.MyDocuments);
                if (dir.Length > 0) res.Add(new KeyValuePair<DeskIcon, string>(i, dir));
            }
            return res;
        }

        public static string FreeName(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path), n = Path.GetFileNameWithoutExtension(path), e = Path.GetExtension(path);
            for (int k = 2; ; k++) { string p = Path.Combine(dir, n + " (" + k + ")" + e); if (!File.Exists(p) && !Directory.Exists(p)) return p; }
        }

        public static List<MoveRecord> Execute(IEnumerable<KeyValuePair<DeskIcon, string>> plan, List<string> errors)
        {
            var done = new List<MoveRecord>();
            foreach (var p in plan)
                try
                {
                    Directory.CreateDirectory(p.Value);
                    string to = FreeName(Path.Combine(p.Value, p.Key.RealFile.Length > 0 ? p.Key.RealFile : Path.GetFileName(p.Key.Id)));
                    File.Move(p.Key.Id, to);
                    done.Add(new MoveRecord { From = p.Key.Id, To = to });
                }
                catch (Exception e) { errors.Add(p.Key.Name + " : " + e.Message); }
            return done;
        }

        /// <summary>Remet les fichiers à leur place. Renvoie ceux qui n'ont pas pu être remis.</summary>
        public static List<MoveRecord> UndoMoves(List<MoveRecord> moves)
        {
            var left = new List<MoveRecord>();
            foreach (var m in moves)
                try
                {
                    if (!File.Exists(m.To)) continue;
                    File.Move(m.To, FreeName(m.From));
                    string d = Path.GetDirectoryName(m.To);
                    for (int k = 0; k < 2 && (d.Contains(@"\Mes fichiers") || d.Contains(@"\My files")); k++, d = Path.GetDirectoryName(d))
                        if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                }
                catch (Exception) { left.Add(m); }
            return left;
        }
    }

    static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Command { get { return "\"" + System.Reflection.Assembly.GetEntryAssembly().Location + "\" --tray"; } }
        public static void Set(bool on, string exe)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
                if (on) k.SetValue("BureauNet", "\"" + exe + "\" --tray"); else k.DeleteValue("BureauNet", false);
        }
        public static bool Enabled
        {
            get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue("BureauNet") != null; }
            set
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
                    if (value) k.SetValue("BureauNet", Command); else k.DeleteValue("BureauNet", false);
            }
        }
        /// <summary>Si l'application a été déplacée, corrige le chemin enregistré.</summary>
        public static void Repair() { if (Enabled) Enabled = true; }
    }
}
