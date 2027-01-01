// What comes to hang:
//  - pictures put on the clipboard: Win+Shift+S, Print Screen, «Copy image» in any app
//    saved as CliPeg's own file in its Line folder, compressed there, and a screenshot then moved to the folder
//    chosen for them, if any
//  - screen recordings Windows saved, and new pictures in the folders chosen to watch (Watch.cs). Those files are
//    other apps': the card points at them and CliPeg never changes or deletes them. A recording hangs smaller, as
//    a copy of CliPeg's own.
//    A GIF, WebP or JPEG copied from a web page hangs as itself, not as the PNG the browser made (CopiedImage.cs)
//  - text and links you copy, when asked for
// Nothing is taken from a password manager or a password field: apps mark those copies
// (ExcludeClipboardContentFromMonitorProcessing, CanIncludeInClipboardHistory = 0), and they are left alone, unless
// «Passwords» is on: then the text hangs hidden for a moment, in memory only.
//  - what a phone sends through Phone Link: the same, but it may mark a picture as not for the history, or give
//    only a temporary file. No password is a picture, so those hang. What does not hang is written to the log:
//    why, from which program and the names of its formats, never what it holds
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
                    bool moves = (ext == ".gif" || ext == ".webp") && CopiedImage.Measure(bytes)?.frames > 1;
                    // As a picture it would be its first frame, and stop: a moving one goes as the file.
                    if (moves) { if (ext == ".gif") d.SetData("GIF", new MemoryStream(bytes)); }
                    else try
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

        /// A password again, marked as its manager marked it, so no clipboard history keeps it.
        public static bool CopySecret(string text)
        {
            return Retry(() =>
            {
                var d = new DataObject(DataFormats.UnicodeText, text);
                d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
                d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
                d.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(d, true);
                Ours = Native.GetClipboardSequenceNumber();
                return true;
            }, false);
        }

        /// A password: text on its own, marked private, and short, as a password is.
        public static string SecretText()
        {
            var text = Retry(() => Clipboard.ContainsText() && !Clipboard.ContainsFileDropList() && !Clipboard.ContainsImage() ? Clipboard.GetText() : null, null);
            return string.IsNullOrWhiteSpace(text) || text.Length > 1000 ? null : text;
        }

        static readonly string[] shooters = { "screenclippinghost", "snippingtool", "screensketch", "csrss", "gamebar", "sharex", "greenshot", "lightshot", "picpick", "alcapture", "snagiteditor", "snagit32", "flameshot" };

        /// A picture of the screen rather than one copied in an app: a snip brings its PNG along, Print Screen has no
        /// owner, and the screenshot programs are known by name. One from a web page brings its HTML.
        public static bool IsScreenshot(IList<string> files)
        {
            if (Native.IsClipboardFormatAvailable(html)) return false;
            if (files != null && files.Count > 0) return true;
            var owner = Native.ClipboardOwner();
            return owner == null || shooters.Contains(owner);
        }
        static readonly uint html = Native.RegisterClipboardFormat("HTML Format");

        static readonly uint exclude = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        static readonly uint history = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
        static readonly uint ignore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");

        /// Not for any program that watches the clipboard, whatever it is.
        public static bool Excluded() => Native.IsClipboardFormatAvailable(exclude) || Native.IsClipboardFormatAvailable(ignore);

        /// Phone Link and the Windows parts that work with it.
        public static bool FromPhone(string owner) => owner != null && (owner.Contains("phone") || owner.Contains("crossdevice"));

        /// Marked copies are left alone, but for a picture: one only kept out of the history, or any from the phone.
        public static bool LeaveAlone(bool marked, bool excluded, bool picture, bool phone) => marked && !(picture && (phone || !excluded));

        static readonly string[] encoded = { "image/png", "image/jpeg", "image/jpg", "JFIF", "image/webp", "image/gif", "GIF", "FileContents" };
        /// A picture given only as the bytes of its file, told by those bytes; null when there is none.
        public static byte[] Encoded() => Retry(() =>
        {
            var d = Clipboard.GetDataObject();
            if (d == null) return null;
            foreach (var f in encoded)
            {
                if (!d.GetDataPresent(f, false)) continue;
                try { if (d.GetData(f, false) is MemoryStream m && m.Length <= CopiedImage.MaxBytes && m.ToArray() is var b && Ext(b) != null) return b; }
                catch (Exception e) when (!(e is System.Runtime.InteropServices.COMException)) { Log.Write("clipboard", f + ": " + e.Message); }
            }
            return null;
        }, null);

        /// "png", "jpg", "gif" or "webp" by the first bytes; null for anything else.
        public static string Ext(byte[] b) =>
            b != null && b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G' ? "png" : CopiedImage.Kind(b);

        /// The names of what the clipboard holds, for the log.
        public static string Formats() => Retry(() => string.Join(", ", (Clipboard.GetDataObject()?.GetFormats(false) ?? new string[0]).Take(30)), "?");

        /// A copy an app asked others to leave alone: passwords and the like.
        public static bool Private()
        {
            if (Excluded()) return true;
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

        /// The HTML copy, with its header: a picture's web address when a browser copied it.
        public static string Html() => Retry(() => Clipboard.GetData(DataFormats.Html) as string, null);

        /// The page's address as Chromium browsers put it.
        public static byte[] Source() => Retry(() => (Clipboard.GetData("Chromium internal source URL") as MemoryStream)?.ToArray(), null);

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
            settle.Stop(); settle.Interval = TimeSpan.FromMilliseconds(150); settle.Start();
        }

        // Some programs say what they have before it is there (a picture still on its way from the phone):
        // the same copy is looked at again, for about three seconds.
        uint triedSeq; int tries;
        bool Later()
        {
            if (++tries > 8) return false;
            settle.Stop(); settle.Interval = TimeSpan.FromMilliseconds(350); settle.Start();
            return true;
        }

        static bool saidText;
        static void Missed(string why, string owner) => Log.Write("clipboard", "not hung: " + why + " · from " + (owner ?? "no window") + " · " + Clip.Formats());

        internal void ReadClipboard()
        {
            uint seq = Native.GetClipboardSequenceNumber();
            if (seq == Clip.Ours) return;
            var s = Settings.S;
            if (!s.Screenshots && !s.Images && !s.HangText && !s.HangLinks && !s.HangFiles && s.PasswordSeconds == 0) return;
            if (seq != triedSeq) { triedSeq = seq; tries = 0; }
            var owner = Native.ClipboardOwner();
            bool phone = Clip.FromPhone(owner);
            // Files copied in File Explorer hang where they are, and are never compressed on their own.
            // A snip from the Snipping Tool brings its temporary PNG as a file as well as the picture:
            // only the picture hangs. Files in temporary folders never hang; a picture that comes as nothing else hangs
            // as a copy of it.
            var all = Clip.Files();
            var files = all?.Where(f => !Clip.Temporary(f)).ToList();
            if (files != null && files.Count == 0) files = null;
            bool picture = Clip.HasPicture();
            var loose = !picture && files == null && all != null && all.All(Optimiser.IsPicture) ? all : null;
            if (Clip.LeaveAlone(Clip.Private(), Clip.Excluded(), picture || loose != null, phone))
            {
                if (s.PasswordSeconds > 0) HangSecret(Clip.SecretText(), s.PasswordSeconds);
                else Missed("marked as private", owner);
                return;
            }
            if (picture && (files == null || Clip.IsSnip(true, files)))
            {
                bool shot = !phone && Clip.IsScreenshot(all);
                if (!(shot ? s.Screenshots : s.Images)) { Missed("pictures are turned off", owner); return; }
                var snip = Clip.Picture(files: true);
                if (snip != null) HangCopied(snip, seq, shot);
                else if (!Later()) Missed("the picture could not be read", owner);
                return;
            }
            if (loose != null)
            {
                if (!s.Images) { Missed("pictures are turned off", owner); return; }
                // The picture itself may follow its file.
                if (tries < 2 && Later()) return;
                int hung = 0;
                foreach (var f in loose.Take(MaxFiles))
                {
                    try
                    {
                        if (new FileInfo(f).Length > CopiedImage.MaxBytes) continue;
                        var b = File.ReadAllBytes(f);
                        if (b.Length == 0) continue;
                        HangPicture(b, loose.Count == 1 ? seq : 0, Clip.Ext(b) ?? Path.GetExtension(f).TrimStart('.').ToLowerInvariant());
                        hung++;
                    }
                    catch (Exception e) { Log.Write("clipboard", "temporary picture: " + e.GetType().Name); }
                }
                if (hung == 0 && !Later()) Missed("its temporary file could not be read", owner);
                return;
            }
            if (files != null)
            {
                if (s.HangFiles) HangFiles(files);
                return;
            }
            if (all != null) { Missed("only temporary files", owner); return; }
            var text = Clip.Text();
            if (string.IsNullOrWhiteSpace(text))
            {
                var raw = Clip.Encoded();
                if (raw != null)
                {
                    if (s.Images) HangPicture(raw, seq, Clip.Ext(raw)); else Missed("pictures are turned off", owner);
                    return;
                }
                if (Clip.Formats().Length > 0 && !Later()) Missed("nothing CliPeg can read", owner);
                return;
            }
            text = text.Trim();
            if (Line.Items.LastOrDefault() is Item top && !top.IsImage && top.Text == text) return;
            bool link = !text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");
            if (link ? !s.HangLinks : !s.HangText)
            {
                // Every copy would fill the log: once a run, and each from the phone.
                if (phone || !saidText) { saidText = true; Missed((link ? "links" : "text") + " turned off", owner); }
                return;
            }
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

        /// Hidden, in memory only, and off the line by itself. One already hanging keeps its own time.
        public void HangSecret(string text, int seconds)
        {
            if (text == null || Line.Items.Any(i => i.Secret == text)) return;
            var item = new Item { Type = "secret", Secret = text, Text = "••••••••" };
            Line.Hang(item);
            Hung?.Invoke(item);
            var t = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromSeconds(seconds) };
            t.Tick += (s, e) => { t.Stop(); if (Line.Items.Contains(item)) Line.TakeDown(item); item.Secret = ""; };
            t.Start();
        }

        // ---------- Folders ----------
        readonly List<FolderWatch> watches = new List<FolderWatch>();
        FolderWatch[] recordings = new FolderWatch[0];
        public bool CannotRead(string folder) => watches.Any(w => w.Unreadable && string.Equals(w.Folder, folder, StringComparison.OrdinalIgnoreCase));

        /// The folders in the settings now, and Windows' own for recordings while screenshots are handled.
        public void Watch()
        {
            foreach (var w in watches.Concat(recordings)) w.Dispose();
            watches.Clear();
            foreach (var f in Settings.S.Folders.Take(Settings.MaxFolders)) watches.Add(new FolderWatch(f, FolderWatch.Picture, HangWatched, ui));
            if (!Settings.S.Screenshots) { recordings = new FolderWatch[0]; return; }
            var videos = Native.KnownFolder(Native.Videos);
            var captures = Native.KnownFolder(Native.AppCaptures);
            var there = new List<string>();
            if (videos != null && Directory.Exists(videos)) there.Add(videos);
            if (captures != null && Directory.Exists(captures) && !(videos != null && Ours(captures, videos))) there.Add(captures);
            recordings = there.Select(f => new FolderWatch(f, p => FolderWatch.Recording(p, captures), HangRecording, ui, deep: true, quiet: true)).ToArray();
        }

        public void Close() { foreach (var w in watches.Concat(recordings)) w.Dispose(); watches.Clear(); recordings = new FolderWatch[0]; }

        /// A new picture in a watched folder: the card points at it.
        internal void HangWatched(string path)
        {
            if (Line.Find(path) != null) return;
            var item = new Item { Type = "file", Path = path };
            Measure(item);
            // A screenshot program that saves a file and copies it too: it hangs already, from the clipboard.
            if (Line.Items.Any(i => i.IsImage && i.Owned && DateTime.Now.Ticks - i.Added < TimeSpan.FromSeconds(30).Ticks && Alike(i, item))) { Log.Write("watch", "the same picture as one copied just now, not hung"); return; }
            Line.Hang(item);
            Hung?.Invoke(item);
        }

        /// The same size and the same picture, allowing for what compressing changed.
        internal static bool Alike(Item a, Item b)
        {
            if (a.Width == 0 || a.Width != b.Width || a.Height != b.Height) return false;
            var x = Small(a.Path); var y = Small(b.Path);
            if (x == null || y == null || x.Length != y.Length) return false;
            long off = 0;
            for (int i = 0; i < x.Length; i++) off += Math.Abs(x[i] - y[i]);
            return off / (double)x.Length < 4;
        }

        static byte[] Small(string path)
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
                b.UriSource = new Uri(path); b.DecodePixelWidth = 64; b.DecodePixelHeight = 64; b.EndInit();
                var g = new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgr24, null, 0);
                var px = new byte[64 * 64 * 3]; g.CopyPixels(px, 64 * 3, 0);
                return px;
            }
            catch { return null; }
        }

        /// A new recording hangs at once, and a smaller copy takes its place on the card when it is ready.
        internal void HangRecording(string path)
        {
            if (!Settings.S.Screenshots || Line.Find(path) != null || Line.Items.Any(i => string.Equals(i.Source, path, StringComparison.OrdinalIgnoreCase))) return;
            var item = new Item { Type = "file", Path = path };
            Line.Hang(item);
            Hung?.Invoke(item);
            if (!Settings.Paused) Smaller(item, Settings.LevelNow, Transform.None, null);
        }

        /// A recording compressed as a copy in CliPeg's own folder; the recording itself is not touched.
        public void Smaller(Item item, OptimiseLevel level, Transform t, Action<Result> done)
        {
            var source = item.Source ?? item.Path;
            var had = item.Source != null ? item.Path : null;
            item.Compressing = true; item.Progress = null;
            var job = new Job(fraction => ui.BeginInvoke((Action)(() => { if (item.Compressing) Line.Progress(item, fraction); })));
            item.Job = job;
            Line.Touch();
            Optimiser.Live.Post(() =>
            {
                string copy = null;
                var r = job.Run(() => Optimiser.Safely(source, () =>
                {
                    Directory.CreateDirectory(Line.Folder);
                    long size = new FileInfo(source).Length;
                    // The copy, its working files and its result: with less room than that it hangs as it is.
                    if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Line.Folder))).AvailableFreeSpace < size * 3 + 500_000_000)
                        throw new IOException("not enough room for a copy of " + size + " bytes");
                    copy = Optimiser.Unique(Path.Combine(Line.Folder, Path.GetFileName(source)));
                    File.Copy(source, copy);
                    return Optimiser.Optimise(copy, level, true, t, force: true);
                }));
                // The original is the recording itself: the one put aside is not needed too.
                if (r.Backup != null) try { Directory.Delete(Path.GetDirectoryName(r.Backup), true); } catch { }
                r.Backup = null;
                if (!r.Changed && copy != null) Line.Delete(copy);
                ui.BeginInvoke((Action)(() =>
                {
                    item.Compressing = false; item.Progress = null;
                    if (item.Job == job) item.Job = null;
                    if (!Line.Items.Contains(item)) { if (r.Changed) Line.Delete(r.Out); return; }
                    if (r.Changed)
                    {
                        item.Path = r.Out; item.Source = source; item.Owned = true; item.Result = r;
                        if (had != null) Line.Delete(had);
                    }
                    Line.Touch();
                    if (!job.Cancelled) done?.Invoke(r);
                }));
            });
        }

        /// The recording itself on the card again; the smaller copy goes. False when it is not there any more.
        public static bool BackToSource(Item item)
        {
            if (item.Source == null || !File.Exists(item.Source)) return false;
            var small = item.Path;
            item.Path = item.Source; item.Source = null; item.Owned = false; item.Result = null;
            Line.Delete(small);
            return true;
        }

        public const int MaxChars = 100_000, MaxFiles = 20;

        /// Files from elsewhere: the card points at each, up to 20 from one copy.
        public void HangFiles(IEnumerable<string> paths, bool pinned = false)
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
                if (Line.Find(p) is Item there2) { if (pinned) { Line.SetPinned(there2, true); last = there2; } continue; }
                var item = new Item { Type = "file", Path = p, Pinned = pinned };
                if (Optimiser.IsPicture(p)) Measure(item);
                Line.Hang(item, quietly: last != null);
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

        /// A picture from a web page hangs as itself when it can be had: a GIF or WebP keeps moving and a
        /// JPEG photo stays its size. Otherwise, and for every other copy, the picture on the clipboard.
        void HangCopied(byte[] png, uint seq, bool shot)
        {
            var html = Clip.Html();
            var address = CopiedImage.Address(html);
            if (address == null) { HangPicture(png, seq, shot: shot); return; }
            var still = Size(png);
            var inline = CopiedImage.Inline(address);
            if (inline != null) { Hang(CopiedImage.Fits(inline, still) ? inline : null); return; }
            if (!Settings.S.FetchImages || !CopiedImage.Fetchable(address)) { HangPicture(png, seq); return; }
            var page = CopiedImage.Page(html, Clip.Source());
            Task.Run(() =>
            {
                var got = CopiedImage.Fetch(address, page);
                if (got != null && !CopiedImage.Fits(got, still)) { Log.Write("web picture", "not the size of the one copied"); got = null; }
                ui.BeginInvoke((Action)(() =>
                {
                    // Copied over in the meantime: that copy counts. Turned off in the meantime: nothing hangs.
                    if (Native.GetClipboardSequenceNumber() == seq && Settings.S.Images) Hang(got);
                }));
            });

            void Hang(byte[] original)
            {
                if (original == null) { HangPicture(png, seq); return; }
                // One that moves stays on the clipboard as the browser put it, so it can still be pasted
                // as a picture where a file cannot. From its card it is copied moving.
                HangPicture(original, CopiedImage.Measure(original)?.frames > 1 ? 0 : seq, CopiedImage.Kind(original));
            }
        }

        void HangPicture(byte[] png, uint seq, string ext = "png", bool shot = false)
        {
            var (pw, ph) = Size(png);
            bool again = Again(png, DateTime.Now);
            Log.Write("shot", "clipboard picture " + ext + " " + pw + "x" + ph + (again ? " = the same picture again, not hung" : " hangs"));
            if (again) return;
            string path;
            try
            {
                Directory.CreateDirectory(Line.Folder);
                path = Optimiser.Unique(Path.Combine(Line.Folder, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + "." + ext));
                File.WriteAllBytes(path, png);
            }
            catch (Exception e)
            {
                App.Trouble("save-copied", L("What you copied could not be hung") + "\n" + L("The disk may be full. What you see now is unchanged."), "shot: " + e.Message);
                return;
            }
            var item = new Item { Path = path, Owned = true, Shot = shot && Settings.S.ShotFolder.Length > 0 };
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
            if (!item.Owned || !Ours(item.Path, Line.Folder)) return;
            // Nothing to do but, for a screenshot, its own folder. (A WebP from the web is small already.)
            if (Settings.Paused || Optimiser.KindOf(item.Path) == null) { if (item.Shot) { Settle(item); Line.Touch(); } return; }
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
                    if (job.Cancelled && !r.Changed) { if (item.Shot) Settle(item); Line.Touch(); return; }
                    if (string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))
                    {
                        item.Result = r;
                        if (r.Changed) item.Path = r.Out;
                        if (item.Shot) Settle(item);
                        if (r.Changed && seq != 0 && Settings.S.CopyScreenshot && Native.GetClipboardSequenceNumber() == seq) Clip.CopyFile(item.Path);
                    }
                    Line.Touch();
                }));
            });
        }

        /// A finished screenshot goes to the folder chosen for them, as one new file: nothing is rewritten there.
        internal static void Settle(Item item)
        {
            var folder = Settings.S.ShotFolder;
            if (folder.Length == 0 || !Ours(item.Path, Line.Folder)) { item.Shot = !Ours(item.Path, Line.Folder); return; }
            try
            {
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
                var to = Optimiser.Unique(Path.Combine(folder, Path.GetFileName(item.Path)));
                Optimiser.Expect(to);
                File.Move(item.Path, to);
                if (item.Result is Result r)
                {
                    if (r.Src != null) r.Src = Path.Combine(folder, Path.GetFileNameWithoutExtension(to) + Path.GetExtension(r.Src));
                    r.Out = to;
                }
                item.Path = to;
            }
            catch (Exception e)
            {
                item.Shot = false; // it stays in CliPeg's own folder
                App.Trouble("shot-folder", L("Could not use the screenshot folder") + "\n" + L("Choose a writable folder and try again.") + "\n" + folder, "shot folder: " + e.Message);
            }
        }

        public static string ScreenshotsFolder
        {
            get
            {
                if (Settings.S.ShotFolder.Length > 0 && Directory.Exists(Settings.S.ShotFolder)) return Settings.S.ShotFolder;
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
        /// Only for the test: the next picture counts as new.
        internal static void Forget() => lastHash = null;
        public static bool Again(byte[] png, DateTime now)
        {
            byte[] h; using (var sha = System.Security.Cryptography.SHA1.Create()) h = sha.ComputeHash(png);
            bool again = lastHash != null && (now - lastAt).TotalSeconds < 10 && h.SequenceEqual(lastHash);
            lastHash = h; lastAt = now;
            return again;
        }
    }
}
