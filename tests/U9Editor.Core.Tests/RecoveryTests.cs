using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Books;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Tests;
using U9.Formats.Triggers;
using U9.Mods;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Recovery copies: what is not saved comes back in a new run as unsaved changes, and saving those gives the same files.</summary>
    public sealed class RecoveryTests : IDisposable
    {
        readonly string temp = Directory.CreateTempSubdirectory("u9recovery").FullName;
        public void Dispose() => Directory.Delete(temp, true);

        static readonly string[] Shared = { "static/triggers.flx", "static/books-en.flx", "static/types.dat", "static/typename.flx", "static/activity.flx", "static/highway.dat", "static/text.flx", "runtime/npc.flx" };

        static string Real()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g.Root;
        }

        string Copy(string name, params int[] maps)
        {
            string real = Real(), to = Path.Combine(temp, name);
            foreach (var f in Shared.Concat(maps.SelectMany(m => new[] { $"static/fixed.{m}", $"static/terrain.{m}", $"runtime/nonfixed.{m}" })).Append("u9.exe"))
            {
                string from = f == "u9.exe" ? GamePaths.FindExe(real) : GamePaths.Find(real, f);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, f)));
                File.Copy(from, Path.Combine(to, f));
            }
            return to;
        }

        sealed class Run
        {
            public readonly Dictionary<int, (MapEditor Ed, string Fixed, string Nonfixed)> Maps = new();
            public MapEditor this[int n] => Maps[n].Ed;
            public Run(string root, params int[] maps)
            {
                var game = GameFolder.TryOpen(root);
                TriggerScripts scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
                var books = BookTexts.Load(GamePaths.Find(root, "static/books-en.flx"));
                var types = TypeTable.Load(GamePaths.Find(root, "static/types.dat"));
                var names = TypeNames.Load(GamePaths.Find(root, "static/typename.flx"));
                var people = NpcTable.Load(GamePaths.Find(root, "runtime/npc.flx"));
                var days = NpcScheduleFile.Load(GamePaths.Find(root, "static/activity.flx"));
                var ways = HighwayFile.Load(GamePaths.Find(root, "static/highway.dat"));
                foreach (int m in maps)
                {
                    var o = Maps[m] = MapFiles.Open(game, m);
                    (o.Ed.Scripts, o.Ed.Books, o.Ed.Types, o.Ed.TypeNames, o.Ed.Characters, o.Ed.Schedules, o.Ed.Highways) = (scripts, books, types, names, people, days, ways);
                    o.Ed.HighwayPlaces = HighwayPlaces.Find(ways, new[] { (m, o.Ed.Nonfixed) }, null);
                    o.Ed.LoadGroups(root);
                }
            }
            public List<RecoveryPart> Parts() => Maps.Values.SelectMany(m => m.Ed.UnsavedOfMap(m.Fixed, m.Nonfixed)).Concat(MapEditor.UnsavedShared(Maps.Values.Select(m => m.Ed).ToList())).ToList();
            public void Save() { foreach (var m in Maps.Values) m.Ed.Save(m.Fixed, m.Nonfixed); }
        }

        /// <summary>Something of every kind, on two maps, some of it taken back again.</summary>
        static void Change(Run r)
        {
            MapEditor a = r[4], b = r[11];
            var nf = a.Objects.All.Where(o => o.Kind == ObjectFileKind.Nonfixed).ToList();
            var fx = a.Objects.All.Where(o => o.Kind == ObjectFileKind.Fixed).ToList();
            a.Move(nf[3], nf[3].Source.MapX + 6000, nf[3].Source.MapY, nf[3].Source.Z + 40);       // to another chunk: its record moves
            a.Remove(nf[5]);
            a.Duplicate(fx[2], fx[2].Source.MapX + 200, fx[2].Source.MapY, fx[2].Source.Z);
            for (int i = 0; i < 300; i++) a.Place(ObjectFileKind.Fixed, fx[0].Source.Type, 20000 + 10 * i, 20000, 1000);     // the file grows
            a.MakeGroup(new[] { fx[0], fx[1], nf[7] });
            a.BeginStroke(new TerrainBrush { Tool = TerrainTool.Raise, Radius = 5, Strength = 20 });
            a.Dab(40, 40);
            a.Dab(44, 41);
            a.EndStroke();
            a.SetWaterHeight(123);
            b.Rotate(b.Objects.All[0], MapEditor.Turned(b.Objects.All[0].Source.Rotation, 30));
            int[] slots = Enumerable.Range(1, a.Scripts.Count - 1).Where(a.Scripts.IsUsed).Take(3).ToArray();
            a.SetScriptOps(slots[0], new[] { new TriggerOp(0x1011, 0, 77), new TriggerOp(0x10FF, 0, 0) });
            b.SetScriptOps(slots[1], new[] { new TriggerOp(0x1011, 0, 78), new TriggerOp(0x10FF, 0, 0) });
            b.SetBook(5, "5: A test", "Words\r\n");
            b.SetBook(3000, "3000: Another", "More words");
            a.SetTypeField(600, TypeField.Weight, (a.Types.Get(600, TypeField.Weight) + 1) & 0xFF);
            a.RenameType(601, "Recovered thing");
            b.RenameCharacter(20, "Somebody");
            b.SetSchedules(21, new[] { new NpcSchedule(1, "My day", new[] { new ScheduleEntry(4, 1, 0, 0, 0) }) }, "a day");
            a.NewHighwayPoint(9000, 9000, 1000);
            a.Move(fx[4], fx[4].Source.MapX + 5, fx[4].Source.MapY, fx[4].Source.Z);
            a.Undo();
        }

        static Dictionary<string, byte[]> Files(string root) =>
            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllBytes);

        static void Alike(string a, string b)
        {
            Dictionary<string, byte[]> x = Files(a), y = Files(b);
            Assert.Equal(x.Keys.Order(), y.Keys.Order());
            foreach (var k in x.Keys) Assert.True(x[k].AsSpan().SequenceEqual(y[k]), k + " differs");
        }

        [Fact]
        public void Work_on_maps_comes_back_from_a_copy_and_saves_to_the_same_files()
        {
            string one = Copy("one", 4, 11), two = Copy("two", 4, 11);
            var r = new Run(one, 4, 11);
            Change(r);
            var before = Files(one);
            var store = new RecoveryCopies(Path.Combine(temp, "editor"), one);
            var c = store.Write(r.Parts(), new[] { "map 4", "map 11" }, 4, "by itself", 20);
            foreach (var (k, v) in Files(one)) Assert.Equal(before[k], v);          // the game folder is not touched
            Assert.Equal(new[] { "books", "characters", "fixed.11", "fixed.4", "groups.4", "highways", "nonfixed.4", "schedules", "scripts", "terrain.4", "typenames", "types" },
                         c.Parts.Select(p => p.Name).Where(n => n != "nonfixed.11").Order(StringComparer.Ordinal));
            Assert.DoesNotContain(c.Parts, RecoveryCopies.SavedSince);

            var parts = RecoveryCopies.PartsOf(store.List().Single());
            var n = new Run(two, 4, 11);
            Dictionary<int, byte[]> fixedWas = n.Maps.ToDictionary(m => m.Key, m => m.Value.Ed.Fixed.ToBytes()), nonfixedWas = n.Maps.ToDictionary(m => m.Key, m => m.Value.Ed.Nonfixed.ToBytes());
            var groundWas = n[4].Terrain.ToBytes();
            Assert.True(n[11].PutBack(parts.Where(p => RecoveryPart.MapOf(p.Name) == 11).ToList(), "restore"));
            Assert.True(n[4].PutBack(parts, "restore"));
            Assert.Equal(3, n[4].GroupOf(n[4].Objects.All.First(o => o.Kind == ObjectFileKind.Fixed))?.Count);

            // one step back is the map as it was; one step on is the work again
            Assert.Equal("restore", n[4].Undo());
            Assert.Equal(fixedWas[4], n[4].Fixed.Data);
            Assert.Equal(nonfixedWas[4], n[4].Nonfixed.Data);
            n[4].Terrain.ShareCopiedChunks();
            Assert.Equal(groundWas, n[4].Terrain.ToBytes());
            Assert.False(n[4].ScriptsChanged || n[4].BooksChanged || n[4].HighwaysChanged || n[4].FixedChanged);
            Assert.Null(n[4].Books.Get(3000));
            Assert.Equal(Directory.EnumerateFiles(two).Count(), Directory.EnumerateFiles(one).Count());
            n[4].Redo();
            Assert.Equal(r[4].Fixed.Data, n[4].Fixed.Data);
            Assert.Equal(r[4].Nonfixed.Objects.Select(o => (o.Type, o.MapX, o.MapY, o.Z, o.FileOffset)).Order(), n[4].Nonfixed.Objects.Select(o => (o.Type, o.MapX, o.MapY, o.Z, o.FileOffset)).Order());

            r.Save();
            n.Save();
            Alike(one, two);
            Assert.All(c.Parts.Where(p => p.Name is "scripts" or "fixed.4" or "terrain.4"), p => Assert.True(RecoveryCopies.SavedSince(p)));
        }

        [Fact]
        public void The_map_can_be_edited_after_a_copy_is_put_back()
        {
            string one = Copy("one", 4);
            var r = new Run(one, 4);
            var ed = r[4];
            var fixedOne = ed.Objects.All.First(o => o.Kind == ObjectFileKind.Fixed);
            ed.Move(fixedOne, fixedOne.Source.MapX + 50, fixedOne.Source.MapY, fixedOne.Source.Z);
            var parts = r.Parts();
            var placed = ed.Place(ObjectFileKind.Fixed, fixedOne.Source.Type, 30000, 30000, 900);
            var with = ed.Fixed.ToBytes();
            Assert.True(ed.PutBack(parts, "restore"));          // goes back to before the placing
            Assert.True(placed.Source.Removed && placed.Hidden);
            Assert.Same(fixedOne.Source, ed.Fixed.Objects.Single(o => o.FileOffset == fixedOne.Source.FileOffset));
            var later = ed.Place(ObjectFileKind.Fixed, fixedOne.Source.Type, 31000, 30000, 900);
            Assert.Equal(ObjectMap.Read(ed.Fixed.ToBytes(), ObjectFileKind.Fixed).Objects.Select(o => o.FileOffset).Order(), ed.Fixed.Objects.Select(o => o.FileOffset).Order());
            ed.Undo();
            ed.Undo();
            Assert.False(placed.Source.Removed);
            Assert.True(later.Source.Removed);
            Assert.Equal(with, ed.Fixed.Data);
            ed.Undo();
            ed.Undo();
            Assert.False(ed.HasChanges);
            Assert.Equal(File.ReadAllBytes(r.Maps[4].Fixed), ed.Fixed.Data);
        }

        [Fact]
        public void A_damaged_copy_changes_nothing()
        {
            var r = new Run(Copy("one", 4), 4);
            byte[] was = r[4].Fixed.ToBytes();
            r[4].SetBook(5, "5: A test", "Words");
            var books = r.Parts().Single();
            r[4].Undo();
            var wrong = new RecoveryPart("fixed.4", null, was[..^5000]);
            BitConverter.TryWriteBytes(wrong.Data.AsSpan(0x10), 1);                // the size of another map
            Assert.Throws<InvalidDataException>(() => r[4].PutBack(new[] { books, wrong }, "restore"));
            Assert.False(r[4].HasChanges);
            Assert.NotEqual("5: A test", r[4].Books.Get(5)?.Title);
            Assert.Equal(was, r[4].Fixed.Data);
            Assert.Throws<InvalidDataException>(() => RecoveryEntries.Unpack(books.Data[..^1]));
        }

        [Fact]
        public void A_replaced_model_is_kept_by_itself()
        {
            string real = Real();
            using ModelStore a = new(GamePaths.Find(real, "static/sappear.flx")), b = new(GamePaths.Find(real, "static/sappear.flx"));
            string root = Copy("one", 4);
            Run r = new(root, 4), n = new(root, 4);
            (r[4].ModelFile, n[4].ModelFile) = (a, b);
            int[] has = Enumerable.Range(1, 500).Where(a.Has).Take(2).ToArray();
            r[4].ReplaceModel(has[0], a.Read(has[1]));
            n[4].PutBack(r.Parts(), "restore");
            Assert.Equal(a.Read(has[1]), b.Read(has[0]));
            Assert.Equal(new[] { has[0] }, b.Replaced.Keys);
            Assert.True(n[4].ModelsChanged);
        }

        [Fact]
        public void Dialogue_and_combat_come_back_and_save_to_the_same_files()
        {
            string one = Copy("one"), two = Copy("two");
            var d = DialogueEditing.Open(one);
            d.SetLine(10, "A line of mine");
            d.SetLine(11, "Never mind");
            d.Undo();
            var c = CombatEditing.Open(one);
            c.Set(c.Tables.WeaponMax(3, "a"), c.Tables.Get(c.Tables.WeaponMax(3, "a")) + 5);
            c.SetNpc(30, NpcField.Hp, 321);
            DialogueEditing d2 = DialogueEditing.Open(two);
            CombatEditing c2 = CombatEditing.Open(two);
            Assert.True(d2.PutBack(d.UnsavedParts()));
            Assert.True(c2.PutBack(c.UnsavedParts()));
            Assert.True(d2.HasChanges && c2.HasChanges);
            Assert.False(d2.PutBack(d.UnsavedParts()) || c2.PutBack(c.UnsavedParts()));          // all there already
            d.Save(); d2.Save(); c.Save(); c2.Save();
            Assert.Empty(d.UnsavedParts());
            Assert.Empty(c.UnsavedParts());
            Alike(one, two);
            while (c2.CanUndo) c2.Undo();
            Assert.Equal(c.Tables.Original, c2.Tables.Image);
        }

        [Fact]
        public void A_new_voice_comes_back()
        {
            string real = Real();
            Assert.SkipWhen(GamePaths.Find(real, "sound/speech.flx") == null, "no Speech.flx");
            DialogueEditing a = DialogueEditing.Open(real), b = DialogueEditing.Open(real);
            var wav = a.ClipWav(Enumerable.Range(0, 7000).First(i => a.ClipOf(i) != null));
            a.ImportWav(20, wav);
            var part = Assert.Single(a.UnsavedParts());
            Assert.Equal("voices", part.Name);
            Assert.True(b.PutBack(new[] { part }));
            Assert.Equal(a.ClipWav(20), b.ClipWav(20));
            b.Undo();
            Assert.Empty(b.UnsavedParts());
        }

        [Fact]
        public void A_saved_game_comes_back()
        {
            string path = Path.Combine(temp, "u9game1.sav");
            File.WriteAllBytes(path, MadeSave.Game());
            SaveEditing a = SaveEditing.Open(path, null), b = SaveEditing.Open(path, null);
            Assert.Empty(a.UnsavedParts());
            a.Do(g => g.SetFlag(700, 1));
            Assert.True(b.PutBack(a.UnsavedParts().Single().Data));
            Assert.True(b.HasChanges);
            Assert.Equal(1, b.Game.GetFlag(700));
            b.Undo();
            Assert.False(b.HasChanges);
        }

        static RecoveryPart Some(string text) => new("dialogue", null, System.Text.Encoding.UTF8.GetBytes(text));

        [Fact]
        public void Copies_are_made_only_for_changes_and_the_newest_are_kept()
        {
            var store = new RecoveryCopies(temp, Path.Combine(temp, "My game"));
            var other = new RecoveryCopies(temp, Path.Combine(temp, "elsewhere", "My game"));
            Assert.NotEqual(store.Root, other.Root);
            RecoveryCopy Write(string t, bool always = false, params string[] inUse) => store.Write(t == null ? Array.Empty<RecoveryPart>() : new[] { Some(t) }, new[] { "the dialogue" }, 9, "by itself", 3, always, inUse);
            Assert.Null(Write(null));
            var first = Write("a");
            Assert.NotNull(first);
            Assert.Null(Write("a"));
            Assert.NotNull(Write("a", always: true));
            foreach (var t in "bcd") { System.Threading.Thread.Sleep(3); Assert.NotNull(Write(t.ToString(), false, first.Folder)); }
            var list = store.List();
            Assert.Equal(4, list.Count);                                            // three, and the one another editor relies on
            Assert.Equal("d", System.Text.Encoding.UTF8.GetString(RecoveryCopies.PartsOf(list[0])[0].Data));
            Assert.Equal(first.Folder, list[^1].Folder);
            Assert.Equal(1, store.Prune(3));
            Directory.CreateDirectory(Path.Combine(store.Root, "20270101-000000-000.part"));       // cut off while it was written
            Assert.Equal(3, store.List().Count);
            Assert.Empty(other.List());
            Write(null);
            Assert.NotNull(Write("d"));                                             // saved in between, then the same change again
        }

        [Fact]
        public void A_run_that_did_not_end_as_it_should_is_found()
        {
            var me = RunMarker.OfThisRun();
            me.Unsaved.Add("map 4");
            me.Write(temp);
            Assert.Empty(RunMarker.LeftBehind(temp));
            Assert.Equal("map 4", RunMarker.LeftBehind(temp, _ => null).Single().Unsaved.Single());                         // the program is gone
            Assert.Single(RunMarker.LeftBehind(temp, _ => me.Started.AddMinutes(3)));                                       // its number is another program's now
            me.Forget();
            Assert.Empty(RunMarker.All(temp));
        }
    }
}
