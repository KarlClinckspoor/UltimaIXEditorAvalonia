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
