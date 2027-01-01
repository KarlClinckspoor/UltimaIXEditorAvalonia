using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The open ends of pieces, and joining by them.</summary>
    public class PieceEndTests
    {
        static string Root()
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            string src = !string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "static")) ? env : GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(src == null, "Ultima IX game data not found");
            return src;
        }

        static PieceLibrary Library(string root)
        {
            var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            return new PieceLibrary(TypeTable.Load(GamePaths.Find(root, "static/types.dat")), m => m < sap.Count ? sap.Read(m) : null);
        }

        static List<MapObject> Fixed(string root, int map)
        {
            string f = GamePaths.Find(root, $"static/fixed.{map}");
            return ObjectMap.Load(File.Exists(f + ".orig") ? f + ".orig" : f, ObjectFileKind.Fixed).Objects.ToList();
        }

        // ---- made-up models

        static IEnumerable<(Vector3, Vector3, Vector3, bool)> Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool inwards, Vector3 middle)
        {
            // the drawn side of a face is the one from which its corners run clockwise
            bool seen = Vector3.Dot(Vector3.Cross(c - a, b - a), middle - a) > 0;
            if (seen != inwards) (b, d) = (d, b);
            yield return (a, b, c, false);
            yield return (a, c, d, false);
        }

        /// <summary>A square tube along y, 200 wide and 240 high, seen from inside or from outside, its ends open or closed.</summary>
        static List<(Vector3, Vector3, Vector3, bool)> Tube(bool inwards = true, bool closeBack = false, bool closeFront = false, float turn = 0)
        {
            Vector3 P(float x, float y, float z) => KitCatalog.ToMap(new Vector3(x, y, z), turn);
            var m = new Vector3(0, 0, 120);
            var t = new List<(Vector3, Vector3, Vector3, bool)>();
            t.AddRange(Quad(P(-100, -128, 0), P(-100, 128, 0), P(100, 128, 0), P(100, -128, 0), inwards, m));
            t.AddRange(Quad(P(-100, -128, 240), P(-100, 128, 240), P(100, 128, 240), P(100, -128, 240), inwards, m));
            t.AddRange(Quad(P(-100, -128, 0), P(-100, 128, 0), P(-100, 128, 240), P(-100, -128, 240), inwards, m));
            t.AddRange(Quad(P(100, -128, 0), P(100, 128, 0), P(100, 128, 240), P(100, -128, 240), inwards, m));
            if (closeBack) t.AddRange(Quad(P(-100, -128, 0), P(100, -128, 0), P(100, -128, 240), P(-100, -128, 240), inwards, m));
            if (closeFront) t.AddRange(Quad(P(-100, 128, 0), P(100, 128, 0), P(100, 128, 240), P(-100, 128, 240), inwards, m));
            return t;
        }

        [Fact]
        public void A_tube_has_two_ends_a_closed_one_fewer_and_a_block_none()
        {
            var ends = PieceEnds.Read(Tube());
            Assert.Equal(new[] { 90f, 270f }, ends.Select(e => e.Direction));
            Assert.All(ends, e => Assert.Equal((200f, 240f, 0f, 0f), (e.Width, e.Height, e.Place.X, e.Place.Z)));
            Assert.Equal(new[] { 128f, -128f }, ends.Select(e => e.Place.Y));
            Assert.Equal(90, Assert.Single(PieceEnds.Read(Tube(closeBack: true))).Direction);
            Assert.Empty(PieceEnds.Read(Tube(closeBack: true, closeFront: true)));
            Assert.Empty(PieceEnds.Read(Tube(inwards: false)));              // seen from outside: a hollow thing, no passage
            Assert.Empty(PieceEnds.Read(Tube(inwards: false, closeBack: true, closeFront: true)));
        }

        [Fact]
        public void A_turned_tube_keeps_its_ends()
        {
            var ends = PieceEnds.Read(Tube(turn: 35));
            Assert.Equal(2, ends.Count);
            Assert.Contains(ends, e => Math.Abs(e.Direction - 125) < 0.5f && Math.Abs(e.Width - 200) <= 1);
            Assert.Contains(ends, e => Math.Abs(e.Direction - 305) < 0.5f && e.Height == 240);
        }

        [Fact]
        public void A_corrections_line_adds_or_drops_an_end()
        {
            var c = PieceEnds.Corrections("# note\n610\tadd\t0 -256 -16\t270\t256 290\r\n7\tdrop\t1 2 3\n");
            Assert.Equal(2, c.Count);
            Assert.True(c[0].Add && c[0].Model == 610 && c[0].End.Place == new Vector3(0, -256, -16) && c[0].End.Direction == 270 && c[0].End.Width == 256 && c[0].End.Height == 290);
            Assert.False(c[1].Add);
        }

        [Theory]
        [InlineData(0), InlineData(35), InlineData(-135)]
        public void A_piece_put_to_an_end_faces_it_and_meets_it(float direction)
        {
            var own = new PieceEnd(new Vector3(-181, 182, 16), 45, 127, 230);
            var at = new Vector3(5000, 6000, 1200);
            var (position, yaw) = PieceEnd.Meet(at, direction, own);
            var back = position + KitCatalog.ToMap(own.Place, yaw);
            Assert.True(Vector3.Distance(back, at) <= PieceEnd.Sink + 1);
            Assert.Equal(180, Math.Abs(KitBuilding.Wrap(own.Direction + yaw - direction)), 0.01f);
        }

        /// <summary>Places are whole units: a turned piece goes a little into the other, or one sees through the slit.</summary>
        [Fact]
        public void A_turned_piece_leaves_no_slit_and_one_on_the_grid_touches()
        {
            var own = new PieceEnd(new Vector3(0, -256, 0), 270, 410, 288);
            for (int direction = -180; direction < 180; direction += 5)
            {
                var at = new Vector3(5000, 6000, 1200);
                var (position, yaw) = PieceEnd.Meet(at, direction, own);
                var outward = new Vector3(MathF.Cos(direction * MathF.PI / 180), MathF.Sin(direction * MathF.PI / 180), 0);
                float into = Vector3.Dot(at - position - KitCatalog.ToMap(own.Place, yaw), outward);
                if (direction % 90 == 0) Assert.Equal(0, into, 0.01f);
                else Assert.InRange(into, 2, 4);
            }
        }

        // ---- the game's

        [Fact]
        public void The_games_tunnels_and_corridors()
        {
            var lib = Library(Root());
            var straight = lib.EndsOf(1410);
            Assert.Equal(2, straight.Count);
            Assert.All(straight, e => Assert.Equal((410f, 288f, 0f), (e.Width, e.Height, e.Place.X)));
            Assert.Equal(new[] { -256f, 256f }, straight.Select(e => e.Place.Y).Order());
            Assert.Equal(3, lib.EndsOf(1421).Count);
            Assert.Single(lib.EndsOf(1442));
            Assert.Equal(256, Math.Abs(lib.EndsOf(1448)[0].Place.Z - lib.EndsOf(1448)[1].Place.Z));
            Assert.Empty(lib.EndsOf(666));
            Assert.Empty(lib.EndsOf(663));
            Assert.Equal(2, lib.EndsOf(1180).Count);            // one of them from names/piece-ends.txt
            Assert.Equal(new[] { 282f, 410f }, lib.EndsOf(1439).Select(e => e.Width).Order());
            Assert.Contains(lib.EndsOf(516), e => e.Direction == 45);
            Assert.Equal((256f, 290f), (Assert.Single(lib.EndsOf(3369)).Width, lib.EndsOf(3369)[0].Height));     // of a thick rim, the passage
            // doorways have an end, but are no passages
            Assert.Equal(96, Assert.Single(lib.EndsOf(659)).Width);
            Assert.False(lib.IsPassage(659));
            Assert.False(lib.IsPassage(657));
            Assert.True(lib.IsPassage(675));
        }

        [Fact]
        public void Covetous_is_joined_end_to_end()
        {
            string root = Root();
            var lib = Library(root);
            var four = new EndMap(lib, Fixed(root, 19)).Ends;
            Assert.InRange(four.Count, 145, 158);
            var joined = four.Where(e => !e.Open).ToList();
            // the makers' corridors end at the doorways of their rooms too
            Assert.InRange(joined.Count, 130, 145);
            Assert.InRange(joined.Count(e => e.End.IsDoor), 4, 12);
            Assert.All(joined.Where(e => e.End.IsDoor), e => Assert.False(e.Joined.End.IsDoor));
            Assert.All(four.Where(e => !e.Open), e => Assert.Same(e, e.Joined.Joined));
        }

        /// <summary>Take a piece away and ask what fits: the makers' piece, where they had it, is among the first few.</summary>
        [Fact]
        public void The_makers_choice_is_near_the_top_and_in_its_place()
        {
            string root = Root();
            var lib = Library(root);
            var use = new JoinUse();
            var maps = new[] { 16, 17, 18, 19, 35 }.Select(n => new EndMap(lib, Fixed(root, n))).ToList();
            foreach (var m in maps) use.Add(m);
            int all = 0, first = 0, placed = 0, few = 0;
            foreach (var m in maps)
            {
                var types = m.Ends.Select(e => e.Object.Type).Distinct().ToList();
                foreach (var e in m.Ends.Where(e => !e.Open && e.End.Fits(e.Joined.End)))
                {
                    all++;
                    var choices = EndMap.Choices(lib, e, types, use);
                    var o = e.Joined.Object;
                    int at = choices.Select(c => c.Type).Distinct().ToList().IndexOf(o.Type);
                    if (at is >= 0 and < 5) first++;
                    if (choices.Count <= 30) few++;
                    if (choices.Any(c => c.Type == o.Type && Vector3.Distance(c.Placement.Position, new Vector3(o.MapX, o.MapY, o.Z)) <= 4)) placed++;
                }
            }
            TestContext.Current.SendDiagnosticMessage($"{all} joins: {first} among the first five, {placed} within 4 units, {few} with at most 30 choices");
            Assert.True(all > 400);
            Assert.True(first > 0.8 * all, $"{first} of {all} among the first five");
            Assert.True(placed > 0.9 * all, $"{placed} of {all} in place");
            Assert.True(few > 0.95 * all);
        }

        [Fact]
        public void One_card_for_each_result()
        {
            var lib = Library(Root());
            var at = new PlacedEnd { Object = Fixed(Root(), 19)[0], End = lib.EndsOf(1410)[0], Place = new Vector3(4000, 4000, 1000), Direction = 35 };
            int Cards(int type) => EndMap.Choices(lib, at, new[] { type }, null).Count;
            Assert.Equal(1, Cards(1410));       // the same either way round
            Assert.Equal(3, Cards(1421));       // a T: left, right and both
            Assert.Equal(1, Cards(1414));       // a crossing
            Assert.Equal(2, Cards(1448));       // up or down
            Assert.Equal(1, Cards(1439));       // only its wide end fits
            Assert.True(EndMap.Choices(lib, at, new[] { 1442, 1410 }, null)[^1].DeadEnd);
            Assert.Empty(EndMap.Choices(lib, at, new[] { 675, 663 }, null));
        }

        [Fact]
        public void A_ring_closes_and_a_piece_in_another_is_noticed()
        {
            string root = Root();
            var lib = Library(root);
            string file = Path.GetTempFileName();
            try
            {
                File.Copy(GamePaths.Find(root, "static/fixed.19"), file, true);
                var target = ObjectMap.Load(file, ObjectFileKind.Fixed);
                int before = target.Objects.Count;
                MapObject Put(KitPlacement p)
                {
                    target.BeginEdit("test");
                    var o = target.Add(KitBuilding.Template(target, null, p.Type), null, p.MapX, p.MapY, p.Z);
                    o.SetRotation(p.Rotation);
                    target.EndEdit();
                    return o;
                }
                List<MapObject> Mine() => target.Objects.Skip(before).ToList();
                var ring = new List<MapObject> { Put(new KitPlacement(1422, new Vector3(1500, 1500, 9000), 35)) };
                int bends = lib.EndsOf(1422).Count(e => e.Fits(lib.EndsOf(1410)[0]));
                Assert.Equal(2, bends);
                float direction = 0;
                for (int i = 1; i < 4; i++)
                {
                    var map = new EndMap(lib, ring);
                    var next = i == 1 ? map.Ends.Last() : map.NextOf(ring[^1], direction);
                    direction = next.Direction;
                    // always the bend that turns the same way
                    int from = next.Number;
                    var c = EndMap.ByEnd(lib, next, 1422, 1 - from);
                    Assert.Equal(0, map.Overlap(c.Placement));
                    Assert.Equal(i == 3, map.Closes(next, c));
                    Assert.False(map.Closes(next, EndMap.ByEnd(lib, next, 1422, from)));
                    ring.Add(Put(c.Placement));
                }
                var closed = new EndMap(lib, ring);
                Assert.Equal(8, closed.Ends.Count);
                Assert.All(closed.Ends, e => Assert.False(e.Open));
                Assert.All(closed.Ends, e => Assert.True(Vector3.Dot(e.Place - e.Joined.Place, new Vector3(e.Out, 0)) > 0, "a slit at a join"));
                // another piece on top of the first
                Assert.True(closed.Overlap(new KitPlacement(1410, new Vector3(1500, 1500, 9000), 35)) > EndMap.MostOverlap);
            }
            finally { File.Delete(file); }
        }

        [Fact]
        public void A_piece_is_placed_in_one_step_and_comes_out_again()
        {
            string root = Root();
            var fx = ObjectMap.Load(GamePaths.Find(root, "static/fixed.19"), ObjectFileKind.Fixed);
            var t = TerrainMap.Load(GamePaths.Find(root, "static/terrain.19"));
            var space = new MapSpace(t.Width, t.Height);
            var ed = new MapEditor(19, fx, null, SceneObjects.Build(fx, null, space, null), space, new TerrainRaster(t)) { Terrain = t };
            int before = ed.Fixed.Objects.Count;
            var was = ed.Fixed.Data.ToArray();
            var o = ed.PlacePiece(new KitPlacement(1410, new Vector3(1500, 1500, 3000), 35));
            Assert.Equal(before + 1, ed.Fixed.Objects.Count(x => !x.Removed));
            Assert.Equal(35, KitCatalog.UprightYaw(o.Source.Rotation).Value, 0.1f);
            ed.Undo();
            Assert.Equal(was, ed.Fixed.Data.ToArray());
        }
    }
}
