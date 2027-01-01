using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("Bureau Net")]
[assembly: AssemblyProduct("Bureau Net")]
[assembly: AssemblyDescription("Range les icônes du bureau")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace BureauNet
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--admin") { Environment.Exit(Elevated.Execute(args[1])); return; }
            L.Init("system"); var config = Config.Load(); L.Init(config.Language);
            if (args.Contains("--uninstall")) { new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Installer.Uninstall(args.Contains("--silent")); return; }
            int after = Array.IndexOf(args, "--after"), pid;
            if (after >= 0 && after + 1 < args.Length && int.TryParse(args[after + 1], out pid))
                try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) p.WaitForExit(15000); } catch (ArgumentException) { } // mise à jour : l'ancienne version se ferme
            int action = Array.IndexOf(args, "--do");
            string command = action >= 0 && action + 1 < args.Length && Background.Commands.Contains(args[action + 1]) ? args[action + 1] : !args.Contains("--tray") ? "show" : after >= 0 ? "boot-update" : "boot";
            using (var mutex = new Mutex(false, Background.AppMutex))
            {
                bool mine = false;
                for (int i = 0; i < 200 && !mine; i++)
                {
                    if (Background.Forward(command)) return; // déjà ouvert : l'application existante s'en charge
                    try { mine = mutex.WaitOne(100); } catch (AbandonedMutexException) { mine = true; }
                }
                if (!mine) return;
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                try { new MainUi(Config.Load()).Start(command); app.Run(); }
                catch (Exception e)
                {
                    MessageBox.Show(L.T("Bureau Net n'a pas pu démarrer.\n\n") + e.Message, "Bureau Net", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                mutex.ReleaseMutex();
            }
        }
    }
}
