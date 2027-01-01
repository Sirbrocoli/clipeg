// The clothesline, as on the Mac: a clear strip along the top of the screen with a rope across it and what you
// took and copied pegged on it, newest on the right, pinned ones at the left. Click copies, drag puts it in
// another app or a folder or moves it along the line, right-click for more. Clicks between the cards go through.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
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
using System.Windows.Shapes;
using System.Windows.Threading;
using static CliPeg.Strings;
using IOPath = System.IO.Path;

namespace CliPeg
{
    class LineWindow : Window
    {
        readonly Canvas rope = new Canvas();
        readonly ScrollViewer scroll = new ScrollViewer();
        readonly TextBox search = new TextBox();
        readonly TextBlock placeholder = new TextBlock();
        readonly TextBlock count = new TextBlock();
        readonly TextBlock empty = new TextBlock();
        readonly Border sheet = new Border();
        readonly Dictionary<string, BitmapSource> thumbs = new Dictionary<string, BitmapSource>();
        /// The pictures the line shows now: the rest (cards taken down, another card size) are let go.
        readonly HashSet<string> wanted = new HashSet<string>();
        readonly DispatcherTimer restTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly HashSet<string> selected = new HashSet<string>();
        HashSet<string> shown = new HashSet<string>();
        IntPtr hwnd;
        bool dark, holding, peeking, sliding, rising;
        // A card dragged along the line takes a new place on it: the card, where each place is, and an end held.
        Item dragged;
        List<double> slots = new List<double>();
        readonly Dictionary<string, double> lefts = new Dictionary<string, double>();
        DateTime edgeSince; int edgeDir;
        const string PegFormat = "CliPeg.Peg";
        DateTime hiddenAt;
        readonly DispatcherTimer peekTimer;

        static readonly FontFamily Text = new FontFamily("Segoe UI Variable Text, Segoe UI");
        static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        const double Edge = 12, Header = 40, Gap = 22, Left0 = 28;

        // The Mac's Layout: how big the photos hang (small, medium, large), the clip, the rope and the frame.
        double Scale => Settings.S.Size == 0 ? 0.8 : Settings.S.Size == 2 ? 1.35 : 1;
        double CardW => Math.Round(150 * Scale);
        double PhotoMaxH => Math.Round(104 * Scale);
        double Spacing => CardW + 24;
        double CardH => PhotoMaxH;                       // kept for the thumbnail size
        double SheetH => PhotoMaxH + 106 + 22;           // the Mac's panel, and the line of what each is
        const double RopeTop = 10, PinAbove = 9.5, FrameRadius = 16, FrameInset = 4;
        readonly Controller app;
        readonly Border pill = new Border();
        readonly List<(RotateTransform turn, double tilt)> swings = new List<(RotateTransform, double)>();
        DispatcherTimer breeze;
        DateTime openedAt;
        // What is on the line now, in order, and each card with its cross, so a card taken down can fall.
        List<Item> laid = new List<Item>();
        readonly Dictionary<string, (FrameworkElement frame, UIElement cross)> cards = new Dictionary<string, (FrameworkElement, UIElement)>();
        /// The badge of each card being compressed, for its percentage.
        readonly Dictionary<string, TextBlock> progressLabels = new Dictionary<string, TextBlock>();
        // Fallen cards keep their places while the pointer stays on the line, as on the Mac, so the next
        // cross is still under it; the places close 0.6 s after the last fall once the pointer leaves.
        readonly List<(int at, Item item)> holes = new List<(int, Item)>();
        DateTime lastFall = DateTime.MinValue;
        readonly DispatcherTimer gapTimer;

        public LineWindow(Controller app)
        {
            this.app = app;
            Title = AppName;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            FontFamily = Text;
            FontSize = 13;
            // Clear all round, as on the Mac: only the rope, the clips and what hangs show, and clicks
            // anywhere else go to what is underneath.
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;

            // Header: how many, and search.
            count.VerticalAlignment = VerticalAlignment.Center;
            count.Margin = new Thickness(Left0 - 6, 0, 0, 0);
            count.FontSize = 12;
            search.Width = 240; search.Height = 28; search.Padding = new Thickness(26, 4, 8, 4);
            search.VerticalContentAlignment = VerticalAlignment.Center;
            search.BorderThickness = new Thickness(1);
            search.TextChanged += (s, e) => { holes.Clear(); placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Relayout(); };
            search.GotKeyboardFocus += (s, e) => { foreach (var i in Line.Items) Ocr.Read(i, Dispatcher); };
            search.Template = SearchTemplate();
            placeholder.Text = L("Search the line");
            placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(27, 0, 0, 0);
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            var glass = new TextBlock { Text = "\uE721", FontFamily = Icons, FontSize = 12, IsHitTestVisible = false, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var searchBox = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            searchBox.Children.Add(search); searchBox.Children.Add(placeholder); searchBox.Children.Add(glass);
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            count.Margin = new Thickness(4, 0, 10, 0);
            searchBox.HorizontalAlignment = HorizontalAlignment.Left; searchBox.Margin = new Thickness(0);
            head.Children.Add(count); head.Children.Add(searchBox);
            // How many and the search box, small at the top right, only while the pointer is on the line or
            // a search is under way.
            pill.Child = head;
            pill.CornerRadius = new CornerRadius(16);
            pill.Padding = new Thickness(10, 4, 4, 4);
            pill.HorizontalAlignment = HorizontalAlignment.Right;
            pill.VerticalAlignment = VerticalAlignment.Bottom;
            pill.Margin = new Thickness(0, 0, 18, 4);
            pill.Opacity = 0;
            search.GotKeyboardFocus += (s, e) => Pill();
            search.LostKeyboardFocus += (s, e) => Pill();
            MouseEnter += (s, e) => Pill();
            MouseLeave += (s, e) => Pill();

            // The rope and what hangs on it.
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Content = rope;
            scroll.PreviewMouseWheel += (s, e) => { glide?.Invoke(); scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };
            empty.Text = L("Take a screenshot and it will hang here");
            empty.FontSize = 12;
            empty.FontWeight = FontWeights.Medium;
            var hint = new Border { Child = empty, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 34, 0, 0), IsHitTestVisible = false, Tag = "hint" };
            empty.Tag = hint;

            var stage = new Grid();
            stage.Children.Add(scroll); stage.Children.Add(hint); stage.Children.Add(pill);
            sheet.Child = stage;
            sheet.Background = Brushes.Transparent;
            sheet.BorderThickness = new Thickness(0);
            Content = sheet;

            breeze = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(10) };
            breeze.Tick += (s, e) => Breeze();

