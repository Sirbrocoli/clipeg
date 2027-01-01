// Windows API that WPF does not wrap: the notification area, global shortcut, clipboard
// listener, DWM window backdrops, task dialogs, known folders.
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CliPeg
{
    static class Native
    {
        public const int WM_HOTKEY = 0x0312, WM_CLIPBOARDUPDATE = 0x031D, WM_COPYDATA = 0x004A, WM_SETTINGCHANGE = 0x001A,
            WM_CONTEXTMENU = 0x007B, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_NULL = 0, WM_APP = 0x8000,
            WM_DPICHANGED = 0x02E0, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        public const int NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401, NIN_BALLOONUSERCLICK = 0x0405;
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
        public const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x40000;

        // ---- Shortcut ----
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

        /// Resting in the tray: collect what .NET no longer holds and hand the pages back to Windows.
        /// Task Manager's "Memory" drops; what is needed again comes back from the page file or the exe.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        /// To the Recycle Bin, with no window of any kind: no question, no progress, no error box.
        public static bool Recycle(string path)
        {
            const uint FO_DELETE = 3;
            const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;
            var op = new SHFILEOPSTRUCT { wFunc = FO_DELETE, pFrom = System.IO.Path.GetFullPath(path) + "\0\0", fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI };
            try { return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted && !System.IO.File.Exists(path) && !System.IO.Directory.Exists(path); }
            catch (Exception e) { Log.Write("recycle", e.Message); return false; }
        }

        public static void GiveBackMemory()
        {
            try
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);

        // ---- Clipboard ----
        [DllImport("user32.dll", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        public static bool IsOurs(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id; }
        /// The program that filled the clipboard, in small letters; null when no window owns it.
        public static string ClipboardOwner()
        {
            var h = GetClipboardOwner();
            if (h == IntPtr.Zero) return null;
            GetWindowThreadProcessId(h, out var pid);
            try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) return p.ProcessName.ToLowerInvariant(); } catch { return "?"; }
        }

        // ---- Windows ----
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO info);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        /// Up out of Alt+Tab and the taskbar, like the line.
        public static void ToolWindow(IntPtr h) =>
            SetWindowLong(h, GWL_EXSTYLE, (GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);

        /// The monitor under the pointer: its whole area and the part not under the taskbar, in pixels.
        public static (RECT screen, RECT work, uint dpi) MonitorAtPointer()
        {
            GetCursorPos(out var p);
            var m = MonitorFromPoint(p, 2); // MONITOR_DEFAULTTONEAREST
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(m, ref info);
            uint dpi = 96;
            try { GetDpiForMonitor(m, 0, out dpi, out _); } catch { }
            return (info.rcMonitor, info.rcWork, dpi);
        }

        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        public static bool WindowRect(IntPtr h, out RECT r) => GetWindowRect(h, out r);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);

        /// A mouse button is held (dragging, selecting).
        public static bool MouseButtons => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

        /// A game, a video or a slide show fills this screen: the line is not brought down over it.
        public static bool FullScreenAppInFront(RECT screen)
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero || h == GetShellWindow() || h == GetDesktopWindow()) return false;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            var c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
            if (!GetWindowRect(h, out var r)) return false;
            // A maximized window with a title bar, over a taskbar that hides itself, is not full screen.
            const int GWL_STYLE = -16, WS_CAPTION = 0xC00000;
            if ((GetWindowLong(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;
            return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
        }

        // ---- DWM: Windows 11 corners and backdrops, dark title bars ----
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int l, r, t, b; }

        public static int Build => Environment.OSVersion.Version.Build;
        public static bool Windows11 => Build >= 22000;

        // ---- Left out of screenshots ----
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        /// Windows 10 2004. Before it the same call leaves a black box in the picture, so it is not made there.
        public static bool CanLeaveOut => Build >= 19041;
        /// This window is on the screen but not in screenshots, recordings or screen sharing: what is behind it shows.
        public static bool LeaveOutOfCaptures(IntPtr h, bool on)
        {
            if (!CanLeaveOut || h == IntPtr.Zero) return false;
            if (SetWindowDisplayAffinity(h, on ? 0x11u : 0u)) return true; // WDA_EXCLUDEFROMCAPTURE, WDA_NONE
            Log.Write("capture", "SetWindowDisplayAffinity " + on + ": error " + Marshal.GetLastWin32Error());
            return false;
        }

        /// Acrylic and Mica set by attribute (Windows 11 22H2).
        public static bool Backdrops => Build >= 22621;

        static int Dwm(IntPtr h, int attr, int v) { try { return DwmSetWindowAttribute(h, attr, ref v, 4); } catch { return -1; } }
        public static void RoundCorners(IntPtr h) => Dwm(h, 33, 2);                     // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
        public static void DarkFrame(IntPtr h, bool dark) => Dwm(h, 20, dark ? 1 : 0);  // DWMWA_USE_IMMERSIVE_DARK_MODE
        /// 2 Mica, 3 Acrylic (a passing window, like a flyout). True when Windows took it.
        public static bool Backdrop(IntPtr h, int kind)
        {
            if (!Backdrops) return false;
            var m = new MARGINS { l = -1, r = -1, t = -1, b = -1 };
            try { DwmExtendFrameIntoClientArea(h, ref m); } catch { return false; }
            return Dwm(h, 38, kind) == 0; // DWMWA_SYSTEMBACKDROP_TYPE
        }

        // ---- Known folders ----
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        public static readonly Guid Screenshots = new Guid("b7bede81-df94-4682-a7d8-57a52620b86f");
        public static readonly Guid Pictures = new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB");
        public static readonly Guid Videos = new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
        public static readonly Guid AppCaptures = new Guid("EDC0FE71-98D8-4F4A-B920-C8DC133CB165");
        public static readonly Guid SendTo = new Guid("8983036C-27C0-404B-8F08-102D10DCFD74");
        public static string KnownFolder(Guid id)
        {
            try
            {
                if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
                var s = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                return s;
            }
            catch { return null; }
        }

        // ---- Shell ----
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr ILCreateFromPathW(string path);
        [DllImport("shell32.dll")] static extern void ILFree(IntPtr pidl);

        /// File Explorer with the file selected (in a window already showing its folder, if there is one).
        public static void ShowInExplorer(string path)
        {
            var pidl = ILCreateFromPathW(path);
            if (pidl == IntPtr.Zero) return;
            try { SHOpenFolderAndSelectItems(pidl, 0, null, 0); } finally { ILFree(pidl); }
        }

        // ---- NTFS streams: the mark on a file CliPeg made ----
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool DeleteFile(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string from, string to, uint flags);

        /// Moves a file over another in one step: there is always one whole file under that name.
        public static void MoveOver(string from, string to)
        {
            const uint REPLACE_EXISTING = 1, WRITE_THROUGH = 8;
            if (!MoveFileExW(from, to, REPLACE_EXISTING | WRITE_THROUGH))
                throw new System.IO.IOException("Could not replace " + to, new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        }

        [DllImport("kernel32.dll")] static extern bool WriteFile(IntPtr h, byte[] buf, int n, out int written, IntPtr overlapped);
        static readonly IntPtr Invalid = new IntPtr(-1);

        public static bool StreamExists(string path, string stream)
        {
            var h = CreateFileW(path + ":" + stream, 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero); // GENERIC_READ, OPEN_EXISTING
            if (h == Invalid) return false;
            CloseHandle(h);
            return true;
        }

        public static void WriteStream(string path, string stream, string text)
        {
            var h = CreateFileW(path + ":" + stream, 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero); // GENERIC_WRITE, CREATE_ALWAYS
            if (h == Invalid) return; // FAT USB stick: no streams, nothing to mark
            var b = Encoding.UTF8.GetBytes(text);
            WriteFile(h, b, b.Length, out _, IntPtr.Zero);
            CloseHandle(h);
        }
    }
}
