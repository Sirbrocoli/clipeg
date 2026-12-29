// What Windows itself offers for a file or a window: its thumbnail, «Open with», the share sheet, which virtual
// desktop is in front, and where the tray icon is.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using static CliPeg.Strings;

namespace CliPeg
{
    static class Shell
    {
        // ---------- Thumbnails: the picture File Explorer shows for a recording, a PDF, a document ----------
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        /// Null when Windows has no picture of the file, only its kind's icon.
        public static BitmapSource Thumbnail(string path, int pixels)
        {
            IShellItemImageFactory f = null; IntPtr h = IntPtr.Zero;
            try
            {
                var id = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out f) != 0 || f == null) return null;
                const int THUMBNAILONLY = 8, BIGGERSIZEOK = 1;
                if (f.GetImage(new SIZE { cx = pixels, cy = pixels }, THUMBNAILONLY | BIGGERSIZEOK, out h) != 0 || h == IntPtr.Zero) return null;
                var b = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                b.Freeze();
                return b;
            }
            catch (Exception e) { Log.Write("thumbnail", Path.GetFileName(path) + ": " + e.Message); return null; }
            finally { if (h != IntPtr.Zero) DeleteObject(h); if (f != null) Marshal.ReleaseComObject(f); }
        }

        /// The picture itself where this PC can draw it, else Windows' thumbnail of the file. Any thread.
        public static BitmapSource Large(string path, int pixels)
        {
            if (Optimiser.IsPicture(path))
                try
                {
                    int w, h;
                    using (var s = File.OpenRead(path)) { var d = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]; w = d.PixelWidth; h = d.PixelHeight; }
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    b.UriSource = new Uri(path);
                    if (Math.Max(w, h) > pixels) { if (w >= h) b.DecodePixelWidth = pixels; else b.DecodePixelHeight = pixels; }
                    b.EndInit(); b.Freeze();
                    return b;
                }
                catch (Exception e) { Log.Write("picture", Path.GetFileName(path) + ": " + e.Message); }
            return Thumbnail(path, Math.Min(pixels, 1024));
        }

        // ---------- Open with ----------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OPENASINFO { public string file, cls; public int flags; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHOpenWithDialog(IntPtr owner, ref OPENASINFO info);
        /// Windows' own list of the apps that open the file, and any other.
        public static void OpenWith(IntPtr owner, string path)
        {
            const int HIDE_REGISTRATION = 0x20, EXEC = 4;
            var i = new OPENASINFO { file = path, flags = EXEC | HIDE_REGISTRATION };
            int hr = SHOpenWithDialog(owner, ref i);
            if (hr != 0 && hr != unchecked((int)0x800704C7)) { Log.Write("open with", "0x" + hr.ToString("X8")); App.Say(L("Could not open it") + "\n" + Path.GetFileName(path)); }
        }

        // ---------- Virtual desktops ----------
        /// The virtual desktop in front, or null where Windows does not say.
        public static string CurrentDesktop()
        {
            const string at = @"Software\Microsoft\Windows\CurrentVersion\Explorer\";
            foreach (var key in new[] { at + "VirtualDesktops", at + @"SessionInfo\" + System.Diagnostics.Process.GetCurrentProcess().SessionId + @"\VirtualDesktops" })
                try { using (var k = Registry.CurrentUser.OpenSubKey(key)) if (k?.GetValue("CurrentVirtualDesktop") is byte[] b && b.Length == 16) return new Guid(b).ToString(); }
                catch { }
            return null;
        }

        // ---------- Share ----------
        [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDataTransferManagerInterop
        {
            IntPtr GetForWindow(IntPtr window, ref Guid riid);
            void ShowShareUIForWindow(IntPtr window);
        }
        static Window anchor;
        static DispatcherTimer anchorTimer;

        /// Windows' share sheet: nearby devices, mail and the apps that take files. Windows does the sending.
        public static void Share(List<Item> items, Point centre)
        {
            try
            {
                anchor?.Close();
                // The sheet belongs to a window, and the line goes up: a clear one of a single point stands in.
                anchor = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true, Width = 1, Height = 1, WindowStartupLocation = WindowStartupLocation.Manual, Left = centre.X, Top = centre.Y };
                anchor.Show(); anchor.Activate();
                var h = new WindowInteropHelper(anchor).Handle;
                Native.ToolWindow(h);
                var factory = (IDataTransferManagerInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
                var riid = new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c");
                var p = factory.GetForWindow(h, ref riid);
                var manager = (DataTransferManager)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                var paths = items.Where(i => i.HasPath && File.Exists(i.Path)).Select(i => i.Path).ToList();
                var text = string.Join("\n\n", items.Where(i => i.Type == "text").Select(i => i.Text));
                var link = items.Count == 1 && items[0].Type == "link" ? items[0].Text : null;
                manager.DataRequested += async (s, e) =>
                {
                    var wait = e.Request.GetDeferral();
                    try
                    {
                        var d = e.Request.Data;
                        d.Properties.Title = paths.Count > 0 ? Path.GetFileName(paths[0]) : link ?? AppName;
                        if (paths.Count > 0)
                        {
                            var files = new List<IStorageItem>();
                            foreach (var f in paths) files.Add(await StorageFile.GetFileFromPathAsync(f));
                            d.SetStorageItems(files);
                        }
                        else if (link != null && Uri.TryCreate(link, UriKind.Absolute, out var u)) d.SetWebLink(u);
                        else d.SetText(link ?? text);
                    }
                    catch (Exception x) { Log.Write("share", x.Message); }
                    finally { wait.Complete(); }
                };
                factory.ShowShareUIForWindow(h);
                anchorTimer?.Stop();
                anchorTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
                anchorTimer.Tick += (s, e) => { anchorTimer.Stop(); anchor?.Close(); anchor = null; };
                anchorTimer.Start();
            }
            catch (Exception e)
            {
                Log.Write("share", e.ToString());
                anchor?.Close(); anchor = null;
                App.Say(L("Could not share"));
            }
        }
    }
}
