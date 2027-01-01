// Arrière-plan de Bureau Net : icône à côté de l'horloge, raccourcis clavier, noms masqués, cadres et minuteries.
// Tout le reste est fait par BureauNet.exe, lancé le temps d'une action ou tant que sa fenêtre est ouverte.
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <exdisp.h>
#include <math.h>
#include <stdio.h>
#include <time.h>
#include <string>
#include <vector>

// Ces valeurs doivent rester identiques dans src/Background.cs
const UINT WM_COMMAND_NET = WM_APP + 1, WM_TRAY = WM_APP + 2, WM_FRAMES = WM_APP + 3;
enum AppCommand { Show = 1, Tidy, Icons, Undo, Names, Changed, Screen, Auto, Update, ExitApp };
enum HostCommand { Reload = 1, Hint, QuitHost };
const wchar_t *const Args[] = { L"", L"show", L"tidy", L"icons", L"undo", L"names", L"changed", L"screen", L"auto", L"update", L"exit" };

enum Timer { KeepNames = 1, DesktopChanged, ScreenChanged, Clock, CheckUpdate, SyncFrames, RetryIcon };
const DWORD HideNames = 0x20000; // FWF_HIDEFILENAMES

struct Zone { int x, y, w, h; COLORREF color; std::wstring title; HWND hwnd; };

static HWND host, list;
static std::wstring ini, zonesText;
static std::vector<Zone> zones;
static POINT zonesOrigin;
static HANDLE app, watch[2];       // app : processus de BureauNet.exe tant qu'il est ouvert
static unsigned long long known;   // empreinte des fichiers du bureau
static bool hidden, autoNew, blank, autoScreen, autoUpdate, framesShown;
static int minutes;
static time_t lastAuto;
static UINT taskbarCreated;

static std::wstring Setting(const wchar_t *key)
{
    wchar_t b[2048]; GetPrivateProfileStringW(L"tray", key, L"", b, 2048, ini.c_str()); return b;
}
static bool On(const wchar_t *key) { return Setting(key) == L"1"; }

// ----- Bureau -----

static IFolderView2 *OpenView()
{
    IShellWindows *windows = nullptr; IDispatch *disp = nullptr; IShellBrowser *browser = nullptr; IShellView *view = nullptr; IFolderView2 *result = nullptr;
    if (SUCCEEDED(CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_ALL, IID_PPV_ARGS(&windows))))
    {
        VARIANT loc, root; VariantInit(&root); loc.vt = VT_I4; loc.lVal = 0; long hwnd;
        if (windows->FindWindowSW(&loc, &root, SWC_DESKTOP, &hwnd, SWFO_NEEDDISPATCH, &disp) == S_OK && disp
            && SUCCEEDED(IUnknown_QueryService(disp, SID_STopLevelBrowser, IID_PPV_ARGS(&browser)))
            && SUCCEEDED(browser->QueryActiveShellView(&view)))
        {
            HWND def = nullptr; view->GetWindow(&def);
            list = FindWindowExW(def, nullptr, L"SysListView32", nullptr);
            view->QueryInterface(IID_PPV_ARGS(&result));
        }
    }
    if (view) view->Release();
    if (browser) browser->Release();
    if (disp) disp->Release();
    if (windows) windows->Release();
    return result;
}

static bool FindList()
{
    if (list && IsWindow(list)) return true;
    list = nullptr;
    if (IFolderView2 *v = OpenView()) v->Release();
    return list != nullptr;
}

// Windows réaffiche les noms à chaque clic droit sur le bureau : on les remasque. Faux si l'Explorateur ne répond pas.
static bool HideAgain()
{
    DWORD_PTR style = 0;
    if (list && SendMessageTimeoutW(list, 0x1037, 0, 0, SMTO_ABORTIFHUNG, 200, &style) && (style & HideNames)) return true; // LVM_GETEXTENDEDLISTVIEWSTYLE
    IFolderView2 *v = OpenView(); if (!v) return false;
    DWORD flags = 0; HRESULT hr = v->GetCurrentFolderFlags(&flags);
    if (SUCCEEDED(hr) && !(flags & HideNames)) hr = v->SetCurrentFolderFlags(HideNames, HideNames);
    v->Release(); return SUCCEEDED(hr);
}

