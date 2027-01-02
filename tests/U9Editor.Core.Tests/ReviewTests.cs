using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What the code review of 2027-01-01 found in the editing core.</summary>
    public sealed class ReviewTests : IDisposable
    {
        readonly string temp = Directory.CreateTempSubdirectory("u9review").FullName;
        public void Dispose() => Directory.Delete(temp, true);

        static MapEditor Open(int map)
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root) };
        }

        static SceneObject Put(MapEditor ed, int type, int x = 20000, int y = 20000) => ed.Place(ObjectFileKind.Nonfixed, type, x, y, 0);

        [Fact]
        public void An_object_of_another_reading_of_the_map_is_not_edited()
        {
            MapEditor one = Open(11), other = Open(11);
            var o = Put(one, 679);
            byte[] before = one.Nonfixed.ToBytes();
            foreach (var edit in new Action[] { () => other.Remove(o), () => other.RemoveGroup(new[] { o }), () => other.Move(o, 1, 1, 1), () => other.MoveGroup(new[] { o }, 1, 1, 1, false) })
                Assert.Throws<InvalidOperationException>(edit);
            Assert.Equal(before, one.Nonfixed.ToBytes());
            Assert.False(other.HasChanges);
        }

        [Fact]
        public void A_map_is_shown_again_after_undoing_what_made_its_file_grow()
        {
            var ed = Open(11);
            int length = ed.Nonfixed.Data.Length;
            while (ed.Nonfixed.Data.Length == length) Put(ed, 679);
            var last = ed.Objects.All.Last(o => o.Source.Type == 679);
            ed.Undo();
            Assert.Equal(length, ed.Nonfixed.Data.Length);
            Assert.True(last.Source.Removed);
            _ = (last.Source.Type, last.IsArrival, last.IsLinkZone, last.Source.Link);
            ed.Rebind(ed.Space, ed.Raster);
            ed.Redo();
            Assert.Equal(679, last.Source.Type);
        }

        [Fact]
        public void A_map_file_cut_short_is_refused()
        {
            var nf = Open(11).Nonfixed;
            byte[] whole = nf.ToBytes();
            int last = Enumerable.Range(0, nf.Width * nf.Height).SelectMany(c => nf.PagesOf(c % nf.Width, c / nf.Width)).Max();
            Assert.Throws<InvalidDataException>(() => ObjectMap.Read(whole[..(nf.DataStart + last + 2000)], ObjectFileKind.Nonfixed));
            Assert.Equal(nf.Objects.Count, ObjectMap.Read(whole[..(nf.DataStart + last + ObjectMap.PageSize)], ObjectFileKind.Nonfixed).Objects.Count);
        }

        [Fact]
        public void A_step_is_not_lost_when_something_goes_wrong_in_showing_it()
        {
            var ed = Open(11);
            Put(ed, 679);
            void Bad(IReadOnlyList<SceneObject> o, bool s) => throw new ArgumentOutOfRangeException();
            ed.Changed += Bad;
            Assert.Throws<ArgumentOutOfRangeException>(() => ed.Undo());
            ed.Changed -= Bad;
            Assert.Equal("place", ed.RedoDescription);
            Assert.False(ed.NonfixedChanged);
            ed.Redo();
            Assert.True(ed.NonfixedChanged);
        }

        [Fact]
        public void What_is_only_tried_leaves_redo_alone()
        {
            var ed = Open(11);
            Put(ed, 679);
            byte[] with = ed.Nonfixed.ToBytes();
            ed.Undo();
            for (int i = 0; i < 3; i++)
            {
                ed.HoldRedo();
                Put(ed, 1022);
                ed.Undo();
                ed.ForgetRedo();
            }
            Assert.Equal("place", ed.RedoDescription);
            ed.Redo();
            Assert.Equal(with, ed.Nonfixed.ToBytes());
            Assert.Null(ed.RedoDescription);
            // not after an edit that stays
            ed.Undo();
            ed.HoldRedo();
            Put(ed, 1022);
            Put(ed, 1022);
            ed.Undo();
            ed.ForgetRedo();
            Assert.Null(ed.RedoDescription);
        }

        [Fact]
        public void Groups_that_cannot_be_read_or_written_are_kept()
        {
            var ed = Open(11);
            string path = Path.Combine(temp, MapEditor.GroupsFile), nonfixed = Path.Combine(temp, "nonfixed.11");
            ed.LoadGroups(temp);
            ed.MakeGroup(new[] { Put(ed, 679), Put(ed, 679, 20200) });
            Directory.CreateDirectory(path + ".new");             // nothing can be written there
            Assert.ThrowsAny<Exception>(() => ed.Save(null, nonfixed));
            Assert.True(ed.GroupsChanged && ed.HasChanges);
            Directory.Delete(path + ".new");
            Assert.Contains(path, ed.Save(null, nonfixed));
            Assert.False(ed.HasChanges);

            string kept = File.ReadAllText(path);
            MapEditor Again() => new(11, ed.Fixed, ObjectMap.Load(nonfixed, ObjectFileKind.Nonfixed) is var nf ? nf : null, SceneObjects.Build(ed.Fixed, nf, ed.Space, null), ed.Space, ed.Raster) { Types = ed.Types, Templates = ed.Templates };
            var held = Again();
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) held.LoadGroups(temp);
            Assert.Contains("could not be read", held.MarksProblem);
            Put(held, 679, 21000);
            held.Save(null, nonfixed);
            Assert.Equal(kept, File.ReadAllText(path));

            File.WriteAllText(path, kept[..^5]);
            var damaged = Again();
            damaged.LoadGroups(temp);
            Assert.Contains("damaged-1", damaged.MarksProblem);
            Assert.Equal(kept[..^5], File.ReadAllText(path + ".damaged-1"));
        }

        [Fact]
        public void A_file_written_by_somebody_else_since_is_noticed()
        {
            var ed = Open(11);
            string nonfixed = Path.Combine(temp, "nonfixed.11");
            File.WriteAllBytes(nonfixed, ed.Nonfixed.ToBytes());
            ed.Stamps = new FileStamps();
            ed.Stamps.Note(nonfixed);
            Put(ed, 679);
            Assert.Equal(new[] { nonfixed }, ed.FilesToSave(Path.Combine(temp, "fixed.11"), nonfixed));
            Assert.Empty(ed.Stamps.Changed(ed.FilesToSave(null, nonfixed)));
            ed.Save(null, nonfixed);
            Put(ed, 679);
            Assert.Empty(ed.Stamps.Changed(ed.FilesToSave(null, nonfixed)));       // its own writing is none of somebody else's
            File.SetLastWriteTimeUtc(nonfixed, DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(new[] { nonfixed }, ed.Stamps.Changed(ed.FilesToSave(null, nonfixed)));
        }

        [Theory]
        [InlineData("rune of honesty", "RuneOfHonesty")]
        [InlineData("TNT", "Tnt")]
        [InlineData("BIG KEY", "Bigkey")]
        [InlineData("X", "TypeX")]
        [InlineData("7", "TypeT7")]
        public void Any_type_name_gives_a_class_name(string name, string cls)
        {
            Assert.Equal(cls, TriggerNames.Pascal(name));
            new TriggerNames().SetClass(5, cls);
        }

        [Fact]
        public void A_door_replaced_by_another_stays_locked_and_a_marker_becomes_visible()
        {
            var ed = Open(9);
            const uint Lock = 0x8000, Open_ = 0x20000, Hidden = 0x40000;
            int cls = ed.Types[3645].Usecode, other = Enumerable.Range(600, 5000).First(t => t != 3645 && t < ed.Types.Loaded && ed.Types[t].Usecode == cls);
            SceneObject locked = Put(ed, 3645), open = Put(ed, 3645, 20400), marker = Put(ed, 1134, 20800), stone = Put(ed, 679, 21200);
            ed.SetFlags(new[] { locked }, Lock, true);
            ed.SetFlags(new[] { open }, Open_, true);
            ed.ReplaceType(new[] { locked.Source, open.Source }, other);
            Assert.Equal((Lock, Open_), (locked.Source.Flags & (Lock | Open_), open.Source.Flags & (Lock | Open_)));
            Assert.NotEqual(0u, marker.Source.Flags & Hidden);
            ed.ReplaceType(new[] { marker.Source }, 679);
            Assert.Equal(0u, marker.Source.Flags & Hidden);
            ed.ReplaceType(new[] { stone.Source }, Spawns.DetectorType);
            Assert.NotEqual(0u, stone.Source.Flags & Hidden);
        }

        [Fact]
        public void Scripts_that_run_each_other_end()
        {
            var ed = Open(11);
            string root = GameFolder.FindNear(AppContext.BaseDirectory).Root;
            ed.Scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
            var o = Put(ed, 679);
            ed.Nonfixed.SetLink(o.Source, 7);
            var names = new TriggerNames();
            var made = TriggerCompiler.Compile("each(class == any, link).run_script(OO1)\neach(class == any, link).run_script(OO1)", names, 1);
            Assert.True(made.Ok, string.Join("; ", made.Diagnostics));
            int slot = ed.Scripts.FreeSlot();
            ed.SetScriptOps(slot, made.Ops);
            ed.AddProperty(o, o.Source, PropertySegment.OoTrigger, slot, 0);
            var world = new SceneFiles(root).World(11, ed.Nonfixed, ed.Scripts, ed.Space, ed.Types, (x, y) => ed.GroundZ(x, y));
            // on a stack as small as the one the Windows program has
            Exception wrong = null;
            var t = new System.Threading.Thread(() =>
            {
                try { AfterScripts.Of(o.Source, 0, world); }
                catch (Exception e) { wrong = e; }
            }, 1536 * 1024);
            t.Start();
            Assert.True(t.Join(20000));
            Assert.Null(wrong);
        }

        [Fact]
        public void A_name_that_is_taken_is_refused()
        {
            var n = new TriggerNames();
            n.SetClass(5, "Door");
            n.NeedFree(5, "Door", n.TryClass, "class");
            Assert.Contains("class 5", Assert.Throws<ArgumentException>(() => n.NeedFree(6, "Door", n.TryClass, "class")).Message);
        }

        [Fact]
        public void Hits_to_kill_are_the_same_for_a_wide_range_of_damage()
        {
            static double Slowly(Odds d, int hp)
            {
                var e = new double[hp + 1];
                double lands = d.P.Where((_, i) => d.Min + i > 0).Sum();
                for (int h = 1; h <= hp; h++) e[h] = (1 + d.P.Select((p, i) => d.Min + i is > 0 and var x && x < h ? p * e[h - x] : 0).Sum()) / lands;
                return e[hp];
            }
            foreach (var (low, high, hp) in new[] { (1, 9999, 300), (-5, 12, 80), (3, 3, 10), (-20, 4, 33) })
            {
                var d = new Odds(low, Enumerable.Repeat(1.0 / (high - low + 1), high - low + 1).ToArray());
                Assert.Equal(Slowly(d, hp), CombatMath.ExpectedHits(d, hp), 6);
            }
        }

        [Fact]
        public void A_recovery_copy_is_known_as_long_as_it_holds_what_is_unsaved()
        {
            var store = new RecoveryCopies(temp, Path.Combine(temp, "game"));
            var parts = new[] { new RecoveryPart("books", null, new byte[] { 1, 2, 3 }) };
            var c = store.Write(parts, new[] { "x" }, 1, "by itself", 5);
            Assert.Null(store.Write(parts, new[] { "x" }, 1, "by itself", 5));
            Assert.Same(c, store.Last);
            Directory.Delete(c.Folder, true);
            Assert.NotNull(store.Write(parts, new[] { "x" }, 1, "by itself", 5));
            store.Write(Array.Empty<RecoveryPart>(), Array.Empty<string>(), 1, "by itself", 5);
            Assert.Null(store.Last);
        }
    }
}
