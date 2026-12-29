// New pictures in the folders chosen under «Also watch folders», and new screen recordings where Windows saves them
// (the Snipping Tool in Videos\Screen Recordings, Game Bar in Videos\Captures). CliPeg only looks: a file from a
// watched folder is never compressed, changed or deleted where it is. Compressing pictures in place in the
// Screenshots folder once made an antivirus program take CliPeg for ransomware.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    class FolderWatch : IDisposable
    {
        public readonly string Folder;
        /// The folder cannot be read now: deleted, renamed, its disk away. Tried again every 30 seconds.
        public bool Unreadable { get; private set; }
        readonly bool deep, quiet;
        readonly Func<string, bool> accept;
        readonly Action<string> found;
        readonly Dispatcher ui;
        readonly DispatcherTimer look, again;
        FileSystemWatcher watcher;
        bool closed;
        /// The files there when it was last read, to find what came while it could not be.
        HashSet<string> known;
        class Waiting { public long Size = -1; public DateTime Changed = DateTime.Now, Seen = DateTime.Now; }
        readonly Dictionary<string, Waiting> waiting = new Dictionary<string, Waiting>(StringComparer.OrdinalIgnoreCase);

        /// `deep` looks in the folders inside too; `quiet` says nothing when the folder is not there.
        public FolderWatch(string folder, Func<string, bool> accept, Action<string> found, Dispatcher ui, bool deep = false, bool quiet = false)
        {
            Folder = folder; this.accept = accept; this.found = found; this.ui = ui; this.deep = deep; this.quiet = quiet;
            look = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (s, e) => Look(), ui);
            look.Stop();
            again = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (s, e) => { again.Stop(); Start(); }, ui);
            again.Stop();
            Start();
        }

        void Start()
        {
            if (closed) return;
            try
            {
                watcher?.Dispose();
                watcher = new FileSystemWatcher(Folder) { IncludeSubdirectories = deep, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 32768 };
                watcher.Created += (s, e) => Post(e.FullPath);
                // Browsers download under another name first. A picture only renamed is not a new one.
                watcher.Renamed += (s, e) => { if (!accept(e.OldFullPath)) Post(e.FullPath); };
                watcher.Error += (s, e) => ui.BeginInvoke((Action)Lost);
                watcher.EnableRaisingEvents = true;
                var names = Names();
                if (known != null) foreach (var f in names.Where(f => !known.Contains(f) && accept(f))) Consider(f);
                known = null;
                Unreadable = false;
            }
            catch (Exception e)
            {
                Log.Write("watch", Path.GetFileName(Folder) + ": " + e.Message);
                Lost();
            }
        }

        HashSet<string> Names() => new HashSet<string>(deep ? Enumerable.Empty<string>() : Directory.EnumerateFiles(Folder), StringComparer.OrdinalIgnoreCase);

        void Lost()
        {
            if (closed) return;
            watcher?.Dispose(); watcher = null;
            if (!Unreadable && !quiet)
                App.Trouble("watch " + Folder, L("Could not read a watched folder") + "\n" + L("Its images will not hang until CliPeg can read it again. Check that the folder is there and its disk is connected.") + "\n" + Folder);
            Unreadable = true;
            again.Stop(); again.Start();
        }

        void Post(string path)
        {
            if (accept(path)) ui.BeginInvoke((Action)(() => Consider(path)));
        }

        void Consider(string path)
        {
            if (closed || waiting.ContainsKey(path) || Optimiser.WasProduced(path)) return;
            waiting[path] = new Waiting();
            if (!look.IsEnabled) look.Start();
        }

        /// Hung once whole: the same size twice, no program writing it, and a moment for the clipboard's copy of the
        /// same screenshot to come first. A recording may be written for hours; ten minutes without a change ends the wait.
        void Look()
        {
            foreach (var w in waiting.ToList())
            {
                long size;
                try { size = new FileInfo(w.Key).Length; } catch { waiting.Remove(w.Key); continue; } // gone before it was finished
                if (size != w.Value.Size) { w.Value.Size = size; w.Value.Changed = DateTime.Now; continue; }
                if (size > 0 && (DateTime.Now - w.Value.Seen).TotalSeconds >= 1.4 && Whole(w.Key)) { waiting.Remove(w.Key); found(w.Key); continue; }
                if ((DateTime.Now - w.Value.Changed).TotalMinutes > 10 && !Busy(w.Key)) waiting.Remove(w.Key);
            }
            if (waiting.Count == 0) look.Stop();
        }

        static bool Whole(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; } catch { return false; }
        }
        static bool Busy(string path) => File.Exists(path) && !Whole(path);

        public void Dispose()
        {
            closed = true;
            look.Stop(); again.Stop(); waiting.Clear();
            watcher?.Dispose(); watcher = null;
        }

        // ---------- What counts ----------
        public static bool Picture(string path)
        {
            var name = Path.GetFileName(path);
            return !name.StartsWith(".") && !name.StartsWith("~") && Optimiser.IsPicture(path);
        }

        static readonly Regex taken = new Regex(@"\d{4}-\d{2}-\d{2}[ _]\d{6}( \(\d+\))?$", RegexOptions.CultureInvariant);

        /// The Snipping Tool names a recording by its date and time, in every language: «Screen Recording 2026-12-29 101500.mp4».
        /// Everything Game Bar saves in its own folder counts.
        public static bool Recording(string path, string captures)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".mp4" && ext != ".mov") return false;
            if (!string.IsNullOrEmpty(captures) && Capture.Ours(path, captures)) return true;
            return taken.IsMatch(Path.GetFileNameWithoutExtension(path));
        }
    }
}
