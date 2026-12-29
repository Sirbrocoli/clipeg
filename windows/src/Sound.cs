// The two small sounds of the line, as on the Mac: a tick when something hangs, a soft drop when it is taken down.
// Made here, so there is no sound file to carry.
using System;
using System.IO;
using System.Media;
using System.Threading;

namespace CliPeg
{
    static class Sound
    {
        public enum Kind { Hang, Fall }
        static readonly Lazy<byte[]> hang = new Lazy<byte[]>(() => Tone(0.09, t => 1900, 45, 0.16));
        static readonly Lazy<byte[]> fall = new Lazy<byte[]>(() => Tone(0.11, t => 520 - 2600 * t, 38, 0.18));
        /// Off in the self-test.
        public static bool Muted;

        public static void Play(Kind kind)
        {
            if (Muted || !Settings.S.Sounds) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                // No sound device: nothing to say.
                try { using (var p = new SoundPlayer(new MemoryStream(kind == Kind.Hang ? hang.Value : fall.Value))) p.PlaySync(); }
                catch (Exception e) { Log.Write("sound", e.Message); }
            });
        }

        /// A tone that dies away, as a 16-bit mono WAV.
        public static byte[] Tone(double seconds, Func<double, double> pitch, double decay, double volume)
        {
            const int rate = 44100;
            int n = (int)(seconds * rate);
            using (var m = new MemoryStream())
            using (var w = new BinaryWriter(m))
            {
                w.Write(0x46464952); w.Write(36 + n * 2); w.Write(0x45564157);            // RIFF, WAVE
                w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)1);  // fmt, PCM, mono
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(0x61746164); w.Write(n * 2);                                      // data
                double phase = 0;
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / rate;
                    phase += 2 * Math.PI * pitch(t) / rate;
                    double rise = Math.Min(1, t / 0.002), end = Math.Min(1, (seconds - t) / 0.01);
                    w.Write((short)(Math.Sin(phase) * Math.Exp(-decay * t) * rise * end * volume * short.MaxValue));
                }
                w.Flush();
                return m.ToArray();
            }
        }
    }
}
