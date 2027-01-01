using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>An open end of a piece on the map, and what is at it.</summary>
    public sealed class PlacedEnd
    {
        public MapObject Object { get; init; }
        /// <summary>Which of the piece's ends, from 0.</summary>
        public int Number { get; init; }
        public PieceEnd End { get; init; }
        public Vector3 Place { get; init; }
        /// <summary>The direction out on the map, degrees.</summary>
        public float Direction { get; init; }
        /// <summary>The end that meets this one; null for none.</summary>
        public PlacedEnd Joined { get; internal set; }
        /// <summary>No end meets it, but something else stands there, such as a wall.</summary>
        public bool Blocked { get; internal set; }
        public bool Open => Joined == null;
        public Vector2 Out => new(MathF.Cos(Direction * MathF.PI / 180), MathF.Sin(Direction * MathF.PI / 180));
    }

    /// <summary>A piece that fits an open end: where it goes, by which of its ends, and how the original maps use it there.</summary>
    public sealed record EndChoice(int Type, int Number, KitPlacement Placement, int Joins, int Used, bool DeadEnd);

    /// <summary>The ends and the floor plans of models, each read once. May be used from several threads.</summary>
    public sealed class PieceLibrary
    {
        readonly TypeTable types;
        readonly Func<int, byte[]> readModel;
        readonly object reading = new();
        readonly ConcurrentDictionary<int, IReadOnlyList<PieceEnd>> ends = new();
        readonly ConcurrentDictionary<int, FloorPlan> plans = new();

        readonly Dictionary<int, PieceEnd> doors = new();

        public PieceLibrary(TypeTable types, Func<int, byte[]> readModel)
        {
            this.types = types;
            this.readModel = readModel;
            foreach (var p in RoomFamily.All.SelectMany(f => f.Pieces)) if (p.Door != null && ModelOf(p.Type) is > 0 and int m) doors[m] = p.Door;
        }

        byte[] Model(int m) { lock (reading) return readModel(m); }
        public int ModelOf(MapObject o) => o.Model > 0 ? o.Model : ModelOf(o.Type);
        public int ModelOf(int type) => type >= 0 && type < types.Count ? types[type].DefaultModel : 0;
        public IReadOnlyList<PieceEnd> EndsOfModel(int model) => ends.GetOrAdd(model, m => doors.TryGetValue(m, out var door) ? new[] { door } : PieceEnds.Of(m, Model));
        public IReadOnlyList<PieceEnd> EndsOf(int type) => EndsOfModel(ModelOf(type));
        public FloorPlan PlanOf(int model) => plans.GetOrAdd(model, m => FloorPlan.Of(m, Model));

        /// <summary>
        /// Whether a type is a piece of tunnel or corridor: it has an end that is no mere doorway. Doorways are cut lower, at
        /// multiples of 16; the low cave tunnels, 166 wide, are not.
        /// </summary>
        public bool IsPassage(int type) => EndsOf(type).Any(e => IsPassageEnd(e) && !e.IsDoor);
        /// <summary>An end corridors are joined to: of a passage, or of a doorway of a room (<see cref="PieceEnd.Takes"/>).</summary>
        public static bool IsPassageEnd(PieceEnd e) => e.IsDoor || e.Height >= 225 || e.Width % 16 != 0;

        /// <summary>All types of the game that are pieces of tunnel or corridor.</summary>
        public List<int> Passages()
        {
            var models = Enumerable.Range(0, types.Count).Where(t => ModelOf(t) > 0).ToList();
            System.Threading.Tasks.Parallel.ForEach(models.Select(ModelOf).Distinct(), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, m => EndsOfModel(m));
            return models.Where(IsPassage).ToList();
        }
    }

    /// <summary>Which squares of 32 units a model covers from below to above, in its own frame: to tell whether two pieces stand in each other.</summary>
    public sealed class FloorPlan
    {
        public const int Cell = 32;
        public Dictionary<(int X, int Y), (float Low, float High)> Cells { get; } = new();
        public Vector3 Min { get; private set; }
        public Vector3 Max { get; private set; }

        public static FloorPlan Of(int model, Func<int, byte[]> readModel)
        {
            var plan = new FloorPlan();
            try
            {
                var rec = model > 0 ? readModel(model) : null;
                if (rec == null || !SappearModel.IsModel(rec)) return plan;
                Vector3 min = new(float.MaxValue), max = new(float.MinValue);
                foreach (var t in SappearModel.Triangles(rec, 0))
                {
                    if (t.Invisible) continue;
                    var low = Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2));
                    var high = Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2));
                    (min, max) = (Vector3.Min(min, low), Vector3.Max(max, high));
                    Vector2 a = new(t.P0.X, t.P0.Y), b = new(t.P1.X, t.P1.Y), c = new(t.P2.X, t.P2.Y);
                    float area = Cross(a, b, c);
                    if (MathF.Abs(area) < 1) continue;          // upright: seen from above it covers nothing
                    for (int x = (int)MathF.Floor(low.X / Cell); x <= (int)MathF.Floor(high.X / Cell); x++)
                        for (int y = (int)MathF.Floor(low.Y / Cell); y <= (int)MathF.Floor(high.Y / Cell); y++)
                        {
                            var p = new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell);
                            float u = Cross(p, b, c) / area, v = Cross(a, p, c) / area, w = 1 - u - v;
                            if (u < 0 || v < 0 || w < 0) continue;
                            float z = u * t.P0.Z + v * t.P1.Z + w * t.P2.Z;
                            var was = plan.Cells.TryGetValue((x, y), out var is_) ? is_ : (Low: z, High: z);
                            plan.Cells[(x, y)] = (MathF.Min(was.Low, z), MathF.Max(was.High, z));
                        }
                }
                if (min.X <= max.X) (plan.Min, plan.Max) = (min, max);
            }
            catch (System.IO.InvalidDataException) { }
            return plan;
        }

        static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }

    /// <summary>The open ends of a map's pieces, which of them meet, and what fits at one.</summary>
    public sealed class EndMap
    {
        /// <summary>Ends that face each other meet when they are this near, and turned within this many degrees.</summary>
        public const float Reach = 24, Turn = 6;

        public List<PlacedEnd> Ends { get; } = new();
        readonly PieceLibrary library;
        readonly List<(MapObject Object, float Yaw, int Model)> things = new();
        readonly Dictionary<(int, int), List<int>> near = new();
        const int Square = 1024;

        /// <summary>Reads the ends of the pieces among some objects. <paramref name="leaveOut"/>: an object that is not to count, such as a ghost.</summary>
        public EndMap(PieceLibrary library, IEnumerable<MapObject> objects, MapObject leaveOut = null)
        {
            this.library = library;
            foreach (var o in objects)
            {
                if (o.Removed || o == leaveOut || o.Type == TypeTable.PlaceholderType || TypeCatalog.HelperName(o.Type) != null) continue;
                if (KitCatalog.UprightYaw(o.Rotation) is not { } yaw) continue;
                int model = library.ModelOf(o);
                if (model <= 0) continue;
                things.Add((o, yaw, model));
                var ends = library.EndsOfModel(model);
                for (int i = 0; i < ends.Count; i++)
                    if (PieceLibrary.IsPassageEnd(ends[i])) Ends.Add(On(o, yaw, i, ends[i]));
            }
            var cells = Ends.GroupBy(e => ((int)MathF.Floor(e.Place.X / 64), (int)MathF.Floor(e.Place.Y / 64))).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var (a, b, d) in Ends.SelectMany(a => Around(cells, a.Place).Where(b => b.Object != a.Object && Meets(a, b)).Select(b => (a, b, Vector3.Distance(a.Place, b.Place)))).OrderBy(p => p.Item3))
                if (a.Joined == null && b.Joined == null) (a.Joined, b.Joined) = (b, a);
            for (int i = 0; i < things.Count; i++)
            {
                var key = (things[i].Object.MapX / Square, things[i].Object.MapY / Square);
                if (!near.TryGetValue(key, out var list)) near[key] = list = new List<int>();
                list.Add(i);
            }
            foreach (var e in Ends.Where(e => e.Open)) e.Blocked = Stands(e);
        }

        static PlacedEnd On(MapObject o, float yaw, int number, PieceEnd end) => new()
        {
            Object = o, Number = number, End = end,
            Place = new Vector3(o.MapX, o.MapY, o.Z) + KitCatalog.ToMap(end.Place, yaw), Direction = KitBuilding.Wrap(end.Direction + yaw),
        };

        static IEnumerable<PlacedEnd> Around(Dictionary<(int, int), List<PlacedEnd>> cells, Vector3 p)
        {
            int x = (int)MathF.Floor(p.X / 64), y = (int)MathF.Floor(p.Y / 64);
            for (int i = x - 1; i <= x + 1; i++)
                for (int j = y - 1; j <= y + 1; j++)
                    if (cells.TryGetValue((i, j), out var l)) foreach (var e in l) yield return e;
        }

        static bool Facing(PlacedEnd a, PlacedEnd b, float within) => MathF.Abs(KitBuilding.Wrap(a.Direction - b.Direction + 180)) <= within;
        static bool Meets(PlacedEnd a, PlacedEnd b) => Vector3.Distance(a.Place, b.Place) <= Reach && Facing(a, b, Turn);

        // the objects whose model may reach a point: those of the squares round it
        IEnumerable<(MapObject Object, float Yaw, int Model)> Near(Vector3 p, float reach)
        {
            int r = (int)MathF.Ceiling(reach / Square), x = (int)p.X / Square, y = (int)p.Y / Square;
            for (int i = x - r; i <= x + r; i++)
                for (int j = y - r; j <= y + r; j++)
                    if (near.TryGetValue((i, j), out var l)) foreach (int n in l) yield return things[n];
        }

        bool Stands(PlacedEnd e)
        {
            var p = e.Place + new Vector3(e.Out * 20, Math.Min(e.End.Height / 2, 100));
            foreach (var (o, yaw, model) in Near(p, Square))
            {
                if (o == e.Object) continue;
                var plan = library.PlanOf(model);
                var at = KitCatalog.ToLocal(p - new Vector3(o.MapX, o.MapY, o.Z), yaw);
                if (at.X < plan.Min.X || at.Y < plan.Min.Y || at.Z < plan.Min.Z || at.X > plan.Max.X || at.Y > plan.Max.Y || at.Z > plan.Max.Z) continue;
                // the box of a bend is mostly empty: of passages count only the squares they cover
                if (library.EndsOfModel(model).Count == 0) return true;
                if (plan.Cells.TryGetValue(((int)MathF.Floor(at.X / FloorPlan.Cell), (int)MathF.Floor(at.Y / FloorPlan.Cell)), out var c) && at.Z > c.Low && at.Z < c.High) return true;
            }
            return false;
        }

        /// <summary>Whether a piece put to an end would meet another open end with one of its own, and so close a loop.</summary>
        public bool Closes(PlacedEnd at, EndChoice choice)
        {
            var own = library.EndsOf(choice.Type);
            for (int i = 0; i < own.Count; i++)
            {
                if (i == choice.Number || !PieceLibrary.IsPassageEnd(own[i])) continue;
                var place = choice.Placement.Position + KitCatalog.ToMap(own[i].Place, choice.Placement.Yaw);
                float back = own[i].Direction + choice.Placement.Yaw + 180;
                if (Ends.Any(e => e != at && e.Open && Vector3.Distance(e.Place, place) <= Reach && MathF.Abs(KitBuilding.Wrap(e.Direction - back)) <= Turn && e.End.Fits(own[i]))) return true;
            }
            return false;
        }

        /// <summary>How much of a piece would stand in others, from 0 to 1 of the squares it covers.</summary>
        public float Overlap(KitPlacement p) => Overlap(library.ModelOf(p.Type), p.Position, p.Yaw);

        /// <summary>The same for a model at a place. <paramref name="but"/>: objects that do not count.</summary>
        public float Overlap(int model, Vector3 position, float yaw, IReadOnlySet<MapObject> but = null)
        {
            var plan = library.PlanOf(model);
            if (plan.Cells.Count == 0) return 0;
            var others = Near(position, Square).Where(t => but == null || !but.Contains(t.Object)).Select(t => (t, library.PlanOf(t.Model))).Where(t => t.Item2.Cells.Count > 0).ToList();
            int hit = 0;
            foreach (var ((x, y), (low, high)) in plan.Cells)
            {
                var at = position + KitCatalog.ToMap(new Vector3((x + 0.5f) * FloorPlan.Cell, (y + 0.5f) * FloorPlan.Cell, 0), yaw);
                foreach (var ((o, yaw2, _), plan2) in others)
                {
                    var l = KitCatalog.ToLocal(at - new Vector3(o.MapX, o.MapY, o.Z), yaw2);
                    if (!plan2.Cells.TryGetValue(((int)MathF.Floor(l.X / FloorPlan.Cell), (int)MathF.Floor(l.Y / FloorPlan.Cell)), out var c)) continue;
                    if (Math.Min(position.Z + high, o.Z + c.High) - Math.Max(position.Z + low, o.Z + c.Low) <= 16) continue;
                    hit++;
                    break;
                }
            }
            return hit / (float)plan.Cells.Count;
        }

        /// <summary>The share of a piece that may stand in others without a warning.</summary>
        public const float MostOverlap = 0.05f;

        /// <summary>
        /// The pieces among <paramref name="types"/> that fit an end, each by every end that gives another result; what the
        /// original maps put there most often first, then the more used piece; dead ends last.
        /// </summary>
        public static List<EndChoice> Choices(PieceLibrary library, PlacedEnd at, IEnumerable<int> types, JoinUse use)
        {
            var list = new List<EndChoice>();
            // the two ends of a straight tunnel are one and the same to what comes after
            var alike = Alike(library, library.ModelOf(at.Object), at.Number);
            foreach (int type in types.Distinct())
            {
                var ends = library.EndsOf(type);
                int passages = ends.Count(PieceLibrary.IsPassageEnd);
                var seen = new List<(EndChoice Choice, List<PlacedSpot> Spots)>();
                for (int i = 0; i < ends.Count; i++)
                {
                    if (!PieceLibrary.IsPassageEnd(ends[i]) || !ends[i].Fits(at.End)) continue;
                    var (position, yaw) = PieceEnd.Meet(at.Place, at.Direction, ends[i], at.End);
                    var choice = new EndChoice(type, i, new KitPlacement(type, position, yaw), use == null ? 0 : alike.Sum(n => use.Of(at.Object.Type, n, type, i)), use?.Used(type) ?? 0, passages == 1);
                    var spots = Spots(library.PlanOf(library.ModelOf(type)), i, position, yaw, ends);
                    int same = seen.FindIndex(s => Same(s.Spots, spots));
                    if (same < 0) seen.Add((choice, spots));
                    // the same result by another end: one card, by the end the makers used more, with both counts
                    else seen[same] = ((choice.Joins > seen[same].Choice.Joins ? choice : seen[same].Choice) with { Joins = choice.Joins + seen[same].Choice.Joins }, seen[same].Spots);
                }
                list.AddRange(seen.Select(s => s.Choice));
            }
            return list.OrderBy(c => c.DeadEnd).ThenByDescending(c => c.Joins).ThenByDescending(c => c.Used).ThenBy(c => c.Type).ThenBy(c => c.Number).ToList();
        }

        /// <summary>A piece put to an end by one certain end of its own; null when that does not fit.</summary>
        public static EndChoice ByEnd(PieceLibrary library, PlacedEnd at, int type, int number)
        {
            var ends = library.EndsOf(type);
            if (number < 0 || number >= ends.Count || !ends[number].Fits(at.End)) return null;
            var (position, yaw) = PieceEnd.Meet(at.Place, at.Direction, ends[number], at.End);
            return new EndChoice(type, number, new KitPlacement(type, position, yaw), 0, 0, ends.Count(PieceLibrary.IsPassageEnd) == 1);
        }

        /// <summary>The ends of a model that look the same from outside as one of them: turned to it, the rest lies in the same place.</summary>
        static List<int> Alike(PieceLibrary library, int model, int number)
        {
            var ends = library.EndsOfModel(model);
            if (number >= ends.Count) return new() { number };
            var plan = library.PlanOf(model);
            List<PlacedSpot> From(int n)
            {
                var (p, yaw) = PieceEnd.Meet(Vector3.Zero, 0, ends[n]);
                return Spots(plan, n, p, yaw, ends);
            }
            var mine = From(number);
            return Enumerable.Range(0, ends.Count).Where(n => n == number || ends[n].Fits(ends[number]) && Same(mine, From(n))).ToList();
        }

        readonly record struct PlacedSpot(Vector3 Place, float Direction);

        // the other ends, and the middle of the box: two straight tunnels that wind another way are not the same
        static List<PlacedSpot> Spots(FloorPlan plan, int number, Vector3 position, float yaw, IReadOnlyList<PieceEnd> ends)
        {
            var spots = ends.Where((_, i) => i != number).Select(e => new PlacedSpot(position + KitCatalog.ToMap(e.Place, yaw), KitBuilding.Wrap(e.Direction + yaw))).ToList();
            spots.Add(new PlacedSpot(position + KitCatalog.ToMap((plan.Min + plan.Max) / 2, yaw), 0));
            return spots;
        }

        static bool Same(List<PlacedSpot> a, List<PlacedSpot> b) =>
            a.Count == b.Count && Close(a[^1], b[^1]) && a.Take(a.Count - 1).All(x => b.Take(b.Count - 1).Any(y => Close(x, y)));
        static bool Close(PlacedSpot a, PlacedSpot b) => Vector3.Distance(a.Place, b.Place) <= 8 && MathF.Abs(KitBuilding.Wrap(a.Direction - b.Direction)) <= 3;

        /// <summary>
        /// Where building goes on after a piece was put at an end: its open end that leads on most nearly straight; null when it has none.
        /// </summary>
        public PlacedEnd NextOf(MapObject piece, float direction) =>
            NextOf(new HashSet<MapObject> { piece }, direction);

        /// <summary>The same for several pieces put there as one.</summary>
        public PlacedEnd NextOf(IReadOnlySet<MapObject> pieces, float direction) =>
            Ends.Where(e => pieces.Contains(e.Object) && e.Open).OrderBy(e => e.Blocked).ThenBy(e => MathF.Abs(KitBuilding.Wrap(e.Direction - direction))).FirstOrDefault();

        /// <summary>An open end that faces this one and almost meets it, and by how much it misses; null for none.</summary>
        public (PlacedEnd End, Vector3 Miss)? AlmostMet(PlacedEnd e, float within = 160)
        {
            if (!e.Open) return null;
            var other = Ends.Where(o => o.Open && o.Object != e.Object && Facing(e, o, 20) && o.End.Fits(e.End) && Vector3.Distance(o.Place, e.Place) <= within)
                            .OrderBy(o => Vector3.Distance(o.Place, e.Place)).FirstOrDefault();
            return other == null ? null : (other, other.Place - e.Place);
        }
    }

    /// <summary>How often the original maps put one end to another, and how often they use a piece.</summary>
    public sealed class JoinUse
    {
        readonly Dictionary<(int Type, int End, int OtherType, int OtherEnd), int> joins = new();
        readonly Dictionary<int, int> used = new();

        public int Of(int type, int end, int otherType, int otherEnd) => joins.GetValueOrDefault((type, end, otherType, otherEnd));
        public int Used(int type) => used.GetValueOrDefault(type);
        public int Count => joins.Values.Sum() / 2;

        /// <summary>
        /// The joins of all maps of a game as it was shipped: a file the editor has saved is read from its .orig. Reads a map at a time.
        /// </summary>
        public static JoinUse OfGame(string root, PieceLibrary library, System.Threading.CancellationToken stop = default)
        {
            var use = new JoinUse();
            var any = new System.IO.EnumerationOptions { MatchCasing = System.IO.MatchCasing.CaseInsensitive };
            string folder = System.IO.Path.Combine(root, "static");
            foreach (string f in System.IO.Directory.EnumerateFiles(folder, "fixed.*", any).Where(f => int.TryParse(System.IO.Path.GetExtension(f).TrimStart('.'), out _)).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (stop.IsCancellationRequested) break;
                try { use.Add(new EndMap(library, ObjectMap.Load(System.IO.File.Exists(f + ".orig") ? f + ".orig" : f, ObjectFileKind.Fixed).Objects)); }
                catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or ArgumentException) { }
            }
            return use;
        }

        public void Add(EndMap map)
        {
            foreach (var o in map.Ends.Select(e => e.Object).Distinct()) used[o.Type] = Used(o.Type) + 1;
            foreach (var e in map.Ends.Where(e => e.Joined != null))
            {
                var key = (e.Object.Type, e.Number, e.Joined.Object.Type, e.Joined.Number);
                joins[key] = joins.GetValueOrDefault(key) + 1;
            }
        }
    }
}
