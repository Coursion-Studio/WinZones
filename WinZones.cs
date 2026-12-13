// WinZones - a lightweight zone-based window manager for Windows 10/11.
// Single file, no dependencies. Build with build.bat (uses the C# compiler that ships with Windows).
//
// Features
//  - Custom layouts (zones in % of the monitor), one active layout per monitor
//  - Hold SHIFT while dragging a window -> zone overlay; drop to snap (hold CTRL too to span zones)
//  - Drop a window on the "AUTO-ARRANGE" pill to smart-arrange every open window
//  - Global hotkeys (configurable in winzones.json)
//  - Smart auto-arrange: classifies windows (code, browser, terminal, chat, ...) and tiles them
//  - Visual layout editor, undo, start-with-Windows, tray icon (double-click = auto-arrange)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle(WinZones.AppInfo.Name)]
[assembly: System.Reflection.AssemblyProduct(WinZones.AppInfo.Name)]
[assembly: System.Reflection.AssemblyDescription(WinZones.AppInfo.Tagline)]
[assembly: System.Reflection.AssemblyCompany(WinZones.AppInfo.Author)]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 " + WinZones.AppInfo.Author + " - MIT License")]
[assembly: System.Reflection.AssemblyVersion(WinZones.AppInfo.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(WinZones.AppInfo.Version + ".0")]
[assembly: System.Reflection.AssemblyInformationalVersion(WinZones.AppInfo.Version)]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("WinZones.Tests")]

