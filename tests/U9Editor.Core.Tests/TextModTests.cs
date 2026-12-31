using System;
using System.Buffers.Binary;
using System.IO;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Text;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Text mods for the mod-friendly port, from made-up files (no game files needed).</summary>
    public sealed class TextModTests : IDisposable
    {
        const int ExeSize = 4_593_152;
        readonly string top = Path.Combine(Path.GetTempPath(), "u9textmod-" + Guid.NewGuid().ToString("N"));
        string Game => Path.Combine(top, "game");
        string Mod => Path.Combine(top, "mods", "mine");

        public TextModTests()
        {
            foreach (var d in new[] { "static", "runtime" }) Directory.CreateDirectory(Path.Combine(Game, d));
            File.WriteAllBytes(Path.Combine(Game, "u9.exe"), new byte[ExeSize]);
        }

        public void Dispose() { try { Directory.Delete(top, true); } catch (IOException) { } }

        static byte[] Changed(Action<byte[]> edit) { var b = new byte[ExeSize]; edit(b); return b; }

        /// <summary>What the tables of version 1.19f are known by, in an otherwise empty program.</summary>
        static void Known(byte[] b)
        {
            foreach (var (at, value) in new[] { (CombatTables.WeaponT1, 1042), (CombatTables.WeaponT1 + 4, 1), (CombatTables.WeaponT2, 3780), (CombatTables.AttackModeCountAt, 53), (CombatTables.Armour + CombatTables.ArmourSize, 4634), (CombatTables.Builder + 2, (int)CombatTables.MultiplierVa) })
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), value);
            b[CombatTables.Builder] = 0xC7; b[CombatTables.Builder + 1] = 0x05;
            Assert.Null(CombatTables.Check(b));
        }

        [Fact]
        public void Only_changed_rows_and_columns_are_written()
        {
            var image = Changed(b =>
            {
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(CombatTables.WeaponOffset(2) + 12), 60);
                BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(CombatTables.WeaponOffset(5) + 16), 28.5f);
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(CombatTables.WeaponOffset(CombatTables.WeaponT1Count) + 8), 7);
                b[CombatTables.Armour + CombatTables.ArmourSize * 3 + 13] = 200;
            });
            var files = TextMod.CombatFiles(new byte[ExeSize], image);
            Assert.Equal(new[] { ("weapons.txt", TextMod.Header + "\nrow | max | reach\n2 | 60 | 0\n5 | 0 | 28.5\n"), ("weapons_bloody.txt", TextMod.Header + "\nrow | min\n0 | 7\n"),
                                 ("armor.txt", TextMod.Header + "\nrow | max\n3 | 200\n") }, files);
            Assert.False(TextMod.OtherChanges(new byte[ExeSize], image));
        }

        [Fact]
        public void Changes_outside_the_tables_are_told()
        {
            Assert.True(TextMod.OtherChanges(new byte[ExeSize], Changed(b => b[CombatTables.Builder + 6] = 1)));
            Assert.False(TextMod.OtherChanges(new byte[ExeSize], Changed(b => b[0x120] = 1)));     // the header's flags
        }

        void Lines(string name, params string[] lines)
        {
            using var t = new FlxArchive();
            t.Resize(lines.Length);
            for (int i = 0; i < lines.Length; i++) t.Write(i, TextTable.Encode(lines[i]));
            t.Save(Path.Combine(Game, "static", name));
        }

        [Fact]
        public void An_export_replaces_its_own_files_and_no_others()
        {
            Lines("text.flx.orig", "One", "Two", "Three");
            Lines("text.flx", "One", "Two\nhalves", "Três");
            var exe = File.ReadAllBytes(Path.Combine(Game, "u9.exe"));
            int at = CombatTables.WeaponOffset(0) + 8;
            ExePatchFile.Save(ExePatchFile.PathIn(Game), FileId.Of(exe), new[] { new ExePatch { Offset = at, Old = new byte[4], New = new byte[] { 9, 0, 0, 0 } } });
            var r = TextMod.Export(Game, Mod);
            Assert.Equal(2, r.Written.Count);
            Assert.Empty(r.LeftOut);
            Assert.EndsWith("\nline 1\ntext Two\\nhalves\n\nline 2\ntext Três\n", File.ReadAllText(Path.Combine(Mod, "texts", "editor.txt")));

            File.Delete(ExePatchFile.PathIn(Game));
            string own = Path.Combine(Mod, "tables", "armor.txt");
            File.WriteAllText(own, "row | max\n1 | 5\n");
            TextMod.Export(Game, Mod);
            Assert.False(File.Exists(Path.Combine(Mod, "tables", "weapons.txt")));
            Assert.True(File.Exists(own));

            File.WriteAllText(Path.Combine(Mod, "texts", "editor.txt"), "line 1\ntext by hand\n");
            Assert.Throws<InvalidOperationException>(() => TextMod.Export(Game, Mod));
            Assert.Contains("by hand", File.ReadAllText(Path.Combine(Mod, "texts", "editor.txt")));
        }

        [Fact]
        public void A_test_run_keeps_the_mods_folder_and_the_fixes_file_as_they_are()
        {
            if (!OperatingSystem.IsLinux()) return;
            string mods = Path.Combine(Game, "mods");
            Directory.CreateDirectory(Path.Combine(mods, "a", "tables"));
            Directory.CreateDirectory(Path.Combine(mods, "extracted"));
            File.WriteAllText(Path.Combine(mods, "load.txt"), "a");
            File.WriteAllText(Path.Combine(mods, "log.txt"), "old");
            File.WriteAllText(Path.Combine(Game, "fixes.txt"), "all = off");
            File.WriteAllBytes(Path.Combine(Game, "u9.exe"), Changed(Known));
            File.WriteAllBytes(Path.Combine(Game, "u9-mod.exe"), Changed(b => { Known(b); b[CombatTables.WeaponOffset(0) + 8] = 9; }));
            string play = Path.Combine(top, "play");
            string f = PlayTest.Prepare(Game, play, new PlaySpot(9, 1, 2, 3), new PlayOptions { With = PlayWith.LinuxPortRebuilt, Mods = mods });
            Assert.True(Directory.Exists(Path.Combine(f, "mods", "a", "tables")));
            Assert.False(Directory.Exists(Path.Combine(f, "mods", "extracted")));
            Assert.Null(PlayTest.ModReport(f));
            Assert.Contains("0 | 9", File.ReadAllText(Path.Combine(f, "mods", PlayTest.CombatMod, "tables", "weapons.txt")));
            Assert.Equal($"a\n{PlayTest.CombatMod}\n", File.ReadAllText(Path.Combine(f, "mods", "load.txt")));
            File.WriteAllText(Path.Combine(f, "mods", "log.txt"), "2 mods, no problems\n");
            File.WriteAllText(Path.Combine(f, "fixes.txt"), "all = on");
            Assert.Equal("old", File.ReadAllText(Path.Combine(mods, "log.txt")));
            Assert.Equal("a", File.ReadAllText(Path.Combine(mods, "load.txt")));
            Assert.Equal("all = off", File.ReadAllText(Path.Combine(Game, "fixes.txt")));
            Assert.Equal("2 mods, no problems", PlayTest.ModReport(f));
            File.WriteAllText(Path.Combine(f, "mods", "log.txt"), "mods/a/tables/x.txt:3: no such row\nmods/a/tables/x.txt:4: no such row\n");
            Assert.Equal("2 problems in the text mods, first: mods/a/tables/x.txt:3: no such row", PlayTest.ModReport(f));

            // the original program has the changes in itself, and without mods there is no folder
            f = PlayTest.Prepare(Game, play, new PlaySpot(9, 1, 2, 3), new PlayOptions());
            Assert.False(Directory.Exists(Path.Combine(f, "mods")));
        }
    }
}
