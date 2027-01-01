// 1.0.3: copies as a phone may send them through Phone Link, put on the real clipboard. Run by --selftest (Program.cs).
using System;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CliPeg
{
    static class PhoneTest
    {
        static bool Until(Func<bool> done, double seconds)
        {
            var end = DateTime.Now.AddSeconds(seconds);
            while (!done() && DateTime.Now < end)
            {
                var frame = new DispatcherFrame();
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                t.Tick += (s, e) => { t.Stop(); frame.Continue = false; };
                t.Start();
                Dispatcher.PushFrame(frame);
            }
            return done();
        }
        static byte[] Bytes(BitmapEncoder e, BitmapSource b) { e.Frames.Add(BitmapFrame.Create(b)); using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); } }

        public static void Run(string shots, Func<int, int, bool, BitmapSource> picture, Action<bool, string> say)
        {
            say(Clip.FromPhone("phoneexperiencehost") && Clip.FromPhone("crossdeviceservice") && !Clip.FromPhone("chrome") && !Clip.FromPhone(null), "phone: told by its program");
            say(!Clip.LeaveAlone(false, false, false, false) && Clip.LeaveAlone(true, false, false, true) && !Clip.LeaveAlone(true, false, true, false) && Clip.LeaveAlone(true, true, true, false) && !Clip.LeaveAlone(true, true, true, true),
                "phone: a marked picture hangs, a marked text never does");

            var s = Settings.S; var had = Line.Items.ToList(); bool frozen = Line.Frozen;
            bool shot = s.Screenshots, text = s.HangText; bool? images = s.HangImages; long paused = s.PausedUntil;
            var file = Path.Combine(Path.GetTempPath(), "clipeg-phone.jpg");
            Line.Items.Clear(); Line.Frozen = true;
            s.Screenshots = true; s.HangImages = true; s.HangText = true; s.PausedUntil = -1;
            try
            {
                var capture = new Capture(Dispatcher.CurrentDispatcher);
                Item Copy(Action<DataObject> fill, double wait)
                {
                    Capture.Forget();
                    int before = Line.Items.Count;
                    var d = new DataObject(); fill(d);
                    Clipboard.SetDataObject(d, true);
                    capture.ReadClipboard();
                    return Until(() => Line.Items.Count > before, wait) ? Line.Items.Last() : null;
                }
                MemoryStream No() => new MemoryStream(new byte[4]);
                var a = picture(320, 240, true); var jpg = Bytes(new JpegBitmapEncoder { QualityLevel = 90 }, a);

                var i = Copy(d => { d.SetImage(a); d.SetData("CanIncludeInClipboardHistory", No()); }, 4);
                say(i != null && i.IsImage && i.Width == 320, "phone: a picture not for the history hangs");
                say(Copy(d => { d.SetText("p4ss"); d.SetData("CanIncludeInClipboardHistory", No()); }, 1.5) == null, "phone: a marked text does not");
                say(Copy(d => { d.SetImage(a); d.SetData("ExcludeClipboardContentFromMonitorProcessing", No()); }, 1.5) == null, "phone: another program's excluded picture does not");
                File.WriteAllBytes(file, jpg);
                i = Copy(d => d.SetFileDropList(new StringCollection { file }), 5);
                say(i != null && i.Owned && i.Path != file && i.Path.EndsWith(".jpg") && File.ReadAllBytes(i.Path).SequenceEqual(jpg) && File.Exists(file), "phone: a picture given as a temporary file hangs as a copy");
                i = Copy(d => d.SetData("image/jpeg", new MemoryStream(jpg)), 5);
                say(i != null && i.Path.EndsWith(".jpg") && File.ReadAllBytes(i.Path).SequenceEqual(jpg), "phone: a picture given as bytes hangs as itself");
                i = Copy(d => d.SetText("from the phone"), 2);
                say(i != null && i.Type == "text" && i.Text == "from the phone", "phone: text hangs when text is on");
                Copy(d => d.SetData("Something else", new MemoryStream(new byte[9])), 5);
                var log = File.ReadAllText(Path.Combine(App.Home, "log.txt"));
                say(log.Contains("not hung: nothing CliPeg can read") && log.Contains("Something else") && log.Contains("not hung: marked as private") && !log.Contains("p4ss"), "phone: what did not hang is in the log, without what it holds");
            }
            finally
            {
                foreach (var i in Line.Items.ToList()) Line.TakeDown(i);
                Undo.Empty(); Line.Items.Clear(); Line.Items.AddRange(had); Line.Frozen = frozen;
                s.Screenshots = shot; s.HangText = text; s.HangImages = images; s.PausedUntil = paused;
                try { File.Delete(file); } catch { }
            }

            // The tray icon in its six colours on a dark and a light taskbar, small and larger, to be looked at.
            using (var sheet = new Bitmap(6 * 300, 320))
            {
                string wrong = "";
                using (var g = Graphics.FromImage(sheet))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    foreach (bool dark in new[] { true, false })
                    {
                        int y = dark ? 0 : 160, x = 16;
                        var bar = dark ? Color.FromArgb(28, 28, 28) : Color.FromArgb(238, 238, 238);
                        using (var b = new SolidBrush(bar)) g.FillRectangle(b, 0, y, sheet.Width, 160);
                        foreach (var p in TrayIcons.Pins)
                            foreach (int px in new[] { 16, 32 })
                                using (var m = TrayIcons.MarkPicture(px, dark, p.key))
                                {
                                    g.DrawImage(m, x, y + 16, 128, 128); x += 150;
                                    // The upper half is clothespin alone: enough of it is in its colour, and enough of it stands out from the taskbar.
                                    int want = dark ? p.dark : p.light, own = 0, seen = 0;
                                    for (int v = 0; v < px / 2; v++)
                                        for (int u = 0; u < px; u++)
                                        {
                                            var c = m.GetPixel(u, v);
                                            if (c.A < 100) continue;
                                            if (Math.Abs(c.R - (want >> 16 & 255)) + Math.Abs(c.G - (want >> 8 & 255)) + Math.Abs(c.B - (want & 255)) < 60) own++;
                                            if (Math.Abs(c.R - bar.R) + Math.Abs(c.G - bar.G) + Math.Abs(c.B - bar.B) > 150) seen++;
                                        }
                                    if (own < px / 2 || seen < px / 2) wrong += " " + p.key + (dark ? "/dark " : "/light ") + px + ": " + own + ", " + seen;
                                }
                    }
                }
                sheet.Save(Path.Combine(shots, "capture-look-tray.png"));
                say(wrong == "", "tray: six clothespin colours, each seen on both taskbars" + wrong);
            }
        }
    }
}
