// 1.0.2.(5): what the Mac had and Windows did not. Run by --selftest (Program.cs). The new windows are also saved as
// pictures beside the report, to be looked at.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    static class ParityTest
    {
        static bool Until(Func<bool> done, double seconds)
        {
            var end = DateTime.Now.AddSeconds(seconds);
            while (!done() && DateTime.Now < end) Pump(30);
            return done();
        }
        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
        }

        static void Png(BitmapSource b, string path) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(path)) e.Save(f); }

        /// The window as it is drawn, on a mid grey so clear ones show.
        static bool Shoot(Window w, string shots, string name)
        {
            Pump(600);
            int x = (int)Math.Ceiling(w.ActualWidth), y = (int)Math.Ceiling(w.ActualHeight);
            if (x < 2 || y < 2) return false;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x7A, 0x8A, 0x9A)), null, new Rect(0, 0, x, y)); dc.DrawRectangle(new VisualBrush((Visual)w.Content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, x, y)); }
            var b = new RenderTargetBitmap(x, y, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            Png(b, Path.Combine(shots, "capture-look-" + name + ".png"));
            var px = new byte[x * y * 4]; b.CopyPixels(px, x * 4, 0);
            return px.Where((_, i) => i % 4 == 0).Distinct().Count() > 3; // not an empty sheet
        }

        public static void Run(string dir, string shots, Func<int, int, bool, BitmapSource> picture, Action<bool, string> say)
        {
            dir = Path.Combine(dir, "parity"); Directory.CreateDirectory(dir);
            var ui = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
            var had = Line.Items.ToList(); bool frozen = Line.Frozen;
            Line.Items.Clear(); Undo.Empty(); Line.Frozen = true; Sound.Muted = true; // nothing here is saved
            var s = Settings.S;
            try
            {
                Directory.CreateDirectory(Line.Folder);
                Item Own(string name) { var p = Path.Combine(Line.Folder, name); Png(picture(320, 200, false), p); return new Item { Path = p, Owned = true, Width = 320, Height = 200 }; }
                Item Theirs(string name) { var p = Path.Combine(dir, name); Png(picture(320, 200, true), p); return new Item { Type = "file", Path = p, Width = 320, Height = 200 }; }

                // ---- Put back
                s.Keep = 50;
                var a = Own("t-a.png"); var b = Theirs("t-b.png"); var c = new Item { Type = "text", Text = "note" };
                foreach (var i in new[] { a, b, c }) Line.Hang(i, true);
                var bytes = File.ReadAllBytes(a.Path); var was = a.Path;
                Line.TakeDownAll();
                say(Line.Items.Count == 0 && !File.Exists(was) && File.Exists(b.Path), "put back: all down, CliPeg's own copy put away, another app's file left");
                say(Undo.PutBack() && Line.Items.SequenceEqual(new[] { a, b, c }) && a.Path == was && File.ReadAllBytes(was).SequenceEqual(bytes) && !Undo.Any, "put back: all at once, in their order, the file as it was");
                Line.SetPinned(c, true); bool first = Line.Items[0] == c;
                say(first && Undo.PutBack() && !c.Pinned && Line.Items[2] == c, "put back: a pin");
                if (Optimiser.HasRecycleBin(b.Path))
                {
                    var bWas = b.Path; var bBytes = File.ReadAllBytes(bWas);
                    bool gone = Line.Trash(new[] { b }) && !File.Exists(bWas) && !Line.Items.Contains(b);
                    bool back = Undo.PutBack();
                    say(gone && back && File.Exists(bWas) && File.ReadAllBytes(bWas).SequenceEqual(bBytes) && Line.Items.IndexOf(b) == 1, "put back: out of the Recycle Bin (gone " + gone + ", back " + back + ")");
                }
                var desk = Path.Combine(Line.DesktopFolder, "t-a.png");
                say(Line.CanSaveToDesktop(a) && !Line.CanSaveToDesktop(b) && Line.ToDesktop(new[] { a }) && File.Exists(desk) && !File.Exists(was) && Undo.PutBack() && !File.Exists(desk) && File.Exists(was), "save to desktop, and back");
                for (int n = 0; n < 25; n++) { var x = new Item { Type = "text", Text = "u" + n }; Line.Hang(x, true); Line.TakeDown(x); }
                int steps = 0; while (Undo.PutBack()) steps++;
                say(steps == 20, "put back: 20 steps " + steps);
                Line.TakeDownAll(); Undo.Empty();
                say(!Undo.Any && !Directory.GetFiles(Undo.Folder).Any(), "put back: nothing kept once emptied");
                Line.Items.Clear();

                // ---- How long, how many, held ones spared
                var old = new Item { Type = "text", Text = "old", Added = DateTime.Now.AddMinutes(-31).Ticks }; var fresh = new Item { Type = "text", Text = "new" };
                Line.Items.AddRange(new[] { old, fresh }); s.KeepMinutes = 30; old.Held = true;
                bool spared = !Line.Trim(); old.Held = false;
                say(spared && Line.Trim() && Line.Items.Single() == fresh, "kept 30 minutes; a held one stays");
                s.KeepMinutes = 0; Line.Items.Clear();

                // ---- As many as fit: a narrower screen takes nothing down, and a new one lets one go, to the Recycle Bin
                int fit = Line.FitCount; s.Keep = 0; Line.FitCount = 20;
                var six = Enumerable.Range(0, 6).Select(n => Own("t-fit-" + n + ".png")).ToList();
                foreach (var i in six) Line.Hang(i, true);
                Line.FitCount = 3; bool none = !Line.Trim() && Line.Items.Count == 6 && six.All(i => File.Exists(i.Path));
                var oldestWas = six[0].Path; var oldestBytes = File.ReadAllBytes(oldestWas);
                Line.Hang(new Item { Type = "text", Text = "newest" }, true);
                bool oneWent = Line.Items.Count == 6 && !Line.Items.Contains(six[0]) && six.Skip(1).All(i => Line.Items.Contains(i) && File.Exists(i.Path)) && !File.Exists(oldestWas);
                bool inBin = RecycleBin.Restore(oldestWas) == oldestWas && File.ReadAllBytes(oldestWas).SequenceEqual(oldestBytes);
                say(none && oneWent && inBin, $"as many as fit: narrower takes none {none}, a new one lets one go {oneWent}, found in the Recycle Bin {inBin}");
                s.Keep = 2; bool chosen = Line.Trim() && Line.Items.Count == 2;
                say(chosen, "a count chosen by hand is kept to");
                foreach (var i in six) try { File.Delete(i.Path); } catch { }
                s.Keep = 50; Line.FitCount = fit; Line.Items.Clear();
                var tidy = new Settings { KeepDays = 7, Keep = 400, PasswordSeconds = 5 }; tidy.Tidy();
                say(tidy.KeepMinutes == 7 * 1440 && tidy.KeepDays == 0 && tidy.Keep == 100 && tidy.PasswordSeconds == 0 && Controller.Duration(1440 + 90) == "1 days 1 hours 30 minutes", "settings: 7 days carried over, " + Controller.Duration(1590));

                // ---- Passwords
                var cap = new Capture(ui); int hungN = 0; cap.Hung += _ => hungN++;
                cap.HangSecret("p4ss-w0rd", 1);
                var secret = Line.Items.Single();
                Line.Frozen = false; var lineFile = Path.Combine(App.Home, "line.json"); var keepLine = File.Exists(lineFile) ? File.ReadAllBytes(lineFile) : null;
                Line.Save(); Line.Frozen = true;
                bool written = File.ReadAllText(lineFile).Contains("p4ss") || File.ReadAllText(lineFile).Contains(secret.Id);
                if (keepLine != null) File.WriteAllBytes(lineFile, keepLine); else File.Delete(lineFile);
                say(secret.IsSecret && !secret.Text.Contains("p4ss") && !written, "password: hidden, and never written to disk");
                bool copied = Clip.CopySecret(secret.Secret) && Clip.Private() && Clip.SecretText() == "p4ss-w0rd";
                say(copied, "password: copied again as private");
                say(Until(() => Line.Items.Count == 0, 4) && secret.Secret == "" && !Undo.Any, "password: gone by itself, and not put back");

                // ---- Watched folders
                var folder = Path.Combine(dir, "watched"); Directory.CreateDirectory(folder);
                Png(picture(200, 100, true), Path.Combine(folder, "before.png"));
                s.Folders = new List<string> { folder }; s.Screenshots = true;
                cap.Watch();
                var arrived = Path.Combine(folder, "arrived.png"); Png(picture(240, 120, true), arrived);
                var size = File.ReadAllBytes(arrived);
                File.WriteAllText(Path.Combine(folder, "note.txt"), "x");
                bool came = Until(() => Line.Items.Count == 1, 8); Pump(1500);
                say(came && Line.Items.Count == 1 && Line.Items[0].Path == arrived && !Line.Items[0].Owned && File.ReadAllBytes(arrived).SequenceEqual(size) && !Optimiser.IsMarked(arrived), "watched folder: a new picture hangs where it is, untouched; others do not");
                cap.Close(); Line.Items.Clear(); s.Folders = new List<string>();

                // ---- Recordings
                say(FolderWatch.Recording(@"C:\V\Screen Recordings\화면 녹화 2026-12-29 101500.mp4", @"C:\V\Captures") && FolderWatch.Recording(@"C:\V\Captures\Game 2026_12_29.mp4", @"C:\V\Captures")
                    && !FolderWatch.Recording(@"C:\V\holiday.mp4", @"C:\V\Captures") && !FolderWatch.Recording(@"C:\V\Screen Recordings\a 2026-12-29 101500.png", null), "recording: told by its name or folder");
                var still = Path.Combine(dir, "still.png"); Png(picture(1280, 800, false), still);
                var rec = Path.Combine(dir, "Screen Recording 2026-12-29 101500.mp4");
                int made = Optimiser.Run(120, "ffmpeg", "-nostdin", "-loglevel", "error", "-y", "-loop", "1", "-framerate", "30", "-t", "12", "-i", still, "-c:v", "libx264", "-preset", "ultrafast", "-crf", "8", "-g", "30", "-pix_fmt", "yuv420p", rec);
                var recBytes = File.ReadAllBytes(rec); var recTime = File.GetLastWriteTimeUtc(rec);
                cap.HangRecording(rec);
                var card = Line.Items.Single();
                say(made == 0 && card.Path == rec && card.IsVideo, "recording: hangs at once");
                bool small = Until(() => !card.Compressing, 120) && card.Source == rec && Capture.Ours(card.Path, Line.Folder) && new FileInfo(card.Path).Length < recBytes.Length;
                bool same = File.ReadAllBytes(rec).SequenceEqual(recBytes) && File.GetLastWriteTimeUtc(rec) == recTime && !Optimiser.IsMarked(rec);
                say(small && same, "recording: a smaller copy hangs " + recBytes.Length + " → " + new FileInfo(card.Path).Length + ", the recording itself untouched " + same);
                var smaller = card.Path;
                var cutTo = Trim.Cut(smaller, 3, 8, rec);
                double? len = cutTo == null ? null : Optimiser.Duration(cutTo);
                say(len != null && Math.Abs(len.Value - 5) < 1.1 && Path.GetDirectoryName(cutTo) == dir && cutTo != rec, "trim: 3 to 8 s is " + len + " s, saved as " + Path.GetFileName(cutTo));
                Trim.Done(card, smaller, cutTo);
                say(card.Path == cutTo && card.Source == null && !File.Exists(smaller) && File.Exists(rec), "trim: the card shows it, the recording stays");
                card.Path = rec; card.Width = card.Height = 0;

                // ---- Markup
                var mine = Own("t-m.png"); var mineWas = File.ReadAllBytes(mine.Path); Line.Hang(mine, true);
                say(new Markup(mine, Markup.Load(mine.Path)).DrawAndSave() && !File.ReadAllBytes(mine.Path).SequenceEqual(mineWas) && Dim(mine.Path) == "320x200", "markup: CliPeg's own picture is saved over");
                var theirs = Theirs("t-t.png"); var tPath = theirs.Path; var tWas = File.ReadAllBytes(tPath); Line.Hang(theirs, true);
                say(new Markup(theirs, Markup.Load(tPath)).DrawAndSave() && File.ReadAllBytes(tPath).SequenceEqual(tWas) && theirs.Path != tPath && File.Exists(theirs.Path), "markup: another app's picture stays, the edit is beside it: " + theirs.Name);

                // ---- Where it comes down
                var screen = new Native.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
                bool At(int x, int y, string area, string drawn = "") => RevealArea.Holds(new Native.POINT { X = x, Y = y }, screen, 1, area, drawn, new Native.RECT { Left = 1700, Top = 1040, Right = 1724, Bottom = 1080 });
                say(At(960, 0, "middle") && !At(600, 0, "middle") && !At(960, 5, "middle") && At(850, 0, "smallMiddle") && !At(700, 0, "smallMiddle") && At(5, 0, "whole") && At(3, 0, "topLeft") && !At(30, 0, "topLeft") && At(1918, 0, "topRight")
                    && At(1710, 1060, "icon") && !At(960, 0, "icon") && At(200, 0, "custom", "0.05-0.2;0.8-0.9") && !At(960, 0, "custom", "0.05-0.2;0.8-0.9") && At(960, 0, "custom", ""), "area: where resting counts");
                say(RevealArea.Write(RevealArea.Parse("0.6-0.8;0.1-0.3;0.25-0.4;x;2-3")) == "0.1-0.4;0.6-0.8", "area: joined and in order " + RevealArea.Write(RevealArea.Parse("0.6-0.8;0.1-0.3;0.25-0.4;x;2-3")));

                // ---- Shortcuts, sounds, words
                bool hook = KeyHook.Set(Native.MOD_WIN | Native.MOD_SHIFT, 0x57, KeyHook.Main), twice = KeyHook.Set(Native.MOD_WIN | Native.MOD_SHIFT, 0x57, KeyHook.Search), second = KeyHook.Set(Native.MOD_WIN | Native.MOD_ALT, 0x46, KeyHook.Search);
                // The thread that draws the line is busy for four seconds: the keys are still seen, and after it too.
                int before = KeyHook.Seen;
                for (int i = 0; i < 20; i++) { KeyHook.Tap(0xE8); System.Threading.Thread.Sleep(200); }
                int busy = KeyHook.Seen - before;
                KeyHook.Renew(); Pump(300); before = KeyHook.Seen; KeyHook.Tap(0xE8); Pump(300);
                say(busy == 40 && KeyHook.Seen - before == 2 && KeyHook.IsOn, "shortcuts: seen while the line is busy " + busy + " of 40, and once after renewing " + (KeyHook.Seen - before) + " of 2");
                KeyHook.Stop();
                say(hook && !twice && second && !KeyHook.IsOn, "shortcuts: two at once, never the same twice");
                var wav = Sound.Tone(0.09, t => 1900, 45, 0.16);
                say(wav.Length == 44 + (int)(0.09 * 44100) * 2 && wav[0] == 'R', "sound: " + wav.Length + " bytes");
                foreach (var lang in Languages) { Load(lang); say(lang == "en" || (L("Win: Trim…") != "Trim…" && L("Win: Whole top edge") != "Whole top edge" && L("Put back") != "Put back" && L("Hang on CliPeg") != "Hang on CliPeg"), "words " + lang + ": " + L("Put back") + " / " + L("Win: Trim…") + " / " + L("Hang on CliPeg")); }
                Load("en");

                // ---- The windows, in Korean, to be looked at
                Load("ko");
                Line.Items.Clear(); s.Zoom = true; s.KeepDown = true;
                var one = Own("t-1.png"); var note = new Item { Type = "text", Text = "회의 때 물어볼 것\n1. 일정\n2. 예산" };
                var pw = new Item { Type = "secret", Secret = "x", Text = "••••••••" };
                Line.Items.AddRange(new[] { one, new Item { Type = "link", Text = "https://example.com/a" }, card, pw, note });
                s.HideFromCaptures = false;
                var line = new LineWindow(null);
                line.ShowKept(); Pump(1500);
                say(line.IsVisible && !line.IsActive, "kept down: comes down without the keyboard");
                say(Until(() => card.Width > 0, 10), "recording: File Explorer's picture on its card " + card.Width + "x" + card.Height);
                line.HideLine(); Until(() => !line.IsVisible, 3);
                line.Open(); Pump(1800);
                say(Shoot(line, shots, "line"), "look: the line");
                foreach (var look in new[] { 1, 2 })
                {
                    s.Appearance = look; line.Retheme(); Pump(300);
                    say(line.Step(-1) && line.Step(-1) && Shoot(line, shots, "selected-" + (look == 1 ? "light" : "dark")), "look: a selected card, and the cards stay the same ones");
                }
                s.Appearance = 0; line.Retheme(); Zoom.Hide();
                var many = line.SeveralMenu(new List<Item> { one, note }); var cardMenu = line.CardMenu(one); var secretMenu = line.CardMenu(pw); var recMenu = line.CardMenu(card);
                say(Words(cardMenu).Contains(L("Hold")) && Words(cardMenu).Contains(L("Markup")) && Words(cardMenu).Contains(L("Share…")) && !Words(cardMenu).Contains(L("Win: Trim…")) && Words(recMenu).Contains(L("Win: Trim…")) && Words(recMenu).Contains(L("Move to Trash")) && secretMenu.Count == 4 && Words(many).Contains(F("%d selected", 2)),
                    "menus: " + Words(cardMenu).Count + " for a picture, " + Words(recMenu).Count + " for a recording, " + Words(many).Count + " for several");
                Line.TakeDown(note); Pump(900);
                say(Undo.PutBack() && Line.Items.Contains(note), "put back: onto the open line");
                Zoom.Over(one, 240);
                say(Until(() => Zoom.Shown == one, 5), "zoom: a larger copy after a moment"); Zoom.Hide();
                Zoom.Over(pw, 240); Pump(700); say(Zoom.Shown == null, "zoom: never a password");
                say(HeldWindow.CanHold(one) && !HeldWindow.CanHold(pw) && HeldWindow.Hold(one) && HeldWindow.Hold(note) && one.Held && Shoot(HeldWindow.Of(one), shots, "held") && Shoot(HeldWindow.Of(note), shots, "held-note"), "hold: a picture and a note");
                Line.TakeDownAll(); say(Line.Items.Contains(one) && Line.Items.Contains(note), "hold: taking everything down leaves the held ones");
                HeldWindow.HangEverythingBack(); say(!HeldWindow.Any && !one.Held, "hold: all hung back");
                line.HideLine(); Until(() => !line.IsVisible, 3);
                QuickLook.Show(new List<Item> { one, note }, one); Pump(800);
                say(QuickLook.IsOpen && Shoot(QuickLook.Now, shots, "quicklook"), "quick look"); QuickLook.Shut();
                QuickLook.Show(new List<Item> { card }, card); Pump(1500); say(QuickLook.IsOpen, "quick look: a recording"); QuickLook.Shut();
                var big = new Item { Path = still, Type = "file", Width = 1280, Height = 800 };
                var mk = new Markup(big, Markup.Load(still)); Look.Centre(mk); mk.Show(); mk.Sample();
                say(Shoot(mk, shots, "markup"), "look: markup"); mk.Discard();
                Trim.Edit(card);
                say(Until(() => Trim.Last != null, 10) && Shoot(Trim.Last, shots, "trim"), "look: trim"); Trim.Last?.Close();
                List<(double, double)> kept = null;
                AreaEditor.Open(new List<(double, double)> { (0.4, 0.6) }, k => kept = k); Pump(300);
                var ed = AreaEditor.Current; double w = ed.ActualWidth;
                ed.Down(w * 0.1); ed.Drag(w * 0.2); ed.Up(); // a new one
                ed.Down(w * 0.6); ed.Drag(w * 0.7); ed.Up(); // the end of the first
                say(RevealArea.Write(ed.Now) == "0.1-0.2;0.4-0.7" && Shoot(ed, shots, "area"), "area: drawn " + RevealArea.Write(ed.Now)); ed.Close();
                var num = new NumberWindow(L("For how long"), L("How long a photo stays on the line, up to 30 days."), 1590, 1, Settings.MaxMinutes, new[] { (L("days"), 1440), (L("hours"), 60), (L("minutes"), 1) });
                Look.Centre(num); num.Show();
                say(num.Value == 1590 && Shoot(num, shots, "number"), "look: how long"); num.Close();
                say(Shell.CurrentDesktop() is string d && Guid.TryParse(d, out _) || Shell.CurrentDesktop() == null, "desktop now: " + (Shell.CurrentDesktop() ?? "not said"));

                // ---- It always comes down
                bool Out() { Native.WindowRect(line.Hwnd, out var at); return line.IsVisible && at.Top >= 0; }
                line.HideLine(); Until(() => !line.IsVisible, 3);
                Line.Items.Clear(); Line.Items.Add(null); // nothing that can be laid out
                line.Peek(); Pump(800); bool broken = Out(); Line.Items.Clear();
                line.HideLine(); line.Peek(); Pump(1200); bool returned = Out();
                line.HideLine(); Until(() => !line.IsVisible, 3); line.Peek(); Pump(800);
                say(broken && returned && Out(), "comes down: with something it cannot show " + broken + ", asked while going up " + returned + ", and again after " + Out());
                line.Close();
            }
            finally
            {
                Load("en");
                Undo.Empty(); Line.Items.Clear(); Line.Items.AddRange(had); Line.Frozen = frozen; Sound.Muted = false;
                s.Keep = 0; s.KeepMinutes = 0; s.Zoom = false; s.KeepDown = false; s.HideFromCaptures = true;
                foreach (var f in Directory.GetFiles(Line.Folder, "t-*.png")) try { File.Delete(f); } catch { }
            }
        }

        static List<string> Words(List<MenuItem> m) => m.Where(i => i.Text != null).Select(i => i.Text.Split('\t')[0]).ToList();
        static string Dim(string path) { using (var f = File.OpenRead(path)) { var d = BitmapDecoder.Create(f, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]; return d.PixelWidth + "x" + d.PixelHeight; } }
    }
}
