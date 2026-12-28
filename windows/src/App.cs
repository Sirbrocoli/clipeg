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
        bool hotkeyOk;

        public Controller()
        {
            ui = Dispatcher.CurrentDispatcher;
            CliPeg.Line.Load();
            Tray = new Tray();
            Line = new LineWindow(this);
            Capture = new Capture(ui);
            Capture.Hung += i => { if (Settings.S.ShowOnNew) Line.Peek(); };
            CliPeg.Line.Changed += RefreshIcon;

            Tray.Click += () => { if (Line.JustHidden) return; Line.Toggle(); };
            Tray.Menu += ShowMenu;
            Tray.Hotkey += id => Line.Shortcut(id == 2 ? -1 : 1);
            KeyHook.Pressed += step => Line.Shortcut(step);
            KeyHook.Step += d => Line.PickMove(d);
            KeyHook.Cancel += () => Line.PickCancel();
            Tray.ClipboardChanged += () => Capture.ClipboardChanged();
            Tray.ThemeChanged += () => ui.BeginInvoke((Action)(() => { RefreshIcon(); Line.Retheme(); }), DispatcherPriority.Background);
            // Light by day, dark at night: looked at every minute, so it also turns after sleep.
            appearance = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (s, e) => Line.Retheme(), ui);
            appearance.Start();
            Tray.Message += Received;
            RefreshIcon();
            RegisterHotkey(false);

            reveal = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (s, e) => Reveal(), ui);
            files = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (s, e) => { files.Stop(); CompressWaiting(); }, ui);
            files.Stop();
            reveal.Start();

            Optimiser.Batch.Post(Optimiser.CleanBackups);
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
        public string ShortcutText => Settings.S.HotKey == 0 ? L("None") : Keys(Settings.S.HotMods, Settings.S.HotKey);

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

        public void RegisterHotkey(bool tell)
        {
            Native.UnregisterHotKey(Tray.Handle, 1);
            Native.UnregisterHotKey(Tray.Handle, 2);
            KeyHook.Clear();
            hotkeyOk = true;
            if (Settings.S.HotKey == 0) return;
            // Windows keeps most Win combinations for itself and refuses to register them: those go through
            // the keyboard hook. The rest are ordinary hotkeys.
            if ((Settings.S.HotMods & Native.MOD_WIN) != 0) hotkeyOk = KeyHook.Set(Settings.S.HotMods, Settings.S.HotKey);
            else
            {
                hotkeyOk = Native.RegisterHotKey(Tray.Handle, 1, Settings.S.HotMods | Native.MOD_NOREPEAT, Settings.S.HotKey);
                // The key left of it moves the other way. Taken by another program, the arrows still do.
                uint pair = KeyHook.LeftOf(Settings.S.HotKey);
                if (hotkeyOk && pair != 0) Native.RegisterHotKey(Tray.Handle, 2, Settings.S.HotMods | Native.MOD_NOREPEAT, pair);
            }
            Log.Write("hotkey", (hotkeyOk ? "on: " : "failed: ") + ShortcutText + (KeyHook.IsOn ? " (hook)" : ""));
            if (!hotkeyOk)
            {
                App.Say(F("Win: shortcut taken", ShortcutText), NoticeKind.Info);
            }
        }

        // ---------- The pointer at the top of the screen ----------
        double rested;
        void Reveal()
        {
            if (!Settings.S.RevealAtTop || Line.IsVisible || Native.MouseButtons) { rested = 0; return; }
            Native.GetCursorPos(out var p);
            var (screen, _, _) = Native.MonitorAtPointer();
            int w = screen.Right - screen.Left;
            bool atTop = p.Y <= screen.Top + 1 && p.X > screen.Left + w * 0.25 && p.X < screen.Right - w * 0.25;
            if (!atTop || Native.FullScreenAppInFront(screen)) { rested = 0; return; }
            rested += 0.1;
            double[] waits = { 0.25, 0.5, 0.9, 1.5 };
            if (rested >= waits[Math.Max(0, Math.Min(3, Settings.S.RevealDelay))]) { rested = 0; Line.Open(); }
        }

        // ---------- Messages from a second CliPeg ----------
        void Received(string text)
        {
            text = text.TrimEnd('\0');
            var lines = text.Split('\n');
            if (lines[0] == "compress") { waiting.AddRange(lines.Skip(1).Where(l => l.Length > 0)); files.Stop(); files.Start(); }
            else if (lines[0] == "quit") Quit();
            else if (lines[0] == "hide") Line.HideLine();
            else Line.Open();
        }

        public void CompressFromArgs(IEnumerable<string> paths) { waiting.AddRange(paths); files.Stop(); files.Start(); }

        void CompressWaiting()
        {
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
            var s = Settings.S;
            var m = new List<MenuItem>();
            // In the Mac's order and words; what only Windows has sits where the Mac has its nearest kin.
            // The shortcut always shows beside it, and says so when it cannot be used.
            m.Add(Menu.Item((Line.IsVisible ? L("Hide line") : L("Show line")) + (s.HotKey != 0 ? "\t" + ShortcutText + (hotkeyOk ? "" : " " + L("Win: (unavailable)")) : ""), () => Line.Toggle()));
            m.Add(Menu.Item(L("Take everything down"), () => CliPeg.Line.TakeDownAll(), disabled: CliPeg.Line.Items.Count == 0));

            m.Add(Menu.Line());
            m.Add(Menu.Header(L("Screenshots")));
            m.Add(Menu.Item(L("Handle screenshots"), () => Flip(() => s.Screenshots = !s.Screenshots), s.Screenshots));
            m.Add(Menu.Item(L("Open screenshots folder"), OpenScreenshots));
            m.Add(Menu.Item(L("Copy each screenshot"), () => Flip(() => s.CopyScreenshot = !s.CopyScreenshot), s.CopyScreenshot, disabled: !s.Screenshots));

            m.Add(Menu.Line());
            m.Add(Menu.Header(L("Hang what you copy")));
            m.Add(Menu.Item(L("Text"), () => Flip(() => s.HangText = !s.HangText), s.HangText));
            m.Add(Menu.Item(L("Links"), () => Flip(() => s.HangLinks = !s.HangLinks), s.HangLinks));
            m.Add(Menu.Item(L("Files"), () => Flip(() => s.HangFiles = !s.HangFiles), s.HangFiles));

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
            var delays = new[] { "Short wait", "Medium wait", "Long wait", "Very long wait" };
            var bring = new List<MenuItem> { Menu.Item(L("When something new hangs"), () => Flip(() => s.ShowOnNew = !s.ShowOnNew), s.ShowOnNew), Menu.Line() };
            bring.Add(Menu.Item(L("Win: At the top of the screen"), () => Flip(() => s.RevealAtTop = !s.RevealAtTop), s.RevealAtTop));
            var delayItems = new List<MenuItem>();
            for (int i = 0; i < delays.Length; i++) { int k = i; delayItems.Add(Menu.Choice(L(delays[i]), s.RevealDelay == i, () => Flip(() => s.RevealDelay = k))); }
            bring.Add(new MenuItem { Text = L("Delay"), Items = delayItems, Disabled = !s.RevealAtTop });
            m.Add(Menu.Sub(L("Bring the line down"), bring));
            var keep = new List<MenuItem> { Menu.Choice(L("As many as fit"), s.Keep == 0, () => SetKeep(0)) };
            foreach (var n in new[] { 10, 20, 50, 100 }) keep.Add(Menu.Choice(F("%d photos", n), s.Keep == n, () => SetKeep(n)));
            keep.Add(Menu.Line());
            var days = new List<MenuItem> { Menu.Choice(L("Always"), s.KeepDays == 0, () => SetDays(0)) };
            foreach (var n in new[] { 1, 7, 30 }) days.Add(Menu.Choice(n + " " + L("days"), s.KeepDays == n, () => SetDays(n)));
            keep.Add(Menu.Sub(L("For how long"), days));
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
            m.Add(Menu.Sub(L("Shortcut"),
                Menu.Item(L("Change Shortcut…") + (s.HotKey != 0 ? "\t" + ShortcutText : ""), ChangeShortcut),
                Menu.Item(L("None"), () => { s.HotKey = 0; Settings.Save(); RegisterHotkey(false); }, s.HotKey == 0)));

            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Win: Start with Windows"), () => Settings.StartWithWindows = !Settings.StartWithWindows, Settings.StartWithWindows));
            m.Add(Menu.Item(L("Win: Compress in File Explorer"), () =>
            {
                // The tick is what is really there. Not written: it stays so, and it says so.
                bool on = !Explorer.IsOn();
                if (!Explorer.Register(on)) { App.Say(L("Win: Could not change the File Explorer menu")); return; }
                s.ExplorerMenu = on; Settings.Save();
            }, Explorer.IsOn()));
            // The app never connects to anything, as on the Mac: the releases page says whether there is a newer one.
            m.Add(Menu.Item("CliPeg " + App.Version, null, disabled: true));
            m.Add(Menu.Item(L("Check for Updates…"), () => Open(App.UpdatesUrl)));
            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Quit CliPeg"), Quit));
            Native.GetCursorPos(out var p);
            Menu.Show(Tray.Handle, m, p.X, p.Y, above: true);
        }

        void Flip(Action change) { change(); Settings.Save(); RefreshIcon(); }
        void SetLevel(string l) { Settings.S.Level = l; Settings.Save(); }
        void SetKeep(int n) { Settings.S.Keep = n; Settings.Save(); CliPeg.Line.Trim(); CliPeg.Line.Touch(); }
        void SetDays(int n) { Settings.S.KeepDays = n; Settings.Save(); CliPeg.Line.Trim(); CliPeg.Line.Touch(); }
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

        void ChangeShortcut()
        {
            // While a new one is chosen, the old one stays out of the way.
            Native.UnregisterHotKey(Tray.Handle, 1);
            Native.UnregisterHotKey(Tray.Handle, 2);
            KeyHook.Clear();
            var w = new ShortcutWindow(Settings.S.HotMods, Settings.S.HotKey);
            if (w.ShowDialog() != true) { RegisterHotkey(false); return; }
            Settings.S.HotMods = w.Mods; Settings.S.HotKey = w.Key;
            Settings.Save();
            RegisterHotkey(true);
        }

        public void Quit()
        {
            CliPeg.Line.Save();
            Settings.Save();
            Native.UnregisterHotKey(Tray.Handle, 1);
            Native.UnregisterHotKey(Tray.Handle, 2);
            KeyHook.Clear();
            Tray.Dispose();
            Line.Close();
            Application.Current.Shutdown();
        }
    }
}
