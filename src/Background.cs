using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BureauNet
{
    /// <summary>
    /// Lien avec BureauNetTray.exe (dossier tray), le petit programme C++ qui reste à côté de l'horloge.
    /// Il est embarqué dans l'application et reçoit ses réglages par un fichier ini.
    /// </summary>
    public static class Background
    {
        // Ces valeurs doivent rester identiques dans tray/tray.cpp
        public const int Message = 0x8001;
        public const string AppWindow = "BureauNetApp", AppMutex = @"Local\BureauNet.App";
        const string HostWindow = "BureauNetTray", HostMutex = @"Local\BureauNet.Instance", OldQuit = @"Local\BureauNet.Quit";
        const int Reload = 1, HintMsg = 2, QuitHost = 3;
        public static readonly string[] Commands = { "", "show", "tidy", "icons", "undo", "names", "changed", "screen", "auto", "update", "exit", "boot" };

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        public static string Exe { get { return Path.Combine(Installer.Dir, "BureauNetTray.exe"); } }
        static string IniPath { get { return Path.Combine(Config.Dir, "arriere-plan.ini"); } }
        static bool active; static string written;

        static IntPtr Send(IntPtr h, int cmd, int arg)
        {
            IntPtr r; if (h == IntPtr.Zero || Native.SendMessageTimeout(h, Message, (IntPtr)cmd, (IntPtr)arg, 2, 5000, out r) == IntPtr.Zero) return IntPtr.Zero;
            return r;
        }
        static IntPtr Host { get { return Native.FindWindow(HostWindow, null); } }
        static IntPtr App { get { return Native.FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, AppWindow); } }

        /// <summary>Transmet une action à l'application déjà ouverte. Faux s'il n'y en a pas, ou si elle est en train de se fermer.</summary>
        public static bool Forward(string command)
        {
            AllowSetForegroundWindow(-1);
            return Send(App, Array.IndexOf(Commands, command), 0) == (IntPtr)1;
        }

        static bool Taken(string mutex) { Mutex m; if (!Mutex.TryOpenExisting(mutex, out m)) return false; m.Dispose(); return true; }
        static bool WaitFree(string mutex, int ms) { for (int i = 0; i < ms; i += 50) { if (!Taken(mutex)) return true; Thread.Sleep(50); } return !Taken(mutex); }

        /// <summary>Ferme le programme d'arrière-plan, ou une version 1.2 et antérieure de Bureau Net.</summary>
        static void StopHost()
        {
            Send(Host, QuitHost, 0);
            EventWaitHandle q; if (EventWaitHandle.TryOpenExisting(OldQuit, out q)) using (q) q.Set();
            WaitFree(HostMutex, 5000);
        }

        /// <summary>Ferme tout Bureau Net (installation, désinstallation).</summary>
        public static void StopAll() { Forward("exit"); StopHost(); WaitFree(AppMutex, 5000); }
        public static void Stop() { active = false; StopHost(); }

        static byte[] Embedded()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BureauNetTray.exe")) { var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
        }

        /// <summary>Démarre l'arrière-plan s'il ne tourne pas, et le remplace s'il vient d'une autre version.</summary>
        public static void Start(Config c)
        {
            active = true; Write(c);
            var data = Embedded(); bool same = File.Exists(Exe) && File.ReadAllBytes(Exe).SequenceEqual(data);
            if (Host == IntPtr.Zero || !same)
            {
                StopHost();
                if (!same)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Exe));
                    for (int i = 0; ; i++) try { File.WriteAllBytes(Exe, data); break; } catch (IOException) { if (i == 20) throw; Thread.Sleep(100); } // l'ancien finit de se fermer
                }
                Process.Start(new ProcessStartInfo(Exe, "\"" + Config.Dir + "\"") { UseShellExecute = false }).Dispose();
                for (int i = 0; i < 200 && Host == IntPtr.Zero; i++) Thread.Sleep(25);
                if (Host == IntPtr.Zero) throw new InvalidOperationException(L.T("L'icône à côté de l'horloge n'a pas pu démarrer."));
            }
            Sync();
        }

        /// <summary>Fait relire les réglages. Faux si un raccourci clavier est déjà pris.</summary>
        public static bool Sync() { return ((int)Send(Host, Reload, Process.GetCurrentProcess().Id) & 2) == 0; }
        public static void Hint() { Send(Host, HintMsg, 0); }

        /// <summary>Appelé à chaque enregistrement des réglages.</summary>
        public static void Update(Config c) { if (active && Write(c)) Sync(); }

        static string Line(string s) { return s.Replace('\r', ' ').Replace('\n', ' '); }

        static bool Write(Config c)
        {
            var b = new StringBuilder("[tray]\r\n");
            Action<string, object> add = (k, v) => b.Append(k).Append('=').Append(Line(Convert.ToString(v, CultureInfo.InvariantCulture))).Append("\r\n");
            Action<string, bool> flag = (k, v) => add(k, v ? 1 : 0);
            add("exe", Assembly.GetEntryAssembly().Location);
            flag("hidden", c.NamesHiddenNow == true); flag("hotkeys", c.Hotkeys); flag("autonew", c.AutoNew); flag("blank", c.BlankNames); flag("autoscreen", c.AutoScreen); flag("update", c.AutoUpdate);
            add("minutes", c.AutoMinutes); add("lastauto", (long)(c.LastAuto.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
            add("open", L.T("Ouvrir Bureau Net")); add("tidy", L.T("Ranger maintenant")); add("undo", L.T("Annuler la dernière action")); add("icons", L.T("Masquer ou afficher les icônes"));
            add("names", L.T("Masquer ou afficher les noms")); add("quit", L.T("Quitter")); add("hinttitle", L.T("Bureau Net reste ouvert")); add("hinttext", L.T("L'application est à côté de l'horloge. Clic droit sur l'icône pour quitter."));
            add("zones", c.Zones.Count);
            for (int i = 0; i < c.Zones.Count; i++) { var z = c.Zones[i]; add("zone" + i, string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5}", (int)z.X, (int)z.Y, (int)z.W, (int)z.H, z.Color.TrimStart('#'), L.T(z.Title))); }
            string s = b.ToString(); if (s == written && File.Exists(IniPath)) return false;
            Directory.CreateDirectory(Config.Dir); File.WriteAllText(IniPath, s, Encoding.Unicode); written = s; return true;
        }

        public static void Remove()
        {
            for (int i = 0; i < 20; i++) try { File.Delete(Exe); break; } catch (Exception) { Thread.Sleep(100); } // il vient de se fermer
            try { File.Delete(IniPath); } catch (Exception) { }
        }
    }
}