namespace WinZones
{
    // =====================================================================================
    //  Native interop
    // =====================================================================================
    internal static class N
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public Rectangle ToRect() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X, Y;
            public POINT(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPLACEMENT
        {
            public int length, flags, showCmd;
            public POINT ptMinPosition, ptMaxPosition;
            public RECT rcNormalPosition;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprc, IntPtr data);
        public delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
        [DllImport("user32.dll")] public static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFOEX mi);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr h, string app, string idList);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);

        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const int WS_THICKFRAME = 0x40000, WS_CAPTION = 0xC00000;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200, SWP_ASYNCWINDOWPOS = 0x4000;
        public const int SW_RESTORE = 9, SW_SHOWNOACTIVATE = 4, SW_SHOWMAXIMIZED = 3, SW_SHOWMINIMIZED = 2;
        public const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_SHOW = 0x8002;
        public const int WS_CHILD = 0x40000000, SW_MINIMIZE = 6, SW_SHOWMINNOACTIVE = 7;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0, WINEVENT_SKIPOWNPROCESS = 0x2;
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;
        public const int WM_HOTKEY = 0x0312;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        public static bool KeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    }

    // =====================================================================================
    //  Monitors
    // =====================================================================================
    internal class Monitor
    {
        public IntPtr Handle;
        public string Device;
        public Rectangle Bounds, Work;
        public bool Primary;

        public double Aspect { get { return Work.Height == 0 ? 1 : (double)Work.Width / Work.Height; } }

        public static List<Monitor> All()
        {
            var list = new List<Monitor>();
            N.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, r, d) =>
            {
                var m = FromHandle(h);
                if (m != null) list.Add(m);
                return true;
            }, IntPtr.Zero);
            return list.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
        }

        public static Monitor FromHandle(IntPtr h)
        {
            var mi = new N.MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFOEX));
            if (!N.GetMonitorInfo(h, ref mi)) return null;
            var m = new Monitor();
            m.Handle = h;
            m.Device = mi.szDevice;
            m.Bounds = mi.rcMonitor.ToRect();
            m.Work = mi.rcWork.ToRect();
            m.Primary = (mi.dwFlags & 1) != 0;
            return m;
        }

        public static Monitor AtPoint(Point p) { return FromHandle(N.MonitorFromPoint(new N.POINT(p.X, p.Y), 2)); }
        public static Monitor OfWindow(IntPtr h) { return FromHandle(N.MonitorFromWindow(h, 2)); }
    }

    // =====================================================================================
    //  Configuration
    // =====================================================================================
    public class Zone
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public Zone() { }
        public Zone(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public Zone Clone() { return new Zone(X, Y, W, H); }
        public bool Contains(double px, double py) { return px >= X && px <= X + W && py >= Y && py <= Y + H; }
    }

    public class Layout
    {
        public string Name { get; set; }
        public List<Zone> Zones { get; set; }
        public Layout() { Zones = new List<Zone>(); }
        public Layout(string name, params Zone[] zones) { Name = name; Zones = zones.ToList(); }
    }

    public class Rule
    {
        public string Category { get; set; }
        public int Weight { get; set; }          // 3 = big (main column), 2 = medium, 1 = small (side stack)
        public List<string> Processes { get; set; }
        public List<string> Classes { get; set; }
        public List<string> TitleContains { get; set; }
        public Rule() { Processes = new List<string>(); Classes = new List<string>(); TitleContains = new List<string>(); }
    }

    public class Config
    {
        public int Gap { get; set; }
        public string DragModifier { get; set; }   // Shift | Ctrl | Alt | None
        public bool Notifications { get; set; }
        public bool IncludeMinimizedInAutoArrange { get; set; }
        public bool CheckForUpdates { get; set; }
        public bool AutoInstallUpdates { get; set; }
        public bool Animate { get; set; }
        public int AnimationMs { get; set; }
        public Dictionary<string, string> Hotkeys { get; set; }
        public Dictionary<string, string> ActiveLayouts { get; set; }
        public List<Layout> Layouts { get; set; }
        public List<Rule> Rules { get; set; }
        public List<string> IgnoreProcesses { get; set; }
        public bool GameMode { get; set; }               // pause while a game / full-screen app is in front
        public bool GameModeAnyFullscreen { get; set; }  // any full-screen app counts, not only GameApps
        public List<string> GameApps { get; set; }       // always pause while these apps are in front
        public List<AppRule> AppRules { get; set; }
        public List<Workspace> Workspaces { get; set; }
        public string Language { get; set; }             // "" = same as Windows, else "de", "pt-BR", ...
        public bool OnboardingDone { get; set; }          // the first-run tour was finished or skipped
        public string LastSeenVersion { get; set; }       // What's New was shown for this version

        public Config()
        {
            Language = "";
            LastSeenVersion = "";
            GameMode = true;
            GameModeAnyFullscreen = true;
            GameApps = new List<string>();
            AppRules = new List<AppRule>();
            Workspaces = new List<Workspace>();
            Gap = 8;
            DragModifier = "Shift";
            Notifications = true;
            IncludeMinimizedInAutoArrange = false;
            Animate = true;
            CheckForUpdates = true;
            AutoInstallUpdates = false;
            AnimationMs = 220;
            ActiveLayouts = new Dictionary<string, string>();
            IgnoreProcesses = new List<string> { "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp", "PowerToys" };

            Hotkeys = new Dictionary<string, string>();
            for (int i = 1; i <= 9; i++) Hotkeys["SnapZone" + i] = "Win+Ctrl+Alt+" + i;
            Hotkeys["NextZone"] = "Win+Ctrl+Alt+Right";
            Hotkeys["PrevZone"] = "Win+Ctrl+Alt+Left";
            Hotkeys["AutoArrange"] = "Win+Alt+A";
            Hotkeys["Undo"] = "Win+Alt+Z";
            Hotkeys["NextLayout"] = "Win+Alt+L";
            Hotkeys["EditLayout"] = "Win+Alt+E";
            Hotkeys["NextMonitor"] = "Win+Ctrl+Alt+M";
            Hotkeys["Fill"] = "Win+Alt+F";
            Hotkeys["Center"] = "Win+Alt+C";
            Hotkeys["TogglePause"] = "Win+Alt+P";
            Hotkeys["ApplyRules"] = "";
            Hotkeys["SaveWorkspace"] = "";

            double t = 100.0 / 3;
            Layouts = new List<Layout>
            {
                new Layout("Ultrawide 25-50-25", new Zone(0,0,25,100), new Zone(25,0,50,100), new Zone(75,0,25,100)),
                new Layout("Ultrawide Focus + Stacks", new Zone(0,0,22,50), new Zone(0,50,22,50), new Zone(22,0,56,100), new Zone(78,0,22,50), new Zone(78,50,22,50)),
                new Layout("Thirds", new Zone(0,0,t,100), new Zone(t,0,t,100), new Zone(2*t,0,t,100)),
                new Layout("Quarters", new Zone(0,0,25,100), new Zone(25,0,25,100), new Zone(50,0,25,100), new Zone(75,0,25,100)),
                new Layout("Halves", new Zone(0,0,50,100), new Zone(50,0,50,100)),
                new Layout("Main + Stack", new Zone(0,0,60,100), new Zone(60,0,40,50), new Zone(60,50,40,50)),
                new Layout("Grid 2x2", new Zone(0,0,50,50), new Zone(50,0,50,50), new Zone(0,50,50,50), new Zone(50,50,50,50)),
            };

            Rules = new List<Rule>
            {
                R("code", 3, "code,code-insiders,cursor,windsurf,zed,devenv,idea64,pycharm64,webstorm64,rider64,clion64,goland64,phpstorm64,rustrover64,datagrip64,studio64,sublime_text,notepad++,nvim-qt,neovide,Unity,godot,eclipse,fleet"),
                R("browser", 3, "chrome,msedge,firefox,brave,opera,vivaldi,arc,zen,librewolf,waterfox,thorium,iexplore"),
                R("document", 3, "winword,excel,powerpnt,onenote,acrobat,acrord32,sumatrapdf,obsidian,notion,logseq,typora,libreoffice,soffice"),
                R("design", 3, "photoshop,illustrator,afterfx,premiere pro,figma,blender,gimp-2.10,gimp,krita,inkscape,resolve,affinity"),
                R("terminal", 2, "windowsterminal,wt,cmd,powershell,pwsh,wezterm-gui,alacritty,mintty,kitty,conemu64,tabby,warp,hyper"),
                R("files", 2, "totalcmd64,totalcmd,files,dopus,onecommander,xyplorer", "CabinetWClass"),
                R("mail", 2, "outlook,olk,thunderbird,hxoutlook,mailspring"),
                R("assistant", 2, "claude,chatgpt,copilot,perplexity"),
                R("games", 1, "steam,steamwebhelper,epicgameslauncher,battle.net,galaxyclient,eadesktop,ubisoftconnect,playnite.desktopapp"),
                R("utility", 1, "1password,bitwarden,keepassxc,nvidia app,nvidia share,obs64,taskmgr,systemsettings,calculatorapp,everything"),
                R("chat", 1, "discord,slack,teams,ms-teams,telegram,whatsapp,signal,zoom,skype,element,mattermost,viber"),
                R("media", 1, "spotify,vlc,mpv,foobar2000,potplayermini64,musicbee,aimp,itunes,tidal,deezer"),
            };
        }

        private static Rule R(string cat, int weight, string procs, string classes = "")
        {
            var r = new Rule();
            r.Category = cat;
            r.Weight = weight;
            r.Processes = procs.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            r.Classes = classes.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            return r;
        }
    }

    internal static class ConfigStore
    {
        private static string path;

        /// Portable mode: a winzones.json (or portable.txt) next to the exe is used if present.
        /// Otherwise the config lives in %APPDATA%\WinZones, so the app also works from Program Files.
        public static string Path
        {
            get
            {
                if (path == null)
                {
                    string dir = AppDomain.CurrentDomain.BaseDirectory;
                    string portable = System.IO.Path.Combine(dir, "winzones.json");
                    if (File.Exists(portable) || File.Exists(System.IO.Path.Combine(dir, "portable.txt")))
                        path = portable;
                    else
                    {
                        string appData = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinZones");
                        Directory.CreateDirectory(appData);
                        path = System.IO.Path.Combine(appData, "winzones.json");
                    }
                }
                return path;
            }
        }

        public static Config Load(out string error) { bool created; return Load(out error, out created); }

        public static Config Load(out string error, out bool created)
        {
            error = null;
            created = false;
            if (!File.Exists(Path))
            {
                var c = new Config();
                Save(c);
                created = true;
                return c;
            }
            try
            {
                var c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(Path));
                if (c == null) throw new Exception("empty file");
                if (c.Layouts == null || c.Layouts.Count == 0) c.Layouts = new Config().Layouts;
                if (c.Hotkeys == null) c.Hotkeys = new Dictionary<string, string>();
                if (c.ActiveLayouts == null) c.ActiveLayouts = new Dictionary<string, string>();
                if (c.Rules == null) c.Rules = new List<Rule>();
                if (c.IgnoreProcesses == null) c.IgnoreProcesses = new List<string>();
                if (c.GameApps == null) c.GameApps = new List<string>();
                if (c.AppRules == null) c.AppRules = new List<AppRule>();
                if (c.Workspaces == null) c.Workspaces = new List<Workspace>();
                c.AppRules.RemoveAll(r => r == null);
                c.Workspaces.RemoveAll(w => w == null);
                foreach (var w in c.Workspaces) if (w.Windows == null) w.Windows = new List<WorkspaceWindow>();
                // shortcuts added in newer versions: add their defaults unless the combination is already used
                foreach (var kv in new Config().Hotkeys)
                    if (!c.Hotkeys.ContainsKey(kv.Key))
                        c.Hotkeys[kv.Key] = c.Hotkeys.Values.Any(v => string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase)) ? "" : kv.Value;
                foreach (var l in c.Layouts) if (l.Zones == null) l.Zones = new List<Zone>();
                foreach (var r in c.Rules)
                {
                    if (r.Processes == null) r.Processes = new List<string>();
                    if (r.Classes == null) r.Classes = new List<string>();
                    if (r.TitleContains == null) r.TitleContains = new List<string>();
                }
                try { Save(c); } catch { }   // writes newly added options into older config files
                return c;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try { File.Copy(Path, Path + ".bad", true); } catch { }
                return new Config();
            }
        }

        public static void Save(Config c)
        {
            foreach (var l in c.Layouts)
                foreach (var z in l.Zones)
                {
                    z.X = Math.Round(z.X, 2); z.Y = Math.Round(z.Y, 2);
                    z.W = Math.Round(z.W, 2); z.H = Math.Round(z.H, 2);
                }
            var json = new JavaScriptSerializer().Serialize(c);
            File.WriteAllText(Path, Pretty(json), new UTF8Encoding(false));
        }

        // Pretty printer that keeps small flat objects/arrays on a single line.
        private static string Pretty(string json)
        {
            var sb = new StringBuilder();
            int indent = 0;
            bool inStr = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) sb.Append(json[++i]);
                    else if (c == '"') inStr = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inStr = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        {
                            int end = FlatEnd(json, i);
                            if (end > 0 && end - i < 140)
                            {
                                sb.Append(Spaced(json.Substring(i, end - i + 1)));
                                i = end;
                            }
                            else
                            {
                                sb.Append(c); indent++; NewLine(sb, indent);
                            }
                            break;
                        }
                    case '}':
                    case ']': indent--; NewLine(sb, indent); sb.Append(c); break;
                    case ',': sb.Append(c); NewLine(sb, indent); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static void NewLine(StringBuilder sb, int indent) { sb.Append("\r\n").Append(' ', indent * 2); }

        // Returns index of the matching bracket if the container holds no nested containers, else -1.
        private static int FlatEnd(string s, int start)
        {
            bool inStr = false;
            for (int i = start + 1; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                if (c == '"') inStr = true;
                else if (c == '{' || c == '[') return -1;
                else if (c == '}' || c == ']') return i;
            }
            return -1;
        }

        private static string Spaced(string s)
        {
            var sb = new StringBuilder();
            bool inStr = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr) { sb.Append(c); if (c == '\\') sb.Append(s[++i]); else if (c == '"') inStr = false; continue; }
                if (c == '"') { inStr = true; sb.Append(c); }
                else if (c == ',') sb.Append(", ");
                else if (c == ':') sb.Append(": ");
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }

    // =====================================================================================
    //  Windows (enumeration, classification, moving)
    // =====================================================================================
    internal class Win
    {
        public IntPtr Handle;
        public string Title = "", Class = "", Process = "";
        public string Category = "other";
        public int Weight = 2;
        public int Z;               // z-order index (0 = topmost / most recently used)
        public Monitor Mon;

        private static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow",
            "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
            "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd"
        };

        public static string GetClass(IntPtr h)
        {
            var sb = new StringBuilder(256);
            N.GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetTitle(IntPtr h)
        {
            int len = N.GetWindowTextLength(h);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            N.GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetProcessPath(IntPtr h)
        {
            uint pid;
            N.GetWindowThreadProcessId(h, out pid);
            IntPtr hp = N.OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (hp == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return N.QueryFullProcessImageName(hp, 0, sb, ref size) ? sb.ToString() : "";
            }
            finally { N.CloseHandle(hp); }
        }

        public static string GetProcessName(IntPtr h)
        {
            uint pid;
            N.GetWindowThreadProcessId(h, out pid);
            IntPtr hp = N.OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (hp == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (N.QueryFullProcessImageName(hp, 0, sb, ref size))
                    return System.IO.Path.GetFileNameWithoutExtension(sb.ToString());
                return "";
            }
            finally { N.CloseHandle(hp); }
        }

        public static bool IsCloaked(IntPtr h)
        {
            int v;
            return N.DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out v, 4) == 0 && v != 0;
        }

        /// strict = used for auto-arrange (only real, resizable app windows)
        public static bool IsManageable(IntPtr h, bool strict)
        {
            if (h == IntPtr.Zero || !N.IsWindowVisible(h)) return false;
            if (h == N.GetShellWindow()) return false;
            uint pid;
            N.GetWindowThreadProcessId(h, out pid);
            if (pid == OwnPid) return false;
            if (ShellClasses.Contains(GetClass(h))) return false;
            int ex = N.GetWindowLong(h, N.GWL_EXSTYLE);
            int st = N.GetWindowLong(h, N.GWL_STYLE);
            if ((ex & N.WS_EX_TOOLWINDOW) != 0) return false;
            if (IsCloaked(h)) return false;
            if (strict)
            {
                if (N.GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return false;
                if (N.GetWindowTextLength(h) == 0) return false;
                if ((st & N.WS_THICKFRAME) == 0) return false;
                if ((ex & N.WS_EX_TOPMOST) != 0) return false;
                if ((ex & N.WS_EX_NOACTIVATE) != 0) return false;
            }
            return true;
        }

        public static List<Win> EnumerateForArrange(Config cfg) { return Enumerate(cfg, cfg.IncludeMinimizedInAutoArrange); }

        /// Real app windows in z-order (skips ignored apps).
        public static List<Win> Enumerate(Config cfg, bool includeMinimized)
        {
            var list = new List<Win>();
            var ignore = new HashSet<string>(cfg.IgnoreProcesses, StringComparer.OrdinalIgnoreCase);
            int z = 0;
            N.EnumWindows((h, l) =>
            {
                if (!IsManageable(h, true)) return true;
                if (N.IsIconic(h) && !includeMinimized) return true;
                var w = new Win();
                w.Handle = h;
                w.Title = GetTitle(h);
                w.Class = GetClass(h);
                w.Process = GetProcessName(h);
                if (ignore.Contains(w.Process)) return true;
                w.Z = z++;
                w.Classify(cfg);
                list.Add(w);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public void Classify(Config cfg)
        {
            foreach (var r in cfg.Rules)
            {
                bool hit = r.Processes.Any(p => string.Equals(p, Process, StringComparison.OrdinalIgnoreCase))
                        || r.Classes.Any(c => string.Equals(c, Class, StringComparison.OrdinalIgnoreCase))
                        || r.TitleContains.Any(t => t.Length > 0 && Title.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
                if (hit)
                {
                    Category = r.Category;
                    Weight = Math.Max(1, Math.Min(3, r.Weight));
                    return;
                }
            }
        }

        /// Visible frame (without the invisible resize borders Windows 10/11 adds).
        public static Rectangle FrameRect(IntPtr h)
        {
            N.RECT r;
            if (N.DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out r, Marshal.SizeOf(typeof(N.RECT))) == 0)
                return r.ToRect();
            N.GetWindowRect(h, out r);
            return r.ToRect();
        }

        /// Moves a window so that its *visible* frame exactly matches target.
        public static bool Move(IntPtr h, Rectangle t)
        {
            if (!N.IsWindow(h)) return false;
            if (N.IsIconic(h) || N.IsZoomed(h)) N.ShowWindow(h, N.SW_RESTORE);
            bool ok = true;
            for (int pass = 0; pass < 3; pass++)  // repeat: moving between monitors with different DPI changes borders
            {
                var b = Borders(h);
                ok = N.SetWindowPos(h, IntPtr.Zero, t.X - b[0], t.Y - b[1], t.Width + b[0] + b[2], t.Height + b[1] + b[3],
                    N.SWP_NOZORDER | N.SWP_NOACTIVATE | N.SWP_NOOWNERZORDER);
                if (!ok) break;
                if (FrameRect(h) == t) break;
            }
            return ok;
        }

        /// Invisible border sizes {left, top, right, bottom} between the window rect and the visible frame.
        public static int[] Borders(IntPtr h)
        {
            N.RECT wr;
            N.GetWindowRect(h, out wr);
            var fr = FrameRect(h);
            var b = new[] { fr.Left - wr.Left, fr.Top - wr.Top, wr.Right - fr.Right, wr.Bottom - fr.Bottom };
            for (int i = 0; i < 4; i++) if (b[i] < 0 || b[i] > 40) b[i] = 0;
            return b;
        }
    }

    // =====================================================================================
    //  Smooth window movement
    // =====================================================================================
    internal static class Animator
    {
        private static int generation;

        /// Slides every window to its target with an ease-out curve on a background thread
        /// (synced to the display refresh), then snaps each to the exact final rect.
        /// done(failCount) is called back on the UI thread.
        public static void Run(List<KeyValuePair<IntPtr, Rectangle>> moves, int ms, Action<int> done)
        {
            var ctx = SynchronizationContext.Current;
            int gen = Interlocked.Increment(ref generation);
            foreach (var m in moves)
                if (N.IsIconic(m.Key) || N.IsZoomed(m.Key)) N.ShowWindow(m.Key, N.SW_RESTORE);

            var thread = new Thread(() =>
            {
                int fails = 0;
                try
                {
                    int n = moves.Count;
                    if (ms > 0 && n > 0)
                    {
                        var from = new Rectangle[n];
                        var border = new int[n][];
                        for (int i = 0; i < n; i++) { from[i] = Win.FrameRect(moves[i].Key); border[i] = Win.Borders(moves[i].Key); }
                        var sw = Stopwatch.StartNew();
                        while (Thread.VolatileRead(ref generation) == gen)
                        {
                            double p = Math.Min(1.0, sw.Elapsed.TotalMilliseconds / ms);
                            double e = 1 - Math.Pow(1 - p, 3);   // ease-out cubic
                            for (int i = 0; i < n; i++)
                            {
                                var a = from[i];
                                var t = moves[i].Value;
                                var b = border[i];
                                int x = (int)Math.Round(a.X + (t.X - a.X) * e), y = (int)Math.Round(a.Y + (t.Y - a.Y) * e);
                                int w = (int)Math.Round(a.Width + (t.Width - a.Width) * e), h = (int)Math.Round(a.Height + (t.Height - a.Height) * e);
                                N.SetWindowPos(moves[i].Key, IntPtr.Zero, x - b[0], y - b[1], w + b[0] + b[2], h + b[1] + b[3],
                                    N.SWP_NOZORDER | N.SWP_NOACTIVATE | N.SWP_NOOWNERZORDER | N.SWP_ASYNCWINDOWPOS);
                            }
                            if (p >= 1) break;
                            if (N.DwmFlush() != 0) Thread.Sleep(8);
                        }
                    }
                    foreach (var m in moves) if (!Win.Move(m.Key, m.Value)) fails++;
                }
                catch { }
                if (done != null && ctx != null) ctx.Post(_ => done(fails), null);
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }

    // =====================================================================================
    //  Geometry helpers
    // =====================================================================================
    internal static class Geo
    {
        /// Converts a zone (% of work area) into pixels, applying a uniform gap between zones and at edges.
        public static Rectangle ZoneToPx(double x, double y, double w, double h, Rectangle work, int gap)
        {
            double hg = gap / 2.0;
            double ax = work.X + hg, ay = work.Y + hg, aw = work.Width - gap, ah = work.Height - gap;
            double x1 = ax + aw * x / 100.0, y1 = ay + ah * y / 100.0;
            double x2 = ax + aw * (x + w) / 100.0, y2 = ay + ah * (y + h) / 100.0;
            return Rectangle.FromLTRB((int)Math.Round(x1 + hg), (int)Math.Round(y1 + hg), (int)Math.Round(x2 - hg), (int)Math.Round(y2 - hg));
        }

        public static Rectangle ZoneToPx(Zone z, Rectangle work, int gap) { return ZoneToPx(z.X, z.Y, z.W, z.H, work, gap); }

        public static double IoU(Rectangle a, Rectangle b)
        {
            var i = Rectangle.Intersect(a, b);
            if (i.IsEmpty) return 0;
            double ia = (double)i.Width * i.Height;
            double ua = (double)a.Width * a.Height + (double)b.Width * b.Height - ia;
            return ua <= 0 ? 0 : ia / ua;
        }

        public static double DistSq(Rectangle r, Point p)
        {
            double dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
            double dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
            return dx * dx + dy * dy;
        }

        public static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // =====================================================================================
    //  Smart auto-arrange
    // =====================================================================================
    internal static class SmartArranger
    {
        private class Column
        {
            public List<Win> Items = new List<Win>();
            public double Weight;
            public Column(double weight, params Win[] items) { Weight = weight; Items.AddRange(items); }
        }

        public static List<KeyValuePair<Win, Rectangle>> Plan(List<Win> wins, List<Monitor> mons, IntPtr fg, int gap)
        {
            var result = new List<KeyValuePair<Win, Rectangle>>();
            if (wins.Count == 0 || mons.Count == 0) return result;

            foreach (var w in wins)
            {
                var m = Monitor.OfWindow(w.Handle);
                w.Mon = mons.FirstOrDefault(x => m != null && x.Handle == m.Handle) ?? (mons.FirstOrDefault(x => x.Primary) ?? mons[0]);
            }

            // ---- 1. distribute windows across monitors ----
            var buckets = mons.ToDictionary(m => m, m => new List<Win>());
            if (mons.Count == 1)
            {
                buckets[mons[0]].AddRange(wins);
            }
            else
            {
                double maxArea = mons.Max(m => (double)m.Work.Width * m.Work.Height);
                var load = mons.ToDictionary(m => m, m => 0.0);
                var cats = mons.ToDictionary(m => m, m => new HashSet<string>());
                var ordered = wins.OrderByDescending(w => w.Handle == fg ? 1 : 0)
                                  .ThenByDescending(w => w.Weight).ThenBy(w => w.Z).ToList();
                foreach (var w in ordered)
                {
                    Monitor best = null;
                    double bestScore = double.MaxValue;
                    foreach (var m in mons)
                    {
                        double cap = (double)m.Work.Width * m.Work.Height / maxArea;
                        double score = (load[m] + w.Weight) / cap;
                        if (m == w.Mon) score -= (w.Handle == fg ? 100 : 0.6);   // keep focused window where it is
                        if (cats[m].Contains(w.Category)) score -= 0.8;          // keep same kinds together
                        if (score < bestScore) { bestScore = score; best = m; }
                    }
                    buckets[best].Add(w);
                    load[best] += w.Weight;
                    cats[best].Add(w.Category);
                }
            }

            // ---- 2. tile each monitor ----
            foreach (var kv in buckets)
            {
                var mon = kv.Key;
                foreach (var t in PlanMonitor(kv.Value, mon.Work, fg))
                {
                    var r = t.Value;
                    result.Add(new KeyValuePair<Win, Rectangle>(t.Key, Geo.ZoneToPx(r.X, r.Y, r.Width, r.Height, mon.Work, gap)));
                }
            }
            return result;
        }

        private static double RowWeight(Win w) { return w.Weight >= 3 ? 2.5 : w.Weight == 2 ? 2 : 1.5; }
        private static double StackWeight(List<Win> s) { return s.Any(w => w.Weight >= 3) ? 2.6 : s.Any(w => w.Weight == 2) ? 2.2 : 1.6; }

        /// Returns rectangles in % of the work area.
        private static List<KeyValuePair<Win, RectangleF>> PlanMonitor(List<Win> wins, Rectangle work, IntPtr fg)
        {
            var res = new List<KeyValuePair<Win, RectangleF>>();
            if (wins.Count == 0) return res;

            bool portrait = work.Height > work.Width;
            double aspect = portrait ? (double)work.Height / work.Width : (double)work.Width / work.Height;
            int maxCols = aspect >= 3.0 ? 4 : aspect >= 2.0 ? 3 : aspect >= 1.15 ? 2 : 1;

            Win primary = wins.FirstOrDefault(w => w.Handle == fg && w.Weight >= 2)
                          ?? wins.OrderByDescending(w => w.Weight).ThenBy(w => w.Z).First();

            var cols = new List<Column>();
            if (wins.Count == 1)
            {
                cols.Add(new Column(1, primary));
            }
            else if (maxCols == 1)
            {
                var c = new Column(1, primary);
                c.Items.AddRange(wins.Where(w => w != primary).OrderByDescending(w => w.Weight).ThenBy(w => w.Z));
                cols.Add(c);
            }
            else
            {
                var bigs = wins.Where(w => w != primary && w.Weight >= 3).OrderBy(w => w.Z).ToList();
                var others = wins.Where(w => w != primary && w.Weight < 3).OrderByDescending(w => w.Weight).ThenBy(w => w.Z).ToList();
                int avail = maxCols - 1;

                const int MaxPerStack = 3;
                int sideCols = 0;
                if (others.Count > 0)
                    sideCols = Math.Min(avail, Math.Max(1, Math.Min((others.Count + MaxPerStack - 1) / MaxPerStack, avail - bigs.Count)));
                int bigCols = Math.Min(bigs.Count, avail - sideCols);
                if (bigs.Count > bigCols && sideCols == 0) { sideCols = 1; bigCols = Math.Min(bigs.Count, avail - 1); }

                // small things (chat, music) first, same categories next to each other
                var stackPool = bigs.Skip(bigCols).Concat(others)
                                    .OrderBy(w => w.Weight).ThenBy(w => w.Category).ThenBy(w => w.Z).ToList();
                bigs = bigs.Take(bigCols).ToList();

                var stacks = new List<List<Win>>();
                for (int i = 0, taken = 0; i < sideCols; i++)
                {
                    int n = (stackPool.Count - taken) / (sideCols - i) + ((stackPool.Count - taken) % (sideCols - i) > 0 ? 1 : 0);
                    stacks.Add(stackPool.Skip(taken).Take(n).ToList());
                    taken += n;
                }
                stacks.RemoveAll(s => s.Count == 0);

                int leftStacks = stacks.Count / 2;   // small stacks left of the main area, the rest to the right
                for (int i = 0; i < leftStacks; i++) cols.Add(new Column(StackWeight(stacks[i]), stacks[i].ToArray()));
                foreach (var b in bigs) cols.Add(new Column(3, b));
                for (int i = leftStacks; i < stacks.Count; i++) cols.Add(new Column(StackWeight(stacks[i]), stacks[i].ToArray()));

                // primary goes to the middle (left on 2-column screens)
                cols.Insert(cols.Count / 2, new Column(3.4, primary));
            }

            double total = cols.Sum(c => c.Weight);
            double pos = 0;
            foreach (var c in cols)
            {
                double span = 100.0 * c.Weight / total;
                double rowTotal = c.Items.Sum(w => RowWeight(w));
                double rpos = 0;
                foreach (var w in c.Items)
                {
                    double rspan = 100.0 * RowWeight(w) / rowTotal;
                    var r = portrait
                        ? new RectangleF((float)rpos, (float)pos, (float)rspan, (float)span)
                        : new RectangleF((float)pos, (float)rpos, (float)span, (float)rspan);
                    res.Add(new KeyValuePair<Win, RectangleF>(w, r));
                    rpos += rspan;
                }
                pos += span;
            }
            return res;
        }
    }

    // =====================================================================================
    //  Visual layout editor
    // =====================================================================================
    internal class LayoutEditor : Form
    {
        private readonly Monitor mon;
        private readonly List<Zone> zones;
        private readonly string startName;
        private readonly Action<string, List<Zone>> onSave;
        private readonly double[] snaps = { 10, 5, 2.5, 1 };
        private int snapIdx = 1;
        private bool drawing, showHelp = true;
        private double sx, sy, mx, my;
        private Zone cur;
        private float sc = 1f;

        public LayoutEditor(Monitor mon, Layout start, Action<string, List<Zone>> onSave)
        {
            this.mon = mon;
            this.onSave = onSave;
            zones = start == null ? new List<Zone>() : start.Zones.Select(z => z.Clone()).ToList();
            startName = start == null ? L.T("My layout") : start.Name;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(14, 16, 22);
            Opacity = 0.92;
            Cursor = Cursors.Cross;
            Text = L.T("WinZones layout editor");
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            N.SetWindowPos(Handle, N.HWND_TOPMOST, mon.Work.X, mon.Work.Y, mon.Work.Width, mon.Work.Height, N.SWP_SHOWWINDOW);
            sc = Math.Max(1f, N.GetDpiForWindow(Handle) / 96f);
            Activate();
            N.SetForegroundWindow(Handle);
        }

        private double Snap { get { return (ModifierKeys & Keys.Shift) != 0 ? 1 : snaps[snapIdx]; } }
        private double Px(int x) { return x * 100.0 / Math.Max(1, ClientSize.Width); }
        private double Py(int y) { return y * 100.0 / Math.Max(1, ClientSize.Height); }
        private double Sn(double v) { double s = Snap; return Math.Max(0, Math.Min(100, Math.Round(v / s) * s)); }

        private int Hit(double x, double y)
        {
            for (int i = zones.Count - 1; i >= 0; i--) if (zones[i].Contains(x, y)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                drawing = true;
                sx = Sn(Px(e.X)); sy = Sn(Py(e.Y));
                cur = new Zone(sx, sy, 0, 0);
            }
            else if (e.Button == MouseButtons.Right)
            {
                int i = Hit(Px(e.X), Py(e.Y));
                if (i >= 0) zones.RemoveAt(i);
            }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mx = Px(e.X); my = Py(e.Y);
            if (drawing)
            {
                double ex = Sn(mx), ey = Sn(my);
                cur = new Zone(Math.Min(sx, ex), Math.Min(sy, ey), Math.Abs(ex - sx), Math.Abs(ey - sy));
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && drawing)
            {
                drawing = false;
                if (cur != null && cur.W >= 1 && cur.H >= 1) zones.Add(cur);
                cur = null;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int hovered = Hit(mx, my);
            switch (e.KeyCode)
            {
                case Keys.Escape: Close(); return;
                case Keys.Enter: SaveAndClose(); return;
                case Keys.Back:
                case Keys.Z:
                    if (zones.Count > 0) zones.RemoveAt(zones.Count - 1);
                    break;
                case Keys.Delete:
                    if (hovered >= 0) zones.RemoveAt(hovered);
                    break;
                case Keys.C: zones.Clear(); break;
                case Keys.G: snapIdx = (snapIdx + 1) % snaps.Length; break;
                case Keys.F1: showHelp = !showHelp; break;
                case Keys.V:
                case Keys.H:
                    if (hovered >= 0)
                    {
                        var z = zones[hovered];
                        Zone a, b;
                        if (e.KeyCode == Keys.V) { a = new Zone(z.X, z.Y, z.W / 2, z.H); b = new Zone(z.X + z.W / 2, z.Y, z.W / 2, z.H); }
                        else { a = new Zone(z.X, z.Y, z.W, z.H / 2); b = new Zone(z.X, z.Y + z.H / 2, z.W, z.H / 2); }
                        zones[hovered] = a;
                        zones.Insert(hovered + 1, b);
                    }
                    break;
                default:
                    if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D6)
                    {
                        int n = e.KeyCode - Keys.D0;
                        zones.Clear();
                        for (int i = 0; i < n; i++) zones.Add(new Zone(100.0 * i / n, 0, 100.0 / n, 100));
                    }
                    break;
            }
            Invalidate();
        }

        private void SaveAndClose()
        {
            if (zones.Count == 0) { WinKit.KitDialog.Info(this, L.T("Nothing to save"), L.T("Draw at least one zone first.")); return; }
            string name = Dialogs.Prompt(this, L.T("Save layout"), L.T("Layout name (same name overwrites):"), startName);
            if (string.IsNullOrWhiteSpace(name)) return;
            var sorted = zones.OrderBy(z => Math.Round(z.X, 1)).ThenBy(z => z.Y).ToList();
            onSave(name.Trim(), sorted);
            Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float W = ClientSize.Width, H = ClientSize.Height;

            // grid
            double s = snaps[snapIdx];
            using (var gp = new Pen(Color.FromArgb(34, 38, 48), 1))
            {
                for (double v = s; v < 100; v += s)
                {
                    float x = (float)(v * W / 100), y = (float)(v * H / 100);
                    g.DrawLine(gp, x, 0, x, H);
                    g.DrawLine(gp, 0, y, W, y);
                }
            }

            int hovered = Hit(mx, my);
            using (var numFont = new Font("Segoe UI", 36f * sc, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var small = new Font("Segoe UI", 13f * sc, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                for (int i = 0; i < zones.Count; i++)
                {
                    var z = zones[i];
                    var r = new RectangleF((float)(z.X * W / 100) + 3, (float)(z.Y * H / 100) + 3, (float)(z.W * W / 100) - 6, (float)(z.H * H / 100) - 6);
                    if (r.Width < 2 || r.Height < 2) continue;
                    using (var path = Geo.Rounded(r, 8 * sc))
                    using (var fill = new SolidBrush(i == hovered ? Color.FromArgb(40, 90, 150) : Color.FromArgb(32, 60, 100)))
                    using (var pen = new Pen(Color.FromArgb(120, 180, 240), 2 * sc))
                    {
                        g.FillPath(fill, path);
                        g.DrawPath(pen, path);
                    }
                    g.DrawString((i + 1).ToString(), numFont, Brushes.White, r, sf);
                    var lr = new RectangleF(r.X, r.Y + r.Height / 2 + 32 * sc, r.Width, 22 * sc);
                    using (var b = new SolidBrush(Color.FromArgb(190, 205, 225)))
                        g.DrawString(string.Format("{0:0.#}% x {1:0.#}%", z.W, z.H), small, b, lr, sf);
                }

                if (cur != null)
                {
                    var r = new RectangleF((float)(cur.X * W / 100), (float)(cur.Y * H / 100), (float)(cur.W * W / 100), (float)(cur.H * H / 100));
                    using (var pen = new Pen(Color.FromArgb(255, 170, 40), 2 * sc) { DashStyle = DashStyle.Dash })
                    using (var fill = new SolidBrush(Color.FromArgb(80, 255, 170, 40)))
                    {
                        g.FillRectangle(fill, r);
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    }
                }

                if (showHelp)
                {
                    string help =
                        L.T("LAYOUT EDITOR").ToUpper(L.Culture) + "  -  " + startName + "\n" +
                        L.T("Drag: draw zone    Right-click / Del: remove zone    V / H: split zone under mouse (columns / rows)") + "\n" +
                        L.F("1-6: start with N equal columns    G: grid snap (now {0}%)    Shift: 1% snap    Backspace: undo    C: clear", snaps[snapIdx]) + "\n" +
                        L.T("Enter: save    Esc: cancel    F1: hide this help");
                    var size = g.MeasureString(help, small);
                    var hr = new RectangleF((W - size.Width) / 2 - 16 * sc, H - size.Height - 40 * sc, size.Width + 32 * sc, size.Height + 20 * sc);
                    using (var path = Geo.Rounded(hr, 10 * sc))
                    using (var fill = new SolidBrush(Color.FromArgb(235, 25, 28, 36)))
                    using (var pen = new Pen(Color.FromArgb(255, 170, 40), 1.5f * sc))
                    {
                        g.FillPath(fill, path);
                        g.DrawPath(pen, path);
                    }
                    g.DrawString(help, small, Brushes.White, hr, sf);
                }
            }
        }
    }

    // =====================================================================================
    //  Small dialogs
    // =====================================================================================
    internal static class Dialogs
    {
        public static string Prompt(IWin32Window owner, string title, string label, string def)
        {
            return WinKit.KitDialog.Prompt(owner, title, label, def);
        }
    }

    // =====================================================================================
    //  Hotkey message window
    // =====================================================================================
    internal class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action<int> Pressed;
        public HotkeyWindow() { CreateHandle(new CreateParams()); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == N.WM_HOTKEY && Pressed != null) Pressed(m.WParam.ToInt32());
            base.WndProc(ref m);
        }
        public void Dispose() { DestroyHandle(); }
    }

    // =====================================================================================
    //  Command window: lets "WinZones.exe --workspace Coding" etc. talk to the running app
    // =====================================================================================
    internal class CommandWindow : NativeWindow, IDisposable
    {
        public const string Title = "WinZones.Commands";
        private const int WM_COPYDATA = 0x004A;

        [StructLayout(LayoutKind.Sequential)]
        private struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);

        public event Action<string> Received;

        public CommandWindow()
        {
            CreateHandle(new CreateParams { Caption = Title, Parent = new IntPtr(-3) /*HWND_MESSAGE*/ });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_COPYDATA)
            {
                try
                {
                    var cd = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    string cmd = Marshal.PtrToStringUni(cd.lpData, cd.cbData / 2);
                    if (Received != null) Received(cmd);
                    m.Result = new IntPtr(1);
                }
                catch { }
                return;
            }
            base.WndProc(ref m);
        }

        /// Sends a command to the running WinZones. False if it isn't running.
        public static bool Send(string cmd)
        {
            IntPtr h = FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, Title);
            if (h == IntPtr.Zero) return false;
            IntPtr mem = Marshal.StringToHGlobalUni(cmd);
            try
            {
                var cd = new COPYDATASTRUCT { dwData = new IntPtr(1), cbData = (cmd.Length + 1) * 2, lpData = mem };
                SendMessage(h, WM_COPYDATA, IntPtr.Zero, ref cd);
                return true;
            }
            finally { Marshal.FreeHGlobal(mem); }
        }

        public void Dispose() { DestroyHandle(); }
    }

    // =====================================================================================
    //  Start with Windows: a Task Scheduler logon task
    // =====================================================================================
    /// "Start with Windows" uses a per-user Task Scheduler task with a logon trigger. Unlike the
    /// registry Run list, which Windows works through one app at a time after a startup delay,
    /// a logon task starts the moment you sign in. No admin rights are needed for a task that
    /// runs as yourself. The Run list stays as the fallback when the task can't be created.
    internal static class LogonTask
    {
        public const string AutostartArg = "--autostart";

        /// Task names are shared by all users of the PC, so each user gets their own.
        public static string Name { get { return AppInfo.Name + " (" + Environment.UserName + ")"; } }

        /// Task definition: starts `exe` at this user's sign-in, at normal priority, with no time limit.
        public static string Xml(string exe, string user)
        {
            string e = System.Security.SecurityElement.Escape(exe), u = System.Security.SecurityElement.Escape(user);
            string dir = System.Security.SecurityElement.Escape(Path.GetDirectoryName(exe));
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
                "  <RegistrationInfo><Author>" + AppInfo.Name + "</Author><Description>Starts " + AppInfo.Name + " when you sign in. Turn it off in " + AppInfo.Name + " Settings &gt; General &gt; Start with Windows.</Description></RegistrationInfo>\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + u + "</UserId></LogonTrigger></Triggers>\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + u + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n" +
                "  <Settings>\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\n" +
                "    <Priority>4</Priority>\n" +
                "  </Settings>\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + e + "</Command><Arguments>" + AutostartArg + "</Arguments><WorkingDirectory>" + dir + "</WorkingDirectory></Exec></Actions>\n" +
                "</Task>\n";
        }

        /// The exe a task definition starts, or null.
        public static string CommandOf(string xml)
        {
            if (xml == null) return null;
            var m = System.Text.RegularExpressions.Regex.Match(xml, "<Command>(.*?)</Command>", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (!m.Success) return null;
            return m.Groups[1].Value.Trim().Trim('"').Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("&amp;", "&");
        }

        /// The exe our task starts, or null when there is no task (or Task Scheduler isn't reachable).
        public static string Command
        {
            get
            {
                try { return CommandOf((string)Get(Call(Folder(), "GetTask", Name), "Xml")); }
                catch { return null; }
            }
        }

        public static bool Register(string exe)
        {
            try
            {
                string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
                // 6 = create or update, 3 = run only when the user is signed in (no password stored)
                Call(Folder(), "RegisterTask", Name, Xml(exe, user), 6, null, null, 3, null);
                return string.Equals(Command, exe, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static void Delete()
        {
            try { Call(Folder(), "DeleteTask", Name, 0); } catch { }
        }

        private static object Folder()
        {
            object svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            Call(svc, "Connect");
            return Call(svc, "GetFolder", "\\");
        }

        private static object Call(object o, string method, params object[] args)
        {
            return o.GetType().InvokeMember(method, System.Reflection.BindingFlags.InvokeMethod, null, o, args);
        }

        private static object Get(object o, string prop)
        {
            return o.GetType().InvokeMember(prop, System.Reflection.BindingFlags.GetProperty, null, o, null);
        }
    }

    // =====================================================================================
    //  Application
    // =====================================================================================
    internal class App : ApplicationContext
    {
        private Config cfg;
        private readonly NotifyIcon tray;
        private readonly HotkeyWindow hk = new HotkeyWindow();
        private readonly Dictionary<int, string> hotkeyActions = new Dictionary<int, string>();
        private readonly ZoneOverlay overlay = new ZoneOverlay();
        private readonly System.Windows.Forms.Timer dragTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer flashTimer = new System.Windows.Forms.Timer();
        private readonly List<List<UndoEntry>> undo = new List<List<UndoEntry>>();
        private N.WinEventProc winEventProc;   // keep a reference so the GC does not collect the delegate
        private IntPtr winEventHook;
        private IntPtr dragHwnd;
        private Monitor dragMon;
        private bool overlayActive;
        private LayoutEditor editor;
        private SettingsForm settings;
        private readonly System.Windows.Forms.Timer clickTimer = new System.Windows.Forms.Timer();

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        /// Raised after the config was saved (used by the settings window to refresh).
        public event Action ConfigChanged;
        public Config Cfg { get { return cfg; } }

        public App() : this(null) { }

        public App(string updatedFrom)
        {
            string err;
            bool firstRun;
            cfg = ConfigStore.Load(out err, out firstRun);
            L.Use(cfg.Language);

            tray = new NotifyIcon();
            float dpi;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96f;
            tray.Icon = IconArt.MakeIcon((int)Math.Round(16 * dpi));
            tray.Text = AppInfo.Name;
            tray.Visible = true;
            WinKit.Toast.AppIcon = IconArt.Draw(64);
            tray.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) ShowTrayMenu(); };
            // single click = settings, double click = auto-arrange
            clickTimer.Interval = SystemInformation.DoubleClickTime;
            clickTimer.Tick += (s, e) => { clickTimer.Stop(); ShowSettings(null); };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) clickTimer.Start(); };
            tray.DoubleClick += (s, e) => { clickTimer.Stop(); AutoArrange(); };
            hk.Pressed += OnHotkey;
            RegisterHotkeys(true);

            dragTimer.Interval = 25;
            dragTimer.Tick += DragTick;
            flashTimer.Tick += (s, e) => { flashTimer.Stop(); if (!overlayActive) overlay.FadeOut(); };

            winEventProc = OnWinEvent;
            winEventHook = N.SetWinEventHook(N.EVENT_SYSTEM_MOVESIZESTART, N.EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero,
                winEventProc, 0, 0, N.WINEVENT_OUTOFCONTEXT | N.WINEVENT_SKIPOWNPROCESS);
            StartFeatures();

            // updates: first check shortly after start, then every 6 hours
            updateTimer.Tick += (s, e) => { updateTimer.Interval = 6 * 60 * 60 * 1000; CheckForUpdates(false, null); };
            SetUpdateChecks(cfg.CheckForUpdates);

            // off the startup path: move an old Run-list entry to the faster logon task
            var startupFix = new System.Windows.Forms.Timer { Interval = 5000 };
            startupFix.Tick += (s, e) => { startupFix.Dispose(); MigrateStartup(); };
            startupFix.Start();

            // configs from before 1.4 don't know about the tour: their owners have seen WinZones already
            if (!firstRun && string.IsNullOrEmpty(cfg.LastSeenVersion) && !cfg.OnboardingDone) cfg.OnboardingDone = true;

            if (err != null)
                WinKit.KitDialog.Info(null, L.T("Settings file could not be read"), L.T("Defaults are used for now. A copy was saved as winzones.json.bad.") + "\n\n" + err, true);
            else if (!cfg.OnboardingDone)
                ShowOnboarding();
            else if (WhatsNewDue)
                ShowWhatsNewWhenFree();
            else if (updatedFrom != null)
                WinKit.Toast.Show(L.F("Updated to {0}", AppInfo.Version), L.F("WinZones was updated from {0}. Your settings were kept.", updatedFrom), WinKit.ToastKind.Success);
            else
                Notify(L.T("WinZones is running. Shift+drag a window to snap, Win+Alt+A to auto-arrange. Click the tray icon for settings."));
        }

        // ----------------------------------------------------------------- language, tour and what's new
        private OnboardingWindow onboarding;
        private WhatsNewWindow whatsNew;

        /// Switches the UI language right away: open windows are rebuilt in the new language.
        public void SetLanguage(string code)
        {
            cfg.Language = code ?? "";
            SaveConfig(false);
            L.Use(cfg.Language);
            bool settingsOpen = settings != null && !settings.IsDisposed;
            if (settingsOpen) { var at = settings.Location; settings.Close(); ShowSettings("General"); settings.Location = at; }
            if (whatsNew != null && !whatsNew.IsDisposed) { whatsNew.Close(); ShowWhatsNew(); }
        }

        /// The first-run tour (also reachable from Settings > About).
        public void ShowOnboarding()
        {
            if (onboarding != null && !onboarding.IsDisposed) { onboarding.Activate(); return; }
            onboarding = new OnboardingWindow(this);
            onboarding.FormClosed += (s, e) =>
            {
                onboarding = null;
                cfg.OnboardingDone = true;
                cfg.LastSeenVersion = AppInfo.Version;   // a new install has nothing "new" to show
                SaveConfig(false);
            };
            onboarding.Show();
            onboarding.Activate();
            N.SetForegroundWindow(onboarding.Handle);
        }

        /// True right after an update to a version the user hasn't seen the notes of yet.
        public bool WhatsNewDue
        {
            get
            {
                if (!cfg.OnboardingDone || cfg.LastSeenVersion == AppInfo.Version) return false;
                var notes = Changelog.Latest();
                return notes != null && notes.Version == AppInfo.Version;   // guards a stale CHANGELOG in dev builds
            }
        }

        public void ShowWhatsNew()
        {
            var notes = Changelog.Latest();
            if (notes == null) return;
            if (whatsNew != null && !whatsNew.IsDisposed) { whatsNew.Activate(); return; }
            whatsNew = new WhatsNewWindow(notes);
            whatsNew.FormClosed += (s, e) =>
            {
                whatsNew = null;
                cfg.LastSeenVersion = AppInfo.Version;
                SaveConfig(false);
            };
            whatsNew.Show();
            whatsNew.Activate();
            N.SetForegroundWindow(whatsNew.Handle);
        }

        /// Shows What's New once no game is in front (never pops up over a game).
        private void ShowWhatsNewWhenFree()
        {
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (s, e) =>
            {
                if (IsPaused) { t.Interval = 30000; return; }
                t.Stop(); t.Dispose();
                if (WhatsNewDue) ShowWhatsNew();
            };
            t.Start();
        }

        // ----------------------------------------------------------------- over-the-air updates
        private readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer();
        private bool updateBusy;

        /// A newer release that was found but not installed yet (shown in the tray menu and settings).
        public UpdateInfo PendingUpdate { get; private set; }

        public void SetUpdateChecks(bool on)
        {
            updateTimer.Stop();
            if (!on || AppInfo.ManagedBy != null) return;   // the Store / Scoop update those copies
            updateTimer.Interval = 15 * 1000;
            updateTimer.Start();
        }

        /// Checks GitHub for a newer release. `done` (UI thread) gets the update or null, and an error message or null.
        public void CheckForUpdates(bool manual, Action<UpdateInfo, string> done)
        {
            if (AppInfo.ManagedBy != null) { if (done != null) done(null, null); return; }
            if (updateBusy) { if (done != null) done(PendingUpdate, null); return; }
            updateBusy = true;
            var ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                UpdateInfo info = null;
                string error = null;
                try { info = Updater.CheckLatest(Updater.Current); }
                catch (Exception ex) { error = L.F("Could not check for updates: {0}", ex.Message); }
                ui.Post(__ =>
                {
                    updateBusy = false;
                    if (info != null)
                    {
                        bool isNew = PendingUpdate == null || PendingUpdate.Version != info.Version;
                        PendingUpdate = info;
                        if (!manual && cfg.AutoInstallUpdates) InstallUpdate(true);
                        else if (!manual && isNew && cfg.Notifications)
                            WinKit.Toast.Show(L.F("Update available: {0}", info.Version), L.T("Right-click the tray icon and choose Update to install it."), WinKit.ToastKind.Info);
                    }
                    if (done != null) done(info, error);
                }, null);
            });
        }

        /// Downloads, verifies and installs the pending update, then restarts into the new version.
        public void InstallUpdate(bool silent)
        {
            var info = PendingUpdate;
            if (info == null || updateBusy) return;
            if (!silent)
            {
                string summary = Updater.Summary(info.Notes);
                if (!WinKit.KitDialog.Confirm(null, L.F("Update to {0}?", info.Version),
                        (summary.Length > 0 ? summary + "\n\n" : "") + L.T("WinZones will restart in a moment. Your settings are kept."), L.T("Update now")))
                    return;
            }
            updateBusy = true;
            if (!silent) WinKit.Toast.Show(L.F("Downloading {0}...", info.Version), L.T("This only takes a few seconds."), WinKit.ToastKind.Info);
            var ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string newExe = null, error = null;
                try { newExe = Updater.Download(info); }
                catch (Exception ex) { error = ex.Message; }
                ui.Post(__ =>
                {
                    updateBusy = false;
                    if (error != null) { WinKit.Toast.Show(L.T("Update failed"), error, WinKit.ToastKind.Warning); return; }
                    try
                    {
                        Updater.Apply(newExe, Application.ExecutablePath);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // e.g. installed under Program Files: let the user update manually
                        WinKit.KitDialog.Info(null, L.T("Can't update in this folder"),
                            L.T("WinZones doesn't have permission to replace itself here. The download page will open so you can update manually."), true);
                        try { Process.Start(info.PageUrl); } catch { }
                        return;
                    }
                    catch (Exception ex) { WinKit.Toast.Show(L.T("Update failed"), ex.Message, WinKit.ToastKind.Warning); return; }
                    Updater.Restart(Application.ExecutablePath, AppInfo.Version);
                    ExitThread();
                }, null);
            });
        }

        // ----------------------------------------------------------------- settings window
        public void ShowSettings(string page)
        {
            if (settings == null || settings.IsDisposed)
            {
                settings = new SettingsForm(this);
                settings.FormClosed += (s, e) => { settings = null; };
                settings.Show();
            }
            if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
            if (page != null) settings.ShowPage(page);
            settings.Activate();
            N.SetForegroundWindow(settings.Handle);
        }

        // ----------------------------------------------------------------- layouts
        public Layout LayoutFor(Monitor m)
        {
            string name;
            Layout l = null;
            if (cfg.ActiveLayouts.TryGetValue(m.Device, out name))
                l = cfg.Layouts.FirstOrDefault(x => x.Name == name);
            if (l == null)
            {
                string pref = m.Aspect >= 2.5 ? "Ultrawide 25-50-25" : "Main + Stack";
                l = cfg.Layouts.FirstOrDefault(x => x.Name == pref) ?? cfg.Layouts[0];
            }
            return l;
        }

        private List<Rectangle> ZoneRects(Layout l, Monitor m)
        {
            return l.Zones.Select(z => Geo.ZoneToPx(z, m.Work, cfg.Gap)).ToList();
        }

        public void SetLayout(Monitor m, string name, bool flash)
        {
            cfg.ActiveLayouts[m.Device] = name;
            SaveConfig();
            if (flash) Flash(m);
        }

        private void Flash(Monitor m)
        {
            if (overlayActive) return;
            var l = LayoutFor(m);
            overlay.ShowFor(m, ZoneRects(l, m), l.Name, false);
            flashTimer.Stop();
            flashTimer.Interval = 1100;
            flashTimer.Start();
        }

        public void SaveConfig(bool notifyListeners = true)
        {
            try { ConfigStore.Save(cfg); }
            catch (Exception ex) { Notify(L.F("Could not save config: {0}", ex.Message), WinKit.ToastKind.Warning); }
            if (notifyListeners && ConfigChanged != null) ConfigChanged();
        }

        /// Temporarily releases all global hotkeys (used while recording a new shortcut).
        public void SuspendHotkeys()
        {
            foreach (var id in hotkeyActions.Keys) N.UnregisterHotKey(hk.Handle, id);
            hotkeyActions.Clear();
        }

        // ----------------------------------------------------------------- hotkeys
        /// (Re)registers all hotkeys. Returns the actions whose shortcut could not be registered.
        public List<string> RegisterHotkeys(bool notify)
        {
            SuspendHotkeys();
            var failed = new List<string>();
            int next = 1;
            foreach (var kv in cfg.Hotkeys)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                if (IsPaused && kv.Key != "TogglePause") continue;   // paused: leave every other key to the game / app
                uint mods, vk;
                if (!ParseHotkey(kv.Value, out mods, out vk)) { failed.Add(kv.Key); continue; }
                int id = next++;
                if (N.RegisterHotKey(hk.Handle, id, mods | N.MOD_NOREPEAT, vk)) hotkeyActions[id] = kv.Key;
                else failed.Add(kv.Key);
            }
            if (notify && failed.Count > 0)
                Notify(L.F("Some shortcuts are taken by another app: {0}. Click the tray icon > Shortcuts to change them.",
                       string.Join(", ", failed.Select(a => cfg.Hotkeys[a]))), WinKit.ToastKind.Warning);
            return failed;
        }

        private static bool ParseHotkey(string s, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (var raw in s.Split('+'))
            {
                string p = raw.Trim();
                string lp = p.ToLowerInvariant();
                if (lp == "win" || lp == "windows" || lp == "super") mods |= N.MOD_WIN;
                else if (lp == "ctrl" || lp == "control") mods |= N.MOD_CONTROL;
                else if (lp == "alt") mods |= N.MOD_ALT;
                else if (lp == "shift") mods |= N.MOD_SHIFT;
                else if (p.Length == 1 && char.IsDigit(p[0])) vk = (uint)(Keys.D0 + (p[0] - '0'));
                else if (p.Length == 1 && char.IsLetter(p[0])) vk = (uint)char.ToUpperInvariant(p[0]);
                else
                {
                    Keys k;
                    if (!Enum.TryParse(p, true, out k)) return false;
                    vk = (uint)k;
                }
            }
            return vk != 0;
        }

        private void OnHotkey(int id)
        {
            string action;
            if (!hotkeyActions.TryGetValue(id, out action)) return;
            try { RunAction(action); }
            catch (Exception ex) { Notify(L.F("Error: {0}", ex.Message), WinKit.ToastKind.Warning); }
        }

        private void RunAction(string action)
        {
            if (action.StartsWith(WorkspaceHotkeyPrefix))
            {
                var ws = cfg.Workspaces.FirstOrDefault(w => w.Name == action.Substring(WorkspaceHotkeyPrefix.Length));
                if (ws != null) RestoreWorkspace(ws, false);
                return;
            }
            switch (action)
            {
                case "TogglePause": SetPaused(!manualPause); return;
                case "ApplyRules": ApplyRulesToOpenWindows(false); return;
                case "SaveWorkspace": PromptSaveWorkspace(); return;
                case "AutoArrange": AutoArrange(); return;
                case "Undo": Undo(); return;
                case "EditLayout": { var m = CurrentMonitor(); OpenEditor(m, LayoutFor(m)); return; }
                case "NextLayout":
                    {
                        var m = CurrentMonitor();
                        var cur = LayoutFor(m);
                        int i = cfg.Layouts.IndexOf(cur);
                        SetLayout(m, cfg.Layouts[(i + 1) % cfg.Layouts.Count].Name, true);
                        return;
                    }
            }

            IntPtr h = N.GetForegroundWindow();
            if (!Win.IsManageable(h, false)) return;
            var mon = Monitor.OfWindow(h);
            if (mon == null) return;

            if (action.StartsWith("SnapZone"))
            {
                int n;
                if (!int.TryParse(action.Substring(8), out n)) return;
                var l = LayoutFor(mon);
                if (n < 1 || n > l.Zones.Count) { Flash(mon); return; }
                MoveWithUndo(h, Geo.ZoneToPx(l.Zones[n - 1], mon.Work, cfg.Gap));
                return;
            }

            switch (action)
            {
                case "NextZone": CycleZone(h, mon, +1); break;
                case "PrevZone": CycleZone(h, mon, -1); break;
                case "Fill": MoveWithUndo(h, Geo.ZoneToPx(0, 0, 100, 100, mon.Work, cfg.Gap)); break;
                case "Center":
                    {
                        double w = mon.Aspect >= 2.0 ? 50 : mon.Aspect >= 1.2 ? 65 : 90;
                        MoveWithUndo(h, Geo.ZoneToPx((100 - w) / 2, 6, w, 88, mon.Work, cfg.Gap));
                        break;
                    }
                case "NextMonitor":
                    {
                        var mons = Monitor.All();
                        if (mons.Count < 2) return;
                        int i = mons.FindIndex(x => x.Handle == mon.Handle);
                        var target = mons[(i + 1) % mons.Count];
                        var fr = Win.FrameRect(h);
                        double rx = (fr.X - mon.Work.X) / (double)mon.Work.Width, ry = (fr.Y - mon.Work.Y) / (double)mon.Work.Height;
                        double rw = fr.Width / (double)mon.Work.Width, rh = fr.Height / (double)mon.Work.Height;
                        var r = new Rectangle(target.Work.X + (int)(rx * target.Work.Width), target.Work.Y + (int)(ry * target.Work.Height),
                                              (int)(rw * target.Work.Width), (int)(rh * target.Work.Height));
                        MoveWithUndo(h, Rectangle.Intersect(r, target.Work));
                        break;
                    }
            }
        }

        private Monitor CurrentMonitor()
        {
            IntPtr h = N.GetForegroundWindow();
            Monitor m = null;
            if (Win.IsManageable(h, false)) m = Monitor.OfWindow(h);
            if (m == null) m = Monitor.AtPoint(Cursor.Position);
            return m;
        }

        private void CycleZone(IntPtr h, Monitor mon, int dir)
        {
            var l = LayoutFor(mon);
            var rects = ZoneRects(l, mon);
            if (rects.Count == 0) return;
            var fr = Win.FrameRect(h);
            int cur = -1;
            double best = 0.6;
            for (int i = 0; i < rects.Count; i++)
            {
                double iou = Geo.IoU(fr, rects[i]);
                if (iou > best) { best = iou; cur = i; }
            }
            if (cur < 0)
            {
                // not in a zone yet: snap into the zone nearest to the window center
                var c = new Point(fr.X + fr.Width / 2, fr.Y + fr.Height / 2);
                int idx = 0; double d = double.MaxValue;
                for (int i = 0; i < rects.Count; i++) { double dd = Geo.DistSq(rects[i], c); if (dd < d) { d = dd; idx = i; } }
                MoveWithUndo(h, rects[idx]);
                return;
            }
            int next = cur + dir;
            if (next >= 0 && next < rects.Count) { MoveWithUndo(h, rects[next]); return; }

            // past the end: continue on the neighbouring monitor
            var mons = Monitor.All();
            if (mons.Count > 1)
            {
                int mi = mons.FindIndex(x => x.Handle == mon.Handle);
                var tm = mons[((mi + dir) % mons.Count + mons.Count) % mons.Count];
                var tr = ZoneRects(LayoutFor(tm), tm);
                if (tr.Count > 0) { MoveWithUndo(h, dir > 0 ? tr[0] : tr[tr.Count - 1]); return; }
            }
            MoveWithUndo(h, rects[(next + rects.Count) % rects.Count]);
        }

        // ----------------------------------------------------------------- moving & undo
        private class UndoEntry
        {
            public IntPtr Handle;
            public N.WINDOWPLACEMENT Placement;
            public Rectangle Frame;
        }

        private int AnimMs { get { return cfg.Animate ? Math.Max(0, Math.Min(1000, cfg.AnimationMs)) : 0; } }

        private void PushUndo(IEnumerable<IntPtr> handles)
        {
            var snap = new List<UndoEntry>();
            foreach (var h in handles)
            {
                var wp = new N.WINDOWPLACEMENT();
                wp.length = Marshal.SizeOf(typeof(N.WINDOWPLACEMENT));
                if (N.GetWindowPlacement(h, ref wp))
                    snap.Add(new UndoEntry { Handle = h, Placement = wp, Frame = Win.FrameRect(h) });
            }
            undo.Add(snap);
            if (undo.Count > 30) undo.RemoveAt(0);
        }

        private void Undo()
        {
            if (undo.Count == 0) { Notify(L.T("Nothing to undo.")); return; }
            var snap = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            var slides = new List<KeyValuePair<IntPtr, Rectangle>>();
            foreach (var u in snap)
            {
                if (!N.IsWindow(u.Handle)) continue;
                var wp = u.Placement;
                if (wp.showCmd == N.SW_SHOWMAXIMIZED || wp.showCmd == N.SW_SHOWMINIMIZED)
                    N.SetWindowPlacement(u.Handle, ref wp);
                else
                    slides.Add(new KeyValuePair<IntPtr, Rectangle>(u.Handle, u.Frame));   // slide back smoothly
            }
            if (slides.Count > 0) Animator.Run(slides, AnimMs, null);
        }

        private void MoveWithUndo(IntPtr h, Rectangle r)
        {
            PushUndo(new[] { h });
            Animator.Run(new List<KeyValuePair<IntPtr, Rectangle>> { new KeyValuePair<IntPtr, Rectangle>(h, r) }, AnimMs, fails =>
            {
                if (fails > 0) Notify(L.T("That window refused to move (if it runs as administrator, run WinZones as administrator too)."), WinKit.ToastKind.Warning);
            });
        }

        // ----------------------------------------------------------------- auto arrange
        public void AutoArrange()
        {
            IntPtr fg = N.GetForegroundWindow();
            var wins = Win.EnumerateForArrange(cfg);
            if (wins.Count == 0) { Notify(L.T("No windows to arrange.")); return; }
            var mons = Monitor.All();
            PushUndo(wins.Select(w => w.Handle));
            var plan = SmartArranger.Plan(wins, mons, fg, cfg.Gap);
            var moves = plan.Select(kv => new KeyValuePair<IntPtr, Rectangle>(kv.Key.Handle, kv.Value)).ToList();
            int monCount = mons.Count;
            Animator.Run(moves, AnimMs, fails =>
            {
                string msg = L.F("Arranged {0} window(s) on {1} monitor(s). {2} to undo.", moves.Count - fails, monCount, Hotkey("Undo") ?? L.T("Undo last move"));
                if (fails > 0) msg += " " + L.F("{0} window(s) could not be moved (admin windows need WinZones to run as admin).", fails);
                Notify(msg, fails > 0 ? WinKit.ToastKind.Warning : WinKit.ToastKind.Success);
            });
        }

        // ----------------------------------------------------------------- pause & game mode
        public const string WorkspaceHotkeyPrefix = "Workspace:";
        private bool manualPause;
        private string gameReason;   // app that turned game mode on, or null
        private N.WinEventProc fgProc, showProc;
        private IntPtr fgHook, showHook;
        private readonly System.Windows.Forms.Timer gameTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer shownTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer displayTimer = new System.Windows.Forms.Timer();
        private readonly Control invoker = new Control();
        private string displaySetup;
        private Icon trayNormal, trayPaused;

        /// True while WinZones stays out of the way: paused by hand, or a game is in front.
        public bool IsPaused { get { return manualPause || gameReason != null; } }
        public bool ManualPause { get { return manualPause; } }
        public string GameReason { get { return gameReason; } }
        public event Action PauseChanged;

        private CommandWindow commands;

        /// Commands from the command line (see Program.CliCommand), e.g. "workspace:Coding".
        public void RunCommand(string cmd)
        {
            cmd = (cmd ?? "").TrimEnd('\0').Trim();
            int c = cmd.IndexOf(':');
            string verb = (c < 0 ? cmd : cmd.Substring(0, c)).ToLowerInvariant(), arg = c < 0 ? "" : cmd.Substring(c + 1).Trim();
            switch (verb)
            {
                case "workspace":
                    {
                        var ws = cfg.Workspaces.FirstOrDefault(w => string.Equals(w.Name, arg, StringComparison.OrdinalIgnoreCase));
                        if (ws != null) RestoreWorkspace(ws, false);
                        else Notify(L.F("There's no workspace called '{0}'.", arg), WinKit.ToastKind.Warning);
                        break;
                    }
                case "save-workspace": if (arg.Length > 0) SaveWorkspace(arg); else PromptSaveWorkspace(); break;
                case "arrange": AutoArrange(); break;
                case "apply-rules": ApplyRulesToOpenWindows(false); break;
                case "pause": SetPaused(true); break;
                case "resume": SetPaused(false); break;
                case "toggle-pause": SetPaused(!manualPause); break;
                case "settings": ShowSettings(arg.Length > 0 ? arg : null); break;
            }
        }

        public void RunCommandLater(string cmd, int ms)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { RunCommand(cmd); } catch (Exception ex) { Notify(L.F("Error: {0}", ex.Message), WinKit.ToastKind.Warning); } };
            t.Start();
        }

        private void StartFeatures()
        {
            invoker.CreateControl();
            commands = new CommandWindow();
            commands.Received += cmd => { try { RunCommand(cmd); } catch (Exception ex) { Notify(L.F("Error: {0}", ex.Message), WinKit.ToastKind.Warning); } };
            fgProc = (hook, evt, h, idObject, idChild, thread, time) => CheckGameMode();
            fgHook = N.SetWinEventHook(N.EVENT_SYSTEM_FOREGROUND, N.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, fgProc, 0, 0, N.WINEVENT_OUTOFCONTEXT);
            showProc = OnObjectShow;
            showHook = N.SetWinEventHook(N.EVENT_OBJECT_SHOW, N.EVENT_OBJECT_SHOW, IntPtr.Zero, showProc, 0, 0, N.WINEVENT_OUTOFCONTEXT | N.WINEVENT_SKIPOWNPROCESS);
            gameTimer.Interval = 2000;   // games often switch to full screen a moment after they get focus
            gameTimer.Tick += (s, e) => CheckGameMode();
            gameTimer.Start();
            shownTimer.Interval = 150;
            shownTimer.Tick += (s, e) => ProcessShownWindows();
            displaySetup = Workspaces.MonitorSetup(Monitor.All());
            displayTimer.Interval = 2500;   // let Windows finish moving windows around first
            displayTimer.Tick += (s, e) => { displayTimer.Stop(); OnDisplaySettled(); };
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            CheckGameMode();
        }

        private void StopFeatures()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            gameTimer.Stop();
            shownTimer.Stop();
            displayTimer.Stop();
            if (fgHook != IntPtr.Zero) N.UnhookWinEvent(fgHook);
            if (showHook != IntPtr.Zero) N.UnhookWinEvent(showHook);
            if (commands != null) commands.Dispose();
            invoker.Dispose();
        }

        public void CheckGameMode()
        {
            string reason = null;
            try { reason = GameDetector.Check(cfg); } catch { }
            if (reason == gameReason) return;
            gameReason = reason;
            OnPauseStateChanged();
        }

        public void SetPaused(bool on)
        {
            if (manualPause == on) return;
            manualPause = on;
            OnPauseStateChanged();
            Notify(on ? L.F("WinZones is paused. Shortcuts and zones are off until you resume it ({0}).", Hotkey("TogglePause") ?? L.T("tray menu"))
                      : L.T("WinZones is back on."));
        }

        private void OnPauseStateChanged()
        {
            if (IsPaused && overlayActive) { overlay.FadeOut(); overlayActive = false; }
            if (IsPaused) { dragTimer.Stop(); dragHwnd = IntPtr.Zero; }
            RegisterHotkeys(false);
            UpdateTrayIcon();
            if (!IsPaused) FlushDeferred();
            if (PauseChanged != null) PauseChanged();
        }

        private void UpdateTrayIcon()
        {
            if (trayNormal == null) trayNormal = tray.Icon;
            if (IsPaused && trayPaused == null) trayPaused = MakePausedIcon(trayNormal.Width);
            tray.Icon = IsPaused ? trayPaused : trayNormal;
            string t = !IsPaused ? AppInfo.Name : AppInfo.Name + " - " + (manualPause ? L.T("paused") : L.F("paused while {0} is in front", gameReason));
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        /// The tray icon, greyed out.
        private static Icon MakePausedIcon(int size)
        {
            using (var src = IconArt.Draw(size))
            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    float l = 0.33f;
                    ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new[]
                    {
                        new[] { l, l, l, 0f, 0f }, new[] { l, l, l, 0f, 0f }, new[] { l, l, l, 0f, 0f },
                        new[] { 0f, 0f, 0f, 0.6f, 0f }, new[] { 0f, 0f, 0f, 0f, 1f }
                    }));
                    g.DrawImage(src, new Rectangle(0, 0, size, size), 0, 0, size, size, GraphicsUnit.Pixel, ia);
                }
                IntPtr h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                N.DestroyIcon(h);
                return icon;
            }
        }

        // ----------------------------------------------------------------- app rules
        private class ShownWindow { public IntPtr Handle; public DateTime Due; public int Tries; }
        private class PendingLaunch { public WorkspaceWindow Saved; public DateTime Until; }

        private readonly HashSet<IntPtr> placedWindows = new HashSet<IntPtr>();
        private readonly List<ShownWindow> shownQueue = new List<ShownWindow>();
        private readonly List<KeyValuePair<IntPtr, AppRule>> deferredRules = new List<KeyValuePair<IntPtr, AppRule>>();
        private readonly List<PendingLaunch> launches = new List<PendingLaunch>();
        private Workspace deferredWorkspace;

        private void OnObjectShow(IntPtr hook, uint evt, IntPtr h, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || h == IntPtr.Zero) return;
            if (launches.Count == 0 && !cfg.AppRules.Any(r => r.Enabled)) return;
            if ((N.GetWindowLong(h, N.GWL_STYLE) & N.WS_CHILD) != 0) return;
            if (placedWindows.Contains(h) || shownQueue.Any(p => p.Handle == h)) return;
            // apps often move their new window themselves right after showing it: wait a moment
            shownQueue.Add(new ShownWindow { Handle = h, Due = DateTime.UtcNow.AddMilliseconds(350), Tries = 8 });
            shownTimer.Start();
        }

        private void ProcessShownWindows()
        {
            var now = DateTime.UtcNow;
            launches.RemoveAll(l => l.Until < now);
            foreach (var p in shownQueue.Where(x => x.Due <= now).ToList())
            {
                if (!N.IsWindow(p.Handle)) { shownQueue.Remove(p); continue; }
                if (!Win.IsManageable(p.Handle, true))
                {
                    // may still be setting up (no title yet, or cloaked): look again shortly
                    if (--p.Tries <= 0) shownQueue.Remove(p); else p.Due = now.AddMilliseconds(250);
                    continue;
                }
                shownQueue.Remove(p);
                try { PlaceNewWindow(p.Handle); } catch { }
            }
            if (shownQueue.Count == 0) shownTimer.Stop();
            if (placedWindows.Count > 400) placedWindows.RemoveWhere(x => !N.IsWindow(x));
        }

        private void PlaceNewWindow(IntPtr h)
        {
            placedWindows.Add(h);
            string proc = Win.GetProcessName(h), title = Win.GetTitle(h);
            if (cfg.IgnoreProcesses.Contains(proc, StringComparer.OrdinalIgnoreCase)) return;

            // an app that a workspace just opened goes where the workspace had it
            var launch = launches.FirstOrDefault(l => string.Equals(l.Saved.Process, proc, StringComparison.OrdinalIgnoreCase));
            if (launch != null)
            {
                launches.Remove(launch);
                PlaceSaved(h, launch.Saved, Monitor.All());
                return;
            }

            var rule = AppRules.Find(cfg, proc, title);
            if (rule == null) return;
            if (IsPaused) { deferredRules.Add(new KeyValuePair<IntPtr, AppRule>(h, rule)); return; }
            ApplyRule(h, rule, true);
        }

        private void ApplyRule(IntPtr h, AppRule rule, bool animate)
        {
            if (!N.IsWindow(h)) return;
            var mon = AppRules.TargetMonitor(rule, h, Monitor.All());
            if (mon == null) return;
            var rect = AppRules.TargetRect(rule.Place, mon, LayoutFor(mon), cfg.Gap);
            if (rect == null) { MaximizeOn(h, mon); return; }
            Animator.Run(new List<KeyValuePair<IntPtr, Rectangle>> { new KeyValuePair<IntPtr, Rectangle>(h, rect.Value) }, animate ? AnimMs : 0, null);
        }

        private static void MaximizeOn(IntPtr h, Monitor mon)
        {
            var cur = Monitor.OfWindow(h);
            if (cur == null || cur.Handle != mon.Handle)
            {
                if (N.IsZoomed(h) || N.IsIconic(h)) N.ShowWindow(h, N.SW_RESTORE);
                var fr = Win.FrameRect(h);
                int w = Math.Min(fr.Width, mon.Work.Width), hh = Math.Min(fr.Height, mon.Work.Height);
                Win.Move(h, new Rectangle(mon.Work.X + (mon.Work.Width - w) / 2, mon.Work.Y + (mon.Work.Height - hh) / 2, w, hh));
            }
            N.ShowWindow(h, N.SW_SHOWMAXIMIZED);
        }

        /// Puts every open window that has an app rule in its place. Returns how many matched.
        public int ApplyRulesToOpenWindows(bool quiet)
        {
            var mons = Monitor.All();
            var moves = new List<KeyValuePair<IntPtr, Rectangle>>();
            var maxes = new List<KeyValuePair<IntPtr, Monitor>>();
            foreach (var w in Win.Enumerate(cfg, false))
            {
                var rule = AppRules.Find(cfg, w.Process, w.Title);
                if (rule == null) continue;
                var mon = AppRules.TargetMonitor(rule, w.Handle, mons);
                if (mon == null) continue;
                var r = AppRules.TargetRect(rule.Place, mon, LayoutFor(mon), cfg.Gap);
                if (r == null) maxes.Add(new KeyValuePair<IntPtr, Monitor>(w.Handle, mon));
                else moves.Add(new KeyValuePair<IntPtr, Rectangle>(w.Handle, r.Value));
            }
            int n = moves.Count + maxes.Count;
            if (n == 0) { if (!quiet) Notify(L.T("No open windows match your app rules.")); return 0; }
            PushUndo(moves.Select(m => m.Key).Concat(maxes.Select(m => m.Key)));
            foreach (var m in maxes) MaximizeOn(m.Key, m.Value);
            Animator.Run(moves, AnimMs, fails => { if (!quiet) Notify(L.F("Placed {0} window(s) by your app rules.", n - fails), WinKit.ToastKind.Success); });
            return n;
        }

        // ----------------------------------------------------------------- workspaces
        public Workspace SaveWorkspace(string name)
        {
            var ws = Workspaces.Capture(name, cfg);
            int i = cfg.Workspaces.FindIndex(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                var old = cfg.Workspaces[i];
                ws.Name = old.Name;
                ws.AutoRestore = old.AutoRestore;
                ws.LaunchMissing = old.LaunchMissing;
                cfg.Workspaces[i] = ws;
            }
            else cfg.Workspaces.Add(ws);
            SaveConfig();
            Notify(L.F("Workspace '{0}' saved with {1} window(s).", ws.Name, ws.Windows.Count), WinKit.ToastKind.Success);
            return ws;
        }

        public void PromptSaveWorkspace()
        {
            string name = Dialogs.Prompt(null, L.T("Save workspace"), L.T("Saves where every open window is. Use an existing name to update it."), L.F("Workspace {0}", cfg.Workspaces.Count + 1));
            if (!string.IsNullOrWhiteSpace(name)) SaveWorkspace(name.Trim());
        }

        public void RenameWorkspace(Workspace ws, string name)
        {
            string oldKey = WorkspaceHotkeyPrefix + ws.Name, hotkey;
            if (cfg.Hotkeys.TryGetValue(oldKey, out hotkey)) { cfg.Hotkeys.Remove(oldKey); cfg.Hotkeys[WorkspaceHotkeyPrefix + name] = hotkey; }
            ws.Name = name;
            SaveConfig();
            RegisterHotkeys(false);
        }

        public void DeleteWorkspace(Workspace ws)
        {
            cfg.Workspaces.Remove(ws);
            cfg.Hotkeys.Remove(WorkspaceHotkeyPrefix + ws.Name);
            SaveConfig();
            RegisterHotkeys(false);
        }

        /// Moves every saved window back where it was (and opens missing apps if the workspace says so).
        public void RestoreWorkspace(Workspace ws, bool automatic)
        {
            if (IsPaused && automatic) { deferredWorkspace = ws; return; }
            var mons = Monitor.All();
            var open = Win.Enumerate(cfg, true);
            var pairs = Workspaces.Match(ws.Windows, open);
            var moves = new List<KeyValuePair<IntPtr, Rectangle>>();
            var states = new List<KeyValuePair<IntPtr, string>>();
            PushUndo(pairs.Select(p => open[p.Value].Handle));
            foreach (var p in pairs)
            {
                var s = ws.Windows[p.Key];
                IntPtr h = open[p.Value].Handle;
                moves.Add(new KeyValuePair<IntPtr, Rectangle>(h, Workspaces.TargetRect(s, mons)));
                if (s.State != "Normal") states.Add(new KeyValuePair<IntPtr, string>(h, s.State));
            }

            int launched = 0;
            if (ws.LaunchMissing)
            {
                var matched = new HashSet<int>(pairs.Select(p => p.Key));
                for (int i = 0; i < ws.Windows.Count; i++)
                {
                    var s = ws.Windows[i];
                    if (matched.Contains(i) || !CanLaunch(s)) continue;
                    // one launch per app: apps with several saved windows open their usual first window
                    if (launches.Any(l => string.Equals(l.Saved.Process, s.Process, StringComparison.OrdinalIgnoreCase))) continue;
                    try
                    {
                        Process.Start(new ProcessStartInfo(s.Path) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(s.Path) });
                        launches.Add(new PendingLaunch { Saved = s, Until = DateTime.UtcNow.AddSeconds(30) });
                        launched++;
                    }
                    catch { }
                }
            }

            int count = moves.Count;
            Animator.Run(moves, AnimMs, fails =>
            {
                foreach (var st in states)
                    if (N.IsWindow(st.Key)) N.ShowWindow(st.Key, st.Value == "Maximized" ? N.SW_SHOWMAXIMIZED : N.SW_SHOWMINNOACTIVE);
                if (count == 0 && launched == 0) { Notify(L.F("None of the apps in '{0}' are open.", ws.Name)); return; }
                Notify(launched > 0 ? L.F("Restored {0} window(s) of '{1}' and opened {2} app(s).", count - fails, ws.Name, launched)
                                    : L.F("Restored {0} window(s) of '{1}'.", count - fails, ws.Name), WinKit.ToastKind.Success);
            });
        }

        private static bool CanLaunch(WorkspaceWindow s)
        {
            if (string.IsNullOrEmpty(s.Path) || !File.Exists(s.Path)) return false;
            // Store apps run inside a host process that can't be started on its own
            if (string.Equals(s.Process, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return false;
            return s.Path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private void PlaceSaved(IntPtr h, WorkspaceWindow s, List<Monitor> mons)
        {
            var r = Workspaces.TargetRect(s, mons);
            Animator.Run(new List<KeyValuePair<IntPtr, Rectangle>> { new KeyValuePair<IntPtr, Rectangle>(h, r) }, 0, fails =>
            {
                if (!N.IsWindow(h)) return;
                if (s.State == "Maximized") N.ShowWindow(h, N.SW_SHOWMAXIMIZED);
                else if (s.State == "Minimized") N.ShowWindow(h, N.SW_SHOWMINNOACTIVE);
            });
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            // may be raised on another thread
            try { invoker.BeginInvoke((Action)(() => { displayTimer.Stop(); displayTimer.Start(); })); } catch { }
        }

        private void OnDisplaySettled()
        {
            string setup = Workspaces.MonitorSetup(Monitor.All());
            if (setup == displaySetup) return;
            displaySetup = setup;
            var ws = cfg.Workspaces.FirstOrDefault(w => w.AutoRestore && w.MonitorSetup == setup);
            if (ws != null) RestoreWorkspace(ws, true);
        }

        private void FlushDeferred()
        {
            var rules = deferredRules.ToList();
            deferredRules.Clear();
            foreach (var kv in rules) if (N.IsWindow(kv.Key)) ApplyRule(kv.Key, kv.Value, false);
            if (deferredWorkspace != null) { var ws = deferredWorkspace; deferredWorkspace = null; RestoreWorkspace(ws, true); }
        }

        // ----------------------------------------------------------------- drag snapping
        private void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0) return;
            if (evt == N.EVENT_SYSTEM_MOVESIZESTART)
            {
                if (IsPaused) return;
                dragHwnd = hwnd;
                dragMon = null;
                overlayActive = false;
                overlay.SetDragWindow(hwnd);
                dragTimer.Start();
            }
            else if (evt == N.EVENT_SYSTEM_MOVESIZEEND)
            {
                dragTimer.Stop();
                IntPtr h = dragHwnd;
                dragHwnd = IntPtr.Zero;
                if (!overlayActive) return;
                bool auto = overlay.AutoHover;
                Rectangle sel = overlay.Selection;
                overlay.FadeOut();
                overlayActive = false;
                if (auto) Defer(AutoArrange);
                else if (!sel.IsEmpty) Defer(() => MoveWithUndo(h, sel));
            }
        }

        private bool DragModifierDown()
        {
            switch ((cfg.DragModifier ?? "Shift").ToLowerInvariant())
            {
                case "none": return true;
                case "ctrl":
                case "control": return N.KeyDown(0x11);
                case "alt": return N.KeyDown(0x12);
                default: return N.KeyDown(0x10);
            }
        }

        private void DragTick(object sender, EventArgs e)
        {
            if (dragHwnd == IntPtr.Zero) { dragTimer.Stop(); return; }
            if (!DragModifierDown())
            {
                if (overlayActive) { overlay.FadeOut(); overlayActive = false; dragMon = null; }
                return;
            }
            N.POINT p;
            N.GetCursorPos(out p);
            var pt = new Point(p.X, p.Y);
            var mon = Monitor.AtPoint(pt);
            if (mon == null) return;
            if (!overlayActive || dragMon == null || dragMon.Handle != mon.Handle)
            {
                flashTimer.Stop();
                dragMon = mon;
                var l = LayoutFor(mon);
                overlay.ShowFor(mon, ZoneRects(l, mon), l.Name, true);
                overlayActive = true;
            }
            string mod = (cfg.DragModifier ?? "").ToLowerInvariant();
            bool span = N.KeyDown(0x11) && mod != "ctrl" && mod != "control";
            overlay.UpdateHover(pt, span);
        }

        private void Defer(Action a)
        {
            var t = new System.Windows.Forms.Timer { Interval = 40 };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); try { a(); } catch (Exception ex) { Notify(L.F("Error: {0}", ex.Message), WinKit.ToastKind.Warning); } };
            t.Start();
        }

        // ----------------------------------------------------------------- editor
        /// Opens the full-screen layout editor on a monitor. start = layout to edit, or null for a new one.
        public void OpenEditor(Monitor m, Layout start)
        {
            if (editor != null && !editor.IsDisposed) { editor.Activate(); return; }
            editor = new LayoutEditor(m, start, (name, zones) =>
            {
                var existing = cfg.Layouts.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) existing.Zones = zones;
                else cfg.Layouts.Add(new Layout { Name = name, Zones = zones });
                SetLayout(m, existing != null ? existing.Name : name, false);
                Notify(L.F("Layout '{0}' saved and activated on this monitor.", name), WinKit.ToastKind.Success);
            });
            editor.FormClosed += (s, e) => { editor = null; };
            editor.Show();
        }

        // ----------------------------------------------------------------- tray
        /// The tray right-click menu: a Raycast-style command palette (type to filter, arrows + Enter).
        public List<WinKit.MenuEntry> BuildMenuEntries()
        {
            var items = new List<WinKit.MenuEntry>();
            if (PendingUpdate != null)
            {
                items.Add(WinKit.MenuEntry.Header(L.T("Update available")));
                var up = WinKit.MenuEntry.Item(L.F("Update to {0}", PendingUpdate.Version), WinKit.Icons.Download, () => InstallUpdate(false));
                up.IconColor = WinKit.Theme.Success;
                up.Keywords = "update upgrade new version";
                items.Add(up);
            }
            if (IsPaused)
            {
                items.Add(WinKit.MenuEntry.Header(manualPause ? L.T("Paused") : L.T("Game mode")));
                var resume = WinKit.MenuEntry.Item(manualPause ? L.T("Resume WinZones") : L.F("Paused while {0} is in front", gameReason),
                    WinKit.Icons.Play, () => { if (manualPause) SetPaused(false); else ShowSettings("Game mode"); }, manualPause ? Hotkey("TogglePause") : null);
                resume.IconColor = WinKit.Theme.Warning;
                resume.Keywords = "pause resume game mode";
                items.Add(resume);
            }
            items.Add(WinKit.MenuEntry.Header(L.T("Actions")));
            items.Add(WinKit.MenuEntry.Item(L.T("Auto-arrange all windows"), WinKit.Icons.Sparkle, AutoArrange, Hotkey("AutoArrange")));
            items.Add(WinKit.MenuEntry.Item(L.T("Undo last move"), WinKit.Icons.Undo, Undo, Hotkey("Undo")));
            if (cfg.AppRules.Any(r => r.Enabled))
            {
                var ar = WinKit.MenuEntry.Item(L.T("Apply app rules now"), WinKit.Icons.Apps, () => ApplyRulesToOpenWindows(false), Hotkey("ApplyRules"));
                ar.Keywords = "app rules place";
                items.Add(ar);
            }
            items.Add(WinKit.MenuEntry.Item(L.T("Settings"), WinKit.Icons.Settings, () => ShowSettings(null)));

            items.Add(WinKit.MenuEntry.Header(L.T("Workspaces")));
            foreach (var w in cfg.Workspaces)
            {
                var ws = w;
                var e = WinKit.MenuEntry.Item(ws.Name, WinKit.Icons.Layers, () => RestoreWorkspace(ws, false), Hotkey(WorkspaceHotkeyPrefix + ws.Name));
                e.Keywords = "workspace restore " + string.Join(" ", ws.Windows.Select(x => x.Process).Distinct());
                items.Add(e);
            }
            var save = WinKit.MenuEntry.Item(L.T("Save current windows as workspace"), WinKit.Icons.Save, PromptSaveWorkspace, Hotkey("SaveWorkspace"));
            save.Keywords = "workspace save new snapshot";
            items.Add(save);

            var mons = Monitor.All();
            for (int mi = 0; mi < mons.Count; mi++)
            {
                var m = mons[mi];
                items.Add(WinKit.MenuEntry.Header(mons.Count == 1 ? L.T("Layout") : L.T("Layout") + " · " + L.F("Monitor {0}", mi + 1)));
                var active = LayoutFor(m);
                foreach (var l in cfg.Layouts)
                {
                    var lay = l;
                    var e = WinKit.MenuEntry.Item(lay.Name, null, () => SetLayout(m, lay.Name, true));
                    e.Checked = lay == active;
                    e.Thumb = lay.Zones.Select(z => new RectangleF((float)z.X / 100f, (float)z.Y / 100f, (float)z.W / 100f, (float)z.H / 100f)).ToList();
                    e.Keywords = "layout " + lay.Zones.Count + " zones";
                    items.Add(e);
                }
                items.Add(WinKit.MenuEntry.Item(L.T("Edit current layout"), WinKit.Icons.Edit, () => OpenEditor(m, LayoutFor(m)), Hotkey("EditLayout")));
                items.Add(WinKit.MenuEntry.Item(L.T("New layout"), WinKit.Icons.Add, () => OpenEditor(m, null)));
            }

            items.Add(WinKit.MenuEntry.Header(L.T("Preferences")));
            items.Add(WinKit.MenuEntry.Toggle(L.T("Start with Windows"), WinKit.Icons.Startup, IsStartupEnabled(), on => SetStartup(on)));
            items.Add(WinKit.MenuEntry.Toggle(L.T("Animations"), WinKit.Icons.Sparkle, cfg.Animate, on => { cfg.Animate = on; SaveConfig(); }));
            items.Add(WinKit.MenuEntry.Toggle(L.T("Game mode"), WinKit.Icons.Game, cfg.GameMode, on => { cfg.GameMode = on; SaveConfig(); CheckGameMode(); }));
            items.Add(WinKit.MenuEntry.Toggle(L.T("Pause WinZones"), WinKit.Icons.Pause, manualPause, on => SetPaused(on)));
            items.Add(WinKit.MenuEntry.Item(L.T("Shortcuts"), WinKit.Icons.Keyboard, () => ShowSettings("Shortcuts")));
            var news = WinKit.MenuEntry.Item(L.T("What's New"), WinKit.Icons.Sparkle, ShowWhatsNew);
            news.Keywords = "whats new release notes changelog";
            items.Add(news);
            items.Add(WinKit.MenuEntry.Item(L.F("About {0}", AppInfo.Name), WinKit.Icons.Info, () => ShowSettings("About")));
            items.Add(WinKit.MenuEntry.Separator());
            var quit = WinKit.MenuEntry.Item(L.F("Quit {0}", AppInfo.Name), WinKit.Icons.Power, ExitThread);
            items.Add(quit);
            return items;
        }

        private void ShowTrayMenu()
        {
            clickTimer.Stop();
            var menu = new WinKit.KitMenu(BuildMenuEntries())
            {
                FooterText = AppInfo.Name,
                FooterIcon = IconArt.Draw(32),
                Placeholder = L.T("Search layouts and commands..."),
            };
            menu.ShowAt(Cursor.Position);
        }

        private string Hotkey(string action)
        {
            string v;
            return cfg.Hotkeys.TryGetValue(action, out v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        }

        private void DeleteLayout(Monitor m)
        {
            if (cfg.Layouts.Count <= 1) { Notify(L.T("You need at least one layout.")); return; }
            var l = LayoutFor(m);
            if (!WinKit.KitDialog.Confirm(null, L.T("Delete layout?"), L.F("'{0}' will be removed. This cannot be undone.", l.Name), L.T("Delete"), true)) return;
            cfg.Layouts.Remove(l);
            foreach (var k in cfg.ActiveLayouts.Where(kv => kv.Value == l.Name).Select(kv => kv.Key).ToList()) cfg.ActiveLayouts.Remove(k);
            SaveConfig();
        }

        public void ReloadConfig()
        {
            string err;
            var c = ConfigStore.Load(out err);
            if (err != null) { WinKit.KitDialog.Info(null, L.T("Settings file has an error"), L.T("Keeping the previous settings.") + "\n\n" + err, true); return; }
            cfg = c;
            L.Use(cfg.Language);
            RegisterHotkeys(true);
            if (ConfigChanged != null) ConfigChanged();
            Notify(L.T("Config reloaded."), WinKit.ToastKind.Success);
        }

        public bool IsStartupEnabled()
        {
#if STORE
            return StoreStartup.IsEnabled();
#else
            if (startupCache == null)
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    startupCache = (k != null && k.GetValue(AppInfo.Name) != null && !RunEntryDisabled()) || LogonTask.Command != null;
            }
            return startupCache.Value;
#endif
        }

        private bool? startupCache;   // asking Task Scheduler takes a moment, and the tray menu asks every time it opens

        public void SetStartup(bool on)
        {
#if STORE
            if (!StoreStartup.SetEnabled(on) && on)
            {
                // the user switched it off in Windows Settings; only they can turn it back on there
                WinKit.Toast.Show(L.T("Turn it on in Windows Settings"), L.T("Settings > Apps > Startup > WinZones. Windows only lets you re-enable it there."), WinKit.ToastKind.Warning);
                try { Process.Start("ms-settings:startupapps"); } catch { }
            }
#else
            startupCache = null;
            string exe = Application.ExecutablePath;
            // a logon task starts right at sign-in; the Run list is the fallback
            bool viaTask = on && LogonTask.Register(exe);
            if (!on) LogonTask.Delete();
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                if (on && !viaTask) k.SetValue(AppInfo.Name, "\"" + exe + "\" " + LogonTask.AutostartArg);
                else k.DeleteValue(AppInfo.Name, false);
            }
