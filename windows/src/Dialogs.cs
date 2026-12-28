// Questions and file pickers with Windows 10 and 11's own parts:
//  - TaskDialog (Common Controls 6), not MessageBox
//  - IFileOpenDialog (the Explorer-style picker, folders too), not the old OpenFileDialog or FolderBrowserDialog
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CliPeg
{
    static class Dialogs
    {
        // ---------------- Task dialog ----------------
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct TASKDIALOGCONFIG
        {
            public uint cbSize;
            public IntPtr hwndParent, hInstance;
            public int dwFlags, dwCommonButtons;
            public IntPtr pszWindowTitle, hMainIcon, pszMainInstruction, pszContent;
            public uint cButtons;
            public IntPtr pButtons;
            public int nDefaultButton;
            public uint cRadioButtons;
            public IntPtr pRadioButtons;
            public int nDefaultRadioButton;
            public IntPtr pszVerificationText, pszExpandedInformation, pszExpandedControlText, pszCollapsedControlText, hFooterIcon, pszFooter, pfCallback, lpCallbackData;
            public uint cxWidth;
        }
        [DllImport("comctl32.dll", CharSet = CharSet.Unicode, EntryPoint = "TaskDialogIndirect")]
        static extern int TaskDialogIndirect(ref TASKDIALOGCONFIG config, out int button, IntPtr radio, IntPtr verify);

        const int TDF_USE_HICON_MAIN = 0x2, TDF_ALLOW_DIALOG_CANCELLATION = 0x8, TDF_SIZE_TO_CONTENT = 0x1000000;
        static IntPtr iconHandle;

        /// Asks with the given buttons, the first the default. Returns the index picked, or -1 for Esc or the close box.
        public static int Ask(IntPtr owner, string title, string text, params string[] buttons)
        {
            var strings = new List<IntPtr>();
            IntPtr S(string s) { if (s == null) return IntPtr.Zero; var p = Marshal.StringToHGlobalUni(s); strings.Add(p); return p; }
            int size = 4 + IntPtr.Size; // TASKDIALOG_BUTTON, packed: int id + text pointer
            var block = Marshal.AllocHGlobal(size * Math.Max(1, buttons.Length));
            try
            {
                for (int i = 0; i < buttons.Length; i++)
                {
                    Marshal.WriteInt32(block, i * size, 100 + i);
                    Marshal.WriteIntPtr(block, i * size + 4, S(buttons[i]));
                }
                if (iconHandle == IntPtr.Zero) try { iconHandle = TrayIcons.AppIcon(32).Handle; } catch { }
                var c = new TASKDIALOGCONFIG
                {
                    cbSize = (uint)Marshal.SizeOf(typeof(TASKDIALOGCONFIG)),
                    hwndParent = owner,
                    dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_SIZE_TO_CONTENT | (iconHandle != IntPtr.Zero ? TDF_USE_HICON_MAIN : 0),
                    pszWindowTitle = S(Strings.AppName),
                    hMainIcon = iconHandle,
                    pszMainInstruction = S(title),
                    pszContent = S(text),
                    cButtons = (uint)buttons.Length,
                    pButtons = block,
                    nDefaultButton = 100,
                };
                if (owner != IntPtr.Zero) Native.SetForegroundWindow(owner);
                int hr = TaskDialogIndirect(ref c, out int picked, IntPtr.Zero, IntPtr.Zero);
                if (hr != 0) { CouldNotShow("dialog: 0x" + hr.ToString("X8")); return -1; }
                return picked >= 100 && picked < 100 + buttons.Length ? picked - 100 : -1;
            }
            catch (Exception e) { CouldNotShow("dialog: " + e); return -1; }
            finally
            {
                Marshal.FreeHGlobal(block);
                foreach (var p in strings) Marshal.FreeHGlobal(p);
            }
        }

        public static void Tell(IntPtr owner, string title, string text) => Ask(owner, title, text, Strings.L("OK"));

        // ---------------- File picker ----------------
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogClass { }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct COMDLG_FILTERSPEC { [MarshalAs(UnmanagedType.LPWStr)] public string pszName; [MarshalAs(UnmanagedType.LPWStr)] public string pszSpec; }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int where);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
            void GetResults(out IShellItemArray items);
            void GetSelectedItems(out IShellItemArray items);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }

        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
            void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
            void GetAttributes(int flags, uint mask, out uint attributes);
            void GetCount(out uint count);
            void GetItemAt(uint index, out IShellItem item);
            void EnumItems(out IntPtr items);
        }

        const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_ALLOWMULTISELECT = 0x200, FOS_PATHMUSTEXIST = 0x800, FOS_FILEMUSTEXIST = 0x1000;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        /// Files (or folders) picked, or an empty list.
        public static List<string> Pick(IntPtr owner, string title, bool folders, string okLabel = null)
        {
            var found = new List<string>();
            IFileOpenDialog d = null;
            try
            {
                d = (IFileOpenDialog)new FileOpenDialogClass();
                d.SetOptions(FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_ALLOWMULTISELECT | (folders ? FOS_PICKFOLDERS : FOS_FILEMUSTEXIST));
                d.SetTitle(title);
                if (okLabel != null) d.SetOkButtonLabel(okLabel);
                if (!folders)
                {
                    var all = string.Join(";", Optimiser.Patterns);
                    d.SetFileTypes(1, new[] { new COMDLG_FILTERSPEC { pszName = Strings.L("Pictures, recordings, GIFs and PDFs; folders with everything inside them").Split(';')[0], pszSpec = all } });
                }
                int shown = d.Show(owner);
                if (shown == unchecked((int)0x800704C7)) return found; // cancelled
                if (shown != 0) { CouldNotShow("picker: 0x" + shown.ToString("X8")); return found; }
                d.GetResults(out var items);
                items.GetCount(out uint n);
                for (uint i = 0; i < n; i++)
                {
                    items.GetItemAt(i, out var item);
                    item.GetDisplayName(SIGDN_FILESYSPATH, out var path);
                    if (!string.IsNullOrEmpty(path)) found.Add(path);
                    Marshal.ReleaseComObject(item);
                }
                Marshal.ReleaseComObject(items);
            }
            catch (Exception e) { CouldNotShow("picker: " + e); }
            finally { if (d != null) Marshal.ReleaseComObject(d); }
            return found;
        }

        /// The window did not come up: said, rather than nothing happening.
        static void CouldNotShow(string detail)
        {
            Log.Write("dialog", detail);
            App.Say(Strings.L("Win: A window could not open"));
        }
    }
}
