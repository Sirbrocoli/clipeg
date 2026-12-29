// 1.0.2: pictures copied from a web page hang as themselves. A small web server on this PC gives the pictures,
// the real clipboard holds what Chrome puts there, and the line is asked what hangs. Run by --selftest (Program.cs).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CliPeg
{
    static class CopiedImageTest
    {
        class Server : IDisposable
        {
            readonly TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public readonly List<string> Asked = new List<string>();
            public string Root => "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port;

            public Server()
            {
                l.Start();
                new Thread(() => { try { while (true) { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => Answer(c)); } } catch { } }) { IsBackground = true }.Start();
            }

            void Answer(TcpClient c)
            {
                try
                {
                    using (c)
                    using (var s = c.GetStream())
                    {
                        var head = new StringBuilder();
                        while (!head.ToString().EndsWith("\r\n\r\n")) { int b = s.ReadByte(); if (b < 0) return; head.Append((char)b); }
                        lock (Asked) Asked.Add(head.ToString());
                        var path = head.ToString().Split(' ')[1].Split('?')[0];
                        void Send(string top, byte[] body) { var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + top + "\r\nConnection: close\r\nSet-Cookie: a=b\r\n\r\n"); s.Write(h, 0, h.Length); if (body != null) s.Write(body, 0, body.Length); }
                        if (path == "/moved.gif") Send("302 Found\r\nLocation: /cat.gif\r\nContent-Length: 0", null);
                        else if (path == "/slow.gif") // a little at a time, so no single wait is long
                        {
                            Send("200 OK\r\nContent-Length: 100000", null);
                            for (int i = 0; i < 100; i++) { s.WriteByte(1); s.Flush(); Thread.Sleep(100); }
                        }
                        else if (Files.TryGetValue(path, out var f)) Send("200 OK\r\nContent-Length: " + f.Length, f);
                        else Send("404 Not Found\r\nContent-Length: 0", null);
                    }
                }
                catch { }
            }
            public void Dispose() => l.Stop();
        }

        static byte[] Bytes(BitmapEncoder e, params BitmapSource[] frames)
        {
            foreach (var f in frames) e.Frames.Add(BitmapFrame.Create(f));
            using (var m = new MemoryStream()) { e.Save(m); return m.ToArray(); }
        }

        /// As Chrome writes it: a header, then the one picture.
        static string Html(string src, string page = null) =>
            "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000200\r\nStartFragment:0000000141\r\nEndFragment:0000000180\r\n" + (page == null ? "" : "SourceURL:" + page + "\r\n")
            + "<html>\r\n<body>\r\n<!--StartFragment--><img src=\"" + WebUtility.HtmlEncode(src) + "\" alt=\"고양이\"/><!--EndFragment-->\r\n</body>\r\n</html>";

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

        public static void Run(string dir, Func<int, int, bool, BitmapSource> picture, Action<bool, string> say)
        {
            var a = picture(320, 240, true); var b = picture(320, 240, false);
            var gif = Bytes(new GifBitmapEncoder(), a, b, a);
            var jpg = Bytes(new JpegBitmapEncoder { QualityLevel = 90 }, a);
            var other = Bytes(new JpegBitmapEncoder(), picture(300, 200, true));
            var png = Bytes(new PngBitmapEncoder(), a);
            say(CopiedImage.Kind(gif) == "gif" && CopiedImage.Kind(jpg) == "jpg" && CopiedImage.Kind(png) == null && CopiedImage.Kind(new byte[2]) == null, "web picture: told by its bytes");
            var m = CopiedImage.Measure(gif);
            say(m?.w == 320 && m?.h == 240 && m?.frames == 3, "web picture: a moving GIF measured " + m);
            say(CopiedImage.Measure(Encoding.ASCII.GetBytes("GIF89a and nothing more")) == null && CopiedImage.Measure(gif.Take(9).ToArray()) == null, "web picture: a broken GIF is none");
            // Two frames of a WebP's list of parts; the codec for WebP is not on every PC.
            var parts = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPANMF").Concat(BitConverter.GetBytes(3)).Concat(new byte[4]).Concat(Encoding.ASCII.GetBytes("ANMF")).Concat(BitConverter.GetBytes(2)).Concat(new byte[2]).ToArray();
            say(CopiedImage.WebPFrames(parts) == 2 && CopiedImage.WebPFrames(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ")) == 1, "web picture: WebP frames counted");

            say(CopiedImage.Address(Html("https://a.com/x.gif?a=1&b=2")) == "https://a.com/x.gif?a=1&b=2"
                && CopiedImage.Address("<img alt='' data-src=\"https://a.com/no.gif\" SRC='//a.com/y.webp'>") == "https://a.com/y.webp"
                && CopiedImage.Address("<img src=\"https://a.com/1.gif\"><img src=\"https://a.com/2.gif\">") == null
                && CopiedImage.Address("<img src=\"file:///C:/a.gif\">") == null && CopiedImage.Address("<p>x</p>") == null && CopiedImage.Address(null) == null, "web picture: its address, only for a single picture");
            say(CopiedImage.Fetchable("https://a.com/A.JPG?x=1") && CopiedImage.Fetchable("https://a.com/a.webp") && !CopiedImage.Fetchable("https://a.com/a.png")
                && !CopiedImage.Fetchable("https://a.com/view?f=a.gif") && !CopiedImage.Fetchable("data:image/gif;base64,AA=="), "web picture: which addresses are fetched");
            say(CopiedImage.Page(Html("x", "https://p.com/q"), null)?.Host == "p.com" && CopiedImage.Page(Html("x"), Encoding.UTF8.GetBytes("https://c.com/z\0"))?.Host == "c.com" && CopiedImage.Page(Html("x"), null) == null, "web picture: the page it came from");

            using (var web = new Server())
            {
                web.Files["/cat.gif"] = gif; web.Files["/photo.jpg"] = jpg; web.Files["/other.jpg"] = other; web.Files["/page.gif"] = Encoding.ASCII.GetBytes("<html>no</html>");
                var got = CopiedImage.Fetch(web.Root + "/cat.gif", new Uri("http://p.com/secret?q=1"));
                CopiedImage.Fetch(web.Root + "/cat.gif", new Uri("https://p.com/secret"));
                string first = web.Asked[0], second = web.Asked[1];
                say(got != null && got.SequenceEqual(gif) && first.Contains("Referer: http://p.com/\r\n") && !first.Contains("secret") && !(first + second).Contains("Cookie") && !second.Contains("Referer"),
                    "web picture: fetched byte for byte, no cookies, only the site's name as where from");
                say(CopiedImage.Fetch(web.Root + "/moved.gif", null)?.SequenceEqual(gif) == true, "web picture: moved elsewhere, followed");
                say(CopiedImage.Fetch(web.Root + "/none.gif", null) == null && CopiedImage.Fetch(web.Root + "/page.gif", null) == null && CopiedImage.Fetch(web.Root + "/cat.gif", null, max: 100) == null, "web picture: not there, a page, too large: none");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool none = CopiedImage.Fetch(web.Root + "/slow.gif", null, wait: 1000) == null;
                say(none && clock.Elapsed.TotalSeconds < 3, "web picture: slow one given up after " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s");

                // From the clipboard to the line.
                var line = Line.Items.ToList(); var s = Settings.S;
                bool shots = s.Screenshots, fetch = s.FetchImages, copy = s.CopyScreenshot; long paused = s.PausedUntil;
                s.Screenshots = true; s.PausedUntil = -1;
                Line.Items.Clear();
                try
                {
                    var capture = new Capture(Dispatcher.CurrentDispatcher);
                    // What hangs from a copy, as its extension and bytes; null when nothing does in time.
                    Item Copy(string src, bool on, BitmapSource still, Action meanwhile = null)
                    {
                        Capture.Forget();
                        s.FetchImages = on;
                        int before = Line.Items.Count;
                        var d = new DataObject();
                        d.SetImage(still); d.SetData("PNG", new MemoryStream(Bytes(new PngBitmapEncoder(), still)));
                        if (src != null) d.SetData(DataFormats.Html, Html(src));
                        Clipboard.SetDataObject(d, true);
                        capture.ReadClipboard();
                        meanwhile?.Invoke();
                        return Until(() => Line.Items.Count > before, meanwhile == null ? 8 : 2) ? Line.Items.Last() : null;
                    }
                    bool Is(Item i, string ext, byte[] same = null) => i != null && i.Path.EndsWith("." + ext) && (same == null || File.ReadAllBytes(i.Path).SequenceEqual(same));
                    int Seen() { lock (web.Asked) return web.Asked.Count; }

                    var hung = Copy(web.Root + "/cat.gif", true, a);
                    say(Is(hung, "gif", gif) && hung.Width == 320, "web copy: a GIF hangs moving, byte for byte");
                    uint left = Native.GetClipboardSequenceNumber();
                    bool copied = hung != null && Clip.CopyFile(hung.Path);
                    var back = Clipboard.GetDataObject();
                    say(copied && Native.GetClipboardSequenceNumber() != left && back.GetDataPresent(DataFormats.FileDrop) && !back.GetDataPresent(DataFormats.Bitmap)
                        && (back.GetData("GIF") as MemoryStream)?.ToArray().SequenceEqual(gif) == true, "web copy: copied from its card it still moves");
                    say(Is(Copy(web.Root + "/photo.jpg", true, a), "jpg", jpg), "web copy: a JPEG hangs as itself");
                    int n = Seen();
                    say(Is(Copy(web.Root + "/cat.gif", false, a), "png") && Seen() == n, "web copy: turned off, the still picture hangs and nothing is asked for");
                    say(Is(Copy(web.Root + "/other.jpg", true, a), "png"), "web copy: another size is not it, the still picture hangs");
                    say(Is(Copy(web.Root + "/none.gif", true, a), "png"), "web copy: not there, the still picture hangs");
                    n = Seen();
                    say(Is(Copy("data:image/gif;base64," + Convert.ToBase64String(gif), false, a), "gif", gif) && Seen() == n, "web copy: written into the page, no fetching");
                    say(Is(Copy(null, true, a), "png") && Is(Copy("https://a.com/a.png", true, b), "png"), "web copy: a screenshot and a PNG hang as before");
                    int count = Line.Items.Count;
                    Copy(web.Root + "/cat.gif", true, a, () => Clip.CopyText("something else"));
                    say(Line.Items.Count == count, "web copy: copied over meanwhile, it does not hang");

                    // Compressed as it hangs: the GIF keeps its frames, and the browser's copy stays on the clipboard.
                    s.PausedUntil = 0; s.CopyScreenshot = true;
                    hung = Copy(web.Root + "/cat.gif", true, a);
                    uint seq = Native.GetClipboardSequenceNumber();
                    bool ended = hung != null && Until(() => !hung.Compressing, 60);
                    var after = hung == null ? null : CopiedImage.Measure(File.ReadAllBytes(hung.Path));
                    say(ended && Is(hung, "gif") && after?.frames == 3 && Native.GetClipboardSequenceNumber() == seq, "web copy: compressed, " + after + ", " + gif.Length + " -> " + (hung == null ? 0 : new FileInfo(hung.Path).Length) + " bytes, clipboard left as it was");
                    hung = Copy(web.Root + "/photo.jpg", true, a);
                    ended = hung != null && Until(() => !hung.Compressing, 60);
                    say(ended && Is(hung, "jpg"), "web copy: a JPEG compressed stays a JPEG, " + jpg.Length + " -> " + (hung == null ? 0 : new FileInfo(hung.Path).Length));
                }
                finally
                {
                    Until(() => Line.Items.All(i => !i.Compressing), 30);
                    foreach (var i in Line.Items.ToList()) Line.TakeDown(i);
                    Line.Items.AddRange(line); Line.Save();
                    s.Screenshots = shots; s.FetchImages = fetch; s.CopyScreenshot = copy; s.PausedUntil = paused;
                }
            }
            var fresh = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>("{\"Level\":\"strong\"}");
            say(fresh.FetchImages && Strings.L("Fetch web pictures") != "", "web picture: on for settings saved before it was there");
        }
    }
}