static const KNOWNFOLDERID *const Desktops[] = { &FOLDERID_Desktop, &FOLDERID_PublicDesktop };
static std::wstring Folder(int i)
{
    PWSTR p = nullptr; std::wstring s; if (SUCCEEDED(SHGetKnownFolderPath(*Desktops[i], 0, nullptr, &p))) s = p; CoTaskMemFree(p); return s;
}

static unsigned long long DesktopHash()
{
    unsigned long long sum = 0;
    for (int i = 0; i < 2; i++)
    {
        WIN32_FIND_DATAW f; HANDLE h = FindFirstFileW((Folder(i) + L"\\*").c_str(), &f); if (h == INVALID_HANDLE_VALUE) continue;
        do
        {
            if (f.dwFileAttributes & (FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM)) continue;
            unsigned long long n = 14695981039346656037ull + i; for (wchar_t *c = f.cFileName; *c; c++) n = (n ^ *c) * 1099511628211ull;
            sum += n;
        } while (FindNextFileW(h, &f));
        FindClose(h);
    }
    return sum;
}

// ----- Cadres des groupes : au-dessus du fond d'écran, sous toutes les fenêtres, transparents aux clics -----

static HDC Canvas(int w, int h, DWORD **px, HBITMAP *bmp)
{
    BITMAPINFO b = {}; b.bmiHeader.biSize = sizeof b.bmiHeader; b.bmiHeader.biWidth = w; b.bmiHeader.biHeight = -h; b.bmiHeader.biPlanes = 1; b.bmiHeader.biBitCount = 32;
    HDC dc = CreateCompatibleDC(nullptr); *bmp = CreateDIBSection(dc, &b, DIB_RGB_COLORS, (void **)px, nullptr, 0);
    if (!*bmp) { DeleteDC(dc); return nullptr; }
    SelectObject(dc, *bmp); return dc;
}

static void DrawZone(Zone &z, POINT o)
{
    const int bar = 28; const float radius = 8;
    DWORD *px, *tx; HBITMAP bmp, tbmp; HDC dc = Canvas(z.w, z.h, &px, &bmp); if (!dc) return;
    HDC tdc = Canvas(z.w, bar, &tx, &tbmp);
    if (tdc)
    {
        HFONT f = CreateFontW(-13, 0, 0, 0, FW_SEMIBOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, ANTIALIASED_QUALITY, 0, L"Segoe UI Semibold"); HGDIOBJ old = SelectObject(tdc, f);
        SetTextColor(tdc, RGB(255, 255, 255)); SetBkMode(tdc, TRANSPARENT);
        RECT r = { 10, 0, max(11, z.w - 6), bar }; DrawTextW(tdc, z.title.c_str(), -1, &r, DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX);
        GdiFlush(); SelectObject(tdc, old); DeleteObject(f);
    }
    float cr = GetRValue(z.color), cg = GetGValue(z.color), cb = GetBValue(z.color);
    for (int y = 0; y < z.h; y++)
        for (int x = 0; x < z.w; x++)
        {
            // Distance au bord arrondi : négative à l'intérieur
            float dx = fabsf(x + .5f - z.w / 2.f) - (z.w / 2.f - radius), dy = fabsf(y + .5f - z.h / 2.f) - (z.h / 2.f - radius);
            float d = (dx > 0 && dy > 0 ? sqrtf(dx * dx + dy * dy) : max(dx, dy)) - radius;
            float in = min(1.f, max(0.f, .5f - d)), edge = in * min(1.f, max(0.f, d + 1.5f));
            float a = 0, r = 0, g = 0, b = 0;
            auto over = [&](float k, float R, float G, float B) { r = r * (1 - k) + R * k; g = g * (1 - k) + G * k; b = b * (1 - k) + B * k; a = a * (1 - k) + 255 * k; };
            over(in * 26 / 255, 160, 160, 160); over(edge * 150 / 255, cr, cg, cb);
            if (y < bar) { over(in * 205 / 255, cr, cg, cb); if (tdc) over((tx[y * z.w + x] & 255) / 255.f * in, 255, 255, 255); }
            px[y * z.w + x] = (DWORD)(a + .5f) << 24 | (DWORD)(r + .5f) << 16 | (DWORD)(g + .5f) << 8 | (DWORD)(b + .5f);
        }
    POINT at = { z.x + o.x, z.y + o.y }, zero = {}; SIZE size = { z.w, z.h }; BLENDFUNCTION blend = { AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
    // Propriétaire Progman : le cadre reste visible avec « Afficher le bureau »
    z.hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, L"BureauNetFrame", L"Cadre Bureau Net", WS_POPUP, at.x, at.y, z.w, z.h, FindWindowW(L"Progman", nullptr), nullptr, GetModuleHandleW(nullptr), nullptr);
    UpdateLayeredWindow(z.hwnd, nullptr, &at, &size, dc, &zero, 0, &blend, ULW_ALPHA);
    DeleteDC(dc); DeleteObject(bmp); if (tdc) { DeleteDC(tdc); DeleteObject(tbmp); }
}

