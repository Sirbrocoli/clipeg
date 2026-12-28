// Every notice of CliPeg in one place, as on the Mac: bottom right of the screen, above the notification area.
// Always 340 wide on a plain plate that reads the same on any wallpaper; the title on one line, each sentence
// of the rest on lines of its own, never broken inside a Korean word or between a number and its unit, and two
// lines of a sentence of even length. Six seconds or longer for more words, while the pointer is on it; a click
// closes it. A new notice takes the place of the one before.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CliPeg
{
    enum NoticeKind { Failed, Done, Info }

    class NoticeWindow : Window
    {
        public const double BoxWidth = 340, PadX = 14, PadY = 12, IconSide = 28, Gap = 12, LineGap = 4;
        static double TextWidth => BoxWidth - PadX * 2 - IconSide - Gap;
        // Room around the plate for its shadow.
        const double Shade = 16;

        static NoticeWindow current;
        readonly DispatcherTimer timer;
        readonly NoticeKind kind;
        readonly TranslateTransform shift = new TranslateTransform();

        /// From any thread.
        public static void Show(NoticeKind kind, string title, string rest)
        {
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke((Action)(() =>
            {
                try
                {
                    current?.Close();
                    current = new NoticeWindow(kind, title ?? "", rest ?? "");
                    current.Present();
                }
                catch (Exception e) { Log.Write("notice", e); }
            }));
        }

        /// Only for the self-test: what is shown now.
        public static string ShownTitle => current?.Title;

        NoticeWindow(NoticeKind kind, string title, string rest)
        {
            this.kind = kind;
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            SizeToContent = SizeToContent.Height;
            Width = BoxWidth + Shade * 2;

            bool dark = Menu.Dark;
            var first = dark ? Color.FromRgb(0xF5, 0xF5, 0xF5) : Color.FromRgb(0x14, 0x14, 0x14);
            var second = dark ? Color.FromRgb(0xCC, 0xCC, 0xCC) : Color.FromRgb(0x47, 0x47, 0x47);

            var words = new StackPanel { Margin = new Thickness(IconSide + Gap, 0, 0, 0) };
            words.Children.Add(Block(title, 15, FontWeights.SemiBold, first, 0));
            double gap = LineGap;
            foreach (var s in Sentences(rest))
            {
                // A blank line between two notes told at once: a wider gap.
                if (s.Length == 0) { gap = LineGap * 3; continue; }
                words.Children.Add(Block(s, 13, FontWeights.Normal, second, gap));
                gap = LineGap;
            }

            string glyph = kind == NoticeKind.Failed ? "!" : kind == NoticeKind.Done ? "\u2713" : "i";
            var color = kind == NoticeKind.Failed ? Color.FromRgb(0xF0, 0x8A, 0x00)
                : kind == NoticeKind.Done ? Color.FromRgb(0x2E, 0xA8, 0x4A) : Color.FromRgb(0x1E, 0x7C, 0xF2);
            var icon = new Grid { Width = IconSide, Height = IconSide, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            icon.Children.Add(new Ellipse { Fill = new SolidColorBrush(color) });
            icon.Children.Add(new TextBlock
            {
                Text = glyph, Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });

            var inside = new Grid();
            inside.Children.Add(icon);
            inside.Children.Add(words);
            var plate = new Border
            {
                Width = BoxWidth, MinHeight = IconSide + PadY * 2,
                Margin = new Thickness(Shade),
                Padding = new Thickness(PadX, PadY, PadX, PadY),
                CornerRadius = new CornerRadius(12),
                // Plain, not see-through: the same contrast on a dark or a bright wallpaper.
                Background = new SolidColorBrush(dark ? Color.FromRgb(0x2B, 0x2B, 0x2B) : Color.FromRgb(0xFC, 0xFC, 0xFC)),
                BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x24, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.35 },
                Child = inside,
                RenderTransform = shift,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            Content = plate;
            System.Windows.Automation.AutomationProperties.SetName(this, rest.Length == 0 ? title : title + ". " + rest);

            int count = (title + rest).Length;
            double seconds = Math.Min(12, 6 + Math.Max(0, count - 60) * 0.05);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (s, e) => FadeOut();
            plate.MouseEnter += (s, e) => timer.Stop();
            plate.MouseLeave += (s, e) => { timer.Interval = TimeSpan.FromSeconds(2); timer.Start(); };
            plate.MouseLeftButtonUp += (s, e) => FadeOut();
        }

        /// Bottom right of the work area, so above a taskbar at the bottom and beside one at the right.
        void Present()
        {
            Opacity = 0;
            Left = -10000; Top = -10000;
            Show();
            UpdateLayout();
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 12 + Shade;
            Top = area.Bottom - ActualHeight - 12 + Shade;
            bool still = !SystemParameters.ClientAreaAnimation;
            if (kind == NoticeKind.Failed) System.Media.SystemSounds.Exclamation.Play();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var appear = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease };
            if (!still)
            {
                // Rises a little from the notification area.
                var rise = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(250)) { EasingFunction = ease };
                if (kind == NoticeKind.Failed) rise.Completed += (s, e) => Shake();
                shift.BeginAnimation(TranslateTransform.YProperty, rise);
            }
            BeginAnimation(OpacityProperty, appear);
            timer.Start();
        }

        /// Once to the left and right: something did not happen.
        void Shake()
        {
            var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(240) };
            double[] steps = { -6, 5, -3, 0 };
            for (int i = 0; i < steps.Length; i++)
                shake.KeyFrames.Add(new LinearDoubleKeyFrame(steps[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * (i + 1)))));
            shift.BeginAnimation(TranslateTransform.XProperty, shake);
        }

        void FadeOut()
        {
            timer.Stop();
            var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (s, e) => Close();
            BeginAnimation(OpacityProperty, fade);
        }

        protected override void OnClosed(EventArgs e)
        {
            timer.Stop();
            if (current == this) current = null;
            base.OnClosed(e);
        }

        /// One sentence, at the narrowest width that keeps its number of lines: lines of even length.
        static TextBlock Block(string text, double size, FontWeight weight, Color color, double gapBefore)
        {
            var t = new TextBlock
            {
                Text = Glue(text), FontSize = size, FontWeight = weight, Foreground = new SolidColorBrush(color),
                TextWrapping = TextWrapping.Wrap, LineHeight = size * 1.35, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, gapBefore, 0, 0),
            };
            t.Width = Balanced(t, TextWidth);
            return t;
        }

        static double HeightAt(TextBlock t, double w)
        {
            t.Measure(new Size(w, double.PositiveInfinity));
            return Math.Round(t.DesiredSize.Height);
        }

        public static double Balanced(TextBlock t, double w)
        {
            double one = t.LineHeight;
            double h = HeightAt(t, w);
            if (h <= one + 1) return w;
            double lo = w / Math.Max(1, Math.Round(h / one)), hi = w;
            while (hi - lo > 1)
            {
                double mid = (lo + hi) / 2;
                if (HeightAt(t, mid) > h) lo = mid; else hi = mid;
            }
            return Math.Ceiling(hi);
        }

        /// A number keeps its unit ("7 days", "10만 자"), and a Korean word stays whole: WPF would break
        /// Hangul between any two letters, so a word joiner (U+2060) holds the letters of a word together.
        public static string Glue(string s)
        {
            s = Regex.Replace(s, @"(\d[만억천]?) ", "$1\u00A0");
            var b = new StringBuilder(s.Length * 2);
            for (int i = 0; i < s.Length; i++)
            {
                b.Append(s[i]);
                if (i + 1 < s.Length && IsHangul(s[i]) && !char.IsWhiteSpace(s[i + 1]) && s[i + 1] != '\u00A0'
                    && !IsOpening(s[i + 1]))
                    b.Append('\u2060');
                else if (i + 1 < s.Length && IsHangul(s[i + 1]) && !char.IsWhiteSpace(s[i]) && s[i] != '\u00A0'
                    && !IsClosing(s[i]) && !IsHangul(s[i]))
                    b.Append('\u2060');
            }
            return b.ToString();
        }

        static bool IsHangul(char c) => (c >= '\uAC00' && c <= '\uD7A3') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F');
        static bool IsOpening(char c) => "(「『[{\u201C\u2018".IndexOf(c) >= 0;
        static bool IsClosing(char c) => ")」』]}\u201D\u2019,.".IndexOf(c) >= 0;

        /// Each sentence on a line of its own; a blank line between two notes stays as an empty string.
        public static List<string> Sentences(string rest)
        {
            var out_ = new List<string>();
            foreach (var raw in (rest ?? "").Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) { if (out_.Count > 0) out_.Add(""); continue; }
                var marked = Regex.Replace(line, @"([.!?;।])\s+", "$1\u0001");
                marked = Regex.Replace(marked, @"([。！？])", "$1\u0001");
                out_.AddRange(marked.Split('\u0001').Select(x => x.Trim()).Where(x => x.Length > 0));
            }
            while (out_.Count > 0 && out_[out_.Count - 1].Length == 0) out_.RemoveAt(out_.Count - 1);
            return out_;
        }
    }
}
