// Put back (Ctrl+Z), as on the Mac: what was taken down, pinned, sent to the Recycle Bin or saved to the desktop
// goes back where it was. Up to 20 steps, only while CliPeg runs. CliPeg's own copies wait in
// %LOCALAPPDATA%\CliPeg\Taken until then; they are deleted when their step is forgotten and when CliPeg closes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CliPeg.Strings;

namespace CliPeg
{
    /// Where the file of a card taken down is now.
    enum Place { Same, Kept, Bin, Moved, Copied }

    class Taken
    {
        public Item Item;
        public int Index;
        public bool Pinned, Pin;
        public string Was, Now;
        public Place Where;
        public DateTime Stamp;
    }

    static class Undo
    {
        const int Most = 20;
        static readonly List<List<Taken>> steps = new List<List<Taken>>();
        static List<Taken> open;

        public static bool Any => steps.Count > 0;
        public static string Folder => Path.Combine(App.Home, "Taken");

        /// Everything done inside is one step.
        public static void Together(Action act)
        {
            if (open != null) { act(); return; }
            open = new List<Taken>();
            try { act(); }
            finally { var done = open; open = null; if (done.Count > 0) Push(done); }
        }

        public static void Remember(Taken t)
        {
            if (open != null) open.Add(t); else Push(new List<Taken> { t });
        }

        static void Push(List<Taken> step)
        {
            steps.Add(step);
            while (steps.Count > Most) { Forget(steps[0]); steps.RemoveAt(0); }
        }

        static void Forget(List<Taken> step)
        {
            foreach (var t in step.Where(t => t.Where == Place.Kept)) Line.Delete(t.Now);
        }

