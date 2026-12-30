using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Combat;
using U9.Formats.Text;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// Text mods, for the mod-friendly Linux port (and its glide2x.dll): a folder in the game's mods/ with tables/*.txt and
    /// texts/*.txt that name only what changes. The loader puts them over the program in memory, so they work with u9.exe
    /// and with the rebuilt program. They hold tables of u9.exe and spoken lines; maps, models, scripts and the like are
    /// files of the game, which a .u9mod changes.
    /// </summary>
    public static class TextMod
    {
        /// <summary>First line of every file written here: only such files are ever replaced.</summary>
        public const string Header = "# Written by the U9 Editor";

        enum Cell { I32, U8, F32 }
        sealed record Table(string Name, int Offset, int Rows, int Size, params (string Name, int At, Cell Kind)[] Columns);

        // the columns the combat window can change; the names are the port's
        static readonly Table[] Tables =
        {
            new("weapons", CombatTables.WeaponT1, CombatTables.WeaponT1Count, CombatTables.WeaponSize, ("min", 8, Cell.I32), ("max", 12, Cell.I32), ("reach", 16, Cell.F32), ("radius", 20, Cell.F32)),
            new("weapons_bloody", CombatTables.WeaponT2, CombatTables.WeaponT2Count, CombatTables.WeaponSize, ("min", 8, Cell.I32), ("max", 12, Cell.I32), ("reach", 16, Cell.F32), ("radius", 20, Cell.F32)),
            new("attack_modes", CombatTables.AttackModes, 53, CombatTables.AttackModeSize, ("damage", 12, Cell.I32)),
            new("armor", CombatTables.Armour, CombatTables.ArmourCount, CombatTables.ArmourSize, ("min", 12, Cell.U8), ("max", 13, Cell.U8)),
            new("natural_attacks", CombatTables.Natural, CombatTables.NaturalCount, CombatTables.NaturalSize, ("min", 0, Cell.I32), ("max", 4, Cell.I32), ("reach", 8, Cell.F32), ("radius", 12, Cell.F32), ("damage", 16, Cell.I32)),
        };

        /// <summary>The changed rows of u9.exe's tables as files (name without folder, content).</summary>
        public static List<(string Name, string Content)> CombatFiles(byte[] original, byte[] image)
        {
            var files = new List<(string, string)>();
            foreach (var t in Tables)
            {
                bool Differs(int at, int size) => !original.AsSpan(at, size).SequenceEqual(image.AsSpan(at, size));
                static int Size(Cell k) => k == Cell.U8 ? 1 : 4;
                var columns = t.Columns.Where(c => Enumerable.Range(0, t.Rows).Any(r => Differs(t.Offset + r * t.Size + c.At, Size(c.Kind)))).ToList();
                if (columns.Count == 0) continue;
                var s = new StringBuilder(Header + "\n");
                s.Append("row | ").AppendJoin(" | ", columns.Select(c => c.Name)).Append('\n');
                for (int r = 0; r < t.Rows; r++)
                {
                    int row = t.Offset + r * t.Size;
                    if (!columns.Any(c => Differs(row + c.At, Size(c.Kind)))) continue;
                    s.Append(r.ToString(CultureInfo.InvariantCulture)).Append(" | ").AppendJoin(" | ", columns.Select(c => Value(image, row + c.At, c.Kind))).Append('\n');
                }
                files.Add((t.Name + ".txt", s.ToString()));
            }
            return files;
        }

        static string Value(byte[] image, int at, Cell kind) => kind switch
        {
            Cell.U8 => image[at].ToString(CultureInfo.InvariantCulture),
            Cell.F32 => BinaryPrimitives.ReadSingleLittleEndian(image.AsSpan(at)).ToString("0.#########", CultureInfo.InvariantCulture),
            _ => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at)).ToString(CultureInfo.InvariantCulture),
        };

        /// <summary>Whether the program has changes outside those tables (the damage multipliers, which it builds in code). The PE header does not count.</summary>
        public static bool OtherChanges(byte[] original, byte[] image)
        {
            if (original.Length != image.Length) return true;
            var a = (byte[])original.Clone();
            foreach (var t in Tables)
                for (int r = 0; r < t.Rows; r++)
                    foreach (var c in t.Columns)
                    {
                        int at = t.Offset + r * t.Size + c.At, n = c.Kind == Cell.U8 ? 1 : 4;
                        image.AsSpan(at, n).CopyTo(a.AsSpan(at));
                    }
            NewGameStart.Copy(image, a);
            NewGameItems.Copy(image, a);
            const int header = 0x400;
            return !a.AsSpan(header).SequenceEqual(image.AsSpan(header));
        }

        /// <summary>The lines that differ, by their number in text.flx; null for none.</summary>
        public static string TextFile(TextTable original, TextTable edited)
        {
            var s = new StringBuilder(Header + "\n# line: the number in text.flx; text: what the player reads (\\n is a new line)\n");
            int n = 0;
            for (int i = 0; i < edited.Count; i++)
            {
                if (edited[i] == null || edited[i] == original[i]) continue;
                s.Append(CultureInfo.InvariantCulture, $"\nline {i}\ntext {edited[i].Replace("\r", "").Replace("\n", "\\n")}\n");
                n++;
            }
            return n == 0 ? null : s.ToString();
        }

        public sealed record Result(List<string> Written, List<string> LeftOut);

        /// <summary>
        /// Writes the folder's saved combat and dialogue changes into a mod folder. Files there that the editor did not write
        /// are not touched: it refuses instead. LeftOut says what a text mod cannot carry.
        /// </summary>
        public static Result Export(string gameRoot, string modFolder)
        {
            var files = new List<(string Path, string Content)>();
            var left = new List<string>();
            string exe = GamePaths.FindExe(gameRoot);
            if (exe != null)
            {
                var original = File.ReadAllBytes(exe);
                if (ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), original) is { } patches)
                {
                    var image = (byte[])original.Clone();
                    ExePatches.Apply(image, patches);
                    files.AddRange(CombatFiles(original, image).Select(f => (Path.Combine("tables", f.Name), f.Content)));
                    if (NewGameStart.Settings(original, image) is string start) files.Add((Path.Combine("tables", "settings.txt"), start));
                    if (OtherChanges(original, image)) left.Add("damage multipliers");
                    if (NewGameItems.In(image) is { Count: > 0 }) left.Add("what the Avatar has at the start");
                }
            }
            var changed = ModMaker.ChangedByEditor(gameRoot);
            foreach (var c in changed.Where(c => c.Path.Equals("static/text.flx", StringComparison.OrdinalIgnoreCase)))
                if (TextFile(TextTable.Load(c.Original), TextTable.Load(c.Edited)) is string text) files.Add((Path.Combine("texts", "editor.txt"), text));
            if (ModMaker.NewMapFiles(gameRoot).Count > 0) left.Add("new maps (Export changes as mod carries those)");
            var others = changed.Where(c => !c.Path.Equals("static/text.flx", StringComparison.OrdinalIgnoreCase)).Select(c => Path.GetFileName(c.Edited)).ToList();
            if (others.Count > 0) left.Add($"{string.Join(", ", others)} (Export changes as mod carries those)");
            if (GamePaths.Find(gameRoot, "sound/speech.flx.orig") != null) left.Add("voices");
            if (files.Count == 0) return new Result(new List<string>(), left);

            foreach (var (path, _) in files)
                if (File.Exists(Path.Combine(modFolder, path)) && !IsOurs(Path.Combine(modFolder, path)))
                    throw new InvalidOperationException($"{Path.Combine(modFolder, path)} was not written by the editor. Choose another folder.");
            // what an earlier export wrote and this one does not is gone from the changes
            foreach (var sub in new[] { "tables", "texts" })
                if (Directory.Exists(Path.Combine(modFolder, sub)))
                    foreach (var f in Directory.EnumerateFiles(Path.Combine(modFolder, sub), "*.txt").Where(IsOurs).ToList()) File.Delete(f);
            var written = new List<string>();
            foreach (var (path, content) in files)
            {
                string to = Path.Combine(modFolder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                SafeFiles.WriteText(to, content);
                written.Add(to);
            }
            return new Result(written, left);
        }

        static bool IsOurs(string path) => File.ReadLines(path).FirstOrDefault() == Header;
    }
}
