// A picture copied from a web page, as on the Mac (CopiedImage.swift). Browsers put a still picture made
// anew on the clipboard, which would hang as a PNG: a moving GIF or WebP stops, and a JPEG photo grows
// several times over. They put its web address beside it (the HTML copy), and the picture itself is fetched
// from there, unless «Fetch web pictures» is off. No cookies are sent and nothing else is.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media.Imaging;

namespace CliPeg
{
    static class CopiedImage
    {
        public const int MaxBytes = 64 * 1024 * 1024, MaxPixels = 80_000_000, MaxHtml = 2_000_000;
        /// How long a fetch may take, all told, before the still picture hangs instead.
        public const int FetchWait = 10_000;

        /// "gif", "webp" or "jpg" by the first bytes; null for anything else.
        public static string Kind(byte[] b)
        {
            if (b == null) return null;
            bool At(int i, string s) => b.Length >= i + s.Length && !s.Where((c, k) => b[i + k] != c).Any();
            if (At(0, "GIF87a") || At(0, "GIF89a")) return "gif";
            if (At(0, "RIFF") && At(8, "WEBP")) return "webp";
            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
            return null;
        }

        /// Width, height and frames of a GIF, WebP or JPEG this PC can draw, of a sane size; null for the rest.
        /// WebP needs the WebP Image Extension, which most Windows 10 and 11 have: without it the card
        /// would have no face, and the still picture hangs instead.
        public static (int w, int h, int frames)? Measure(byte[] b)
        {
            var kind = Kind(b);
            if (kind == null || b.Length > MaxBytes) return null;
            try
            {
                var d = BitmapDecoder.Create(new MemoryStream(b), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                int w = d.Frames[0].PixelWidth, h = d.Frames[0].PixelHeight, frames = d.Frames.Count;
                // The whole picture, of which a frame may be only a part.
                if (kind == "gif" && b.Length >= 10) { w = b[6] | b[7] << 8; h = b[8] | b[9] << 8; }
                if (kind == "webp") frames = Math.Max(frames, WebPFrames(b));
                if (w <= 0 || h <= 0 || w > MaxPixels / h) return null;
                return (w, h, frames);
            }
            catch (Exception e) { Log.Write("web picture", kind + " cannot be drawn: " + e.Message); return null; }
        }

        /// Counted from the file's own list of parts: the codec may tell of the first frame only.
        public static int WebPFrames(byte[] b)
        {
            int n = 0;
            for (long i = 12; i + 8 <= b.Length;)
            {
                if (b[i] == 'A' && b[i + 1] == 'N' && b[i + 2] == 'M' && b[i + 3] == 'F') n++;
                long size = BitConverter.ToUInt32(b, (int)i + 4);
                i += 8 + size + (size & 1);
            }
            return Math.Max(1, n);
        }

        /// The one copied only when it is as wide and as tall as the still picture that came with it.
        public static bool Fits(byte[] picture, (int w, int h) still) =>
            Measure(picture) is var m && m != null && m.Value.w == still.w && m.Value.h == still.h;

        /// Where the picture copied lives, when the copy is a single picture: an http(s) address, or a
        /// GIF, WebP or JPEG written into the page (kept as text: longer than a Uri may be).
        public static string Address(string html)
        {
            if (string.IsNullOrEmpty(html) || html.Length > MaxHtml) return null;
            var tags = Regex.Matches(html, @"<img\b[^>]*>", RegexOptions.IgnoreCase);
            if (tags.Count != 1) return null;
            var m = Regex.Match(tags[0].Value, @"\ssrc\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var src = WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
            if (src.StartsWith("//")) src = "https:" + src;
            if (Regex.IsMatch(src, @"^data:image/(gif|webp|jpeg|jpg)[;,]", RegexOptions.IgnoreCase)) return src;
            return Web(src) == null ? null : src;
        }

        static Uri Web(string s) =>
            Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u : null;

        /// A picture written into the page needs no fetching.
        public static byte[] Inline(string address)
        {
            if (address == null || !address.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
            int comma = address.IndexOf(',');
            if (comma < 0 || !address.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var b = Convert.FromBase64String(Regex.Replace(address.Substring(comma + 1).Replace("%2B", "+").Replace("%2b", "+").Replace("%2F", "/").Replace("%2f", "/").Replace("%3D", "=").Replace("%3d", "="), @"\s", ""));
                return Kind(b) == null ? null : b;
            }
            catch (FormatException) { return null; }
        }

        /// Only addresses that end as such a picture does are fetched.
        public static bool Fetchable(string address)
        {
            var u = Web(address);
            if (u == null) return false;
            var path = u.AbsolutePath.ToLowerInvariant();
            return new[] { ".gif", ".webp", ".jpg", ".jpeg" }.Any(path.EndsWith);
        }

        /// The page it was copied from: in the HTML copy's own header, or as Chromium browsers put it.
        public static Uri Page(string html, byte[] chromium)
        {
            var m = Regex.Match(html ?? "", @"^SourceURL:(\S+)", RegexOptions.Multiline);
            if (m.Success && m.Index < 1000 && Web(m.Groups[1].Value) is Uri u) return u;
            return chromium == null || chromium.Length > 8192 ? null : Web(Encoding.UTF8.GetString(chromium).Replace("\0", "").Trim());
        }

        /// The picture from its address, or null when it did not come in time, is not a GIF, WebP or JPEG,
        /// or is too large. Waits: not for the main thread.
        public static byte[] Fetch(string address, Uri page, int wait = FetchWait, int max = MaxBytes)
        {
            HttpWebRequest q = null;
            Timer end = null;
            try
            {
                q = (HttpWebRequest)WebRequest.Create(Web(address));
                q.CookieContainer = null;          // none sent, none kept
                q.UseDefaultCredentials = false;   // nor who is signed in to Windows
                q.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
                q.MaximumAutomaticRedirections = 5;
                q.KeepAlive = false;
                q.Timeout = q.ReadWriteTimeout = wait;
                q.UserAgent = "CliPeg";
                q.Accept = "image/gif,image/webp,image/jpeg,image/*;q=0.8";
                // Some sites give their pictures only to their own pages, as they did in the browser.
                // Not from a secure page to an open address, as browsers do.
                if (page != null && !(page.Scheme == Uri.UriSchemeHttps && q.RequestUri.Scheme == Uri.UriSchemeHttp))
                    q.Referer = page.GetLeftPart(UriPartial.Authority) + "/";
                // The two limits above are for each step; this one is for all of it.
                var ask = q;
                end = new Timer(_ => ask.Abort(), null, wait, Timeout.Infinite);
                using (var a = (HttpWebResponse)q.GetResponse())
                {
                    if ((int)a.StatusCode < 200 || (int)a.StatusCode > 299 || a.ContentLength > max) throw new IOException("answer " + (int)a.StatusCode + ", " + a.ContentLength + " bytes");
                    using (var s = a.GetResponseStream())
                    using (var m = new MemoryStream())
                    {
                        var part = new byte[81920];
                        for (int n; (n = s.Read(part, 0, part.Length)) > 0;)
                        {
                            if (m.Length + n > max) { q.Abort(); throw new IOException("larger than " + max + " bytes"); }
                            m.Write(part, 0, n);
                        }
                        if (a.ContentLength >= 0 && m.Length != a.ContentLength) throw new IOException("cut short");
                        var b = m.ToArray();
                        if (Kind(b) == null) throw new IOException("not a GIF, WebP or JPEG");
                        return b;
                    }
                }
            }
            // The address is not written to the log: it may be private.
            catch (Exception e) { Log.Write("web picture", "not fetched: " + e.Message); return null; }
            finally { end?.Dispose(); }
        }
    }
}