static void CloseFrames() { for (auto &z : zones) if (z.hwnd) DestroyWindow(z.hwnd); zones.clear(); zonesText.clear(); framesShown = false; KillTimer(host, SyncFrames); }

static void ShowFrames()
{
    if (zones.empty() || !FindList()) return;
    bool want = IsWindowVisible(list) != 0; if (want == framesShown) return;
    framesShown = want;
    for (auto &z : zones) SetWindowPos(z.hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | (want ? SWP_SHOWWINDOW : SWP_HIDEWINDOW));
}

static void LoadFrames(bool force)
{
    std::wstring all; std::vector<std::wstring> lines; int n = _wtoi(Setting(L"zones").c_str());
    for (int i = 0; i < n && i < 200; i++) { lines.push_back(Setting((L"zone" + std::to_wstring(i)).c_str())); all += lines.back() + L"\n"; }
    POINT o = {}; if (!lines.empty()) { if (!FindList()) return; ClientToScreen(list, &o); }
    if (!force && all == zonesText && o.x == zonesOrigin.x && o.y == zonesOrigin.y) return;
    CloseFrames(); zonesText = all; zonesOrigin = o;
    for (auto &l : lines)
    {
        Zone z = {}; unsigned rgb = 0; int used = 0;
        if (swscanf_s(l.c_str(), L"%d,%d,%d,%d,%x,%n", &z.x, &z.y, &z.w, &z.h, &rgb, &used) < 5 || z.w < 3 || z.h < 3 || z.w > 20000 || z.h > 20000) continue;
        z.color = RGB(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255); z.title = l.substr(used);
        DrawZone(z, o); zones.push_back(z);
    }
    if (!zones.empty()) { ShowFrames(); SetTimer(host, SyncFrames, 1000, nullptr); } // suit « Afficher les éléments du bureau »
}

// ----- Dialogue avec BureauNet.exe -----

