// CliPeg's heart: the tray icon and its menu, the shortcut, what hangs, compressing files you already have.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    static class App
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CliPeg");
        public static string Exe => Path.Combine(Home, "CliPeg.exe");
        public const string UpdatesUrl = "https://github.com/Sirbrocoli/clipeg/releases"; // the same page as the Mac's
        // The version as written in the project (InformationalVersion).
        public static readonly string Version =
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        public static readonly string Bin = Path.Combine(Home, "bin", Version);
        public static Controller Main;

        static readonly HashSet<string> told = new HashSet<string>();
        static readonly List<string> early = new List<string>();
        static Tray tray;

        /// Something failed that would otherwise pass unnoticed: said once a run, in a tray notification,
        /// and always written to log.txt.
        public static void Trouble(string kind, string message, string detail = null, NoticeKind look = NoticeKind.Failed)
        {
            Log.Write(kind, detail ?? message);
            lock (told) { if (!told.Add(kind)) return; }
            Say(message, look);
        }

        /// A tray notification every time, for something just asked for.
        /// The first line is the title, the rest says why and what to do.
        public static void Say(string message, NoticeKind look = NoticeKind.Failed)
        {
            lock (early)
            {
                if (tray == null) { early.Add(message); return; }
            }
            Split(message, out var title, out var rest);
            tray.Notify(title, rest, look);
        }

        /// One line of several sentences: the first is the title, without its full stop.
        static void Split(string message, out string title, out string rest)
        {
            message = message ?? "";
            int n = message.IndexOf('\n');
            if (n >= 0) { title = message.Substring(0, n); rest = message.Substring(n + 1); return; }
            var all = NoticeWindow.Sentences(message);
            title = all.Count > 0 ? all[0].TrimEnd('.', '。') : message;
            rest = string.Join("\n", all.Skip(1));
        }

        /// Said before the tray icon was there, still to show (for the self-test).
        public static int Waiting { get { lock (early) return early.Count; } }

        /// The tray icon is there: what failed before it was is said now.
        public static void TrayReady(Tray t)
        {
            List<string> now;
            lock (early) { tray = t; now = early.ToList(); early.Clear(); }
            if (now.Count == 0) return;
            Split(string.Join("\n\n", now), out var title, out var rest);
            t.Notify(title, rest);
        }
    }

    class Controller
    {
        public readonly Tray Tray;
        public readonly LineWindow Line;
        public readonly Capture Capture;
        readonly Dispatcher ui;
        readonly DispatcherTimer reveal, files;
        readonly List<string> waiting = new List<string>();

        public Controller()
        {
            ui = Dispatcher.CurrentDispatcher;
            CliPeg.Line.Load();
            Tray = new Tray();
            Line = new LineWindow(this);
            Line.Fit(SystemParameters.PrimaryScreenWidth);
            Capture = new Capture(ui);
            Capture.Hung += i => { if (Settings.S.ShowOnNew) PeekSoon(); };
            // The snipping tool covers the screen while it copies, and looks like a full screen app: asked again until it is gone.
            peekAgain = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (s, e) =>
            {
                if (!Blocked()) { peekAgain.Stop(); Line.Peek(); }
                else if (DateTime.Now > peekUntil) peekAgain.Stop();
            }, ui);
            peekAgain.Stop();
            CliPeg.Line.Changed += RefreshIcon;

            Tray.Click += () => { suppressed = true; if (Line.JustHidden) return; Line.Toggle(); };
            Tray.Menu += ShowMenu;
            Tray.Hotkey += Pressed;
            KeyHook.Pressed += Pressed;
            KeyHook.Step += d => Line.PickMove(d);
            KeyHook.Cancel += () => Line.PickCancel();
            Tray.ClipboardChanged += () => Capture.ClipboardChanged();
            Tray.ThemeChanged += () => ui.BeginInvoke((Action)(() => { RefreshIcon(); Line.Retheme(); }), DispatcherPriority.Background);
            // Light by day, dark at night: looked at every minute, so it also turns after sleep.
            appearance = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (s, e) => { KeyHook.Renew(); Line.Retheme(); if (!CliPeg.Line.Reordering && CliPeg.Line.Trim()) CliPeg.Line.Touch(); Optimiser.CleanSometimes(); }, ui);
            appearance.Start();
            Capture.Watch();
            Tray.Message += Received;
            RefreshIcon();
            RegisterHotkey();

            reveal = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (s, e) => Reveal(), ui);
            files = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (s, e) => { files.Stop(); HangWaiting(); CompressWaiting(); }, ui);
            files.Stop();
            reveal.Start();

            if (Settings.S.ExplorerMenu && !Explorer.Register(true))
                App.Trouble("explorer", L("Win: Could not change the File Explorer menu"));
            First();
            // Saved files that could not be read: said once, with where they were kept.
            var aside = new[] { CliPeg.Line.SetAsideFile, Settings.SetAsideFile }.Where(x => x != null).ToList();
            if (aside.Count > 0) App.Say(L("Win: saved files unreadable") + "\n" + string.Join("\n", aside.Select(System.IO.Path.GetFileName)));
            var frozen = new[] { CliPeg.Line.Frozen ? "line.json" : null, Settings.Frozen ? "settings.json" : null }.Where(x => x != null).ToList();
            if (frozen.Count > 0) App.Say(L("Win: saved files locked") + "\n" + string.Join("\n", frozen));
            // Everything that went wrong on the way here, in one notification: one after another, each would replace the last.
            App.TrayReady(Tray);
        }

        void First()
        {
            var s = Settings.S;
            if (s.First)
            {
                s.First = false;
                Settings.StartWithWindows = true;
                Settings.Save();
                Line.Open();
            }
            if (!s.AskedCopy)
            {
                s.AskedCopy = true;
                Settings.Save();
                ui.BeginInvoke((Action)(() =>
                {
                    if (Dialogs.Ask(Tray.Handle, L("Hang what you copy too?"), L("Win: copy question"), L("Turn on"), L("Not now")) == 0)
                    { s.HangText = true; s.HangLinks = true; Settings.Save(); }
                }), DispatcherPriority.ApplicationIdle);
            }
        }

        // ---------- Tray icon ----------
        void RefreshIcon()
        {
            bool copies = Settings.S.HangText || Settings.S.HangLinks;
            string tip = AppName;
            if (running) tip = F("Compressing %d of %d", Math.Min(done + 1, total), total) + PercentText;
            else if (Settings.Paused) tip = AppName + " · " + L("Pause compressing");
            // While compressing: a circle that fills as the run goes, as on the Mac.
            Tray.Show(running && total > 0 ? TrayIcons.Pie(Math.Min(1, (done + current) / total)) : TrayIcons.Make(Settings.S.Icon, copies), tip);
        }

        // ---------- Shortcut ----------
        public static string Keys(uint mods, uint vk)
        {
            var parts = new List<string>();
            if ((mods & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & Native.MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & Native.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & Native.MOD_WIN) != 0) parts.Add("Win");
            var key = KeyInterop.KeyFromVirtualKey((int)vk);
            var name = key.ToString();
            if (key >= Key.D0 && key <= Key.D9) name = name.Substring(1);
            else if (key == Key.Space) name = L("Space");
            parts.Add(name);
            return string.Join("+", parts);
        }

        /// The shortcuts Windows would not give: shown so in the menu.
        readonly HashSet<int> taken = new HashSet<int>();

        static (uint mods, uint key) Keys(int id)
        {
            var s = Settings.S;
            return id == KeyHook.Search ? (s.SearchMods, s.SearchKey) : id == KeyHook.Clear ? (s.ClearMods, s.ClearKey) : (s.HotMods, s.HotKey);
        }
        string KeysText(int id) { var (m, k) = Keys(id); return k == 0 ? "" : "\t" + Keys(m, k) + (taken.Contains(id) ? " " + L("Win: (unavailable)") : ""); }

        void ReleaseKeys()
        {
            for (int id = KeyHook.Main; id <= KeyHook.Clear; id++) Native.UnregisterHotKey(Tray.Handle, id);
            KeyHook.Stop();
            taken.Clear();
        }

        /// Windows keeps most Win combinations for itself and refuses to register them: those go through
        /// the keyboard hook. The rest are ordinary hotkeys.
        bool Take(int id, uint mods, uint key) => (mods & Native.MOD_WIN) != 0 ? KeyHook.Set(mods, key, id) : Native.RegisterHotKey(Tray.Handle, id, mods | Native.MOD_NOREPEAT, key);

        /// All three, and the key left of the first, which moves the other way. `chosen` is the one just chosen,
        /// which says so when another program has it, as the first always does.
        public void RegisterHotkey(int chosen = 0)
        {
            ReleaseKeys();
            foreach (int id in new[] { KeyHook.Main, KeyHook.Search, KeyHook.Clear })
            {
                var (mods, key) = Keys(id);
                if (key == 0) continue;
                bool ok = Take(id, mods, key);
                if (!ok) taken.Add(id);
                Log.Write("hotkey", (ok ? "on: " : "failed: ") + Keys(mods, key) + ((mods & Native.MOD_WIN) != 0 ? " (hook)" : ""));
                if (!ok && (id == KeyHook.Main || id == chosen)) App.Say(F("Win: shortcut taken", Keys(mods, key)), NoticeKind.Info);
            }
            // Taken by another program, the arrows still do.
            uint pair = KeyHook.LeftOf(Settings.S.HotKey);
            if (pair != 0 && !taken.Contains(KeyHook.Main)) Take(KeyHook.Pair, Settings.S.HotMods, pair);
        }

        void Pressed(int id)
        {
            if (id == KeyHook.Search) Line.OpenSearch();
            else if (id == KeyHook.Clear) CliPeg.Line.TakeDownAll();
            else Line.Shortcut(id == KeyHook.Pair ? -1 : 1);
        }

        // ---------- The pointer at the top of the screen ----------
        double rested; int ticks;
        Native.POINT anchor;
        /// After a click on the tray icon, or with a menu open, resting there does nothing until the pointer leaves.
        bool suppressed, menuOpen;

        /// Not brought down by itself now: a full screen app, or another desktop than the one chosen.
        public static bool Blocked()
        {
            var s = Settings.S;
            if (!s.OverFullScreen && Native.FullScreenAppInFront(Native.MonitorAtPointer().screen)) return true;
            return s.Desktop.Length > 0 && Shell.CurrentDesktop() is string now && now != s.Desktop;
        }

        /// Something new hung: the line comes down now, or once what covers the screen is gone, within a few seconds.
        void PeekSoon()
        {
            peekAgain.Stop();
            if (!Blocked()) { Line.Peek(); return; }
            peekUntil = DateTime.Now.AddSeconds(5);
            peekAgain.Start();
        }
        readonly DispatcherTimer peekAgain; DateTime peekUntil;

        void Reveal()
        {
            if (++ticks % 5 == 0) Kept();
            var s = Settings.S;
            if (!s.RevealAtTop || Line.IsVisible || Native.MouseButtons || menuOpen || AreaEditor.IsOpen) { rested = 0; return; }
            Native.GetCursorPos(out var p);
            var (screen, _, dpi) = Native.MonitorAtPointer();
            double k = dpi / 96.0;
            if (!RevealArea.Holds(p, screen, k, s.RevealArea, s.RevealSpans, s.RevealArea == "icon" ? Tray.IconRect() : null)) { rested = 0; suppressed = false; return; }
            if (suppressed) return;
            if (rested == 0 || Math.Abs(p.X - anchor.X) > RevealArea.Stillness * k || Math.Abs(p.Y - anchor.Y) > RevealArea.Stillness * k) { anchor = p; rested = 0.0001; return; }
            rested += 0.1;
            if (rested < RevealArea.Delays[Math.Max(0, Math.Min(3, s.RevealDelay))]) return;
            rested = 0;
            if (!Blocked()) Line.Open();
        }

        /// Kept down: back once what sent it up is over, unless it was put away by hand; and up while nothing hangs.
        void Kept()
        {
            if (!Settings.S.KeepDown || menuOpen || AreaEditor.IsOpen) return;
            bool up = CliPeg.Line.Items.Count == 0 || Blocked();
            if (Line.IsVisible) { if (up && !Line.IsActive) Line.HideLine(); }
            else if (!up && !Line.Tucked && !Native.MouseButtons) Line.ShowKept();
        }

        // ---------- Messages from a second CliPeg ----------
        void Received(string text)
        {
            text = text.TrimEnd('\0');
            var lines = text.Split('\n');
            if (lines[0] == "compress") { waiting.AddRange(lines.Skip(1).Where(l => l.Length > 0)); files.Stop(); files.Start(); }
            else if (lines[0] == "hang") { hanging.AddRange(lines.Skip(1).Where(l => l.Length > 0)); files.Stop(); files.Start(); }
            else if (lines[0] == "quit") Quit();
            else if (lines[0] == "hide") Line.HideLine(byHand: true);
            else Line.Open();
        }

        public void CompressFromArgs(IEnumerable<string> paths) { waiting.AddRange(paths); files.Stop(); files.Start(); }

        public void HangFromArgs(IEnumerable<string> paths) { hanging.AddRange(paths); files.Stop(); files.Start(); }
        readonly List<string> hanging = new List<string>();

        /// «Hang on CliPeg» in File Explorer: pinned, as what is hung by hand is on the Mac, and the line shows it.
        void HangWaiting()
        {
            if (hanging.Count == 0) return;
            var given = hanging.ToList(); hanging.Clear();
            Capture.HangFiles(given, pinned: true);
            Line.Peek();
        }

        void CompressWaiting()
        {
            if (waiting.Count == 0) return;
            var given = waiting.ToList(); waiting.Clear();
            Compress(given, ask: true);
        }

        // ---------- Compressing files you already have ----------
        bool running;
        volatile bool stop;
        int done, total;
        /// How far the file being compressed now is, 0…1: recordings only, the rest go by in a moment.
        double current;
        /// The file being compressed now, so Stop ends its engine too.
        volatile Job runningJob;

        string PercentText => current > 0 ? " · " + (int)Math.Floor(current * 100) + "%" : "";

        void StopCompressing()
        {
            stop = true;
            runningJob?.Cancel();
        }
        List<Result> lastBatch = new List<Result>();

        public void PickAndCompress(bool folders)
        {
            var picked = Dialogs.Pick(Tray.Handle, folders ? L("Win: Compress a Folder…").TrimEnd('…', '.') : L("Compress Files…").TrimEnd('…', '.'), folders, L("Compress"));
            if (picked.Count > 0) Compress(picked, ask: false);
        }

        public void Compress(List<string> given, bool ask)
        {
            if (running) { Tray.Notify(L("Compressing…"), "", NoticeKind.Info); return; }
            var found = Optimiser.Expand(given);
            if (found.Count == 0) { Tray.Notify(L("Nothing CliPeg can compress there"), "", NoticeKind.Info); return; }
            if (ask && Dialogs.Ask(Tray.Handle, F("Compress %d files?", found.Count), L("Each file is replaced by a smaller one where it is. The originals are kept for 7 days."), L("Compress"), L("Cancel")) != 0) return;
            running = true; stop = false; done = 0; total = found.Count; current = 0;
            var results = new List<Result>();
            var level = Settings.LevelNow;
            RefreshIcon();
            for (int n = 0; n < found.Count; n++)
            {
                var f = found[n];
                int ordinal = n;
                Optimiser.Batch.Post(() =>
                {
                    if (stop) return;
                    var job = new Job(fraction => ui.BeginInvoke((Action)(() =>
                    {
                        // Late news from a file already counted is dropped.
                        if (!running || done != ordinal) return;
                        current = fraction;
                        RefreshIcon();
                    })));
                    runningJob = job;
                    if (stop) job.Cancel();
                    var r = job.Run(() => Optimiser.Safely(f, () => Optimiser.Optimise(f, level)));
                    runningJob = null;
                    // Stopped half way: the file is as it was, not a failure. One already replaced when Stop
                    // came is done, and counts so it can be restored.
                    bool cut = job.Cancelled && !r.Changed;
                    ui.BeginInvoke((Action)(() =>
                    {
                        if (!cut) results.Add(r);
                        done++; current = 0;
                        var hanging = CliPeg.Line.Find(f);
                        if (hanging != null && r.Changed && !cut) { hanging.Path = r.Out; hanging.Result = r; CliPeg.Line.Touch(); }
                        if (done < total) RefreshIcon();
                    }));
                });
            }
            Optimiser.Batch.Post(() => ui.BeginInvoke((Action)(() => Finish(results))));
        }

        void Finish(List<Result> results)
        {
            running = false; current = 0;
            lastBatch = results.Where(r => r.Changed).ToList();
            RefreshIcon();
            var changed = lastBatch;
            var lines = new List<string>();
            if (stop) lines.Add(L("Stopped"));
            int small = results.Count(r => r.Skipped == Skip.NotWorthIt || r.Skipped == Skip.AlreadyDone);
            // Gone before its turn counts as not compressed, as on the Mac.
            int failed = results.Count(r => r.Skipped == Skip.EngineFailed || r.Skipped == Skip.Unsupported || r.Skipped == Skip.Missing || r.Skipped == Skip.Editing);
            if (small > 0) lines.Add(F("%d already small, left as they were", small));
            if (failed > 0) lines.Add(F("%d could not be compressed", failed));
            string title = changed.Count > 0
                ? F("%d files, %@ → %@", changed.Count, Bytes(changed.Sum(r => r.OldBytes)), Bytes(changed.Sum(r => r.NewBytes)))
                : L("Nothing got smaller");
            var look = failed > 0 ? NoticeKind.Failed : changed.Count > 0 ? NoticeKind.Done : NoticeKind.Info;
            Tray.Notify(title, string.Join("\n", lines), look);
        }

        void RestoreBatch()
        {
            var list = lastBatch; lastBatch = new List<Result>();
            Optimiser.Batch.Post(() =>
            {
                // The ones not put back stay on the menu to try again, and the tray says how many.
                var failed = new List<Result>();
                int gone = 0;
                foreach (var r in list)
                {
                    if (!r.CanRestore) { gone++; continue; }
                    try { Optimiser.Restore(r); } catch (Exception e) { Log.Write("restore", e); failed.Add(r); }
                }
                if (failed.Count + gone == 0) return;
                ui.BeginInvoke((Action)(() =>
                {
                    if (failed.Count > 0) lastBatch = failed;
                    Tray.Notify(F("%d could not be restored", failed.Count + gone),
                        failed.Count > 0 ? L("Check that the files are not open in another app, then try again from the menu.")
                            : F("Originals are kept for only %d days, and these are already gone.", Optimiser.KeepDays));
                }));
            });
        }

        // ---------- The menu ----------
        void ShowMenu()
        {
            menuOpen = true;
            try { Native.GetCursorPos(out var p); Menu.Show(Tray.Handle, TrayMenu(), p.X, p.Y, above: true); }
            finally { menuOpen = false; suppressed = true; }
        }

        /// A folder's name in a menu, where & would underline the next letter.
        static string Plain(string path) { var n = System.IO.Path.GetFileName(path.TrimEnd('\\')); return (n.Length > 0 ? n : path).Replace("&", "&&"); }

        internal List<MenuItem> TrayMenu()
        {
            var s = Settings.S;
            var m = new List<MenuItem>();
            // In the Mac's order and words; what only Windows has sits where the Mac has its nearest kin.
            // The shortcut always shows beside it, and says so when it cannot be used.
            m.Add(Menu.Item((Line.IsDown ? L("Hide line") : L("Show line")) + KeysText(KeyHook.Main), () => Line.Toggle()));
            m.Add(Menu.Item(L("Keep the line down"), KeepDown, s.KeepDown));
            m.Add(Menu.Item(L("Search the line") + KeysText(KeyHook.Search), () => Line.OpenSearch(), disabled: CliPeg.Line.Items.Count == 0));
            m.Add(Menu.Item(L("Take everything down") + KeysText(KeyHook.Clear), () => CliPeg.Line.TakeDownAll(), disabled: !CliPeg.Line.Items.Any(i => !i.Pinned && !i.Held)));
            m.Add(Menu.Item(L("Put back") + "\tCtrl+Z", () => { if (!Line.IsVisible) Line.Peek(); Undo.PutBack(); }, disabled: !Undo.Any));
            if (HeldWindow.Any) m.Add(Menu.Item(L("Hang everything back"), HeldWindow.HangEverythingBack));

            m.Add(Menu.Line());
            m.Add(Menu.Header(L("Screenshots")));
            m.Add(Menu.Item(L("Handle screenshots"), () => { Flip(() => s.Screenshots = !s.Screenshots); Capture.Watch(); }, s.Screenshots));
            if (Native.CanLeaveOut)
                m.Add(Menu.Item(L("Keep the line out of screenshots"), () => { Flip(() => s.HideFromCaptures = !s.HideFromCaptures); Line.CapturesChanged(); }, s.HideFromCaptures));
            var places = new List<MenuItem> { Menu.Choice(L("CliPeg’s hidden folder"), s.ShotFolder.Length == 0, () => Flip(() => s.ShotFolder = "")) };
            if (s.ShotFolder.Length > 0) places.Add(Menu.Choice(Plain(s.ShotFolder) + (Directory.Exists(s.ShotFolder) ? "" : " (" + L("Cannot read") + ")"), true, () => { }));
            places.Add(Menu.Line());
            places.Add(Menu.Item(L("Choose Folder…"), ChooseShotFolder));
            m.Add(Menu.Sub(L("Screenshot location"), places));
            m.Add(Menu.Item(L("Open screenshots folder"), OpenScreenshots));
            var folders = new List<MenuItem>();
            foreach (var f in s.Folders.ToList())
            {
                folders.Add(Menu.Item(Plain(f) + (Capture.CannotRead(f) ? " (" + L("Cannot read") + ")" : ""), () => { Flip(() => s.Folders.Remove(f)); Capture.Watch(); }, true));
                folders.Add(Menu.Item(L("Win: Show in File Explorer") + ": " + Plain(f), () => Open(f)));
            }
            if (folders.Count > 0) folders.Add(Menu.Line());
            folders.Add(Menu.Item(L("Add Folder…"), AddFolder, disabled: s.Folders.Count >= Settings.MaxFolders));
            m.Add(Menu.Sub(L("Also watch folders"), folders));
            m.Add(Menu.Item(L("Copy each screenshot"), () => Flip(() => s.CopyScreenshot = !s.CopyScreenshot), s.CopyScreenshot, disabled: !s.Screenshots));

            m.Add(Menu.Line());
            m.Add(Menu.Header(L("Hang what you copy")));
            m.Add(Menu.Item(L("Images"), () => Flip(() => s.HangImages = !s.Images), s.Images));
            m.Add(Menu.Item(L("Text"), () => Flip(() => s.HangText = !s.HangText), s.HangText));
            m.Add(Menu.Item(L("Links"), () => Flip(() => s.HangLinks = !s.HangLinks), s.HangLinks));
            m.Add(Menu.Item(L("Files"), () => Flip(() => s.HangFiles = !s.HangFiles), s.HangFiles));
            m.Add(Menu.Item(L("Fetch web pictures"), () => Flip(() => s.FetchImages = !s.FetchImages), s.FetchImages, disabled: !s.Images));
            var secrets = new List<MenuItem> { Menu.Choice(L("Off"), s.PasswordSeconds == 0, () => Flip(() => s.PasswordSeconds = 0)), Menu.Line(), Menu.Header(L("Keep hidden on the line for")) };
            foreach (var n in Settings.PasswordChoices) secrets.Add(Menu.Choice(n % 60 == 0 ? n / 60 + " " + L("minutes") : n + " " + L("Win: seconds"), s.PasswordSeconds == n, () => Flip(() => s.PasswordSeconds = n)));
            m.Add(Menu.Sub(L("Passwords"), secrets));

            m.Add(Menu.Line());
            m.Add(Menu.Header(L("Compress")));
            m.Add(Menu.Sub(L("Strength"),
                Menu.Choice(L("Light (lossless)"), s.Level == "light", () => SetLevel("light")),
                Menu.Choice(L("Normal (hard to tell apart)"), s.Level == "normal", () => SetLevel("normal")),
                Menu.Choice(L("Strong (smaller)"), s.Level == "strong", () => SetLevel("strong")),
                Menu.Line(),
                Menu.Item(F("Originals are kept for %d days", Optimiser.KeepDays), null, disabled: true)));
            m.Add(Menu.Item(L("Open originals folder"), () => { Directory.CreateDirectory(Optimiser.BackupRoot); Open(Optimiser.BackupRoot); }));
            if (Settings.Paused)
            {
                m.Add(Menu.Item(s.PausedUntil > 0 ? F("Paused until %@", new DateTime(s.PausedUntil).ToString("t")) : L("Until turned back on"), null, disabled: true));
                m.Add(Menu.Item(L("Resume compressing"), () => { s.PausedUntil = 0; Settings.Save(); RefreshIcon(); }));
            }
            else m.Add(Menu.Sub(L("Pause compressing"),
                Menu.Item(L("For an hour"), () => { s.PausedUntil = DateTime.Now.AddHours(1).Ticks; Settings.Save(); RefreshIcon(); }),
                Menu.Item(L("Until turned back on"), () => { s.PausedUntil = -1; Settings.Save(); RefreshIcon(); })));
            if (running) m.Add(Menu.Item(L("Stop compressing"), StopCompressing));
            else
            {
                m.Add(Menu.Item(L("Compress Files…"), () => PickAndCompress(false)));
                m.Add(Menu.Item(L("Win: Compress a Folder…"), () => PickAndCompress(true)));
            }
            if (lastBatch.Count > 0 && !running) m.Add(Menu.Item(F("Restore the %d just compressed", lastBatch.Count), RestoreBatch));

            m.Add(Menu.Line());
            var bring = new List<MenuItem> { Menu.Item(L("When something new hangs"), () => Flip(() => s.ShowOnNew = !s.ShowOnNew), s.ShowOnNew), Menu.Line() };
            bring.Add(Menu.Item(L("Win: At the top of the screen"), () => { Flip(() => s.RevealAtTop = !s.RevealAtTop); if (s.RevealAtTop) RevealArea.Preview(); }, s.RevealAtTop));
            // Choosing where also turns it on, as on the Mac.
            var areas = RevealArea.Fixed.Select(a => Menu.Choice(RevealArea.Title(a), s.RevealArea == a, () => SetArea(a))).ToList();
            areas.Add(Menu.Line());
            areas.Add(Menu.Choice(L("Custom…"), s.RevealArea == "custom", DrawArea));
            bring.Add(Menu.Sub(L("Area"), areas));
            var delays = new[] { "Short wait", "Medium wait", "Long wait", "Very long wait" };
            bring.Add(new MenuItem { Text = L("Delay"), Items = delays.Select((d, i) => Menu.Choice(L(d), s.RevealDelay == i, () => Flip(() => s.RevealDelay = i))).ToList(), Disabled = !s.RevealAtTop });
            bring.Add(Menu.Line());
            bring.Add(Menu.Item(L("Over full screen apps"), () => Flip(() => s.OverFullScreen = !s.OverFullScreen), s.OverFullScreen));
            var desktop = Shell.CurrentDesktop();
            bring.Add(Menu.Item(L("Only on this desktop"), () => Flip(() => s.Desktop = s.Desktop == desktop ? "" : desktop), s.Desktop.Length > 0 && s.Desktop == desktop, disabled: desktop == null));
            m.Add(Menu.Sub(L("Bring the line down"), bring));

            var counts = new[] { 10, 20, 50, 100 };
            var keep = new List<MenuItem> { Menu.Choice(L("As many as fit"), s.Keep == 0, () => SetKeep(0)) };
            foreach (var n in counts) keep.Add(Menu.Choice(F("%d photos", n), s.Keep == n, () => SetKeep(n)));
            bool ownCount = s.Keep > 0 && !counts.Contains(s.Keep);
            keep.Add(Menu.Choice(L("Custom…") + (ownCount ? "\t" + F("%d photos", s.Keep) : ""), ownCount, () => { if (NumberWindow.Count(s.Keep > 0 ? s.Keep : Math.Min(Settings.MaxKeep, CliPeg.Line.FitCount)) is int n) SetKeep(n); }));
            keep.Add(Menu.Line());
            keep.Add(Menu.Header(L("For how long")));
            keep.Add(Menu.Choice(L("Always"), s.KeepMinutes == 0, () => SetMinutes(0)));
            var days = new[] { 1, 7, 30 };
            foreach (var n in days) keep.Add(Menu.Choice(n + " " + L("days"), s.KeepMinutes == n * 1440, () => SetMinutes(n * 1440)));
            bool ownTime = s.KeepMinutes > 0 && !days.Any(x => x * 1440 == s.KeepMinutes);
            keep.Add(Menu.Choice(L("Custom…") + (ownTime ? "\t" + Duration(s.KeepMinutes) : ""), ownTime, () => { if (NumberWindow.Time(s.KeepMinutes > 0 ? s.KeepMinutes : 1440) is int n) SetMinutes(n); }));
            // In CliPeg's own folder nobody would find it again: from there it always goes to the Recycle Bin.
            if (s.ShotFolder.Length > 0)
            {
                keep.Add(Menu.Line());
                keep.Add(Menu.Header(L("When the line is full")));
                keep.Add(Menu.Choice(L("Leave the oldest in its folder"), !s.OverflowToTrash, () => Flip(() => s.OverflowToTrash = false)));
                keep.Add(Menu.Choice(L("Move the oldest to the Trash"), s.OverflowToTrash, () => Flip(() => s.OverflowToTrash = true)));
            }
            m.Add(Menu.Sub(L("Keep on line"), keep));
            m.Add(Menu.Sub(L("Size"),
                Menu.Choice(L("Small"), s.Size == 0, () => SetSize(0)),
                Menu.Choice(L("Medium"), s.Size == 1, () => SetSize(1)),
                Menu.Choice(L("Large"), s.Size == 2, () => SetSize(2))));
            m.Add(Menu.Sub(L("Appearance"),
                Menu.Choice(L("Same as System Settings"), s.Appearance == 0, () => SetAppearance(0)),
                Menu.Choice(L("Light appearance"), s.Appearance == 1, () => SetAppearance(1)),
                Menu.Choice(L("Dark appearance"), s.Appearance == 2, () => SetAppearance(2)),
                Menu.Choice(L("Light by day, dark at night"), s.Appearance == 3, () => SetAppearance(3)),
                Menu.Line(),
                Menu.Item(L("Light from 7:00 to 19:00"), null, disabled: true)));
            m.Add(Menu.Sub(L("Clothespin color"), TrayIcons.Pins.Select(p => Menu.Choice(L(p.name), s.PinColor == p.key, () => Flip(() => s.PinColor = p.key))).ToList()));
            m.Add(Menu.Item(L("Zoom on hover"), () => { Flip(() => s.Zoom = !s.Zoom); Zoom.Hide(); }, s.Zoom));
            var shortcuts = new List<MenuItem>();
            foreach (var (name, id) in new[] { ("Show line", KeyHook.Main), ("Search the line", KeyHook.Search), ("Take everything down", KeyHook.Clear) })
            {
                if (shortcuts.Count > 0) shortcuts.Add(Menu.Line());
                shortcuts.Add(Menu.Header(L(name)));
                shortcuts.Add(Menu.Item(L("Change Shortcut…") + KeysText(id), () => ChangeShortcut(id)));
                shortcuts.Add(Menu.Item(L("None"), () => { SetKeys(id, 0, 0); RegisterHotkey(); }, Keys(id).key == 0));
            }
            m.Add(Menu.Sub(L("Shortcut"), shortcuts));

            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Sounds"), () => { Flip(() => s.Sounds = !s.Sounds); Sound.Play(Sound.Kind.Hang); }, s.Sounds));
            m.Add(Menu.Item(L("Win: Start with Windows"), () => Settings.StartWithWindows = !Settings.StartWithWindows, Settings.StartWithWindows));
            m.Add(Menu.Item(L("Win: Compress in File Explorer"), () =>
            {
                // The tick is what is really there. Not written: it stays so, and it says so.
                bool on = !Explorer.IsOn();
                if (!Explorer.Register(on)) { App.Say(L("Win: Could not change the File Explorer menu")); return; }
                s.ExplorerMenu = on; Settings.Save();
            }, Explorer.IsOn()));
            // CliPeg looks for no updates itself, as on the Mac: the releases page says whether there is a newer one.
            m.Add(Menu.Item("CliPeg " + App.Version, null, disabled: true));
            m.Add(Menu.Item(L("Check for Updates…"), () => Open(App.UpdatesUrl)));
            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Quit CliPeg"), Quit));
            return m;
        }

        /// 1 days 6 hours 30 minutes, leaving out what is 0.
        internal static string Duration(int minutes) => string.Join(" ", new[] { (minutes / 1440, "days"), (minutes % 1440 / 60, "hours"), (minutes % 60, "minutes") }.Where(p => p.Item1 > 0).Select(p => p.Item1 + " " + L(p.Item2)));

        void KeepDown()
        {
            Flip(() => Settings.S.KeepDown = !Settings.S.KeepDown);
            if (Settings.S.KeepDown) { if (!Line.IsVisible) Line.Open(); } else Line.LetGo();
        }

        void SetArea(string area) { Flip(() => { Settings.S.RevealArea = area; Settings.S.RevealAtTop = true; }); RevealArea.Preview(); }

        void DrawArea()
        {
            var (screen, k) = Look.Screen();
            var s = Settings.S;
            var start = RevealArea.Parse(s.RevealSpans);
            if (start.Count == 0) start = RevealArea.Spans(s.RevealArea == "icon" ? "middle" : s.RevealArea, "", screen.Width);
            // Once the menu has closed, so the editor takes the keys.
            ui.BeginInvoke((Action)(() => AreaEditor.Open(start, kept => { s.RevealSpans = RevealArea.Write(kept); SetArea("custom"); })), DispatcherPriority.Background);
        }

        void ChooseShotFolder()
        {
            var f = Dialogs.Pick(Tray.Handle, L("Screenshot location"), true).FirstOrDefault();
            if (f == null) return;
            try
            {
                var probe = System.IO.Path.Combine(f, ".clipeg-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, ""); File.Delete(probe);
            }
            catch (Exception e) { Log.Write("shot folder", e.Message); App.Say(L("Could not use the screenshot folder") + "\n" + L("Choose a writable folder and try again.")); return; }
            Flip(() => Settings.S.ShotFolder = f);
        }

        void AddFolder()
        {
            foreach (var f in Dialogs.Pick(Tray.Handle, L("Add Folder…").TrimEnd('…', '.'), true, L("Watch")))
                if (Settings.S.Folders.Count < Settings.MaxFolders && !Settings.S.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) Settings.S.Folders.Add(f);
            Settings.Save();
            Capture.Watch();
        }

        void Flip(Action change) { change(); Settings.Save(); RefreshIcon(); }
        void SetLevel(string l) { Settings.S.Level = l; Settings.Save(); }
        void SetKeep(int n) { Settings.S.Keep = n; Settings.Save(); CliPeg.Line.Trim(); CliPeg.Line.Touch(); }
        void SetMinutes(int n) { Settings.S.KeepMinutes = n; Settings.Save(); CliPeg.Line.Trim(); CliPeg.Line.Touch(); }
        void SetSize(int n) { Settings.S.Size = n; Settings.Save(); Line.Relayout(); }
        void SetAppearance(int n) { Settings.S.Appearance = n; Settings.Save(); Line.Retheme(); }
        DispatcherTimer appearance;

        void OpenScreenshots()
        {
            var d = Capture.ScreenshotsFolder;
            if (d == null) return;
            Directory.CreateDirectory(d);
            Open(d);
        }

        /// False, and said, when nothing opens it: no app for the file, a drive that is not there.
        public static bool Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); return true; }
            catch (Exception e)
            {
                Log.Write("open", e.Message);
                App.Say(L("Could not open it") + "\n" + System.IO.Path.GetFileName(path.TrimEnd('\\')) + "\n" + L("No app opens this file, or it was moved or deleted."));
                return false;
            }
        }

        void SetKeys(int id, uint mods, uint key)
        {
            var s = Settings.S;
            if (id == KeyHook.Search) { s.SearchMods = mods; s.SearchKey = key; }
            else if (id == KeyHook.Clear) { s.ClearMods = mods; s.ClearKey = key; }
            else { s.HotMods = mods; s.HotKey = key; }
            Settings.Save();
        }

        void ChangeShortcut(int id)
        {
            // While a new one is chosen, the old ones stay out of the way.
            ReleaseKeys();
            var (mods, key) = Keys(id);
            var w = new ShortcutWindow(mods, key);
            if (w.ShowDialog() != true) { RegisterHotkey(); return; }
            foreach (int other in new[] { KeyHook.Main, KeyHook.Search, KeyHook.Clear })
                if (other != id && w.Key != 0 && Keys(other) == (w.Mods, w.Key))
                { App.Say(F("Win: shortcut taken", Keys(w.Mods, w.Key)), NoticeKind.Info); RegisterHotkey(); return; }
            SetKeys(id, w.Mods, w.Key);
            RegisterHotkey(id);
        }

        public void Quit()
        {
            Capture.Close();
            Undo.Empty(); // what waited to be put back goes with CliPeg
            CliPeg.Line.Save();
            Settings.Save();
            ReleaseKeys();
            Tray.Dispose();
            Line.Close();
            Application.Current.Shutdown();
        }
    }
}
