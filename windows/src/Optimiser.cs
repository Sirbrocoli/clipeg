// Turns a file into a smaller one with the engines unpacked to %LOCALAPPDATA%\CliPeg\bin.
// The same choices as the Mac app (Sources/CliPeg/Optimiser.swift): the same engines, settings and
// quality guard, so a file comes out the same on both.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CliPeg
{
    enum OptimiseLevel { Light, Normal, Strong }
    enum Transform { None, Halve, WebP }
    enum Kind { Png, Jpeg, Heic, Video, Gif, Pdf }
    enum Skip { None, Unsupported, AlreadyDone, NotWorthIt, EngineFailed, Missing, Editing }

    /// What one file became.
    class Result
    {
        public string Src { get; set; }          // where the original was, and goes back on Restore original
        public string Out { get; set; }          // the file to use from now on
        public Kind? Kind { get; set; }
        public long OldBytes { get; set; }
        public long NewBytes { get; set; }
        public string Backup { get; set; }       // the original, put aside
        public int Ms { get; set; }
        public Skip Skipped { get; set; }
        public OptimiseLevel Level { get; set; } = OptimiseLevel.Normal;
        public Transform Transform { get; set; }
        public double? Score { get; set; }       // SSIMULACRA2 against the original
        public bool Guarded { get; set; }        // the lossy result looked too different; lossless kept
        public long MadeSize { get; set; }
        public long MadeTicks { get; set; }

        public bool Changed => Skipped == Skip.None;
        public double Saving => OldBytes > 0 ? 1 - (double)NewBytes / OldBytes : 0;
        public bool CanRestore => Backup != null && File.Exists(Backup);
    }

    /// One file being compressed, so it can be stopped half way and say how far it got. Set for the
    /// worker thread with Run; the engines read it from there.
    class Job
    {
        readonly object gate = new object();
        bool cancelled;
        Process process;
        DateTime last = DateTime.MinValue;
        /// 0…1, at most twice a second, from the engine's output thread.
        public readonly Action<double> OnProgress;
        public Job(Action<double> onProgress = null) { OnProgress = onProgress; }

        [ThreadStatic] static Job current;
        public static Job Current => current;

        public T Run<T>(Func<T> body)
        {
            var was = current;
            current = this;
            try { return body(); } finally { current = was; }
        }

        public bool Cancelled { get { lock (gate) return cancelled; } }

        /// The engine running now ends, and no other starts.
        public void Cancel()
        {
            Process p;
            lock (gate) { cancelled = true; p = process; }
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        public bool Attach(Process p) { lock (gate) { if (cancelled) return false; process = p; return true; } }
        public void Detach() { lock (gate) process = null; }

        public void Report(double fraction)
        {
            bool due;
            lock (gate)
            {
                var now = DateTime.UtcNow;
                due = fraction >= 1 || (now - last).TotalSeconds >= 0.5;
                if (due) last = now;
            }
            if (due) OnProgress?.Invoke(fraction);
        }
    }

    /// One thread working through what it is given, in order.
    class Worker
    {
        readonly BlockingCollection<Action> jobs = new BlockingCollection<Action>();
        public Worker(string name, ThreadPriority priority)
        {
            var t = new Thread(() => { foreach (var j in jobs.GetConsumingEnumerable()) { try { j(); } catch (Exception e) { Log.Write(name, e); } } })
            { IsBackground = true, Name = name, Priority = priority };
            t.SetApartmentState(ApartmentState.STA); // WIC and the clipboard are happiest here
            t.Start();
        }
        public void Post(Action a) => jobs.Add(a);
    }

    static class Optimiser
    {
        /// Screenshots and copies as they hang: never behind a long batch.
        public static readonly Worker Live = new Worker("optimise.live", ThreadPriority.AboveNormal);
        /// Files you already have, one at a time.
        public static readonly Worker Batch = new Worker("optimise.batch", ThreadPriority.BelowNormal);

        public static string BinFolder = App.Bin;
        public static string BackupRoot = Path.Combine(App.Home, "Originals");
        public const int KeepDays = 7;
        public const string MarkName = "io.github.sirbrocoli.clipeg.optimised";
        /// The mark from when the app was called Brevi: still read, so nothing it compressed is compressed again.
        public const string OldMarkName = "io.github.sirbrocoli.brevi.optimised";
        const double MinimumSaving = 0.03;
        const long FullScoreLimit = 24_000_000;

        public static readonly string[] Patterns = { "*.png", "*.jpg", "*.jpeg", "*.heic", "*.heif", "*.mov", "*.mp4", "*.m4v", "*.gif", "*.pdf" };

        static double? Floor(OptimiseLevel l) => l == OptimiseLevel.Normal ? 80 : l == OptimiseLevel.Strong ? 70 : (double?)null;

        /// A file WPF can draw as a picture, for a file card's face.
        public static bool IsPicture(string path)
        {
            var e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".gif" || e == ".bmp" || e == ".tif" || e == ".tiff" || e == ".webp" || e == ".heic";
        }

        public static Kind? KindOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": return Kind.Png;
                case ".jpg": case ".jpeg": return Kind.Jpeg;
                case ".heic": case ".heif": return Kind.Heic;
                case ".mov": case ".mp4": case ".m4v": return Kind.Video;
                case ".gif": return Kind.Gif;
                case ".pdf": return Kind.Pdf;
                default: return null;
            }
        }

        // ---------- Files CliPeg writes ----------
        static readonly object gate = new object();
        static readonly Dictionary<string, DateTime> produced = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// A path CliPeg is about to write, so the folder watcher does not take it for a new screenshot.
        public static void Expect(string path)
        {
            lock (gate)
            {
                foreach (var k in produced.Where(p => (DateTime.Now - p.Value).TotalSeconds > 60).Select(p => p.Key).ToList()) produced.Remove(k);
                produced[Path.GetFullPath(path)] = DateTime.Now;
            }
        }
        public static bool WasProduced(string path)
        {
            lock (gate) return produced.TryGetValue(Path.GetFullPath(path), out var at) && (DateTime.Now - at).TotalSeconds < 60;
        }

        public static bool IsMarked(string path) => Native.StreamExists(path, MarkName) || Native.StreamExists(path, OldMarkName);

        static void Mark(string path)
        {
            var t = File.GetLastWriteTimeUtc(path);
            Native.WriteStream(path, MarkName, "1");
            try { File.SetLastWriteTimeUtc(path, t); } catch { }
        }

        static (long size, long ticks) Stamp(string path)
        {
            var f = new FileInfo(path);
            return f.Exists ? (f.Length, f.LastWriteTimeUtc.Ticks) : (0, 0);
        }

        /// Edited since CliPeg made it (in Paint or another app): the edit must not be lost.
        public static bool IsEdited(Result r)
        {
            if (r.MadeSize == 0) return false;
            var now = Stamp(r.Out);
            return now.size != r.MadeSize || Math.Abs(now.ticks - r.MadeTicks) > TimeSpan.TicksPerSecond / 2;
        }

        /// The job this thread works for was stopped.
        static bool Stopped => Job.Current != null && Job.Current.Cancelled;

        // ---------- Compressing ----------
        /// A file saved by another app while the engines ran is compressed once more, from what it holds now;
        /// changed again, it is left alone.
        public static Result Optimise(string path, OptimiseLevel level, bool convert = true, Transform transform = Transform.None, bool force = false)
        {
            bool wasMarked = IsMarked(path);
            var first = Attempt(path, level, convert, transform, force, wasMarked);
            return first.Skipped == Skip.Editing ? Attempt(path, level, convert, transform, force, wasMarked) : first;
        }

        /// Held from the last look at a file to its new contents and mark: two that finish together would
        /// both find the file as it was.
        static readonly object replacing = new object();

        static Result Attempt(string path, OptimiseLevel level, bool convert, Transform transform, bool force, bool wasMarked)
        {
            var before = Stamp(path);
            var watch = Stopwatch.StartNew();
            var kind = KindOf(path);
            long old = File.Exists(path) ? new FileInfo(path).Length : 0;
            Result Skipped(Skip why) => new Result { Src = path, Out = path, Kind = kind, OldBytes = old, NewBytes = old, Ms = (int)watch.ElapsedMilliseconds, Skipped = why, Level = level, Transform = transform };
            if (old <= 0) return Skipped(Skip.Missing);
            if (kind == null) return Skipped(Skip.Unsupported);
            if (!force && IsMarked(path)) return Skipped(Skip.AlreadyDone);
            var why0 = Refusal(path, kind.Value, transform);
            if (why0 != Skip.None) return Skipped(why0);
            if (kind == Kind.Heic && !convert && transform == Transform.None) return Skipped(Skip.NotWorthIt);
            if (Stopped) return Skipped(Skip.EngineFailed);
            // Not the file the engines read any more: compressed meanwhile from elsewhere in CliPeg, or
            // saved by another app.
            Skip Overtaken()
            {
                if (!File.Exists(path)) return Skip.Missing;
                if (!wasMarked && IsMarked(path)) return Skip.AlreadyDone;
                return Stamp(path) == before ? Skip.None : Skip.Editing;
            }
            var work = WorkFolder();
            try
            {
                var enc = Encode(path, kind.Value, level, transform, convert, work);
                // Stopped while the engines ran: the file stays as it was. Once it is being replaced it is
                // finished, and kept for Restore.
                if (Stopped) return Skipped(Skip.EngineFailed);
                lock (replacing)
                {
                    var late = Overtaken();
                    if (late != Skip.None) return Skipped(late);
                    if (enc == null) return Skipped(Skip.EngineFailed);
                    long made = new FileInfo(enc.File).Length;
                    bool converts = !string.Equals(enc.Ext, Path.GetExtension(path).TrimStart('.'), StringComparison.OrdinalIgnoreCase);
                    if (!converts && transform == Transform.None && made > old * (1 - MinimumSaving)) return Skipped(Skip.NotWorthIt);

                    var dest = converts ? Unique(Path.ChangeExtension(path, enc.Ext)) : path;
                    var created = File.GetCreationTimeUtc(path);
                    var written = File.GetLastWriteTimeUtc(path);
                    string backup = null;
                    try
                    {
                        backup = PutAside(path);
                        BeforeSwap?.Invoke(path);
                        // Looked at last thing before it is replaced.
                        late = Overtaken();
                        if (late != Skip.None) { DropBackup(backup); return Skipped(late); }
                        Expect(dest);
                        Put(enc.File, dest);
                        if (converts) File.Delete(path);
                        try { File.SetCreationTimeUtc(dest, created); File.SetLastWriteTimeUtc(dest, written); } catch { }
                    }
                    catch (Exception e)
                    {
                        Log.Write("optimise", e);
                        if (converts && File.Exists(path) && File.Exists(dest)) try { File.Delete(dest); } catch { }
                        // The one put aside goes only when the original is surely whole.
                        if (backup != null)
                        {
                            if (SameBytes(path, backup)) DropBackup(backup);
                            else Log.Write("optimise", "the original is kept in " + backup);
                        }
                        return Skipped(Skip.EngineFailed);
                    }
                    Mark(dest);
                    var st = Stamp(dest);
                    return new Result
                    {
                        Src = path, Out = dest, Kind = kind, OldBytes = old, NewBytes = st.size, Backup = backup, Ms = (int)watch.ElapsedMilliseconds,
                        Level = level, Transform = transform, Score = enc.Score, Guarded = enc.Guarded, MadeSize = st.size, MadeTicks = st.ticks,
                    };
                }
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        /// Compressed again from a photo's menu, starting from the kept original so the loss never adds up.
        /// A file edited since is the one compressed, so the edit stays.
        public static Result Remake(Result previous, OptimiseLevel level, Transform transform)
        {
            var first = RemakeOnce(previous, level, transform);
            // Edited meanwhile: once more, now from the edit.
            return first.Skipped == Skip.Editing ? RemakeOnce(previous, level, transform) : first;
        }

        static Result RemakeOnce(Result previous, OptimiseLevel level, Transform transform)
        {
            var before = Stamp(previous.Out);
            var watch = Stopwatch.StartNew();
            var current = previous.Out;
            Result Same(Skip why) => new Result
            {
                Src = previous.Src, Out = current, Kind = previous.Kind, OldBytes = previous.OldBytes, NewBytes = previous.NewBytes, Backup = previous.Backup,
                Ms = (int)watch.ElapsedMilliseconds, Skipped = why, Level = level, Transform = transform,
            };
            if (!File.Exists(current)) return Same(Skip.Missing);
            if (!previous.CanRestore || IsEdited(previous) || previous.Kind == null) return Optimise(current, level, true, transform, force: true);
            var kind = previous.Kind.Value;
            var why0 = Refusal(previous.Backup, kind, transform);
            if (why0 != Skip.None) return Same(why0);
            var work = WorkFolder();
            try
            {
                var original = Path.Combine(work, Path.GetFileName(previous.Src));
                File.Copy(previous.Backup, original);
                var enc = Encode(original, kind, level, transform, true, work);
                if (enc == null || Stopped) return Same(Skip.EngineFailed);
                long made = new FileInfo(enc.File).Length;
                if (transform == previous.Transform && made >= new FileInfo(current).Length) return Same(Skip.NotWorthIt);
                var wanted = Path.ChangeExtension(previous.Src, enc.Ext);
                var dest = string.Equals(wanted, current, StringComparison.OrdinalIgnoreCase) ? current : Unique(wanted);
                var created = File.GetCreationTimeUtc(current);
                var written = File.GetLastWriteTimeUtc(current);
                lock (replacing)
                {
                    if (Stamp(current) != before) return Same(Skip.Editing);
                    Expect(dest);
                    Put(enc.File, dest);
                    if (!string.Equals(dest, current, StringComparison.OrdinalIgnoreCase)) try { File.Delete(current); } catch { }
                    try { File.SetCreationTimeUtc(dest, created); File.SetLastWriteTimeUtc(dest, written); } catch { }
                    Mark(dest);
                    var st = Stamp(dest);
                    return new Result
                    {
                        Src = previous.Src, Out = dest, Kind = kind, OldBytes = previous.OldBytes, NewBytes = st.size, Backup = previous.Backup, Ms = (int)watch.ElapsedMilliseconds,
                        Level = level, Transform = transform, Score = enc.Score, Guarded = enc.Guarded, MadeSize = st.size, MadeTicks = st.ticks,
                    };
                }
            }
            catch (Exception e) { Log.Write("remake", e); return Same(Skip.EngineFailed); }
            finally { try { Directory.Delete(work, true); } catch { } }
        }

        /// What threw instead of finishing counts as a failure, with its reason in log.txt,
        /// so the card's «…» always clears and the summary counts every file.
        public static Result Safely(string path, Func<Result> work)
        {
            try { return work(); }
            catch (Exception e) { Log.Write("compress", e); return new Result { Src = path, Out = path, Skipped = Skip.EngineFailed }; }
        }

        /// The original back where it was; the smaller file goes, once the original is safely back.
        /// A file edited since CliPeg made it goes to the Recycle Bin instead, as on the Mac, so the edit is not lost.
        /// A different file now at the original's place keeps it, and the original comes back beside it.
        /// Returns where the original is now.
        public static string Restore(Result r)
        {
            if (!r.CanRestore) return null;
            bool samePlace = string.Equals(r.Out, r.Src, StringComparison.OrdinalIgnoreCase);
            bool there = File.Exists(r.Out), edited = there && IsEdited(r);
            DateTime? created = there ? File.GetCreationTimeUtc(r.Out) : (DateTime?)null;
            var target = !samePlace && File.Exists(r.Src) ? Unique(r.Src) : r.Src;
            Expect(target);
            Put(r.Backup, target, () => { if (samePlace && edited) Recycle(target); });
            foreach (var mark in new[] { MarkName, OldMarkName }) Native.DeleteFile(target + ":" + mark);
            if (created != null) try { File.SetCreationTimeUtc(target, created.Value); } catch { }
            if (!samePlace && there)
                try { if (edited) Recycle(r.Out); else File.Delete(r.Out); } catch (Exception e) { Log.Write("restore", e); }
            DropBackup(r.Backup);
            return target;
        }

        /// For the self test: what happens just before the original is replaced.
        public static Action<string> BeforeSwap;

        /// A finished file in its place in one step: written whole beside it first, so whatever fails on the
        /// way (a full disk, a USB stick pulled out) leaves what was there as it was.
        static void Put(string made, string dest, Action ready = null)
        {
            var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dest)), ".clipeg-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(made, tmp);
                using (var f = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite)) f.Flush(true); // on the disk, not on its way
                // Who may open it stays as it was.
                if (File.Exists(dest))
                    try
                    {
                        var rights = File.GetAccessControl(dest, System.Security.AccessControl.AccessControlSections.Access);
                        rights.SetAccessRuleProtection(rights.AreAccessRulesProtected, true);
                        File.SetAccessControl(tmp, rights);
                    }
                    catch (Exception e) { Log.Write("rights", e.Message); }
                ready?.Invoke();
                Native.MoveOver(tmp, dest);
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        static void DropBackup(string backup) { try { Directory.Delete(Path.GetDirectoryName(backup), true); } catch { } }

        static bool SameBytes(string a, string b)
        {
            try
            {
                using (var x = File.OpenRead(a)) using (var y = File.OpenRead(b))
                {
                    if (x.Length != y.Length) return false;
                    using (var h = System.Security.Cryptography.SHA256.Create()) return h.ComputeHash(x).SequenceEqual(h.ComputeHash(y));
                }
            }
            catch { return false; }
        }

        static void Recycle(string path)
        {
            // A USB stick or a network folder has no Recycle Bin: there Windows would delete the edit for good.
            if (!HasRecycleBin(path)) { KeepBeside(path); return; }
            if (!Native.Recycle(path)) throw new IOException("Could not move to the Recycle Bin: " + path);
        }

        /// Only a fixed local drive is sure to have one.
        public static bool HasRecycleBin(string path)
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (full.StartsWith(@"\\", StringComparison.Ordinal)) return false;
                return new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Fixed;
            }
            catch { return false; }
        }

        /// The edit stays beside the original, as «name (edited).ext», numbered when that name is taken.
        public static string KeepBeside(string path)
        {
            var dir = Path.GetDirectoryName(path);
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            var label = Strings.L("Win: edited copy");
            var to = Path.Combine(dir, name + " (" + label + ")" + ext);
            for (int n = 2; File.Exists(to); n++) to = Path.Combine(dir, name + " (" + label + " " + n + ")" + ext);
            File.Move(path, to);
            return to;
        }

        static string PutAside(string path)
        {
            var dir = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            var to = Path.Combine(dir, Path.GetFileName(path));
            File.Copy(path, to);
            return to;
        }

        /// The folders PutAside makes, by name: when it was made, then eight letters. Nothing else is ever cleaned.
        static readonly Regex AsideName = new Regex(@"^(\d{8}-\d{6})-[0-9a-f]{8}$", RegexOptions.CultureInvariant);
        public const int CleanAtOnce = 3;
        static int cleaning;
        static DateTime nextClean = DateTime.MinValue;

        /// Called every minute. Originals past their week go a few at a time: a PC left on for weeks never has
        /// hundreds deleted at once, which an antivirus may take for an attack. Nothing left to do: looks again in an hour.
        public static void CleanSometimes()
        {
            if (DateTime.Now < nextClean || Interlocked.Exchange(ref cleaning, 1) == 1) return;
            Batch.Post(() =>
            {
                try { nextClean = CleanBackups() < CleanAtOnce ? DateTime.Now.AddHours(1) : DateTime.MinValue; }
                finally { Interlocked.Exchange(ref cleaning, 0); }
            });
        }

        /// The oldest originals past their week, CleanAtOnce at most. How many went.
        public static int CleanBackups()
        {
            int gone = 0;
            try
            {
                var root = new DirectoryInfo(BackupRoot);
                // A link in place of the folder leads somewhere else: nothing there is CliPeg's to delete.
                if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0) return 0;
                foreach (var d in root.GetDirectories().OrderBy(d => d.Name, StringComparer.Ordinal))
                {
                    if (gone >= CleanAtOnce) break;
                    var m = AsideName.Match(d.Name);
                    if (!m.Success || (d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var made)) continue;
                    if ((DateTime.Now - made).TotalDays <= KeepDays) break; // by name, the rest are newer
                    try
                    {
                        // PutAside puts one file in each. A folder inside is not its doing, and stays.
                        if (d.GetDirectories().Length > 0) continue;
                        foreach (var f in d.GetFiles()) f.Delete();
                        d.Delete();
                        gone++;
                    }
                    catch (Exception e) { Log.Write("originals", e.Message); }
                }
            }
            catch (Exception e) { Log.Write("originals", e.Message); }
            return gone;
        }

        static string WorkFolder()
        {
            var d = Path.Combine(Path.GetTempPath(), "CliPeg", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        public static string Unique(string path)
        {
            if (!File.Exists(path)) return path;
            var dir = Path.GetDirectoryName(path); var name = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path);
            for (int i = 2; ; i++) { var p = Path.Combine(dir, $"{name} ({i}){ext}"); if (!File.Exists(p)) return p; }
        }

        // ---------- What is left alone ----------
        static Skip Refusal(string path, Kind kind, Transform t)
        {
            if (t == Transform.WebP && (kind == Kind.Video || kind == Kind.Gif || kind == Kind.Pdf)) return Skip.Unsupported;
            if (t == Transform.Halve && kind == Kind.Pdf) return Skip.Unsupported;
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return Skip.Unsupported; // locked
            if (kind == Kind.Png && Contains(path, "acTL", 1 << 20)) return Skip.Unsupported;     // animated PNG: only the first frame would stay
            if (kind == Kind.Jpeg && (Contains(path, "hdrgm:Version", 1 << 20) || Contains(path, "urn:iso:std:iso:ts:21496", 1 << 20))) return Skip.Unsupported; // HDR gain map
            if (kind == Kind.Pdf && Contains(path, "/ByteRange", long.MaxValue)) return Skip.Unsupported; // signed
            return Skip.None;
        }

        static bool Contains(string path, string text, long limit)
        {
            try
            {
                var needle = Encoding.ASCII.GetBytes(text);
                using (var f = File.OpenRead(path))
                {
                    var buf = new byte[1 << 16];
                    int keep = 0; long read = 0;
                    while (read < limit)
                    {
                        int n = f.Read(buf, keep, buf.Length - keep);
                        if (n <= 0) break;
                        int len = keep + n; read += n;
                        for (int i = 0; i + needle.Length <= len; i++)
                        {
                            int j = 0; while (j < needle.Length && buf[i + j] == needle[j]) j++;
                            if (j == needle.Length) return true;
                        }
                        keep = Math.Min(needle.Length - 1, len);
                        Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
                    }
                }
            }
            catch { }
            return false;
        }

        // ---------- Encoding ----------
        class Encoded { public string File, Ext; public double? Score; public bool Guarded; }

        static Encoded Encode(string path, Kind kind, OptimiseLevel level, Transform t, bool convert, string work)
        {
            var input = path;
            if (kind == Kind.Heic || (t != Transform.None && (kind == Kind.Png || kind == Kind.Jpeg)))
            {
                input = Decode(path, t == Transform.Halve ? 0.5 : 1, work);
                if (input == null) return null;
            }
            var ext = Path.GetExtension(path).TrimStart('.');
            string lossy = null;
            Func<string> lossless = () => null;
            switch (kind)
            {
                case Kind.Gif: { var o = Gif(path, level, t == Transform.Halve, work); return o == null ? null : new Encoded { File = o, Ext = ext }; }
                case Kind.Pdf: { var o = Pdf(path, work); return o == null ? null : new Encoded { File = o, Ext = ext }; }
                case Kind.Video:
                    {
                        if (convert && ext.Equals("mov", StringComparison.OrdinalIgnoreCase)) ext = "mp4";
                        var o = Video(path, level, t == Transform.Halve, work);
                        return o == null ? null : new Encoded { File = o, Ext = ext };
                    }
            }
            if (t == Transform.WebP)
            {
                ext = "webp";
                lossless = () => WebP(input, OptimiseLevel.Light, false, work);
                if (level != OptimiseLevel.Light) lossy = WebP(input, level, kind != Kind.Png, work);
            }
            else if (kind == Kind.Png)
            {
                lossless = () => Png(input, null, work);
                if (level != OptimiseLevel.Light) lossy = Png(input, level == OptimiseLevel.Normal ? "0-100" : "70-95", work);
            }
            else // JPEG, HEIC
            {
                if (kind == Kind.Heic && !convert && t == Transform.None) return null;
                if (kind == Kind.Heic) ext = "jpg";
                bool jpegIn = t == Transform.None && kind == Kind.Jpeg;
                lossless = () => jpegIn ? Jpeg(input, work) : Jpegli(input, 0.3, path, work);
                if (level != OptimiseLevel.Light || !jpegIn)
                    lossy = Jpegli(input, level == OptimiseLevel.Strong ? (kind == Kind.Heic ? 1.0 : (double?)null) : 0.7, path, work);
            }
            if (lossy == null) { var o = lossless(); return o == null ? null : new Encoded { File = o, Ext = ext }; }
            // Kept as it was: the smaller of lossless and lossy, since lossy is not always smaller.
            string safe = null;
            if (t == Transform.None && (kind == Kind.Png || kind == Kind.Jpeg))
            {
                safe = lossless();
                if (safe != null && Size(safe) <= Size(lossy)) return new Encoded { File = safe, Ext = ext };
            }
            // Only if it looks right.
            var floor = Floor(level);
            if (t == Transform.Halve || floor == null) return new Encoded { File = lossy, Ext = ext };
            var score = Ssimulacra2(input, lossy, work);
            if (score != null && score >= floor) return new Encoded { File = lossy, Ext = ext, Score = score };
            var keep = safe ?? lossless();
            return keep == null ? null : new Encoded { File = keep, Ext = ext, Guarded = true };
        }

        static long Size(string p) { try { return new FileInfo(p).Length; } catch { return long.MaxValue; } }
        static string New(string work, string prefix, string ext) => Path.Combine(work, prefix + "-" + Guid.NewGuid().ToString("N") + ext);

        // ---------- Engines ----------
        /// pngquant at a quality range, then oxipng; without a range, oxipng alone.
        static string Png(string path, string quality, string work)
        {
            var o = New(work, "png", ".png");
            if (quality != null)
            {
                // pngquant converts colours to sRGB: a picture with its own profile is quantized without it
                // and gets it back after.
                var profile = PngChunks.Profile(File.ReadAllBytes(path));
                if (profile != null && PngChunks.IsSrgb(profile)) profile = null;
                var source = path;
                if (profile != null)
                {
                    var bare = PngChunks.WithProfile(File.ReadAllBytes(path), null);
                    if (bare == null) return null;
                    File.WriteAllBytes(source = New(work, "raw", ".png"), bare);
                }
                if (Run("pngquant", "--quality", quality, "--speed", "1", "--force", "--output", o, "--", source) != 0) return null;
                if (profile != null)
                {
                    var whole = PngChunks.WithProfile(File.ReadAllBytes(o), profile);
                    if (whole == null) return null;
                    File.WriteAllBytes(o, whole);
                }
            }
            else File.Copy(path, o);
            if (Run("oxipng", "-q", "-o", "4", "--strip", "safe", o) != 0) return null;
            // Should oxipng leave the profile out, it goes back in (not into a grey picture: it is for RGB).
            var kept = PngChunks.Profile(File.ReadAllBytes(path));
            if (kept != null)
            {
                var small = File.ReadAllBytes(o);
                bool grey = small.Length > 25 && (small[25] == 0 || small[25] == 4);
                if (!grey && PngChunks.Profile(small) == null) File.WriteAllBytes(o, PngChunks.WithProfile(small, kept));
            }
            return o;
        }

        /// Lossless JPEG: Huffman tables and progressive scans only.
        static string Jpeg(string path, string work)
        {
            var o = New(work, "lossless", ".jpg");
            var dest = Path.Combine(work, "jpegoptim-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dest);
            if (Run("jpegoptim", "-q", "--all-progressive", "--strip-none", "--overwrite", "--dest", dest, path) != 0) return null;
            var written = Path.Combine(dest, Path.GetFileName(path));
            File.Copy(File.Exists(written) ? written : path, o);
            return KeepFacts(path, o, false) ? o : null;
        }

        /// jpegli at a Butteraugli distance (0.7: hard to tell apart), or quality 85 without one (strong).
        static string Jpegli(string path, double? distance, string original, string work)
        {
            var o = New(work, "jpegli", ".jpg");
            var args = new List<string> { path, o };
            if (distance != null) { args.Add("-d"); args.Add(distance.Value.ToString(CultureInfo.InvariantCulture)); }
            else { args.Add("-q"); args.Add("85"); }
            // Decoded first (HEIC, halved): it is stored upright now.
            return Run("cjpegli", args.ToArray()) == 0 && File.Exists(o) && KeepFacts(original, o, original != path) ? o : null;
        }

        /// The way it was held, its date and its colours stay in the result; the place, the device and the rest
        /// go. False when that could not be done: the result must not be used then.
        static bool KeepFacts(string original, string made, bool upright)
        {
            try
            {
                var facts = KindOf(original) == Kind.Jpeg ? JpegMeta.Read(File.ReadAllBytes(original)) : HeicFacts(original);
                if (upright) facts.Turn = 1;
                File.WriteAllBytes(made, JpegMeta.Rewrite(File.ReadAllBytes(made), facts));
                return true;
            }
            catch (Exception e) { Log.Write("metadata", e.Message + "; the original is kept"); return false; }
        }

        static PhotoFacts HeicFacts(string path)
        {
            var facts = new PhotoFacts();
            try
            {
                using (var f = File.OpenRead(path))
                {
                    var m = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0].Metadata as BitmapMetadata;
                    if (m != null && m.GetQuery("/ifd/{ushort=34665}/{ushort=36867}") is string t && Regex.IsMatch(t, @"^\d{4}:\d\d:\d\d \d\d:\d\d:\d\d")) facts.Dates[0x9003] = t.Substring(0, 19);
                }
            }
            catch (Exception e) { Log.Write("metadata", "no date in the HEIC: " + e.Message); }
            return facts;
        }

        /// The colour profile of a picture as a PNG chunk, or null.
        static byte[] ProfileOf(string path)
        {
            try
            {
                switch (KindOf(path))
                {
                    case Kind.Png: return PngChunks.Profile(File.ReadAllBytes(path));
                    case Kind.Jpeg: return PngChunks.FromIcc(JpegMeta.Profile(File.ReadAllBytes(path)));
                    case Kind.Heic:
                        using (var f = File.OpenRead(path))
                        {
                            var c = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0].ColorContexts?.FirstOrDefault();
                            if (c == null) return null;
                            using (var s = c.OpenProfileStream()) using (var m = new MemoryStream()) { s.CopyTo(m); return PngChunks.FromIcc(m.ToArray()); }
                        }
                }
            }
            catch (Exception e) { Log.Write("profile", e.Message); }
            return null;
        }

        static string WebP(string path, OptimiseLevel level, bool photo, string work)
        {
            var o = New(work, "out", ".webp");
            var args = new List<string> { "-quiet", "-metadata", "icc" };
            if (level == OptimiseLevel.Light) args.AddRange(new[] { "-lossless", "-z", "9" });
            else if (level == OptimiseLevel.Normal) args.AddRange(photo ? new[] { "-q", "90", "-m", "6", "-sharp_yuv" } : new[] { "-near_lossless", "60", "-z", "9" });
            else args.AddRange(new[] { "-q", "80", "-m", "6", "-sharp_yuv" });
            args.AddRange(new[] { path, "-o", o });
            return Run("cwebp", args.ToArray()) == 0 ? o : null;
        }

        static readonly string[] NoPlace = { "-metadata", "location=", "-metadata", "location-eng=", "-metadata", "com.apple.quicktime.location.ISO6709=" };

        /// quiet: the second pass after a full one, which says nothing about progress so the circle does not start over.
        static string Video(string path, OptimiseLevel level, bool halve, string work, bool quiet = false)
        {
            var o = Path.Combine(work, "out.mp4");
            double? length = quiet || Job.Current?.OnProgress == null ? null : Duration(path);
            var head = new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", path, "-map", "0:v:0", "-map", "0:a?", "-map_metadata", "0" };
            if (level == OptimiseLevel.Light && !halve)
                return Ffmpeg(head.Concat(NoPlace).Concat(new[] { "-c", "copy", "-movflags", "+faststart", o }).ToArray(), length) == 0 ? o : null;
            var crf = level == OptimiseLevel.Strong ? "26" : "23";
            var lossy = Path.Combine(work, "lossy.mp4");
            var scale = halve ? "scale=trunc(iw/4)*2:trunc(ih/4)*2" : "scale=trunc(iw/2)*2:trunc(ih/2)*2";
            var args = head.Concat(NoPlace).Concat(new[] {
                "-c:v", "libx264", "-preset", "medium", "-crf", crf, "-pix_fmt", "yuv420p", "-vf", scale,
                "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", "-tag:v", "avc1", lossy }).ToArray();
            if (Ffmpeg(args, length) != 0) return null;
            // Already lean: the streams as they are, in MP4, rather than a bigger file.
            if (!halve && Size(lossy) >= Size(path))
            {
                var remuxed = Video(path, OptimiseLevel.Light, false, work, quiet: true);
                if (remuxed != null && Size(remuxed) < Size(lossy)) return remuxed;
            }
            File.Move(lossy, o);
            return o;
        }

        static string Gif(string path, OptimiseLevel level, bool halve, string work)
        {
            var o = Path.Combine(work, "out.gif");
            var args = new List<string> { "-O3", "--no-warnings" };
            if (level == OptimiseLevel.Strong) args.Add("--lossy=20");
            if (halve) { args.Add("--scale"); args.Add("0.5"); }
            args.AddRange(new[] { path, "-o", o });
            return Run("gifsicle", args.ToArray()) == 0 ? o : null;
        }

        static string Pdf(string path, string work)
        {
            var o = Path.Combine(work, "out.pdf");
            return Run(600, "qpdf", "--object-streams=generate", "--compress-streams=y", "--recompress-flate", "--compression-level=9", "--warning-exit-0", path, o) == 0 ? o : null;
        }

        /// SSIMULACRA2 of a compressed picture against its original; large pictures at half size.
        public static double? Ssimulacra2(string reference, string distorted, string work)
        {
            try
            {
                long pixels = PixelCount(reference);
                bool half = pixels > FullScoreLimit;
                if (distorted.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
                {
                    var png = New(work, "dwebp", ".png");
                    if (Run("dwebp", "-quiet", distorted, "-o", png) != 0) return null;
                    distorted = png;
                }
                if (half)
                {
                    distorted = Decode(distorted, 0.5, work);
                    reference = Decode(reference, 0.5, work);
                    if (distorted == null || reference == null) return null;
                }
                var output = Capture("ssimulacra2", reference, distorted);
                return output != null && double.TryParse(output.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
            }
            catch (Exception e) { Log.Write("ssimulacra2", e); return null; }
        }

        static long PixelCount(string path)
        {
            try
            {
                using (var f = File.OpenRead(path))
                {
                    var d = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    return (long)d.Frames[0].PixelWidth * d.Frames[0].PixelHeight;
                }
            }
            catch { return 0; }
        }

        // ---------- Pictures as they are shown ----------
        /// The picture turned the way the camera held it, as a PNG, scaled when asked. HEIC needs the
        /// HEIF image extension, which Windows 10 and 11 install with the Photos app.
        public static string Decode(string path, double scale, string work)
        {
            try
            {
                BitmapSource img;
                using (var f = File.OpenRead(path))
                {
                    var d = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    var frame = d.Frames[0];
                    img = Upright(frame, Orientation(frame));
                }
                if (scale != 1) img = new TransformedBitmap(img, new ScaleTransform(scale, scale));
                var name = img.Format.ToString();
                bool alpha = Regex.IsMatch(name, "^(P?bgra|P?rgba|Indexed)", RegexOptions.IgnoreCase);
                var want = alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr24;
                if (img.Format != want) img = new FormatConvertedBitmap(img, want, null, 0);
                var o = New(work, "decoded", ".png");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(img));
                using (var s = File.Create(o)) enc.Save(s);
                var profile = ProfileOf(path);
                if (profile != null) File.WriteAllBytes(o, PngChunks.WithProfile(File.ReadAllBytes(o), profile));
                return o;
            }
            catch (Exception e) { Log.Write("decode", path + ": " + e.Message); return null; }
        }

        static int Orientation(BitmapFrame f)
        {
            try { return f.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o : 1; }
            catch { return 1; }
        }

        static BitmapSource Upright(BitmapSource s, int o)
        {
            if (o <= 1 || o > 8) return s;
            var g = new TransformGroup();
            if (o == 2 || o == 4 || o == 5 || o == 7) g.Children.Add(new ScaleTransform(o == 4 ? 1 : -1, o == 4 ? -1 : 1));
            // 5 transpose, 7 transverse: mirrored first, then turned
            int turn = o == 3 ? 180 : o == 6 || o == 7 ? 90 : o == 5 || o == 8 ? 270 : 0;
            if (turn != 0) g.Children.Add(new RotateTransform(turn));
            return new TransformedBitmap(s, g);
        }

        // ---------- Running an engine ----------
        public static int Run(string tool, params string[] args) => Run(120, tool, args);

        /// Stopped at once when the job it runs for is cancelled (-3).
        public static int Run(int seconds, string tool, params string[] args) => RunEngine(seconds, null, tool, args);

        /// With onLine, the limit is instead `seconds` without onLine saying the work moved on:
        /// a long recording takes as long as it needs.
        static int RunEngine(int seconds, Func<string, bool> onLine, string tool, string[] args)
        {
            var job = Job.Current;
            if (job != null && job.Cancelled) return -3;
            try
            {
                using (var p = Start(tool, args, onLine != null))
                {
                    if (job != null && !job.Attach(p)) { Kill(p); return -3; }
                    try
                    {
                        var gate = new object();
                        bool moved = false;
                        if (onLine != null)
                        {
                            p.OutputDataReceived += (o, e) => { if (e.Data != null && onLine(e.Data)) lock (gate) moved = true; };
                            p.BeginOutputReadLine();
                        }
                        // Counted in waits, not by the clock: time the PC spent asleep does not count.
                        double waited = 0, still = 0;
                        while (!p.WaitForExit(Tick))
                        {
                            if (job != null && job.Cancelled) { Kill(p); return -3; }
                            waited += Tick / 1000.0;
                            bool step; lock (gate) { step = moved; moved = false; }
                            still = step ? 0 : still + Tick / 1000.0;
                            if ((onLine != null ? still : waited) > seconds)
                            {
                                Kill(p);
                                Log.Write(tool, onLine != null ? "made no progress for " + seconds + " s and was stopped" : "took longer than " + seconds + " s and was stopped");
                                return -1;
                            }
                        }
                        p.WaitForExit(); // the last lines of output
                        if (job != null && job.Cancelled) return -3;
                        return p.ExitCode;
                    }
                    finally { job?.Detach(); }
                }
            }
            catch (Exception e) { Log.Write(tool, e.Message); return -1; }
        }

        /// One wait while an engine runs, in milliseconds.
        const int Tick = 250;

        static void Kill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(5000); } catch { }
        }

        /// What an engine wrote to its error output, for reading facts like a recording's length.
        static string ErrorText(string tool, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(BinFolder, tool + ".exe"), string.Join(" ", args.Select(Quote)))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, WorkingDirectory = BinFolder };
                using (var p = Process.Start(psi))
                {
                    var text = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(30_000)) { Kill(p); return null; }
                    return text.Result;
                }
            }
            catch (Exception e) { Log.Write(tool, e.Message); return null; }
        }

        /// A recording's length in seconds, from ffmpeg's own reading of it.
        public static double? Duration(string path)
        {
            var text = ErrorText("ffmpeg", "-nostdin", "-hide_banner", "-i", path);
            if (text == null) return null;
            var m = Regex.Match(text, @"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)");
            if (!m.Success) return null;
            double s = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                     + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                     + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            return s > 0 ? s : (double?)null;
        }

        /// No progress for this long and a recording is given up on (it used to stop at 30 minutes).
        public const int VideoStall = 120;

        /// ffmpeg telling how far it got, as a share of the recording's length when that is known.
        static int Ffmpeg(string[] args, double? length)
        {
            var job = Job.Current;
            double furthest = -1;
            // -progress goes before the output file, which is last.
            var full = args.Take(args.Length - 1).Concat(new[] { "-progress", "pipe:1", "-nostats", args[args.Length - 1] }).ToArray();
            int code = RunEngine(VideoStall, line =>
            {
                if (line == "progress=end") return true;
                if (!line.StartsWith("out_time_us=") || !double.TryParse(line.Substring(12), NumberStyles.Float, CultureInfo.InvariantCulture, out var us)) return false;
                if (us <= furthest) return false;
                furthest = us;
                // Short of the end until it ends well: a stopped ffmpeg also writes its last word.
                if (length != null) job?.Report(Math.Min(0.99, us / 1_000_000 / length.Value));
                return true;
            }, "ffmpeg", full);
            if (code == 0 && length != null) job?.Report(1);
            return code;
        }

        /// An engine's output, for the picture score. Stop ends it too, like the engines.
        static string Capture(string tool, params string[] args)
        {
            var job = Job.Current;
            if (job != null && job.Cancelled) return null;
            using (var p = Start(tool, args, true))
            {
                if (job != null && !job.Attach(p)) { Kill(p); return null; }
                try
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    double waited = 0;
                    while (!p.WaitForExit(Tick))
                    {
                        waited += Tick / 1000.0;
                        if ((job != null && job.Cancelled) || waited > 120) { Kill(p); return null; }
                    }
                    if (job != null && job.Cancelled) return null;
                    return p.ExitCode == 0 ? output.Result : null;
                }
                finally { job?.Detach(); }
            }
        }

        static Process Start(string tool, string[] args, bool read)
        {
            var psi = new ProcessStartInfo(Path.Combine(BinFolder, tool + ".exe"), string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = read, RedirectStandardError = false,
                WorkingDirectory = BinFolder,
            };
            return Process.Start(psi);
        }

        /// One argument as the C runtime reads a command line back.
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var b = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in a)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { b.Append('\\', slashes * 2 + 1); b.Append('"'); }
                else { b.Append('\\', slashes); b.Append(c); }
                slashes = 0;
            }
            b.Append('\\', slashes * 2);
            return b.Append('"').ToString();
        }

        /// The files to compress in what was given: files as they are, folders with everything inside them.
        public static List<string> Expand(IEnumerable<string> paths)
        {
            var found = new List<string>();
            foreach (var p in paths)
            {
                try
                {
                    if (Directory.Exists(p))
                        found.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => KindOf(f) != null && (File.GetAttributes(f) & FileAttributes.Hidden) == 0));
                    else if (File.Exists(p) && KindOf(p) != null) found.Add(p);
                }
                catch (Exception e) { Log.Write("expand", e.Message); }
            }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