static void Launch(AppCommand c)
{
    std::wstring exe = Setting(L"exe"), line = L"\"" + exe + L"\"" + (c == Show ? L"" : std::wstring(L" --do ") + Args[c]);
    STARTUPINFOW si = { sizeof si }; PROCESS_INFORMATION pi;
    if (CreateProcessW(exe.c_str(), &line[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) { AllowSetForegroundWindow(pi.dwProcessId); CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
}

// Confie l'action à l'application si elle est ouverte ; sinon la lance, sauf si l'action ne sert qu'à rafraîchir sa fenêtre
static void Send(AppCommand c, bool start)
{
    if (HWND w = FindWindowExW(HWND_MESSAGE, nullptr, nullptr, L"BureauNetApp"))
    {
        DWORD pid = 0; GetWindowThreadProcessId(w, &pid); AllowSetForegroundWindow(pid); DWORD_PTR r = 0;
        if (!SendMessageTimeoutW(w, WM_COMMAND_NET, c, 0, SMTO_ABORTIFHUNG, 3000, &r) ? IsWindow(w) : r == 1) return;
    }
    if (start) Launch(c);
}

static bool LoadSettings()
{
    hidden = On(L"hidden"); autoNew = On(L"autonew"); blank = On(L"blank"); autoScreen = On(L"autoscreen"); autoUpdate = On(L"update");
    minutes = _wtoi(Setting(L"minutes").c_str()); lastAuto = _wtoi64(Setting(L"lastauto").c_str());
    if (hidden && !app) SetTimer(host, KeepNames, 80, nullptr); else KillTimer(host, KeepNames); // l'application s'en charge quand elle est ouverte
    PostMessageW(host, WM_FRAMES, 0, 0); // plus tard : Windows refuse de parler au bureau pendant la réception d'un message
    bool ok = true; const UINT keys[] = { 'R', 'H', 'Z', 'N' };
    for (int i = 0; i < 4; i++) { UnregisterHotKey(host, i + 1); if (On(L"hotkeys") && !RegisterHotKey(host, i + 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, keys[i])) ok = false; }
    return ok;
}

// ----- Icône -----

static void Balloon(NOTIFYICONDATAW &n, const wchar_t *title, const wchar_t *text)
{
    n.uFlags |= NIF_INFO; n.dwInfoFlags = NIIF_INFO; wcsncpy_s(n.szInfoTitle, title, _TRUNCATE); wcsncpy_s(n.szInfo, text, _TRUNCATE);
}
static NOTIFYICONDATAW IconData() { NOTIFYICONDATAW n = { sizeof n }; n.hWnd = host; n.uID = 1; return n; }

static void AddIcon()
{
    NOTIFYICONDATAW n = IconData(); n.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP; n.uCallbackMessage = WM_TRAY; wcscpy_s(n.szTip, L"Bureau Net");
    n.hIcon = (HICON)LoadImageW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(1), IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), 0);
    Shell_NotifyIconW(NIM_DELETE, &n); bool ok = Shell_NotifyIconW(NIM_ADD, &n); DestroyIcon(n.hIcon);
    n.uVersion = NOTIFYICON_VERSION_4; Shell_NotifyIconW(NIM_SETVERSION, &n);
    if (ok) KillTimer(host, RetryIcon); else SetTimer(host, RetryIcon, 3000, nullptr); // barre des tâches pas encore prête
}

static void ToggleIcons()
{
    if (!FindList()) return;
    SendMessageTimeoutW(GetParent(list), WM_COMMAND, 0x7402, 0, SMTO_ABORTIFHUNG, 3000, nullptr);
    ShowFrames(); Send(Icons, false);
}

static void Act(int c)
{
    if (c == Icons) ToggleIcons();
    else if (c == ExitApp) { Send(ExitApp, false); DestroyWindow(host); }
    else if (c) Send((AppCommand)c, true);
}

static void Menu(int x, int y)
{
    HMENU m = CreatePopupMenu();
    AppendMenuW(m, 0, Show, Setting(L"open").c_str()); AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(m, 0, Tidy, Setting(L"tidy").c_str()); AppendMenuW(m, 0, Undo, Setting(L"undo").c_str());
    AppendMenuW(m, 0, Icons, Setting(L"icons").c_str()); AppendMenuW(m, 0, Names, Setting(L"names").c_str()); AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(m, 0, ExitApp, Setting(L"quit").c_str()); SetMenuDefaultItem(m, Show, FALSE);
    SetForegroundWindow(host); int c = TrackPopupMenu(m, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, x, y, 0, host, nullptr);
    DestroyMenu(m); PostMessageW(host, WM_NULL, 0, 0); Act(c);
}

static void OnTimer(UINT_PTR id)
{
    switch (id)
    {
    case KeepNames: SetTimer(host, KeepNames, HideAgain() ? 80 : 3000, nullptr); break; // plus lent si l'Explorateur redémarre
    case SyncFrames: ShowFrames(); break;
    case RetryIcon: AddIcon(); break;
    case CheckUpdate: SetTimer(host, CheckUpdate, 12 * 3600 * 1000, nullptr); if (autoUpdate) Send(Update, true); break;
    case Clock: if (minutes > 0 && time(nullptr) - lastAuto >= minutes * 60ll) { lastAuto = time(nullptr); Send(Auto, true); } break;
    case ScreenChanged: KillTimer(host, ScreenChanged); LoadFrames(true); Send(Screen, autoScreen); break;
    case DesktopChanged:
    {
        KillTimer(host, DesktopChanged);
        if (app) { Send(Changed, false); break; }
        auto now = DesktopHash(); if (now == known) break;
        known = now; if (autoNew || blank) Send(Changed, true);
        break;
    }
    }
}

static LRESULT CALLBACK Proc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == taskbarCreated && m) { list = nullptr; AddIcon(); CloseFrames(); SetTimer(h, ScreenChanged, 4000, nullptr); return 0; } // l'Explorateur a redémarré
    switch (m)
    {
    case WM_TIMER: OnTimer(w); return 0;
    case WM_FRAMES: LoadFrames(false); return 0;
    case WM_HOTKEY: { const int c[] = { 0, Tidy, Icons, Undo, Names }; if (w >= 1 && w <= 4) Act(c[w]); return 0; }
    case WM_DISPLAYCHANGE: SetTimer(h, ScreenChanged, 4000, nullptr); return 0;
    case WM_TRAY:
        if (LOWORD(l) == NIN_SELECT || LOWORD(l) == NIN_KEYSELECT) Act(Show);
        else if (LOWORD(l) == WM_CONTEXTMENU) Menu((short)LOWORD(w), (short)HIWORD(w));
        return 0;
    case WM_COMMAND_NET:
        if (w == Reload)
        {
            if (l && !app) app = OpenProcess(SYNCHRONIZE, FALSE, (DWORD)l);
            return LoadSettings() ? 1 : 3; // 3 : un raccourci clavier est déjà pris
        }
        if (w == Hint) { NOTIFYICONDATAW n = IconData(); Balloon(n, Setting(L"hinttitle").c_str(), Setting(L"hinttext").c_str()); Shell_NotifyIconW(NIM_MODIFY, &n); }
        if (w == QuitHost) PostMessageW(h, WM_CLOSE, 0, 0);
        return 1;
    case WM_DESTROY: { CloseFrames(); NOTIFYICONDATAW n = IconData(); Shell_NotifyIconW(NIM_DELETE, &n); PostQuitMessage(0); return 0; }
    }
    return DefWindowProcW(h, m, w, l);
}

