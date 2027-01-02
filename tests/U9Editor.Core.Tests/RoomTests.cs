using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Rooms made of painted squares: which piece stands where, doorways, and keeping them.</summary>
    public class RoomTests
    {
        static readonly RoomFamily Brick = RoomFamily.Named("brick"), Cave = RoomFamily.Named("cave"), Light = RoomFamily.Named("cave, light rock");

        static Room Painted(RoomFamily f, params (int, int)[] squares) => Room.At(f, new Vector3(20000, 20000, 1073), 0).Painted(squares, false);
        static string Count(Room r) => string.Join(" ", r.Places().Values.Select(Room.RoleOf).GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"));

        [Fact]
        public void Each_shape_gets_its_tiles_walls_and_corners()
        {
            Assert.Equal("4 OuterCorner", Count(Painted(Brick, (0, 0))));
            // four along, two of them wide going up, three high
            var ell = Room.Rectangle((0, 0), (3, 0)).Concat(Room.Rectangle((0, 1), (1, 2))).ToArray();
            Assert.Equal(8, ell.Length);
            Assert.Equal("2 Tile 8 Wall 5 OuterCorner 1 InnerCorner", Count(Painted(Brick, ell)));
            var ring = Painted(Brick, Room.Rectangle((0, 0), (2, 2)).Where(s => s != (1, 1)).ToArray());
            Assert.Equal("8 Wall 4 OuterCorner 4 InnerCorner", Count(ring));
            // squares that touch at a corner only: two corners there
            var two = Painted(Brick, (0, 0), (1, 1));
            Assert.Equal("8 OuterCorner", Count(two));
            Assert.Equal(new[] { 1, 4 }, new[] { two.Places()[new(1, 1)], two.Places()[new(1, 1, 1)] }.Order());
            Assert.Equal("2 Wall 4 OuterCorner", Count(two.Painted(new[] { (1, 1) }, true).Painted(new[] { (1, 0) }, false)));
        }

        [Fact]
        public void Every_family_can_make_every_shape_at_every_turn()
        {
            var random = new Random(5);
            foreach (var f in RoomFamily.All)
                foreach (float turn in new[] { 0f, 35, 90, 200 })
                {
                    var r = Room.At(f, new Vector3(20000, 20000, 1000), turn).Painted(Enumerable.Range(0, 30).Select(_ => (random.Next(7), random.Next(7))), false);
                    var plan = r.Plan();
                    Assert.Equal(r.Places().Count, plan.Count);
                    // the corners of each piece, turned as it stands, are painted squares and the others are not
                    foreach (var (key, p) in plan)
                    {
                        var piece = f.Piece(p.Type);
                        var middle = p.Position + KitCatalog.ToMap(new Vector3(piece.Middle, 0), p.Yaw);
                        for (int c = 0; c < 4; c++)
                        {
                            float a = (45 + 90 * c) * MathF.PI / 180;
                            var at = middle + KitCatalog.ToMap(new Vector3(MathF.Cos(a), MathF.Sin(a), 0) * f.Square * 0.5f, p.Yaw);
                            bool inside = r.Squares.Contains(r.SquareAt(new Vector2(at.X, at.Y)));
                            if ((piece.Corners >> c & 1) == 1) Assert.True(inside, $"{f.Name} {p} corner {c}");
                            else if (r.CornersAt(key.X, key.Y) is not (5 or 10)) Assert.False(inside, $"{f.Name} {p} corner {c}");
                        }
                    }
                }
        }

        [Fact]
        public void A_hole_leads_to_a_room_whose_shaft_touches_its_own()
        {
            var key = new RoomKey(1, 1);
            foreach (var (f, down, up, by) in new[] { (Brick, 701, 700, 576), (Brick, 689, 700, 576), (RoomFamily.Named("mossy brick"), 3315, 3317, 480), (Cave, 2742, 2744, 640) })
            {
                var r = Painted(f, Room.Rectangle((0, 0), (1, 1)).ToArray()).With(key, down);
                var low = r.Beyond(key, true);
                Assert.Equal((up, (float)-by), (low.Chosen[key], low.Origin.Z - r.Origin.Z));
                Assert.Null(low.Beyond(key, true));
                Assert.Equal(r.Origin, low.With(key, up).Beyond(key, false).Origin);
            }
            Assert.Null(Painted(Brick, Room.Rectangle((0, 0), (1, 1)).ToArray()).Beyond(key, true));
        }

        [Fact]
        public void A_rectangle_is_what_the_old_tool_built()
        {
            string root = Root();
            var map = ObjectMap.Load(Original(root, 10), ObjectFileKind.Fixed);
            var types = TypeTable.Load(GamePaths.Find(root, "static/types.dat"));
            using var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            var kit = KitCatalog.Build(10, map.Objects, types, m => m < sap.Count ? sap.Read(m) : null, null);
            var old = KitBuilding.Room(kit, 663, new[] { 666 }, 664, new Vector2(20000, 20000), new Vector2(21152, 20000), new Vector2(20000, 20640), 1073);
            // its corner stands on the corner pillar, which is 64 inside the first square
            var now = Room.At(Brick, new Vector3(20064, 20064, 1073), 0).Painted(Room.Rectangle((0, 0), (4, 2)), false).Plan().Values;
            string Say(KitPlacement p) => $"{p.Type} {p.MapX} {p.MapY} {p.Z}" + (p.Type == 663 ? "" : $" {MathF.Round(KitBuilding.Wrap(p.Yaw + 0.1f))}");
            Assert.Equal(old.Select(Say).Order(), now.Select(Say).Order());
        }

        [Fact]
        public void Walls_of_caves_are_as_thick_as_their_neighbours()
        {
            static void Agree(Room r)
            {
                var types = r.Types();
                Assert.NotNull(types);
                var places = r.Places();
                int Rim(RoomKey k, int side) { var p = r.Family.Piece(types[k]); return p.Rims[(side + 4 - Room.Quarters(p, places[k])) % 4]; }
                foreach (var k in places.Keys)
                {
                    if (places.ContainsKey(new(k.X + 1, k.Y)) && ((places[k] & 1) == 0) != ((places[k] & 8) == 0)) Assert.Equal(Rim(k, 0), Rim(new(k.X + 1, k.Y), 2));
                    if (places.ContainsKey(new(k.X, k.Y + 1)) && ((places[k] & 1) == 0) != ((places[k] & 2) == 0)) Assert.Equal(Rim(k, 1), Rim(new(k.X, k.Y + 1), 3));
                }
            }
            foreach (var f in new[] { Cave, Light })
            {
                var r = Painted(f, Room.Rectangle((0, 0), (3, 2)).ToArray());
                Agree(r);
                int fits = 0, openings = 0;
                foreach (var key in r.Places().Where(p => Room.RoleOf(p.Value) == RoomRole.Wall).Select(p => p.Key))
                    foreach (var o in f.Of(RoomRole.Opening))
                    {
                        openings++;
                        var with = r.With(key, o.Type);
                        if (with.Types() is not { } t) continue;
                        fits++;
                        Assert.Equal(o.Type, t[key]);
                        Agree(with);
                    }
                Assert.Equal(openings, fits);
            }
            // two wide openings side by side agree as they are; a wide one beside a narrow one does not
            var two = Painted(Cave, Room.Rectangle((0, 0), (3, 2)).ToArray()).With(new(1, 0), 1320);
            Assert.NotNull(two.With(new(2, 0), 1320).Types());
            Assert.Null(two.With(new(2, 0), 1318).Types());
        }

        [Fact]
        public void A_doorway_takes_the_corridors_of_its_size_and_no_other_doorway()
        {
            var lib = Library(Root());
            PieceEnd Door(int t) => Room.DoorOf(lib, t);
            PieceEnd narrow = lib.EndsOf(674)[0], wide = lib.EndsOf(675)[0], round = lib.EndsOf(1180)[0];
            Assert.Equal((true, true, false), (Door(659).Fits(narrow), Door(659).Fits(wide), Door(659).Fits(round)));
            Assert.Equal((false, true, false), (Door(657).Fits(narrow), Door(657).Fits(wide), Door(657).Fits(round)));
            Assert.True(Door(1175).Fits(round) && round.Fits(Door(1175)));
            Assert.False(Door(659).Fits(Door(659)));
            Assert.Null(RoomFamily.Named("mossy brick, deep").Piece(3320).Door);           // a drain pipe
            foreach (int t in new[] { 1318, 1319, 1320, 1550, 1551, 1552 }) Assert.Equal(288, Door(t).Height, 1f);
            Assert.False(lib.IsPassage(659));
            Assert.True(lib.IsPassage(674));
            // the round tunnel's end is 16 lower than the doorway's floor, whichever of the two is put to the other
            Assert.Equal(-16, PieceEnd.Meet(new Vector3(0, 0, 0), 0, round with { Place = default }, Door(1175)).Position.Z);
            Assert.Equal(16, PieceEnd.Meet(new Vector3(0, 0, 0), 0, Door(1175) with { Place = default }, round).Position.Z);
        }

        [Fact]
        public void The_makers_put_corridors_where_the_doorways_have_their_ends()
        {
            string root = Root();
            var lib = Library(root);
            int doors = 0, joined = 0;
            foreach (int n in new[] { 10, 11, 12, 13, 30 })
                foreach (var e in new EndMap(lib, ObjectMap.Load(Original(root, n), ObjectFileKind.Fixed).Objects).Ends.Where(e => e.End.IsDoor))
                {
                    doors++;
                    if (e.Joined != null) joined++;
                }
            Assert.True(doors > 50 && joined > doors * 0.6, $"{joined} of {doors}");
        }

        // ---- on a map

        static string Root()
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            string src = !string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "static")) ? env : TestGame.Folder()?.Root;
            Assert.SkipWhen(src == null, "Ultima IX game data not found");
            return src;
        }

        static string Original(string root, int map) => GamePaths.Find(root, $"static/fixed.{map}") is var f && File.Exists(f + ".orig") ? f + ".orig" : f;

        static PieceLibrary Library(string root)
        {
            var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            return new PieceLibrary(TypeTable.Load(GamePaths.Find(root, "static/types.dat")), m => m < sap.Count ? sap.Read(m) : null);
        }

        static MapEditor Editor(string root, ObjectMap fx = null)
        {
            var t = TerrainMap.Load(GamePaths.Find(root, "static/terrain.10"));
            fx ??= ObjectMap.Load(Original(root, 10), ObjectFileKind.Fixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(10, fx, null, SceneObjects.Build(fx, null, space, null), space, new TerrainRaster(t)) { Terrain = t };
        }

        // high over the map, where nothing else is
        static Room Free(RoomFamily f, float turn, (int, int) a, (int, int) b) => Room.At(f, new Vector3(20000, 20000, 9000), turn).Painted(Room.Rectangle(a, b), false);
        static Room Only(MapEditor ed) => Assert.Single(ed.Rooms());
        static EndMap Ends(MapEditor ed, PieceLibrary lib) => new(lib, ed.Fixed.Objects.Where(o => o.Z > 8000));

        [Fact]
        public void A_stroke_exchanges_only_what_changes_and_leaves_what_was_changed_by_hand()
        {
            var ed = Editor(Root());
            byte[] before = ed.Fixed.ToBytes();
            ed.ChangeRoom(Free(Brick, 35, (0, 0), (3, 3)), "room");
            var first = Only(ed);
            Assert.Equal(25, first.Pieces.Count);
            ed.ChangeRoom(first.Painted(new[] { (4, 0), (4, 1) }, false), "paint");
            var second = Only(ed);
            Assert.Equal(new[] { new RoomKey(4, 0), new(4, 1), new(4, 2) }, first.Pieces.Where(p => p.Value.Removed).Select(p => p.Key).OrderBy(k => k.Y));
            Assert.Equal(22, first.Pieces.Count(p => second.Pieces.GetValueOrDefault(p.Key) == p.Value));
            ed.Undo();
            Assert.Equal(first.Pieces.Values.ToHashSet(), Only(ed).Pieces.Values.ToHashSet());
            ed.Redo();
            Assert.Equal(20 - 2, Only(ed).Squares.Count);

            // one wall moved, one deleted: a stroke that reaches them leaves them
            RoomKey moved = new(0, 1), gone = new(0, 2);
            var wall = second.Pieces[moved];
            ed.Move(ed.Objects.Of(wall), wall.MapX + 100, wall.MapY, wall.Z);
            ed.Remove(ed.Objects.Of(second.Pieces[gone]));
            Assert.Equal(new[] { moved, gone }, Only(ed).Loose.OrderBy(k => k.Y));
            ed.ChangeRoom(Only(ed).Painted(Room.Rectangle((-1, 0), (-1, 3)), false), "paint");
            Assert.False(wall.Removed);
            Assert.DoesNotContain(moved, Only(ed).Pieces.Keys);
            Assert.DoesNotContain(gone, Only(ed).Pieces.Keys);
            while (ed.UndoDescription != null) ed.Undo();
            Assert.Empty(ed.Rooms());
            Assert.Equal(before, ed.Fixed.ToBytes());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (1, 1)), "room");
            ed.ChangeRoom(Only(ed).Painted(Room.Rectangle((0, 0), (1, 1)), true), "erase");
            Assert.Empty(ed.Rooms());
            Assert.DoesNotContain(ed.Fixed.Objects, o => o.Z == 9000);
        }

        [Fact]
        public void A_locked_wall_stays_and_a_hidden_one_stays_hidden()
        {
            var ed = Editor(Root());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (3, 3)), "room");
            var first = Only(ed);
            var goes = first.Pieces.Keys.Except(first.Painted(new[] { (4, 0), (4, 1) }, false) is var next && next.Plan() is { } plan ? plan.Where(p => p.Value.Type == first.Pieces.GetValueOrDefault(p.Key)?.Type).Select(p => p.Key) : []).ToList();
            var (locked, other) = (ed.Objects.Of(first.Pieces[goes[0]]), first.Pieces.Keys.Except(goes).ToList());
            locked.Locked = true;
            ed.ChangeRoom(next, "paint");
            Assert.False(locked.Source.Removed);
            Assert.Contains(goes[0], Only(ed).Loose);
            locked.Locked = false;
            // a tile of another look in the place of a hidden one is hidden too
            var now = Only(ed);
            var tile = other.First(k => now.Family.Of(now.Family.Piece(now.Pieces[k].Type).Role).Count() > 1);
            ed.Objects.Of(now.Pieces[tile]).PutAway = true;
            ed.ChangeRoom(now.With(tile, now.Family.Of(now.Family.Piece(now.Pieces[tile].Type).Role).First(p => p.Type != now.Pieces[tile].Type).Type), "another");
            Assert.NotEqual(now.Pieces[tile], Only(ed).Pieces[tile]);
            Assert.True(ed.Objects.Of(Only(ed).Pieces[tile]).PutAway);
        }

        [Fact]
        public void A_room_turned_step_by_step_stays_closed()
        {
            var ed = Editor(Root());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (4, 4)), "room");
            var start = Only(ed);
            List<SceneObject> Its() => start.Pieces.Values.Select(ed.Objects.Of).ToList();
            var about = MapEditor.TurningPoint(Its());
            for (int i = 0; i < 48; i++) ed.MoveRigid(Its(), default, KitBuilding.Upright(i < 24 ? 15 : 7), about);
            var room = Only(ed);
            Assert.Empty(room.Loose);
            foreach (var (key, p) in room.Plan())
                Assert.True(Vector3.Distance(p.Position, new Vector3(room.Pieces[key].MapX, room.Pieces[key].MapY, room.Pieces[key].Z)) < 0.9f, $"{key} is off its place");
            for (int i = 0; i < 48; i++) ed.Undo();
            Assert.Equal((start.Turn, start.Origin), (Only(ed).Turn, Only(ed).Origin));
        }

        [Fact]
        public void One_wall_moved_by_hand_does_not_cost_the_room_its_next_move()
        {
            var ed = Editor(Root());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (3, 3)), "room");
            var all = Only(ed).Pieces.Values.Select(ed.Objects.Of).ToList();
            var wall = all[0];
            ed.MoveRigid(new[] { wall }, new Vector3(300, 0, 0), KitBuilding.Upright(20), new Vector3(wall.Source.MapX, wall.Source.MapY, wall.Source.Z));
            ed.MoveGroup(all, 500, 200, 0, false);
            Assert.Equal((24, 1), (Only(ed).Pieces.Count, Only(ed).Loose.Count));
            ed.MoveRigid(all, new Vector3(0, 300, 0), KitBuilding.Upright(90), MapEditor.TurningPoint(all));
            Assert.Equal((24, 1), (Only(ed).Pieces.Count, Only(ed).Loose.Count));
        }

        [Fact]
        public void What_is_added_to_a_grouped_room_is_in_its_group()
        {
            var ed = Editor(Root());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (2, 2)), "room");
            ed.MakeGroup(Only(ed).Pieces.Values.Select(ed.Objects.Of));
            void Whole() => Assert.Equal(Only(ed).Pieces.Values.ToHashSet(), ed.GroupOf(ed.Objects.Of(Only(ed).Pieces.Values.First())).Select(o => o.Source).ToHashSet());
            ed.ChangeRoom(Only(ed).Painted(new[] { (3, 0), (3, 1) }, false), "paint");
            Whole();
            ed.Undo();
            Whole();
            ed.Redo();
            Whole();
        }

        [Fact]
        public void A_room_goes_along_when_it_is_moved_turned_or_copied()
        {
            var ed = Editor(Root());
            ed.ChangeRoom(Free(Brick, 0, (0, 0), (7, 5)), "room");
            List<SceneObject> Its() => Only(ed).Pieces.Values.Select(ed.Objects.Of).ToList();
            ed.MoveRigid(Its(), new Vector3(300, 40, -64), null, default);
            Assert.Equal((63, 0), (Only(ed).Pieces.Count, Only(ed).Loose.Count));
            ed.MoveRigid(Its(), default, KitBuilding.Upright(33), MapEditor.TurningPoint(Its()));
            var turned = Only(ed);
            Assert.Equal((63, 0), (turned.Pieces.Count, turned.Loose.Count));
            Assert.Equal(33, turned.Turn, 0.5f);
            ed.ChangeRoom(turned.Painted(new[] { (8, 5) }, false), "paint");
            Assert.Equal(63 - 2, turned.Pieces.Values.Count(o => !o.Removed));
            ed.DuplicateGroup(Its(), 4000, 0);
            Assert.Equal(2, ed.Rooms().Count);
            Assert.Equal(ed.Rooms()[0].Squares.Order(), ed.Rooms()[1].Squares.Order());
            Assert.Empty(ed.Rooms()[0].Pieces.Values.Intersect(ed.Rooms()[1].Pieces.Values));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(35f)]
        public void A_corridor_opens_the_wall_it_comes_to_and_closes_it_when_it_goes(float turn)
        {
            string root = Root();
            var lib = Library(root);
            var ed = Editor(root);
            ed.ChangeRoom(Free(Brick, turn, (0, 0), (3, 3)), "room");
            var key = new RoomKey(2, 0);
            // a narrow corridor with its end where a doorway would have its own, a little off
            var spot = Only(ed).With(key, 659).Plan()[key];
            var door = Room.DoorOf(lib, 659);
            var (at, yaw) = PieceEnd.Meet(spot.Position + KitCatalog.ToMap(door.Place, spot.Yaw), spot.Yaw + door.Direction, lib.EndsOf(674)[0], door);
            var corridor = ed.PlacePiece(new KitPlacement(674, at + new Vector3(6, 4, 0), yaw));
            Assert.Equal(666, Only(ed).Pieces[key].Type);
            Assert.Contains("659", ed.FitDoorways(Ends(ed, lib), lib));
            Assert.Equal(659, Only(ed).Pieces[key].Type);
            Assert.Contains(Ends(ed, lib).Ends, e => e.Object == corridor.Source && e.Joined?.Object == Only(ed).Pieces[key]);
            Assert.Null(ed.FitDoorways(Ends(ed, lib), lib));
            // one step with the corridor
            ed.Undo();
            Assert.True(corridor.Source.Removed);
            Assert.Equal(666, Only(ed).Pieces[key].Type);
            ed.Redo();
            Assert.Equal(659, Only(ed).Pieces[key].Type);
            ed.Remove(corridor);
            Assert.Contains("plain", ed.FitDoorways(Ends(ed, lib), lib));
            Assert.Equal(666, Only(ed).Pieces[key].Type);
            // a doorway that was picked stays
            ed.ChangeRoom(Only(ed).With(key, 659), "doorway");
            Assert.Null(ed.FitDoorways(Ends(ed, lib), lib));
            Assert.Equal(659, Only(ed).Pieces[key].Type);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(35f)]
        public void The_second_room_is_brought_to_a_corridor_that_misses_it(float turn)
        {
            string root = Root();
            var lib = Library(root);
            var ed = Editor(root);
            var at = Free(Brick, turn, (0, 0), (3, 3));
            ed.ChangeRoom(at.With(new(2, 4), 659), "one");
            // the other one two squares on, on the same grid: of corridors 256 long two are 64 too much
            ed.ChangeRoom(at with { Id = Guid.NewGuid(), Squares = at.Squares.Select(s => (s.X, s.Y + 6)).ToImmutableHashSet() }, "two");
            PlacedEnd end = Ends(ed, lib).Ends.Single(e => e.End.IsDoor);
            for (int i = 0; i < 2; i++)
            {
                var c = EndMap.Choices(lib, end, new[] { 674 }, null)[0];
                var made = ed.PlacePiece(c.Placement);
                end = Ends(ed, lib).NextOf(made.Source, end.Direction);
            }
            var miss = ed.NearlyMet(Ends(ed, lib), lib, end);
            Assert.NotNull(miss);
            float far = Vector3.Distance(miss.Value.Place, end.Place);
            Assert.InRange(far, 55, 75);
            var first = ed.Rooms()[0].Pieces.Values.ToList();
            int moved = ed.BringTo(Ends(ed, lib), lib, end);
            Assert.Equal(25, moved);
            Assert.Contains("659", ed.FitDoorways(Ends(ed, lib), lib));
            Assert.Equal(2, ed.Rooms().Count);
            Assert.DoesNotContain(Ends(ed, lib).Ends, e => e.Open);
            // now they hang together
            Assert.Equal(25 + 25 + 2, ed.JoinedTo(Ends(ed, lib), first[0]).Count);
        }

        [Fact]
        public void A_room_starts_behind_an_open_end_at_its_angle()
        {
            string root = Root();
            var lib = Library(root);
            foreach (float turn in new[] { 0f, 35, 180 })
                foreach (var (corridor, family, type) in new[] { (674, "brick", 659), (675, "brick", 657), (1180, "mossy brick", 1175), (1180, "mossy brick, deep", 3482), (674, "dark brick", 5159) })
                {
                    var ed = Editor(root);
                    var c = ed.PlacePiece(new KitPlacement(corridor, new Vector3(20000, 20000, 9000), turn));
                    var end = Ends(ed, lib).Ends[0];
                    var room = Room.BehindEnd(lib, RoomFamily.Named(family), type, end);
                    ed.ChangeRoom(room, "room");
                    Assert.Equal(9, Only(ed).Pieces.Count);
                    Assert.Contains(Ends(ed, lib).Ends, e => e.Object.Type == type && e.Joined?.Object == c.Source);
                    // beyond the end, not over the corridor
                    Assert.All(Only(ed).Pieces.Values.Where(o => o.Type != type), o => Assert.True(Vector2.Dot(new Vector2(o.MapX - end.Place.X, o.MapY - end.Place.Y), end.Out) > 0));
                    Assert.Null(Room.BehindEnd(lib, Brick, 657, Ends(ed, lib).Ends[0] is var e && e.End.Width < 200 ? e : end is { End.Height: > 250 } ? end : ed.PlacePiece(new KitPlacement(674, new Vector3(30000, 20000, 9000), 0)) is var n ? Ends(ed, lib).Ends.First(x => x.Object == n.Source) : null));
                }
        }

        [Fact]
        public void A_wall_of_the_original_maps_is_exchanged_in_its_place()
        {
            var o = Editor(Root()).PlacePiece(new KitPlacement(1321, new Vector3(20000, 20000, 9000), 90)).Source;
            Assert.Equal(new KitPlacement(1318, new Vector3(20000, 20000, 9000), 0), MapEditor.Exchanged(o, 1318) is { } p ? p with { Yaw = MathF.Round(p.Yaw), Position = new(MathF.Round(p.Position.X), MathF.Round(p.Position.Y), 9000) } : default);
            Assert.Null(MapEditor.Exchanged(o, 1319));      // thicker than the walls beside it
            Assert.Null(MapEditor.Exchanged(o, 666));
        }

        [Fact]
        public void Rooms_are_kept_beside_the_game_and_let_go_when_another_program_changed_them()
        {
            string root = Root(), folder = Directory.CreateTempSubdirectory("u9room").FullName;
            try
            {
                var ed = Editor(root);
                ed.LoadGroups(folder);
                ed.ChangeRoom(Free(Brick, 35, (0, 0), (3, 2)).With(new(2, 0), 659), "room");
                var kept = Only(ed);
                string f = Path.Combine(folder, "fixed.10");
                File.Copy(Original(root, 10), f);
                Assert.Contains(Path.Combine(folder, MapEditor.RoomsFile), ed.Save(f, null));
                Assert.False(ed.HasChanges);

                var again = Editor(root, ObjectMap.Load(f, ObjectFileKind.Fixed));
                again.LoadGroups(folder);
                var r = Only(again);
                Assert.Equal((kept.Squares.Count, kept.Pieces.Count, 659, 0), (r.Squares.Count, r.Pieces.Count, r.Chosen[new(2, 0)], again.RoomsLetGo));
                again.ChangeRoom(r.Painted(new[] { (4, 0) }, false), "paint");
                Assert.Equal(13, Only(again).Squares.Count);

                // a recovery copy has the rooms too
                var third = Editor(root, ObjectMap.Load(f, ObjectFileKind.Fixed));
                third.LoadGroups(folder);
                third.PutBack(again.UnsavedOfMap(f, null), "restore");
                Assert.Equal(13, Only(third).Squares.Count);
                third.Undo();
                Assert.Equal(12, Only(third).Squares.Count);

                // another program took a wall out
                var fx = ObjectMap.Load(f, ObjectFileKind.Fixed);
                fx.Remove(fx.Objects.First(o => o.Type == 666 && o.Z == 9000));
                var other = Editor(root, fx);
                other.LoadGroups(folder);
                Assert.Empty(other.Rooms());
                Assert.Equal(1, other.RoomsLetGo);
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
