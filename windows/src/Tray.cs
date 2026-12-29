// The notification-area icon (Shell_NotifyIcon, version 4) on a hidden window of CliPeg's own. The same
// window takes the global shortcut, clipboard changes and messages from a second CliPeg (Explorer's
// «Compress with CliPeg» starts one per file and it hands the files over here).
using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace CliPeg
{
    class Tray : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID, uFlags, uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);

        const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
        const int Callback = Native.WM_APP + 1;
        public const string WindowTitle = "CliPeg.MessageWindow";

        public readonly HwndSource Window;
        readonly uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        System.Drawing.Icon icon;
        string tip = "CliPeg";
        bool added;

        public event Action Click, Menu, ClipboardChanged, ThemeChanged;
        /// The hot key's id: KeyHook.Main, Pair, Search or Clear.
        public event Action<int> Hotkey;
        public event Action<string> Message;

        public Tray()
        {
            var p = new HwndSourceParameters(WindowTitle) { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = Native.WS_EX_TOOLWINDOW };
            Window = new HwndSource(p);
            Window.AddHook(Hook);
            Native.AddClipboardFormatListener(Window.Handle);
        }

        public IntPtr Handle => Window.Handle;

        [StructLayout(LayoutKind.Sequential)] struct NOTIFYICONIDENTIFIER { public int cbSize; public IntPtr hWnd; public uint uID; public Guid guidItem; }
        [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out Native.RECT r);
        /// Where the icon is on the screen, in pixels; hidden behind the arrow, where the arrow is.
        public Native.RECT? IconRect()
        {
            var id = new NOTIFYICONIDENTIFIER { cbSize = Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)), hWnd = Window.Handle, uID = 1 };
            return added && Shell_NotifyIconGetRect(ref id, out var r) == 0 ? r : (Native.RECT?)null;
        }

        NOTIFYICONDATA Data() => new NOTIFYICONDATA { cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)), hWnd = Window.Handle, uID = 1, szTip = "", szInfo = "", szInfoTitle = "" };

        public void Show(System.Drawing.Icon newIcon, string newTip)
        {
            var old = icon;
            icon = newIcon; tip = newTip ?? tip;
            var d = Data();
            d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
            d.uCallbackMessage = Callback;
            d.hIcon = icon.Handle;
            d.szTip = Cut(tip, 127);
            if (!added)
            {
                added = Shell_NotifyIcon(NIM_ADD, ref d);
                d.uVersion = 4;
                Shell_NotifyIcon(NIM_SETVERSION, ref d);
            }
            else Shell_NotifyIcon(NIM_MODIFY, ref d);
            if (old != null && old != icon) old.Dispose();
        }

        public void Tip(string text)
        {
            tip = text;
            if (!added) return;
            var d = Data();
            d.uFlags = NIF_TIP | NIF_SHOWTIP;
            d.szTip = Cut(text, 127);
            Shell_NotifyIcon(NIM_MODIFY, ref d);
        }

        /// A notification (a toast on Windows 10 and 11).
        /// CliPeg's own notice above the notification area, whole and never cut, as on the Mac.
        public void Notify(string title, string text, NoticeKind kind = NoticeKind.Failed)
        {
            if (!added) return;
            NoticeWindow.Show(kind, title, text);
        }

        static string Cut(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n - 1) + "…";

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Callback)
            {
                int ev = (int)((long)l & 0xFFFF);
                if (ev == Native.NIN_SELECT || ev == Native.NIN_KEYSELECT) Click?.Invoke();
                else if (ev == Native.WM_CONTEXTMENU) Menu?.Invoke();
                handled = true;
            }
            else if (msg == Native.WM_HOTKEY) { Hotkey?.Invoke((int)(long)w); handled = true; }
            else if (msg == Native.WM_CLIPBOARDUPDATE) { ClipboardChanged?.Invoke(); handled = true; }
            else if (msg == Native.WM_COPYDATA)
            {
                try
                {
                    var cds = Marshal.PtrToStructure<Native.COPYDATASTRUCT>(l);
                    var text = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2);
                    var m = Message;
                    Window.Dispatcher.BeginInvoke((Action)(() => m?.Invoke(text)));
                }
                catch (Exception e)
                {
                    // Not read: the sender hears so, rather than a success.
                    Log.Write("message", e.Message);
                    handled = true;
                    return IntPtr.Zero;
                }
                handled = true;
                return new IntPtr(1);
            }
            else if (msg == Native.WM_SETTINGCHANGE) ThemeChanged?.Invoke();
            else if (msg == taskbarCreated && taskbarCreated != 0) { added = false; if (icon != null) Show(icon, tip); } // Explorer restarted
            return IntPtr.Zero;
        }

        /// Sends text to the CliPeg already running. False if there is none.
        public static bool Send(string text, string window = WindowTitle)
        {
            var h = Native.FindWindow(null, window);
            if (h == IntPtr.Zero) return false;
            Native.AllowSetForegroundWindow(-1); // ASFW_ANY: it may bring its own window forward
            var p = Marshal.StringToHGlobalUni(text);
            try
            {
                var cds = new Native.COPYDATASTRUCT { dwData = new IntPtr(1), cbData = (text.Length + 1) * 2, lpData = p };
                // A CliPeg that hangs answers nothing: after 3 seconds the sender says so rather than hang too.
                return Native.SendMessageTimeout(h, Native.WM_COPYDATA, IntPtr.Zero, ref cds, Native.SMTO_ABORTIFHUNG, 3000, out var answer) != IntPtr.Zero
                    && answer != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public void Dispose()
        {
            if (added) { var d = Data(); Shell_NotifyIcon(NIM_DELETE, ref d); added = false; }
            Native.RemoveClipboardFormatListener(Window.Handle);
            Window.Dispose();
        }
    }
}
