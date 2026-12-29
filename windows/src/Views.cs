// A closer look, as on the Mac: a larger copy of the card under the pointer (Zoom on hover), a photo or note held
// in front of you while you work (Hold), and a quick look at a file without opening it (Quick Look, the space bar).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static CliPeg.Strings;

namespace CliPeg
{
    /// Opens once the pointer has rested on a card, in the middle of the screen below the line; never takes a click's focus.
    static class Zoom
    {
        static Window window;
        static Item wanted, shown;
        static readonly DispatcherTimer wait = Timer(350, () => Show()), grace = Timer(150, () => Hide());

        static DispatcherTimer Timer(int ms, Action act)
        {
            var t = new DispatcherTimer(DispatcherPriority.Normal, Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher) { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); act(); };
            return t;
        }

        static double below;
        /// The pointer, or the keyboard's mark, is on this card; the line's lower edge is `under`, in its screen's units.
        public static void Over(Item item, double under)
        {
            if (!Settings.S.Zoom || item == null || item.IsSecret || item.Gone) return;
            grace.Stop(); below = under;
            if (shown == item) return;
            Hide();
            wanted = item;
            wait.Start();
        }

        public static void Leave() { wait.Stop(); wanted = null; if (shown != null) { grace.Stop(); grace.Start(); } }

        public static void Hide()
        {
            wait.Stop(); grace.Stop(); wanted = null; shown = null;
            window?.Close(); window = null;
        }
        public static Item Shown => shown;