        /// Out of the Line folder, to wait. Null when another program holds it: it stays, and goes at the next start.
        public static string PutAway(string path)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var to = Optimiser.Unique(Path.Combine(Folder, Path.GetFileName(path)));
                File.Move(path, to);
                return to;
            }
            catch (Exception e)
            {
                Log.Write("take down", e.Message);
                Line.LeaveForLater(path);
                return null;
            }
        }

        /// Nothing more to put back: the waiting copies go.
        public static void Empty()
        {
            steps.Clear();
            try { if (Directory.Exists(Folder)) foreach (var f in Directory.GetFiles(Folder)) try { File.Delete(f); } catch (Exception e) { Log.Write("discard", e.Message); } }
            catch (Exception e) { Log.Write("discard", e.Message); }
        }

        /// The last step undone. False when there was nothing to undo or none of it could come back.
        public static bool PutBack()
        {
            if (steps.Count == 0) return false;
            var step = steps[steps.Count - 1];
            steps.RemoveAt(steps.Count - 1);
            var back = new List<Item>();
            int lost = 0;
            // The last one taken down goes back first, so each finds its place.
            foreach (var t in step.AsEnumerable().Reverse())
            {
                var i = t.Item;
                if (t.Pin)
                {
                    if (!Line.Items.Remove(i)) { lost++; continue; }
                    i.Pinned = t.Pinned;
                    Line.Items.Insert(Math.Min(t.Index, Line.Items.Count), i);
                    back.Add(i);
                    continue;
                }
                if (Line.Items.Contains(i)) continue;
                string at = null;
                try { at = Restore(t); } catch (Exception e) { Log.Write("put back", e.Message); }
                // A file from elsewhere that is gone meanwhile comes back as a card marked Deleted.
                if (i.HasPath && at == null && !(i.Waits && t.Where == Place.Same)) { lost++; continue; }
                if (at != null && i.HasPath)
                {
                    var there = Line.Find(at);
                    if (there != null) { back.Add(there); continue; }
                    if (!string.Equals(at, t.Was, StringComparison.OrdinalIgnoreCase)) Follow(t.Was, at);
                    i.Path = at;
                }
                i.Pinned = t.Pinned; i.Held = false; i.Compressing = false; i.Progress = null; i.Job = null;
                // Its time on the line ran out meanwhile: it starts again, or it would fall at once.
                if (Settings.S.KeepMinutes > 0 && DateTime.Now.Ticks - i.Added >= TimeSpan.FromMinutes(Settings.S.KeepMinutes).Ticks) i.Added = DateTime.Now.Ticks;
                Line.Items.Insert(Math.Min(t.Index, Line.Items.Count), i);
                back.Add(i);
            }
            if (lost > 0) App.Say(F("%d could not be put back", lost) + "\n" + L("The Trash was emptied, or the file was moved."));
            if (back.Count > 0)
            {
                Line.KeepPinnedFirst();
                Line.Trim(back);
                Sound.Play(Sound.Kind.Hang);
            }
            Line.Touch();
            return back.Count > 0;
        }

        /// The file back where it was, or beside a newer one of the same name. Null when it is gone.
        static string Restore(Taken t)
        {
            var i = t.Item;
            if (!i.HasPath) return "";
            switch (t.Where)
            {
                case Place.Kept:
                case Place.Moved:
                {
                    if (!File.Exists(t.Now)) return null;
                    Directory.CreateDirectory(Path.GetDirectoryName(t.Was));
                    var to = Optimiser.Unique(t.Was);
                    Optimiser.Expect(to);
                    File.Move(t.Now, to);
                    return to;
                }
                case Place.Bin:
                    Optimiser.Expect(t.Was);
                    return RecycleBin.Restore(t.Was);
                case Place.Copied:
                    // Only the copy made here goes, not a file saved over it since.
                    if (File.Exists(t.Now) && File.GetLastWriteTimeUtc(t.Now) == t.Stamp && Optimiser.HasRecycleBin(t.Now)) Native.Recycle(t.Now);
                    return i.Exists ? t.Was : null;
                default:
                    return i.Exists ? t.Was : null;
            }
        }

        /// It came back under another name: earlier steps look for it there.
        static void Follow(string was, string now)
        {
            foreach (var t in steps.SelectMany(s => s).Where(t => string.Equals(t.Was, was, StringComparison.OrdinalIgnoreCase))) t.Was = now;
        }
    }

    /// Brings a file back from the Recycle Bin. Windows keeps each as $R<name> with $I<name> beside it,
    /// which says where it was.
    static class RecycleBin
    {
        public static string Restore(string was)
        {
            var full = Path.GetFullPath(was);
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            var bin = Path.Combine(Path.GetPathRoot(full), "$Recycle.Bin", sid);
            if (!Directory.Exists(bin)) return null;
            string info = null; long newest = long.MinValue;
            foreach (var f in Directory.GetFiles(bin, "$I*"))
            {
                try
                {
                    if (Read(File.ReadAllBytes(f), out var from, out var when) && when >= newest && string.Equals(from, full, StringComparison.OrdinalIgnoreCase)) { info = f; newest = when; }
                }
                catch { }
            }
            if (info == null) return null;
            var data = Path.Combine(bin, "$R" + Path.GetFileName(info).Substring(2));
            string to;
            if (Directory.Exists(data)) { to = full; if (Directory.Exists(to)) return null; Directory.Move(data, to); }
            else if (File.Exists(data)) { to = Optimiser.Unique(full); File.Move(data, to); }
            else return null;
            try { File.Delete(info); } catch { }
            Native.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            return to;
        }

        /// Version 1 (before Windows 10) has room for 260 letters; version 2 says how many.
        public static bool Read(byte[] b, out string from, out long when)
        {
            from = null; when = 0;
            if (b.Length < 28) return false;
            long version = BitConverter.ToInt64(b, 0);
            when = BitConverter.ToInt64(b, 16);
            int at = version == 2 ? 28 : 24, letters = version == 2 ? BitConverter.ToInt32(b, 24) : 260;
            if (letters <= 0 || letters > 40000) return false;
            from = System.Text.Encoding.Unicode.GetString(b, at, Math.Min(letters * 2, b.Length - at));
            int end = from.IndexOf('\0');
            if (end >= 0) from = from.Substring(0, end);
            return from.Length > 0;
        }
    }
}
