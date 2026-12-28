// Reading and rewriting PNG chunks, as on the Mac (Optimiser.swift, PNGChunks): enough to carry a colour
// profile across an engine or a decoder that drops it.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace CliPeg
{
    static class PngChunks
    {
        static readonly HashSet<string> ColorChunks = new HashSet<string> { "iCCP", "sRGB", "gAMA", "cHRM" };

        /// Each chunk's name and place, or null when this is not a whole PNG.
        static List<(string type, int start, int end)> List(byte[] b)
        {
            var sign = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            if (b.Length < 8 || !b.Take(8).SequenceEqual(sign)) return null;
            var list = new List<(string, int, int)>();
            for (int i = 8; i + 12 <= b.Length;)
            {
                long length = (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);
                if (i + 12 + length > b.Length) return null;
                var type = Encoding.ASCII.GetString(b, i + 4, 4);
                int end = (int)(i + 12 + length);
                list.Add((type, i, end));
                if (type == "IEND") break;
                i = end;
            }
            return list;
        }

        /// The iCCP chunk whole, or null without one.
        public static byte[] Profile(byte[] png)
        {
            var c = List(png)?.FirstOrDefault(x => x.type == "iCCP") ?? default;
            return c.type == null ? null : png.Skip(c.start).Take(c.end - c.start).ToArray();
        }

        /// An sRGB profile changes nothing pngquant does not already assume.
        public static bool IsSrgb(byte[] chunk)
        {
            var name = Encoding.ASCII.GetString(chunk, 8, Math.Min(79, chunk.Length - 12)).Split('\0')[0];
            return name.IndexOf("srgb", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// The same PNG without its colour chunks, with this profile after IHDR when given. Null when it cannot be read.
        public static byte[] WithProfile(byte[] png, byte[] chunk)
        {
            var list = List(png);
            if (list == null) return null;
            var o = new MemoryStream(png.Length + (chunk?.Length ?? 0));
            o.Write(png, 0, 8);
            foreach (var c in list.Where(c => !ColorChunks.Contains(c.type)))
            {
                o.Write(png, c.start, c.end - c.start);
                if (c.type == "IHDR" && chunk != null) o.Write(chunk, 0, chunk.Length);
            }
            return o.ToArray();
        }

        /// A profile as an iCCP chunk; null when it is not for RGB pictures.
        public static byte[] FromIcc(byte[] icc)
        {
            if (icc == null || icc.Length < 132 || Encoding.ASCII.GetString(icc, 16, 4) != "RGB ") return null;
            var body = new MemoryStream();
            var head = Encoding.ASCII.GetBytes("iCCPprofile\0\0");
            body.Write(head, 0, head.Length);
            body.WriteByte(0x78); body.WriteByte(0x9C); // zlib
            using (var z = new DeflateStream(body, CompressionLevel.Optimal, true)) z.Write(icc, 0, icc.Length);
            uint a = 1, b = 0;
            foreach (var v in icc) { a = (a + v) % 65521; b = (b + a) % 65521; }
            Put(body, b << 16 | a);
            var data = body.ToArray();
            var o = new MemoryStream();
            Put(o, (uint)(data.Length - 4)); o.Write(data, 0, data.Length); Put(o, Crc(data));
            return o.ToArray();
        }

        static void Put(Stream s, uint v) { for (int k = 24; k >= 0; k -= 8) s.WriteByte((byte)(v >> k)); }

        static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFF;
            foreach (var v in data) { c ^= v; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; }
            return ~c;
        }
    }
}
