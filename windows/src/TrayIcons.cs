// The five notification-area icons, drawn in code like the Mac menu bar icons (StatusIcons.swift), from the
// same 18-unit sketch: white on a dark taskbar, near black on a light one. «Filled» while copies hang.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CliPeg
{
    static class TrayIcons
    {
        // The colour clothespin is the app icon itself, and reads on any taskbar; the five drawn ones follow
        // the Mac's menu bar icons, with lines thick enough for a 16-pixel tray.
        public static readonly string[] Styles = { "mark", "color", "pin", "paper", "pinPaper", "line", "shirt" };
        public static readonly string[] Names = { "CliPeg", "Win: Red clothespin", "Clothespin", "Folded paper", "Pegged paper", "Clothesline", "T-shirt" };

        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        public static bool DarkTaskbar
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return (k?.GetValue("SystemUsesLightTheme") as int?) != 1; }
                catch { return true; }
            }
        }

        public static int SmallSize
        {
            get
            {
                try { uint dpi = GetDpiForSystem(); return Native.GetSystemMetricsForDpi(49, dpi); } // SM_CXSMICON
                catch { return 16; }
            }
        }

        public static Icon AppIcon(int px)
        {
            using (var s = typeof(TrayIcons).Assembly.GetManifestResourceStream("app.ico")) return new Icon(s, px, px);
        }

        /// The colours of the clothespin, as on the Mac (PinColor.swift): on a light taskbar and, brighter, on a dark one.
        public static readonly (string key, string name, int light, int dark)[] Pins =
        {
            ("white", "White", 0xFFFFFF, 0xFFFFFF), ("black", "Black", 0x000000, 0x000000), ("blue", "Blue", 0x0A66DB, 0x409CFF),
            ("purple", "Purple", 0x853DCC, 0xC07AFF), ("green", "Green", 0x178F3B, 0x40D16B), ("red", "Red", 0xD62E29, 0xFF544A),
        };
        static Color Rgb(int hex) => Color.FromArgb(255, hex >> 16 & 255, hex >> 8 & 255, hex & 255);

        /// CliPeg's mark, as on the Mac: the paper (tray.png) in the taskbar's colour, the clothespin (tray-pin.png) in
        /// the one picked. White on a light taskbar and black on a dark one would not be seen: those get a grey line.
        internal static Bitmap MarkPicture(int px, bool dark, string key)
        {
            var c = Array.Find(Pins, p => p.key == key);
            var paper = dark ? Color.White : Color.FromArgb(28, 28, 28);
            var pin = Rgb(dark ? c.dark : c.light);
            if (key == (dark ? "black" : "white")) return Outlined(px, paper, pin, Rgb(dark ? 0xB0B0B0 : 0x707070));
            var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var one = Layer("tray.png", px, paper)) g.DrawImageUnscaled(one, 0, 0);
                using (var one = Layer("tray-pin.png", px, pin)) g.DrawImageUnscaled(one, 0, 0);
            }
            return bmp;
        }

        /// A line round the clothespin, and the thin gaps inside it filled: at 16 pixels they turned it to grey mush.
        /// Drawn four times as large and made small once, a little smaller than the rest so that the line is not cut off.
        static Bitmap Outlined(int px, Color paper, Color pin, Color line)
        {
            const int Times = 4;
            int big = px * Times;
            float w = 1.1f * big / 18f;
            int inner = (int)Math.Round(big - 2 * w);
            var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var large = new Bitmap(big, big, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(large))
                {
                    g.Clear(Color.Transparent);
                    void Draw(string name, Color color, float around)
                    {
                        using (var one = Layer(name, inner, color))
                        {
                            for (int i = 0; around > 0 && i < 16; i++)
                                g.DrawImageUnscaled(one, (int)Math.Round(w + around * Math.Cos(i * Math.PI / 8)), (int)Math.Round(w + around * Math.Sin(i * Math.PI / 8)));
                            g.DrawImageUnscaled(one, (int)Math.Round(w), (int)Math.Round(w));
                        }
                    }
                    Draw("tray.png", paper, 0);
                    Draw("tray-pin.png", line, w);
                    Draw("tray-pin.png", pin, 0.35f * w);
                }
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(large, 0, 0, px, px);
                }
            }
            return bmp;
        }

        /// One drawing, black on clear, small and in its colour.
        static Bitmap Layer(string name, int px, Color color)
        {
            var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var s = typeof(TrayIcons).Assembly.GetManifestResourceStream(name))
            using (var src = new Bitmap(s))
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(src, 0, 0, px, px);
            }
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                    bmp.SetPixel(x, y, Color.FromArgb(bmp.GetPixel(x, y).A, color));
            return bmp;
        }

        static Icon Mark(int px, bool dark)
        {
            using (var bmp = MarkPicture(px, dark, Settings.S.PinColor))
            {
                var h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        /// A new icon; the caller destroys the old one's handle.
        /// While compressing files: a ring with a pie that fills clockwise from the top, as on the Mac.
        public static Icon Pie(double fraction)
        {
            int px = SmallSize;
            var color = DarkTaskbar ? Color.White : Color.FromArgb(28, 28, 28);
            using (var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    float k = px / 18f;
                    var ring = new RectangleF(2.5f * k, 2.5f * k, 13f * k, 13f * k);
                    using (var pen = new Pen(color, 1.6f * k)) g.DrawEllipse(pen, ring);
                    float sweep = (float)(360 * Math.Max(0, Math.Min(1, fraction)));
                    if (sweep > 0)
                    {
                        var inner = RectangleF.Inflate(ring, -2f * k, -2f * k);
                        using (var brush = new SolidBrush(color)) g.FillPie(brush, inner.X, inner.Y, inner.Width, inner.Height, -90, sweep);
                    }
                }
                var h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        public static Icon Make(string style, bool filled)
        {
            int px = SmallSize;
            if (style == "color") return AppIcon(px);
            var color = DarkTaskbar ? Color.White : Color.FromArgb(28, 28, 28);
            if (style == "mark") return Mark(px, DarkTaskbar);
            using (var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    float k = px / 18f;
                    g.Transform = new Matrix(k, 0, 0, -k, 0, px); // the sketch is drawn y-up, as on the Mac
                    new Sketch(g, color, filled).Draw(Array.IndexOf(Styles, style) < 0 ? "pin" : style);
                }
                var h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        class Sketch
        {
            readonly Graphics g; readonly Color color; readonly bool filled;
            const float Bold = 1.6f;                // 0.2.2: thicker, they were hard to see
            const float Stroke = 1.3f * Bold;
            public Sketch(Graphics g, Color c, bool f) { this.g = g; color = c; filled = f; }

            public void Draw(string style)
            {
                switch (style)
                {
                    case "paper": FoldedPaper(); break;
                    case "pinPaper": Part(i => Rounded(new RectangleF(2.5f, 1, 13, 10), 1.2f, i)); Pin(9.2f, 6, 11.5f); break;
                    case "line": Clothesline(); break;
                    case "shirt": Shirt(); break;
                    default: Pin(9, 1, 16); break;
                }
            }

            void Clear(GraphicsPath p)
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var b = new SolidBrush(Color.Transparent)) g.FillPath(b, p);
                g.CompositingMode = CompositingMode.SourceOver;
            }

            /// One closed shape: a thin gap cleared around it, then filled, then (outline style) its inside cleared.
            void Part(Func<float, GraphicsPath> shape, float alpha = 1)
            {
                using (var gap = shape(-0.8f)) Clear(gap);
                using (var p = shape(0)) using (var b = new SolidBrush(Color.FromArgb((int)(alpha * 255), color))) g.FillPath(b, p);
                if (!filled) using (var inner = shape(Stroke)) Clear(inner);
            }

            static GraphicsPath Rounded(RectangleF r, float radius, float inset, float turn = 0, PointF pivot = default)
            {
                r.Inflate(-inset, -inset);
                float rad = Math.Max(radius - inset, 0.2f), d = rad * 2;
                var p = new GraphicsPath();
                if (r.Width <= 0 || r.Height <= 0) return p;
                d = Math.Min(d, Math.Min(r.Width, r.Height));
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                if (turn != 0) using (var m = new Matrix()) { m.RotateAt(turn, pivot); p.Transform(m); }
                return p;
            }

            /// A clothespin like the app icon: one leg upright, the other leaning open, a wire spring where they cross.
            void Pin(float x, float y, float h)
            {
                float w = h * 0.27f;
                var pivot = new PointF(x, y + h * 0.36f);
                var leaning = new RectangleF(x - w * 0.1f, y + h * 0.16f, w, h * 0.84f);
                Part(i => Rounded(leaning, w / 2, i, -24, pivot));
                Part(i => Rounded(new RectangleF(x - w * 0.95f, y, w, h), w / 2, i));
                float d = h * 0.2f;
                using (var ring = new GraphicsPath())
                {
                    ring.AddEllipse(pivot.X - d / 2, pivot.Y - d / 2, d, d);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var clear = new Pen(Color.Transparent, 2.6f * Bold)) g.DrawPath(clear, ring);
                    g.CompositingMode = CompositingMode.SourceOver;
                    using (var pen = new Pen(color, 1.1f * Bold)) g.DrawPath(pen, ring);
                }
            }

            /// A sheet with its top corner folded down.
            void FoldedPaper()
            {
                const float ear = 5.5f;
                Part(i =>
                {
                    var p = new GraphicsPath();
                    p.AddPolygon(new[] {
                        new PointF(3 + i, 1.2f + i), new PointF(15 - i, 1.2f + i), new PointF(15 - i, 16.8f - ear - i * 0.4f),
                        new PointF(15 - ear - i * 0.4f, 16.8f - i), new PointF(3 + i, 16.8f - i) });
                    return p;
                });
                Part(i =>
                {
                    var p = new GraphicsPath();
                    p.AddPolygon(new[] { new PointF(15 - ear + i, 16.8f - i * 2.4f), new PointF(15 - ear + i, 16.8f - ear + i), new PointF(15 - i * 2.4f, 16.8f - ear + i) });
                    return p;
                }, filled ? 0.5f : 1);
            }

            /// A sagging line with two sheets pegged on it.
            void Clothesline()
            {
                Part(i => Rounded(new RectangleF(1.8f, 2.5f, 6.4f, 10.2f), 1, i));
                Part(i => Rounded(new RectangleF(9.8f, 4, 6.4f, 8.6f), 1, i));
                using (var pen = new Pen(color, 1.25f * Bold) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawBezier(pen, 0.5f, 15.8f, 6, 11.2f, 12, 11.2f, 17.5f, 15.8f);
                foreach (var x in new[] { 5f, 13f })
                {
                    using (var hole = Rounded(new RectangleF(x - 1.5f, 10.2f, 3, 4.8f), 1.4f, 0)) Clear(hole);
                    using (var peg = Rounded(new RectangleF(x - 0.9f, 10.8f, 1.8f, 3.6f), 0.9f, 0)) using (var b = new SolidBrush(color)) g.FillPath(b, peg);
                }
            }

            void Shirt()
            {
                using (var p = new GraphicsPath())
                {
                    p.AddLines(new[] {
                        new PointF(4.8f, 1.5f), new PointF(13.2f, 1.5f), new PointF(13.2f, 9.3f), new PointF(15.2f, 8.2f),
                        new PointF(17.2f, 11.9f), new PointF(12.1f, 16.2f), new PointF(11.1f, 16.2f) });
                    p.AddBezier(11.1f, 16.2f, 10.6f, 13.9f, 7.4f, 13.9f, 6.9f, 16.2f);
                    p.AddLines(new[] { new PointF(6.9f, 16.2f), new PointF(5.9f, 16.2f), new PointF(0.8f, 11.9f), new PointF(2.8f, 8.2f), new PointF(4.8f, 9.3f) });
                    p.CloseFigure();
                    if (filled) using (var b = new SolidBrush(color)) g.FillPath(b, p);
                    else using (var pen = new Pen(color, Stroke) { LineJoin = LineJoin.Round }) g.DrawPath(pen, p);
                }
            }
        }
    }
}
