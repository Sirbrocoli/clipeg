// What comes to hang:
//  - pictures put on the clipboard: Win+Shift+S, Print Screen, «Copy image» in any app
//    saved as CliPeg's own file in its Line folder. Other apps' files (the Screenshots folder, the Snipping
//    Tool's temporary PNG) are never watched, compressed or deleted: a capture saved only as a file
//    (Win+Print Screen) does not hang.
//  - text and links you copy, when asked for
// Nothing is taken from a password manager or a password field: apps mark those copies
// (ExcludeClipboardContentFromMonitorProcessing, CanIncludeInClipboardHistory = 0), and they are left alone.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    static class Clip
    {
        public static uint Ours; // the sequence number of CliPeg's own last copy

        static T Retry<T>(Func<T> f, T fallback)
        {
            for (int i = 0; i < 5; i++)
            {
                try { return f(); }
                catch (System.Runtime.InteropServices.COMException) { Thread.Sleep(40); } // another app has the clipboard open
                catch (Exception e) { Log.Write("clipboard", e.Message); return fallback; }
            }
            // Held all along: a remote desktop or a clipboard manager.
            Log.Write("clipboard", "busy: another program kept the clipboard open");
            return fallback;
        }

        /// Files copied in File Explorer or another app, or null.
        public static List<string> Files()
        {
            return Retry(() =>
            {
                if (!Clipboard.ContainsFileDropList()) return null;
                var list = Clipboard.GetFileDropList().Cast<string>().ToList();
                return list.Count > 0 ? list : null;
            }, null);
        }

        /// A picture file on the clipboard three ways: as a picture (chat apps, Paint, Office),
        /// as PNG (keeps transparency) and as the file (File Explorer, mail, upload boxes).
        public static bool CopyFile(string path)
        {
            return Retry(() =>
            {
                var d = new DataObject();
                var files = new StringCollection { path };
                d.SetFileDropList(files);
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".webp")
                {
                    var bytes = File.ReadAllBytes(path);
                    try
                    {
                        var img = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                        d.SetImage(img);
                        if (ext == ".png") d.SetData("PNG", new MemoryStream(bytes));
                    }
                    catch { } // no codec (WebP without its extension): the file alone
                }
                Clipboard.SetDataObject(d, true);
                Ours = Native.GetClipboardSequenceNumber();
                return true;
            }, false);
        }

        public static bool CopyText(string text)
        {
            return Retry(() => { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true); Ours = Native.GetClipboardSequenceNumber(); return true; }, false);
        }

        public static bool CopyFiles(IEnumerable<string> paths)
        {
            return Retry(() =>
            {
                var c = new StringCollection(); c.AddRange(paths.ToArray());
                var d = new DataObject(); d.SetFileDropList(c);
                Clipboard.SetDataObject(d, true);
                Ours = Native.GetClipboardSequenceNumber();
                return true;
            }, false);
        }

        static readonly uint exclude = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        static readonly uint history = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        static readonly uint ignore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");

        /// A copy an app asked others to leave alone: passwords and the like.
        public static bool Private()
        {
            if (Native.IsClipboardFormatAvailable(exclude) || Native.IsClipboardFormatAvailable(ignore)) return true;
            if (!Native.IsClipboardFormatAvailable(history)) return false;
            return Retry(() =>
            {
                if (Clipboard.GetData("CanIncludeInClipboardHistory") is MemoryStream s && s.Length >= 4)
                {
                    var b = new byte[4]; s.Read(b, 0, 4);
                    return BitConverter.ToInt32(b, 0) == 0;
                }
                return false;
            }, true);
        }

        /// The picture on the clipboard as PNG bytes, or null.
        /// With files: true, also when the picture comes with files, as a snip from Windows 11's
        /// Snipping Tool does (the picture plus its temporary PNG).
        public static byte[] Picture(bool files = false)
        {
            return Retry(() =>
            {
                var d = Clipboard.GetDataObject();
                if (d == null) return null;
                if (!files && d.GetDataPresent(DataFormats.FileDrop)) return null; // files copied in File Explorer are not pictures to hang
                if (d.GetDataPresent("PNG") && d.GetData("PNG") is MemoryStream png) return png.ToArray();
                if (!Clipboard.ContainsImage()) return null;
                var img = Clipboard.GetImage();
                if (img == null) return null;
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(img));
                using (var m = new MemoryStream()) { enc.Save(m); return m.ToArray(); }
            }, null);
        }

        /// A picture is there as well as the files: a snip, not a copy in File Explorer.
        public static bool HasPicture() => Retry(() =>
        {
            var d = Clipboard.GetDataObject();
            return d != null && (d.GetDataPresent("PNG") || d.GetDataPresent(DataFormats.Bitmap) || d.GetDataPresent(DataFormats.Dib));
        }, false);

        /// A snip, not files: a picture comes with them, and every one of them is a picture.
        public static bool IsSnip(bool hasPicture, IList<string> files) =>
            hasPicture && files != null && files.Count > 0 && files.All(Optimiser.IsPicture);

        /// A file in a temporary folder: the Snipping Tool's PNG, an app's scratch copy. Never hung.
        public static bool Temporary(string path, string temp = null, string local = null)
        {
            try
            {
                temp = temp ?? Path.GetTempPath();
                local = local ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Capture.Ours(path, temp) || Capture.Ours(path, Path.Combine(local, "Packages")) || Capture.Ours(path, Path.Combine(local, "Temp"));
            }
            catch { return false; }
        }

        public static string Text() => Retry(() => Clipboard.ContainsText() ? Clipboard.GetText() : null, null);
    }

    class Capture
    {
        readonly Dispatcher ui;
        readonly DispatcherTimer settle;
        public event Action<Item> Hung;

        public Capture(Dispatcher ui)
        {
            this.ui = ui;
            settle = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Normal, (s, e) => { ((DispatcherTimer)s).Stop(); ReadClipboard(); }, ui);
            settle.Stop();
        }

        /// WM_CLIPBOARDUPDATE: apps put several formats one after another, so wait a moment.
        public void ClipboardChanged()
        {
            if (Native.GetClipboardSequenceNumber() == Clip.Ours) return;
            settle.Stop(); settle.Start();
        }

        void ReadClipboard()
        {
            uint seq = Native.GetClipboardSequenceNumber();
            if (seq == Clip.Ours) return;
            var s = Settings.S;
            if (!s.Screenshots && !s.HangText && !s.HangLinks && !s.HangFiles) return;
            if (Clip.Private()) return;
            // Files copied in File Explorer hang where they are, and are never compressed on their own.
            // A snip from the Snipping Tool brings its temporary PNG as a file as well as the picture:
            // only the picture hangs. Files in temporary folders never hang.
            var files = Clip.Files()?.Where(f => !Clip.Temporary(f)).ToList();
            if (files != null && files.Count == 0) files = null;
            bool picture = Clip.HasPicture();
            if (picture && (files == null || Clip.IsSnip(true, files)))
            {
                if (!s.Screenshots) return;
                var snip = Clip.Picture(files: true);
                if (snip != null) HangPicture(snip, seq);
                return;
            }
            if (files != null)
            {
                if (s.HangFiles) HangFiles(files);
                return;
            }
            if (s.Screenshots)
            {
                var png = Clip.Picture();
                if (png != null) { HangPicture(png, seq); return; }
            }
            var text = Clip.Text();
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (Line.Items.LastOrDefault() is Item top && !top.IsImage && top.Text == text) return;
            bool link = !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");
            if (link ? !s.HangLinks : !s.HangText) return;
            // As on the Mac: a card holds up to 100,000 characters whole, never a cut-off part.
            if (text.Length > MaxChars)
            {
                App.Trouble("too-large", L("Something copied was too large to hang") + "\n" + L("Win: Up to 100,000 characters of text."), "text of " + text.Length + " characters");
                return;
            }
            var item = new Item { Type = link ? "link" : "text", Text = text };
            Line.Hang(item);
            Hung?.Invoke(item);
        }

        public const int MaxChars = 100_000, MaxFiles = 20;

        /// Files from elsewhere: the card points at each, up to 20 from one copy.
        public void HangFiles(IEnumerable<string> paths)
        {
            Item last = null;
            var there = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (there.Count > MaxFiles)
            {
                Log.Write("files", there.Count + " copied, the first " + MaxFiles + " hang");
                App.Say(F("Only the first %d files were hung", MaxFiles));
            }
            foreach (var p in there.Take(MaxFiles))
            {
                if (Line.Find(p) != null) continue;
                var item = new Item { Type = "file", Path = p };
                if (Optimiser.IsPicture(p)) Measure(item);
                Line.Hang(item);
                last = item;
            }
            if (last != null) Hung?.Invoke(last);
        }

        static (int w, int h) Size(byte[] png)
        {
            try
            {
                var d = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                return (d.Frames[0].PixelWidth, d.Frames[0].PixelHeight);
            }
            catch { return (0, 0); }
        }

        void HangPicture(byte[] png, uint seq)
        {
            var (pw, ph) = Size(png);
            bool again = Again(png, DateTime.Now);
            Log.Write("shot", "clipboard picture " + pw + "x" + ph + (again ? " = the same picture again, not hung" : " hangs"));
            if (again) return;
            string path;
            try
            {
                Directory.CreateDirectory(Line.Folder);
                path = Optimiser.Unique(Path.Combine(Line.Folder, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ".png"));
                File.WriteAllBytes(path, png);
            }
            catch (Exception e)
            {
                App.Trouble("save-copied", L("What you copied could not be hung") + "\n" + L("The disk may be full. What you see now is unchanged."), "shot: " + e.Message);
                return;
            }
            var item = new Item { Path = path, Owned = true };
            Measure(item);
            Line.Hang(item);
            Hung?.Invoke(item);
            Compress(item, seq);
        }

        static void Measure(Item i)
        {
            try
            {
                using (var f = File.OpenRead(i.Path))
                {
                    var d = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    i.Width = d.Frames[0].PixelWidth; i.Height = d.Frames[0].PixelHeight;
                }
            }
            catch { }
        }

        /// Compresses what just hung, unless paused. With «copy each screenshot», the smaller file
        /// takes the picture's place on the clipboard, if nothing else was copied meanwhile.
        public void Compress(Item item, uint seq = 0)
        {
            Ocr.Read(item, ui);
            if (Settings.Paused || !item.Owned || !Ours(item.Path, Line.Folder)) return;
            item.Compressing = true;
            Line.Touch();
            var level = Settings.LevelNow;
            var path = item.Path;
            item.Progress = null;
            var job = new Job(fraction => ui.BeginInvoke((Action)(() => { if (item.Compressing) Line.Progress(item, fraction); })));
            item.Job = job;
            Optimiser.Live.Post(() =>
            {
                var r = job.Run(() => Optimiser.Safely(path, () => Optimiser.Optimise(path, level)));
                ui.BeginInvoke((Action)(() =>
                {
                    item.Compressing = false;
                    item.Progress = null;
                    if (item.Job == job) item.Job = null;
                    if (!Line.Items.Contains(item)) return;
                    // Stopped: as it was, with nothing to say.
                    if (job.Cancelled && !r.Changed) { Line.Touch(); return; }
                    if (string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Result = r;
                        if (r.Changed) item.Path = r.Out;
                        if (r.Changed && seq != 0 && Settings.S.CopyScreenshot && Native.GetClipboardSequenceNumber() == seq) Clip.CopyFile(item.Path);
                    }
                    Line.Touch();
                }));
            });
        }

        public static string ScreenshotsFolder
        {
            get
            {
                var s = Native.KnownFolder(Native.Screenshots);
                if (s != null && Directory.Exists(s)) return s;
                var p = Native.KnownFolder(Native.Pictures);
                return p == null ? null : Path.Combine(p, "Screenshots");
            }
        }

        /// Only CliPeg's own files are ever compressed or deleted: those it wrote into its Line folder.
        public static bool Ours(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            try
            {
                var f = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
                return Path.GetFullPath(path).StartsWith(f, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // The same picture again within 10 seconds (one snip can change the clipboard twice) hangs once.
        static byte[] lastHash; static DateTime lastAt;
        public static bool Again(byte[] png, DateTime now)
        {
            byte[] h; using (var sha = System.Security.Cryptography.SHA1.Create()) h = sha.ComputeHash(png);
            bool again = lastHash != null && (now - lastAt).TotalSeconds < 10 && h.SequenceEqual(lastHash);
            lastHash = h; lastAt = now;
            return again;
        }
    }
}
