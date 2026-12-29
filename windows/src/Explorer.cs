// «Hang on CliPeg» and «Compress with CliPeg» in File Explorer: on the right-click menu of pictures, recordings, GIFs, PDFs and
// folders (Windows 11 shows it under «Show more options»), and in «Send to». Only for this user (HKCU),
// so no administrator is needed. Also the Start menu shortcut.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CliPeg
{
    static class Explorer
    {
        const string Verb = "CliPeg.Compress", HangVerb = "CliPeg.Hang";
        static readonly string[] Types = { ".png", ".jpg", ".jpeg", ".heic", ".heif", ".mov", ".mp4", ".m4v", ".gif", ".pdf" };
        static readonly string[] HangTypes = Types.Concat(new[] { ".webp", ".bmp", ".tif", ".tiff" }).ToArray();

        /// Each item: its key in the registry, its words and what it runs.
        static IEnumerable<(string key, string label, string command)> Items()
        {
            foreach (var t in HangTypes) yield return (@"Software\Classes\SystemFileAssociations\" + t + @"\shell\" + HangVerb, Strings.L("Hang on CliPeg"), "\"" + App.Exe + "\" --hang \"%1\"");
            foreach (var key in Types.Select(t => @"Software\Classes\SystemFileAssociations\" + t + @"\shell\" + Verb).Concat(new[] { @"Software\Classes\Directory\shell\" + Verb }))
                yield return (key, Strings.L("Compress with CliPeg"), "\"" + App.Exe + "\" --compress \"%1\"");
        }

        /// Whether the right-click item is really there, with this copy of CliPeg behind it: what the menu's tick shows.
        public static bool IsOn()
        {
            try
            {
                return Items().All(i => { using (var k = Registry.CurrentUser.OpenSubKey(i.key + @"\command")) return k?.GetValue("") as string == i.command; });
            }
            catch (Exception e) { Log.Write("explorer", e); return false; }
        }

        /// False when Windows would not let it be written (a group policy, a security program).
        public static bool Register(bool on)
        {
            try
            {
                var label = Strings.L("Compress with CliPeg");
                foreach (var (key, words, command) in Items())
                {
                    if (!on) { Registry.CurrentUser.DeleteSubKeyTree(key, false); continue; }
                    using (var k = Registry.CurrentUser.CreateSubKey(key))
                    {
                        k.SetValue("", words);
                        k.SetValue("MUIVerb", words);
                        k.SetValue("Icon", "\"" + App.Exe + "\",0");
                        k.SetValue("MultiSelectModel", "Player");
                        using (var c = k.CreateSubKey("command")) c.SetValue("", command);
                    }
                }
                // «Send to» is extra: the right-click menu is what the tick says, so a failed shortcut is only logged.
                try
                {
                    var sendTo = Native.KnownFolder(Native.SendTo);
                    if (sendTo != null)
                    {
                        var lnk = Path.Combine(sendTo, label + ".lnk");
                        foreach (var old in Directory.GetFiles(sendTo, "*.lnk").Where(f => string.Equals(Target(f), App.Exe, StringComparison.OrdinalIgnoreCase))) try { File.Delete(old); } catch { }
                        if (on) Shortcut(lnk, App.Exe, "--compress");
                    }
                }
                catch (Exception e) { Log.Write("sendto", e); }
                Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
                return true;
            }
            catch (Exception e) { Log.Write("explorer", e); return false; }
        }

        /// CliPeg in the Start menu, named in Windows' language.
        public static void StartMenu()
        {
            try
            {
                var dir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                foreach (var old in Directory.GetFiles(dir, "*.lnk").Where(f => string.Equals(Target(f), App.Exe, StringComparison.OrdinalIgnoreCase))) try { File.Delete(old); } catch { }
                Shortcut(Path.Combine(dir, Strings.AppName + ".lnk"), App.Exe, "");
            }
            catch (Exception e) { Log.Write("startmenu", e); }
        }

        static void Shortcut(string lnkPath, string target, string args)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t), lnk = null;
            try
            {
                lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
                var lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { App.Home });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            finally
            {
                if (lnk != null) Marshal.FinalReleaseComObject(lnk);
                Marshal.FinalReleaseComObject(sh);
            }
        }

        internal static string Target(string lnkPath)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t), lnk = null;
            try
            {
                lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
                return lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) as string;
            }
            catch { return null; }
            finally
            {
                if (lnk != null) Marshal.FinalReleaseComObject(lnk);
                Marshal.FinalReleaseComObject(sh);
            }
        }
    }
}
