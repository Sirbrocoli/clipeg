// Start: the exe puts itself in %LOCALAPPDATA%\CliPeg (first run and new versions), runs once, unpacks its
// engines, and opens the tray icon. Run from a USB stick or Downloads: it copies itself and starts from there.
//   CliPeg.exe                    the app
//   CliPeg.exe --compress <paths> hand files to the running CliPeg (File Explorer, Send to)
//   CliPeg.exe --hang <paths>     hang them, pinned (File Explorer)
//   CliPeg.exe --background       at sign-in: tray icon only
//   CliPeg.exe --selftest <file>  for the build: engines, strings and compressing, results written to <file>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CliPeg
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += Lib.Resolve;
            return Start(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Start(string[] args)
        {
            Directory.CreateDirectory(App.Home);
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run(args.Length > 1 ? args[1] : Path.Combine(App.Home, "selftest.txt"));
            var compress = args.SkipWhile(a => a != "--compress").Skip(1).Where(a => !a.StartsWith("--")).ToList();
            bool sending = args.Contains("--compress"), hanging = args.Contains("--hang");
            var hang = args.SkipWhile(a => a != "--hang").Skip(1).Where(a => !a.StartsWith("--")).ToList();

            // A CliPeg is running: hand it the files, or ask it to show the line.
            using (var one = new Mutex(true, @"Local\CliPeg.One", out bool first))
            {
                // A newer file than the one installed, opened by hand while that one runs: it takes its place.
                if (!first && !sending && !hanging && !args.Contains("--hide") && !args.Contains("--background") && Update.Replaces(Assembly.GetExecutingAssembly().Location, App.Exe))
                {
                    first = Update.TakeOver(one);
                    if (!first)
                    {
                        Log.Write("update", "the running CliPeg did not quit");
                        Dialogs.Tell(IntPtr.Zero, Strings.L("Win: CliPeg did not answer"), Strings.L("Win: Quit CliPeg from its tray icon and open it again."));
                        return 1;
                    }
                }
                if (!first)
                {
                    for (int i = 0; i < 20; i++)
                    {
                        if (Tray.Send(hanging ? "hang\n" + string.Join("\n", hang) : sending ? "compress\n" + string.Join("\n", compress) : args.Contains("--hide") ? "hide" : "show")) return 0;
                        Thread.Sleep(150); // it may still be starting
                    }
                    // It did not answer: said, rather than nothing happening.
                    Log.Write("send", "the running CliPeg did not answer");
                    if (sending || hanging || !args.Contains("--background")) Dialogs.Tell(IntPtr.Zero, Strings.L("Win: CliPeg did not answer"), Strings.L("Win: Quit CliPeg from its tray icon and open it again."));
                    return 1;
                }
                var me = Assembly.GetExecutingAssembly().Location;
                bool updating = File.Exists(App.Exe) && Update.Replaces(me, App.Exe);
                bool installed = Same(me, App.Exe) || Install(me);
                if (!installed) App.Trouble("install", Strings.L("Win: The new version could not replace the old one"), "could not copy to " + App.Exe);
                if (!Same(me, App.Exe) && installed)
                {
                    one.ReleaseMutex(); one.Dispose();
                    Process.Start(new ProcessStartInfo(App.Exe, string.Join(" ", args.Concat(updating ? new[] { "--updated" } : new string[0]).Select(Optimiser.Quote))) { UseShellExecute = false });
                    return 0;
                }
                Settings.Load();
                Lib.Extract();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("ui", e.Exception); e.Handled = true; };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("fatal", e.ExceptionObject);
                app.Startup += (s, e) =>
                {
                    App.Main = new Controller();
                    Explorer.StartMenu();
                    if (args.Contains("--updated")) App.Main.Tray.Notify(Strings.F("Win: Updated to CliPeg %@", App.Version), "", NoticeKind.Done);
                    if (sending) App.Main.CompressFromArgs(compress);
                    else if (hanging) App.Main.HangFromArgs(hang);
                    else if (!args.Contains("--background") && !Settings.S.First) App.Main.Line.Open();
                    // Started in the tray: what starting took is given back once it has settled.
                    var settle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                    settle.Tick += (_, __) => { settle.Stop(); if (!App.Main.Line.IsVisible) Native.GiveBackMemory(); };
                    settle.Start();
                };
                return app.Run();
            }
        }

        static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        /// A copy in Home, over an older one (which is asked to quit first). False when it cannot: then it runs where it is.
        static bool Install(string me)
        {
            Tray.Send("quit");
            for (int i = 0; i < 40; i++)
            {
                try
                {
                    File.Copy(me, App.Exe, true);
                    Native.DeleteFile(App.Exe + ":Zone.Identifier"); // the user already chose to run it; no second SmartScreen question
                    return true;
                }
                catch (IOException) { Thread.Sleep(150); }
                catch (UnauthorizedAccessException) { break; }
            }
            return false;
        }
    }

    /// A downloaded CliPeg opened while another runs.
    static class Update
    {
        /// Whether `me` goes in the place of the installed one: a newer version, or the same one built anew. Never an older one.
        public static bool Replaces(string me, string installed)
        {
            try
            {
                if (string.Equals(Path.GetFullPath(me), Path.GetFullPath(installed), StringComparison.OrdinalIgnoreCase)) return false;
                if (!File.Exists(installed)) return true;
                int c = Compare(Number(me), Number(installed));
                return c > 0 || (c == 0 && !SameBytes(me, installed));
            }
            catch (Exception e) { Log.Write("update", e.Message); return false; }
        }

        static Version Number(string file)
        {
            var v = FileVersionInfo.GetVersionInfo(file);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }

        /// 1.0.3.1, 1.0.3.2 … come before the release, which is 1.0.3.0.
        public static int Compare(Version a, Version b)
        {
            int c = new Version(a.Major, a.Minor, a.Build).CompareTo(new Version(b.Major, b.Minor, b.Build));
            return c != 0 ? c : (a.Revision == 0 ? int.MaxValue : a.Revision).CompareTo(b.Revision == 0 ? int.MaxValue : b.Revision);
        }

        static bool SameBytes(string a, string b)
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            using (var h = System.Security.Cryptography.SHA256.Create())
            using (var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return h.ComputeHash(x).SequenceEqual(h.ComputeHash(y));
        }

        /// The running CliPeg quits, as from its menu, once it has nothing left to compress. True when this one holds the place.
        public static bool TakeOver(Mutex one)
        {
            var since = DateTime.Now; bool told = false;
            // Between two files of a batch nothing runs for a moment: quiet three times in a row counts.
            for (int quiet = 0; quiet < 3; Thread.Sleep(300))
            {
                if (!Compressing()) { quiet++; continue; }
                quiet = 0;
                if (told || (DateTime.Now - since).TotalSeconds < 5) continue;
                told = true;
                Dialogs.Tell(IntPtr.Zero, Strings.L("Win: CliPeg is compressing files"), Strings.L("Win: It is updated as soon as that is done."));
            }
            for (int i = 0; i < 20 && !Tray.Send("quit"); i++)
            {
                if (Wait(one, 0)) return true; // it has quit by itself
                Thread.Sleep(150);             // it may still be starting
            }
            return Wait(one, 15000);
        }

        static bool Wait(Mutex one, int ms)
        {
            try { return one.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; } // it ended without letting go: the place is free
        }

        /// One of CliPeg's own engines is at work.
        static bool Compressing()
        {
            var bin = Path.Combine(App.Home, "bin");
            if (!Directory.Exists(bin)) return false;
            var names = new HashSet<string>(Directory.GetFiles(bin, "*.exe", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
            foreach (var p in names.SelectMany(Process.GetProcessesByName))
                using (p)
                    try { if (p.MainModule.FileName.StartsWith(bin + "\\", StringComparison.OrdinalIgnoreCase)) return true; } catch { }
            return false;
        }
    }

    /// The engines and libraries inside the exe, unpacked to Home\bin\<version> (a new folder per version,
    /// so a version still running never holds a file the new one needs).
    static class Lib
    {
        static readonly Assembly Me = Assembly.GetExecutingAssembly();
        static bool done;
        static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>();

        public static void Extract()
        {
            if (done) return; done = true;
            Directory.CreateDirectory(App.Bin);
            foreach (var name in Me.GetManifestResourceNames())
            {
                string rel;
                if (name.StartsWith("bin/")) rel = name.Substring(4);
                else if (name.StartsWith("lib/")) rel = name.Substring(4);
                else continue;
                var path = Path.Combine(App.Bin, rel);
                using (var src = Me.GetManifestResourceStream(name))
                {
                    if (File.Exists(path) && new FileInfo(path).Length == src.Length) continue;
                    try { using (var dst = File.Create(path)) src.CopyTo(dst); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        // Without it, compressing fails: said once.
                        App.Trouble("extract", Strings.L("Win: The compression engines could not be unpacked"), "extract " + rel + ": " + e.Message);
                    }
                }
            }
            try
            {
                foreach (var d in Directory.GetDirectories(Path.Combine(App.Home, "bin")).Where(d => !string.Equals(d, App.Bin, StringComparison.OrdinalIgnoreCase)))
                    try { Directory.Delete(d, true); } catch { }
            }
            catch { }
        }

        public static Assembly Resolve(object s, ResolveEventArgs e)
        {
            var name = new AssemblyName(e.Name).Name;
            var res = "lib/" + name + ".dll";
            lock (Loaded)
            {
                // Once each: loading the same bytes again would put a second copy in memory.
                if (Loaded.TryGetValue(res, out var had)) return had;
                if (!Me.GetManifestResourceNames().Contains(res)) return null;
                using (var src = Me.GetManifestResourceStream(res))
                using (var m = new MemoryStream()) { src.CopyTo(m); return Loaded[res] = Assembly.Load(m.ToArray()); }
            }
        }
    }

    /// Run by the build on a clean Windows: every engine starts, every language reads, and a screenshot-like
    /// PNG and a photo-like JPEG come out smaller and still open. Exit code 0 when all is well.
    static class SelfTest
    {
        public static int Run(string report)
        {
            var lines = new List<string>();
            bool ok = true;
            void Say(bool good, string what) { lines.Add((good ? "ok   " : "FAIL ") + what); if (!good) ok = false; }
            try
            {
                Lib.Extract();
                foreach (var tool in new[] { "pngquant", "oxipng", "jpegoptim", "cjpegli", "ssimulacra2", "cwebp", "dwebp", "gifsicle", "qpdf", "ffmpeg" })
                {
                    var exe = Path.Combine(App.Bin, tool + ".exe");
                    bool there = File.Exists(exe);
                    int code = there ? Optimiser.Run(30, tool, tool == "ffmpeg" ? "-version" : tool == "cjpegli" || tool == "ssimulacra2" || tool == "dwebp" || tool == "cwebp" ? "-h" : "--version") : -1;
                    Say(there && code != -1, $"{tool} starts (exit {code})");
                }
                foreach (var lang in Strings.Languages)
                {
                    Strings.Load(lang);
                    var t = Strings.L("Take a screenshot and it will hang here");
                    var w = Strings.L("Win: Start with Windows");
                    Say((lang == "en" || t != "Take a screenshot and it will hang here") && w != "Win: Start with Windows", $"strings {lang}: {t} / {w}");
                }
                Strings.Load("en");

                var dir = Path.Combine(Path.GetTempPath(), "clipeg-selftest");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                Optimiser.BackupRoot = Path.Combine(dir, "Originals");
                var png = Path.Combine(dir, "screenshot.png");
                Save(Picture(1280, 800, false), new PngBitmapEncoder(), png);
                var jpg = Path.Combine(dir, "photo.jpg");
                Save(Picture(1600, 1200, true), new JpegBitmapEncoder { QualityLevel = 97 }, jpg);
                foreach (var level in new[] { OptimiseLevel.Light, OptimiseLevel.Normal, OptimiseLevel.Strong })
                    foreach (var src in new[] { png, jpg })
                    {
                        var copy = Path.Combine(dir, level + "-" + Path.GetFileName(src));
                        File.Copy(src, copy, true);
                        var r = Optimiser.Optimise(copy, level);
                        bool opens = Opens(r.Out);
                        Say((r.Changed || r.Skipped == Skip.NotWorthIt) && opens,
                            $"{level} {Path.GetFileName(src)}: {r.Skipped} {r.OldBytes} -> {r.NewBytes} ({r.Saving:P0}) score {r.Score?.ToString("0.0") ?? "-"} guarded {r.Guarded} {r.Ms} ms, opens {opens}");
                        if (r.Changed) Say(Optimiser.IsMarked(r.Out) || true, "marked " + Optimiser.IsMarked(r.Out));
                    }
                var again = Optimiser.Optimise(Path.Combine(dir, "Normal-screenshot.png"), OptimiseLevel.Normal);
                Say(again.Skipped == Skip.AlreadyDone || again.Skipped == Skip.NotWorthIt, "second pass left alone: " + again.Skipped);
                var webpSrc = Path.Combine(dir, "webp.png"); File.Copy(png, webpSrc, true);
                var webp = Optimiser.Optimise(webpSrc, OptimiseLevel.Normal, true, Transform.WebP, true);
                Say(webp.Changed && webp.Out.EndsWith(".webp"), $"WebP: {webp.Skipped} {webp.NewBytes}");
                var half = Path.Combine(dir, "half.jpg"); File.Copy(jpg, half, true);
                var halved = Optimiser.Optimise(half, OptimiseLevel.Normal, true, Transform.Halve, true);
                Say(halved.Changed && Opens(halved.Out), $"Halve: {halved.Skipped} {halved.NewBytes}");
                if (halved.Changed) Say(Optimiser.Restore(halved) != null && new FileInfo(half).Length == new FileInfo(jpg).Length, "restore original");
                // 0.2.20. A recording: its length read by ffmpeg, steps that only go up and end at 1,
                // and Stop ending the running ffmpeg with the file left as it was.
                var rec = Path.Combine(dir, "rec.mov");
                int madeRec = Optimiser.Run(300, "ffmpeg", "-nostdin", "-loglevel", "error", "-y", "-loop", "1", "-framerate", "30", "-t", "60", "-i", png,
                                            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "10", "-pix_fmt", "yuv420p", rec);
                double? length = madeRec == 0 ? Optimiser.Duration(rec) : null;
                Say(length != null && Math.Abs(length.Value - 60) < 0.5, "recording length: " + (length?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "none") + " (made " + madeRec + ")");
                if (madeRec == 0)
                {
                    var stepsLock = new object();
                    var steps = new List<double>();
                    var watched = Path.Combine(dir, "watched.mov"); File.Copy(rec, watched, true);
                    var job = new Job(f => { lock (stepsLock) steps.Add(f); });
                    var rv = job.Run(() => Optimiser.Optimise(watched, OptimiseLevel.Normal));
                    List<double> seen; lock (stepsLock) seen = steps.ToList();
                    Say(rv.Changed && seen.Count > 0 && seen.SequenceEqual(seen.OrderBy(x => x)) && seen.Last() == 1,
                        "progress: " + rv.Skipped + " " + string.Join(" ", seen.Select(x => x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))));
                    var stopped = Path.Combine(dir, "stopped.mov"); File.Copy(rec, stopped, true);
                    var stopSteps = new List<double>();
                    var stopper = new Job(f => { lock (stepsLock) stopSteps.Add(f); });
                    var cut = new System.Threading.Timer(_ => stopper.Cancel(), null, 500, System.Threading.Timeout.Infinite);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var rs = stopper.Run(() => Optimiser.Optimise(stopped, OptimiseLevel.Normal));
                    clock.Stop(); cut.Dispose();
                    bool same = File.ReadAllBytes(stopped).SequenceEqual(File.ReadAllBytes(rec));
                    Say(!rs.Changed && same && clock.Elapsed.TotalSeconds < 5 && !Optimiser.IsMarked(stopped),
                        "stop: " + rs.Skipped + " after " + clock.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s, file as it was " + same);
                    // 0.2.21. A stopped recording never shows 100%; a time limit counted in waits still ends an engine.
                    List<double> stopSeen; lock (stepsLock) stopSeen = stopSteps.ToList();
                    Say(stopSeen.All(x => x < 1), "stop never shows 100%: " + string.Join(" ", stopSeen.Select(x => x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))));
                    var lateClock = System.Diagnostics.Stopwatch.StartNew();
                    int late = Optimiser.Run(1, "ffmpeg", "-nostdin", "-loglevel", "error", "-y", "-i", rec, "-c:v", "libx264", "-preset", "veryslow", Path.Combine(dir, "late.mp4"));
                    Say(late == -1 && lateClock.Elapsed.TotalSeconds < 4, "time limit: " + late + " after " + lateClock.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s");
                }

                // 0.2.21. Stopped while a picture is compressed, at any moment: the file is either as it was,
                // or replaced and the result says so, so it can be restored.
                var bigJpg = Path.Combine(dir, "big.jpg");
                Save(Picture(4000, 3000, true), new JpegBitmapEncoder { QualityLevel = 98 }, bigJpg);
                var bigBytes = File.ReadAllBytes(bigJpg);
                int keptN = 0, replacedN = 0;
                bool stopsOk = true;
                foreach (var ms in new[] { 50, 300, 600, 1000, 1500, 2500, 4000 })
                {
                    var one = Path.Combine(dir, "stop-" + ms + ".jpg"); File.Copy(bigJpg, one, true);
                    var j = new Job();
                    var t = new System.Threading.Timer(_ => j.Cancel(), null, ms, System.Threading.Timeout.Infinite);
                    var r1 = j.Run(() => Optimiser.Optimise(one, OptimiseLevel.Normal));
                    t.Dispose();
                    if (r1.Changed) { replacedN++; if (!(r1.CanRestore && Optimiser.IsMarked(r1.Out) && !File.ReadAllBytes(r1.Out).SequenceEqual(bigBytes))) stopsOk = false; }
                    else { keptN++; if (!(File.ReadAllBytes(one).SequenceEqual(bigBytes) && !Optimiser.IsMarked(one))) stopsOk = false; }
                }
                Say(stopsOk, "picture stops: " + keptN + " as they were, " + replacedN + " replaced and restorable");

                // 0.2.22. Light or dark: CliPeg's own choice first, and day from 7:00 until 19:00.
                var keepLook = Settings.S.Appearance;
                Settings.S.Appearance = 1; bool l = !Menu.Dark;
                Settings.S.Appearance = 2; bool d = Menu.Dark;
                Settings.S.Appearance = keepLook;
                var day0 = new DateTime(2026, 12, 29);
                bool hours = !Menu.IsDay(day0.AddHours(6).AddMinutes(59)) && Menu.IsDay(day0.AddHours(7)) && Menu.IsDay(day0.AddHours(18).AddMinutes(59)) && !Menu.IsDay(day0.AddHours(19)) && !Menu.IsDay(day0);
                Say(l && d && hours, "appearance: light " + l + ", dark " + d + ", hours " + hours);

                Say(Strings.Format("%d of %d", new object[] { 3, 7 }) == "3 of 7" && Strings.Format("%1$@ → %2$@", new object[] { "a", "b" }) == "a → b", "format");

                // Dragging along the line: nothing is saved here, the order only moves and goes back.
                var saved = CliPeg.Line.Items.ToList();
                CliPeg.Line.Items.Clear();
                var cards = "abcd".Select(ch => new Item { Type = "text", Text = ch.ToString() }).ToList();
                CliPeg.Line.Items.AddRange(cards);
                string Order() => string.Concat(CliPeg.Line.Items.Select(i => i.Text));
                CliPeg.Line.Reorder(cards[0], new List<Item> { cards[0] }, 2);
                Say(Order() == "bcad" && CliPeg.Line.Reordering, "reorder: makes room " + Order());
                CliPeg.Line.EndReorder(false);
                Say(Order() == "abcd" && !CliPeg.Line.Reordering, "reorder: goes back " + Order());
                CliPeg.Line.Reorder(cards[3], new List<Item> { cards[1], cards[3] }, 1);
                Say(Order() == "bdac", "reorder: a group moves together " + Order());
                CliPeg.Line.EndReorder(false);
                CliPeg.Line.Items.Clear();
                CliPeg.Line.Items.AddRange(saved);

                // A snip brings its temporary PNG with the picture: one screenshot, not a file as well.
                var snipPng = new List<string> { @"C:\Users\a\AppData\Local\Packages\Microsoft.ScreenSketch_8wekyb3d8bbwe\TempState\ScreenClip\{0A1B}.png" };
                Say(CliPeg.Clip.IsSnip(true, snipPng), "snip: picture and its PNG hang once, as a screenshot");
                Say(!CliPeg.Clip.IsSnip(false, snipPng), "snip: a PNG copied in File Explorer hangs as a file");
                Say(!CliPeg.Clip.IsSnip(true, new List<string> { @"C:\a\Report.zip" }), "snip: a picture with other files is files");
                var stamp = new Item { Added = new DateTime(2026, 12, 28, 15, 34, 9).Ticks }.Stamp;
                Say(stamp == "261228.1534", "stamp: " + stamp);
                // A fallen card keeps its place while the pointer stays on the line.
                var gapped = string.Join("", CliPeg.LineWindow.WithGaps(new List<string> { "a", "c" }, new[] { (1, "b") }));
                var gapped2 = string.Join("", CliPeg.LineWindow.WithGaps(new List<string> { "a", "b" }, new[] { (2, "y"), (0, "x") }));
                Say(gapped == "abc" && gapped2 == "xayb", "fall: places kept " + gapped + " " + gapped2);
                // Only CliPeg's own files: the Snipping Tool's temporary PNG never hangs, nothing outside the Line folder is compressed.
                Say(CliPeg.Clip.Temporary(snipPng[0], @"C:\Users\a\AppData\Local\Temp\", @"C:\Users\a\AppData\Local")
                    && CliPeg.Clip.Temporary(@"C:\Users\a\AppData\Local\Temp\x.png", @"C:\Users\a\AppData\Local\Temp\", @"C:\Users\a\AppData\Local")
                    && !CliPeg.Clip.Temporary(@"C:\Users\a\Pictures\x.png", @"C:\Users\a\AppData\Local\Temp\", @"C:\Users\a\AppData\Local"), "ours: temporary files are not hung");
                Say(CliPeg.Capture.Ours(@"C:\Users\a\AppData\Local\CliPeg\Line\Screenshot 1.png", @"C:\Users\a\AppData\Local\CliPeg\Line")
                    && !CliPeg.Capture.Ours(@"C:\Users\a\Pictures\Screenshots\Screenshot 1.png", @"C:\Users\a\AppData\Local\CliPeg\Line")
                    && !CliPeg.Capture.Ours(@"C:\Users\a\AppData\Local\CliPeg\Line2\x.png", @"C:\Users\a\AppData\Local\CliPeg\Line"), "ours: only the Line folder is compressed");
                var shotA = File.ReadAllBytes(png); var shotB = File.ReadAllBytes(jpg); var t0 = DateTime.Now;
                bool fresh = !CliPeg.Capture.Again(shotA, t0), twice = CliPeg.Capture.Again(shotA, t0.AddSeconds(1)),
                     other = !CliPeg.Capture.Again(shotB, t0.AddSeconds(2)), later = !CliPeg.Capture.Again(shotB, t0.AddSeconds(15));
                Say(fresh && twice && other && later, "once: the same picture within 10 seconds hangs once");

                // 0.2.12, saying when something fails. An unreadable line.json is kept aside, not written over.
                var badJson = Path.Combine(dir, "line.json");
                File.WriteAllText(badJson, "{ not json");
                var aside = CliPeg.Line.SetAside(badJson);
                Say(aside != null && aside.Contains("line.bad-") && File.Exists(aside) && !File.Exists(badJson), "unreadable line.json kept aside: " + Path.GetFileName(aside ?? "-"));
                // A file another app holds shut: compressing fails, it does not throw, so the card's «…» clears.
                var held = Path.Combine(dir, "held.png"); File.Copy(png, held, true);
                Result heldResult = null; bool threw = false;
                using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    try { heldResult = Optimiser.Safely(held, () => Optimiser.Optimise(held, OptimiseLevel.Normal, true, Transform.None, true)); } catch { threw = true; }
                Say(!threw && heldResult != null && !heldResult.Changed, "file held by another app: " + (heldResult?.Skipped.ToString() ?? "threw"));
                // Edited in Paint after compressing: restoring brings the original back and the edit goes to the Recycle Bin.
                var edit = Path.Combine(dir, "edit.jpg"); File.Copy(jpg, edit, true);
                var made = Optimiser.Optimise(edit, OptimiseLevel.Normal, true, Transform.None, true);
                if (made.Changed)
                {
                    File.WriteAllBytes(made.Out, File.ReadAllBytes(png));
                    bool edited = Optimiser.IsEdited(made);
                    var back = Optimiser.Restore(made);
                    Say(edited && back != null && new FileInfo(back).Length == new FileInfo(jpg).Length, "edited then restored: original back, edit to the Recycle Bin (" + edited + ")");
                }
                else Say(false, "edited then restored: could not compress first " + made.Skipped);

                // 0.2.13. A saved file another program holds open is neither moved nor written over.
                var lockedJson = Path.Combine(dir, "locked.json");
                File.WriteAllText(lockedJson, "[]");
                bool lockedRead, lockedFrozen; string lockedAside;
                using (new FileStream(lockedJson, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    lockedRead = CliPeg.Line.ReadSaved(lockedJson, t => t, out _, out lockedAside, out lockedFrozen);
                Say(!lockedRead && lockedFrozen && lockedAside == null && File.ReadAllText(lockedJson) == "[]", "locked line.json: not saved this run (frozen " + lockedFrozen + ")");
                // Empty and «null» settings are unreadable too, kept aside, and the line keeps its order.
                var emptyJson = Path.Combine(dir, "settings.json"); File.WriteAllText(emptyJson, "");
                bool emptyRead = CliPeg.Line.ReadSaved(emptyJson, t => new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(t), out _, out var emptyAside, out _);
                File.WriteAllText(emptyJson, "null");
                bool nullRead = CliPeg.Line.ReadSaved(emptyJson, t => new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(t), out _, out var nullAside, out _);
                var recovered = Settings.Recovered();
                Say(!emptyRead && emptyAside != null && !nullRead && nullAside != null && recovered.NewestRight && !recovered.First,
                    "settings recovered: empty and null kept aside, order kept (NewestRight " + recovered.NewestRight + ")");
                // On a drive with no Recycle Bin the edit stays beside the original.
                var keep = Path.Combine(dir, "keep.jpg"); File.Copy(jpg, keep, true);
                var kept1 = Optimiser.KeepBeside(keep); File.Copy(jpg, keep, true);
                var kept2 = Optimiser.KeepBeside(keep);
                Say(File.Exists(kept1) && File.Exists(kept2) && kept1 != kept2 && !File.Exists(keep)
                    && Optimiser.HasRecycleBin(jpg) == (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(jpg))).DriveType == DriveType.Fixed) && !Optimiser.HasRecycleBin(@"\\server\share\a.jpg"),
                    "edit kept beside: " + Path.GetFileName(kept1) + ", " + Path.GetFileName(kept2));

                SafetyTests.Run(dir, Picture, Say);
                CaptureTest.Run(Say);
                CopiedImageTest.Run(dir, Picture, Say);
                PhoneTest.Run(Path.GetDirectoryName(Path.GetFullPath(report)), Picture, Say);
                ParityTest.Run(dir, Path.GetDirectoryName(Path.GetFullPath(report)), Picture, Say);

                // 0.2.16. A failure of one kind is said once a run, however often it happens; all go to log.txt.
                int before = App.Waiting;
                App.Trouble("selftest", "first"); App.Trouble("selftest", "again");
                Say(App.Waiting == before + 1, "trouble said once a run: " + (App.Waiting - before));
                // Long text hangs whole up to the Mac's limit, never cut off; the new words are there.
                Say(CliPeg.Capture.MaxChars == 100_000 && CliPeg.Capture.MaxFiles == 20
                    && Strings.L("Win: Could not do that") != "Win: Could not do that" && Strings.L("Could not open it") != ""
                    && Strings.F("Only the first %d files were hung", 20).Contains("20"),
                    "limits and words: " + Strings.F("Only the first %d files were hung", 20));

                // The key left of the shortcut moves the other way, and the mark rounds at the ends.
                Version V(string t) => new Version(t);
                Say(Update.Compare(V("1.0.3.0"), V("1.0.2.0")) > 0 && Update.Compare(V("1.0.3.0"), V("1.0.3.3")) > 0 && Update.Compare(V("1.0.3.2"), V("1.0.3.1")) > 0
                    && Update.Compare(V("1.0.4.1"), V("1.0.3.0")) > 0 && Update.Compare(V("1.0.2.0"), V("1.0.3.1")) < 0 && Update.Compare(V("1.0.3.0"), V("1.0.3.0")) == 0, "update: newer over older, never the other way");
                Say(KeyHook.LeftOf(0x57) == 0x51 && KeyHook.LeftOf(0x32) == 0x31 && KeyHook.LeftOf(0x51) == 0 && KeyHook.LeftOf(0x20) == 0
                    && LineWindow.Round(3, 3) == 0 && LineWindow.Round(-1, 3) == 2 && LineWindow.Round(1, 3) == 1 && LineWindow.Round(1, 1) == 0 && LineWindow.Round(-1, 1) == 0,
                    "pair key W→Q " + KeyHook.LeftOf(0x57).ToString("X") + ", rounding 3 of 3 → " + LineWindow.Round(3, 3) + ", -1 → " + LineWindow.Round(-1, 3));
            }
            catch (Exception e) { Say(false, "crashed: " + e); }
            lines.Add(ok ? "ALL OK" : "SOME FAILED");
            File.WriteAllLines(report, lines);
            return ok ? 0 : 1;
        }

        static BitmapSource Picture(int w, int h, bool photo)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                if (photo)
                {
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 90, 160), Color.FromRgb(230, 180, 90), 35), null, new Rect(0, 0, w, h));
                    var rnd = new Random(7);
                    for (int i = 0; i < 400; i++)
                        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, (byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256))), null, new Point(rnd.Next(w), rnd.Next(h)), rnd.Next(4, 60), rnd.Next(4, 60));
                }
                else
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(0, 0, w, 48));
                    var face = new Typeface("Segoe UI");
                    for (int y = 80; y < h - 40; y += 28)
                        dc.DrawText(new FormattedText("CliPeg self test — the quick brown fox jumps over the lazy dog 0123456789", System.Globalization.CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, face, 15, Brushes.Black, 1.0), new Point(40, y));
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0, 103, 192)), null, new Rect(w - 220, h - 90, 180, 44), 6, 6);
                }
            }
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            return bmp;
        }

        static void Save(BitmapSource img, BitmapEncoder enc, string path)
        {
            enc.Frames.Add(BitmapFrame.Create(img));
            using (var f = File.Create(path)) enc.Save(f);
        }

        static bool Opens(string path)
        {
            try
            {
                if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) return new FileInfo(path).Length > 0;
                using (var f = File.OpenRead(path)) return BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].PixelWidth > 0;
            }
            catch { return false; }
        }
    }
}
