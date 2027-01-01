using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace BureauNet
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
        public POINT(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    // ----- Interfaces COM de l'Explorateur (l'ordre des méthodes est imposé par Windows) -----

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    class ShellWindowsClass { }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        int Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass);
        int RegisterPending(int threadId, ref object loc, ref object root, int swClass);
        void Revoke(int cookie);
        void OnNavigate(int cookie, ref object loc);
        void OnActivated(int cookie, bool active);
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW(ref object loc, ref object root, int swClass, out int hwnd, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleServiceProvider
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryService(ref Guid service, ref Guid riid);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void GetWindow(out IntPtr hwnd);
        void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        [return: MarshalAs(UnmanagedType.IUnknown)] object QueryActiveShellView();
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellView { void GetWindow(out IntPtr hwnd); }

    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView2
    {
        void GetCurrentViewMode(out uint mode);
        void SetCurrentViewMode(uint mode);
        void GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        void Item(int index, out IntPtr pidl);
        void ItemCount(uint flags, out int count);
        void Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        void GetSelectionMarkedItem(out int i);
        void GetFocusedItem(out int i);
        void GetItemPosition(IntPtr pidl, out POINT pt);
        void GetSpacing(out POINT pt);
        void GetDefaultSpacing(out POINT pt);
        [PreserveSig] int GetAutoArrange();
        void SelectItem(int i, uint flags);
        void SelectAndPositionItems(uint count,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] POINT[] pts, uint flags);
        void _SetGroupBy(); void _GetGroupBy(); void _SetViewProperty(); void _GetViewProperty();
        void _SetTile(); void _SetExtTile(); void _SetText();
        void SetCurrentFolderFlags(uint mask, uint flags);
        void GetCurrentFolderFlags(out uint flags);
        void _GetSortColumnCount(); void _SetSortColumns(); void _GetSortColumns(); void _GetItem();
        void _GetVisibleItem(); void _GetSelectedItem(); void _GetSelection(); void _GetSelectionState(); void _InvokeVerb();
        void SetViewModeAndIconSize(int mode, int size);
        void GetViewModeAndIconSize(out int mode, out int size);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLinkClass { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
    }

    [ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistFileLite
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageList
    {
        void _Add(); void _ReplaceIcon(); void _SetOverlay(); void _Replace(); void _AddMasked(); void _Draw(); void _Remove();
        void GetIcon(int i, int flags, out IntPtr hicon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint attrs;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string display;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string type;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint func;
        [MarshalAs(UnmanagedType.LPWStr)] public string from;
        [MarshalAs(UnmanagedType.LPWStr)] public string to;
        public ushort flags; public bool aborted; public IntPtr maps;
        [MarshalAs(UnmanagedType.LPWStr)] public string title;
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        public static extern void SHGetNameFromIDList(IntPtr pidl, uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(IntPtr pidl, uint attrs, ref SHFILEINFO info, int size, uint flags);
        [DllImport("shell32.dll", PreserveSig = false)]
        public static extern void SHGetImageList(int which, ref Guid riid, out IImageList list);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }

    /// <summary>Accès au bureau réel via l'interface officielle de l'Explorateur.</summary>
    public class DesktopView : IDisposable
    {
        public const uint AUTOARRANGE = 0x1, SNAP = 0x4, HIDENAMES = 0x20000;
        IFolderView2 view;
        public IntPtr DefView, ListView;
        readonly Dictionary<string, IntPtr> pidls = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Ids = new List<string>();

        public DesktopView()
        {
            var windows = (IShellWindows)new ShellWindowsClass();
            object loc = 0, root = null; int hwnd;
            object disp = windows.FindWindowSW(ref loc, ref root, 8, out hwnd, 1);
            if (disp == null) throw new InvalidOperationException(L.T("Le bureau Windows n'est pas accessible pour le moment."));
            Guid sid = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IShellBrowser).GUID;
            var browser = (IShellBrowser)((IOleServiceProvider)disp).QueryService(ref sid, ref iid);
            object sv = browser.QueryActiveShellView();
            view = (IFolderView2)sv;
            ((IShellView)sv).GetWindow(out DefView);
            ListView = Native.FindWindowEx(DefView, IntPtr.Zero, "SysListView32", null);
            Reload();
        }

        public void Reload()
        {
            FreePidls();
            int n; view.ItemCount(2, out n); // SVGIO_ALLVIEW
            for (int i = 0; i < n; i++)
            {
                IntPtr p;
                try { view.Item(i, out p); } catch (Exception) { continue; }
                string id;
                try { Native.SHGetNameFromIDList(p, 0x80028000, out id); }
                catch (Exception) { Marshal.FreeCoTaskMem(p); continue; }
                if (pidls.ContainsKey(id)) { Marshal.FreeCoTaskMem(p); continue; }
                pidls[id] = p; Ids.Add(id);
            }
        }

        public IntPtr Pidl(string id) { return pidls[id]; }
        public bool Has(string id) { return pidls.ContainsKey(id); }

        public string DisplayName(string id)
        {
            string s; Native.SHGetNameFromIDList(pidls[id], 0, out s); return s;
        }

        public POINT GetPos(string id) { POINT p; view.GetItemPosition(pidls[id], out p); return p; }

        public Dictionary<string, POINT> AllPositions()
        {
            var d = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in Ids) try { d[id] = GetPos(id); } catch (COMException) { }
            return d;
        }

        public void Move(IList<string> ids, IList<POINT> pts)
        {
            var a = new List<IntPtr>(); var b = new List<POINT>();
            for (int i = 0; i < ids.Count; i++)
                if (pidls.ContainsKey(ids[i])) { a.Add(pidls[ids[i]]); b.Add(pts[i]); }
            if (a.Count > 0) view.SelectAndPositionItems((uint)a.Count, a.ToArray(), b.ToArray(), 0x80); // SVSI_POSITIONITEM
        }

        public uint Flags
        {
            get { uint f; view.GetCurrentFolderFlags(out f); return f; }
        }
        public void SetFlags(uint mask, uint value) { view.SetCurrentFolderFlags(mask, value); }

        public int IconSize
        {
            get { int m, s; view.GetViewModeAndIconSize(out m, out s); return s; }
            set { view.SetViewModeAndIconSize(1, value); }
        }

        public POINT Spacing { get { POINT p; view.GetSpacing(out p); return p; } }

        /// <summary>Coin haut-gauche de la zone des icônes, en pixels écran.</summary>
        public POINT Origin
        {
            get { var p = new POINT(0, 0); Native.ClientToScreen(ListView, ref p); return p; }
        }

        public bool IconsVisible { get { return Native.IsWindowVisible(ListView); } }
        public void ToggleIcons() { Native.SendMessage(DefView, 0x111, (IntPtr)0x7402, IntPtr.Zero); }

        void FreePidls()
        {
            foreach (var p in pidls.Values) Marshal.FreeCoTaskMem(p);
            pidls.Clear(); Ids.Clear();
        }

        public void Dispose() { FreePidls(); view = null; }
    }

    static class LinkReader
    {
        public static void Read(string file, out string target, out string args)
        {
            target = ""; args = "";
            // Juste après un renommage, l'antivirus ou l'Explorateur peut garder le fichier un court instant
            for (int i = 0; i < 6 && !TryRead(file, out target, out args); i++) System.Threading.Thread.Sleep(50);
        }

        static bool TryRead(string file, out string target, out string args)
        {
            target = ""; args = "";
            object o = new ShellLinkClass();
            try
            {
                ((IPersistFileLite)o).Load(file, 0);
                var l = (IShellLinkW)o;
                var sb = new StringBuilder(1024);
                l.GetPath(sb, sb.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                target = Environment.ExpandEnvironmentVariables(sb.ToString());
                sb = new StringBuilder(2048);
                l.GetArguments(sb, sb.Capacity);
                args = sb.ToString();
                return true;
            }
            catch (COMException e) { return (e.ErrorCode & 0xFFFF) != 32 && (e.ErrorCode & 0xFFFF) != 33; } // 32, 33 : fichier occupé, on réessaie
            catch (System.IO.IOException) { return false; }
            catch (Exception) { return true; }
            finally { Marshal.ReleaseComObject(o); }
        }
    }
}
