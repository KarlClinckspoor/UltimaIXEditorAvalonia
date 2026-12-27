using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>Where and when a new game begins: the map, the place in object units, and the minute of the day.</summary>
    public readonly record struct StartPlace(int Map, float X, float Y, float Z, int Minute)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"map {Map} at ({X / 128:0.0}, {Y / 128:0.0}) z {Z:0}, {Minute / 60:00}:{Minute % 60:00}");
    }

    /// <summary>
    /// The start of a new game. u9.exe sets it in code before it looks for a saved game (0x51EBCD to 0x51EBFD), so five numbers
    /// there are changed, as patches kept with the combat ones in u9.exe.patches.json. Saved games go on as always.
    /// </summary>
    public static class NewGameStart
    {
        // file offsets of the numbers, and the instruction bytes before each
        const int X = 0x11DFD0, Y = 0x11DFD7, Z = 0x11DFDE, Map = 0x11DFF3, Clock = 0x11DFFA;
        static readonly (int At, string Before)[] Code = { (X, "C74320"), (Y, "C74324"), (Z, "C74328"), (Map, "C7433C"), (Clock, "C7434C") };
        /// <summary>The game's clock runs 9000 a minute of its day.</summary>
        const int Minute = 9000;

        public static bool IsStart(ExePatch p) => Code.Any(c => c.At == p.Offset && p.New.Length == 4);

        static bool Fits(byte[] exe) => Code.All(c => c.At + 4 <= exe.Length && exe.AsSpan(c.At - 3, 3).SequenceEqual(Convert.FromHexString(c.Before)));

        /// <summary>The start in a program's bytes; null when it is not the version known here (1.19f, GOG).</summary>
        public static StartPlace? In(byte[] exe)
        {
            if (!Fits(exe)) return null;
            float F(int at) => BinaryPrimitives.ReadSingleLittleEndian(exe.AsSpan(at));
            return new StartPlace(BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(Map)), F(X), F(Y), F(Z), BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(Clock)) / Minute);
        }

        /// <summary>A game folder's start, with the pending changes; Changed says whether it is another than the game's own.</summary>
        public static (StartPlace Place, bool Changed)? Of(string gameRoot)
        {
            if (GamePaths.FindExe(gameRoot) is not string path) return null;
            var exe = File.ReadAllBytes(path);
            if (In(exe) is not { } own) return null;
            var patches = ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), exe)?.Where(IsStart).ToList();
            if (patches == null || patches.Count == 0) return (own, false);
            foreach (var p in patches) p.New.CopyTo(exe, p.Offset);
            return (In(exe).Value, true);
        }

        /// <summary>Lets new games begin there; null puts the game's own start back. Written at once; the other patches stay.</summary>
        public static void Set(string gameRoot, StartPlace? place)
        {
            string path = GamePaths.FindExe(gameRoot) ?? throw new InvalidOperationException("There is no u9.exe in the game folder.");
            var exe = File.ReadAllBytes(path);
            if (In(exe) is not { } own) throw new InvalidOperationException("This u9.exe is not version 1.19f, the only one whose start the editor can change.");
            var patches = (ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), exe) ?? new List<ExePatch>()).Where(p => !IsStart(p)).ToList();
            if (place is { } s)
            {
                if (s.Map is < 1 or > GamePaths.LastMap) throw new InvalidOperationException($"A game starts on a map from 1 to {GamePaths.LastMap}.");
                if (s.Minute is < 0 or > 1439) throw new InvalidOperationException("The time is 0:00 to 23:59.");
                void Put(int at, byte[] value, string note)
                {
                    var old = exe.AsSpan(at, 4).ToArray();
                    if (!old.AsSpan().SequenceEqual(value)) patches.Add(new ExePatch { Offset = at, Old = old, New = value, Note = note });
                }
                byte[] I(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); return b; }
                byte[] F(float v) { var b = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(b, v); return b; }
                Put(Map, I(s.Map), $"New game: map {own.Map} -> {s.Map}");
                Put(X, F(s.X), string.Create(CultureInfo.InvariantCulture, $"New game: x {own.X:0} -> {s.X:0}"));
                Put(Y, F(s.Y), string.Create(CultureInfo.InvariantCulture, $"New game: y {own.Y:0} -> {s.Y:0}"));
                Put(Z, F(s.Z), string.Create(CultureInfo.InvariantCulture, $"New game: z {own.Z:0} -> {s.Z:0}"));
                Put(Clock, I(s.Minute * Minute), $"New game: time {own.Minute / 60}:{own.Minute % 60:00} -> {s.Minute / 60}:{s.Minute % 60:00}");
            }
            ExePatchFile.Save(ExePatchFile.PathIn(gameRoot), FileId.Of(exe), patches);
        }

        /// <summary>The start as named numbers for the port's text mods (tables/settings.txt); null when it is the program's own.</summary>
        public static string Settings(byte[] original, byte[] image)
        {
            if (In(original) is not { } own || In(image) is not { } s || s == own) return null;
            return new StringBuilder(TextMod.Header + "\nname | value\n").Append(CultureInfo.InvariantCulture,
                $"start_map | {s.Map}\nstart_x | {s.X:0.###}\nstart_y | {s.Y:0.###}\nstart_z | {s.Z:0.###}\nstart_time | {s.Minute}\n").ToString();
        }

        /// <summary>Takes the start of one image over into another, so that only other differences are left.</summary>
        internal static void Copy(byte[] from, byte[] to) { if (Fits(from) && Fits(to)) foreach (var (at, _) in Code) from.AsSpan(at, 4).CopyTo(to.AsSpan(at)); }
    }
}
