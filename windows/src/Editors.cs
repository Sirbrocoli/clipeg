// Editing without leaving the line, as Markup and the trimming bar on the Mac: draw on a picture, or keep only a
// part of a recording. A picture of CliPeg's own is saved over; anyone else's file stays as it is and the edit is
// saved beside it, as «name (edited)».
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using static CliPeg.Strings;
using IOPath = System.IO.Path;

namespace CliPeg
{
    class Markup : Window
    {
        enum Tool { Pen, Highlighter, Arrow, Box, Oval, Text }
        readonly Item item;
        readonly string path;
        readonly BitmapSource picture;
        readonly Canvas ink = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
        readonly Grid sheet = new Grid();
        readonly List<UIElement> redo = new List<UIElement>();
        readonly List<(Button b, Tool t)> tools = new List<(Button, Tool)>();
        readonly List<(Button b, Color c)> colours = new List<(Button, Color)>();
        Tool tool = Tool.Pen;
        Color colour = Color.FromRgb(0xE0, 0x2B, 0x2B);
        Shape drawing; Point from; TextBox writing;
        bool dirty;
        double Unit => Math.Max(picture.PixelWidth, picture.PixelHeight) / 300.0;

        public static bool CanEdit(Item i) => i.HasPath && !i.Gone && !i.Compressing && Optimiser.IsPicture(i.Path) && File.Exists(i.Path);

        public static void Edit(Item i)
        {
            BitmapSource b;
            try { b = Load(i.Path); }
            catch (Exception e) { Log.Write("markup", e.Message); App.Say(L("Could not open it") + "\n" + i.Name); return; }
            var w = new Markup(i, b);
            Look.Centre(w);
            w.Show(); w.Activate();
        }

