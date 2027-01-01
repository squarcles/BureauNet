using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BureauNet
{
    /// <summary>Installation pour l'utilisateur actuel : aucun droit d'administrateur nécessaire.</summary>
    public static class Installer
    {
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BureauNet");
        public static string Exe { get { return Path.Combine(Dir, "BureauNet.exe"); } }
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BureauNet", Link = "Bureau Net.lnk";
        static string MenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Link); } }
        static string DeskLink { get { return Path.Combine(Engine.UserDesktop, Link); } }

        /// <summary>Demande à l'application ouverte de se fermer proprement.</summary>
        public static void CloseRunning()
        {
            EventWaitHandle q; if (EventWaitHandle.TryOpenExisting(@"Local\BureauNet.Quit", out q)) using (q) q.Set();
            for (int i = 0; i < 50; i++) { Mutex m; if (!Mutex.TryOpenExisting(@"Local\BureauNet.Instance", out m)) return; m.Dispose(); Thread.Sleep(100); }
        }

        static void Shortcut(string path)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
            object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { path });
            l.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, l, new object[] { Exe });
            l.GetType().InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, l, new object[] { Dir });
            l.GetType().InvokeMember("Description", BindingFlags.SetProperty, null, l, new object[] { L.T("Range les icônes du bureau") });
            l.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
        }

        public static void Install(byte[] exe, bool desktop)
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(Exe))
            {
                string old = Exe + ".ancien"; if (File.Exists(old)) try { File.Delete(old); } catch (Exception) { old = Exe + "." + DateTime.Now.Ticks + ".ancien"; }
                File.Move(Exe, old);
                try { File.WriteAllBytes(Exe, exe); } catch (Exception) { if (File.Exists(Exe)) File.Delete(Exe); File.Move(old, Exe); throw; }
                try { File.Delete(old); } catch (Exception) { }
            }
            else File.WriteAllBytes(Exe, exe);
            Shortcut(MenuLink); if (desktop) Shortcut(DeskLink);
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("DisplayName", "Bureau Net"); k.SetValue("DisplayVersion", Updater.Current.ToString()); k.SetValue("DisplayIcon", Exe); k.SetValue("Publisher", "squarcles");
                k.SetValue("InstallLocation", Dir); k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall"); k.SetValue("URLInfoAbout", "https://github.com/" + Updater.Repo);
                k.SetValue("EstimatedSize", exe.Length / 1024, RegistryValueKind.DWord); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
        }

        public static void RecordVersion()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key, true))
                if (k != null && string.Equals(Assembly.GetEntryAssembly().Location, Exe, StringComparison.OrdinalIgnoreCase)) k.SetValue("DisplayVersion", Updater.Current.ToString());
        }

        public static void Uninstall(bool silent)
        {
            if (!silent && MessageBox.Show(L.T("Désinstaller Bureau Net ?\n\nVos icônes restent sur le bureau, avec leurs vrais noms."), "Bureau Net", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            CloseRunning();
            var c = Config.Load();
            if (c.BlankNames || c.BlankFiles.Count > 0)
            {
                c.BlankNames = false; int failed = 1; Exception error = null;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var f = new DispatcherFrame();
                new Engine(c).SyncNames(true).ContinueWith(t => { if (t.IsFaulted) error = t.Exception; else failed = t.Result; f.Continue = false; });
                Dispatcher.PushFrame(f);
                if (failed > 0)
                {
                    if (!silent) MessageBox.Show(L.T("Certains raccourcis n'ont pas retrouvé leur vrai nom. Bureau Net reste installé pour ne pas perdre ces noms.\n\nFermez les programmes qui les utilisent, puis réessayez.") + (error == null ? "" : "\n\n" + error.InnerException.Message), "Bureau Net", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            if (!silent && Arrow.Hidden && MessageBox.Show(L.T("Remettre aussi la petite flèche des raccourcis ?\n\nWindows demandera une autorisation. La flèche reviendra au prochain démarrage."), "Bureau Net", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Elevated.Run("arrow-show").Wait();
            Startup.Enabled = false;
            foreach (var l in new[] { MenuLink, DeskLink }) if (File.Exists(l)) File.Delete(l);
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            // Un programme ouvert ne peut pas se supprimer lui-même : on le déplace d'abord dans le dossier temporaire
            if (File.Exists(Exe)) File.Move(Exe, Path.Combine(Path.GetTempPath(), "BureauNet-" + Guid.NewGuid().ToString("N") + ".tmp"));
            foreach (var f in Directory.Exists(Dir) ? Directory.GetFiles(Dir, "BureauNet.exe*") : new string[0]) try { File.Delete(f); } catch (Exception) { }
            if (Directory.Exists(Dir) && !Directory.EnumerateFileSystemEntries(Dir).Any()) Directory.Delete(Dir);
            if (!silent) MessageBox.Show(L.T("Bureau Net est désinstallé."), "Bureau Net", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
