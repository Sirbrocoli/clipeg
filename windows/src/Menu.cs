// Right-click menus are Windows' own popup menus (Win32 TrackPopupMenuEx): rounded and with today's
// spacing on Windows 11, the Windows 10 look on 10. Not WinForms' ContextMenuStrip, which draws an
// Office 2003 menu of its own.
// Dark mode follows Settings > Personalization > Colors > app mode, through uxtheme's unnamed
// functions (Windows 10 1809 and later; without them menus stay light).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CliPeg
{
    class MenuItem
    {
        public string Text;
        public Action Act;
        public bool Checked, Radio, Disabled;
        public List<MenuItem> Items; // a submenu
        public bool IsLine => Text == null && Items == null;
    }

    static class Menu
    {
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr m, uint flags, UIntPtr id, string text);
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
        [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr m, uint flags, int x, int y, IntPtr owner, IntPtr tpm);
        [DllImport("user32.dll")] static extern bool CheckMenuRadioItem(IntPtr m, uint first, uint last, uint check, uint flags);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
        [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr h, bool allow);

        const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800, MF_BYCOMMAND = 0;
        const uint TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80, TPM_BOTTOMALIGN = 0x20;

        public static MenuItem Item(string text, Action act, bool check = false, bool disabled = false) => new MenuItem { Text = text, Act = act, Checked = check, Disabled = disabled };
        public static MenuItem Choice(string text, bool on, Action act) => new MenuItem { Text = text, Act = act, Checked = on, Radio = true };
        public static MenuItem Sub(string text, params MenuItem[] items) => new MenuItem { Text = text, Items = new List<MenuItem>(items) };
        public static MenuItem Sub(string text, List<MenuItem> items) => new MenuItem { Text = text, Items = items };
        public static MenuItem Line() => new MenuItem();
        /// A greyed title over the items that follow, like the Mac's section headers.
        public static MenuItem Header(string text) => new MenuItem { Text = text, Disabled = true };

        /// Dark: CliPeg's own choice, else app mode in Settings > Personalization > Colors.
        public static bool Dark
        {
            get
            {
                switch (Settings.S.Appearance)
                {
                    case 1: return false;
                    case 2: return true;
                    case 3: return !IsDay(DateTime.Now);
                }
                try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return (k?.GetValue("AppsUseLightTheme") as int?) == 0; }
                catch { return false; }
            }
        }

        /// Light from 7:00 until 19:00.
        public static bool IsDay(DateTime t) => t.Hour >= 7 && t.Hour < 19;

        static bool? last;
        public static void Theme(IntPtr owner)
        {
            if (Native.Build < 17763) return;
            bool dark = Dark;
            try
            {
                if (owner != IntPtr.Zero) AllowDarkModeForWindow(owner, dark);
                if (last != dark)
                {
                    // 1809 takes a bool here; 1903 and later a mode: 2 force dark, 3 force light.
                    SetPreferredAppMode(Native.Build < 18362 ? (dark ? 1 : 0) : (dark ? 2 : 3));
                    FlushMenuThemes();
                    last = dark;
                }
            }
            catch { } // not there on this Windows: a light menu
        }

        /// Shows the menu at a point on screen (pixels) and runs what was picked.
        /// The owner is brought forward first, or a click outside would not close the menu.
        public static void Show(IntPtr owner, IEnumerable<MenuItem> items, int x, int y, bool above = false)
        {
            Theme(owner);
            var actions = new List<Action>();
            var handles = new List<IntPtr>();
            var menu = Build(items, actions, handles);
            Native.SetForegroundWindow(owner);
            int picked = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY | (above ? TPM_BOTTOMALIGN : 0), x, y, owner, IntPtr.Zero);
            Native.PostMessage(owner, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero); // so it does not open again at once (Microsoft's advice)
            DestroyMenu(menu); // destroys the submenus with it
            if (picked > 0 && picked <= actions.Count)
            {
                // What the item does failed: said, not swallowed.
                try { actions[picked - 1]?.Invoke(); }
                catch (Exception e) { Log.Write("menu", e); App.Say(Strings.L("Win: Could not do that") + "\n" + e.Message); }
            }
        }

        public static void ShowAtPointer(IntPtr owner, IEnumerable<MenuItem> items)
        {
            Native.GetCursorPos(out var p);
            Show(owner, items, p.X, p.Y);
        }

        static IntPtr Build(IEnumerable<MenuItem> items, List<Action> actions, List<IntPtr> handles)
        {
            var m = CreatePopupMenu();
            handles.Add(m);
            foreach (var i in items)
            {
                if (i == null) continue;
                if (i.IsLine) { AppendMenuW(m, MF_SEPARATOR, UIntPtr.Zero, null); continue; }
                if (i.Items != null)
                {
                    var sub = Build(i.Items, actions, handles);
                    AppendMenuW(m, MF_POPUP | (i.Disabled || i.Items.Count == 0 ? MF_GRAYED : 0), (UIntPtr)(ulong)sub.ToInt64(), i.Text);
                    continue;
                }
                actions.Add(i.Act);
                uint id = (uint)actions.Count;
                AppendMenuW(m, MF_STRING | (i.Checked && !i.Radio ? MF_CHECKED : 0) | (i.Disabled ? MF_GRAYED : 0), (UIntPtr)id, i.Text);
                if (i.Radio && i.Checked) CheckMenuRadioItem(m, id, id, id, MF_BYCOMMAND);
            }
            return m;
        }
    }
}