        /// The picture as it is seen, turned the way the camera held it, at 96 to the inch so a pixel is a unit.
        internal static BitmapSource Load(string path)
        {
            BitmapFrame f;
            using (var s = File.OpenRead(path)) f = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            BitmapSource b = new FormatConvertedBitmap(f, PixelFormats.Pbgra32, null, 0);
            object o = null; try { o = (f.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation"); } catch { }
            double turn = o is ushort u ? (u == 6 ? 90 : u == 3 ? 180 : u == 8 ? 270 : 0) : 0;
            if (turn != 0) b = new TransformedBitmap(b, new RotateTransform(turn));
            int stride = b.PixelWidth * 4; var px = new byte[stride * b.PixelHeight]; b.CopyPixels(px, stride, 0);
            var flat = BitmapSource.Create(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, stride);
            flat.Freeze();
            return flat;
        }

        internal Markup(Item i, BitmapSource b)
        {
            item = i; path = i.Path; picture = b;
            Look.Dress(this, i.Name);
            var (area, k) = Look.Screen();
            Width = Math.Max(620, Math.Min(area.Width * 0.85, b.PixelWidth / k + 48)); Height = Math.Max(420, Math.Min(area.Height * 0.88, b.PixelHeight / k + 130));
            MinWidth = 560; MinHeight = 360;
            sheet.Width = b.PixelWidth; sheet.Height = b.PixelHeight;
            sheet.Children.Add(new Image { Source = b, Stretch = Stretch.Fill });
            sheet.Children.Add(ink);
            ink.Cursor = Cursors.Cross;
            var bar = new WrapPanel { Margin = new Thickness(10, 8, 10, 8), HorizontalAlignment = HorizontalAlignment.Left };
            void Add(Tool t, string glyph, string name) { var x = Look.Icon(glyph, name, () => { tool = t; Mark(); }); tools.Add((x, t)); bar.Children.Add(x); }
            Add(Tool.Pen, "\uED63", L("Win: Pen"));
            Add(Tool.Highlighter, "\uE7E6", L("Win: Highlighter"));
            Add(Tool.Arrow, "\uE8AD", L("Win: Arrow"));
            Add(Tool.Box, "\uE739", L("Win: Rectangle"));
            Add(Tool.Oval, "\uEA3A", L("Win: Oval"));
            Add(Tool.Text, "\uE8D2", L("Win: Text"));
            bar.Children.Add(new Border { Width = 12 });
            foreach (var c in new[] { Color.FromRgb(0xE0, 0x2B, 0x2B), Color.FromRgb(0xF5, 0xB4, 0x00), Color.FromRgb(0x1E, 0x9E, 0x4A), Color.FromRgb(0x12, 0x6E, 0xD8), Colors.Black, Colors.White })
            {
                var x = Look.Icon("", "#" + c.ToString().Substring(3), () => { colour = c; Mark(); });
                x.Content = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(c), Stroke = Look.Faint, StrokeThickness = 1 };
                colours.Add((x, c)); bar.Children.Add(x);
            }
            bar.Children.Add(new Border { Width = 12 });
            bar.Children.Add(Look.Icon("\uE7A7", L("Win: Undo") + " (Ctrl+Z)", Undo1));
            bar.Children.Add(Look.Icon("\uE7A6", L("Win: Redo") + " (Ctrl+Y)", Redo1));
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 12, 8), VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(Look.Button(L("Cancel"), () => { dirty = false; Close(); }));
            right.Children.Add(Look.Button(L("Win: Save"), Save, main: true));
            var top = new DockPanel();
            DockPanel.SetDock(right, Dock.Right); top.Children.Add(right); top.Children.Add(bar);
            var all = new DockPanel();
            DockPanel.SetDock(top, Dock.Top); all.Children.Add(top);
            all.Children.Add(new Viewbox { Child = sheet, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(16, 4, 16, 16) });
            Content = all;
            ink.MouseLeftButtonDown += Down; ink.MouseMove += Move; ink.MouseLeftButtonUp += Up;
            PreviewKeyDown += (s, e) =>
            {
                if (writing != null) { if (e.Key == Key.Escape) { EndText(); e.Handled = true; } return; }
                bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
                if (ctrl && e.Key == Key.Z) { Undo1(); e.Handled = true; }
                else if (ctrl && e.Key == Key.Y) { Redo1(); e.Handled = true; }
                else if (ctrl && e.Key == Key.S) { Save(); e.Handled = true; }
                else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            Closing += (s, e) =>
            {
                EndText();
                if (!dirty) return;
                int a = Dialogs.Ask(new System.Windows.Interop.WindowInteropHelper(this).Handle, L("Win: Save the changes?"), item.Name, L("Win: Save"), L("Win: Do not save"), L("Cancel"));
                if (a == 0) { if (!Write()) e.Cancel = true; }
                else if (a != 1) e.Cancel = true;
            };
            Mark();
        }

        void Mark()
        {
            EndText();
            foreach (var (b, t) in tools) b.Background = t == tool ? Look.Faint : Brushes.Transparent;
            foreach (var (b, c) in colours) b.BorderBrush = c == colour ? Look.Accent : Brushes.Transparent;
        }

        void Undo1() { EndText(); int n = ink.Children.Count; if (n == 0) return; redo.Add(ink.Children[n - 1]); ink.Children.RemoveAt(n - 1); dirty = ink.Children.Count > 0; }
        void Redo1() { if (redo.Count == 0) return; ink.Children.Add(redo[redo.Count - 1]); redo.RemoveAt(redo.Count - 1); dirty = true; }

        void Down(object s, MouseButtonEventArgs e)
        {
            if (writing != null) { EndText(); return; }
            from = e.GetPosition(ink);
            if (tool == Tool.Text) { Write(from); e.Handled = true; return; }
            Begin(from);
            ink.CaptureMouse();
        }

        void Begin(Point at)
        {
            from = at;
            var brush = new SolidColorBrush(tool == Tool.Highlighter ? Color.FromArgb(0x66, colour.R, colour.G, colour.B) : colour);
            double w = Unit * (tool == Tool.Highlighter ? 6 : 1.4);
            switch (tool)
            {
                case Tool.Pen: case Tool.Highlighter:
                    drawing = new Polyline { Points = new PointCollection { from, new Point(from.X + 0.1, from.Y) } }; break;
                case Tool.Arrow: drawing = new System.Windows.Shapes.Path { Data = Arrow(from, from, w), Fill = brush }; break;
                case Tool.Box: drawing = new Rectangle { RadiusX = Unit, RadiusY = Unit }; break;
                default: drawing = new Ellipse(); break;
            }
            drawing.Stroke = brush; drawing.StrokeThickness = w; drawing.StrokeLineJoin = PenLineJoin.Round; drawing.IsHitTestVisible = false;
            drawing.StrokeStartLineCap = drawing.StrokeEndLineCap = tool == Tool.Highlighter ? PenLineCap.Flat : PenLineCap.Round;
            ink.Children.Add(drawing); redo.Clear(); dirty = true;
        }

        void Move(object s, MouseEventArgs e) { if (drawing != null) To(e.GetPosition(ink)); }

        void To(Point p)
        {
            if (drawing is Polyline l) { l.Points.Add(p); return; }
            if (drawing is System.Windows.Shapes.Path a) { a.Data = Arrow(from, p, a.StrokeThickness); return; }
            Canvas.SetLeft(drawing, Math.Min(from.X, p.X)); Canvas.SetTop(drawing, Math.Min(from.Y, p.Y));
            drawing.Width = Math.Abs(p.X - from.X); drawing.Height = Math.Abs(p.Y - from.Y);
        }

        void Up(object s, MouseButtonEventArgs e) { drawing = null; ink.ReleaseMouseCapture(); }

        static Geometry Arrow(Point a, Point b, double w)
        {
            var v = b - a; double n = v.Length;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                if (n > 0.5)
                {
                    v /= n; var side = new Vector(-v.Y, v.X); double head = Math.Min(w * 5, n);
                    var neck = b - v * head;
                    c.BeginFigure(a, false, false); c.LineTo(neck, true, true);
                    c.BeginFigure(b, true, true); c.LineTo(neck + side * head * 0.5, true, true); c.LineTo(neck - side * head * 0.5, true, true);
                }
            }
            return g;
        }