            SourceInitialized += (s, e) => Prepare();
            // An empty search box gives up the keyboard when the line does, or Windows hands it back on the
            // next click and the box stays showing for as long as the line is in front.
            Deactivated += (s, e) => { if (search.Text.Length == 0) FocusManager.SetFocusedElement(this, this); };
            Deactivated += (s, e) => { ShowNumbers(false); if (!holding && !peeking && IsVisible && !Settings.S.KeepDown && !QuickLook.IsOpen) { hiddenAt = DateTime.Now; HideLine(); } };
            OutsideClick.Pressed += Outside;
            // A click on a line that came down by itself (the search box above all) keeps it down:
            // it goes up with Esc or a click elsewhere, not when the pointer leaves.
            Activated += (s, e) => { if (peeking) { peeking = false; peekTimer.Stop(); } };
            PreviewKeyDown += Keys;
            PreviewKeyUp += (s, e) => { if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) ShowNumbers(false); };
            MouseEnter += (s, e) => { if (peeking) peekTimer.Stop(); };
            MouseLeave += (s, e) => { if (peeking) { peekTimer.Interval = TimeSpan.FromSeconds(1); peekTimer.Start(); } };
            restTimer.Tick += (s, e) => { restTimer.Stop(); if (!IsVisible) Native.GiveBackMemory(); };
            peekTimer = new DispatcherTimer(TimeSpan.FromSeconds(2.5), DispatcherPriority.Normal, (s, e) => { peekTimer.Stop(); if (peeking && !Settings.S.KeepDown && !IsMouseOver && !search.IsKeyboardFocusWithin && search.Text.Length == 0) HideLine(); }, Dispatcher);
            peekTimer.Stop();
            Line.Changed += () => { if (IsVisible) Relayout(); };
            // A recording's percentage: the one label, not the whole line again.
            Line.Progressed += item =>
            {
                if (!IsVisible) return;
                // A card taken down or hidden by the search has no label: it shows the value when it comes back.
                if (progressLabels.TryGetValue(item.Id, out var label)) label.Text = (int)Math.Floor((item.Progress ?? 0) * 100) + "%";
            };
            Line.Falling += Fall;
            Line.Dropped += i => { selected.Remove(i.Id); if (Zoom.Shown == i) Zoom.Hide(); HeldWindow.Close(i); };
            gapTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (s, e) => { gapTimer.Stop(); CloseGaps(); }, Dispatcher);
            gapTimer.Stop();
            MouseLeave += (s, e) => { CloseGaps(); Zoom.Leave(); };
            AllowDrop = true;
            DragOver += (s, e) => Follow(e);
            DragEnter += (s, e) => Follow(e);
            Drop += (s, e) =>
            {
                // Files dragged in from File Explorer hang where they are, as copied ones do.
                if (dragged == null && e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] dropped)
                {
                    app.Capture?.HangFiles(dropped);
                    e.Effects = DragDropEffects.Link; e.Handled = true; return;
                }
                if (!Ours(e)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
                Follow(e);
                Line.EndReorder(true);
                e.Effects = DragDropEffects.Copy; e.Handled = true; // the drag allows only copying
            };
            // Leaving a card for the line behind it also counts as leaving: only off the window does it go back.
            DragLeave += (s, e) =>
            {
                var p = e.GetPosition(this);
                if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) Line.EndReorder(false);
            };
            Theme();
        }

        internal IntPtr Hwnd => hwnd;

        /// A tray click right after a click outside hid the line: that click meant «hide», not «show again».
        public bool JustHidden => (DateTime.Now - hiddenAt).TotalMilliseconds < 400;

        void Prepare()
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, (Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW);
            // Down from the last screenshot, the line stays out of the next one.
            if (Settings.S.HideFromCaptures) Native.LeaveOutOfCaptures(hwnd, true);
        }

        /// The setting was turned on or off in the menu.
        public void CapturesChanged() => Native.LeaveOutOfCaptures(hwnd, Settings.S.HideFromCaptures);

        // ---------- Look ----------
        /// Light or dark changed, by CliPeg's setting, the hour or Windows: the line is drawn again.
        public void Retheme()
        {
            if (dark == Menu.Dark) return;
            Theme();
            Relayout();
        }

        void Theme()
        {
            dark = Menu.Dark;
            var fg = dark ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1A, 0x1A, 0x1A);
            Foreground = new SolidColorBrush(fg);
            count.Foreground = empty.Foreground = placeholder.Foreground = new SolidColorBrush(Color.FromArgb(0xB0, fg.R, fg.G, fg.B));
            search.Foreground = Foreground;
            search.CaretBrush = Foreground;
            search.Background = new SolidColorBrush(dark ? Color.FromArgb(0x30, 255, 255, 255) : Color.FromArgb(0xB0, 255, 255, 255));
            search.BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(0x24, 255, 255, 255) : Color.FromArgb(0x1A, 0, 0, 0));
            Glass(pill);
            if (empty.Tag is Border hint) Glass(hint);
        }

        /// The Mac's glass: frosted, a light edge on top and a faint dark one round it. Windows cannot blur
        /// what is behind a clear window, so it is a little more solid.
        void Glass(Border b, double alpha = 0xD9)
        {
            b.Background = new SolidColorBrush(dark ? Color.FromArgb((byte)alpha, 0x2C, 0x2C, 0x2E) : Color.FromArgb((byte)alpha, 0xF6, 0xF6, 0xF7));
            b.BorderBrush = new LinearGradientBrush(Color.FromArgb(0x8C, 255, 255, 255), Color.FromArgb(dark ? (byte)0x18 : (byte)0x40, 0, 0, 0), 90);
            b.BorderThickness = new Thickness(0.75);
        }

        /// The keyboard back to the line, and the search box hides unless the pointer is on the line.
        void LeaveSearch() { FocusManager.SetFocusedElement(this, this); Keyboard.Focus(this); Pill(); }

        void Pill()
        {
            bool on = IsMouseOver || search.IsKeyboardFocusWithin || search.Text.Length > 0;
            pill.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 120 : 200)));
            pill.IsHitTestVisible = on;
        }

        static ControlTemplate SearchTemplate()
        {
            var t = new ControlTemplate(typeof(TextBox));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
            host.SetBinding(ScrollViewer.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            host.SetValue(ScrollViewer.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(host);
            t.VisualTree = border;
            return t;
        }

        // ---------- Showing and hiding ----------
        /// Put away by hand: kept down, it stays up until it is asked for again.
        public bool Tucked { get; private set; }

        /// Down, and not on its way up.
        public bool IsDown => IsVisible && !rising;

        /// Something was clicked while the line is down: anywhere but on CliPeg, it goes up, however it came
        /// down. Kept down, it stays. Markup and Trim are ordinary windows under the line, and count as elsewhere.
        void Outside(IntPtr window)
        {
            if (!IsDown || holding || QuickLook.IsOpen || (Settings.S.KeepDown && Line.Items.Count > 0)) return;
            if (Native.IsOurs(window) && !(HwndSource.FromHwnd(window)?.RootVisual is Window w && (w is Markup || w is Trim))) return;
            hiddenAt = DateTime.Now;
            if (sliding) comeBack = () => HideLine(); else HideLine(); // still coming down: up again once it is
        }

        public void Toggle() { if (IsVisible && !rising && !peeking) HideLine(byHand: true); else Open(); }

        public void Open()
        {
            if (rising) { comeBack = Open; return; }
            comeBack = null;
            peeking = false; peekTimer.Stop(); Tucked = false;
            ShowActivated = true;
            Descend();
            Activate();
            Native.SetForegroundWindow(hwnd);
            // WPF gives the keyboard back to the last focused box, the search: it starts only with Ctrl+F or a click.
            if (search.Text.Length == 0) { FocusManager.SetFocusedElement(this, this); Keyboard.Focus(this); Pill(); }
        }

        /// Down with the search box ready.
        public void OpenSearch() { if (rising) { comeBack = OpenSearch; return; } Open(); search.Focus(); search.SelectAll(); Pill(); }

        /// Kept down: it comes down without taking the keyboard, and stays.
        public void ShowKept()
        {
            if (IsVisible) return;
            Tucked = false; peeking = false; peekTimer.Stop();
            ShowActivated = false;
            Descend();
        }

        /// No longer kept down: it goes up by itself once the pointer is away.
        public void LetGo()
        {
            if (!IsVisible || IsActive) return;
            peeking = true; peekTimer.Interval = TimeSpan.FromSeconds(1); peekTimer.Start();
        }

        /// Something new hung: the line comes down without taking the keyboard, and goes up again by itself.
        public void Peek()
        {
            if (rising) { comeBack = comeBack ?? Peek; return; }
            if (IsVisible) { Relayout(); return; }
            if (Settings.S.KeepDown && !Tucked) { ShowKept(); return; }
            peeking = true;
            ShowActivated = false;
            Descend();
            peekTimer.Interval = TimeSpan.FromSeconds(2.5);
            peekTimer.Start();
        }

        /// Asked down while it was going up: it comes back once it is up.
        Action comeBack;

        /// How many a screen this wide shows. Called at the start too, before the line has come down anywhere.
        public void Fit(double width) => Line.FitCount = Math.Max(3, (int)((width - 200) / Spacing) + 1);

        void Descend()
        {
            Theme();
            bool wasVisible = IsVisible;
            if (!wasVisible) { Left = -32000; Top = -32000; Show(); if (hwnd == IntPtr.Zero) hwnd = new WindowInteropHelper(this).Handle; }
            var (screen, work, dpi) = Native.MonitorAtPointer();
            double k = dpi / 96.0;
            int w = work.Right - work.Left;
            int h = (int)(SheetH * k);
            int x = work.Left, y = work.Top;
            lineW = w / k;
            // As many as fit, the Mac's way: photos a step apart, with room at both ends.
            Fit(lineW);
            // Whatever goes wrong with what hangs, the window still comes down: left above the screen it would count
            // as shown, and nothing but the shortcut would ever bring it back.
            try { Relayout(); } catch (Exception e) { Log.Write("ui", e); }
            if (!wasVisible) openedAt = DateTime.Now;
            OutsideClick.Watch(true);
            breeze.Start();
            if (wasVisible) { Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE); return; }
            Slide(x, y - h, y, w, h, null);
        }
        double lineW = 1200;

        public void HideLine(bool byHand = false)
        {
            if (byHand) Tucked = true;
            if (!IsVisible || sliding) return;
            Zoom.Hide();
            peeking = false; peekTimer.Stop();
            Native.WindowRect(hwnd, out var r);
            breeze.Stop();
            EndPick();
            Slide(r.Left, r.Top, r.Top - (r.Bottom - r.Top) - 10, r.Right - r.Left, r.Bottom - r.Top, () => { Hide(); OutsideClick.Watch(false); search.Text = ""; FocusManager.SetFocusedElement(this, this); selected.Clear(); holes.Clear(); Rest(); });
        }

        /// Up and out of sight, the line lets go of its cards (they are made again when it comes down) and,
        /// a moment later, CliPeg gives Windows back the memory it no longer uses.
        void Rest()
        {
            LetGoOfThumbs(); // what the last layout showed stays, ready for the next time
            glide?.Invoke();
            rope.Children.Clear(); cards.Clear(); marks.Clear(); lefts.Clear(); swings.Clear(); laid = new List<Item>();
            restTimer.Stop(); restTimer.Start();
        }

        // The Mac's: a spring down (response 0.42, damping 0.82) that stops at the edge of the screen, 0.22 s up.
        void Slide(int x, int from, int to, int w, int h, Action after)
        {
            sliding = true; rising = after != null;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, from, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            int at = from;
            Motion.Run(Dispatcher, ms =>
            {
                double p = !Motion.On ? 1 : after == null ? (ms >= 480 ? 1 : Math.Min(1, Motion.Spring(ms / 1000, 0.42, 0.82))) : Math.Min(1, ms / 220 * (ms / 220));
                int y = (int)Math.Round(from + (to - from) * p);
                if (y != at) { at = y; Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
                return p >= 1;
            }, () => { sliding = false; rising = false; after?.Invoke(); var again = comeBack; comeBack = null; again?.Invoke(); });
        }

        // ---------- Keys ----------
        void Keys(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (Picking) PickCancel();
                else if (search.Text.Length > 0) { search.Text = ""; LeaveSearch(); }
                else if (search.IsKeyboardFocusWithin) LeaveSearch();
                else HideLine(byHand: true);
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); e.Handled = true; }
            else if (search.IsKeyboardFocused) return;
            else if ((e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) && !Picking) ShowNumbers(true);
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { Undo.PutBack(); e.Handled = true; }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { if (!e.IsRepeat) Closer(Marked() ?? Under()); e.Handled = true; }
            else if (e.Key == Key.Delete && selected.Count > 0) { Line.TakeDown(Selected()); selected.Clear(); e.Handled = true; }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && selected.Count > 0) { CopyOrSay(Selected().First(), Selected()); e.Handled = true; }
            else if (e.Key == Key.Left || e.Key == Key.Right) { int d = e.Key == Key.Left ? -1 : 1; if (Picking) PickMove(d); else MoveKey(d); e.Handled = true; }
            else if (e.Key == Key.Enter) { CopyAndHide(Marked() ?? Numbered(1)); e.Handled = true; }
            else if (e.Key >= Key.D1 && e.Key <= Key.D9 && Keyboard.Modifiers == ModifierKeys.Control) { CopyAndHide(Numbered(e.Key - Key.D1 + 1)); e.Handled = true; }
        }

        // ---------- Choosing with the keyboard ----------
        // ← and → move the mark (older to the left, newer to the right); Enter copies it, Ctrl+1 to 9 the
        // newest, second newest… As on the Mac, with the shortcut held: its key again or → to the right, the
        // key left of it (Q beside W) or ← to the left, rounding at the ends; let go to copy what was chosen.
        List<Item> Marks() => laid.Where(i => !holes.Any(g => g.item == i)).ToList();
        Item Marked() => selected.Count == 1 ? Marks().FirstOrDefault(i => selected.Contains(i.Id)) : null;
        Item Numbered(int n) { var l = Marks(); return n >= 1 && n <= l.Count ? l[l.Count - n] : null; }

        /// A place on a line of n, past either end round to the other.
        public static int Round(int at, int n) => (at % n + n) % n;

        void MoveKey(int d)
        {
            var l = Marks();
            if (l.Count == 0) return;
            var m = Marked();
            // Past either end, round to the other, as the app switcher does.
            int at = m == null ? l.Count - 1 : Round(l.IndexOf(m) + d, l.Count);
            selected.Clear(); selected.Add(l[at].Id);
            ShowSelected();
            Zoom.Over(l[at], SheetH);
            int idx = laid.IndexOf(l[at]);
            if (idx >= 0 && idx < slots.Count) Glide(slots[idx] - scroll.ActualWidth / 2);
        }

        /// Along the line to a place on it, not in one jump.
        Action glide;
        void Glide(double to)
        {
            glide?.Invoke();
            scroll.UpdateLayout();
            double from = scroll.HorizontalOffset;
            to = Math.Max(0, Math.Min(scroll.ScrollableWidth, to));
            if (Math.Abs(to - from) < 1) return;
            if (!Motion.On) { scroll.ScrollToHorizontalOffset(to); return; }
            glide = Motion.Run(Dispatcher, ms =>
            {
                double p = Math.Min(1, ms / 280);
                scroll.ScrollToHorizontalOffset(from + (to - from) * (1 - Math.Pow(1 - p, 3)));
                return p >= 1;
            });
        }

        /// The blue edge and tick of each card, shown on those selected. The cards themselves stay as they
        /// are: made again, they would stop swinging and lifting at every step.
        readonly Dictionary<string, UIElement> marks = new Dictionary<string, UIElement>();
        void ShowSelected()
        {
            foreach (var m in marks)
            {
                double to = selected.Contains(m.Key) ? 1 : 0;
                if (Motion.On) m.Value.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(110)));
                else { m.Value.BeginAnimation(OpacityProperty, null); m.Value.Opacity = to; }
            }
        }

        /// Over the card, as on the Mac: a 3-wide edge and a tick at the bottom left.
        UIElement SelectionMark(string id)
        {
            var over = new Grid { Margin = new Thickness(-FrameInset - 0.75), IsHitTestVisible = false, Opacity = selected.Contains(id) ? 1 : 0 };
            over.Children.Add(new Border { CornerRadius = new CornerRadius(FrameRadius), BorderBrush = Look.Accent, BorderThickness = new Thickness(3) });
            over.Children.Add(new Border
            {
                Width = 19, Height = 19, CornerRadius = new CornerRadius(9.5), Background = Look.Accent, Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Child = new TextBlock { Text = "\uE73E", FontFamily = Icons, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            return over;
        }

        /// For the self-test: a step with the arrows. True when the cards are the ones that hung before.
        internal bool Step(int d)
        {
            var had = cards.ToDictionary(c => c.Key, c => c.Value.frame);
            MoveKey(d);
            return had.Count > 0 && had.Count == cards.Count && had.All(c => cards[c.Key].frame == c.Value) && marks.Count == cards.Count;
        }

        void CopyAndHide(Item i)
        {
            if (i == null) return;
            if (!Copy(i, null))
            {
                if (!i.Gone) CouldNotCopy(i);
                return;
            }
            if (cards.TryGetValue(i.Id, out var c)) Flash(c.frame);
            var t = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (s, e) => { t.Stop(); HideLine(); };
            t.Start();
        }

        uint pickMods; bool pickChose; DispatcherTimer pickTimer;
        public bool Picking => pickTimer != null && pickTimer.IsEnabled;

        /// The shortcut (+1) or the key left of it (-1): opens or closes the line, and while it is held moves
        /// the mark that way, as the keys sit on the keyboard.
        public void Shortcut(int step = 1)
        {
            if (Picking && IsVisible && !peeking) { PickMove(step); return; }
            bool opening = !IsVisible || peeking;
            Toggle();
            if (opening) StartPick();
        }

        void StartPick()
        {
            pickMods = Settings.S.HotMods & (Native.MOD_ALT | Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_WIN);
            if (pickMods == 0 || (KeyHook.Held() & pickMods) != pickMods) return;
            pickChose = false;
            selected.Clear();
            MoveKey(-1); // the newest, marked
            if (pickTimer == null)
            {
                pickTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(30) };
                pickTimer.Tick += (s, e) => { if ((KeyHook.Held() & pickMods) != pickMods) PickRelease(); };
            }
            pickTimer.Start();
            KeyHook.Picking = true;
        }

        public void PickMove(int d) { if (!Picking) return; pickChose = true; MoveKey(d); }

        void EndPick() { pickTimer?.Stop(); KeyHook.Picking = false; }

        /// Let go: what was chosen is copied, as in the app switcher. Only looked, nothing is copied.
        void PickRelease()
        {
            bool chose = pickChose;
            EndPick();
            if (chose && IsVisible) CopyAndHide(Marked());
        }

        public void PickCancel() { EndPick(); HideLine(byHand: true); }

        /// The card under the pointer.
        Item Under() => laid.FirstOrDefault(i => cards.TryGetValue(i.Id, out var c) && c.frame.IsMouseOver);

        /// The space bar: a closer look, with the arrows through the rest.
        void Closer(Item i)
        {
            if (i == null || i.IsSecret || i.Gone) return;
            Zoom.Hide();
            QuickLook.Show(Marks(), i, () => { if (IsVisible && !sliding) Activate(); });
        }

        /// Ctrl held: which number copies each of the newest nine.
        readonly List<UIElement> numbers = new List<UIElement>();
        void ShowNumbers(bool on)
        {
            foreach (var n in numbers) rope.Children.Remove(n);
            numbers.Clear();
            if (!on || !IsVisible) return;
            for (int n = 1; n <= 9; n++)
            {
                var i = Numbered(n);
                if (i == null || !cards.TryGetValue(i.Id, out var c)) break;
                var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 3, 9, 4), IsHitTestVisible = false, Child = new TextBlock { Text = "Ctrl+" + n, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Foreground } };
                Glass(b, 0xF4);
                b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(b, slots[laid.IndexOf(i)] - b.DesiredSize.Width / 2);
                Canvas.SetTop(b, Canvas.GetTop(c.frame) + PhotoSize(i).Height + FrameInset * 2 - 12);
                Panel.SetZIndex(b, 5);
                rope.Children.Add(b); numbers.Add(b);
            }
        }

        List<Item> Selected() => Line.Items.Where(i => selected.Contains(i.Id)).ToList();

        // ---------- Laying out the rope ----------
        IEnumerable<Item> Visible()
        {
            var q = search.Text.Trim();
            if (q.Length == 0) return Line.Items;
            return Line.Items.Where(i => Has(i.Ocr, q) || Has(i.Text, q) || (i.IsImage && Has(IOPath.GetFileName(i.Path), q)));
        }
        static bool Has(string s, string q) => s != null && s.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;

        /// The photo's size inside its frame, as on the Mac: fitted in (card width − 14) × the photo height.
        Size PhotoSize(Item i)
        {
            double maxW = CardW - 14, maxH = PhotoMaxH;
            if (!i.HasPath) return new Size(maxW, Math.Round(maxH * 0.8));
            if (i.IsFile && !(i.Width > 0 && i.Height > 0)) return new Size(maxW, Math.Round(maxW * 0.72));
            double w = i.Width > 0 ? i.Width : 1.4, h = i.Height > 0 ? i.Height : 1;
            double k = Math.Min(maxW / w, maxH / h);
            return new Size(Math.Round(w * k), Math.Round(h * k));
        }

        /// Where each hangs, the Mac's way (Layout.x): a step apart and centred; on a line that holds more
        /// than fit, they keep their step and the line scrolls, the newest at the right.
        public void Relayout()
        {
            if (!IsVisible) return; // nothing to see: the cards are made when the line comes down
            // Laid out again on their way somewhere, cards go on from where they are.
            foreach (var c in cards) { double at = Canvas.GetLeft(c.Value.frame); if (!double.IsNaN(at)) lefts[c.Key] = at; }
            rope.Children.Clear(); numbers.Clear(); marks.Clear();
            swings.Clear();
            wanted.Clear();
            holes.RemoveAll(h => Line.Items.Contains(h.item)); // put back meanwhile
            var items = WithGaps(Visible().ToList(), holes);
            laid = items;
            cards.Clear();
            progressLabels.Clear();
            int total = Line.Items.Count;
            count.Text = search.Text.Trim().Length > 0 ? F("%d of %d", items.Count, total) : total == 0 ? L("The line is empty") : F("%d on the line", total);
            if (empty.Tag is Border hint) hint.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
            double view = lineW;
            int n = items.Count, gaps = Math.Max(n - 1, 0);
            bool scrolls = gaps > 0 && Math.Max(0, view - 200) / gaps < CardW;
            double step = gaps > 0 && !scrolls ? Math.Min(Spacing, Math.Max(0, view - 200) / gaps) : Spacing;
            double width = scrolls ? gaps * step + 200 : view;
            double first = width / 2 - gaps * step / 2;
            double height = SheetH;
            rope.Width = width; rope.Height = height;
            rope.Background = dragged != null ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : null;
            double sag = Math.Min(30, view * 0.018);
            Func<double, double> ropeY = px => { double f = Math.Max(0, Math.Min(1, px / width)); return RopeTop + 4 * sag * f * (1 - f); };
            DrawRope(width, sag);

            var fresh = new HashSet<string>();
            slots = Enumerable.Range(0, n).Select(i => first + i * step).ToList();
            for (int idx = 0; idx < n; idx++)
            {
                var item = items[idx];
                if (holes.Any(g => g.item == item)) continue;
                fresh.Add(item.Id);
                double cx = slots[idx], ry = ropeY(cx);
                var size = PhotoSize(item);
                double cw = size.Width + FrameInset * 2;
                FrameworkElement card;
                // One that cannot be drawn leaves its place empty, not the whole line.
                try { card = Card(item, size); } catch (Exception e) { Log.Write("card", item.Type + " " + e); continue; }
                if (dragged != null && item == dragged) card.Opacity = 0.45;
                if (item.Held) card.Opacity = 0.3;
                double left = cx - cw / 2, top = ry - PinAbove + 26 - 12;
                Canvas.SetLeft(card, left); Canvas.SetTop(card, top);
                rope.Children.Add(card);
                var cap = Caption(item);
                cap.Width = Math.Max(cw, 90);
                Canvas.SetLeft(cap, cx - cap.Width / 2); Canvas.SetTop(cap, top + size.Height + FrameInset * 2 + 7);
                rope.Children.Add(cap);
                // When it was hung, on the cross's row just right of the clip; on a narrow card it runs
                // on past the card's edge into the gap, inside its own slot.
                var stamp = Stamp(item, card, -9, -6);
                if (dragged != null && item == dragged) stamp.Opacity = 0.45;
                Canvas.SetLeft(stamp, cx + 9); Canvas.SetTop(stamp, top + 6);
                Panel.SetZIndex(stamp, 1);
                rope.Children.Add(stamp);
                var pin = Pin(item.Pinned);
                Canvas.SetLeft(pin, cx - 4.5); Canvas.SetTop(pin, ry - PinAbove);
                Panel.SetZIndex(pin, 2);
                rope.Children.Add(pin);
                if (dragged == null)
                {
                    var grip = Grip(item, size.Height + FrameInset * 2);
                    Canvas.SetLeft(grip, cx - 8); Canvas.SetTop(grip, ry - PinAbove);
                    Panel.SetZIndex(grip, 3);
                    rope.Children.Add(grip);
                }
                // A card that changed places slides there.
                if (lefts.TryGetValue(item.Id, out var was) && Math.Abs(was - left) > 0.5 && IsVisible && Motion.On)
                {
                    var ease = new PlaceSpring();
                    var d = PlaceSpring.Lasts;
                    card.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(was, left, d) { EasingFunction = ease });
                    cap.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(was + cw / 2 - cap.Width / 2, cx - cap.Width / 2, d) { EasingFunction = ease });
                    pin.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(was + cw / 2 - 4.5, cx - 4.5, d) { EasingFunction = ease });
                    stamp.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(was + cw / 2 + 9, cx + 9, d) { EasingFunction = ease });
                }
                lefts[item.Id] = left;
                if (!shown.Contains(item.Id) && IsVisible) Arrive(card, pin, stamp);
            }
            // The knot: what hangs left of it is pinned and stays.
            int lastPinned = items.FindLastIndex(i => i.Pinned && !holes.Any(g => g.item == i));
            if (lastPinned >= 0)
            {
                double kx = lastPinned + 1 < n ? (slots[lastPinned] + slots[lastPinned + 1]) / 2 : slots[lastPinned] + step / 2;
                var knot = new Ellipse { Width = 7, Height = 5.5, Fill = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), IsHitTestVisible = false };
                Canvas.SetLeft(knot, kx - 3.5); Canvas.SetTop(knot, ropeY(kx) - 2.5);
                rope.Children.Add(knot);
            }
            // Newest at the right: a line that scrolls starts there.
            if (scrolls && !shown.SetEquals(fresh)) Dispatcher.BeginInvoke((Action)(() => { glide?.Invoke(); scroll.ScrollToRightEnd(); }), DispatcherPriority.Loaded);
            shown = new HashSet<string>(Line.Items.Select(i => i.Id));
        }

        /// A thin, neutral line, a mid grey with a faint highlight and a soft shadow, fading out at both ends.
        void DrawRope(double width, double sag)
        {
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(-20, RopeTop), false, false);
                c.QuadraticBezierTo(new Point(width / 2, RopeTop + 2 * sag), new Point(width + 20, RopeTop), true, true);
            }
            geo.Freeze();
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.08));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.92));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            var shadow = new System.Windows.Shapes.Path { Data = geo, Stroke = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), StrokeThickness = 1.4, Effect = new BlurEffect { Radius = 2.4 }, RenderTransform = new TranslateTransform(0, 1.2), OpacityMask = fade, IsHitTestVisible = false };
            var core = new System.Windows.Shapes.Path { Data = geo, Stroke = new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C)), StrokeThickness = 1.2, OpacityMask = fade, IsHitTestVisible = false };
            var shine = new System.Windows.Shapes.Path { Data = geo, Stroke = new SolidColorBrush(Color.FromArgb(0x73, 255, 255, 255)), StrokeThickness = 0.4, RenderTransform = new TranslateTransform(0, -0.35), OpacityMask = fade, IsHitTestVisible = false };
            rope.Children.Add(shadow); rope.Children.Add(core); rope.Children.Add(shine);
        }

        /// What it is and how big, small under the card: «PNG · 46 KB», «Text · 120 characters», «Link · example.com».
        FrameworkElement Caption(Item item)
        {
            string text;
            if (item.IsSecret) text = L("Passwords");
            else if (item.HasPath)
            {
                bool folder = Directory.Exists(item.Path);
                long bytes = 0; try { if (!folder) bytes = new FileInfo(item.Path).Length; } catch { }
                var ext = IOPath.GetExtension(item.Path).TrimStart('.').ToUpperInvariant();
                text = folder ? L("Win: Folder") : (ext.Length > 0 ? ext + " · " : "") + Bytes(bytes);
            }
            else if (item.Type == "link") { Uri.TryCreate(item.Text, UriKind.Absolute, out var u); text = L("Win: Link") + " · " + (u?.Host ?? ""); }
            else text = L("Win: Text") + " · " + F("Win: %d characters", item.Text?.Length ?? 0);
            var b = new Border
            {
                CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
                Child = new TextBlock { Text = text, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Foreground, Opacity = 0.85 },
            };
            Glass(b, 0xB0);
            var holder = new Grid { IsHitTestVisible = false };
            holder.Children.Add(b);
            return holder;
        }

        /// 261228.1534: when it was hung, in a small glass pill like the cross, always there. It turns
        /// with its card, about the card's top centre (ox, oy from the pill's corner).
        FrameworkElement Stamp(Item item, FrameworkElement card, double ox, double oy)
        {
            var text = new TextBlock { Text = item.Stamp, FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = Foreground, Opacity = 0.85 };
            System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 1, 5, 1.5), IsHitTestVisible = false, Child = text };
            Glass(b);
            var g = new TransformGroup();
            if (card.Tag is RotateTransform turn)
            {
                var r = new RotateTransform { CenterX = ox, CenterY = oy };
                System.Windows.Data.BindingOperations.SetBinding(r, RotateTransform.AngleProperty, new System.Windows.Data.Binding("Angle") { Source = turn });
                g.Children.Add(r);
            }
            b.RenderTransform = g;
            return b;
        }

        // ---------- A card ----------
        /// The Mac's card: the picture in a rounded glass frame, a little crooked, lifting under the pointer,
        /// a cross at the top left to take it down, and what compressing saved at the bottom right.
        FrameworkElement Card(Item item, Size size)
        {
            var face = new Grid { Width = size.Width, Height = size.Height, ClipToBounds = true };
            face.Clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), FrameRadius - FrameInset, FrameRadius - FrameInset);
            // The photo is cut to its rounded corners; the cross sits over it uncut, so a narrow or short one
            // still shows its cross at the top left, past its edge if need be, as on the Mac.
            var shell = new Grid { Width = size.Width, Height = size.Height };
            var over = new Canvas();
            shell.Children.Add(face); shell.Children.Add(over);
            var frame = new Border
            {
                CornerRadius = new CornerRadius(FrameRadius),
                Padding = new Thickness(FrameInset),
                Child = shell,
                Cursor = Cursors.Hand,
                SnapsToDevicePixels = true,
            };
            Glass(frame);
            var shadow = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Direction = 270, Opacity = 0.18 };
            frame.Effect = shadow;
            var page = new SolidColorBrush(dark ? Color.FromRgb(0x2A, 0x2A, 0x2C) : Colors.White);
            var ink = dark ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
            // Its icon and name: a file that is not a picture, or a picture this PC has no codec for
            // (WebP, HEIC without their extensions), which would otherwise be an empty card.
            FrameworkElement FileFace()
            {
                face.Background = page;
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                stack.Children.Add(new Image { Source = FileIcon(item.Path), Width = 40, Height = 40, Margin = new Thickness(0, 0, 0, 6) });
                stack.Children.Add(new TextBlock { Text = item.Name, FontSize = 11, FontWeight = FontWeights.Medium, Foreground = ink, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = 30, TextTrimming = TextTrimming.CharacterEllipsis });
                return stack;
            }
            if ((item.IsImage || (item.IsFile && Optimiser.IsPicture(item.Path))) && !unreadable.Contains(item.Path))
            {
                var img = new Image { Stretch = Stretch.UniformToFill, Source = Thumb(item, size.Width, size.Height, _ => { }) };
                if (img.Source == null) LoadThumb(item, size.Height, src => img.Source = src, () =>
                {
                    int at = face.Children.IndexOf(img);
                    if (at < 0) return;
                    face.Children.RemoveAt(at);
                    face.Children.Insert(at, FileFace());
                });
                face.Children.Add(img);
            }
            else if (item.IsSecret)
            {
                face.Background = page;
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                stack.Children.Add(new TextBlock { Text = "\uE72E", FontFamily = Icons, FontSize = 20, Foreground = ink, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
                stack.Children.Add(new TextBlock { Text = item.Text, FontSize = 15, Foreground = ink });
                face.Children.Add(stack);
            }
            else if (item.IsFile || item.IsImage)
            {
                // A recording or a PDF shows the picture File Explorer has of it, once Windows has made it.
                var kind = Optimiser.KindOf(item.Path);
                var had = kind == Kind.Video || kind == Kind.Pdf ? Thumb(item, size.Width, size.Height, _ => { }) : null;
                void Picture(BitmapSource b)
                {
                    face.Children.RemoveAt(0);
                    face.Children.Insert(0, new Image { Source = b, Stretch = Stretch.UniformToFill });
                    if (kind == Kind.Video) face.Children.Insert(1, new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Child = new TextBlock { Text = "\uE768", FontFamily = Icons, FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
                }
                face.Children.Add(FileFace());
                if (had != null) Picture(had);
                else if (kind == Kind.Video || kind == Kind.Pdf) LoadShellThumb(item, size.Height, Picture);
            }
            else if (item.Type == "text")
            {
                face.Background = page;
                // Only what a card can show: a long text is copied whole, but drawn from its start.
                face.Children.Add(new TextBlock { Text = Start(item.Text, 2000), Margin = new Thickness(9, 8, 9, 8), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11.5, Foreground = ink });
            }
            else
            {
                face.Background = page;
                Uri.TryCreate(item.Text, UriKind.Absolute, out var u);
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
                stack.Children.Add(new TextBlock { Text = "\uE774", FontFamily = Icons, FontSize = 20, Foreground = ink, Margin = new Thickness(0, 0, 0, 6) });
                stack.Children.Add(new TextBlock { Text = u?.Host ?? item.Text, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis });
                stack.Children.Add(new TextBlock { Text = item.Text, FontSize = 10.5, Opacity = 0.65, Foreground = ink, TextWrapping = TextWrapping.Wrap, MaxHeight = 30, TextTrimming = TextTrimming.CharacterEllipsis });
                face.Children.Add(stack);
            }
            var badge = Badge(item, size.Width);
            face.Children.Add(badge);
            // A deleted file: grey and faded, its picture only a reminder, with Deleted over it.
            if (item.Gone)
            {
                badge.Visibility = Visibility.Collapsed;
                foreach (var img in face.Children.OfType<Image>()) Grey(img);
                foreach (var st in face.Children.OfType<StackPanel>()) foreach (var img in st.Children.OfType<Image>()) Grey(img);
                face.Opacity = 0.4;
                frame.Cursor = Cursors.Arrow;
                shell.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x3A, 0x3A, 0x3C)), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 5),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                    Child = new TextBlock { Text = L("Deleted"), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold },
                });
            }

            // The cross at the top left, on hover: takes it down, or unpins a pinned one.
            var cross = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                Opacity = 0, Cursor = Cursors.Arrow,
                Child = new TextBlock { Text = item.Pinned ? "\uE77A" : "\uE711", FontFamily = Icons, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            Glass(cross);
            cross.MouseLeftButtonDown += (s, e) => { e.Handled = true; Corner(item); };
            Canvas.SetLeft(cross, 3); Canvas.SetTop(cross, 3);
            over.Children.Add(cross);
            var mark = SelectionMark(item.Id);
            shell.Children.Insert(shell.Children.IndexOf(over), mark);
            marks[item.Id] = mark;

            // Each hangs a little askew (±2.5°), and lifts under the pointer.
            int seed = item.Id.GetHashCode();
            double tilt = ((seed & 0xFF) / 255.0 - 0.5) * 5.0;
            var turn = new RotateTransform(tilt);
            var grow = new ScaleTransform(1, 1);
            var g = new TransformGroup(); g.Children.Add(grow); g.Children.Add(turn);
            frame.RenderTransform = g;
            frame.RenderTransformOrigin = new Point(0.5, 0);
            frame.Tag = turn;
            swings.Add((turn, tilt));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            void Lift(bool up)
            {
                var d = TimeSpan.FromMilliseconds(180);
                grow.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(up ? 1.035 : 1, d) { EasingFunction = ease });
                grow.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(up ? 1.035 : 1, d) { EasingFunction = ease });
                cross.BeginAnimation(OpacityProperty, new DoubleAnimation(up && dragged == null ? 1 : 0, d));
                shadow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(up ? 0.26 : 0.18, d));
                shadow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(up ? 28 : 20, d));
                shadow.BeginAnimation(DropShadowEffect.ShadowDepthProperty, new DoubleAnimation(up ? 8 : 5, d));
                if (badge.Tag is Action<bool> sizes) sizes(up);
            }
            frame.MouseEnter += (s, e) => { Lift(true); if (dragged == null && !holding && !item.Held) Zoom.Over(item, SheetH); };
            frame.MouseLeave += (s, e) => { Lift(false); Zoom.Leave(); };
            Wire(frame, item);
            AutomationName(frame, item);
            cards[item.Id] = (frame, cross);
            return frame;
        }

        static void AutomationName(FrameworkElement e, Item i) =>
            System.Windows.Automation.AutomationProperties.SetName(e, (i.HasPath ? i.Name : i.Text) ?? "");

        /// A file's own icon, as File Explorer shows it; a folder icon for folders.
        internal static ImageSource FileIcon(string path)
        {
            try
            {
                if (File.Exists(path))
                    using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
            }
            catch { }
            var glyph = new FormattedText(Directory.Exists(path) ? "\uE8B7" : "\uE7C3", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 32, Brushes.Goldenrod, 1.0);
            var dg = new DrawingGroup();
            using (var dc = dg.Open()) dc.DrawText(glyph, new Point(0, 0));
            dg.Freeze();
            return new DrawingImage(dg);
        }

        /// The cross and the clip: takes it down, or unpins a pinned one.
        void Corner(Item item) { if (item.Pinned) Line.SetPinned(item, false); else { selected.Remove(item.Id); Line.TakeDown(item); } }

        /// Where the clip takes a click: a little wider than it where it stands above the card, and its own
        /// width where it lies over the card only on a card tall enough (40) that a click in its middle still
        /// copies. With Shift or Ctrl it selects, as the card does.
        FrameworkElement Grip(Item item, double cardHeight)
        {
            // Nearly clear, not clear: a layered window lets clicks on fully clear pixels through to what is behind.
            var clear = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            var g = new Canvas { Width = 16, Height = 26, Cursor = Cursors.Hand };
            var top = new Rectangle { Width = 16, Height = 14, Fill = clear };
            var low = new Rectangle { Width = 9, Height = 12, Fill = clear };
            Canvas.SetTop(low, 14); Canvas.SetLeft(low, 3.5);
            g.Children.Add(top);
            if (cardHeight >= 40) g.Children.Add(low);
            g.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0) { if (!selected.Remove(item.Id)) selected.Add(item.Id); ShowSelected(); }
                else Corner(item);
            };
            return g;
        }

        /// The Mac's clothespin: a small brushed metal clip, space grey when pinned.
        FrameworkElement Pin(bool pinned)
        {
            var metal = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            double[] light = { 0.70, 0.93, 0.82, 0.62 }, grey = { 0.30, 0.47, 0.38, 0.24 };
            double[] at = { 0, 0.35, 0.65, 1 };
            for (int i = 0; i < 4; i++) { byte v = (byte)((pinned ? grey : light)[i] * 255); metal.GradientStops.Add(new GradientStop(Color.FromRgb(v, v, v), at[i])); }
            var c = new Grid { Width = 9, Height = 26, IsHitTestVisible = false };
            c.Children.Add(new Rectangle { RadiusX = 3.5, RadiusY = 3.5, Fill = metal, Stroke = new LinearGradientBrush(Color.FromArgb(pinned ? (byte)0x73 : (byte)0xE6, 255, 255, 255), Color.FromArgb(0x2E, 0, 0, 0), 90), StrokeThickness = 0.6 });
            c.Children.Add(new Rectangle { Width = 5, Height = 1.4, RadiusX = 0.7, RadiusY = 0.7, Fill = new SolidColorBrush(Color.FromArgb(pinned ? (byte)0x8C : (byte)0x52, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8.5, 0, 0) });
            c.Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1.5, Direction = 270, Opacity = 0.30 };
            return c;
        }

        /// The fallen ones put back in the places they had, from the left, among what hangs now.
        public static List<T> WithGaps<T>(List<T> items, IEnumerable<(int at, T item)> gaps)
        {
            var all = items.ToList();
            foreach (var g in gaps.OrderBy(g => g.at)) all.Insert(Math.Min(g.at, all.Count), g.item);
            return all;
        }

        void CloseGaps()
        {
            if (holes.Count == 0 || IsMouseOver) return;
            var wait = TimeSpan.FromMilliseconds(600) - (DateTime.Now - lastFall);
            if (wait > TimeSpan.Zero) { gapTimer.Stop(); gapTimer.Interval = wait; gapTimer.Start(); return; }
            holes.Clear();
            Relayout();
        }

        /// A card taken down falls off the line, as on the Mac: 520 down, tilting further, fading, 0.55 s
        /// speeding up. It falls in a window of its own so the line's strip does not cut it; with animation
        /// effects off in Windows it just goes.
        void Fall(Item item)
        {
            if (!Dispatcher.CheckAccess() || !IsVisible || sliding || hwnd == IntPtr.Zero || !cards.TryGetValue(item.Id, out var c)) return;
            int at = laid.IndexOf(item);
            if (at >= 0 && IsMouseOver) { holes.Add((at, item)); lastFall = DateTime.Now; }
            if (!SystemParameters.ClientAreaAnimation || c.frame.ActualWidth < 1 || !c.frame.IsVisible) return;
            try { DropCard(item, c.frame, c.cross); } catch (Exception e) { Log.Write("fall", e.Message); }
        }

        void DropCard(Item item, FrameworkElement frame, UIElement cross)
        {
            double k = Native.GetDpiForWindow(hwnd) / 96.0;
            if (k <= 0) k = 1;
            double w = frame.ActualWidth, h = frame.ActualHeight;
            // Its top centre is where it turns, on the line and in the fall.
            var top = frame.TranslatePoint(new Point(w / 2, 0), this);
            double tilt = frame.Tag is RotateTransform turn ? turn.Angle : 0;
            // The card as it hangs, without its turn, lift, shadow or cross: those the fall puts back.
            cross.BeginAnimation(OpacityProperty, null); cross.Opacity = 0;
            frame.RenderTransform = null;
            frame.Effect = null;
            frame.UpdateLayout();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(new VisualBrush(frame) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) }, null, new Rect(0, 0, w, h));
            var bmp = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * k)), Math.Max(1, (int)Math.Ceiling(h * k)), 96 * k, 96 * k, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();

            // Room for the card to turn as it goes down, all round its turning point.
            double reach = Math.Sqrt(w * w / 4 + h * h) + 30, fall = 520;
            double ww = reach * 2, wh = 30 + fall + reach;
            var pic = new Image { Source = bmp, Width = w, Height = h, Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Direction = 270, Opacity = 0.18 } };
            Canvas.SetLeft(pic, reach - w / 2); Canvas.SetTop(pic, 30);
            var pin = Pin(item.Pinned);
            Canvas.SetLeft(pin, reach - 4.5); Canvas.SetTop(pin, 30 - 14);
            var body = new Canvas { Width = ww, Height = wh };
            body.Children.Add(pic); body.Children.Add(pin);
            var spin = new RotateTransform(tilt, reach, 30);
            var down = new TranslateTransform();
            var g = new TransformGroup(); g.Children.Add(spin); g.Children.Add(down);
            body.RenderTransform = g;
            // Plain WPF only: no Win32 window styles (a click-through overlay made Chrome call the download dangerous).
            // The line window's Left and Top are in the same units as this one's.
            var win = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, IsHitTestVisible = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = Left + top.X - reach, Top = Top + top.Y - 30, Width = ww, Height = wh, Content = body, Title = "",
            };
            win.Show();
            var d = TimeSpan.FromMilliseconds(550);
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var drop = new DoubleAnimation(0, fall, d) { EasingFunction = ease };
            drop.Completed += (s, e) => win.Close();
            down.BeginAnimation(TranslateTransform.YProperty, drop);
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(tilt, tilt + (tilt * 7 + 20), d) { EasingFunction = ease });
            body.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, d) { EasingFunction = ease });
        }

        /// Coming onto the line it drops in and swings, as on the Mac.
        void Arrive(FrameworkElement card, FrameworkElement pin, FrameworkElement stamp)
        {
            if (!(card.Tag is RotateTransform turn)) return;
            double rest = turn.Angle;
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1300) };
            a.KeyFrames.Add(new EasingDoubleKeyFrame(rest + 16, KeyTime.FromPercent(0)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(rest, KeyTime.FromPercent(1), new ElasticEase { Oscillations = 3, Springiness = 3, EasingMode = EasingMode.EaseOut }));
            turn.BeginAnimation(RotateTransform.AngleProperty, a);
            foreach (var e in new[] { card, pin, stamp })
            {
                var drop = new TranslateTransform(0, -46);
                if (e == pin) e.RenderTransform = drop;
                else if (e.RenderTransform is TransformGroup g) g.Children.Add(drop);
                drop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
            }
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            stamp.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        /// Every so often a little wind moves the line, for a minute after it comes down, as on the Mac.
        void Breeze()
        {
            breeze.Interval = TimeSpan.FromSeconds(7 + rnd.NextDouble() * 9);
            if (!IsVisible || dragged != null || (DateTime.Now - openedAt).TotalSeconds > 60) return;
            foreach (var (turn, tilt) in swings)
            {
                double d = 1.6 + rnd.NextDouble() * 1.8;
                var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1500), BeginTime = TimeSpan.FromMilliseconds(rnd.Next(0, 350)) };
                a.KeyFrames.Add(new EasingDoubleKeyFrame(tilt + d, KeyTime.FromPercent(0.2), new CubicEase { EasingMode = EasingMode.EaseOut }));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(tilt, KeyTime.FromPercent(1), new ElasticEase { Oscillations = 2, Springiness = 3, EasingMode = EasingMode.EaseOut }));
                turn.BeginAnimation(RotateTransform.AngleProperty, a);
            }
        }
        static readonly Random rnd = new Random();

        /// What compressing did, at the bottom right in a glass capsule: the saving, and before → after under the pointer.
        FrameworkElement Badge(Item item, double width)
        {
            string text = null, sizes = null; bool warn = false;
            var r = item.Result;
            if (item.Compressing) text = item.Progress is double f ? (int)Math.Floor(f * 100) + "%" : "…";
            else if (r != null && r.Changed)
            {
                text = "−" + Math.Round(r.Saving * 100) + "%";
                sizes = Bytes(r.OldBytes) + " → " + Bytes(r.NewBytes);
            }
            else if (r != null && (r.Skipped == Skip.EngineFailed || r.Skipped == Skip.Unsupported || r.Skipped == Skip.Editing)) { text = "\uE7BA"; warn = true; }
            if (text == null) return new Border { IsHitTestVisible = false };
            var label = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Foreground, FontFamily = warn ? Icons : Text };
            if (item.Compressing) progressLabels[item.Id] = label;
            var b = new Border
            {
                CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4), IsHitTestVisible = false, Child = label,
            };
            Glass(b);
            // Wide enough, the pointer shows the sizes; on a narrow photo the saving stays.
            if (sizes != null && width >= 110) b.Tag = (Action<bool>)(on => label.Text = on ? sizes : text);
            if (r?.Guarded == true || r?.Level == OptimiseLevel.Light) b.ToolTip = L("lossless");
            return b;
        }

        // ---------- Pictures ----------
        BitmapSource Thumb(Item i, double w, double h, Action<BitmapSource> _)
        {
            var key = ThumbKey(i, h);
            wanted.Add(key);
            return thumbs.TryGetValue(key, out var s) ? s : null;
        }

        void LetGoOfThumbs()
        {
            foreach (var k in thumbs.Keys.Where(k => !wanted.Contains(k)).ToList()) thumbs.Remove(k);
        }

        static string ThumbKey(Item i, double h)
        {
            long t = 0; try { t = File.GetLastWriteTimeUtc(i.Path).Ticks; } catch { }
            return i.Path + "|" + t + "|" + h;
        }

        static string Start(string text, int length)
        {
            if (text == null || text.Length <= length) return text;
            if (char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length);
        }

        /// Pictures this PC could not draw: they show as file cards from then on.
        readonly HashSet<string> unreadable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void LoadThumb(Item i, double h, Action<BitmapSource> done, Action failed = null)
        {
            var key = ThumbKey(i, h);
            var path = i.Path;
            int px = (int)(h * (VisualTreeHelper.GetDpi(this).PixelsPerDip) * 1.1);
            Task.Run(() =>
            {
                try
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    b.UriSource = new Uri(path);
                    if (i.Width >= i.Height || i.Width == 0) b.DecodePixelHeight = px; else b.DecodePixelWidth = px;
                    b.EndInit();
                    b.Freeze();
                    return ((BitmapSource)b, false);
                }
                // No codec for it (WebP, HEIC without their extensions), or not a picture after all.
                catch (Exception e) when (e is NotSupportedException || e is FileFormatException) { Log.Write("thumb", IOPath.GetFileName(path) + ": " + e.Message); return ((BitmapSource)null, true); }
                // Locked for a moment by the program writing it, or gone: tried again when the line is next drawn.
                catch (Exception e) { Log.Write("thumb", IOPath.GetFileName(path) + ": " + e.Message); return ((BitmapSource)null, false); }
            }).ContinueWith(t =>
            {
                var (source, noCodec) = t.Result;
                if (source == null)
                {
                    // There but not drawable: its icon and name from then on.
                    if (noCodec && File.Exists(path)) { unreadable.Add(path); failed?.Invoke(); }
                    return;
                }
                if (!wanted.Contains(key)) return; // gone from the line while it loaded
                thumbs[key] = source;
                done(source);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        readonly HashSet<string> noThumb = new HashSet<string>();
        void LoadShellThumb(Item i, double h, Action<BitmapSource> done)
        {
            var key = ThumbKey(i, h);
            if (noThumb.Contains(key)) return;
            var path = i.Path;
            int px = (int)(h * VisualTreeHelper.GetDpi(this).PixelsPerDip * 1.6);
            Task.Run(() => Shell.Thumbnail(path, px)).ContinueWith(t =>
            {
                if (t.Result == null) { noThumb.Add(key); return; }
                if (!wanted.Contains(key)) return;
                thumbs[key] = t.Result;
                // Its shape is known now: the card takes it.
                if (i.Width == 0 && i.Path == path) { i.Width = t.Result.PixelWidth; i.Height = t.Result.PixelHeight; Line.Save(); if (dragged == null) { Relayout(); return; } }
                done(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- Clicks, drags and the menu ----------
        void Wire(FrameworkElement card, Item item)
        {
            Point down = default; bool pressed = false;
            card.MouseLeftButtonDown += (s, e) =>
            {
                if (search.Text.Length == 0 && search.IsKeyboardFocusWithin) LeaveSearch();
                Zoom.Hide();
                if (item.Held) { e.Handled = true; HeldWindow.HangBack(item); return; }
                if (e.ClickCount == 2) { OpenItem(item); e.Handled = true; pressed = false; return; }
                down = e.GetPosition(this); pressed = true; card.CaptureMouse(); e.Handled = true;
            };
            card.MouseMove += (s, e) =>
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - down.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = false; card.ReleaseMouseCapture();
                if (!item.IsSecret) Drag(card, item);
            };
            card.MouseLeftButtonUp += (s, e) =>
            {
                if (!pressed) return;
                pressed = false; card.ReleaseMouseCapture();
                if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0)
                {
                    if (item.IsSecret || item.Gone) return;
                    if (!selected.Remove(item.Id)) selected.Add(item.Id);
                    ShowSelected();
                    return;
                }
                if (selected.Count > 0 && !selected.Contains(item.Id)) { selected.Clear(); ShowSelected(); }
                if (Copy(item, selected.Count > 1 ? Selected() : null)) Flash(card);
                else if (!item.Gone) CouldNotCopy(item);
            };
            card.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowMenu(item); };
        }

        void Drag(FrameworkElement card, Item item)
        {
            var group = selected.Contains(item.Id) && selected.Count > 1 ? Selected().Where(i => !i.IsSecret).ToList() : new List<Item> { item };
            var data = new DataObject();
            var files = new StringCollection();
            foreach (var i in group.Where(i => i.HasPath && i.Exists)) files.Add(i.Path);
            if (files.Count > 0) data.SetFileDropList(files);
            data.SetData(PegFormat, item.Id);
            if (!item.HasPath) data.SetText(item.Text);
            // Read into memory, so CliPeg does not hold the file open while File Explorer copies it.
            else if (files.Count == 1 && item.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(item.Path); b.EndInit(); b.Freeze(); data.SetImage(b); } catch { }
            holding = true; dragged = item;
            // Clear places between the cards still take the drag while it moves along the line.
            rope.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            // Always a copy, as on the Mac: a file never leaves its folder, the Screenshots folder above all.
            try { DragDrop.DoDragDrop(card, data, DragDropEffects.Copy); }
            catch (Exception e) { App.Trouble("drag", L("Win: Could not do that"), "drag: " + e.Message); }
            finally
            {
                holding = false; dragged = null;
                // Not dropped on the line: it goes back to how it was.
                Line.EndReorder(false);
                if (IsVisible) Relayout();
            }
        }

        bool Ours(DragEventArgs e) => dragged != null && e.Data.GetDataPresent(PegFormat) && search.Text.Trim().Length == 0;

        /// The card being dragged takes the place nearest the pointer; held near an end, the line moves along.
        void Follow(DragEventArgs e)
        {
            e.Handled = true;
            if (dragged == null && e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Link; return; }
            if (!Ours(e)) { e.Effects = DragDropEffects.None; return; }
            e.Effects = DragDropEffects.Copy; // a card moving along the line; the drag allows only copying
            double x = e.GetPosition(rope).X;
            if (slots.Count > 0)
            {
                int slot = Enumerable.Range(0, slots.Count).OrderBy(i => Math.Abs(slots[i] - x)).First();
                var group = selected.Contains(dragged.Id) && selected.Count > 1 ? Selected() : new List<Item> { dragged };
                Line.Reorder(dragged, group, slot);
            }
            double v = e.GetPosition(scroll).X;
            int dir = v < 40 ? -1 : v > scroll.ActualWidth - 40 ? 1 : 0;
            if (dir != edgeDir) { edgeDir = dir; edgeSince = DateTime.Now; }
            if (dir != 0 && (DateTime.Now - edgeSince).TotalSeconds >= 0.3) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + dir * 14);
        }

        /// Grey, for a deleted file's card. A picture still loading turns grey when it arrives.
        static void Grey(Image img)
        {
            Action turn = () =>
            {
                if (img.Source is BitmapSource b && !(b is FormatConvertedBitmap))
                    try { var g = new FormatConvertedBitmap(b, PixelFormats.Gray8, null, 0); g.Freeze(); img.Source = g; } catch { }
            };
            turn();
            var d = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
            d?.AddValueChanged(img, (s, e) => turn());
        }

        bool Copy(Item item, List<Item> group)
        {
            // A deleted file has nothing to copy: its card turns grey, here and now.
            if (item.Gone || (group != null && group.Any(i => i.Gone))) Relayout();
            if (item.IsSecret) return CliPeg.Clip.CopySecret(item.Secret);
            if (group != null) group = group.Where(i => !i.Gone && !i.IsSecret).ToList();
            if (item.Gone && (group == null || group.Count == 0)) return false;
            if (group != null && group.Count == 1) item = group[0];
            if (group != null && group.Count > 1)
            {
                var paths = group.Where(i => i.HasPath).Select(i => i.Path).ToList();
                return paths.Count > 0 ? CliPeg.Clip.CopyFiles(paths) : CliPeg.Clip.CopyText(string.Join("\n\n", group.Select(i => i.Text)));
            }
            return item.HasPath ? CliPeg.Clip.CopyFile(item.Path) : CliPeg.Clip.CopyText(item.Text);
        }

        /// A word over the card for a moment, once the line has drawn it again.
        void Say(Item item, string text) => Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
        {
            if (cards.TryGetValue(item.Id, out var c)) Flash(c.frame, text, 2500);
        }));

        /// What was asked for did not happen: an orange mark on the card for a moment, and the notice above
        /// the notification area says what and why.
        void Fail(Item item, string title, string why)
        {
            App.Say(title + "\n" + why);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                if (!cards.TryGetValue(item.Id, out var c) || !(c.frame is Border b) || !(b.Child is Grid face)) return;
                var mark = new Border
                {
                    Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x00)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                    Child = new TextBlock { Text = "!", Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                face.Children.Add(mark);
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(2500) };
                fade.Completed += (s, e) => face.Children.Remove(mark);
                mark.BeginAnimation(OpacityProperty, fade);
            }));
        }

        void CouldNotCopy(Item i) => Fail(i, L("Could not copy it"), L("The clipboard still has what was copied before."));

        /// Why a file could not be compressed, in a sentence.
        static string Why(Skip? skip)
        {
            if (skip == Skip.Missing) return L("The file was moved or deleted.");
            if (skip == Skip.Editing) return L("The file changed while it was being compressed.");
            if (skip == Skip.Unsupported) return L("CliPeg cannot compress this kind of file.");
            return L("Try again from the photo's menu on the line.");
        }

        void Flash(FrameworkElement card, string text = null, int ms = 800)
        {
            if (!(card is Border b) || !(b.Child is Grid face)) return;
            var tag = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x14, 0x14, 0x14)), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 12, 5),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                // Inside the card: a long word in Greek or Russian wraps rather than run over the card beside it.
                Margin = new Thickness(6),
                Child = new TextBlock { Text = text ?? L("Copied"), Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            };
            face.Children.Add(tag);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(ms) };
            fade.Completed += (s, e) => face.Children.Remove(tag);
            tag.BeginAnimation(OpacityProperty, fade);
        }

        void OpenItem(Item i)
        {
            if (i.Gone) return;
            if (i.IsSecret) CopyOrSay(i, null);
            else if (i.Type == "link" || i.HasPath) Controller.Open(i.HasPath ? i.Path : i.Text);
            else CopyTextOrSay(i, i.Text);
        }

        /// Copy from the menu or the keyboard: says so on the card when another program holds the clipboard.
        void CopyOrSay(Item i, List<Item> group)
        {
            if (Copy(i, group) || i.Gone) return;
            CouldNotCopy(i);
        }

        void CopyTextOrSay(Item i, string text)
        {
            if (CliPeg.Clip.CopyText(text)) return;
            CouldNotCopy(i);
        }

        /// Once the menu has closed, so what opens keeps the keyboard.
        void Later(Action act) => Dispatcher.BeginInvoke(DispatcherPriority.Background, act);

        void ShowMenu(Item item)
        {
            Zoom.Hide();
            ShowNumbers(false);
            bool several = selected.Contains(item.Id) && selected.Count > 1;
            if (!several && selected.Count > 0 && !selected.Contains(item.Id)) { selected.Clear(); ShowSelected(); }
            holding = true;
            try { Menu.ShowAtPointer(hwnd, several ? SeveralMenu(Selected().Where(i => !i.IsSecret).ToList()) : CardMenu(item)); }
            finally { holding = false; }
            if (IsVisible && !sliding && !IsActive) Activate();
        }

        Point Centre() => new Point(Left + ActualWidth / 2, Top + SheetH);

        void Trash(List<Item> list)
        {
            foreach (var i in list) if (i.Source != null) Capture.BackToSource(i); // the recording itself goes
            if (!Line.Trash(list)) App.Say(L("Win: Could not do that") + "\n" + L("Check that the file is not open in another app, then try again."));
        }

        void ToDesktop(List<Item> list) { if (!Line.ToDesktop(list)) App.Say(L("Win: Could not do that") + "\n" + L("The disk may be full. What you see now is unchanged.")); }

        /// Several cards at once: what is chosen here acts on them alone.
        internal List<MenuItem> SeveralMenu(List<Item> list)
        {
            var files = list.Where(i => i.HasPath && !i.Gone).ToList();
            var there = list.Where(i => !i.Gone).ToList();
            var m = new List<MenuItem> { Menu.Header(F("%d selected", list.Count)), Menu.Line() };
            if (list.Count == 0) return m;
            m.Add(Menu.Item(L("Copy"), () => CopyOrSay(list[0], list), disabled: there.Count == 0));
            m.Add(Menu.Item(L("Copy Paths"), () => CopyTextOrSay(files[0], string.Join("\r\n", files.Select(i => i.Path))), disabled: files.Count == 0));
            m.Add(Menu.Item(L("Open"), () => { foreach (var i in there.Where(i => i.Type != "text")) OpenItem(i); }, disabled: !there.Any(i => i.Type != "text")));
            m.Add(Menu.Item(L("Quick Look"), () => Later(() => QuickLook.Show(there, there[0])), disabled: there.Count == 0));
            m.Add(Menu.Item(L("Win: Show in File Explorer"), () => { foreach (var i in files.GroupBy(i => IOPath.GetDirectoryName(i.Path), StringComparer.OrdinalIgnoreCase).Select(g => g.First())) Native.ShowInExplorer(i.Path); }, disabled: files.Count == 0));
            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Share…"), () => Later(() => Shell.Share(there, Centre())), disabled: there.Count == 0));
            m.Add(Menu.Line());
            if (list.Any(i => !i.Pinned)) m.Add(Menu.Item(L("Pin"), () => Undo.Together(() => { foreach (var i in list) Line.SetPinned(i, true); })));
            if (list.Any(i => i.Pinned)) m.Add(Menu.Item(L("Unpin"), () => Undo.Together(() => { foreach (var i in list) Line.SetPinned(i, false); })));
            m.Add(Menu.Item(L("Save to Desktop"), () => ToDesktop(list), disabled: !list.All(Line.CanSaveToDesktop)));
            m.Add(Menu.Line());
            m.Add(Menu.Item(list.All(i => i.Owned) ? L("Discard") : L("Take down"), () => Line.TakeDown(list)));
            return m;
        }

        internal List<MenuItem> CardMenu(Item item)
        {
            var m = new List<MenuItem>();
            var all = Menu.Item(L("Take everything down"), () => Line.TakeDownAll(), disabled: !Line.Items.Any(i => !i.Pinned && !i.Held));
            // A hidden password only copies or leaves; a deleted file only leaves.
            if (item.Gone || item.IsSecret)
            {
                if (item.IsSecret) { m.Add(Menu.Item(L("Copy"), () => CopyOrSay(item, null))); m.Add(Menu.Line()); }
                m.Add(Menu.Item(L("Take down"), () => Line.TakeDown(item)));
                m.Add(all);
                return m;
            }
            int index = Line.Items.IndexOf(item);
            bool file = item.HasPath && File.Exists(item.Path), busy = item.Compressing;
            m.Add(Menu.Item(L("Copy"), () => CopyOrSay(item, null)));
            if (item.HasPath)
            {
                m.Add(Menu.Item(L("Copy Path"), () => CopyTextOrSay(item, item.Path)));
                m.Add(Menu.Item(L("Open"), () => OpenItem(item)));
                if (file) m.Add(Menu.Item(L("Open With") + "…", () => Later(() => Shell.OpenWith(hwnd, item.Path))));
            }
            else if (item.Type == "link") m.Add(Menu.Item(L("Open Link"), () => OpenItem(item)));
            m.Add(Menu.Item(L("Quick Look") + "\t" + L("Space"), () => Later(() => Closer(item))));
            if (item.Held) m.Add(Menu.Item(L("Hang back"), () => HeldWindow.HangBack(item)));
            else if (HeldWindow.CanHold(item)) m.Add(Menu.Item(L("Hold"), () => { if (!HeldWindow.Hold(item)) App.Say(L("Could not open it") + "\n" + item.Name); }));
            if (Markup.CanEdit(item)) m.Add(Menu.Item(L("Markup"), () => Later(() => Markup.Edit(item))));
            if (Trim.CanEdit(item)) m.Add(Menu.Item(L("Win: Trim…"), () => Later(() => Trim.Edit(item))));
            if (item.IsImage && Paintable(item.Path)) m.Add(Menu.Item(L("Win: Edit in Paint"), () => Paint(item.Path)));
            if (item.HasPath) m.Add(Menu.Item(L("Win: Show in File Explorer"), () => Native.ShowInExplorer(item.Path)));

            var r = item.Result;
            var kind = file ? Optimiser.KindOf(item.Path) : null;
            if (kind != null || r != null)
            {
                m.Add(Menu.Line());
                if (busy) m.Add(Menu.Item(L("Stop compressing"), () => Line.StopCompressing(item), disabled: item.Job == null));
                else
                {
                    var level = r?.Level ?? Settings.LevelNow;
                    bool changed = r != null && r.Changed;
                    // Someone's original is compressed only when asked, and the original is kept for 7 days.
                    if (!changed && kind != null) m.Add(Menu.Item(L("Compress"), () => Redo(item, Settings.LevelNow, Transform.None)));
                    if (!(changed && r.Level == OptimiseLevel.Strong) && kind != null) m.Add(Menu.Item(L("Compress more strongly"), () => Redo(item, OptimiseLevel.Strong, r?.Transform ?? Transform.None)));
                    if (kind != Kind.Pdf && kind != null && r?.Transform != Transform.Halve) m.Add(Menu.Item(L("Half the width and height"), () => Redo(item, level, Transform.Halve)));
                    if ((kind == Kind.Png || kind == Kind.Jpeg || kind == Kind.Heic) && r?.Transform != Transform.WebP) m.Add(Menu.Item(L("Convert to WebP"), () => Redo(item, level, Transform.WebP)));
                    if (item.Source != null || r?.CanRestore == true) m.Add(Menu.Item(L("Restore original"), () => RestoreItem(item)));
                }
            }
            m.Add(Menu.Line());
            m.Add(Menu.Item(L("Share…"), () => Later(() => Shell.Share(new List<Item> { item }, Centre()))));
            m.Add(Menu.Line());
            m.Add(Menu.Item(item.Pinned ? L("Unpin") : L("Pin"), () => Line.SetPinned(item, !item.Pinned)));
            if (item.HasPath) m.Add(Menu.Item(L("Save to Desktop"), () => ToDesktop(new List<Item> { item }), disabled: !Line.CanSaveToDesktop(item)));
            m.Add(Menu.Line());
            m.Add(Menu.Item(item.Owned && item.Source == null ? L("Discard") : L("Take down"), () => Line.TakeDown(item)));
            if (item.HasPath && !item.Pinned && (!item.Owned || item.Source != null)) m.Add(Menu.Item(L("Move to Trash"), () => Trash(new List<Item> { item }), disabled: busy));
            var before = Line.Items.Take(index).Where(x => !x.Pinned && !x.Held).ToList();
            var after = Line.Items.Skip(index + 1).Where(x => !x.Pinned && !x.Held).ToList();
            m.Add(Menu.Item(L("Take down everything to the left"), () => Line.TakeDown(before), disabled: before.Count == 0));
            m.Add(Menu.Item(L("Take down everything to the right"), () => Line.TakeDown(after), disabled: after.Count == 0));
            m.Add(all);
            return m;
        }

        static bool Paintable(string p)
        {
            var e = IOPath.GetExtension(p).ToLowerInvariant();
            return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".gif" || e == ".bmp";
        }

        void Paint(string path)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mspaint.exe", Optimiser.Quote(path)) { UseShellExecute = true }); }
            catch (Exception e) { Log.Write("paint", e.Message); App.Say(L("Could not open it") + "\n" + IOPath.GetFileName(path) + "\n" + L("No app opens this file, or it was moved or deleted.")); }
        }

        void Redo(Item item, OptimiseLevel level, Transform t)
        {
            // A recording Windows saved is never touched: a smaller copy hangs instead.
            if (IsRecording(item)) { app.Capture.Smaller(item, level, t, r => { if (!r.Changed) NotSmaller(item, r); }); return; }
            item.Compressing = true;
            item.Progress = null;
            // Its percentage too, as when it first hung.
            var job = new Job(fraction => Dispatcher.BeginInvoke((Action)(() => { if (item.Compressing) Line.Progress(item, fraction); })));
            item.Job = job;
            Line.Touch();
            var before = item.Result;
            var path = item.Path;
            Optimiser.Live.Post(() =>
            {
                var r = job.Run(() => Optimiser.Safely(path, () => before != null && before.Changed ? Optimiser.Remake(before, level, t) : Optimiser.Optimise(path, level, true, t, force: true)));
                Dispatcher.BeginInvoke((Action)(() =>
                {
                    item.Compressing = false;
                    item.Progress = null;
                    if (item.Job == job) item.Job = null;
                    if (job.Cancelled && !r.Changed) { Line.Touch(); return; }
                    if (r.Changed) { item.Result = r; item.Path = r.Out; item.Ocr = null; }
                    else if (item.Result == null) item.Result = r;
                    Line.Touch();
                    // Nothing changed: the card says why for a moment, as on the Mac.
                    if (r.Changed) return;
                    NotSmaller(item, r);
                }));
            });
        }

        void NotSmaller(Item item, Result r)
        {
            if (r.Skipped == Skip.NotWorthIt || r.Skipped == Skip.AlreadyDone) Say(item, L("Already small"));
            else Fail(item, L("Could not compress this file"), Why(r.Skipped));
        }

        static bool IsRecording(Item i) => i.Source != null || (i.IsVideo && !i.Owned && FolderWatch.Recording(i.Path, Native.KnownFolder(Native.AppCaptures)));

        void RestoreItem(Item item)
        {
            if (item.Source != null)
            {
                bool there = Capture.BackToSource(item);
                Line.Touch();
                if (!there) Fail(item, L("Could not restore the original"), L("The file was moved or deleted."));
                return;
            }
            var r = item.Result;
            item.Compressing = true; Line.Touch();
            Optimiser.Live.Post(() =>
            {
                string back = null;
                bool gone = !r.CanRestore;
                try { back = Optimiser.Restore(r); } catch (Exception e) { Log.Write("restore", e); }
                Dispatcher.BeginInvoke((Action)(() =>
                {
                    item.Compressing = false;
                    if (back != null) { item.Path = back; item.Result = null; }
                    Line.Touch();
                    if (back == null) Fail(item, L("Could not restore the original"), gone
                        ? F("Originals are kept for only %d days, and this one is already gone.", Optimiser.KeepDays)
                        : L("Check that the file is not open in another app, then try again."));
                }));
            });
        }
    }
}
