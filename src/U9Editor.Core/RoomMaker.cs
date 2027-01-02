using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    public enum RoomRole { Tile, Wall, Opening, OuterCorner, InnerCorner }

    /// <summary>A piece rooms are made of. It stands where four squares meet; its corners are those of the four that lie in the room.</summary>
    /// <param name="Middle">The middle of its cell, where the four squares meet, in its own frame.</param>
    /// <param name="Corners">Which corners lie in the room: bit 0 north-east, 1 north-west, 2 south-west, 3 south-east.</param>
    /// <param name="Rims">Caves: how far the rock reaches at the cell's sides, east, north, west, south; 0 where it does not matter.</param>
    /// <param name="Door">A doorway: the open end at its back, for the corridors that fit. In caves it is read from the model.</param>
    /// <param name="Down">A floor with a hole: how far its shaft reaches down from the floor; 0 for none.</param>
    /// <param name="Up">A ceiling with a hole: how high over the floor its shaft ends; 0 for none.</param>
    public sealed record RoomPiece(int Type, string Name, RoomRole Role, Vector2 Middle, int Corners, int[] Rims, PieceEnd Door, int Down = 0, int Up = 0);

    /// <summary>A set of pieces that make rooms together: the squares' size, and a tile, walls, corners and openings.</summary>
    public sealed class RoomFamily
    {
        public string Name { get; private init; }
        public int Square { get; private init; }
        public int Height { get; private init; }
        public IReadOnlyList<RoomPiece> Pieces { get; private init; }

        public RoomPiece Piece(int type) => Pieces.FirstOrDefault(p => p.Type == type);
        public IEnumerable<RoomPiece> Of(RoomRole role) => Pieces.Where(p => p.Role == role);

        public static IReadOnlyList<RoomFamily> All => all.Value;
        public static RoomFamily Named(string name) => All.FirstOrDefault(f => f.Name == name);
        /// <summary>The family a type belongs to; null for none.</summary>
        public static RoomFamily With(int type) => All.FirstOrDefault(f => f.Piece(type) != null);

        static readonly Lazy<IReadOnlyList<RoomFamily>> all = new(() =>
        {
            using var s = new StreamReader(typeof(RoomFamily).Assembly.GetManifestResourceStream("room-families.csv"));
            return Read(s.ReadToEnd());
        });

        static float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        static int Whole(string s) => s.Length == 0 ? 0 : (int)Number(s);

        /// <summary>Reads names/room-families.csv.</summary>
        public static IReadOnlyList<RoomFamily> Read(string text)
        {
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Select(l => Regex.Split(l, ",(?=(?:[^\"]*\"[^\"]*\")*[^\"]*$)").Select(c => c.Trim('"')).ToArray()).ToList();
            int At(string column) => Array.IndexOf(lines[0], column);
            var families = new List<RoomFamily>();
            foreach (var g in lines.Skip(1).GroupBy(l => l[At("family")]))
                families.Add(new RoomFamily
                {
                    Name = g.Key, Square = (int)Number(g.First()[At("square")]), Height = (int)Number(g.First()[At("height")]),
                    Pieces = g.Select(l => new RoomPiece((int)Number(l[At("type")]), l[At("name")], l[At("role")] switch
                    {
                        "floor and ceiling" => RoomRole.Tile, "wall" => RoomRole.Wall, "wall with opening" => RoomRole.Opening,
                        "outer corner" => RoomRole.OuterCorner, "inner corner" => RoomRole.InnerCorner, var r => throw new InvalidDataException($"The role {r} of a room's piece is unknown."),
                    }, new Vector2(Number(l[At("cell_middle_x")]), Number(l[At("cell_middle_y")])),
                    l[At("painted_corners")].Split(' ').Sum(c => 1 << Array.IndexOf(new[] { "NE", "NW", "SW", "SE" }, c)), Rims(l[At("wall_thickness_at_seams")]), DoorOf(l[At("hole_or_opening")], l[At("corridor_at")], l[At("corridors_that_fit")]), Whole(l[At("shaft_down")]), Whole(l[At("shaft_up")]))).ToList(),
                });
            return families;
        }

        static int[] Rims(string s)
        {
            var r = new int[4];
            foreach (var p in s.Split(' ', StringSplitOptions.RemoveEmptyEntries)) r["ENWS".IndexOf(p[0])] = int.Parse(p[2..], CultureInfo.InvariantCulture);
            return r;
        }

        // "96 x 208 at height 0", "0 -96 0", "128x230 256x290@-16": the last with how much higher that corridor's end lies
        static PieceEnd DoorOf(string hole, string at, string fit)
        {
            if (at.Length == 0) return null;
            var size = hole.Split(' ');
            var p = at.Split(' ').Select(Number).ToArray();
            return new PieceEnd(new Vector3(p[0], p[1], p[2]), 270, Number(size[0]), Number(size[2]))
            {
                Takes = fit.Split(' ').Select(f => f.Split('@', 'x')).Select(f => (Number(f[0]), Number(f[1]), f.Length > 2 ? Number(f[2]) : 0f)).ToList(),
            };
        }
    }

    /// <summary>Where a piece of a room stands: where the squares (X-1, Y-1) to (X, Y) meet. Two that touch only there need two pieces, Part 0 and 1.</summary>
    public readonly record struct RoomKey(int X, int Y, int Part = 0)
    {
        public override string ToString() => FormattableString.Invariant($"{X},{Y}{(Part > 0 ? "," + Part : "")}");
        public static RoomKey Read(string s)
        {
            var p = s.Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            return new RoomKey(p[0], p[1], p.Length > 2 ? p[2] : 0);
        }
    }

    /// <summary>A room: its painted squares, where it lies, and the objects it is made of. Never changed, only replaced.</summary>
    public sealed record Room
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public RoomFamily Family { get; init; }
        /// <summary>The corner of square (0, 0) nearest to square (-1, -1), in object units.</summary>
        public Vector3 Origin { get; init; }
        /// <summary>The direction of its squares' x, degrees from east to north.</summary>
        public float Turn { get; init; }
        public ImmutableHashSet<(int X, int Y)> Squares { get; init; } = ImmutableHashSet<(int, int)>.Empty;
        /// <summary>The types picked for certain places: doorways, windows, holes.</summary>
        public ImmutableDictionary<RoomKey, int> Chosen { get; init; } = ImmutableDictionary<RoomKey, int>.Empty;
        /// <summary>Of those, the doorways made because a corridor came to the wall: they go with it.</summary>
        public ImmutableHashSet<RoomKey> ByCorridor { get; init; } = ImmutableHashSet<RoomKey>.Empty;
        /// <summary>Places whose piece was moved, exchanged or deleted by hand: left alone.</summary>
        public ImmutableHashSet<RoomKey> Loose { get; init; } = ImmutableHashSet<RoomKey>.Empty;
        public ImmutableDictionary<RoomKey, MapObject> Pieces { get; init; } = ImmutableDictionary<RoomKey, MapObject>.Empty;

        /// <summary>How far apart its pieces stand, in object units.</summary>
        public float Step { get; init; }
        /// <summary>
        /// On a turned grid places are rounded to whole units, and pieces set exactly side by side leave slits; the original maps
        /// have them a little closer there.
        /// </summary>
        static float StepFor(RoomFamily family, float turn) => family.Square - (MathF.Abs(turn / 90 - MathF.Round(turn / 90)) < 0.001f ? 0 : TurnedPlay);
        public const float TurnedPlay = 1;

        /// <summary>A place of the room's own grid, in squares, on the map.</summary>
        public Vector3 OnMap(float x, float y) => Origin + KitCatalog.ToMap(new Vector3(x * Step, y * Step, 0), Turn);
        public Vector2 ToGrid(Vector2 map) { var l = KitCatalog.ToLocal(new Vector3(map - new Vector2(Origin.X, Origin.Y), 0), Turn); return new Vector2(l.X, l.Y) / Step; }
        public (int X, int Y) SquareAt(Vector2 map) { var g = ToGrid(map); return ((int)MathF.Floor(g.X), (int)MathF.Floor(g.Y)); }

        /// <summary>The corners that lie in the room where four squares meet, as <see cref="RoomPiece.Corners"/>.</summary>
        public int CornersAt(int x, int y) => (Squares.Contains((x, y)) ? 1 : 0) | (Squares.Contains((x - 1, y)) ? 2 : 0) | (Squares.Contains((x - 1, y - 1)) ? 4 : 0) | (Squares.Contains((x, y - 1)) ? 8 : 0);

        /// <summary>All places of the room, and the corners of each piece.</summary>
        public Dictionary<RoomKey, int> Places()
        {
            var places = new Dictionary<RoomKey, int>();
            foreach (var (x, y) in Squares.SelectMany(s => new[] { (s.X, s.Y), (s.X + 1, s.Y), (s.X, s.Y + 1), (s.X + 1, s.Y + 1) }).Distinct())
            {
                int c = CornersAt(x, y);
                if (c is 5 or 10) { places[new(x, y)] = c == 5 ? 1 : 2; places[new(x, y, 1)] = c == 5 ? 4 : 8; }
                else places[new(x, y)] = c;
            }
            return places;
        }

        public static RoomRole RoleOf(int corners) => BitOperations.PopCount((uint)corners) switch { 4 => RoomRole.Tile, 3 => RoomRole.InnerCorner, 2 => RoomRole.Wall, _ => RoomRole.OuterCorner };
        public static bool CanStand(RoomPiece p, int corners) => p != null && (p.Role == RoomRole.Opening ? RoomRole.Wall : p.Role) == RoleOf(corners);
        static int Turned(int corners, int quarters) => (corners << quarters | corners >> (4 - quarters)) & 15;

        /// <summary>How many quarters a piece is turned for its corners to be the given ones.</summary>
        public static int Quarters(RoomPiece p, int corners) => Enumerable.Range(0, 4).First(q => Turned(p.Corners, q) == corners);

        /// <summary>Where a piece goes at a place with these corners.</summary>
        public KitPlacement Spot(RoomKey key, int corners, RoomPiece p)
        {
            float yaw = Turn + 90 * Quarters(p, corners);
            return new KitPlacement(p.Type, OnMap(key.X, key.Y) - KitCatalog.ToMap(new Vector3(p.Middle, 0), yaw), KitBuilding.Wrap(yaw));
        }

        static readonly (int X, int Y)[] ways = { (1, 0), (0, 1), (-1, 0), (0, -1) };
        /// <summary>Whether the wall runs over a side of the cell (0 east, 1 north, 2 west, 3 south): one of the two corners there is in the room.</summary>
        static bool Crosses(int corners, int side) => ((corners >> side & 1) ^ (corners >> ((side + 3) % 4) & 1)) == 1;

        /// <summary>
        /// The type at each place. Walls of caves must be as thick as their neighbour where they meet, so each run of wall is
        /// worked out as a whole: with the chosen pieces, and of the others as few changed as can be. Null when no pieces fit.
        /// </summary>
        public Dictionary<RoomKey, int> Types()
        {
            var places = Places();
            var types = new Dictionary<RoomKey, int>();
            foreach (var (key, corners) in places.Where(p => p.Value == 15)) types[key] = Chosen.TryGetValue(key, out int t) && CanStand(Family.Piece(t), 15) ? t : Family.Of(RoomRole.Tile).First().Type;
            var done = new HashSet<RoomKey>();
            foreach (var start in places.Where(p => p.Value != 15).Select(p => p.Key).OrderBy(k => (k.Y, k.X, k.Part)))
            {
                if (done.Contains(start)) continue;
                // round the wall once: each place with the sides it is entered and left by
                var run = new List<(RoomKey Key, int In, int Out)>();
                var at = start;
                int into = Enumerable.Range(0, 4).First(s => Crosses(places[at], s));
                do
                {
                    int out_ = Enumerable.Range(0, 4).First(s => s != into && Crosses(places[at], s));
                    run.Add((at, into, out_));
                    done.Add(at);
                    int nx = at.X + ways[out_].X, ny = at.Y + ways[out_].Y;
                    into = (out_ + 2) % 4;
                    at = Crosses(places[new(nx, ny)], into) ? new(nx, ny) : new(nx, ny, 1);
                } while (at != start);

                var choices = run.Select(r => Candidates(r.Key, places[r.Key]).Select(c => (c.Type, c.Cost, In: c.Piece == null ? -1 : Rim(c.Piece, places[r.Key], r.In), Out: c.Piece == null ? -1 : Rim(c.Piece, places[r.Key], r.Out))).ToList()).ToList();
                (float Cost, int[] Picks)? best = null;
                foreach (var first in choices[0].Select((c, i) => (c, i)))
                {
                    // the cheapest way to each piece of the place reached, from this first one
                    var cost = choices[0].Select((_, i) => i == first.i ? first.c.Cost : float.PositiveInfinity).ToArray();
                    var from = new List<int[]>();
                    for (int n = 1; n < run.Count; n++)
                    {
                        var back = new int[choices[n].Count];
                        var next = new float[choices[n].Count];
                        for (int i = 0; i < next.Length; i++)
                        {
                            next[i] = float.PositiveInfinity;
                            for (int j = 0; j < cost.Length; j++)
                                if (cost[j] + choices[n][i].Cost < next[i] && Agree(choices[n - 1][j].Out, choices[n][i].In)) (next[i], back[i]) = (cost[j] + choices[n][i].Cost, j);
                        }
                        from.Add(back);
                        cost = next;
                    }
                    for (int i = 0; i < cost.Length; i++)
                    {
                        if (float.IsInfinity(cost[i]) || cost[i] >= (best?.Cost ?? float.PositiveInfinity) || !Agree(choices[^1][i].Out, first.c.In)) continue;
                        var picks = new int[run.Count];
                        picks[^1] = i;
                        for (int n = run.Count - 1; n > 0; n--) picks[n - 1] = from[n - 1][picks[n]];
                        best = (cost[i], picks);
                    }
                }
                if (best == null) return null;
                for (int n = 0; n < run.Count; n++) types[run[n].Key] = choices[n][best.Value.Picks[n]].Type;
            }
            return types;
        }

        static bool Agree(int a, int b) => a == b || a < 0 || b < 0;
        static int Rim(RoomPiece p, int corners, int side) => p.Rims[(side + 4 - Quarters(p, corners)) % 4];

        IEnumerable<(int Type, float Cost, RoomPiece Piece)> Candidates(RoomKey key, int corners)
        {
            if (Loose.Contains(key)) { yield return (0, 0, null); yield break; }
            if (Chosen.TryGetValue(key, out int t) && CanStand(Family.Piece(t), corners)) { yield return (t, 0, Family.Piece(t)); yield break; }
            int now = Pieces.TryGetValue(key, out var o) ? o.Type : -1, n = 0;
            foreach (var p in Family.Of(RoleOf(corners))) yield return (p.Type, p.Type == now ? 0 : 1 + 0.01f * n++, p);
        }

        /// <summary>The pieces of the room, without the places that were changed by hand; null when no pieces fit.</summary>
        public Dictionary<RoomKey, KitPlacement> Plan()
        {
            var types = Types();
            if (types == null) return null;
            var places = Places();
            return types.Where(t => !Loose.Contains(t.Key)).ToDictionary(t => t.Key, t => Spot(t.Key, places[t.Key], Family.Piece(t.Value)));
        }

        /// <summary>The room with squares painted or erased. What was picked stays where such a piece can still stand.</summary>
        public Room Painted(IEnumerable<(int X, int Y)> squares, bool erase)
        {
            var next = this with { Squares = erase ? Squares.Except(squares) : Squares.Union(squares) };
            var places = next.Places();
            bool Stays(RoomKey k, int type) => places.TryGetValue(k, out int c) && CanStand(Family.Piece(type), c) && (c == 15 || c == Places().GetValueOrDefault(k));
            var chosen = Chosen.Where(c => Stays(c.Key, c.Value)).ToImmutableDictionary();
            return next with { Chosen = chosen, ByCorridor = ByCorridor.Where(chosen.ContainsKey).ToImmutableHashSet(), Loose = Loose.Where(places.ContainsKey).ToImmutableHashSet() };
        }

        /// <summary>The room with another piece at a place; the family's plain one is no choice but what stands there anyway.</summary>
        public Room With(RoomKey key, int type, bool byCorridor = false)
        {
            bool plain = Family.Of(RoleOf(Places()[key])).First().Type == type;
            return this with
            {
                Chosen = plain ? Chosen.Remove(key) : Chosen.SetItem(key, type), ByCorridor = byCorridor && !plain ? ByCorridor.Add(key) : ByCorridor.Remove(key),
            };
        }

        /// <summary>A rectangle of squares between two of them.</summary>
        public static IEnumerable<(int X, int Y)> Rectangle((int X, int Y) a, (int X, int Y) b)
        {
            for (int y = Math.Min(a.Y, b.Y); y <= Math.Max(a.Y, b.Y); y++)
                for (int x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++) yield return (x, y);
        }

        /// <summary>A new room with a square whose middle is at a place.</summary>
        public static Room At(RoomFamily family, Vector3 middle, float turn)
        {
            var r = new Room { Family = family, Turn = KitBuilding.Wrap(turn), Step = StepFor(family, turn) };
            return r with { Origin = middle - KitCatalog.ToMap(new Vector3(r.Step / 2, r.Step / 2, 0), r.Turn) };
        }

        /// <summary>A new room, two squares wide and deep, behind a doorway put to an open end; null when the doorway does not fit it.</summary>
        public static Room BehindEnd(PieceLibrary library, RoomFamily family, int type, PlacedEnd at)
        {
            var p = family.Piece(type);
            if (p?.Role != RoomRole.Opening || DoorOf(library, type) is not { } door || !door.Fits(at.End)) return null;
            var (position, yaw) = PieceEnd.Meet(at.Place, at.Direction, door, at.End);
            float turn = KitBuilding.Wrap(yaw - 90 * Quarters(p, 3));       // the room lies to the north of the doorway on its own grid
            return new Room
            {
                Family = family, Turn = turn, Step = StepFor(family, turn), Origin = position + KitCatalog.ToMap(new Vector3(p.Middle, 0), yaw), Squares = Rectangle((-1, 0), (0, 1)).ToImmutableHashSet(),
                Chosen = ImmutableDictionary<RoomKey, int>.Empty.Add(new(0, 0), type),
            };
        }

        /// <summary>
        /// A new room, two squares wide and deep, under the hole in the floor at a place, or over the one in the ceiling, with the hole that
        /// belongs to it: so much lower or higher that the two shafts touch. Null when there is no such hole.
        /// </summary>
        public Room Beyond(RoomKey key, bool below)
        {
            if (!Chosen.TryGetValue(key, out int type) || Family.Piece(type) is not { } p || (below ? p.Down : p.Up) == 0) return null;
            // of the floors with a shaft the other way best one that goes no further
            var other = Family.Of(RoomRole.Tile).Where(t => (below ? t.Up : t.Down) > 0).OrderBy(t => below ? t.Down : t.Up).FirstOrDefault();
            if (other == null) return null;
            float by = below ? -(p.Down + other.Up) : p.Up + other.Down;
            return new Room
            {
                Family = Family, Turn = Turn, Step = Step, Origin = Origin + new Vector3(0, 0, by), Squares = Rectangle((key.X - 1, key.Y - 1), (key.X, key.Y)).ToImmutableHashSet(),
                Chosen = ImmutableDictionary<RoomKey, int>.Empty.Add(key, other.Type),
            };
        }

        /// <summary>The open end of a doorway, in its own frame; null for a window.</summary>
        public static PieceEnd DoorOf(PieceLibrary library, int type) => library.EndsOf(type).FirstOrDefault(PieceLibrary.IsPassageEnd);

        /// <summary>
        /// The room as its objects stand now. Moved or turned as a whole, it goes along; a piece that no longer stands as the room
        /// has it was changed by hand, and its place is left alone from then on. Null when nothing is left of it.
        /// </summary>
        public Room Settled()
        {
            var places = Places();
            bool Here(Room r, RoomKey k, MapObject o) => places.TryGetValue(k, out int c) && Family.Piece(o.Type) is { } p && CanStand(p, c) && r.Spot(k, c, p) is var s && Vector3.Distance(s.Position, new Vector3(o.MapX, o.MapY, o.Z)) <= 2.6f
                                                                      && KitCatalog.UprightYaw(o.Rotation) is { } yaw && MathF.Abs(KitBuilding.Wrap(yaw - s.Yaw)) <= 0.5f;
            var live = Pieces.Where(p => !p.Value.Removed).ToList();
            if (live.Count == 0) return null;
            var room = this;
            int here = live.Count(p => Here(this, p.Key, p.Value));
            if (here * 2 < live.Count)
            {
                // moved as a whole: the turn and the place that most pieces agree on. One moved by hand says nothing about the others, so several are asked
                int most = 0;
                for (int i = 0; i < live.Count; i += Math.Max(1, live.Count / 12))
                {
                    var (key, one) = live[i];
                    if (!places.TryGetValue(key, out int corners) || Family.Piece(one.Type) is not { } piece || !CanStand(piece, corners) || KitCatalog.UprightYaw(one.Rotation) is not { } yaw) continue;
                    var moved = this with { Turn = KitBuilding.Wrap(yaw - 90 * Quarters(piece, corners)), Origin = Vector3.Zero };
                    Vector3 From(RoomKey k, MapObject o) => new Vector3(o.MapX, o.MapY, o.Z) - moved.Spot(k, places[k], Family.Piece(o.Type)).Position;
                    Vector3 at = From(key, one), sum = Vector3.Zero;
                    int n = 0;
                    foreach (var (k, o) in live)
                        if (places.TryGetValue(k, out int c) && Family.Piece(o.Type) is { } p && CanStand(p, c) && From(k, o) is var f && Vector3.Distance(f, at) <= 5) { sum += f; n++; }
                    var tried = moved with { Origin = sum / n };
                    int fit = live.Count(p => Here(tried, p.Key, p.Value));
                    if (fit > most) (most, room) = (fit, tried);
                }
                if (most * 2 <= live.Count) { if (here == 0) return null; room = this; }
            }
            var off = Pieces.Where(p => p.Value.Removed || !Here(room, p.Key, p.Value)).Select(p => p.Key).ToList();
            return off.Count == 0 ? room : room with { Pieces = room.Pieces.RemoveRange(off), Loose = room.Loose.Union(off) };
        }
    }
}
