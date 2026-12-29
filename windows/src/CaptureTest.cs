// 1.0.2: a see-through window like the line's is on the screen but not in a screenshot. Run by --selftest (Program.cs).
using System;
using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CliPeg
{
    static class CaptureTest
    {
        public static void Run(Action<bool, string> say)
        {
            if (!Native.CanLeaveOut) { say(true, "left out of screenshots: not offered on build " + Native.Build); return; }
            var win = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Topmost = true,
                ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 40, Top = 40, Width = 200, Height = 200, Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 0, 40)),
            };
            win.Show();
            try
            {
                var h = new WindowInteropHelper(win).Handle;
                Native.WindowRect(h, out var r);
                int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
                bool before = Red(x, y);
                bool on = Native.LeaveOutOfCaptures(h, true); bool hidden = !Red(x, y);
                bool off = Native.LeaveOutOfCaptures(h, false); bool back = Red(x, y);
                // Without the window in the first picture the screen cannot be captured here, and nothing is shown either way.
                say(before && on && hidden && off && back,
                    $"left out of screenshots: seen at first {before}, on {on} and gone {hidden}, off {off} and seen again {back}");
            }
            finally { win.Close(); }
        }

        static bool Red(int x, int y)
        {
            // Time for the window to be drawn and for the desktop to be put together again.
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (s, e) => { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
            using (var b = new Bitmap(1, 1))
            {
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(1, 1));
                var c = b.GetPixel(0, 0);
                return c.R > 230 && c.G < 30 && c.B > 20 && c.B < 60;
            }
        }
    }
}