        static void Show()
        {
            var item = wanted;
            if (item == null) return;
            var (area, k) = Look.Screen();
            double w = Math.Min(560, area.Width - 32), h = Math.Min(420, area.Height - below - 48);
            if (w < 120 || h < 120) return;
            if (!item.HasPath) { Put(item, Sheet(item, w), area); return; }
            var path = item.Path;
            Task.Run(() => Shell.Large(path, (int)(Math.Max(w, h) * k))).ContinueWith(t =>
            {
                if (wanted != item || t.Result == null) return;
                var b = t.Result;
                double s = Math.Min(Math.Min((w - 8) / (b.PixelWidth / k), (h - 8) / (b.PixelHeight / k)), Math.Max(1, k));
                var img = new Image { Source = b, Width = Math.Round(b.PixelWidth / k * s), Height = Math.Round(b.PixelHeight / k * s), Stretch = Stretch.Fill };
                img.Clip = new RectangleGeometry(new Rect(0, 0, img.Width, img.Height), 12, 12);
                Put(item, img, area);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static FrameworkElement Sheet(Item item, double w)
        {
            var t = item.Text ?? "";
            return new TextBlock { Text = t.Length > 4000 ? t.Substring(0, 4000) : t, TextWrapping = TextWrapping.Wrap, FontSize = 15, Width = w - 40, MaxHeight = 380, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Look.Ink, Margin = new Thickness(16) };
        }

        static void Put(Item item, FrameworkElement what, Rect area)
        {
            var frame = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(4), Child = what, Margin = new Thickness(40), Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 10, Direction = 270, Opacity = 0.28 } };
            Look.Glass(frame);
            var w = new Window { Content = frame, IsHitTestVisible = false, Focusable = false, Title = "" };
            Look.Float(w);
            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w.Width = Math.Ceiling(frame.DesiredSize.Width); w.Height = Math.Ceiling(frame.DesiredSize.Height);
            // In the middle, and lower only where it would cover the line.
            double top = Math.Max(area.Height / 2 - w.Height / 2, below + 8 - 40);
            Look.Centre(w, 0, top + w.Height / 2 - area.Height / 2);
            var grow = new ScaleTransform(0.94, 0.94);
            frame.RenderTransform = grow; frame.RenderTransformOrigin = new Point(0.5, 0);
            window?.Close();
            window = w; shown = item; wanted = null;
            w.Show();
            var d = TimeSpan.FromMilliseconds(170); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            frame.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d));
        }
    }

    /// The photo itself taken off the line, over every window: drag it anywhere, stretch it from an edge or a corner,
    /// scroll to zoom. Escape, or Hang back, sends it home.
    class HeldWindow : Window
    {
        static readonly Dictionary<Item, HeldWindow> open = new Dictionary<Item, HeldWindow>();
        public static bool Any => open.Count > 0;
        public static bool CanHold(Item i) => !i.IsSecret && !i.Gone && !i.IsVideo && (!i.HasPath || Optimiser.IsPicture(i.Path));

        readonly Item item;
        readonly Size natural;
        readonly TextBox note;
        readonly Border back;
        const int Edge = 7;
        double font = 15;

        public static bool Hold(Item i)
        {
            if (open.ContainsKey(i)) return true;
            BitmapSource b = null;
            if (i.HasPath)
            {
                var (area, k) = Look.Screen();
                b = Shell.Large(i.Path, (int)(Math.Max(area.Width, area.Height) * k));
                if (b == null) return false;
            }
            var w = new HeldWindow(i, b);
            open[i] = w;
            i.Held = true;
            int n = (open.Count - 1) % 8;
            Look.Centre(w, n * 24, n * 24);
            w.Show();
            Line.Touch();
            return true;
        }

        public static void Close(Item i) { if (open.TryGetValue(i, out var w)) { open.Remove(i); i.Held = false; w.Close(); } }
        public static void HangBack(Item i) { Close(i); Line.Touch(); }
        public static void HangEverythingBack() { foreach (var i in open.Keys.ToList()) Close(i); Line.Touch(); }
        public static HeldWindow Of(Item i) => open.TryGetValue(i, out var w) ? w : null;

        HeldWindow(Item i, BitmapSource picture)
        {
            item = i;
            Look.Float(this);
            Title = i.HasPath ? i.Name : AppName;
            var (area, k) = Look.Screen();
            var stage = new Grid();
            var frame = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Child = stage };
            Look.Glass(frame);
            if (picture != null)
            {
                natural = new Size(picture.PixelWidth / k + 12, picture.PixelHeight / k + 12);
                stage.Children.Add(new Image { Source = picture, Stretch = Stretch.Uniform });
                double fit = Math.Min(1, Math.Min(area.Width * 0.7 / natural.Width, area.Height * 0.7 / natural.Height));
                Width = Math.Max(60, natural.Width * fit); Height = Math.Max(60, natural.Height * fit);
            }
            else
            {
                natural = new Size(360, 240);
                note = new TextBox
                {
                    Text = i.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontSize = font, BorderThickness = new Thickness(0), Padding = new Thickness(12, 26, 12, 10),
                    Background = Look.Raised, Foreground = Look.Ink, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
                stage.Children.Add(note);
                Width = natural.Width; Height = natural.Height;
            }
            back = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4), Opacity = 0, Cursor = Cursors.Hand,
                ToolTip = L("Hang back"), Child = new TextBlock { Text = "\uE74A", FontFamily = Look.Icons, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Look.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            System.Windows.Automation.AutomationProperties.SetName(back, L("Hang back"));
            Look.Glass(back);
            back.MouseLeftButtonDown += (s, e) => { e.Handled = true; HangBack(item); };
            stage.Children.Add(back);
            Content = frame;
            MouseEnter += (s, e) => back.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            MouseLeave += (s, e) => back.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
            MouseLeftButtonDown += (s, e) => { Activate(); if (e.ClickCount == 1) try { DragMove(); } catch (InvalidOperationException) { } };
            PreviewMouseWheel += (s, e) => { if (note != null && Keyboard.Modifiers != ModifierKeys.Control) return; ZoomBy(Math.Pow(1.1, e.Delta / 120.0), e.GetPosition(this)); e.Handled = true; };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { HangBack(item); e.Handled = true; }
                else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && !(note?.SelectionLength > 0)) { CopyIt(); e.Handled = true; }
            };
            PreviewMouseRightButtonUp += (s, e) => { e.Handled = true; ShowMenu(); };
            ContextMenuOpening += (s, e) => e.Handled = true;
            SourceInitialized += (s, e) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Hook);
            Closed += (s, e) => { if (open.TryGetValue(item, out var me) && me == this) { open.Remove(item); item.Held = false; Line.Touch(); } };
        }

        void CopyIt()
        {
            if (!(item.HasPath ? CliPeg.Clip.CopyFile(item.Path) : CliPeg.Clip.CopyText(item.Text))) App.Say(L("Could not copy it") + "\n" + L("The clipboard still has what was copied before."));
        }

        void ShowMenu()
        {
            var m = new List<MenuItem>
            {
                Menu.Item(L("Hang back"), () => HangBack(item)), Menu.Line(),
                Menu.Item(L("Copy"), CopyIt),
                Menu.Item(L("Quick Look"), () => QuickLook.Show(new List<Item> { item }, item)),
            };
            if (item.HasPath) m.Add(Menu.Item(L("Markup"), () => Markup.Edit(item)));
            m.Add(Menu.Item(L("Actual Size"), ActualSize));
            Menu.ShowAtPointer(new WindowInteropHelper(this).Handle, m);
        }

        /// Its picture was edited.
        public void Reload()
        {
            if (((Content as Border)?.Child as Grid)?.Children.OfType<Image>().FirstOrDefault() is Image img && Shell.Large(item.Path, 3000) is BitmapSource b) img.Source = b;
        }

        void ActualSize() { if (note != null) note.FontSize = font = 15; double cx = Left + Width / 2, cy = Top + Height / 2; Width = natural.Width; Height = natural.Height; Left = cx - Width / 2; Top = cy - Height / 2; }

        void ZoomBy(double f, Point at)
        {
            double w = Width * f, h = Height * f;
            if (note == null) { double s = w / natural.Width; if (s < 0.1 || s > 4) return; }
            else { double z = font * f; if (z < 9 || z > 72) return; note.FontSize = font = z; }
            if (w < 60 || h < 60) return;
            Left += at.X - at.X * f; Top += at.Y - at.Y * f;
            Width = w; Height = h;
        }

        /// Stretched from any edge or corner; a photo keeps its shape, a note takes any.
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            const int NCHITTEST = 0x84, SIZING = 0x214;
            if (msg == NCHITTEST)
            {
                int x = (short)((long)lp & 0xFFFF), y = (short)(((long)lp >> 16) & 0xFFFF);
                Native.WindowRect(h, out var r);
                int e = (int)(Edge * Native.GetDpiForWindow(h) / 96.0);
                bool l = x < r.Left + e, rt = x >= r.Right - e, t = y < r.Top + e, b = y >= r.Bottom - e;
                int hit = t ? (l ? 13 : rt ? 14 : 12) : b ? (l ? 16 : rt ? 17 : 15) : l ? 10 : rt ? 11 : 0;
                if (hit != 0) { handled = true; return new IntPtr(hit); }
            }
            else if (msg == SIZING)
            {
                var r = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.RECT>(lp);
                int least = (int)(60 * Native.GetDpiForWindow(h) / 96.0);
                int side = (int)wp; // 1 left 2 right 3 top 4 top left 5 top right 6 bottom 7 bottom left 8 bottom right
                int w = Math.Max(least, r.Right - r.Left), t = Math.Max(least, r.Bottom - r.Top);
                if (note == null)
                {
                    double shape = natural.Width / natural.Height;
                    if (side == 3 || side == 6) w = (int)Math.Round(t * shape); else t = (int)Math.Round(w / shape);
                }
                if (side == 1 || side == 4 || side == 7) r.Left = r.Right - w; else r.Right = r.Left + w;
                if (side == 3 || side == 4 || side == 5) r.Top = r.Bottom - t; else r.Bottom = r.Top + t;
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, lp, false);
                handled = true; return new IntPtr(1);
            }
            return IntPtr.Zero;
        }
    }

    /// One window for whatever hangs: a picture, a recording that plays, a PDF's first page, a note. The arrows go
    /// through the rest of the line; the space bar or Escape closes it.
    class QuickLook : Window
    {
        static QuickLook current;
        readonly List<Item> items;
        int at;
        readonly Grid stage = new Grid();
        MediaElement player;
        Action shut;

        public static bool IsOpen => current != null;
        internal static QuickLook Now => current;
        public static void Shut() => current?.Close();

        public static void Show(List<Item> items, Item first, Action shut = null)
        {
            items = items.Where(i => !i.IsSecret && !i.Gone).ToList();
            if (items.Count == 0) return;
            current?.Close();
            current = new QuickLook(items, Math.Max(0, items.IndexOf(first))) { shut = shut };
            Look.Centre(current);
            current.Show(); current.Activate();
        }

        QuickLook(List<Item> items, int at)
        {
            this.items = items; this.at = at;
            Look.Dress(this, "");
            Topmost = true; ShowInTaskbar = false;
            var (area, _) = Look.Screen();
            Width = area.Width * 0.62; Height = area.Height * 0.72; MinWidth = 320; MinHeight = 240;
            Content = stage;
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Space || e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Left || e.Key == Key.Right)
                {
                    e.Handled = true;
                    this.at = LineWindow.Round(this.at + (e.Key == Key.Left ? -1 : 1), items.Count);
                    Fill();
                }
            };
            Closed += (s, e) => { player?.Close(); if (current == this) current = null; shut?.Invoke(); };
            Fill();
        }

        void Fill()
        {
            var i = items[at];
            player?.Close(); player = null;
            stage.Children.Clear();
            Title = i.HasPath ? i.Name : AppName;
            if (!i.HasPath)
            {
                stage.Children.Add(new TextBox { Text = i.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontSize = 16, BorderThickness = new Thickness(0), Padding = new Thickness(24, 20, 24, 20), Background = Look.Raised, Foreground = Look.Ink, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
                return;
            }
            if (i.IsVideo)
            {
                player = new MediaElement { Source = new Uri(i.Path), LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.Uniform, Margin = new Thickness(12) };
                var mine = player;
                mine.MediaEnded += (s, e) => { mine.Position = TimeSpan.Zero; mine.Play(); };
                // No player on this Windows (an N edition): its first picture instead.
                mine.MediaFailed += (s, e) => { Log.Write("play", e.ErrorException?.Message ?? "failed"); if (player == mine) { stage.Children.Clear(); Still(i); } };
                stage.Children.Add(mine);
                mine.Play();
                return;
            }
            Still(i);
        }

        void Still(Item i)
        {
            var path = i.Path;
            var img = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12) };
            stage.Children.Add(img);
            Task.Run(() => Shell.Large(path, 3000)).ContinueWith(t =>
            {
                if (t.Result != null) { img.Source = t.Result; return; }
                stage.Children.Remove(img);
                var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                s.Children.Add(new Image { Source = LineWindow.FileIcon(path), Width = 96, Height = 96 });
                s.Children.Add(new TextBlock { Text = i.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(24, 16, 24, 4), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
                long n = 0; try { n = new FileInfo(path).Length; } catch { }
                if (n > 0) s.Children.Add(new TextBlock { Text = Bytes(n), Opacity = 0.7, TextAlignment = TextAlignment.Center });
                stage.Children.Add(s);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
