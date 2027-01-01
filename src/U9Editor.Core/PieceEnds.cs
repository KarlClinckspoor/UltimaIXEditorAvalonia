using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// An open end of a piece of tunnel or corridor, in the piece's own frame (object units): the middle of its floor line, the
    /// direction out (degrees, from +x to +y), and the size of the opening.
    /// </summary>
    public sealed record PieceEnd(Vector3 Place, float Direction, float Width, float Height)
    {
        /// <summary>The edges round the opening, two corners each; empty for an end from names/piece-ends.txt.</summary>
        public IReadOnlyList<(Vector3 A, Vector3 B)> Outline { get; init; } = Array.Empty<(Vector3, Vector3)>();

        /// <summary>Openings fit when they are the same size within this.</summary>
        public const float SizeTolerance = 12;
        public bool Fits(PieceEnd other) => Takes.Count == 0 && other.Takes.Count == 0 ? Near(Width, Height, other) : Takes.Any(t => Near(t.Width, t.Height, other)) || other.Takes.Any(t => Near(t.Width, t.Height, this));
        static bool Near(float width, float height, PieceEnd other) => other.Takes.Count == 0 && Math.Abs(width - other.Width) <= SizeTolerance && Math.Abs(height - other.Height) <= SizeTolerance;

        /// <summary>
        /// For a doorway, whose hole is smaller than the corridors behind it: the ends that close round it, and how much higher than the
        /// doorway's own floor theirs lies (the round tunnels have a gutter). Empty for an end that takes its own size.
        /// </summary>
        public IReadOnlyList<(float Width, float Height, float Up)> Takes { get; init; } = Array.Empty<(float, float, float)>();
        public bool IsDoor => Takes.Count > 0;
        float UpFor(PieceEnd other) => other == null ? 0 : Takes.Where(t => Near(t.Width, t.Height, other)).Select(t => t.Up).FirstOrDefault();

        /// <summary>
        /// How far a piece goes into the other where they would not touch exactly: places are whole units, so a turned piece
        /// misses by up to one, along and across, and one sees through the slit. The original maps mostly have 1 to 3 there, and 0 on the grid.
        /// </summary>
        public const float Sink = 3;

        /// <summary>Whether the rim lies on whole units, so that two such ends can touch exactly.</summary>
        bool OnUnits => OnGrid(Direction) && Vector3.Distance(Place, new Vector3(MathF.Round(Place.X), MathF.Round(Place.Y), Place.Z)) < 0.05f && Outline.SelectMany(e => new[] { e.A, e.B }).All(c => MathF.Abs(Vector3.Dot(c - Place, new Vector3(MathF.Cos(Direction * MathF.PI / 180), MathF.Sin(Direction * MathF.PI / 180), 0))) < 0.05f);
        static bool OnGrid(float degrees) => MathF.Abs(degrees / 90 - MathF.Round(degrees / 90)) < 0.001f;

        /// <summary>
        /// Where a piece goes whose end <paramref name="own"/> is to meet an end at a place on the map, and its turn;
        /// <paramref name="other"/> is the end it meets, in its own piece.
        /// </summary>
        public static (Vector3 Position, float Yaw) Meet(Vector3 place, float direction, PieceEnd own, PieceEnd other = null)
        {
            float yaw = KitBuilding.Wrap(direction + 180 - own.Direction);
            var p = place - KitCatalog.ToMap(own.Place, yaw) + new Vector3(0, 0, (other?.UpFor(own) ?? 0) - own.UpFor(other));
            if (!OnGrid(direction) || !own.OnUnits || other is { OnUnits: false })
                p -= Sink * new Vector3(MathF.Cos(direction * MathF.PI / 180), MathF.Sin(direction * MathF.PI / 180), 0);
            return (new Vector3(MathF.Round(p.X), MathF.Round(p.Y), MathF.Round(p.Z)), yaw);
        }
    }

    /// <summary>
    /// Reads the open ends from models: the game's tunnels and corridors are cut to a few sizes of opening and stand end to
    /// end. An end is a closed outline of edges in an upright plane at the outer side of the model, with a floor.
    /// </summary>
    public static class PieceEnds
    {
        const float Weld = 3, Play = 6, LeastWidth = 90, LeastHeight = 150, Beyond = 0.03f, LeastFloor = 0.4f, FloorPlay = 20;     // the round tunnels have a gutter 16 deep

        /// <summary>The open ends of a model (a record of sappear.flx), the corrections of names/piece-ends.txt included.</summary>
        public static List<PieceEnd> Of(int model, Func<int, byte[]> readModel)
        {
            List<PieceEnd> ends = new();
            try
            {
                var rec = model > 0 ? readModel(model) : null;
                if (rec != null && SappearModel.IsModel(rec))
                    ends = Read(SappearModel.Triangles(rec, 0).Where(t => !t.Invisible).Select(t => (t.P0, t.P1, t.P2, (t.Flags & 0x400) != 0)).ToList());
            }
            catch (System.IO.InvalidDataException) { }
            foreach (var c in corrections.Value.Where(c => c.Model == model))
            {
                ends.RemoveAll(e => Vector3.Distance(e.Place, c.End.Place) < 24);
                if (c.Add) ends.Add(c.End);
            }
            return ends;
        }

        static readonly Lazy<List<(int Model, bool Add, PieceEnd End)>> corrections = new(() =>
        {
            using var s = new System.IO.StreamReader(typeof(PieceEnds).Assembly.GetManifestResourceStream("piece-ends.txt"));
            return Corrections(s.ReadToEnd());
        });

        public static List<(int Model, bool Add, PieceEnd End)> Corrections(string text)
        {
            float[] Numbers(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            return text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && l[0] != '#').Select(l =>
            {
                var p = l.Split('\t');
                var at = Numbers(p[2]);
                var size = p[1] == "add" ? Numbers(p[4]) : new float[2];
                return (int.Parse(p[0], CultureInfo.InvariantCulture), p[1] == "add",
                        new PieceEnd(new Vector3(at[0], at[1], at[2]), p[1] == "add" ? Numbers(p[3])[0] : 0, size[0], size[1]));
            }).ToList();
        }

        /// <summary>The open ends of a body of triangles; a face that is not two-sided is seen from where its corners run clockwise.</summary>
        public static List<PieceEnd> Read(IReadOnlyList<(Vector3 A, Vector3 B, Vector3 C, bool TwoSided)> triangles)
        {
            var result = new List<PieceEnd>();
            // corners within 3 units are one
            var corners = new List<Vector3>();
            var cells = new Dictionary<(int, int, int), List<int>>();
            int Corner(Vector3 p)
            {
                int x = (int)MathF.Floor(p.X / Weld), y = (int)MathF.Floor(p.Y / Weld), z = (int)MathF.Floor(p.Z / Weld);
                for (int i = x - 1; i <= x + 1; i++)
                    for (int j = y - 1; j <= y + 1; j++)
                        for (int k = z - 1; k <= z + 1; k++)
                            if (cells.TryGetValue((i, j, k), out var c))
                                foreach (int n in c) if (Vector3.DistanceSquared(corners[n], p) <= Weld * Weld) return n;
                if (!cells.TryGetValue((x, y, z), out var own)) cells[(x, y, z)] = own = new List<int>();
                own.Add(corners.Count);
                corners.Add(p);
                return corners.Count - 1;
            }
            var faces = triangles.Select(t => (A: Corner(t.A), B: Corner(t.B), C: Corner(t.C), t.TwoSided)).Where(f => f.A != f.B && f.B != f.C && f.C != f.A).ToList();
            if (faces.Count == 0) return result;
            Vector3 least = corners.Aggregate(Vector3.Min), most = corners.Aggregate(Vector3.Max);
            if (most.Z - least.Z < LeastHeight || Math.Max(most.X - least.X, most.Y - least.Y) < LeastWidth) return result;

            // an edge along an opening lies across the way out, so the edges give the directions to try
            var directions = new Dictionary<int, (Vector2 Sum, List<int> Corners)>();
            foreach (var f in faces)
                foreach (var (a, b) in new[] { (f.A, f.B), (f.B, f.C), (f.C, f.A) })
                {
                    var d = new Vector2(corners[b].X - corners[a].X, corners[b].Y - corners[a].Y);
                    if (d.Length() < 16) continue;
                    d = Vector2.Normalize(d);
                    foreach (var n in new[] { new Vector2(d.Y, -d.X), new Vector2(-d.Y, d.X) })
                    {
                        int whole = ((int)MathF.Round(MathF.Atan2(n.Y, n.X) * 180 / MathF.PI) + 360) % 360;
                        var was = directions.TryGetValue(whole, out var w) ? w : (Sum: Vector2.Zero, Corners: new List<int>());
                        was.Corners.Add(a);
                        directions[whole] = (was.Sum + n, was.Corners);
                    }
                }
            foreach (var (_, (sum, edgeCorners)) in directions.OrderByDescending(d => d.Value.Corners.Count).ThenBy(d => d.Key))
                foreach (var end in InDirection(Vector2.Normalize(sum), edgeCorners))
                    if (!result.Any(e => Vector3.Distance(e.Place, end.Place) < 24 && Math.Abs(KitBuilding.Wrap(e.Direction - end.Direction)) < 20))
                        result.Add(end);
            return result.OrderBy(e => e.Direction).ToList();

            // the outermost planes that hold an edge lying across this direction
            List<PieceEnd> InDirection(Vector2 outward, List<int> edgeCorners)
            {
                float Out(int c) => corners[c].X * outward.X + corners[c].Y * outward.Y;
                float tried = float.PositiveInfinity;
                foreach (float plane in edgeCorners.Select(Out).Distinct().OrderByDescending(v => v))
                {
                    if (plane > tried - Play) continue;
                    int beyond = 0;
                    for (int c = 0; c < corners.Count; c++) if (Out(c) > plane + 0.01f) beyond++;
                    if (beyond > Beyond * corners.Count) break;
                    tried = plane;
                    if (InPlane(outward, c => Out(c) is var o && o <= plane + 1 && o >= plane - Play) is { Count: > 0 } ends) return ends;
                }
                return new();
            }

            List<PieceEnd> InPlane(Vector2 outward, Func<int, bool> within)
            {
                var edges = new HashSet<(int A, int B)>();
                var fronts = new Dictionary<(int A, int B), Vector2>();        // which way the walls at an edge are seen, across and up
                var cover = new List<(Vector2 A, Vector2 B, Vector2 C)>();
                var along = new Vector2(-outward.Y, outward.X);
                float Side(int c) => corners[c].X * along.X + corners[c].Y * along.Y;
                Vector2 Flat(int c) => new(Side(c), corners[c].Z);
                foreach (var f in faces)
                {
                    bool a = within(f.A), b = within(f.B), c = within(f.C);
                    if (a && b && c) { cover.Add((Flat(f.A), Flat(f.B), Flat(f.C))); continue; }      // the face lies in the plane: a rim, or what closes it
                    var n = f.TwoSided ? Vector3.Zero : Vector3.Cross(corners[f.C] - corners[f.A], corners[f.B] - corners[f.A]);
                    n = n == Vector3.Zero ? n : Vector3.Normalize(n);
                    var front = new Vector2(n.X * along.X + n.Y * along.Y, n.Z);
                    void Add(int p, int q)
                    {
                        var e = (Math.Min(p, q), Math.Max(p, q));
                        edges.Add(e);
                        fronts[e] = fronts.GetValueOrDefault(e) + front;
                    }
                    if (a && b) Add(f.A, f.B);
                    if (b && c) Add(f.B, f.C);
                    if (c && a) Add(f.C, f.A);
                }
                // only what closes is an outline: loose ends go
                while (true)
                {
                    var ways = edges.SelectMany(e => new[] { e.A, e.B }).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
                    if (edges.RemoveWhere(e => ways[e.A] < 2 || ways[e.B] < 2) == 0) break;
                }
                var found = new List<(PieceEnd End, float Left, float Right, float Low, float High)>();
                while (edges.Count > 0)
                {
                    // one connected outline after the other
                    var mine = new HashSet<int> { edges.First().A };
                    var part = new List<(int A, int B)>();
                    while (edges.Where(e => mine.Contains(e.A) || mine.Contains(e.B)).ToList() is { Count: > 0 } next)
                        foreach (var e in next) { edges.Remove(e); part.Add(e); mine.Add(e.A); mine.Add(e.B); }
                    float left = mine.Min(Side), right = mine.Max(Side), low = mine.Min(c => corners[c].Z), high = mine.Max(c => corners[c].Z);
                    float width = right - left, height = high - low;
                    if (width < LeastWidth || height < LeastHeight) continue;
                    var floor = part.Where(e => corners[e.A].Z <= low + FloorPlay && corners[e.B].Z <= low + FloorPlay).ToList();
                    if (floor.Sum(e => Math.Abs(Side(e.A) - Side(e.B))) < LeastFloor * width) continue;
                    if (Covered(part) || !SeenFromInside(part)) continue;
                    float middle = (floor.Min(e => Math.Min(Side(e.A), Side(e.B))) + floor.Max(e => Math.Max(Side(e.A), Side(e.B)))) / 2;
                    float depth = mine.Average(c => corners[c].X * outward.X + corners[c].Y * outward.Y);
                    var place = outward * depth + along * middle;
                    float direction = MathF.Atan2(outward.Y, outward.X) * 180 / MathF.PI;
                    direction = MathF.Abs(direction - MathF.Round(direction)) < 0.3f ? MathF.Round(direction) : direction;
                    found.Add((new PieceEnd(new Vector3(MathF.Round(place.X, 2) + 0f, MathF.Round(place.Y, 2) + 0f, MathF.Round(low) + 0f), (direction + 360) % 360, MathF.Round(width), MathF.Round(height))
                    {
                        Outline = part.Select(e => (corners[e.A], corners[e.B])).ToList(),
                    }, left, right, low, high));
                }
                // a thick rim has two outlines: the inner one is the passage
                return found.Where(a => !found.Any(b => b.End != a.End && b.Left >= a.Left - 1 && b.Right <= a.Right + 1 && b.Low >= a.Low - 1 && b.High <= a.High + 1)).Select(a => a.End).ToList();

                // a block's side has such an outline too, but a face fills it
                bool Covered(List<(int A, int B)> part)
                {
                    var flat = part.Select(e => (A: Flat(e.A), B: Flat(e.B))).ToList();
                    var min = flat.Select(e => Vector2.Min(e.A, e.B)).Aggregate(Vector2.Min);
                    var max = flat.Select(e => Vector2.Max(e.A, e.B)).Aggregate(Vector2.Max);
                    int inside = 0, covered = 0;
                    const int Steps = 9;
                    for (int i = 0; i < Steps; i++)
                        for (int k = 0; k < Steps; k++)
                        {
                            var p = min + (max - min) * new Vector2((i + 0.53f) / Steps, (k + 0.47f) / Steps);
                            bool within = false;
                            foreach (var (a, b) in flat)
                                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) / (b.Y - a.Y) * (b.X - a.X)) within = !within;
                            if (!within) continue;
                            inside++;
                            if (cover.Any(t => In(p, t.A, t.B, t.C))) covered++;
                        }
                    return inside == 0 || covered * 2 > inside;
                }

                // a passage is seen from within; a boulder open at the back is not
                bool SeenFromInside(List<(int A, int B)> part)
                {
                    var middle = part.Aggregate(Vector2.Zero, (s, e) => s + Flat(e.A) + Flat(e.B)) / (2 * part.Count);
                    float inwards = 0;
                    foreach (var e in part)
                    {
                        var at = (Flat(e.A) + Flat(e.B)) / 2;
                        if (middle != at) inwards += Vector2.Distance(Flat(e.A), Flat(e.B)) * Vector2.Dot(fronts[e], Vector2.Normalize(middle - at));
                    }
                    return inwards >= 0;
                }

                static bool In(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
                {
                    float X(Vector2 u, Vector2 v) => (v.X - u.X) * (p.Y - u.Y) - (v.Y - u.Y) * (p.X - u.X);
                    float d = X(a, b), e = X(b, c), f = X(c, a);
                    return d >= 0 && e >= 0 && f >= 0 || d <= 0 && e <= 0 && f <= 0;
                }
            }
        }
    }
}
