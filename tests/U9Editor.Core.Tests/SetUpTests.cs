using System;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Formats.Books;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class SetUpTests
    {
        static MapEditor Open(int map, TriggerScripts scripts = null)
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t))
            {
                Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root), Scripts = scripts ?? TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx")),
                Books = BookTexts.Load(BookTexts.FilesIn(System.IO.Path.GetDirectoryName(GamePaths.Find(root, "static/types.dat"))).First()),
            };
        }

        static SceneObject Put(MapEditor ed, int type, int x, int y) => ed.Place(ObjectFileKind.Nonfixed, type, x, y, ed.GroundZ(x, y));
        static (int A, int B) Prop(SceneObject o, int id) => o.Source.Map.PropertiesOf(o.Source).Where(p => p.Id == id).Select(p => (p.A, p.B)).Single();

        [Fact]
        public void A_lever_sends_the_class_of_the_door_an_order()
        {
            var ed = Open(9);
            SceneObject lever = Put(ed, 3773, 60000, 60000), door = Put(ed, 3645, 60500, 60000);
            Assert.True(SetUps.IsLever(lever.Source, ed.Types, null) && SetUps.IsDoor(door.Source, ed.Types) && !SetUps.IsDoor(lever.Source, ed.Types));
            byte[] before = ed.Nonfixed.ToBytes();
            int used = Enumerable.Range(1, ed.Scripts.Count - 1).Count(ed.Scripts.IsUsed);
            SetUps.LeverOpensDoor(ed, lever, new[] { door }, locked: true);
            var (a, b) = Prop(lever, PropertySegment.OoTrigger);
            Assert.Equal(a, b);
            Assert.True(door.Source.Link > 0 && lever.Source.Link == door.Source.Link && (door.Source.Flags & 0x8000) != 0);
            // by type 3645 the game would not find it: seen in the game
            Assert.Equal(new[] { (TriggerOp.SetLink, 0, door.Source.Link), (TriggerOp.Activate, 1096, 2), (TriggerOp.End, 0, 0) }, ed.Scripts[a].Select(o => (o.Command, (int)o.A, (int)o.B)));
            Assert.Throws<InvalidOperationException>(() => SetUps.LeverOpensDoor(ed, lever, new[] { door }, true));
            Assert.Equal("a lever opens a door", ed.Undo());
            Assert.Equal(before, ed.Nonfixed.ToBytes());
            Assert.Equal(used, Enumerable.Range(1, ed.Scripts.Count - 1).Count(ed.Scripts.IsUsed));
        }

        /// <summary>A script looks ten points each way unless it has a range of its own: everything a set-up makes must be in reach, also after it moved.</summary>
        [Fact]
        public void Scripts_reach_what_they_work_from_both_ends_of_a_way()
        {
            var ed = Empty();
            var from = new Vector3(60000, 60000, ed.GroundZ(60000, 60000));
            int RangeOf(SceneObject o, bool second = false) { var (a, b) = Prop(o, PropertySegment.OoTrigger); return ed.Scripts[second ? b : a].Where(x => x.Command == TriggerOp.Range).Select(x => x.RangeUnits).DefaultIfEmpty(TriggerOp.DefaultRange).First(); }

            SceneObject lever = Put(ed, 3773, 60000, 60000), door = Put(ed, 3645, 61600, 60000);
            SetUps.LeverOpensDoor(ed, lever, new[] { door }, locked: true);
            Assert.InRange(RangeOf(lever), 1601, 2200);
            ed.Undo();
            ed.Remove(door);
            door = Put(ed, 3645, 60000 + 41 * 128, 60000);
            Assert.Throws<InvalidOperationException>(() => SetUps.LeverOpensDoor(ed, lever, new[] { door }, true));

            SetUps.LiftBetween(ed, from, from + new Vector3(3000, 0, 0), SetUps.LiftStarts.SteppedOn, Array.Empty<SceneObject>(), 70);
            Assert.InRange(RangeOf(Assert.Single(New(ed, 2032))), 3001, 4000);
            ed.Undo();

            var button = Put(ed, 1022, 59400, 60000);
            var stone = Put(ed, 679, 60000, 60000);
            SetUps.Slide(ed, new[] { stone }, new[] { button }, new Vector3(1200, 0, 0), 3);
            Assert.InRange(RangeOf(button), 1801, 2200);
            ed.Undo();

            SetUps.Trap(ed, from, 30 * 128, "FIRE", 10, 2);
            Assert.InRange(RangeOf(Assert.Single(New(ed, Spawns.DetectorType))), 1921, 2400);
            Assert.InRange(RangeOf(Assert.Single(New(ed, 1094))), 1921, 2400);
            ed.Undo();

            SceneObject chair = Put(ed, 679, 61800, 60000), own = Put(ed, 3645, 60000, 60300);
            SetUps.OnlyIndoors(ed, new[] { chair, own }, from - new Vector3(1900, 1900, 0), from + new Vector3(1900, 1900, 300));
            var zone = Assert.Single(New(ed, Spawns.DetectorType));
            Assert.InRange(RangeOf(zone), 1801, 2200);
            Assert.InRange(RangeOf(zone, true), 1801, 2200);
            Assert.Equal((zone.Source.Link, 0), (chair.Source.Link, own.Source.Link));       // the house keeps its door
        }

        static MapEditor Empty()
        {
            var ed = Open(9);
            foreach (var o in ed.Objects.All.Where(o => MathF.Abs(o.Source.MapX - 60000) < 6000 && MathF.Abs(o.Source.MapY - 60000) < 6000).ToList()) ed.Remove(o);
            return ed;
        }

        /// <summary>The scripts of the thing made: each object the machine consists of is reached by the one that should reach it.</summary>
        static AfterScripts Run(MapEditor ed, SceneObject from, int script = 0) =>
            AfterScripts.Of(from.Source, script, new SceneFiles(GameFolder.FindNear(AppContext.BaseDirectory).Root).World(9, ed.Nonfixed, ed.Scripts, ed.Space, ed.Types));

        static System.Collections.Generic.List<SceneObject> New(MapEditor ed, int type) =>
            ed.Objects.All.Where(o => !o.Source.Removed && o.Source.Type == type && MathF.Abs(o.Source.MapX - 60000) < 6000 && MathF.Abs(o.Source.MapY - 60000) < 6000).ToList();

        [Fact]
        public void A_lift_goes_from_the_first_place_to_the_second_as_the_game_wires_its_own()
        {
            var ed = Empty();
            byte[] before = ed.Nonfixed.ToBytes();
            var from = new Vector3(60000, 60000, ed.GroundZ(60000, 60000));
            SetUps.LiftBetween(ed, from, from + new Vector3(0, 0, 500), SetUps.LiftStarts.SteppedOn, Array.Empty<SceneObject>(), 70);
            var lift = Assert.Single(New(ed, 2032));
            var track = New(ed, 1134).OrderBy(m => m.Source.Link).ToList();
            Assert.Equal(new[] { lift.Source.Link, lift.Source.Link + 1 }, track.Select(m => m.Source.Link));
            Assert.Equal(500, track[1].Source.Z - track[0].Source.Z);
            Assert.DoesNotContain(ed.Nonfixed.Objects, o => !o.Removed && o.Type == 1134 && o.Link == lift.Source.Link + 2);
            Assert.NotEqual(lift.Source.Link + 2, ed.FreeLink());        // or the next marker placed would be a third stop
            var ends = Run(ed, lift).Changed.Single(c => c.Source == lift.Source);
            Assert.InRange(ends.Position.Z, track[1].Source.Z - 3, track[1].Source.Z + 3);
            ed.Undo();
            Assert.Equal(before, ed.Nonfixed.ToBytes());

            var lever = Put(ed, 1022, 60300, 60000);
            SetUps.LiftBetween(ed, from, from + new Vector3(1000, 0, 0), SetUps.LiftStarts.ByLever, new[] { lever }, 70);
            Assert.Contains(Run(ed, lever).Changed, c => c.Source.Type == 2032 && c.Position.X > 60900);
            Assert.Throws<InvalidOperationException>(() => SetUps.LiftBetween(ed, from, from + new Vector3(5000, 0, 0), SetUps.LiftStarts.ByItself, Array.Empty<SceneObject>(), 70));
            Assert.Throws<InvalidOperationException>(() => SetUps.LiftBetween(ed, from, from + new Vector3(1000, 0, 0), SetUps.LiftStarts.ByLever, new[] { lever }, 70));       // has a script now
        }

        [Fact]
        public void Scenery_slides_as_a_loose_thing_with_its_turn_and_back_again()
        {
            var ed = Empty();
            int z = ed.GroundZ(60000, 60000);
            var rock = ed.Place(ObjectFileKind.Fixed, 5303, 60000, 60000, z);
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1);
            ed.Rotate(rock, turn);
            var lever = Put(ed, 1022, 60400, 60000);
            int scenery = ed.Fixed.Objects.Count(o => !o.Removed);
            SetUps.Slide(ed, new[] { rock }, new[] { lever }, new Vector3(0, 600, 0), 3);
            Assert.Equal(scenery - 1, ed.Fixed.Objects.Count(o => !o.Removed));
            var loose = Assert.Single(New(ed, 5303));
            Assert.True(loose.Kind == ObjectFileKind.Nonfixed && MathF.Abs(Quaternion.Dot(loose.Source.Rotation, turn)) > 0.999f && (loose.Source.Flags & 2) != 0);
            Assert.InRange(Run(ed, lever).Changed.Single(c => c.Source == loose.Source).Position.Y, 60595, 60605);
            // the command that slides has eight bits for the place to go to
            Assert.All(ed.Scripts[Prop(lever, PropertySegment.OoTrigger).A].Where(o => o.Command == 0x1B), o => Assert.Contains(ed.Nonfixed.Objects, m => !m.Removed && m.Type == 1134 && m.Link == o.B >> 8));
            ed.Undo();
            Assert.Equal(scenery, ed.Fixed.Objects.Count(o => !o.Removed));
            Assert.Throws<InvalidOperationException>(() => SetUps.Slide(ed, new[] { rock }, new[] { lever }, new Vector3(0, 2000, 0), 3));
        }

        [Fact]
        public void Every_second_stone_is_away_in_turn()
        {
            var ed = Empty();
            var stones = Enumerable.Range(0, 5).Select(i => Put(ed, 679, 59000 + 250 * i, 60000)).Reverse().ToList();
            SetUps.ComeAndGo(ed, stones, true, 6);
            var timer = Assert.Single(New(ed, 1094));
            Assert.Equal((0x51, 1200), Prop(timer, 0x3F));
            var row = New(ed, 679).OrderBy(s => s.Source.MapX).ToList();
            Assert.Equal(2, row.Select(s => s.Source.Link).Distinct().Count());
            for (int script = 0; script < 2; script++)
            {
                var away = Run(ed, timer, script).Changed.Where(c => !c.Shown).Select(c => row.FindIndex(r => r.Source == c.Source)).Order();
                Assert.Equal(script == 0 ? new[] { 1, 3 } : new[] { 0, 2, 4 }, away);
            }
        }

        [Fact]
        public void A_zone_starts_what_shoots_or_hurts_and_stops_it()
        {
            var ed = Empty();
            var at = new Vector3(60000, 60000, ed.GroundZ(60000, 60000));
            foreach (var make in new Func<string>[] { () => SetUps.Trap(ed, at, 256, "FIRE", 10, 2), () => SetUps.Shooter(ed, at + new Vector3(0, 1200, 200), at, 384, true, false, 2), () => SetUps.Shooter(ed, at + new Vector3(0, 1200, 200), at, 384, false, true, 2) })
            {
                make();
                var (zone, timer) = (Assert.Single(New(ed, Spawns.DetectorType)), Assert.Single(New(ed, 1094)));
                Assert.Equal((3, 200), Prop(timer, 0x3F));
                Assert.NotEqual(0u, zone.Source.Flags & 0x40000);        // without it the game never sets a zone off
                var (comes, leaves) = Prop(zone, PropertySegment.OoTrigger);
                int Order(int slot) => ed.Scripts[slot].Single(o => o.Command == TriggerOp.Activate).B;
                Assert.Equal((0x8000, 0), (Order(comes), Order(leaves)));
                var links = new ScriptLinks(new SceneFiles(GameFolder.FindNear(AppContext.BaseDirectory).Root).World(9, ed.Nonfixed, ed.Scripts, ed.Space, ed.Types));
                Assert.Equal(timer.Source, Assert.Single(links.Of(zone.Source)).To);
                ed.Undo();
            }
            SetUps.Fountain(ed, at, 0x745, 0x14000);
            Assert.Equal(0x14000u, Assert.Single(New(ed, 0x745)).Source.Flags & 0x1C000);
        }

        [Fact]
        public void A_new_thing_has_the_model_of_its_picture()
        {
            var ed = Open(46);          // has none of this door, and the first on another map is a round stone
            var door = Put(ed, 3645, 16000, 16000);
            Assert.Equal(ed.Types[3645].DefaultModel, door.Source.Model);
        }

        [Fact]
        public void A_text_is_written_and_named_and_scenery_has_none()
        {
            var ed = Open(9);
            var oil = Put(ed, 968, 60000, 60000);
            SetUps.TextOnPickUp(ed, oil, "Oil", "Two\nlines");
            Assert.Equal("Two\r\nlines", ed.Books.Get(Prop(oil, 0x5A).A).Value.Text);
            Assert.NotNull(SetUps.WhyNoText(ed, ed.Objects.All.First(o => o.Kind == ObjectFileKind.Fixed)));
            ed.Undo();
            Assert.DoesNotContain(oil.Source.Map.PropertiesOf(oil.Source), p => p.Id == 0x5A);
        }

        [Theory]
        [InlineData(9)]
        [InlineData(46)]
        public void Both_ways_arrive_beside_the_other_place(int to)
        {
            var one = Open(9);
            var two = to == 9 ? one : Open(to, one.Scripts);
            var z = one.Nonfixed.Objects.First(o => !o.Removed && o.Type == 1111 && one.Nonfixed.PropertiesOf(o).Any(p => p.Id == PropertySegment.OoTrigger) && one.Nonfixed.PropertiesOf(o).Any(p => p.Id == PropertySegment.TriggerArea));
            var segment = one.Nonfixed.Data.AsSpan(one.Nonfixed.DataStart + z.PropertyOffset, 16).ToArray();
            Vector3 a = new(64000, 62000, one.GroundZ(64000, 62000)), b = to == 9 ? new(67000, 62000, one.GroundZ(67000, 62000)) : new(16000, 16000, two.GroundZ(16000, 16000));
            byte[] before = one.Nonfixed.ToBytes(), there = two.Nonfixed.ToBytes();
            SetUps.ThereAndBack(new(one, a), new(two, b), z.Raw, segment);
            var links = new MapLinks(one.Scripts, n => n == 9 ? one.Nonfixed : n == to ? two.Nonfixed : null);
            void Way(int from, Vector3 at, int dest, Vector3 lands)
            {
                var l = Assert.Single(links.From(from), l => l.Zone.MapX == (int)at.X && l.Zone.MapY == (int)at.Y && l.Zone.Type == 1111);
                var arrival = Assert.Single(l.Arrivals);
                Assert.Equal(dest, l.DestinationMap);
                Assert.InRange(Vector2.Distance(new(arrival.Object.MapX, arrival.Object.MapY), new(lands.X, lands.Y)), 300, 420);
                var size = Spawns.ZoneOf(l.Zone);
                Assert.Equal((256, 256), (size.Width, size.Depth));
            }
            Way(9, a, to, b);
            Way(to, b, 9, a);
            if (two != one) two.Undo();
            one.Undo();
            Assert.Equal(before, one.Nonfixed.ToBytes());
            Assert.Equal(there, two.Nonfixed.ToBytes());
            Assert.Throws<InvalidOperationException>(() => SetUps.ThereAndBack(new(one, a), new(one, a + new Vector3(500, 0, 0)), z.Raw, segment));
        }

        [Fact]
        public void Furniture_shows_as_the_houses_of_the_game_show_theirs()
        {
            var ed = Open(9);
            SceneObject chair = Put(ed, 2187, 60000, 60000), linked = Put(ed, 2187, 60200, 60000);
            ed.SetObjectLink(linked, 77);
            byte[] before = ed.Nonfixed.ToBytes();
            string said = SetUps.OnlyIndoors(ed, new[] { chair, linked }, new(59800, 59800, 2000), new(60400, 60300, 2300));
            Assert.Contains("1 always", said);
            Assert.Equal(77, linked.Source.Link);
            var zone = ed.Objects.All.Single(o => !o.Source.Removed && o.Source.Type == Spawns.DetectorType && o.Source.Link == chair.Source.Link);
            Assert.InRange(chair.Source.Link, MapEditor.FirstWipedLink, MapEditor.LastWipedLink);
            Assert.Equal(StandingGround.AbsentFlags, chair.Source.Flags & StandingGround.AbsentFlags);
            var like = ed.Nonfixed.Objects.First(o => !o.Removed && o.Type == Spawns.DetectorType && o != zone.Source && o.Link > 0 && ed.Scripts[o.Properties.TriggerSlots().First()].Length == 2);
            Assert.Equal(like.Properties.TriggerSlots().Select(s => string.Join(' ', ed.Scripts[s])), zone.Source.Properties.TriggerSlots().Select(s => string.Join(' ', ed.Scripts[s])));
            var size = Spawns.ZoneOf(zone.Source);
            Assert.InRange(size.Width, 720, 740);
            Assert.Equal(0, size.Who);
            ed.Undo();
            Assert.Equal(before, ed.Nonfixed.ToBytes());
        }
    }
}
