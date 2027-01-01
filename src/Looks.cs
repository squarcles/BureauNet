using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace BureauNet
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
        void SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, IntPtr newPidl);
    }

    /// <summary>
    /// Noms invisibles : les raccourcis sont vraiment renommés, avec des caractères qui ne s'affichent pas.
    /// Le vrai nom de chaque élément est archivé (Config.BlankFiles) avant le renommage.
    /// </summary>
    public static class BlankNames
    {
        public const string Blank = "\u200B";
        // Caractères sans dessin que Windows sait distinguer entre eux quand il trie les icônes
        const string Alphabet = "\u200B\u200C\u200A\u2006\u2009\u202F\u2008";

        [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv, out IntPtr last);

        public static bool IsBlank(string s) { return s.All(c => Alphabet.IndexOf(c) >= 0); }
        public static bool Exists(string p) { return File.Exists(p) || Directory.Exists(p); }
        public static bool IsShortcut(string p) { return p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".url", StringComparison.OrdinalIgnoreCase); }

        public static IEnumerable<string> Visible(string dir)
        {
            return new DirectoryInfo(dir).EnumerateFileSystemInfos().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Select(f => f.FullName);
        }

        /// <summary>Un nom invisible encore jamais utilisé, avec la même extension.</summary>
        public static string NewName(string path, HashSet<string> used)
        {
            string dir = Path.GetDirectoryName(path), ext = Directory.Exists(path) ? "" : Path.GetExtension(path);
            for (int n = 0; ; n++)
            {
                string s = ""; int k = n; for (int i = 0; i < 4; i++) { s += Alphabet[k % Alphabet.Length]; k /= Alphabet.Length; }
                if (!used.Add(s)) continue;
                string to = Path.Combine(dir, s + ext); if (!Exists(to)) return to;
            }
        }

        public static void Rename(string from, string to)
        {
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
        }

        /// <summary>Corbeille, Ce PC… : ces éléments n'ont pas de fichier, leur nom se change directement.</summary>
        public static void System(DesktopView v, bool hide, Dictionary<string, string> archive)
        {
            foreach (var id in v.Ids.Where(i => i.StartsWith("::")).ToList())
                try
                {
                    string cur = v.DisplayName(id), to;
                    if (hide) { if (IsBlank(cur)) continue; archive[id] = cur; to = Blank; }
                    else if (!archive.TryGetValue(id, out to)) continue;
                    Guid g = typeof(IShellFolder).GUID; object o; IntPtr last;
                    if (SHBindToParent(v.Pidl(id), ref g, out o, out last) != 0) continue;
                    ((IShellFolder)o).SetNameOf(IntPtr.Zero, last, to, 0, IntPtr.Zero);
                    if (!hide) archive.Remove(id);
                }
                catch (Exception) { if (hide) archive.Remove(id); } // certains éléments refusent d'être renommés
        }
    }

    /// <summary>Petite flèche des raccourcis : réglage de Windows commun à tout l'ordinateur.</summary>
    public static class Arrow
    {
        const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons", Empty = @"%windir%\System32\shell32.dll,-50";
        public static bool Hidden
        {
            get { using (var k = Registry.LocalMachine.OpenSubKey(Key)) return k != null && !string.IsNullOrEmpty(k.GetValue("29") as string); }
        }
        public static void Write(bool hide)
        {
            using (var k = Registry.LocalMachine.CreateSubKey(Key))
                if (hide) k.SetValue("29", Empty, RegistryValueKind.ExpandString); else k.DeleteValue("29", false);
        }
    }

    public static class Elevated
    {
        /// <summary>Relance l'application en administrateur pour une seule action. Faux si l'utilisateur refuse.</summary>
        public static async Task<bool> Run(string action)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(global::System.Reflection.Assembly.GetExecutingAssembly().Location, "--admin \"" + action + "\"") { UseShellExecute = true, Verb = "runas" }))
                {
                    await Task.Run(() => p.WaitForExit(30000));
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch (Win32Exception) { return false; }
        }

        public static int Execute(string action)
        {
            try
            {
                if (action == "arrow-hide") Arrow.Write(true);
                else if (action == "arrow-show") Arrow.Write(false);
                else if (action.StartsWith("names:"))
                {
                    // Uniquement des renommages à l'intérieur du Bureau commun, jamais ailleurs
                    foreach (var l in File.ReadAllLines(action.Substring(6)))
                    {
                        var q = l.Split('\t');
                        if (q.Length == 2 && q.All(x => string.Equals(Path.GetDirectoryName(Path.GetFullPath(x)), Engine.PublicDesktop, StringComparison.OrdinalIgnoreCase)) && !BlankNames.Exists(q[1])) BlankNames.Rename(q[0], q[1]);
                    }
                }
                else return 2;
                return 0;
            }
            catch (Exception) { return 1; }
        }
    }
}
