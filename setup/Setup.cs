using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BureauNet
{
    static class SetupProgram
    {
        static byte[] Payload()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BureauNet.exe")) { var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--silent")) { try { Installer.CloseRunning(); Installer.Install(Payload(), false); return 0; } catch (Exception) { return 1; } }
            L.Init("system");
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Run(Build()); return 0;
        }

        public static Window Build()
        {
            // Mêmes styles que l'application
            string xaml; using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml"))) xaml = r.ReadToEnd();
            var w = (Window)XamlReader.Parse(L.Xaml(xaml).Replace("assembly=BureauNet", "assembly=" + Assembly.GetExecutingAssembly().GetName().Name));
            w.Content = null; w.Title = L.T("Installation de Bureau Net"); w.MinWidth = 0; w.MinHeight = 0; w.Width = 500; w.SizeToContent = SizeToContent.Height; w.ResizeMode = ResizeMode.NoResize;
            using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location)) w.Icon = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            Theme.Apply(w, "system"); w.SourceInitialized += delegate { Theme.Apply(w, "system"); };

            bool update = File.Exists(Installer.Exe);
            var p = new StackPanel { Margin = new Thickness(28, 22, 28, 26) };
            p.Children.Add(new TextBlock { Text = "Bureau Net", Style = (Style)w.FindResource("H1"), Margin = new Thickness(0, 0, 0, 2) });
            p.Children.Add(new TextBlock { Text = "Version " + Updater.Current + L.T(". S'installe pour vous seulement, sans droits d'administrateur."), Style = (Style)w.FindResource("Sub"), FontSize = 13, Margin = new Thickness(0, 0, 0, 20) });
            var desk = new CheckBox { Content = L.T("Ajouter un raccourci sur le bureau"), IsChecked = !update, Margin = new Thickness(0, 0, 0, 12) };
            var run = new CheckBox { Content = L.T("Démarrer avec Windows"), IsChecked = Startup.Enabled, Margin = new Thickness(0, 0, 0, 24) };
            var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed };
            var go = new Button { Content = update ? L.T("Mettre à jour") : L.T("Installer"), Style = (Style)w.FindResource("AccentBtn"), Height = 36, Width = 160, HorizontalAlignment = HorizontalAlignment.Right };
            p.Children.Add(desk); p.Children.Add(run); p.Children.Add(msg); p.Children.Add(go);
            bool done = false;
            go.Click += delegate
            {
                if (done) { Process.Start(Installer.Exe); w.Close(); return; }
                go.IsEnabled = false; go.Content = L.T("Installation…"); w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Background);
                try
                {
                    Installer.CloseRunning(); Installer.Install(Payload(), desk.IsChecked == true); Startup.Set(run.IsChecked == true, Installer.Exe);
                    done = true; desk.Visibility = run.Visibility = Visibility.Collapsed; msg.Text = L.T("Bureau Net est installé. Vous le trouverez dans le menu Démarrer."); go.Content = L.T("Ouvrir Bureau Net");
                }
                catch (Exception e) { msg.Text = L.T("L'installation a échoué : ") + e.Message; go.Content = L.T("Réessayer"); }
                msg.Visibility = Visibility.Visible; go.IsEnabled = true;
            };
            w.Content = p; return w;
        }
    }
}
