// Settings in %LOCALAPPDATA%\CliPeg\settings.json. Starting with Windows is the Run key in HKCU.
using System;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CliPeg
{
    class Settings
    {
        // Compressing
        public string Level { get; set; } = "normal";        // light, normal, strong
        public long PausedUntil { get; set; }                // ticks; 0 = not paused, -1 = until turned back on
        // What hangs
        public bool Screenshots { get; set; } = true;        // clipboard pictures (Win+Shift+S, Print Screen) and the Screenshots folder
        public bool CopyScreenshot { get; set; } = true;     // the smaller picture goes back on the clipboard
        public bool HangText { get; set; }
        public bool HangLinks { get; set; }
        public bool AskedCopy { get; set; }
        // The line
        public int Keep { get; set; }                        // photos kept; 0 = as many as fit
        public int KeepDays { get; set; }                    // 0 = always
        public int Size { get; set; } = 1;                   // 0 small, 1 medium, 2 large
        public int Appearance { get; set; }                  // 0 as Windows says, 1 light, 2 dark, 3 light from 7:00 to 19:00
        public string Icon { get; set; } = "mark";
        public bool IconPicked { get; set; }                 // chosen in the menu; until then CliPeg's mark, from 0.2.4
        public bool HangFiles { get; set; } = true;          // files copied in File Explorer hang where they are
        public bool NewestRight { get; set; }                // the line was turned round to the Mac's order (0.2.2)
        public bool RevealAtTop { get; set; }                // the pointer resting at the top edge of the screen
        public int RevealDelay { get; set; } = 1;            // 0..3: short .. very long
        public bool ShowOnNew { get; set; } = true;
        public uint HotMods { get; set; } = Native.MOD_WIN | Native.MOD_SHIFT;
        public uint HotKey { get; set; } = 0x57;             // W
        // Windows
        public bool ExplorerMenu { get; set; } = true;
        public bool First { get; set; } = true;

        public static Settings S { get; private set; } = new Settings();
        /// Where a settings.json that could not be read was moved.
        public static string SetAsideFile;
        /// Held open by another program and not moved: not written over this run.
        public static bool Frozen;
        static string File => Path.Combine(App.Home, "settings.json");

        public static void Load()
        {
            if (!Line.ReadSaved(File, t => new JavaScriptSerializer().Deserialize<Settings>(t), out var read, out SetAsideFile, out Frozen))
                S = Recovered();
            else if (read != null)
                S = read;
            // Icons left as they came get the colour one, which reads on any taskbar.
            S.Icon = "mark"; // from 0.2.4 the tray shows CliPeg's mark only
        }

        /// In place of settings that could not be read. Kept aside, not written over; the first-run
        /// questions are not asked again, and the saved line, already in the Mac's order, is not turned round.
        public static Settings Recovered() => new Settings { First = false, AskedCopy = true, NewestRight = true };

        public static void Save()
        {
            if (Frozen) return;
            try
            {
                var tmp = File + ".tmp";
                System.IO.File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(S));
                if (System.IO.File.Exists(File)) System.IO.File.Replace(tmp, File, null); else System.IO.File.Move(tmp, File);
            }
            catch (Exception e)
            {
                App.Trouble("save-settings", Strings.L("CliPeg could not save its records") + "\n" + Strings.L("The disk may be full. What you see now is unchanged."), "settings: " + e);
            }
        }

        public static OptimiseLevel LevelNow =>
            S.Level == "light" ? OptimiseLevel.Light : S.Level == "strong" ? OptimiseLevel.Strong : OptimiseLevel.Normal;

        public static bool Paused
        {
            get
            {
                if (S.PausedUntil == 0) return false;
                if (S.PausedUntil > 0 && DateTime.Now.Ticks > S.PausedUntil) { S.PausedUntil = 0; Save(); return false; }
                return true;
            }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool StartWithWindows
        {
            get { try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("CliPeg") != null; } catch { return false; } }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                        if (value) k.SetValue("CliPeg", "\"" + App.Exe + "\" --background"); else k.DeleteValue("CliPeg", false);
                }
                // A group policy or a security program may keep the key closed. The menu's tick reads
                // the key itself, so it shows what is really set.
                catch (Exception e) { Log.Write("startup", e); App.Say(Strings.L("Could not change the login setting")); }
            }
        }
    }
}