        void Write(Point p)
        {
            writing = new TextBox
            {
                FontSize = Unit * 9, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(colour), CaretBrush = new SolidColorBrush(colour), Background = Brushes.Transparent,
                BorderBrush = Look.Accent, BorderThickness = new Thickness(Unit * 0.4), MinWidth = Unit * 20, AcceptsReturn = true, Padding = new Thickness(Unit),
            };
            Canvas.SetLeft(writing, p.X); Canvas.SetTop(writing, p.Y - Unit * 6);
            ink.Children.Add(writing);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => writing?.Focus()));
        }

        void EndText()
        {
            if (writing == null) return;
            var w = writing; writing = null;
            ink.Children.Remove(w);
            if (w.Text.Trim().Length == 0) return;
            var t = new TextBlock { Text = w.Text, FontSize = w.FontSize, FontWeight = w.FontWeight, Foreground = w.Foreground, IsHitTestVisible = false, Padding = new Thickness(Unit * 1.4) };
            Canvas.SetLeft(t, Canvas.GetLeft(w)); Canvas.SetTop(t, Canvas.GetTop(w));
            ink.Children.Add(t); redo.Clear(); dirty = true;
        }

        void Save() { EndText(); if (!dirty || Write()) { dirty = false; Close(); } }

        /// For the self-test: a line drawn across, and what is saved.
        internal bool DrawAndSave() { ink.Children.Add(new Line2(0, 0, picture.PixelWidth, picture.PixelHeight, Unit * 3).Shape); dirty = true; bool ok = Write(); dirty = false; return ok; }
        /// For the self-test: one of each, and closing without a question.
        internal void Sample()
        {
            double w = picture.PixelWidth, h = picture.PixelHeight; int n = 0;
            foreach (Tool t in Enum.GetValues(typeof(Tool)))
            {
                if (t == Tool.Text) continue;
                tool = t; colour = colours[n % colours.Count].c;
                Begin(new Point(w * (0.08 + n * 0.17), h * 0.3)); To(new Point(w * (0.2 + n * 0.17), h * 0.6)); drawing = null; n++;
            }
            tool = Tool.Arrow; Mark();
        }
        internal void Discard() { dirty = false; Close(); }
        struct Line2 { public Shape Shape; public Line2(double a, double b, double c, double d, double w) { Shape = new System.Windows.Shapes.Line { X1 = a, Y1 = b, X2 = c, Y2 = d, Stroke = Brushes.Red, StrokeThickness = w }; } }

        bool Write()
        {
            try
            {
                sheet.LayoutTransform = null;
                var size = new Size(picture.PixelWidth, picture.PixelHeight);
                var v = new DrawingVisual();
                ink.Measure(size); ink.Arrange(new Rect(size)); ink.UpdateLayout();
                using (var dc = v.RenderOpen())
                {
                    dc.DrawImage(picture, new Rect(size));
                    dc.DrawRectangle(new VisualBrush(ink) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(size) }, null, new Rect(size));
                }
                var made = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                made.Render(v);
                Edited.Picture(item, path, made);
                return true;
            }
            catch (Exception e)
            {
                Log.Write("markup", e.ToString());
                App.Say(L("Markup could not be saved") + "\n" + L("The picture on the line is unchanged."));
                return false;
            }
        }
    }

    /// Where an edit is saved, and the card that follows it.
    static class Edited
    {
        /// CliPeg's own file is replaced in one step; anyone else's stays and the edit goes beside it.
        public static void Picture(Item item, string path, BitmapSource made)
        {
            var ext = IOPath.GetExtension(path).ToLowerInvariant();
            bool jpeg = ext == ".jpg" || ext == ".jpeg";
            BitmapEncoder enc = jpeg ? new JpegBitmapEncoder { QualityLevel = 92 } : (BitmapEncoder)new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(jpeg ? new FormatConvertedBitmap(made, PixelFormats.Bgr24, null, 0) : made));
            var same = jpeg || ext == ".png" ? path : IOPath.ChangeExtension(path, ".png");
            bool ours = item.Owned && item.Path == path;
            var to = ours ? (same == path ? path : Optimiser.Unique(same)) : Beside(same);
            var temp = IOPath.Combine(IOPath.GetDirectoryName(to), ".clipeg-" + Guid.NewGuid().ToString("N") + IOPath.GetExtension(to));
            try
            {
                using (var f = File.Create(temp)) enc.Save(f);
                Optimiser.Expect(to);
                Native.MoveOver(temp, to);
            }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
            if (ours && to != path) CliPeg.Line.Delete(path);
            Follow(item, to, ours);
            item.Width = made.PixelWidth; item.Height = made.PixelHeight;
            HeldWindow.Of(item)?.Reload();
            CliPeg.Line.Touch();
        }

        /// «name (edited).ext» beside it, numbered when taken.
        public static string Beside(string path)
        {
            var dir = IOPath.GetDirectoryName(path); var name = IOPath.GetFileNameWithoutExtension(path); var ext = IOPath.GetExtension(path); var label = L("Win: edited copy");
            var to = IOPath.Combine(dir, name + " (" + label + ")" + ext);
            for (int n = 2; File.Exists(to); n++) to = IOPath.Combine(dir, name + " (" + label + " " + n + ")" + ext);
            return to;
        }

        /// The card shows the edit. A picture of CliPeg's own keeps its original, for Restore original.
        public static void Follow(Item item, string to, bool ours)
        {
            if (ours) { if (item.Result != null && item.Result.Changed) item.Result.Out = to; }
            else item.Result = null;
            item.Path = to; item.Ocr = null;
        }
    }

    /// A recording and the bar of its length with a handle at each end: only the part between them is kept, without
    /// compressing it again.
    class Trim : Window
    {
        readonly Item item;
        readonly string path;
        readonly double length;
        readonly MediaElement player = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, ScrubbingEnabled = true, Margin = new Thickness(12, 12, 12, 0) };
        readonly Canvas bar = new Canvas { Height = 44, Background = Brushes.Transparent, Margin = new Thickness(26, 10, 26, 0) };
        readonly Border track = new Border { Height = 28, CornerRadius = new CornerRadius(6) }, kept = new Border { Height = 28, BorderThickness = new Thickness(0, 3, 0, 3) }, head = new Border { Width = 2, Height = 36, IsHitTestVisible = false };
        readonly Border left = Handle(), right = Handle();
        readonly TextBlock times = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        readonly Button play, save;
        readonly DispatcherTimer tick;
        double from, to; Border held; bool playing;

        static Border Handle() => new Border { Width = 14, Height = 34, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xB4, 0x00)), Cursor = Cursors.SizeWE, Child = new Border { Width = 2, Height = 14, Background = Brushes.White, CornerRadius = new CornerRadius(1) } };

        internal static Trim Last;
        public static bool CanEdit(Item i) => i.IsVideo && !i.Gone && !i.Compressing && File.Exists(i.Path);

        public static void Edit(Item i)
        {
            var path = i.Path;
            Task.Run(() => Optimiser.Duration(path)).ContinueWith(t =>
            {
                if (t.Result == null || t.Result < 0.2) { App.Say(L("This recording cannot be trimmed")); return; }
                var w = Last = new Trim(i, path, t.Result.Value);
                w.Closed += (s, e) => { if (Last == w) Last = null; };
                Look.Centre(w);
                w.Show(); w.Activate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        Trim(Item i, string path, double length)
        {
            item = i; this.path = path; this.length = length; to = length;
            Look.Dress(this, i.Name);
            Width = 760; Height = 560; MinWidth = 420; MinHeight = 320;
            track.Background = Look.Faint; kept.BorderBrush = left.Background; kept.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xF5, 0xB4, 0)); kept.IsHitTestVisible = false; head.Background = Look.Ink;
            foreach (var e in new UIElement[] { track, kept, head, left, right }) bar.Children.Add(e);
            Canvas.SetTop(track, 8); Canvas.SetTop(kept, 8); Canvas.SetTop(head, 4); Canvas.SetTop(left, 5); Canvas.SetTop(right, 5);
            play = Look.Icon("\uE768", L("Win: Play"), Play);
            save = Look.Button(L("Win: Save"), Save, main: true);
            var row = new DockPanel { Margin = new Thickness(16, 6, 16, 14) };
            var end = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            end.Children.Add(Look.Button(L("Cancel"), Close)); end.Children.Add(save);
            DockPanel.SetDock(end, Dock.Right); DockPanel.SetDock(play, Dock.Left);
            row.Children.Add(end); row.Children.Add(play); row.Children.Add(times);
            var all = new DockPanel();
            DockPanel.SetDock(row, Dock.Bottom); DockPanel.SetDock(bar, Dock.Bottom);
            all.Children.Add(row); all.Children.Add(bar); all.Children.Add(player);
            Content = all;
            bar.SizeChanged += (s, e) => Lay();
            bar.MouseLeftButtonDown += (s, e) =>
            {
                double x = e.GetPosition(bar).X;
                held = Math.Abs(x - X(from)) <= 14 ? left : Math.Abs(x - X(to)) <= 14 ? right : null;
                if (held != null) { Pause(); bar.CaptureMouse(); } else Seek(Math.Max(from, Math.Min(to, x / bar.ActualWidth * length)));
            };
            bar.MouseMove += (s, e) =>
            {
                if (held == null) return;
                double t = Math.Max(0, Math.Min(length, e.GetPosition(bar).X / bar.ActualWidth * length));
                if (held == left) from = Math.Min(t, to - 0.1); else to = Math.Max(t, from + 0.1);
                Seek(held == left ? from : to); Lay();
            };
            bar.MouseLeftButtonUp += (s, e) => { held = null; bar.ReleaseMouseCapture(); };
            tick = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (s, e) => { if (playing && player.Position.TotalSeconds >= to) { Pause(); Seek(from); } Lay(); }, Dispatcher);
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } else if (e.Key == Key.Space) { e.Handled = true; Play(); } };
            Closed += (s, e) => { tick.Stop(); player.Close(); };
            // It is trimmed all the same where Windows cannot play it.
            player.MediaFailed += (s, e) => Log.Write("trim", e.ErrorException?.Message ?? "cannot play");
            player.Source = new Uri(path);
            player.Play(); player.Pause();
        }

        double X(double t) => t / length * bar.ActualWidth;
        static string Clock(double s) => (s >= 3600 ? (int)(s / 3600) + ":" : "") + (s >= 3600 ? ((int)(s / 60) % 60).ToString("00") : ((int)(s / 60)).ToString()) + ":" + (s % 60).ToString("00.0", CultureInfo.InvariantCulture);

        void Lay()
        {
            track.Width = bar.ActualWidth;
            Canvas.SetLeft(kept, X(from)); kept.Width = Math.Max(0, X(to) - X(from));
            Canvas.SetLeft(left, X(from) - 12); Canvas.SetLeft(right, X(to) - 2);
            Canvas.SetLeft(head, X(Math.Max(from, Math.Min(to, player.Position.TotalSeconds))) - 1);
            times.Text = Clock(from) + " – " + Clock(to) + " · " + Clock(to - from);
        }
        void Seek(double t) => player.Position = TimeSpan.FromSeconds(t);
        void Play() { if (playing) { Pause(); return; } if (player.Position.TotalSeconds < from || player.Position.TotalSeconds >= to - 0.05) Seek(from); player.Play(); playing = true; Glyph(); }
        void Pause() { player.Pause(); playing = false; Glyph(); }
        void Glyph() => ((TextBlock)play.Content).Text = playing ? "\uE769" : "\uE768";

        void Save()
        {
            if (from <= 0.01 && to >= length - 0.01) { Close(); return; }
            save.IsEnabled = false; player.Close();
            double a = from, b = to;
            // Beside the recording itself, not its smaller copy: that one goes with the card.
            var beside = item.Source ?? path;
            Task.Run(() => Cut(path, a, b, beside)).ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result == null)
                {
                    if (t.Exception != null) Log.Write("trim", t.Exception.GetBaseException().Message);
                    App.Say(L("The trimmed recording could not be saved") + "\n" + L("The recording on the line is unchanged."));
                    Close();
                    return;
                }
                Done(item, path, t.Result);
                Close();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        internal static void Done(Item item, string was, string made)
        {
            if (item.Path != was) return; // changed meanwhile: the trimmed one stays in its folder
            if (item.Source != null) CliPeg.Line.Delete(was);
            item.Source = null; item.Owned = false; item.Result = null; item.Path = made;
            CliPeg.Line.Touch();
        }

        /// The part from a to b, copied as it is, as a new file. Null when it did not work.
        internal static string Cut(string path, double a, double b, string beside)
        {
            var ext = IOPath.GetExtension(path).ToLowerInvariant() == ".mov" ? ".mov" : ".mp4";
            var made = Edited.Beside(IOPath.ChangeExtension(beside, ext));
            var temp = IOPath.Combine(IOPath.GetTempPath(), "clipeg-trim-" + Guid.NewGuid().ToString("N") + ext);
            string N(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
            try
            {
                int code = Optimiser.Run(600, "ffmpeg", "-nostdin", "-loglevel", "error", "-y", "-ss", N(a), "-i", path, "-t", N(b - a), "-map", "0:v:0", "-map", "0:a?", "-c", "copy", "-movflags", "+faststart", temp);
                if (code != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0) return null;
                Optimiser.Expect(made);
                File.Move(temp, made);
                return made;
            }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
        }
    }
}
