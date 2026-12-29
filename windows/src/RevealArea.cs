// Where resting the pointer at the top of the screen brings the line down, as on the Mac: the middle, a small
// middle, the whole edge, a corner, CliPeg's icon, or stretches drawn by hand. And the windows to draw them on.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    static class RevealArea
    {
        public static readonly string[] Fixed = { "middle", "smallMiddle", "whole", "topLeft", "topRight", "icon" };
        public static readonly double[] Delays = { 0.25, 0.5, 1, 2 };
        /// How far the pointer may drift and still count as resting, and how wide a corner and the least drawn part are.
        public const double Stillness = 6, Corner = 8, Least = 24;

        public static string Title(string area)
        {
            switch (area)
            {
                case "smallMiddle": return L("Small middle");
                case "whole": return L("Win: Whole top edge");
                case "topLeft": return L("Top left corner");
                case "topRight": return L("Top right corner");
                case "icon": return L("CliPeg icon only");
                case "custom": return L("Custom…");
                default: return L("Win: Middle of the top edge");
            }
        }

        /// The stretches of the top edge, as fractions of a screen `width` units wide.
        public static List<(double from, double to)> Spans(string area, string drawn, double width)
        {
            double c = Corner / Math.Max(width, 1);
            switch (area)
            {
                case "smallMiddle": return new List<(double, double)> { (5.0 / 12, 7.0 / 12) };
                case "whole": return new List<(double, double)> { (0, 1) };
                case "topLeft": return new List<(double, double)> { (0, c) };
                case "topRight": return new List<(double, double)> { (1 - c, 1) };
                case "icon": return new List<(double, double)>();
                case "custom": var own = Parse(drawn); if (own.Count > 0) return own; break;
            }
            return new List<(double, double)> { (1.0 / 3, 2.0 / 3) };
        }

        /// In order, inside the edge, and stretches that touch or overlap joined into one.
        public static List<(double from, double to)> Merged(IEnumerable<(double from, double to)> spans)
        {
            var result = new List<(double from, double to)>();
            foreach (var s in spans.Select(x => (from: Math.Max(0, Math.Min(x.from, x.to)), to: Math.Min(1, Math.Max(x.from, x.to)))).Where(x => x.to > x.from).OrderBy(x => x.from))
            {
                int n = result.Count;
                if (n > 0 && s.from <= result[n - 1].to) result[n - 1] = (result[n - 1].from, Math.Max(result[n - 1].to, s.to));
                else result.Add(s);
            }
            return result;
        }

        public static List<(double from, double to)> Parse(string text)
        {
            var list = new List<(double, double)>();
            foreach (var part in (text ?? "").Split(';'))
            {
                var ends = part.Split('-');
                if (ends.Length == 2 && double.TryParse(ends[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.TryParse(ends[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) list.Add((a, b));
            }
            return Merged(list);
        }

        public static string Write(IEnumerable<(double from, double to)> spans) =>
            string.Join(";", spans.Select(s => s.from.ToString("0.####", CultureInfo.InvariantCulture) + "-" + s.to.ToString("0.####", CultureInfo.InvariantCulture)));

        /// The pointer, in pixels, is where it brings the line down. `icon` is where the tray icon is.
        public static bool Holds(Native.POINT p, Native.RECT screen, double scale, string area, string drawn, Native.RECT? icon)
        {
            if (area == "icon") return icon is Native.RECT i && p.X >= i.Left && p.X < i.Right && p.Y >= i.Top && p.Y < i.Bottom;
            if (p.Y > screen.Top + 1) return false;
            double w = screen.Right - screen.Left, x = p.X - screen.Left;
            return Spans(area, drawn, w / scale).Any(s => x >= Math.Floor(s.from * w) && x <= Math.Ceiling(s.to * w));
        }

        static Window preview;
        /// The area lit up along the top edge for a moment, after it is chosen.
        public static void Preview()
        {
            preview?.Close(); preview = null;
            var (area, _) = Look.Screen();
            var spans = Spans(Settings.S.RevealArea, Settings.S.RevealSpans, area.Width);
            if (spans.Count == 0) return;
            var c = new Canvas();
            foreach (var s in spans)
            {
                var r = new Rectangle { Width = Math.Max(4, (s.to - s.from) * area.Width), Height = 8, RadiusX = 4, RadiusY = 4, Fill = Look.Accent, Opacity = 0.75 };
                Canvas.SetLeft(r, s.from * area.Width); c.Children.Add(r);
            }
            var w = new Window { Content = c, Width = area.Width, Height = 8, IsHitTestVisible = false, Focusable = false, Title = "" };
            Look.Float(w);
            preview = w;
            AreaEditor.AtTop(w, 8);
            w.Show();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            t.Tick += (s, e) => { t.Stop(); w.Close(); if (preview == w) preview = null; };
            t.Start();
        }
    }

    /// Custom…: the screen dims, and stretches are drawn along its top edge. Dragging across an empty part adds one,
    /// dragging one moves it, dragging its ends resizes it, a click picks one and Delete removes it. Enter saves.
    class AreaEditor : Window
    {
        static AreaEditor current;
        public static bool IsOpen => current != null;
        internal static AreaEditor Current => current;
        const double Bar = 44;

        readonly Canvas stage = new Canvas { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        readonly Action<List<(double, double)>> save;
        List<(double from, double to)> spans;
        int picked = -1, held = -1;
        enum Grip { None, Start, End, Whole, New }
        Grip grip; double pressX; (double from, double to) pressed; bool moved;

        public static void Open(List<(double, double)> spans, Action<List<(double, double)>> save)
        {
            current?.Close();
            var w = new AreaEditor(spans, save);
            current = w;
            AtTop(w, 0);
            w.Show(); w.Activate(); w.Focus();
        }

        /// Along the top of the screen under the pointer, `height` units high; 0 covers the whole screen.
        internal static void AtTop(Window w, double height)
        {
            var h = new WindowInteropHelper(w).EnsureHandle();
            var (screen, _, dpi) = Native.MonitorAtPointer();
            int cx = screen.Right - screen.Left, cy = height > 0 ? (int)(height * dpi / 96.0) : screen.Bottom - screen.Top;
            w.Width = cx * 96.0 / dpi; w.Height = cy * 96.0 / dpi;
            Native.SetWindowPos(h, Native.HWND_TOPMOST, screen.Left, screen.Top, cx, cy, Native.SWP_NOACTIVATE);
        }

        AreaEditor(List<(double, double)> spans, Action<List<(double, double)>> save)
        {
            this.spans = spans; this.save = save;
            Look.Float(this);
            ShowActivated = true; Focusable = true; Cursor = Cursors.Cross; Title = L("Area");
            Content = stage;
            SizeChanged += (s, e) => Draw();
            MouseLeftButtonDown += (s, e) => { Down(e.GetPosition(stage).X); CaptureMouse(); };
            MouseMove += (s, e) => { double x = e.GetPosition(stage).X; if (grip != Grip.None) Drag(x); else Cursor = At(x, out _) == Grip.Whole ? Cursors.SizeAll : At(x, out _) == Grip.New ? Cursors.Cross : Cursors.SizeWE; };
            MouseLeftButtonUp += (s, e) => Up();
            PreviewKeyDown += (s, e) =>
            {
                e.Handled = true;
                if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.Enter) { var kept = RevealArea.Merged(this.spans); Close(); if (kept.Count > 0) save(kept); }
                else if ((e.Key == Key.Delete || e.Key == Key.Back) && grip == Grip.None && picked >= 0 && picked < this.spans.Count) { this.spans.RemoveAt(picked); picked = -1; Draw(); }
                else e.Handled = false;
            };
            Closed += (s, e) => { if (current == this) current = null; };
        }

        double X(double f) => f * ActualWidth;

        Grip At(double x, out int i)
        {
            // The ends first, so a narrow stretch can still be resized.
            for (i = 0; i < spans.Count; i++) if (Math.Abs(x - X(spans[i].from)) <= 8) return Grip.Start;
            for (i = 0; i < spans.Count; i++) if (Math.Abs(x - X(spans[i].to)) <= 8) return Grip.End;
            for (i = 0; i < spans.Count; i++) if (x >= X(spans[i].from) && x <= X(spans[i].to)) return Grip.Whole;
            i = -1;
            return Grip.New;
        }

        internal void Down(double x)
        {
            grip = At(x, out held); pressX = x; moved = false;
            if (held >= 0) pressed = spans[held];
        }

        internal void Drag(double x)
        {
            if (Math.Abs(x - pressX) > 2) moved = true;
            if (!moved) return;
            double w = Math.Max(1, ActualWidth), f = Math.Max(0, Math.Min(1, x / w)), least = RevealArea.Least / w;
            if (grip == Grip.Start) spans[held] = (Math.Min(f, spans[held].to - least), spans[held].to);
            else if (grip == Grip.End) spans[held] = (spans[held].from, Math.Max(f, spans[held].from + least));
            else if (grip == Grip.Whole)
            {
                double n = pressed.to - pressed.from, a = Math.Max(0, Math.Min(1 - n, pressed.from + (x - pressX) / w));
                spans[held] = (a, a + n);
            }
            else
            {
                double p = Math.Max(0, Math.Min(1, pressX / w)), a = Math.Min(p, f);
                var s = (a, Math.Max(Math.Max(p, f), a + least));
                if (held >= 0) spans[held] = s; else { spans.Add(s); held = spans.Count - 1; }
            }
            picked = held;
            Draw();
        }

        internal void Up()
        {
            ReleaseMouseCapture();
            if (moved && held >= 0) { var d = spans[held]; spans = RevealArea.Merged(spans); picked = spans.FindIndex(s => s.from <= d.from + 0.0001 && d.to <= s.to + 0.0001); }
            else picked = grip == Grip.New ? -1 : held;
            grip = Grip.None; held = -1;
            Draw();
        }

        internal List<(double from, double to)> Now => spans;

        void Draw()
        {
            stage.Children.Clear();
            var bar = new Rectangle { Width = ActualWidth, Height = Bar, Fill = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)) };
            stage.Children.Add(bar);
            for (int i = 0; i < spans.Count; i++)
            {
                double a = X(spans[i].from), n = Math.Max(RevealArea.Corner, X(spans[i].to) - a);
                var r = new Rectangle { Width = n, Height = Bar - 4, RadiusX = 6, RadiusY = 6, Fill = Look.Accent, Stroke = Brushes.White, StrokeThickness = i == picked ? 3 : 1, Opacity = i == picked ? 0.95 : 0.75 };
                Canvas.SetLeft(r, a); Canvas.SetTop(r, 2); stage.Children.Add(r);
                foreach (var x in new[] { a + 3, a + n - 7 })
                {
                    var g = new Rectangle { Width = 4, Height = 16, RadiusX = 2, RadiusY = 2, Fill = Brushes.White };
                    Canvas.SetLeft(g, x); Canvas.SetTop(g, (Bar - 16) / 2); stage.Children.Add(g);
                }
            }
            var hint = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 10, 18, 11), MaxWidth = Math.Max(200, Math.Min(640, ActualWidth - 40)), Child = new TextBlock { Text = L("Win: Drag along the top edge to add a part"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 14, Foreground = Look.Ink } };
            Look.Glass(hint, 0xFA);
            hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(hint, (ActualWidth - hint.DesiredSize.Width) / 2); Canvas.SetTop(hint, Bar + 16);
            stage.Children.Add(hint);
        }
    }

    /// Small questions with numbers: how many the line keeps, and for how long.
    class NumberWindow : Window
    {
        readonly List<(TextBox box, int unit)> parts = new List<(TextBox, int)>();
        readonly int least, most;

        /// Null when cancelled.
        public static int? Count(int now) => Ask(L("Keep on line"), L("How many photos the line keeps, from 1 to 100."), now, 1, Settings.MaxKeep, ("", 1));
        /// In minutes.
        public static int? Time(int now) => Ask(L("For how long"), L("How long a photo stays on the line, up to 30 days."), now, 1, Settings.MaxMinutes, (L("days"), 24 * 60), (L("hours"), 60), (L("minutes"), 1));

        static int? Ask(string title, string text, int now, int least, int most, params (string name, int unit)[] units)
        {
            var w = new NumberWindow(title, text, now, least, most, units);
            Look.Centre(w);
            return w.ShowDialog() == true ? w.Value : (int?)null;
        }

        internal NumberWindow(string title, string text, int now, int least, int most, (string name, int unit)[] units)
        {
            this.least = least; this.most = most;
            Look.Dress(this, title);
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; Width = 440; Height = 210;
            var all = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            all.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
            all.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14), Opacity = 0.8 });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
            foreach (var (name, unit) in units)
            {
                var box = new TextBox { Width = 56, Height = 30, FontSize = 14, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Background = Look.Raised, Foreground = Look.Ink, CaretBrush = Look.Ink, BorderBrush = Look.Faint, Padding = new Thickness(4, 0, 4, 0) };
                System.Windows.Automation.AutomationProperties.SetName(box, name.Length > 0 ? name : title);
                box.PreviewTextInput += (s, e) => e.Handled = !e.Text.All(char.IsDigit);
                box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Up || e.Key == Key.Down) { Set(Value + (e.Key == Key.Up ? unit : -unit)); box.SelectAll(); e.Handled = true; } };
                box.PreviewMouseWheel += (s, e) => { Set(Value + (e.Delta > 0 ? unit : -unit)); e.Handled = true; };
                box.GotKeyboardFocus += (s, e) => box.SelectAll();
                parts.Add((box, unit));
                row.Children.Add(box);
                row.Children.Add(new TextBlock { Text = name, Margin = new Thickness(6, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
            }
            all.Children.Add(row);
            var end = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Look.Button(L("Cancel"), () => DialogResult = false); cancel.IsCancel = true;
            end.Children.Add(cancel); end.Children.Add(Look.Button(L("OK"), () => DialogResult = true, main: true));
            all.Children.Add(end);
            Content = all;
            all.Measure(new Size(424, double.PositiveInfinity)); Height = all.DesiredSize.Height + 42;
            Set(now);
            Loaded += (s, e) => { Activate(); parts[0].box.Focus(); };
        }

        /// What is typed, kept in range: 90 minutes is an hour and a half.
        internal int Value
        {
            get
            {
                long n = 0;
                foreach (var (box, unit) in parts) n += (int.TryParse(box.Text, out var v) ? Math.Min(v, 99999) : 0) * (long)unit;
                return (int)Math.Max(least, Math.Min(most, n));
            }
        }

        internal void Set(int n)
        {
            n = Math.Max(least, Math.Min(most, n));
            foreach (var (box, unit) in parts) { box.Text = (n / unit).ToString(CultureInfo.InvariantCulture); n %= unit; }
        }
    }
}
