// «Change Shortcut…»: a small window that takes the next key combination pressed.
// Esc cancels; Delete or Backspace removes the shortcut.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using static CliPeg.Strings;

namespace CliPeg
{
    class ShortcutWindow : Window
    {
        public uint Mods, Key;
        readonly TextBlock keys = new TextBlock();

        public ShortcutWindow(uint mods, uint key)
        {
            Mods = mods; Key = key;
            Title = L("Change Shortcut");
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            bool dark = Menu.Dark;
            var fg = new SolidColorBrush(dark ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A));
            Background = new SolidColorBrush(dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3));
            Foreground = fg;
            var stack = new StackPanel { Margin = new Thickness(28, 22, 28, 24), MinWidth = 320 };
            stack.Children.Add(new TextBlock { Text = L("Press the new shortcut"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = fg });
            keys.Text = key == 0 ? L("None") : Controller.Keys(mods, key);
            keys.FontSize = 22; keys.Margin = new Thickness(0, 16, 0, 16); keys.Foreground = fg;
            stack.Children.Add(keys);
            stack.Children.Add(new TextBlock { Text = L("Escape cancels. Delete removes the shortcut."), FontSize = 12, Opacity = 0.7, Foreground = fg, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 });
            Content = stack;
            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.RoundCorners(h);
                Native.DarkFrame(h, dark);
                if (Native.Backdrop(h, 2)) { Background = Brushes.Transparent; HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent; }
            };
            PreviewKeyDown += Pressed;
        }

        void Pressed(object s, KeyEventArgs e)
        {
            e.Handled = true;
            var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (k == System.Windows.Input.Key.Escape) { DialogResult = false; return; }
            if (k == System.Windows.Input.Key.Delete || k == System.Windows.Input.Key.Back) { Key = 0; DialogResult = true; return; }
            if (k == System.Windows.Input.Key.LeftShift || k == System.Windows.Input.Key.RightShift || k == System.Windows.Input.Key.LeftCtrl || k == System.Windows.Input.Key.RightCtrl
                || k == System.Windows.Input.Key.LeftAlt || k == System.Windows.Input.Key.RightAlt || k == System.Windows.Input.Key.LWin || k == System.Windows.Input.Key.RWin) return;
            uint mods = 0;
            var m = Keyboard.Modifiers;
            if ((m & ModifierKeys.Control) != 0) mods |= Native.MOD_CONTROL;
            if ((m & ModifierKeys.Alt) != 0) mods |= Native.MOD_ALT;
            if ((m & ModifierKeys.Shift) != 0) mods |= Native.MOD_SHIFT;
            if ((m & ModifierKeys.Windows) != 0 || Keyboard.IsKeyDown(System.Windows.Input.Key.LWin) || Keyboard.IsKeyDown(System.Windows.Input.Key.RWin)) mods |= Native.MOD_WIN;
            if (mods == 0 || mods == Native.MOD_SHIFT) return; // a plain letter would be taken from every app
            Mods = mods; Key = (uint)KeyInterop.VirtualKeyFromKey(k);
            keys.Text = Controller.Keys(Mods, Key);
            DialogResult = true;
        }
    }
}
