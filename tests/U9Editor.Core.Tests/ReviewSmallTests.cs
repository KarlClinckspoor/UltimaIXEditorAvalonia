using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The small findings of the code review of 2027-01-01.</summary>
    public sealed class ReviewSmallTests : IDisposable
    {
        readonly string temp = Directory.CreateTempSubdirectory("u9small").FullName;
        public void Dispose() => Directory.Delete(temp, true);

        static MapEditor Open(int map, bool withFixed = true)
        {
            string root = TestGame.Folder().Root;
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = withFixed ? ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed) : null;
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root) };
        }

        static SceneObject Put(MapEditor ed, int type, int x = 20000, int y = 20000, ObjectFileKind kind = ObjectFileKind.Nonfixed) => ed.Place(kind, type, x, y, 0);
        static PasteOptions InPlace(Prefab p) => new() { Ground = PrefabGround.None, NewLinks = false, CopyScripts = false, Exact = (new Vector3(p.FromX * 128, p.FromRow * 128, 0), 0) };

        [Fact]
        public void A_group_is_one_again_after_cut_and_paste_also_through_a_file()
        {
            var ed = Open(11);
            var g = ed.MakeGroup(new[] { Put(ed, 679), Put(ed, 679, 20200), Put(ed, 679, 20400) });
            var p = Prefab.Copy(ed, g, 0, false);
            ed.RemoveGroup(g);
            var back = ed.PastePrefab(p, p.FromX, p.FromRow, InPlace(p)).Objects;
            Assert.Equal(3, ed.GroupOf(back[0]).Count);
            var turned = Prefab.FromJson(p.ToJson()).Turned(1);
            Assert.Equal(3, ed.GroupOf(ed.PastePrefab(turned, 60, 60, new PasteOptions { Ground = PrefabGround.None }).Objects[0]).Count);
            // and a part of a group is none
            Assert.Empty(Prefab.Copy(ed, back.Take(2), 0, false).Groups);
        }

        [Fact]
        public void A_wall_pasted_in_place_on_a_map_without_its_file_is_left_out()
        {
            var from = Open(11);
            var p = Prefab.Copy(from, new[] { from.Objects.All.First(o => o.Kind == ObjectFileKind.Fixed && !o.Source.Removed) }, 0, false);
            var r = Open(11, withFixed: false).PastePrefab(p, p.FromX, p.FromRow, InPlace(p));
            Assert.Equal((0, 1), (r.Objects.Count, r.Skipped));
        }

        [Fact]
        public void A_generators_number_for_what_it_makes_moves_with_it()
        {
            var ed = Open(11);
            var o = Put(ed, 679);
            ed.AddProperty(o, o.Source, PropertyNames.CreatureLink, 777, 0);
            var copy = ed.PastePrefab(Prefab.Copy(ed, new[] { o }, 0, false), 60, 60, new PasteOptions { Ground = PrefabGround.None, NewLinks = true });
            Assert.NotEqual(777, ed.Nonfixed.PropertiesOf(copy.Objects.Single().Source).Single(q => q.Id == PropertyNames.CreatureLink).A);
        }

        [Fact]
        public void A_group_moved_or_marked_is_one_step_and_loses_its_old_home()
        {
            var ed = Open(11);
            var a = Put(ed, 679);
            ed.AddProperty(a, a.Source, PropertyNames.Home, 3, 4);
            var wall = ed.Objects.All.First(o => o.Kind == ObjectFileKind.Fixed && !o.Source.Removed);
            ed.MoveGroup(new[] { a }, 128, 0, 0, false);
            Assert.DoesNotContain(ed.Nonfixed.PropertiesOf(a.Source), q => q.Id == PropertyNames.Home);
            var (f, n) = (wall.Source.Flags, a.Source.Flags);
            uint bit = Enumerable.Range(8, 20).Select(b => 1u << b).First(b => (f & b) == 0 && (n & b) == 0);
            ed.SetFlags(new[] { a, wall }, bit, true);
            Assert.NotEqual((f, n), (wall.Source.Flags, a.Source.Flags));
            ed.Undo();
            Assert.Equal((f, n), (wall.Source.Flags, a.Source.Flags));
        }

        [Fact]
        public void A_person_whose_things_are_kept_on_map_0_takes_none_elsewhere()
        {
            var ed = Open(11);
            var o = Put(ed, 679);
            ed.Nonfixed.CarriesElsewhere = new HashSet<int> { 679 };
            Assert.False(Containers.CanHold(o.Source, ed.Types, null));
            Assert.Throws<InvalidOperationException>(() => ed.Nonfixed.AddInside(o.Source, ed.Nonfixed.TreeOf(o.Source)));
        }

        [Fact]
        public void A_book_with_letters_the_game_lacks_is_refused_whole()
        {
            var ed = Open(11);
            ed.Books = U9.Formats.Books.BookTexts.Load(GamePaths.Find(TestGame.Folder().Root, "static/books-en.flx"));
            int n = ed.Books.FreeNumber();
            Assert.Contains("ł", Assert.Throws<InvalidOperationException>(() => ed.SetBook(n, "T", "Słowo")).Message);
            Assert.Null(ed.Books.Get(n));
            ed.SetBook(n, "T", "Café");
            Assert.Equal("Café", ed.Books.Get(n)?.Text);
        }

        [Fact]
        public void Numbers_beyond_the_files_are_nothing()
        {
            string root = TestGame.Folder().Root;
            var names = TypeNames.Load(GamePaths.Find(root, "static/typename.flx"));
            Assert.Null(names[1_000_000]);
            Assert.Null(names[-1]);
        }

        [Fact]
        public void Two_who_change_the_same_character_never_make_half_numbers()
        {
            string path = Path.Combine(temp, "npc.flx");
            File.Copy(GamePaths.Find(TestGame.Folder().Root, "runtime/npc.flx"), path);
            new FileInfo(path).IsReadOnly = false;
            var (a, b) = (NpcTable.Load(path), NpcTable.Load(path));
            a.Set(300, NpcField.Protection, 0x0102);
            b.Set(300, NpcField.Protection, 0x0201);
            a.Save();
            b.Save();
            Assert.Equal(0x0201, NpcTable.Load(path).Get(300, NpcField.Protection));
        }

        [Fact]
        public void An_empty_slot_with_a_place_and_slots_that_share_one_are_kept_apart()
        {
            string path = Path.Combine(temp, "a.flx");
            using (var made = new FlxArchive())
            {
                made.Resize(4);
                made.Write(0, new byte[] { 1, 1, 1, 1 });
                made.Write(1, new byte[] { 2, 2, 2, 2 });
                made.Save(path);
            }
            var bytes = File.ReadAllBytes(path);
            Array.Copy(bytes, 0x80, bytes, 0x80 + 16, 8);                   // slot 2 has the record of slot 0
            Array.Copy(bytes, 0x80 + 8, bytes, 0x80 + 24, 4);               // slot 3 the place of slot 1, and no length
            File.WriteAllBytes(path, bytes);
            using (var f = FlxArchive.Open(path))
            {
                Assert.Equal(f.Read(0), f.Read(2));
                Assert.Equal(0, f.LengthOf(3));
                f.Save(path + "2");
                Assert.Equal(bytes.Length, File.ReadAllBytes(path + "2").Length);
                f.Write(0, new byte[] { 9, 9, 9 });
                f.Save(path + "3");
            }
            using var g = FlxArchive.Open(path + "3");
            Assert.Equal(new byte[] { 9, 9, 9 }, g.Read(0));
            Assert.Equal(new byte[] { 1, 1, 1, 1 }, g.Read(2));
            Assert.Equal(new byte[] { 2, 2, 2, 2 }, g.Read(1));
        }

        [Fact]
        public void A_names_file_keeps_what_its_writer_wrote()
        {
            var file = new[] { "# mine", "", "global 481 MY_FLAG   # the lighthouse", "global 482 OLD", "what is this" };
            var now = new TriggerNames();
            now.Read(new[] { "global 481 MY_FLAG", "global 483 NEW" });
            Assert.Equal(new[] { "# mine", "", "global 481 MY_FLAG   # the lighthouse", "what is this", "global 483 NEW" }.ToList(), TriggerNames.Rewritten(file, now.Lines(new TriggerNames()).ToList()).ToList());
        }

        [Fact]
        public void A_label_is_named_only_in_a_script_that_has_it()
        {
            var names = new TriggerNames();
            names.Read(new[] { "label 5 7 done" });
            var jump = TriggerCompiler.Compile("goto L7", names, 5);
            Assert.DoesNotContain("done", TriggerPrinter.Print(jump.Ops, names, 5));
        }

        [Fact]
        public void Normals_of_no_length_become_the_faces_own()
        {
            var t = new ModelTriangle { P0 = new(0, 0, 0), P1 = new(100, 0, 0), P2 = new(0, 100, 0), Texture = -1, Limb = -1 };
            var back = GltfModel.Import(GltfModel.Export(new List<ModelTriangle> { t }, null, "flat")).Single();
            Assert.True(MathF.Abs(back.N0.Length() - 1) < 0.01f && MathF.Abs(back.N0.Z) > 0.9f, $"{back.N0}");
        }

        [Fact]
        public void Points_of_a_damaged_glb_are_one_kind_of_error()
        {
            var glb = GltfModel.Export(new List<ModelTriangle> { new() { P1 = new(100, 0, 0), P2 = new(0, 100, 0), Texture = -1, Limb = -1 } }, null, "m");
            for (int cut = 0; cut < glb.Length; cut += 7)
                foreach (var read in new Action<byte[]>[] { b => GltfModel.SkeletonOf(b), b => GltfModel.ModelOf(b) })
                    try { read(glb[..cut]); } catch (InvalidDataException) { }
        }

        [Fact]
        public void A_new_file_is_whole_or_not_there_and_never_over_another()
        {
            string p = Path.Combine(temp, "x.sav");
            SafeFile.WriteNew(p, new byte[] { 1 });
            Assert.Throws<IOException>(() => SafeFile.WriteNew(p, new byte[] { 2 }));
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(p));
            Assert.Single(Directory.GetFiles(temp));
        }

        [Fact]
        public void Quests_are_kept_for_each_game_and_begin_with_the_old_list()
        {
            string a = QuestFile.PathFor(temp, Path.Combine(temp, "A")), b = QuestFile.PathFor(temp, Path.Combine(temp, "B"));
            QuestFile.Save(Path.Combine(temp, "quests.json"), new List<Quest> { new() { Name = "old" } });
            Assert.Equal("old", QuestFile.Load(a).Single().Name);
            QuestFile.Save(a, new List<Quest> { new() { Name = "of A" } });
            Assert.Equal("of A", QuestFile.Load(a).Single().Name);
            Assert.Equal("old", QuestFile.Load(b).Single().Name);
        }

        [Fact]
        public void A_name_in_a_text_not_saved_yet_is_known()
        {
            var names = new TalkNames();
            Assert.False(names.Find("flag", "CART", out _));
            Assert.True(names.With(new[] { "name flag CART = 700" }).Find("flag", "CART", out int v) && v == 700);
            Assert.False(names.Find("flag", "CART", out _));
        }

        [Fact]
        public void A_damaged_map_file_is_a_problem_of_its_own()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "links need rights there");
            string root = TestGame.Folder().Root, copy = Path.Combine(temp, "game");
            foreach (var d in new[] { "static", "runtime" })
            {
                Directory.CreateDirectory(Path.Combine(copy, d));
                foreach (var f in Directory.EnumerateFiles(GameFolder.Sub(root, d))) File.CreateSymbolicLink(Path.Combine(copy, d, Path.GetFileName(f)), f);
            }
            string bad = Path.Combine(copy, "runtime", "nonfixed.90");
            if (File.Exists(bad)) File.Delete(bad);
            File.WriteAllBytes(bad, new byte[10]);
            var (now, original) = ProblemCheck.Read(GameFolder.TryOpen(copy));
            var found = ProblemCheck.New(now, original, null);
            Assert.Contains("nonfixed.90", Assert.Single(found, p => p.Kind == ProblemKind.File).Text);
        }
    }
}
