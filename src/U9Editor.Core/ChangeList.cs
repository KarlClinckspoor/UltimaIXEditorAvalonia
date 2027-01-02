using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    public enum ChangeKind { NewMap, New, Moved, Changed, Gone, Ground, Script, File }

    /// <summary>One thing that is not as the original game has it.</summary>
    public sealed class GameChange
    {
        public ChangeKind Kind { get; init; }
        /// <summary>The map, or -1 for what is on none.</summary>
        public int Map { get; init; } = -1;
        public string Text { get; init; }
        /// <summary>Where it is now, or was before it went.</summary>
        public float X { get; init; }
        public float Row { get; init; }
        public int Z { get; init; }
        public int Type { get; init; } = -1;
        public ObjectFileKind File { get; init; }
        /// <summary>The script's slot, or -1.</summary>
        public int Script { get; init; } = -1;

        public static string NameOf(ChangeKind k) => k switch { ChangeKind.NewMap => "New map", ChangeKind.File => "Other file", _ => k.ToString() };
        public string Where => Script >= 0 ? $"script {Script}" : Map < 0 ? "" : Kind == ChangeKind.NewMap ? $"map {Map}" : FormattableString.Invariant($"map {Map} at ({X:0.#}, {Row:0.#})");
        public override string ToString() => $"{NameOf(Kind)}{(Where.Length > 0 ? ", " + Where : "")}: {Text}";
    }

    /// <summary>Compares a game with the one it was made from: objects of each map, the ground, scripts, and which other files differ.</summary>
    public static class ChangeList
    {
        public static List<GameChange> Of(CheckedGame now, CheckedGame original, TypeNames names = null)
        {
            var list = new List<GameChange>();
            var old = original.Maps.Select(m => m.Number).ToHashSet();
            foreach (var m in now.Maps)
            {
                var kinds = new[] { ObjectFileKind.Fixed, ObjectFileKind.Nonfixed };
                if (!old.Contains(m.Number))
                {
                    int n = kinds.Sum(k => now.Objects(m.Number, k)?.Objects.Count(o => !o.Removed) ?? 0);
                    list.Add(new GameChange { Kind = ChangeKind.NewMap, Map = m.Number, X = m.Width / 2f, Row = m.Height / 2f, Text = $"{(string.IsNullOrWhiteSpace(m.Name) ? "a map" : m.Name)}, {m.Width} × {m.Height} points, {n} objects." });
                    continue;
                }
                var ground = original.Ground?.Invoke(m.Number) is { } was && now.Ground?.Invoke(m.Number) is { } here ? Ground(m.Number, here, was).ToList() : new();
                foreach (var k in kinds)
                {
                    var (a, b) = (now.Objects(m.Number, k), original.Objects(m.Number, k));
                    if (now.Damaged.FirstOrDefault(d => d.Key.Map == m.Number && d.Key.File.StartsWith(k == ObjectFileKind.Fixed ? "fixed" : "nonfixed", StringComparison.OrdinalIgnoreCase)) is { Value: { } why } bad)
                        list.Add(new GameChange { Kind = ChangeKind.File, Text = $"{bad.Key.File} cannot be read: {why}" });
                    if (a == null || b == null || a == b || a.ToBytes().AsSpan().SequenceEqual(b.ToBytes())) continue;
                    list.AddRange(Objects(m.Number, a, b, names, ground));
                }
                list.AddRange(ground.Select(s => s.Told));
            }
            if (now.Scripts != null && original.Scripts != null)
                for (int s = 1; s < Math.Max(now.Scripts.Count, original.Scripts.Count); s++)
                {
                    var (a, b) = (now.Scripts[s], original.Scripts[s]);
                    if (a.SequenceEqual(b)) continue;
                    list.Add(new GameChange { Kind = ChangeKind.Script, Script = s, Text = b.Length == 0 ? "is new." : a.Length == 0 ? "is gone." : "has changed." });
                }
            foreach (string f in now.OtherFiles) list.Add(new GameChange { Kind = ChangeKind.File, Text = $"{f} is not as the game came." });
            return list.OrderBy(c => c.Map < 0).ThenBy(c => c.Map).ThenBy(c => c.Kind).ToList();
        }

        static string Called(int type, TypeNames names) => TypeCatalog.Called(type, names?[type]) is { } n ? $"{n} ({type})" : $"type {type}";

        // all that an object is but for its place, without the offsets that only say where in the file it lies
        static string Self(ObjectTree t, bool nonfixed)
        {
            var s = new StringBuilder();
            void One(ObjectTree x)
            {
                var r = x.Record.AsSpan();
                s.Append(x.Type).Append(' ').Append(Convert.ToHexString(r.Slice(0x0C, 8))).Append(' ').Append(BitConverter.ToUInt32(r.Slice(0x14, 4)) & 0x1FFFFF);
                if (!nonfixed) return;
                s.Append(' ').Append(Convert.ToHexString(r.Slice(0x18, 4)));
                foreach (var p in x.Properties()) s.Append(' ').Append(p.Id).Append(':').Append(p.A).Append(',').Append(p.B);
                foreach (var c in x.Contents) { s.Append('['); foreach (var i in c.Items) { One(i); s.Append(';'); } s.Append(']'); }
            }
            One(t);
            return s.ToString();
        }

        sealed record Item(MapObject Object, string Self)
        {
            public (int, int, int) Place => (Object.MapX, Object.MapY, Object.Z);
        }

        static IEnumerable<GameChange> Objects(int map, ObjectMap now, ObjectMap original, TypeNames names, List<Stretch> ground)
        {
            bool nonfixed = now.Kind == ObjectFileKind.Nonfixed;
            List<Item> All(ObjectMap m) => m.Objects.Where(o => !o.Removed && o.Type != TypeTable.PlaceholderType).Select(o => new Item(o, Self(m.TreeOf(o), nonfixed))).ToList();
            var (here, was) = (All(now), All(original));
            var pairs = new List<(Item Now, Item Was)>();
            // pairs up what is alike in something, each once, and leaves the others for the next round
            void Pair<K>(Func<Item, K> key, bool keep)
            {
                var old = was.GroupBy(key).ToDictionary(g => g.Key, g => new Queue<Item>(g));
                var (left, used) = (new List<Item>(), new HashSet<Item>(ReferenceEqualityComparer.Instance));
                foreach (var a in here)
                    if (old.TryGetValue(key(a), out var q) && q.TryDequeue(out var b)) { used.Add(b); if (keep) pairs.Add((a, b)); }
                    else left.Add(a);
                here = left;
                was = was.Where(b => !used.Contains(b)).ToList();
            }
            Pair(i => (i.Place, i.Self), false);                                        // as it was
            Pair(i => (i.Place, i.Object.Type), true);                                  // in its place, changed
            Pair(i => (i.Object.FileOffset, i.Object.Type), true);                      // moved by the editor, which keeps the record
            if (nonfixed) Pair(i => i.Object.Link > 0 ? (i.Object.Link, i.Self) : (-1 - i.Object.FileOffset, i.Self), true);
            Pair(i => i.Place, true);                                                   // in its place, of another type
            // the same thing elsewhere: the nearest first
            var alike = was.GroupBy(i => i.Self).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var a in here.ToList())
            {
                if (!alike.TryGetValue(a.Self, out var l) || l.Count == 0) continue;
                var b = l.MinBy(b => Vector2.DistanceSquared(At(a.Object), At(b.Object)));
                l.Remove(b); here.Remove(a); was.Remove(b);
                pairs.Add((a, b));
            }
            GameChange Make(ChangeKind k, MapObject o, string text) => new() { Kind = k, Map = map, X = (float)o.PointX, Row = (float)o.PointRow, Z = o.Z, Type = o.Type, File = now.Kind, Text = text };
            foreach (var (a, b) in pairs)
            {
                bool moved = a.Place != b.Place;
                var what = What(now, a.Object, original, b.Object, names);
                // went up or down with the ground: said there, once for all of them
                if (moved && what.Count == 0 && (a.Object.MapX, a.Object.MapY) == (b.Object.MapX, b.Object.MapY) && ground.FirstOrDefault(s => s.Took(a.Object, b.Object)) is { } s) { s.Objects++; continue; }
                string from = !moved ? "" : (a.Object.MapX, a.Object.MapY) == (b.Object.MapX, b.Object.MapY) ? $"its height was {b.Object.Z}, now {a.Object.Z}"
                    : FormattableString.Invariant($"it was at ({b.Object.PointX:0.#}, {b.Object.PointRow:0.#})");
                yield return Make(moved ? ChangeKind.Moved : ChangeKind.Changed, a.Object, $"{Called(a.Object.Type, names)}: {string.Join(", ", new[] { from }.Where(f => f.Length > 0).Concat(what))}.");
            }
            foreach (var a in here) yield return Make(ChangeKind.New, a.Object, $"{Called(a.Object.Type, names)}.");
            foreach (var b in was) yield return Make(ChangeKind.Gone, b.Object, $"{Called(b.Object.Type, names)}.");
        }

        static Vector2 At(MapObject o) => new(o.MapX, o.MapY);

        static List<string> What(ObjectMap now, MapObject a, ObjectMap original, MapObject b, TypeNames names)
        {
            var l = new List<string>();
            if (a.Type != b.Type) l.Add($"it was {Called(b.Type, names)}");
            if (!a.Raw.AsSpan(0x0C, 8).SequenceEqual(b.Raw.AsSpan(0x0C, 8))) l.Add("turned");
            if (a.Flags != b.Flags) l.Add($"flags 0x{b.Flags:X} → 0x{a.Flags:X}");
            if (now.Kind != ObjectFileKind.Nonfixed) return l;
            if (a.Link != b.Link) l.Add($"link number {b.Link} → {a.Link}");
            if (a.Model != b.Model && a.Type == b.Type) l.Add($"model {b.Model} → {a.Model}");
            var (ta, tb) = (now.TreeOf(a), original.TreeOf(b));
            if (!ta.Properties().Select(p => (p.Id, p.A, p.B)).SequenceEqual(tb.Properties().Select(p => (p.Id, p.A, p.B)))) l.Add("other properties");
            string Inside(ObjectTree t) => string.Join('|', t.Contents.SelectMany(c => c.Items).Select(i => Self(i, true)));
            if (Inside(ta) != Inside(tb)) l.Add("other contents");
            return l;
        }

        const int Square = 8;

        /// <summary>A stretch of changed ground, and how many objects went up or down with it.</summary>
        sealed record Stretch(GameChange Change)
        {
            public HashSet<int> Points;
            public GroundState Now, Was;
            public int Objects;
            public GameChange Told => Points == null ? Change : new() { Kind = Change.Kind, Map = Change.Map, X = Change.X, Row = Change.Row, Text = Change.Text + (Objects > 0 ? $"; {Objects} {(Objects == 1 ? "object" : "objects")} went with it." : ".") };

            public bool Took(MapObject now, MapObject was)
            {
                if (Points == null) return false;
                int w = Now.Width, x = (int)now.PointX, y = (int)now.PointRow, i = x + y * w;
                if (x < 0 || y < 0 || x >= w - 1 || i + w + 1 >= Now.Points.Length || !new[] { i, i + 1, i + w, i + w + 1 }.Any(Points.Contains)) return false;
                float fx = (float)now.PointX - x, fy = (float)now.PointRow - y;
                float By(GroundState g)
                {
                    float H(int p) => g.Points[p] & 0xFFF;
                    return TerrainRaster.Between((g.Points[i] & 0x8000) != 0, H(i), H(i + 1), H(i + w), H(i + w + 1), fx, fy);
                }
                return MathF.Abs(4 * (By(Now) - By(Was)) - (now.Z - was.Z)) <= 4;
            }
        }

        /// <summary>Changed ground, one entry for each stretch of it.</summary>
        static IEnumerable<Stretch> Ground(int map, GroundState now, GroundState was)
        {
            if (now.Width != was.Width || now.Points.Length != was.Points.Length)
            {
                yield return new Stretch(new GameChange { Kind = ChangeKind.Ground, Map = map, X = now.Width / 2f, Row = now.Points.Length / now.Width / 2f, Text = "the map has another size." });
                yield break;
            }
            if (now.Water != was.Water) yield return new Stretch(new GameChange { Kind = ChangeKind.Ground, Map = map, X = now.Width / 2f, Row = now.Points.Length / now.Width / 2f, Text = FormattableString.Invariant($"the water height was {was.Water:0.##}, now {now.Water:0.##}.") });
            var squares = new Dictionary<(int X, int Y), List<int>>();
            for (int i = 0; i < now.Points.Length; i++)
                if (now.Points[i] != was.Points[i])
                {
                    var key = (i % now.Width / Square, i / now.Width / Square);
                    if (!squares.TryGetValue(key, out var l)) squares[key] = l = new();
                    l.Add(i);
                }
            while (squares.Count > 0)
            {
                var todo = new Stack<(int X, int Y)>(new[] { squares.Keys.First() });
                var points = new List<int>();
                while (todo.TryPop(out var s))
                {
                    if (!squares.Remove(s, out var l)) continue;
                    points.AddRange(l);
                    for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) todo.Push((s.X + dx, s.Y + dy));
                }
                int x0 = points.Min(i => i % now.Width), x1 = points.Max(i => i % now.Width), y0 = points.Min(i => i / now.Width), y1 = points.Max(i => i / now.Width);
                int heights = points.Count(i => ((now.Points[i] ^ was.Points[i]) & 0xFFF) != 0), holes = points.Count(i => ((now.Points[i] ^ was.Points[i]) & 0x1000) != 0), looks = points.Count(i => ((now.Points[i] ^ was.Points[i]) & ~0x1FFFu) != 0);
                var what = new List<string>();
                if (heights > 0) what.Add($"{heights} heights");
                if (looks > 0) what.Add($"{looks} textures");
                if (holes > 0) what.Add($"{holes} holes");
                yield return new Stretch(new GameChange { Kind = ChangeKind.Ground, Map = map, X = (x0 + x1) / 2f, Row = (y0 + y1) / 2f, Text = $"{string.Join(", ", what)}, from ({x0}, {y0}) to ({x1}, {y1})" }) { Points = points.ToHashSet(), Now = now, Was = was };
            }
        }
    }

    /// <summary>A map's ground: its points as stored, and the water height.</summary>
    public sealed record GroundState(int Width, uint[] Points, float Water);
}