int WINAPI wWinMain(HINSTANCE inst, HINSTANCE, PWSTR, int)
{
    int argc; PWSTR *argv = CommandLineToArgvW(GetCommandLineW(), &argc); if (!argv || argc < 2) return 2; // lancé par BureauNet.exe uniquement
    ini = std::wstring(argv[1]) + L"\\arriere-plan.ini"; LocalFree(argv);
    HANDLE mutex = CreateMutexW(nullptr, TRUE, L"Local\\BureauNet.Instance"); if (!mutex || GetLastError() == ERROR_ALREADY_EXISTS) return 1;
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    WNDCLASSW f = {}; f.lpfnWndProc = DefWindowProcW; f.hInstance = inst; f.lpszClassName = L"BureauNetFrame"; RegisterClassW(&f);
    WNDCLASSW c = {}; c.lpfnWndProc = Proc; c.hInstance = inst; c.lpszClassName = L"BureauNetTray"; RegisterClassW(&c);
    taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
    host = CreateWindowExW(0, c.lpszClassName, L"Bureau Net", WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, inst, nullptr); if (!host) return 1;
    AddIcon(); LoadSettings(); known = DesktopHash();
    SetTimer(host, Clock, 60000, nullptr); SetTimer(host, CheckUpdate, 60000, nullptr);
    for (int i = 0; i < 2; i++) { watch[i] = FindFirstChangeNotificationW(Folder(i).c_str(), FALSE, FILE_NOTIFY_CHANGE_FILE_NAME | FILE_NOTIFY_CHANGE_DIR_NAME); if (watch[i] == INVALID_HANDLE_VALUE) watch[i] = nullptr; }

    for (;;)
    {
        HANDLE hs[3], *who[3]; DWORD n = 0;
        for (HANDLE *p : { &app, &watch[0], &watch[1] }) if (*p) { hs[n] = *p; who[n++] = p; }
        DWORD r = MsgWaitForMultipleObjects(n, hs, FALSE, INFINITE, QS_ALLINPUT);
        if (r < WAIT_OBJECT_0 + n)
        {
            HANDLE *p = who[r - WAIT_OBJECT_0];
            if (p == &app) { CloseHandle(app); app = nullptr; known = DesktopHash(); LoadSettings(); }
            else { SetTimer(host, DesktopChanged, 2500, nullptr); if (!FindNextChangeNotification(*p)) { FindCloseChangeNotification(*p); *p = nullptr; } }
        }
        else if (r == WAIT_FAILED) Sleep(200);
        MSG m; while (PeekMessageW(&m, nullptr, 0, 0, PM_REMOVE)) { if (m.message == WM_QUIT) { CloseHandle(mutex); return 0; } TranslateMessage(&m); DispatchMessageW(&m); }
    }
}
