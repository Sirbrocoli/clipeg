// 1.0.1: the original and an edit survive whatever happens, and a photo keeps what the README says it keeps.
// Run by --selftest (Program.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CliPeg
{
    static class SafetyTests
    {
        const string When = "2026:12:24 10:00:00";
        /// A PNG colour profile chunk with colours wider than sRGB, made for this test.
        const string WideChunk = "AAAA72lDQ1B3aWRlAAB42mNgYLzAAAQsBgwMuXklRUHuTgoRkVEK7K8YeBhkGcAgMbm4gAEv+HaNgRFEX9ZlIB1wpqQWJwPpD0Bsk1xQVMLAwKgDZKuUlxSA2AFAtkgR0FFAdgqInQ5hV4DYSRB2D1hNSJAzkL0AyBZIh7A3gNhJEPYBEDs3pzQZai/IxTypeaHBQFoBiGUYnBlyGDIZAhhSGdKBIiVAuhhIKjCUA0VTGFJx6GWD6nVmAIYhKOzQwwQh1nyPgcF2/////3cgxLwOMjBsNGFg4NqFENOwYGAQ5GVgOLG7ILEoER5STMbGhPgAWyhDkNyXCWg=";

        public static void Run(string dir, Func<int, int, bool, BitmapSource> picture, Action<bool, string> say)
        {
            dir = Path.Combine(dir, "safety"); Directory.CreateDirectory(dir);
            var photo = Path.Combine(dir, "phone.jpg");
            Photo(picture(1600, 1200, true), photo);
            say(Query(photo, "/app1/ifd/{ushort=272}") != null && Has(photo, "TestPhone") && Gps(photo), "test photo has a place and a device");

            // Turned the way the camera held it, dated, and without place and device, at every strength.
            foreach (var level in new[] { OptimiseLevel.Light, OptimiseLevel.Normal, OptimiseLevel.Strong })
            {
                var p = Path.Combine(dir, "phone-" + level + ".jpg"); File.Copy(photo, p, true);
                var r = Optimiser.Optimise(p, level);
                say(r.Changed && Turn(r.Out) == 6 && Date(r.Out) == When, $"photo {level}: {r.Skipped}, turn {Turn(r.Out)}, date {Date(r.Out)}");
                say(r.Changed && !Gps(r.Out) && !Has(r.Out, "TestPhone"), $"photo {level}: place {Gps(r.Out)}, device {Has(r.Out, "TestPhone")}");
            }
            var halfPhoto = Path.Combine(dir, "phone-half.jpg"); File.Copy(photo, halfPhoto, true);
            var hp = Optimiser.Optimise(halfPhoto, OptimiseLevel.Normal, true, Transform.Halve, true);
            var (hw, hh) = Dim(hp.Out);
            say(hp.Changed && hw == 600 && hh == 800 && Turn(hp.Out) == 1 && Date(hp.Out) == When && !Gps(hp.Out), $"photo halved: {hw}x{hh}, turn {Turn(hp.Out)}, date {Date(hp.Out)}");

            // Colours wider than sRGB stay so.
            var wide = Path.Combine(dir, "wide.png"); Wide(picture(1280, 800, false), wide);
            say(Has(wide, "iCCP"), "test picture has a colour profile");
            foreach (var level in new[] { OptimiseLevel.Light, OptimiseLevel.Normal, OptimiseLevel.Strong })
            {
                var p = Path.Combine(dir, "wide-" + level + ".png"); File.Copy(wide, p, true);
                var r = Optimiser.Optimise(p, level);
                say(r.Changed && Has(r.Out, "iCCP"), $"wide PNG {level}: {r.Skipped}, profile {Has(r.Out, "iCCP")}, guarded {r.Guarded}");
            }
            var wideHalf = Path.Combine(dir, "wide-half.png"); File.Copy(wide, wideHalf, true);
            var wh = Optimiser.Optimise(wideHalf, OptimiseLevel.Normal, true, Transform.Halve, true);
            say(wh.Changed && Has(wh.Out, "iCCP"), "wide PNG halved: profile " + Has(wh.Out, "iCCP"));
            var wideWeb = Path.Combine(dir, "wide-web.png"); File.Copy(wide, wideWeb, true);
            var ww = Optimiser.Optimise(wideWeb, OptimiseLevel.Normal, true, Transform.WebP, true);
            say(ww.Changed && Has(ww.Out, "ICCP"), "wide PNG to WebP: profile " + Has(ww.Out, "ICCP"));

            CleanSlowly(dir, say);

            // Another file took the original's name after a change of format: both stay.
            var taken = Path.Combine(dir, "taken.png"); File.Copy(wide, taken, true);
            var original = File.ReadAllBytes(taken);
            var rt = Optimiser.Optimise(taken, OptimiseLevel.Normal, true, Transform.WebP, true);
            File.Copy(photo, taken, true);
            var back = Optimiser.Restore(rt);
            say(File.ReadAllBytes(taken).SequenceEqual(File.ReadAllBytes(photo)) && back != null && File.ReadAllBytes(back).SequenceEqual(original) && !File.Exists(rt.Out),
                "restore beside another file: " + Path.GetFileName(back ?? "-"));

            // An edit saved while the engines run is what stays, whenever it lands.
            var big = Path.Combine(dir, "big.png"); Png(picture(1400, 900, true), big);
            var small = Path.Combine(dir, "small.png"); Png(picture(700, 500, true), small);
            var smallBytes = File.ReadAllBytes(small);
            var timed = Path.Combine(dir, "timed.png"); File.Copy(big, timed, true);
            int whole = Optimiser.Optimise(timed, OptimiseLevel.Normal).Ms;
            int lost = 0, landed = 0; var notes = new List<string>();
            foreach (var at in new[] { 0.2, 0.5, 0.7, 0.85 })
            {
                var p = Path.Combine(dir, "edit-" + (int)(at * 100) + ".png"); File.Copy(big, p, true);
                bool during = false; var ended = new ManualResetEventSlim();
                var editor = new Thread(() =>
                {
                    Thread.Sleep((int)(whole * at));
                    for (int i = 0; i < 400; i++)
                        try { bool early = !ended.IsSet; File.WriteAllBytes(p, smallBytes); during = early; return; } catch (IOException) { Thread.Sleep(5); }
                });
                editor.Start();
                var r = Optimiser.Optimise(p, OptimiseLevel.Normal);
                ended.Set(); editor.Join();
                if (during) landed++;
                if (Dim(p).w != 700) lost++;
                notes.Add(at + ":" + r.Skipped + "/" + Dim(p).w);
            }
            say(lost == 0 && landed > 0, $"edits while compressing: {lost} lost, {landed} landed during, of {whole} ms ({string.Join(" ", notes)})");

            // Whatever fails as it is replaced: the original as it was, and nothing left lying about.
            var fail = Path.Combine(dir, "fail.png"); File.Copy(wide, fail, true);
            int kept = Directory.GetDirectories(Optimiser.BackupRoot).Length;
            Optimiser.BeforeSwap = _ => throw new IOException("pulled out");
            Result rf; try { rf = Optimiser.Optimise(fail, OptimiseLevel.Normal); } finally { Optimiser.BeforeSwap = null; }
            say(!rf.Changed && File.ReadAllBytes(fail).SequenceEqual(original) && Directory.GetDirectories(Optimiser.BackupRoot).Length == kept, "failed before replacing: original as it was");
            // The original harmed on the way: the one put aside stays.
            Optimiser.BeforeSwap = p => { File.WriteAllBytes(p, new byte[9]); throw new IOException("pulled out half way"); };
            try { rf = Optimiser.Optimise(fail, OptimiseLevel.Normal); } finally { Optimiser.BeforeSwap = null; }
            say(!rf.Changed && Directory.GetFiles(Optimiser.BackupRoot, "fail.png", SearchOption.AllDirectories).Any(b => File.ReadAllBytes(b).SequenceEqual(original)), "original harmed: the one put aside stays");
            // Held open by another app for reading: it cannot be replaced, and stays whole.
            var busy = Path.Combine(dir, "busy.png"); File.Copy(wide, busy, true);
            using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read)) rf = Optimiser.Optimise(busy, OptimiseLevel.Normal);
            say(!rf.Changed && File.ReadAllBytes(busy).SequenceEqual(original), "held open: " + rf.Skipped + ", original as it was");
            // Changed every time it is looked at: left alone, and said so.
            int turnNo = 0; var restless = Path.Combine(dir, "restless.png"); File.Copy(wide, restless, true);
            Optimiser.BeforeSwap = p => File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddSeconds(++turnNo * 10));
            try { rf = Optimiser.Optimise(restless, OptimiseLevel.Normal); } finally { Optimiser.BeforeSwap = null; }
            say(rf.Skipped == Skip.Editing && turnNo == 2 && File.ReadAllBytes(restless).SequenceEqual(original), "changed twice: " + rf.Skipped + " after " + turnNo + " tries");
            say(Directory.GetFiles(dir, ".clipeg-*").Length == 0, "no temporary files left");

            var quick = Path.Combine(dir, "quick.png"); Png(picture(500, 300, false), quick);
            SameMoment(dir, quick, say);

            // The same file from a card and from a batch: compressed once, and what is kept is the original.
            foreach (var force in new[] { false, true })
            {
                var p = Path.Combine(dir, "both-" + force + ".png"); File.Copy(big, p, true);
                var bytes = File.ReadAllBytes(p);
                var rs = new Result[2];
                var ts = new[] { new Thread(() => rs[0] = Optimiser.Safely(p, () => Optimiser.Optimise(p, OptimiseLevel.Normal, true, Transform.None, force))),
                                 new Thread(() => rs[1] = Optimiser.Safely(p, () => Optimiser.Optimise(p, OptimiseLevel.Normal))) };
                foreach (var t in ts) t.Start();
                foreach (var t in ts) t.Join();
                say(rs.Count(r => r.Changed) == 1 && rs.Where(r => r.Changed).All(r => File.ReadAllBytes(r.Backup).SequenceEqual(bytes)),
                    $"one file from both sides (force {force}): {rs[0].Skipped}, {rs[1].Skipped}");
            }
        }

        /// Originals past their week go a few at a time, and nothing but what CliPeg put aside ever does.
        static void CleanSlowly(string dir, Action<bool, string> say)
        {
            var was = Optimiser.BackupRoot;
            try
            {
                Optimiser.BackupRoot = Path.Combine(dir, "aside"); Directory.CreateDirectory(Optimiser.BackupRoot);
                string Aside(string name) { var d = Path.Combine(Optimiser.BackupRoot, name); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "a.png"), "x"); return d; }
                string Name(double days, int n) => DateTime.Now.AddDays(-days).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + n.ToString("x8");
                var old = Enumerable.Range(0, 5).Select(n => Aside(Name(20 - n, n))).ToList();
                var fresh = Aside(Name(6.9, 9)); var other = Aside("my photos");
                var nested = Aside(Name(30, 10)); Directory.CreateDirectory(Path.Combine(nested, "inside"));
                // A link out of the folder, named like one of CliPeg's: what it leads to stays.
                var outside = Path.Combine(dir, "outside"); Directory.CreateDirectory(outside); File.WriteAllText(Path.Combine(outside, "mine.png"), "x");
                var link = Path.Combine(Optimiser.BackupRoot, Name(40, 11));
                using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit();
                bool linked = File.Exists(Path.Combine(link, "mine.png"));
                int first = Optimiser.CleanBackups(); var left = old.Count(Directory.Exists); bool oldestFirst = !Directory.Exists(old[0]) && Directory.Exists(old[4]);
                int second = Optimiser.CleanBackups(), third = Optimiser.CleanBackups();
                say(first == 3 && left == 2 && oldestFirst && second == 2 && third == 0 && !old.Any(Directory.Exists), $"originals past a week: {first}, {second}, {third} at a time, oldest first");
                say(linked && File.Exists(Path.Combine(outside, "mine.png")) && File.Exists(Path.Combine(fresh, "a.png")) && File.Exists(Path.Combine(other, "a.png")) && File.Exists(Path.Combine(nested, "a.png")), "originals: newer ones, other folders and what a link leads to stay");
                if (linked) Directory.Delete(link); // the link only
            }
            finally { Optimiser.BackupRoot = was; }
        }

        /// Both done at the very same moment, over and over.
        static void SameMoment(string dir, string png, Action<bool, string> say)
        {
            var bytes = File.ReadAllBytes(png); int twice = 0, wrong = 0;
            for (int n = 0; n < 20; n++)
            {
                var p = Path.Combine(dir, "quick-" + n + ".png"); File.Copy(png, p, true);
                var rs = new Result[2];
                var ts = Enumerable.Range(0, 2).Select(i => new Thread(() => rs[i] = Optimiser.Safely(p, () => Optimiser.Optimise(p, OptimiseLevel.Light, true, Transform.None, i == 0)))).ToArray();
                foreach (var t in ts) t.Start();
                foreach (var t in ts) t.Join();
                var done = rs.Where(r => r.Changed).ToList();
                if (done.Count != 1) twice++;
                if (!done.All(r => File.ReadAllBytes(r.Backup).SequenceEqual(bytes))) wrong++;
            }
            say(twice == 0 && wrong == 0, $"both at the same moment, 20 times: {twice} not once, {wrong} kept the wrong original");
        }

        static void Photo(BitmapSource img, string path)
        {
            var m = new BitmapMetadata("jpg");
            m.SetQuery("/app1/ifd/{ushort=271}", "TestMaker");
            m.SetQuery("/app1/ifd/{ushort=272}", "TestPhone");
            m.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            m.SetQuery("/app1/ifd/exif/{ushort=36867}", When);
            m.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
            m.SetQuery("/app1/ifd/gps/{ushort=2}", new ulong[] { 37 | 1UL << 32, 30 | 1UL << 32, 0 | 1UL << 32 });
            var enc = new JpegBitmapEncoder { QualityLevel = 97 };
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(img, PixelFormats.Bgr24, null, 0), null, m, null));
            using (var f = File.Create(path)) enc.Save(f);
        }

        static void Png(BitmapSource img, string path)
        {
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
            using (var f = File.Create(path)) enc.Save(f);
        }

        static void Wide(BitmapSource img, string path)
        {
            Png(img, path);
            var b = File.ReadAllBytes(path); // the profile goes right after IHDR, which ends at 33
            File.WriteAllBytes(path, b.Take(33).Concat(Convert.FromBase64String(WideChunk)).Concat(b.Skip(33)).ToArray());
        }

        static object Query(string path, string query)
        {
            try
            {
                using (var f = File.OpenRead(path))
                    return (BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0].Metadata as BitmapMetadata)?.GetQuery(query);
            }
            catch { return null; }
        }
        static int Turn(string p) => Query(p, "/app1/ifd/{ushort=274}") is ushort o ? o : 1;
        static string Date(string p) => (Query(p, "/app1/ifd/exif/{ushort=36867}") as string)?.TrimEnd('\0');
        static bool Gps(string p) => Query(p, "/app1/ifd/gps/{ushort=2}") != null;
        static bool Has(string p, string text) => Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(p)).Contains(text);
        static (int w, int h) Dim(string p)
        {
            try { using (var f = File.OpenRead(p)) { var d = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]; return (d.PixelWidth, d.PixelHeight); } }
            catch { return (0, 0); }
        }
    }
}
