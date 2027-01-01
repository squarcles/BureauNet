using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("Bureau Net")]
[assembly: AssemblyProduct("Bureau Net")]
[assembly: AssemblyDescription("Range les icônes du bureau")]
[assembly: AssemblyVersion("1.2.2.0")]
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
            bool first;
            using (var mutex = new Mutex(true, @"Local\BureauNet.Instance", out first))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BureauNet.Quit"))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BureauNet.Show"))
            {
                if (!first) { show.Set(); return; } // déjà ouvert : on affiche la fenêtre existante
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                try
                {
                    var ui = new MainUi(after >= 0 ? Config.Load() : config);
                    ThreadPool.RegisterWaitForSingleObject(show, (s, t) => app.Dispatcher.BeginInvoke(new Action(ui.ShowWindow)), null, -1, false);
                    quit.Reset(); ThreadPool.RegisterWaitForSingleObject(quit, (s, t) => app.Dispatcher.BeginInvoke(new Action(ui.Quit)), null, -1, true);
                    ui.Start(args.Contains("--tray"), after >= 0);
                    app.Run();
                }
                catch (Exception e)
                {
                    MessageBox.Show(L.T("Bureau Net n'a pas pu démarrer.\n\n") + e.Message, "Bureau Net", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