#endif
        }

        /// Moves an older "Start with Windows" setup (the registry Run list) to the faster logon task,
        /// and repairs a task whose exe was moved away. Only touches entries that start this copy.
        private void MigrateStartup()
        {
#if !STORE
            try
            {
                string exe = Application.ExecutablePath, run;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    run = k == null ? null : k.GetValue(AppInfo.Name) as string;
                string task = LogonTask.Command;
                bool runIsHere = run != null && !RunEntryDisabled() && SamePath(ExeOfCommandLine(run), exe);
                bool taskIsStale = task != null && !SamePath(task, exe) && !File.Exists(task);
                if (runIsHere || taskIsStale) SetStartup(true);
            }
            catch { }
#endif
        }

        /// True when the Run entry was switched off in Windows Settings or Task Manager. Windows keeps the
        /// entry and notes the choice here, so it must not be moved to a task (that would turn it back on).
        private static bool RunEntryDisabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
                return k != null && IsDisabledMark(k.GetValue(AppInfo.Name) as byte[]);
        }

        /// StartupApproved values start with an even byte (2, 6) when enabled and an odd one (3, 7) when disabled.
        internal static bool IsDisabledMark(byte[] mark)
        {
            return mark != null && mark.Length > 0 && (mark[0] & 1) == 1;
        }

        internal static string ExeOfCommandLine(string commandLine)
        {
            string s = (commandLine ?? "").Trim();
            if (s.StartsWith("\"")) { int end = s.IndexOf('"', 1); return end > 0 ? s.Substring(1, end - 1) : s.Trim('"'); }
            int space = s.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
            return space > 0 ? s.Substring(0, space + 4) : s;
        }

        private static bool SamePath(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// Shows a small toast (bottom of the screen) instead of a Windows balloon tip.
        private void Notify(string text, WinKit.ToastKind kind = WinKit.ToastKind.Info)
        {
            if (!cfg.Notifications || gameReason != null) return;   // never pop up over a game
            string title = kind == WinKit.ToastKind.Success ? L.T("Done") : kind == WinKit.ToastKind.Warning ? L.T("Heads up") : AppInfo.Name;
            WinKit.Toast.Show(title, text, kind);
        }

        protected override void ExitThreadCore()
        {
            if (settings != null && !settings.IsDisposed) settings.Close();
            foreach (var id in hotkeyActions.Keys) N.UnregisterHotKey(hk.Handle, id);
            if (winEventHook != IntPtr.Zero) N.UnhookWinEvent(winEventHook);
            StopFeatures();
            tray.Visible = false;
            tray.Dispose();
            overlay.Dispose();
            hk.Dispose();
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // build helper: WinZones.exe --make-icon <path.ico>
            if (args.Length == 2 && args[0] == "--make-icon") { IconArt.WriteIco(args[1]); return; }
            // store helper: WinZones.exe --make-store-assets <folder>  (MSIX logos)
            if (args.Length == 2 && args[0] == "--make-store-assets") { IconArt.WriteStoreAssets(args[1]); return; }

            // started by the updater: WinZones.exe --after-update <previous version>
            string updatedFrom = args.Length == 2 && args[0] == "--after-update" ? args[1] : null;

            // remote control: WinZones.exe --workspace "Coding" | --arrange | --pause | ...  (handled by the running app)
            string command = CliCommand(args);
            if (command != null && CommandWindow.Send(command)) return;

            using (var mutex = new Mutex(false, "WinZones.SingleInstance"))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "WinZones.ShowSettings"))
            using (var quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "WinZones.Quit"))   // set by the installer
            {
                // after an update, wait for the old version to exit instead of handing over to it
                if (!AcquireInstance(mutex, updatedFrom != null ? 20000 : 0))
                {
                    // started at sign-in but already running (say, from both the Run list and the task): stay quiet
                    if (Array.Exists(args, a => string.Equals(a, LogonTask.AutostartArg, StringComparison.OrdinalIgnoreCase))) return;
                    showSignal.Set();   // already running: ask that instance to open its settings window
                    return;
                }
                try
                {
                    try { N.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }  // per-monitor DPI aware v2
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Updater.Cleanup();
                    SyncInstalledVersion();
                    var app = new App(updatedFrom);
                    if (command != null) app.RunCommandLater(command, 1500);   // e.g. a workspace to restore at sign-in
                    var ui = SynchronizationContext.Current;
                    ThreadPool.RegisterWaitForSingleObject(showSignal, (state, timedOut) =>
                    {
                        if (ui != null) ui.Post(_ => app.ShowSettings(null), null);
                    }, null, -1, false);
                    ThreadPool.RegisterWaitForSingleObject(quitSignal, (state, timedOut) =>
                    {
                        if (ui != null) ui.Post(_ => app.ExitThread(), null);
                    }, null, -1, true);
                    Application.Run(app);
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        /// Maps command-line switches to commands for the running app; null when there are none.
        internal static string CliCommand(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant(), next = i + 1 < args.Length ? args[i + 1] : "";
                switch (a)
                {
                    case "--workspace": return next.Length > 0 ? "workspace:" + next : null;
                    case "--save-workspace": return "save-workspace:" + next;
                    case "--arrange": return "arrange";
                    case "--apply-rules": return "apply-rules";
                    case "--pause": return "pause";
                    case "--resume": return "resume";
                    case "--toggle-pause": return "toggle-pause";
                    case "--settings": return "settings";
                }
            }
            return null;
        }

        /// After an in-app update, keeps the version shown in Settings > Apps > Installed apps current
        /// (only when this exe is the copy the installer put there).
        private static void SyncInstalledVersion()
        {
#if !STORE
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Name, true))
                {
                    if (k == null) return;
                    string loc = k.GetValue("InstallLocation") as string;
                    string here = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                    if (loc == null || !string.Equals(loc.TrimEnd('\\'), here.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
                    if ((k.GetValue("DisplayVersion") as string) != AppInfo.Version) k.SetValue("DisplayVersion", AppInfo.Version);
                }
            }
            catch { }
#endif
        }

        /// Takes the single-instance lock, waiting up to `waitMs` (an exiting instance counts as released).
        internal static bool AcquireInstance(Mutex mutex, int waitMs)
        {
            try { return mutex.WaitOne(waitMs, false); }
            catch (AbandonedMutexException) { return true; }
        }
    }
}
