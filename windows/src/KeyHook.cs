// A shortcut with the Windows key. Windows keeps most Win+letter combinations for itself, so RegisterHotKey
// refuses them; a low-level keyboard hook sees the keys first instead. The letter is swallowed, and a key
// nobody uses is sent with it, so letting go of Win afterwards does not open Start (as PowerToys does).
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace CliPeg
{
    static class KeyHook
    {
        /// Which shortcut: Main, Pair (the key just left of it, Win+Shift+Q beside Win+Shift+W), Search or Clear.
        public static event Action<int> Pressed;
        public const int Main = 1, Pair = 2, Search = 3, Clear = 4;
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
        /// Replaced whole when it changes: the callback reads it.
        static volatile (uint mods, uint key, int id)[] binds = new (uint, uint, int)[0];
        static uint down;      // the key held down of the two, 0 for none
        static Dispatcher ui;
        // Its own thread, which does nothing else. Windows takes a hook away without a word when its thread answers
        // late a few times, and the thread that draws the line does: the shortcut was then dead until a restart.
        static Dispatcher keys;

        public static bool IsOn => hook != IntPtr.Zero;

        const uint AllMods = Native.MOD_ALT | Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_WIN;

        /// Watches for one more shortcut. False if it is taken by another of these, or Windows would not install the hook.
        public static bool Set(uint modifiers, uint vk, int id = Main)
        {
            uint mods = modifiers & AllMods;
            if (Array.Exists(binds, b => b.mods == mods && b.key == vk)) return false;
            ui = Dispatcher.CurrentDispatcher;
            if (hook == IntPtr.Zero) OnKeys(Install);
            if (hook == IntPtr.Zero) return false;
            var more = new (uint, uint, int)[binds.Length + 1];
            Array.Copy(binds, more, binds.Length);
            more[binds.Length] = (mods, vk, id);
            binds = more;
            return true;
        }

        public static void Stop()
        {
            binds = new (uint, uint, int)[0];
            if (hook != IntPtr.Zero) OnKeys(() => { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; });
            down = 0;
        }

        /// Put in again, in case Windows took it away: it does not say so. Not in the middle of a shortcut.
        public static void Renew()
        {
            if (hook == IntPtr.Zero || Picking || Held() != 0) return;
            keys.BeginInvoke((Action)(() =>
            {
                if (hook == IntPtr.Zero) return;
                var old = hook;
                Install();
                if (hook == IntPtr.Zero) hook = old; else UnhookWindowsHookEx(old);
                down = 0;
            }));
        }

        static void Install()
        {
            proc = proc ?? Callback;
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) Log.Write("hotkey", "hook refused: " + Marshal.GetLastWin32Error());
        }

        /// A hook is called on the thread that installed it, and is taken out there too.
        internal static void OnKeys(Action a)
        {
            if (keys == null)
                using (var ready = new ManualResetEventSlim())
                {
                    var t = new Thread(() => { keys = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "keys", Priority = ThreadPriority.Highest };
                    t.SetApartmentState(ApartmentState.STA);
                    t.Start();
                    ready.Wait();
                }
            keys.Invoke(a);
        }

        /// Kept short: Windows drops a hook that takes too long.
        static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                Seen++;
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = (int)wParam;
                var set = binds;
                bool ours = Array.Exists(set, b => b.id <= Pair && b.key == k.vkCode);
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
                if ((k.flags & LLKHF_INJECTED) == 0 && Array.Exists(set, b => b.key == k.vkCode))
                {
                    uint mods = Held();
                    int at = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN ? Array.FindIndex(set, b => b.key == k.vkCode && b.mods == mods) : -1;
                    if (at >= 0)
                    {
                        if (down != k.vkCode)
                        {
                            down = k.vkCode;
                            int id = set[at].id;
                            if ((mods & Native.MOD_WIN) != 0) Tap(Unused);
                            ui.BeginInvoke((Action)(() => Pressed?.Invoke(id)));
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

        /// How many keys the hook has been shown, for the self-test: none, and Windows took it away.
        internal static volatile int Seen;

        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        internal static void Tap(ushort vk)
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
