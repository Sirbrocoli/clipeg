// What hangs on the line, kept in %LOCALAPPDATA%\CliPeg\line.json. Pictures taken from the clipboard are
// saved in %LOCALAPPDATA%\CliPeg\Line; screenshots Windows saved itself stay in their own folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliPeg
{
    class Item
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Type { get; set; } = "image";   // image, text, link, file (copied in File Explorer: it stays where it is)
        public string Path { get; set; }               // image: the file
        public string Text { get; set; }               // text: the note; link: the address
        public long Added { get; set; } = DateTime.Now.Ticks;
        public bool Pinned { get; set; }
        public bool Owned { get; set; }                // the file is CliPeg's own copy: it goes when taken down
        public bool Compressing { get; set; }
        /// How far a recording being compressed is, 0…1; not kept.
        [ScriptIgnore] public double? Progress { get; set; }
        /// The work compressing it now, so it can be stopped; not kept.
        [ScriptIgnore] public Job Job { get; set; }
        public Result Result { get; set; }
        public string Ocr { get; set; }                // words found in the picture, for searching
        public int Width { get; set; }
        public int Height { get; set; }


        public bool IsImage => Type == "image";
        /// When it was hung, as 261228.1534 (28 December 2026, 15:34), the same in every language.
        [ScriptIgnore] public string Stamp => new DateTime(Added).ToString("yyMMdd.HHmm", System.Globalization.CultureInfo.InvariantCulture);
        public bool IsFile => Type == "file";
        public bool HasPath => IsImage || IsFile;
        public bool Exists => !HasPath || File.Exists(Path) || Directory.Exists(Path);
        /// A file copied in from elsewhere that was deleted, renamed or moved after it was hung: its card stays,
        /// grey and marked Deleted, until it is taken down. A file on a drive that is not there now
        /// (a USB stick pulled out, a network share away) was not deleted, and is left as it is.
        [ScriptIgnore] public bool Gone
        {
            get
            {
                if (!IsFile || Owned || Exists) return false;
                try { var root = System.IO.Path.GetPathRoot(Path); return !string.IsNullOrEmpty(root) && Directory.Exists(root); }
                catch { return false; }
            }
        }
        /// Kept on the line though its file is not there: a file from elsewhere waits to be taken down by hand.
        [ScriptIgnore] public bool Waits => IsFile && !Owned;
        public string Name => HasPath ? System.IO.Path.GetFileName(Path.TrimEnd('\\')) : Text;
    }

    static class Line
    {
        public static readonly List<Item> Items = new List<Item>();
        public static event Action Changed;
        public static string Folder => System.IO.Path.Combine(App.Home, "Line");
        static string File => System.IO.Path.Combine(App.Home, "line.json");

        public static void Load()
        {
            try
            {
                if (ReadSaved(File, t => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Item>>(t), out var list, out SetAsideFile, out Frozen) && list != null)
                {
                    Items.AddRange(list.Where(i => i.Exists || i.Waits)); // a file from elsewhere stays, deleted or on a drive not there now
                    foreach (var i in Items) i.Compressing = false;
                    // Before 0.2.2 the newest hung on the left; now on the right, as on the Mac, pinned ones first.
                    if (!Settings.S.NewestRight) { Items.Reverse(); Settings.S.NewestRight = true; Settings.Save(); }
                    KeepPinnedFirst();
                }
            }
            catch (Exception e) { Log.Write("line", e); SetAsideFile = SetAside(File); }
            Trim();
            DeleteLeftCopies();
        }

        /// Where a line.json that could not be read was moved, so the next save does not write over it.
        public static string SetAsideFile;
        /// It could not be read nor moved, held open by another program: nothing is written over it this run.
        public static bool Frozen;

        /// Reads a saved file. False when it is there but cannot be read: empty, «null», broken, or held
        /// open by another program. Such a file is moved aside; when even that fails it is frozen,
        /// and the caller does not write to it until CliPeg starts again. True with null when there is none.
        public static bool ReadSaved<T>(string file, Func<string, T> parse, out T value, out string aside, out bool frozen) where T : class
        {
            value = null; aside = null; frozen = false;
            if (!System.IO.File.Exists(file)) return true;
            try
            {
                var text = System.IO.File.ReadAllText(file);
                value = string.IsNullOrWhiteSpace(text) ? null : parse(text);
                if (value != null) return true;
                Log.Write("saved", "empty: " + file);
            }
            catch (Exception e) { Log.Write("saved", e); }
            value = null;
            aside = SetAside(file);
            frozen = aside == null && System.IO.File.Exists(file);
            return false;
        }

        /// Moves a file CliPeg could not read out of the way, as name.bad-yyMMdd-HHmmss.json beside it.
        public static string SetAside(string file)
        {
            try
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(file) + ".bad-" + DateTime.Now.ToString("yyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                var to = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file), name + ".json");
                // Twice in the same second: the second gets a number, rather than failing.
                for (int n = 2; System.IO.File.Exists(to); n++) to = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file), name + "-" + n + ".json");
                System.IO.File.Move(file, to);
                return to;
            }
            catch (Exception e) { Log.Write("set aside", e); return null; }
        }

        public static void Save()
        {
            if (Frozen) return;
            try
            {
                var tmp = File + ".tmp";
                System.IO.File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(Items));
                if (System.IO.File.Exists(File)) System.IO.File.Replace(tmp, File, null); else System.IO.File.Move(tmp, File);
            }
            catch (Exception e)
            {
                // What hangs now would be gone after a restart: said once.
                App.Trouble("save-line", Strings.L("CliPeg could not save its records") + "\n" + Strings.L("The disk may be full. What you see now is unchanged."), "line: " + e);
            }
        }

        public static void Touch() { Save(); Changed?.Invoke(); }

        /// A recording's compressing moved on: only its badge changes, nothing is saved.
        public static event Action<Item> Progressed;
        public static void Progress(Item item, double fraction) { item.Progress = fraction; Progressed?.Invoke(item); }

        /// The newest hangs at the right end, as on the Mac. Pinned ones stay together at the left.
        public static void Hang(Item i)
        {
            Items.Add(i);
            Trim();
            Touch();
        }

        public static void KeepPinnedFirst()
        {
            var pinned = Items.Where(x => x.Pinned).ToList();
            if (Items.Take(pinned.Count).SequenceEqual(pinned)) return;
            var rest = Items.Where(x => !x.Pinned).ToList();
            Items.Clear(); Items.AddRange(pinned); Items.AddRange(rest);
        }

        public static void SetPinned(Item i, bool pinned)
        {
            i.Pinned = pinned;
            // Pinned, it joins the right end of the pinned ones; unpinned, the left end of the rest.
            Items.Remove(i);
            int at = Items.Count(x => x.Pinned);
            Items.Insert(at, i);
            Touch();
        }

        // ---------- Reordering ----------
        // The order before a card was dragged over the line, to go back to if it is not dropped there.
        static List<Item> before;
        public static bool Reordering => before != null;

        /// While a card is dragged over the line the others make room: `slot` is the place it would take,
        /// counted from the left. The cards in `group` move together in their order. Saved only when dropped.
        public static void Reorder(Item anchor, List<Item> group, int slot)
        {
            if (before == null) before = Items.ToList();
            var rest = Items.Where(i => !group.Contains(i)).ToList();
            int at = Math.Max(0, Math.Min(rest.Count, slot - Math.Max(0, group.IndexOf(anchor))));
            rest.InsertRange(at, group.Where(Items.Contains));
            if (rest.SequenceEqual(Items)) return;
            Items.Clear(); Items.AddRange(rest);
            Changed?.Invoke();
        }

        /// Dropped on the line: the new order stays. Anywhere else: it goes back, keeping cards that came meanwhile
        /// at the newest end and leaving out those that went.
        public static void EndReorder(bool keep)
        {
            if (before == null) return;
            var b = before; before = null;
            if (keep) { Touch(); return; }
            var back = Items.Where(i => !b.Contains(i)).Concat(b.Where(Items.Contains)).ToList();
            if (back.SequenceEqual(Items)) return;
            Items.Clear(); Items.AddRange(back);
            Changed?.Invoke();
        }

        /// Just before a card leaves the line, while it still hangs: the line lets it fall, as on the Mac.
        public static event Action<Item> Falling;

        /// CliPeg's own copy goes with its card. A file anywhere else (the Screenshots folder above all) is never touched.
        static void Discard(Item i)
        {
            if (!i.Owned || !i.IsImage || i.Path == null) return;
            if (!System.IO.Path.GetFullPath(i.Path).StartsWith(System.IO.Path.GetFullPath(Folder) + "\\", StringComparison.OrdinalIgnoreCase)) return;
            try { System.IO.File.Delete(i.Path); }
            catch (Exception e)
            {
                // Held open by another program: it stays private on disk until the next start tries again.
                Log.Write("discard", e.Message);
                try { System.IO.File.AppendAllText(LeftFile, i.Path + "\r\n"); } catch { }
            }
        }

        static string LeftFile => System.IO.Path.Combine(App.Home, "left-to-delete.txt");

        /// Copies that could not be deleted before: deleted now, unless they hang again.
        static void DeleteLeftCopies()
        {
            if (!System.IO.File.Exists(LeftFile)) return;
            try
            {
                var still = new List<string>();
                foreach (var p in System.IO.File.ReadAllLines(LeftFile).Where(x => x.Length > 0).Distinct())
                {
                    if (!System.IO.File.Exists(p) || Find(p) != null) continue;
                    try { System.IO.File.Delete(p); } catch (Exception e) { Log.Write("discard", e.Message); still.Add(p); }
                }
                if (still.Count == 0) System.IO.File.Delete(LeftFile); else System.IO.File.WriteAllLines(LeftFile, still);
            }
            catch (Exception e) { Log.Write("discard", e); }
        }

        /// A recording still being compressed stops and stays as it was.
        public static void StopCompressing(Item i) => i.Job?.Cancel();

        public static void TakeDown(Item i)
        {
            StopCompressing(i);
            Falling?.Invoke(i);
            Items.Remove(i);
            Discard(i);
            Touch();
        }

        public static void TakeDownAll()
        {
            foreach (var i in Items.Where(x => !x.Pinned).ToList()) { StopCompressing(i); Falling?.Invoke(i); Items.Remove(i); Discard(i); }
            Touch();
        }

        /// How many the line keeps when set to «as many as fit»: what the screen shows without scrolling.
        public static int FitCount = 12;

        /// The oldest go past the count and the days kept; pinned ones stay.
        public static void Trim()
        {
            int keep = Settings.S.Keep > 0 ? Settings.S.Keep : FitCount;
            var now = DateTime.Now.Ticks;
            int n = 0;
            // Counted from the newest, at the right: the oldest loose ones, at the left, go first.
            foreach (var i in Items.AsEnumerable().Reverse().ToList())
            {
                if (i.Pinned) continue;
                n++;
                bool old = Settings.S.KeepDays > 0 && now - i.Added > TimeSpan.FromDays(Settings.S.KeepDays).Ticks;
                if (n > keep || old || (!i.Exists && !i.Waits))
                {
                    StopCompressing(i);
                    if (i.Exists) Falling?.Invoke(i);
                    Items.Remove(i);
                    Discard(i);
                }
            }
        }

        public static Item Find(string path) =>
            Items.FirstOrDefault(i => i.HasPath && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
    }
}
