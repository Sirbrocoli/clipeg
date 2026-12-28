// What a compressed photo says about itself: how it was held, when it was taken and its colours, and
// nothing else. The place, the device, captions and previews stay out, known or not.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CliPeg
{
    /// The facts kept from the original.
    class PhotoFacts
    {
        public int Turn = 1;                                                        // EXIF orientation, 1 upright
        public string Changed;                                                      // DateTime
        public readonly SortedDictionary<int, string> Dates = new SortedDictionary<int, string>(); // Exif IFD: taken, digitized and their time zones
        public bool Any => Turn != 1 || Changed != null || Dates.Count > 0;
    }

    static class JpegMeta
    {
        const int TurnTag = 0x0112, ChangedTag = 0x0132, ExifTag = 0x8769;
        static readonly int[] DateTags = { 0x9003, 0x9004, 0x9010, 0x9011, 0x9012 };

        /// The facts in a JPEG; none when it has no EXIF. Throws when what is there cannot be read.
        public static PhotoFacts Read(byte[] jpeg)
        {
            foreach (var s in Header(jpeg))
                if (s.Marker == 0xE1 && Starts(jpeg, s.Body, s.End, "Exif\0\0")) return ReadTiff(jpeg, s.Body + 6, s.End);
            return new PhotoFacts();
        }

        /// The colour profile in a JPEG, whole, or null.
        public static byte[] Profile(byte[] jpeg)
        {
            var parts = new SortedDictionary<int, byte[]>();
            foreach (var s in Header(jpeg))
                if (s.Marker == 0xE2 && Starts(jpeg, s.Body, s.End, "ICC_PROFILE\0") && s.End - s.Body > 14)
                    parts[jpeg[s.Body + 12]] = jpeg.Skip(s.Body + 14).Take(s.End - s.Body - 14).ToArray();
            return parts.Count == 0 ? null : parts.Values.SelectMany(p => p).ToArray();
        }

        /// The same picture with only its colours and these facts. What follows the picture goes too.
        public static byte[] Rewrite(byte[] jpeg, PhotoFacts facts)
        {
            var o = new MemoryStream(jpeg.Length);
            void Copy(int from, int to) => o.Write(jpeg, from, to - from);
            Copy(0, 2);
            bool exif = !facts.Any;
            void Exif() { if (exif) return; exif = true; var b = Segment(facts); o.Write(b, 0, b.Length); }
            int i = 2;
            while (true)
            {
                var s = Next(jpeg, i);
                if (s.Marker == 0xD9) { Exif(); Copy(s.Start, s.End); return o.ToArray(); }
                bool jfif = s.Marker == 0xE0 && Starts(jpeg, s.Body, s.End, "JFIF\0");
                if (!jfif) Exif(); // right after JFIF, or first
                bool about = s.Marker >= 0xE0 && s.Marker <= 0xEF || s.Marker == 0xFE;
                bool keep = !about || jfif || s.Marker == 0xE2 && Starts(jpeg, s.Body, s.End, "ICC_PROFILE\0") || s.Marker == 0xEE && Starts(jpeg, s.Body, s.End, "Adobe");
                if (keep) Copy(s.Start, s.End);
                i = s.End;
                if (s.Marker != 0xDA) continue;
                // The picture itself, up to the next marker that is not part of it.
                int from = i;
                while (i + 1 < jpeg.Length && !(jpeg[i] == 0xFF && jpeg[i + 1] != 0 && jpeg[i + 1] != 0xFF && (jpeg[i + 1] < 0xD0 || jpeg[i + 1] > 0xD7))) i++;
                if (i + 1 >= jpeg.Length) throw new InvalidDataException("JPEG without an end");
                Copy(from, i);
            }
        }

        struct Part { public int Marker, Start, Body, End; }

        static Part Next(byte[] b, int i)
        {
            int start = i;
            if (i + 1 >= b.Length || b[i] != 0xFF) throw new InvalidDataException("JPEG marker expected at " + i);
            while (i + 1 < b.Length && b[i + 1] == 0xFF) i++;
            if (i + 1 >= b.Length) throw new InvalidDataException("JPEG cut short");
            int marker = b[i + 1]; i += 2;
            if (marker == 0xD9 || marker == 0x01 || marker >= 0xD0 && marker <= 0xD7) return new Part { Marker = marker, Start = start, Body = i, End = i };
            if (i + 2 > b.Length) throw new InvalidDataException("JPEG cut short");
            int end = i + (b[i] << 8 | b[i + 1]);
            if (end < i + 2 || end > b.Length) throw new InvalidDataException("JPEG segment too long");
            return new Part { Marker = marker, Start = start, Body = i + 2, End = end };
        }

        /// The segments before the picture.
        static IEnumerable<Part> Header(byte[] b)
        {
            if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) throw new InvalidDataException("not a JPEG");
            for (int i = 2; ;)
            {
                var s = Next(b, i);
                if (s.Marker == 0xDA || s.Marker == 0xD9) yield break;
                yield return s;
                i = s.End;
            }
        }

        static bool Starts(byte[] b, int at, int end, string text)
        {
            if (at + text.Length > end) return false;
            for (int i = 0; i < text.Length; i++) if (b[at + i] != text[i]) return false;
            return true;
        }

        static PhotoFacts ReadTiff(byte[] b, int at, int end)
        {
            var facts = new PhotoFacts();
            if (end - at < 8) throw new InvalidDataException("EXIF cut short");
            bool little = b[at] == 'I';
            int U16(int o) { Check(o, 2); return little ? b[at + o] | b[at + o + 1] << 8 : b[at + o] << 8 | b[at + o + 1]; }
            long U32(int o) => little ? U16(o) + 65536L * U16(o + 2) : 65536L * U16(o) + U16(o + 2);
            void Check(long o, long n) { if (o < 0 || at + o + n > end) throw new InvalidDataException("EXIF points outside itself"); }
            string Text(int e)
            {
                long n = U32(e + 4); if (U16(e + 2) != 2 || n < 1 || n > 64) return null;
                long o = n <= 4 ? e + 8 : U32(e + 8); Check(o, n);
                var t = Encoding.ASCII.GetString(b, at + (int)o, (int)n).TrimEnd('\0', ' ');
                return t.Length > 0 && t.All(c => char.IsDigit(c) || ": +-Z".IndexOf(c) >= 0) ? t : null; // a date, not words
            }
            void Folder(long folder, bool first)
            {
                Check(folder, 2);
                int n = U16((int)folder);
                for (int k = 0; k < n; k++)
                {
                    int e = (int)folder + 2 + 12 * k; Check(e, 12);
                    int tag = U16(e);
                    if (first && tag == TurnTag) { int t = U16(e + 8); if (t >= 1 && t <= 8) facts.Turn = t; }
                    else if (first && tag == ChangedTag) facts.Changed = Text(e);
                    else if (first && tag == ExifTag) Folder(U32(e + 8), false);
                    else if (!first && DateTags.Contains(tag)) { var t = Text(e); if (t != null) facts.Dates[tag] = t; }
                }
            }
            Folder(U32(4), true);
            return facts;
        }

        /// A small EXIF segment with these facts, big-endian.
        static byte[] Segment(PhotoFacts f)
        {
            var t = new List<byte>();
            void P16(int v) { t.Add((byte)(v >> 8)); t.Add((byte)v); }
            void P32(int v) { P16(v >> 16 & 0xFFFF); P16(v & 0xFFFF); }
            void Folder(List<(int tag, int number, string text)> rows)
            {
                int data = t.Count + 2 + 12 * rows.Count + 4;
                var after = new List<byte>();
                P16(rows.Count);
                foreach (var (tag, number, text) in rows)
                {
                    P16(tag);
                    if (text != null)
                    {
                        var s = Encoding.ASCII.GetBytes(text + "\0");
                        P16(2); P32(s.Length);
                        if (s.Length <= 4) { t.AddRange(s); for (int k = s.Length; k < 4; k++) t.Add(0); }
                        else { P32(data + after.Count); after.AddRange(s); if (after.Count % 2 == 1) after.Add(0); }
                    }
                    else if (tag == ExifTag) { P16(4); P32(1); P32(-1); }
                    else { P16(3); P32(1); P16(number); P16(0); }
                }
                P32(0);
                t.AddRange(after);
            }
            t.AddRange(Encoding.ASCII.GetBytes("MM")); P16(42); P32(8);
            var main = new List<(int, int, string)> { (TurnTag, f.Turn, null) };
            if (f.Changed != null) main.Add((ChangedTag, 0, f.Changed));
            if (f.Dates.Count > 0) main.Add((ExifTag, 0, null));
            Folder(main);
            if (f.Dates.Count > 0)
            {
                int at = t.Count, pointer = 8 + 2 + 12 * (main.Count - 1) + 8;
                t[pointer] = (byte)(at >> 24); t[pointer + 1] = (byte)(at >> 16); t[pointer + 2] = (byte)(at >> 8); t[pointer + 3] = (byte)at;
                Folder(f.Dates.Select(d => (d.Key, 0, d.Value)).ToList());
            }
            int length = t.Count + 8;
            return new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length }.Concat(Encoding.ASCII.GetBytes("Exif\0\0")).Concat(t).ToArray();
        }
    }
}
