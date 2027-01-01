// What CliPeg's own windows share: the glass of the cards, Windows' colours and corners, buttons and icons.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace CliPeg
{
    static class Look
    {
        public static readonly FontFamily Text = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static Brush Ink => new SolidColorBrush(Menu.Dark ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x1A, 0x1A, 0x1A));
        public static Brush Page => new SolidColorBrush(Menu.Dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3));
        public static Brush Raised => new SolidColorBrush(Menu.Dark ? Color.FromRgb(0x33, 0x33, 0x33) : Colors.White);
        public static Brush Faint => new SolidColorBrush(Menu.Dark ? Color.FromArgb(0x30, 255, 255, 255) : Color.FromArgb(0x24, 0, 0, 0));
        /// The Mac's blue. Windows' own window colour may be a grey that does not show on a card.
        public static Brush Accent => new SolidColorBrush(Menu.Dark ? Color.FromRgb(0x0A, 0x84, 0xFF) : Color.FromRgb(0x00, 0x7A, 0xFF));

        public static void Glass(Border b, byte alpha = 0xF0)
        {
            b.Background = new SolidColorBrush(Menu.Dark ? Color.FromArgb(alpha, 0x2C, 0x2C, 0x2E) : Color.FromArgb(alpha, 0xF6, 0xF6, 0xF7));
            b.BorderBrush = new LinearGradientBrush(Color.FromArgb(0x8C, 255, 255, 255), Color.FromArgb(Menu.Dark ? (byte)0x18 : (byte)0x40, 0, 0, 0), 90);
            b.BorderThickness = new Thickness(0.75);
        }

        /// An ordinary window of today's Windows: its colours, dark title bar and round corners.
        public static void Dress(Window w, string title)
        {
            w.Title = title;
            w.FontFamily = Text; w.FontSize = 13;
            w.Foreground = Ink; w.Background = Page;
            w.UseLayoutRounding = true;
            try { w.Icon = Imaging.CreateBitmapSourceFromHIcon(TrayIcons.AppIcon(32).Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); } catch { }
            bool dark = Menu.Dark;
            w.SourceInitialized += (s, e) => { var h = new WindowInteropHelper(w).Handle; Native.RoundCorners(h); Native.DarkFrame(h, dark); };
        }

        /// A clear window that floats over the others and never takes the keyboard on its own.
        public static void Float(Window w)
        {
            w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.AllowsTransparency = true; w.Background = Brushes.Transparent;
            w.ShowInTaskbar = false; w.ShowActivated = false; w.Topmost = true; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.FontFamily = Text; w.UseLayoutRounding = true;
            w.SourceInitialized += (s, e) => Native.ToolWindow(new WindowInteropHelper(w).Handle);
        }

        public static ControlTemplate Rounded(Type type, double radius)
        {
            var t = new ControlTemplate(type);
            var b = new FrameworkElementFactory(typeof(Border));
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            foreach (var (to, from) in new[] { (Border.BackgroundProperty, "Background"), (Border.BorderBrushProperty, "BorderBrush"), (Border.BorderThicknessProperty, "BorderThickness"), (Border.PaddingProperty, "Padding") })
                b.SetBinding(to, new System.Windows.Data.Binding(from) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var c = new FrameworkElementFactory(typeof(ContentPresenter));
            c.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            c.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            b.AppendChild(c);
            t.VisualTree = b;
            return t;
        }

        public static Button Button(string text, Action act, bool main = false)
        {
            var b = new Button
            {
                Content = text, MinWidth = 88, MinHeight = 32, Padding = new Thickness(14, 5, 14, 6), Margin = new Thickness(8, 0, 0, 0), Template = Rounded(typeof(Button), 6),
                Background = main ? new SolidColorBrush(Color.FromRgb(0xC8, 0x2A, 0x2A)) : Raised, Foreground = main ? Brushes.White : Ink, BorderBrush = Faint, BorderThickness = new Thickness(main ? 0 : 1),
                IsDefault = main, Cursor = Cursors.Hand,
            };
            b.Click += (s, e) => act();
            b.MouseEnter += (s, e) => b.Opacity = 0.88; b.MouseLeave += (s, e) => b.Opacity = 1;
            return b;
        }

        /// A square button with an icon of Windows' own and its name in a tip.
        public static Button Icon(string glyph, string name, Action act)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 16, Foreground = Ink }, Width = 36, Height = 36, Margin = new Thickness(2), Template = Rounded(typeof(Button), 6),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(2), ToolTip = name, Cursor = Cursors.Hand, Focusable = false,
            };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (s, e) => act();
            return b;
        }

        /// The working area of the screen under the pointer, in WPF's units there.
        public static (Rect area, double scale) Screen()
        {
            var (_, work, dpi) = Native.MonitorAtPointer();
            double k = dpi / 96.0;
            return (new Rect(work.Left / k, work.Top / k, (work.Right - work.Left) / k, (work.Bottom - work.Top) / k), k);
        }

        /// Puts a window in the middle of that screen, in its pixels, whatever screen WPF thought it was on.
        public static void Centre(Window w, double dx = 0, double dy = 0)
        {
            var h = new WindowInteropHelper(w).EnsureHandle();
            var (_, work, dpi) = Native.MonitorAtPointer();
            double k = dpi / 96.0;
            int cx = (int)(w.Width * k), cy = (int)(w.Height * k);
            Native.SetWindowPos(h, IntPtr.Zero, work.Left + (work.Right - work.Left - cx) / 2 + (int)(dx * k), work.Top + (work.Bottom - work.Top - cy) / 2 + (int)(dy * k), cx, cy, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }
}
