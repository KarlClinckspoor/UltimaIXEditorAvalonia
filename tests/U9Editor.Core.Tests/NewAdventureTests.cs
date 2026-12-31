using System;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What an adventure of its own needs: new maps and another start.</summary>
    public sealed class NewAdventureTests : IDisposable
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        readonly string root = Directory.CreateTempSubdirectory("u9new").FullName;

        public NewAdventureTests()
        {
            Directory.CreateDirectory(Path.Combine(root, "static"));
            Directory.CreateDirectory(Path.Combine(root, "runtime"));
            File.Copy(GamePaths.FindExe(game.Root), Path.Combine(root, "u9.exe"));
        }

        public void Dispose() => Directory.Delete(root, true);

        [Fact]
        public void TheGamesOwnMapsAreKnown()
        {
            var there = Directory.EnumerateFiles(game.StaticFolder).Select(Path.GetFileName).Where(f => f.StartsWith("terrain.", StringComparison.OrdinalIgnoreCase))
                .Select(f => int.TryParse(f[8..], out int n) ? n : -1).Where(n => n >= 0).ToHashSet();
            Assert.Equal(there.OrderBy(n => n), Enumerable.Range(0, 256).Where(GamePaths.IsShippedMap));
        }

        [Fact]
        public void AnEmptyObjectFileIsLikeTheGamesOwn()
        {
            var own = File.ReadAllBytes(GamePaths.Find(game.Root, "static/fixed.37"));
            var made = NewMap.EmptyObjects(ObjectFileKind.Fixed, 4);
            Assert.Equal(own.Length, made.Length);
            Assert.Equal(own.AsSpan(8, 0x60).ToArray(), made.AsSpan(8, 0x60).ToArray());
        }

        [Theory]
        [InlineData(64)]
        [InlineData(1024)]
        public void ANewMapCanBeFilledAndRead(int size)
        {
            var o = new NewMapOptions(91, "Isle", size) { Ground = 300, Water = 20, Underground = true, Echo = NewMapOptions.DungeonEcho };
            Assert.Equal(3, NewMap.Create(root, o).Count);
            Assert.DoesNotContain(91, NewMap.FreeNumbers(root));
            Assert.Throws<InvalidOperationException>(() => NewMap.Create(root, o));
            Assert.Throws<InvalidOperationException>(() => NewMap.Create(root, o with { Number = 9 }));
            var t = TerrainMap.Load(Path.Combine(root, "static", "terrain.91"));
            Assert.Equal((size, "Isle", 80, 0x35u), (t.Width, t.Name, t.WaterLevel, t.Flags));
            Assert.Equal((300, NewMapOptions.Grass), (t.GetPoint(size - 1, 3).Height, t.GetPoint(size - 1, 3).Texture));
            Assert.Equal("Isle", GameFolder.TryOpen(root)?.Maps().Single().Name);
            foreach (var (kind, path) in new[] { (ObjectFileKind.Fixed, "static/fixed.91"), (ObjectFileKind.Nonfixed, "runtime/nonfixed.91") })
            {
                var m = ObjectMap.Load(Path.Combine(root, path), kind);
                Assert.Equal((size / 32, 0, 0), (m.Width, m.Objects.Count, m.BadLinks));
                // more than the free pages hold, all over the map
                var record = new byte[m.RecordSize];
                m.BeginEdit("fill");
                for (int i = 0; i < 900; i++) m.Add(record, null, i * 977 % (size * 128), i * 5003 % (size * 128), 1200);
                m.EndEdit();
                Assert.Equal((900, 0), (ObjectMap.Read(m.ToBytes(), kind).Objects.Count, ObjectMap.Read(m.ToBytes(), kind).BadLinks));
            }
        }

        [Fact]
        public void TheStartIsKeptBesideTheCombatPatchesAndGoesIntoMods()
        {
            var own = NewGameStart.Of(root).Value;
            Assert.Equal((new StartPlace(14, 6155, 10125, 1942, 360), false), own);
            var exe = File.ReadAllBytes(Path.Combine(root, "u9.exe"));
            var other = new ExePatch { Offset = 0x39DB00, Old = exe[0x39DB00..0x39DB04], New = new byte[] { 1, 2, 3, 4 }, Note = "other" };
            ExePatchFile.Save(ExePatchFile.PathIn(root), FileId.Of(exe), new[] { other });
            var want = new StartPlace(91, 8192, 8000.5f, 1030, 20 * 60 + 5);
            NewGameStart.Set(root, want);
            Assert.Equal((want, true), NewGameStart.Of(root));
            Assert.Equal(exe, File.ReadAllBytes(Path.Combine(root, "u9.exe")));

            var mod = ModMaker.FromEditorCopies(root, new ModPackage { Id = "test.start", Name = "Start" });
            Assert.Equal(6, mod.ExePatches.Count);
            var image = (byte[])exe.Clone();
            ExePatches.Apply(image, mod.ExePatches.Where(NewGameStart.IsStart).ToList());
            Assert.Equal(want, NewGameStart.In(image));
            Assert.False(TextMod.OtherChanges(exe, image));
            Assert.Equal("2 4DF250 ecx=91\n2 49ED20 ecx=*850228 $ 0 0 (8192.0,8000.5,1038.0) (1.0,0.0,0.0,0.0) 0\n2.5 5BEC10 ecx=0x13206D8\n2.6 42F020 ecx=&83D3B0+A8 0x10000700 10845000 0\n", PlayTest.StartCalls(NewGameStart.In(image).Value));
            Assert.Contains("start_map | 91\nstart_x | 8192\nstart_y | 8000.5\nstart_z | 1030\nstart_time | 1205\n", NewGameStart.Settings(exe, image));

            NewGameStart.Set(root, null);
            Assert.Equal(own, NewGameStart.Of(root));
            Assert.Equal("other", ExePatchFile.Load(ExePatchFile.PathIn(root), exe).Single().Note);
        }

        [Fact]
        public void CharactersGetNamesAndHomesBesideCombatChanges()
        {
            string path = Path.Combine(root, "runtime", "npc.flx");
            File.Copy(GamePaths.Find(game.Root, "runtime/npc.flx"), path);
            var shipped = File.ReadAllBytes(path);
            Assert.Equal(shipped, NpcTable.Read(shipped).ToBytes());
            var ed = new MapEditor(9, null, null, null, null, null) { Characters = NpcTable.Load(path) };
            var combat = CombatEditing.Open(root);
            Assert.True(ed.RenameCharacter(91, " Mira of the Isle "));
            Assert.False(ed.RenameCharacter(91, "Mira of the Isle"));
            Assert.True(ed.MoveCharacter(91, 91, 8192, 8000, 1024));
            Assert.Throws<InvalidOperationException>(() => ed.RenameCharacter(91, new string('x', 32)));
            Assert.Throws<InvalidOperationException>(() => ed.RenameCharacter(91, ""));
            Assert.Throws<InvalidOperationException>(() => ed.MoveCharacter(15, 91, 1, 1, 1));      // a creature without a place of its own
            Assert.Equal("move the home of NPC 91", ed.UndoDescription);
            int hp = combat.Npcs[91].MaxHp;
            combat.SetNpc(91, NpcField.Hp, hp + 7);
            // each window saves its own changes and leaves the other's
            Assert.Contains(path, ed.Save(null, null));
            combat.Save();
            var now = NpcTable.Load(path);
            Assert.Equal(("Mira of the Isle", hp + 7), (now[91].Name, now[91].MaxHp));
            Assert.Equal((91, 8192, 8000, 1024), (now.PlaceOf(91).Value.Map, now.PlaceOf(91).Value.MapX, now.PlaceOf(91).Value.MapY, now.PlaceOf(91).Value.Z));
            combat.Undo();
            combat.Save();
            ed.Undo();
            ed.Undo();
            ed.Save(null, null);
            Assert.Equal(shipped, File.ReadAllBytes(path));
            Assert.Equal(shipped, File.ReadAllBytes(path + ".orig"));
        }

        [Fact]
        public void ATypeKeepsItsSizeAndPictureWithANewName()
        {
            string path = Path.Combine(root, "static", "typename.flx");
            File.Copy(GamePaths.Find(game.Root, "static/typename.flx"), path);
            var shipped = File.ReadAllBytes(path);
            var names = TypeNames.Load(path);
            Assert.Equal(shipped, names.ToBytes());
            int type = Enumerable.Range(400, 4000).First(t => names[t] != null);
            string was = names[type];
            var before = names.Record(type);
            var ed = new MapEditor(9, null, null, null, null, null) { TypeNames = names };
            int nameless = Enumerable.Range(400, 4000).First(t => string.IsNullOrEmpty(names[t]) && names.Record(t) != null);
            Assert.False(ed.RenameType(nameless, ""));
            Assert.True(ed.RenameType(type, "Lantern of the Isle"));
            Assert.Throws<InvalidOperationException>(() => ed.RenameType(type, "\u4E00"));
            ed.Save(null, null);
            var now = TypeNames.Load(path);
            Assert.Equal("Lantern of the Isle", now[type]);
            Assert.Equal(before[..6], now.Record(type)[..6]);
            Assert.Equal(names.Count, now.Count);
            ed.Undo();
            Assert.Equal(was, names[type]);
            ed.Save(null, null);
            Assert.Equal(before, TypeNames.Load(path).Record(type));
            // a type without a record: no note, and the picture the game shows for it anyway
            names.Put(nameless, null);
            Assert.True(ed.RenameType(nameless, "New"));
            Assert.Equal(new byte[] { 0, 0, 0, 0, 0x81, 0x1B, (byte)'N', (byte)'e', (byte)'w', 0 }, names.Record(nameless));
            ed.Undo();
            Assert.Null(names.Record(nameless));
        }

        [Fact]
        public void SavingCombatChangesKeepsTheStart()
        {
            File.Copy(GamePaths.Find(game.Root, "runtime/npc.flx"), Path.Combine(root, "runtime", "npc.flx"));
            var want = new StartPlace(91, 8192, 8192, 1030, 600);
            NewGameStart.Set(root, want);
            CombatEditing.Open(root).Save();
            Assert.Equal((want, true), NewGameStart.Of(root));
            var ed = CombatEditing.Open(root);
            ed.SetMultiplier(3, 2, 7.5f);
            ed.Save();
            Assert.Equal((want, true), NewGameStart.Of(root));
            NewGameStart.Set(root, null);
            Assert.NotEmpty(ExePatchFile.Load(ExePatchFile.PathIn(root), File.ReadAllBytes(Path.Combine(root, "u9.exe"))));
        }
    }
}
