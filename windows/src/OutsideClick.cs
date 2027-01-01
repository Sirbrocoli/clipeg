// A click anywhere but on the line puts it away, so what it covers can be used at once. A line that came down by
// itself never has the keyboard, so Windows does not say when something else is clicked: a low-level mouse hook
// does, on the shortcuts' own thread (KeyHook), and only while the line is down.
using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace CliPeg
{
    static class OutsideClick
    {
        /// The window clicked, on the thread that called Watch.
        public static event Action<IntPtr> Pressed;

        delegate IntPtr Proc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        const int WH_MOUSE_LL = 14, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204;
        const uint GA_ROOT = 2;

        static IntPtr hook;
        static IntPtr pressedOn; // the window the left button went down on, until it comes up
        static Proc proc;      // kept, or the collector frees what Windows calls
        static Dispatcher ui;

        public static void Watch(bool on)
        {
            ui = Dispatcher.CurrentDispatcher;
            KeyHook.OnKeys(() =>
            {
                if (on == (hook != IntPtr.Zero)) return;
                if (!on) { UnhookWindowsHookEx(hook); hook = pressedOn = IntPtr.Zero; return; }
                proc = proc ?? Callback;
                hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) Log.Write("click", "hook refused: " + Marshal.GetLastWin32Error());
            });
        }

        static void Tell(IntPtr window) => ui.BeginInvoke((Action)(() => Pressed?.Invoke(window)));

        /// Kept short: every move of the mouse passes here while the line is down.
        static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            int msg = (int)wParam;
            if (code >= 0 && (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONUP || msg == WM_RBUTTONDOWN))
            {
                // Between the cards the line is clear, and the window behind it is the one found.
                var root = GetAncestor(WindowFromPoint(Marshal.PtrToStructure<Native.POINT>(lParam)), GA_ROOT);
                // Looked up as the button goes down, for a menu is gone once it comes up; but told only then: a file
                // may be on its way from File Explorer to the line, and dropped on it, the line stays.
                if (msg == WM_LBUTTONDOWN) pressedOn = root;
                else if (msg == WM_RBUTTONDOWN) Tell(root);
                else if (pressedOn != IntPtr.Zero)
                {
                    var from = pressedOn; pressedOn = IntPtr.Zero;
                    if (!Native.IsOurs(root) || Native.IsOurs(from)) Tell(from);
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }
    }
}
