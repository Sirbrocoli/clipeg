// A shortcut with the Windows key. Windows keeps most Win+letter combinations for itself, so RegisterHotKey
// refuses them; a low-level keyboard hook sees the keys first instead. The letter is swallowed, and a key
// nobody uses is sent with it, so letting go of Win afterwards does not open Start (as PowerToys does).
using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace CliPeg
{
    static class KeyHook
    {
        /// +1 for the shortcut, -1 for the key just left of it (Win+Shift+Q beside Win+Shift+W).
        public static event Action<int> Pressed;
        // While the shortcut is held to choose a card (LineWindow.StartPick): ← and → move, Esc lets go. Swallowed, or Win+Shift+← would move a window to another screen.
        public static volatile bool Picking;
        public static event Action<int> Step;
        public static event Action Cancel;

        delegate IntPtr Proc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        // The union's largest member is MOUSEINPUT, so the keyboard part is padded to its size.
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public KEYBDINPUT ki; public uint pad1, pad2; }

        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        const uint LLKHF_INJECTED = 0x10, KEYEVENTF_KEYUP = 2;
        const ushort Unused = 0xE8;

        static IntPtr hook;
        static Proc proc;      // kept, or the collector frees what Windows calls
        static uint mods, key, pair;
        static uint down;      // the key held down of the two, 0 for none
        static Dispatcher ui;

        public static bool IsOn => hook != IntPtr.Zero;

        /// Watches for the shortcut. False if Windows would not install the hook.
        public static bool Set(uint modifiers, uint vk)
        {
            mods = modifiers & (Native.MOD_ALT | Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_WIN);
            key = vk;
            pair = LeftOf(vk);
            ui = Dispatcher.CurrentDispatcher;
            if (hook == IntPtr.Zero)
            {
                proc = Callback;
                hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) Log.Write("hotkey", "hook refused: " + Marshal.GetLastWin32Error());
            }
            return hook != IntPtr.Zero;
        }

        public static void Clear()
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
            down = 0;
        }

        /// Kept short: Windows drops a hook that takes too long.
        static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = (int)wParam;
                bool ours = k.vkCode == key || (pair != 0 && k.vkCode == pair);
                if (Picking && (k.flags & LLKHF_INJECTED) == 0 && !ours && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYUP))
                {
                    int step = k.vkCode == 0x25 ? -1 : k.vkCode == 0x27 ? 1 : 0;
                    bool esc = k.vkCode == 0x1B;
                    if (step != 0 || esc)
                    {
                        if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                            ui.BeginInvoke((Action)(() => { if (esc) Cancel?.Invoke(); else Step?.Invoke(step); }));
                        return (IntPtr)1;
                    }
                }
                if (ours && (k.flags & LLKHF_INJECTED) == 0)
                {
                    if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && Held() == mods)
                    {
                        if (down != k.vkCode)
                        {
                            down = k.vkCode;
                            int step = k.vkCode == key ? 1 : -1;
                            if ((mods & Native.MOD_WIN) != 0) Tap(Unused);
                            ui.BeginInvoke((Action)(() => Pressed?.Invoke(step)));
                        }
                        return (IntPtr)1;
                    }
                    if ((msg == WM_KEYUP || msg == WM_SYSKEYUP) && down == k.vkCode) { down = 0; return (IntPtr)1; }
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        static readonly uint[][] Rows =
        {
            new uint[] { 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x30, 0xBD, 0xBB },
            new uint[] { 0x51, 0x57, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F, 0x50, 0xDB, 0xDD },
            new uint[] { 0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C, 0xBA, 0xDE },
            new uint[] { 0x5A, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x4D, 0xBC, 0xBE, 0xBF },
        };

        /// The key just left of this one on the keyboard: Q for W, 1 for 2. 0 at the left end of a row or off the rows.
        public static uint LeftOf(uint vk)
        {
            foreach (var row in Rows)
            {
                int i = Array.IndexOf(row, vk);
                if (i > 0) return row[i - 1];
            }
            return 0;
        }

        public static uint Held()
        {
            uint m = 0;
            if (Down(0x10)) m |= Native.MOD_SHIFT;
            if (Down(0x11)) m |= Native.MOD_CONTROL;
            if (Down(0x12)) m |= Native.MOD_ALT;
            if (Down(0x5B) || Down(0x5C)) m |= Native.MOD_WIN;
            return m;
        }

        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        static void Tap(ushort vk)
        {
            var size = Marshal.SizeOf(typeof(INPUT));
            var inputs = new[]
            {
                new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk } },
                new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } },
            };
            SendInput(2, inputs, size);
        }
    }
}
