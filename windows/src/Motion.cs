// Movement as on the Mac: drawn once for each picture the screen shows, and springs instead of plain curves.
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CliPeg
{
    static class Motion
    {
        /// «Animation effects» in Windows' settings.
        public static bool On => SystemParameters.ClientAreaAnimation;

        /// Where a spring is after some seconds, from 0 to 1 and a little past it (SwiftUI's response and damping).
        public static double Spring(double t, double response, double damping)
        {
            double w = 2 * Math.PI / response, d = w * Math.Sqrt(1 - damping * damping);
            return 1 - Math.Exp(-damping * w * t) * (Math.Cos(d * t) + damping * w / d * Math.Sin(d * t));
        }

        /// Calls step with the milliseconds so far until it says it is finished, then done. A slow timer
        /// goes along: where the screen draws nothing (locked, or a remote one closed) it still ends.
        /// The answer stops it early, without done.
        public static Action Run(Dispatcher ui, Func<double, bool> step, Action done = null)
        {
            var clock = Stopwatch.StartNew();
            bool over = false;
            var spare = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromMilliseconds(60) };
            EventHandler frame = null;
            void Stop() { over = true; CompositionTarget.Rendering -= frame; spare.Stop(); }
            frame = (s, e) =>
            {
                if (over || !step(clock.Elapsed.TotalMilliseconds) || over) return;
                Stop();
                done?.Invoke();
            };
            spare.Tick += frame;
            CompositionTarget.Rendering += frame;
            spare.Start();
            return Stop;
        }
    }

    /// The Mac's spring for a card taking a new place (response 0.55, damping 0.78). No settings of its own:
    /// WPF copies easing functions and would lose them.
    class PlaceSpring : EasingFunctionBase
    {
        public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(0.95);
        public PlaceSpring() { EasingMode = EasingMode.EaseIn; }
        protected override double EaseInCore(double t) => t >= 1 ? 1 : Motion.Spring(t * Lasts.TotalSeconds, 0.55, 0.78);
        protected override Freezable CreateInstanceCore() => new PlaceSpring();
    }
}
