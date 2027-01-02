using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Saves;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>A file of the savegame folder, as a list shows it.</summary>
    /// <param name="Title">What the player typed in the journal; empty when they typed nothing.</param>
    /// <param name="Problem">Why it is no saved game that can be opened, else null.</param>
    public sealed record SaveEntry(string Path, int Number, string Title, int Map, DateTime Written, string Problem);

    /// <summary>The saved games of a game folder: finding, opening and writing them, and what their faults are in words.</summary>
    public static class SaveFiles
    {
        static readonly Regex Name = new(@"^u9game(\d+)\.sav$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The savegame folder (any case); null when there is none.</summary>
        public static string FolderOf(string gameRoot) =>
            Directory.Exists(gameRoot) ? Directory.EnumerateDirectories(gameRoot).FirstOrDefault(d => Path.GetFileName(d).Equals("savegame", StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>The saved games the journal lists, the newest first. Only the beginning of each file is read.</summary>
        public static List<SaveEntry> List(string folder)
        {
            var list = new List<SaveEntry>();
            if (folder == null || !Directory.Exists(folder)) return list;
            foreach (string f in Directory.EnumerateFiles(folder))
            {
                var m = Name.Match(Path.GetFileName(f));
                if (!m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) continue;
                var when = File.GetLastWriteTime(f);
                try { var (title, map) = Head(f); list.Add(new SaveEntry(f, n, title, map, when, null)); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { list.Add(new SaveEntry(f, n, "", -1, when, e.Message)); }
            }
            return list.OrderByDescending(s => s.Written).ThenByDescending(s => s.Number).ToList();
        }

        static (string Title, int Map) Head(string path)
        {
            using var r = new BinaryReader(File.OpenRead(path), Encoding.Latin1);
            string Text()
            {
                int n = r.ReadInt32();
                if (n is < 0 or > 65536) throw new InvalidDataException("The saved game is damaged.");
                var b = r.ReadBytes(n);
                if (b.Length < n) throw new InvalidDataException("The saved game is cut short.");
                return Encoding.Latin1.GetString(b).TrimEnd('\0');
            }
            if (Encoding.ASCII.GetString(r.ReadBytes(6)) != "U9:008") throw new InvalidDataException("This is not a saved game of Ultima IX.");
            string name = Text(), description = Text();
            var head = r.ReadBytes(52);
            if (head.Length < 52) throw new InvalidDataException("The saved game is cut short.");
            return (TitleOf(name, description), BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(40)));
        }

        static string TitleOf(string name, string description) => description.Length > 0 ? description : name;
        public static string TitleOf(SavedGame g) => TitleOf(g.Name, g.Description);

        /// <summary>The next number the journal has no saved game for: one above the highest.</summary>
        public static string NextPath(string folder) => Path.Combine(folder, $"u9game{List(folder).Select(s => s.Number).DefaultIfEmpty(-1).Max() + 1}.sav");

        /// <summary>
        /// Gives a saved game what the faults Blow and Seat are found and repaired with: the game's animations and types. False
        /// when the folder has no animations, so that blows about to land are not looked for.
        /// </summary>
        public static bool Attach(SavedGame g, string gameRoot)
        {
            string file = gameRoot == null ? null : GamePaths.Find(gameRoot, "static/anim.flx");
            if (file == null) return false;
            if (GamePaths.Find(gameRoot, "static/types.dat") is string typeFile)
            {
                var types = TypeTable.Load(typeFile);
                g.ClassOf = t => t >= 0 && t < types.Count ? types[t].Usecode : 0;
            }
            var read = new Dictionary<int, ModelAnimation>();
            g.Animations = n =>
            {
                if (read.TryGetValue(n, out var a)) return a;
                using var flx = FlxArchive.Open(file);
                try { a = n < flx.Count && flx.Read(n) is { Length: > 40 } r ? ModelAnimation.Read(r) : null; }
                catch (InvalidDataException) { a = null; }
                return read[n] = a;
            };
            return true;
        }

        /// <summary>A fault in words: when it was saved, and what comes of it.</summary>
        public static string Describe(SavedGame g, SaveFault f) => f switch
        {
            SaveFault.SerpentVenom => "saved while silver serpent venom worked: the game crashes when it loads this",
            SaveFault.ArmorFade => "saved just after a white potion (Infernal Armor): the game crashes when it loads this",
            SaveFault.Armageddon => "saved while Armageddon was being cast: the game crashes when it loads this",
            SaveFault.Blow => "saved in a fight just before a blow lands: the game crashes, or may crash, when it loads this",
            SaveFault.WardrobeDoors => "saved while the doors of a wardrobe swung: the game crashes when it loads this",
            SaveFault.TimeStop => "saved during Time Stop: after loading the world may stand still, and the next Time Stop crashes the game",
            SaveFault.Seat => "saved on the way to a chair or bed, or on it: the Avatar does not move as they should, for good",
            SaveFault.Invulnerable => "the Avatar takes no damage, for good (saved just after a purple potion, or a cheat)",
            SaveFault.Invisible => "the Avatar is invisible without a spell that would end it",
            SaveFault.CameraFlight => "saved while the camera flew by itself: may crash, or leave the interface hidden",
            SaveFault.InvisibilityRunning => "saved while an invisibility spell worked: it may never end after loading",
            SaveFault.PoisonEdge => g.PoisonStopsLoading ? "saved while poisoned: the game cannot load this" : "saved while poisoned: it loads, but the green edge of the screen is wrong",
            SaveFault.UsedDoor => "the door that moved the Avatar to another map is still there, and would take them away again",
            SaveFault.WaitingDoor => "a door is there to take the Avatar to another map, at once if they stand at it: as it should be after moving them, until they have gone. Take it out if they are to stay",
            SaveFault.WizardEye => "saved while the Wizard Eye flew: the mouse does nothing in the world",
            SaveFault.ShipUnderWay => "a ship is under way: loading hands it to the player. Leave this if the Avatar was steering it",
            _ => f.ToString(),
        };

        /// <summary>Takes faults out; returns what is to be known about it afterwards, a sentence each.</summary>
        public static List<string> Repair(SavedGame g, IEnumerable<SaveFault> faults)
        {
            var list = faults.ToList();
            foreach (var f in list) g.Repair(f);
            var notes = new List<string>();
            if (list.Contains(SaveFault.Seat)) notes.Add(g.SeatFreed ? "The chair or bed is free again." : "The chair or bed may stay marked as in use, which nobody can sit or lie on; use another one.");
            if (list.Contains(SaveFault.CameraFlight)) notes.Add("The scene the camera was flying for is over; what it would have started at its end does not happen.");
            return notes;
        }
    }

    /// <summary>
    /// One saved game being changed: undo and redo, and writing it. The file as it was always stays beside the changed one, under
    /// a name the game does not list; saves are written over by the game itself, so each writing keeps a copy of its own.
    /// </summary>
    public sealed partial class SaveEditing
    {
        sealed record State(byte[] Bytes, string Bound);

        const int Steps = 40;           // 2 to 5 MB each
        readonly string gameRoot;
        readonly List<State> undo = new(), redo = new();
        State now;
        byte[] saved;
        (long Length, DateTime Written) onDisk;

        public string Path { get; private set; }
        public SavedGame Game { get; private set; }
        /// <summary>Whether blows about to land can be found: the game's folder has its animations.</summary>
        public bool LooksForBlows { get; private set; }
        /// <summary>Where the Avatar goes at the first step after loading; null when they stay.</summary>
        public string Bound => now.Bound;
        public bool HasChanges { get; private set; }
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        SaveEditing(string path, string root) { Path = path; gameRoot = root; }

        /// <param name="gameRoot">The game's folder; null when there is none, then nobody can be sent to another map.</param>
        public static SaveEditing Open(string path, string gameRoot)
        {
            var e = new SaveEditing(path, gameRoot);
            e.onDisk = Stamp(path);
            e.saved = File.ReadAllBytes(path);
            e.Show(new State(e.saved, null));
            return e;
        }

        static (long, DateTime) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc); }

        void Show(State s)
        {
            var g = SavedGame.Read(s.Bytes);
            LooksForBlows = SaveFiles.Attach(g, gameRoot);
            Game = g;
            now = s;
            HasChanges = !s.Bytes.AsSpan().SequenceEqual(saved);
        }

        /// <summary>One change as one undo step. When it cannot be done, everything is as before and the reason is thrown.</summary>
        public void Do(Action<SavedGame> change) => Do(g => { change(g); return now.Bound; });

        void Do(Func<SavedGame, string> change)
        {
            State next;
            try
            {
                string bound = change(Game);
                next = new State(Game.ToBytes(), bound);
                if (next.Bytes.AsSpan().SequenceEqual(now.Bytes)) return;
                var before = now;
                Show(next);                 // reads it again, so nothing is kept that could not be opened
                undo.Add(before);
            }
            catch { Show(now); throw; }
            if (undo.Count > Steps) undo.RemoveAt(0);
            redo.Clear();
        }

        public void Undo() => Step(undo, redo);
        public void Redo() => Step(redo, undo);

        void Step(List<State> from, List<State> to)
        {
            if (from.Count == 0) return;
            to.Add(now);
            var s = from[^1];
            from.RemoveAt(from.Count - 1);
            Show(s);
        }

        public List<string> Repair(IEnumerable<SaveFault> faults)
        {
            List<string> notes = null;
            Do(g => { notes = SaveFiles.Repair(g, faults); });
            return notes;
        }

        /// <summary>
        /// Puts the Avatar elsewhere, in points (z in object units; not used for another map). On another map that is the arrival of a
        /// door, the nearest to the place asked for, where the game takes them at the first step. Returns what will happen.
        /// </summary>
        public string Move(int map, double x, double row, int z)
        {
            string said = null;
            Do(g =>
            {
                if (map == g.Map)
                {
                    if (now.Bound != null) throw new InvalidOperationException("The Avatar is about to go to another map. Undo that first.");
                    g.MoveAvatar((int)Math.Round(x * 128), (int)Math.Round(row * 128), z);
                    said = string.Create(CultureInfo.InvariantCulture, $"The Avatar stands at x {x:0.0}, row {row:0.0}, z {z}.");
                    return null;
                }
                if (gameRoot == null) throw new InvalidOperationException("Another map needs the game's folder: open it first.");
                var at = SaveDoors.SendTo(g, gameRoot, map, x, row);
                string bound = string.Create(CultureInfo.InvariantCulture, $"map {map}, x {at.PointX:0.0}, row {at.PointRow:0.0}");
                said = $"At the first step after loading, the Avatar goes to {bound}: the arrival of a door nearest to the place asked for. Save there, then repair that saved game here: it takes the used door away.";
                return bound;
            });
            return said;
        }

        /// <summary>Writes over the file it came from. The file as it was is kept beside it; returns that copy's path.</summary>
        public string Save()
        {
            if (!File.Exists(Path)) throw new InvalidOperationException("The file is not there any more. Save it as a new one instead.");
            if (Stamp(Path) != onDisk) throw new InvalidOperationException("The file has changed since it was opened, perhaps by the game. Save this as a new one instead, or open it again.");
            string copy = null;
            for (int n = 1; copy == null; n++)
            {
                string c = $"{Path}.before-edit-{n}";
                if (!File.Exists(c)) copy = c;
            }
            string part = copy + ".part";
            try { File.Copy(Path, part, true); File.Move(part, copy); }
            catch { U9.Formats.SafeFile.Drop(part); throw; }
            SafeFiles.Write(Path, now.Bytes);
            Written();
            return copy;
        }

        /// <summary>Writes a new file, never over another one, and goes on with that.</summary>
        public void SaveAsNew(string path)
        {
            U9.Formats.SafeFile.WriteNew(path, now.Bytes);
            Path = path;
            Written();
        }

        void Written()
        {
            saved = now.Bytes;
            onDisk = Stamp(Path);
            HasChanges = false;
        }

        /// <summary>
        /// The picture the journal shows, or null: some saved games have none or an empty one, and its colours are in the game's
        /// static/ankh.pal. It is laid out as a frame of bitmap16.flx, but a byte a pixel: numbers of that palette.
        /// </summary>
        public BitmapFrame Picture()
        {
            var p = Game.Picture;
            if (p.Length < Pixels + Wide * High || p.AsSpan(Pixels).IndexOfAnyExcept((byte)0) < 0) return null;
            if (BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(28)) != Wide || BinaryPrimitives.ReadInt32LittleEndian(p.AsSpan(32)) != High) return null;
            if (gameRoot == null || GamePaths.Find(gameRoot, "static/ankh.pal") is not { } file) return null;
            var palette = File.ReadAllBytes(file);
            if (palette.Length < 1024) return null;
            var rgba = new byte[Wide * High * 4];
            for (int i = 0; i < Wide * High; i++)
            {
                palette.AsSpan(4 * p[Pixels + i], 3).CopyTo(rgba.AsSpan(4 * i));
                rgba[4 * i + 3] = 255;
            }
            return new BitmapFrame { Width = Wide, Height = High, Rgba = rgba };
        }

        // a head of 24 bytes, one of 20 for the frame, and the offsets of the rows, which follow each other
        const int Wide = 256, High = 128, Pixels = 24 + 20 + 4 * High;
    }
}
