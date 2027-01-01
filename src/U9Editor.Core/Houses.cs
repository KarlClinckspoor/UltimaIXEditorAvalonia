using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>A building as it stands on one of the maps.</summary>
    public sealed class House
    {
        public int Map { get; init; }
        /// <summary>Walls, floors and roofs, the largest walls first.</summary>
        public IReadOnlyList<MapObject> Body { get; init; }
        /// <summary>Doors, stairs, windows, chimneys and the like on and in it.</summary>
        public IReadOnlyList<MapObject> Fittings { get; internal set; } = Array.Empty<MapObject>();
        /// <summary>Everything else inside, with the detector zone that shows it.</summary>
        public IReadOnlyList<MapObject> Furniture { get; internal set; } = Array.Empty<MapObject>();
        /// <summary>The box round its body, in object units.</summary>
        public Vector3 Low { get; init; }
        public Vector3 High { get; init; }
        public string Name { get; init; }
        /// <summary>Something to live in or to enter; not a city wall, a floor, a walkway and the like.</summary>
        public bool IsHouse { get; init; }
        /// <summary>Where the same building stands as well: map, x, y in object units.</summary>
        public List<(int Map, int X, int Y)> Places { get; } = new();
        public MapObject Main => Body[0];
        public IEnumerable<MapObject> Shown => Body.Concat(Fittings);
    }

    /// <summary>A building part seen with another: where it goes, in the axes of that one.</summary>
    /// <param name="Exact">Both have the same spot, as parts made for each other have.</param>
    /// <param name="Seen">How many times it stands like this on the maps.</param>
    /// <param name="Of">How many times the other one stands there, with or without it.</param>
    public sealed record HousePart(MapObject Example, MapObject With, Vector3 Offset, float Turn, bool Exact, int Seen, int Of = 1)
    {
        /// <summary>Nearly every such building has it.</summary>
        public bool Always => Exact && Seen * 4 >= Of * 3;
        public int Type => Example.Type;
    }

    /// <summary>
    /// The buildings of the game's maps, put together from their parts. Parts of one building mostly have exactly the same spot (x and y), as they
    /// were modelled together; others lie over each other. What is a building part is said by the editor's own groups of types.
    /// </summary>
    public sealed class HouseCatalog
    {
        static readonly string[] groups = { "House parts", "Houses", "Castle parts" };
        /// <summary>Walls and roofs are at least this wide both ways; smaller parts are fittings.</summary>
        const float Wide = 240, SameSpot = 4, Around = 48, OneStorey = 60;
        const int FirstThing = 512;
        /// <summary>The maps from here on are old copies of others.</summary>
        public const int FirstCopy = 160;
        static readonly string[] open = { "upper floor", "wall,", "wall corner", "gate arch", "floor", "walkway", "balcony", "terrace", "stairs", "spiral stairs", "wooden pergola", "wooden frame", "wooden platform", "timber", "roof", "arch", "plank floor", "stone step", "scaffold", "tree platform", "throne dais", "tent poles", "low " };

        public IReadOnlyList<House> Houses { get; private init; }
        /// <summary>All of them, also where the same one stands more than once.</summary>
        IReadOnlyList<House> standing;

        sealed record Piece(MapObject O, Vector3 Low, Vector3 High)
        {
            public float Area => (High.X - Low.X) * (High.Y - Low.Y);
            public int Group = -1;
        }

        static bool Building(int type, string name) => TypeCatalog.GroupsOf(type, name).Any(g => groups.Contains(g));

        static bool IsRoof(string called) => called.Contains("roof", StringComparison.Ordinal) && !called.Contains("wall", StringComparison.Ordinal) && !called.Contains("house", StringComparison.Ordinal)
            && !called.Contains("hut", StringComparison.Ordinal) && !called.Contains("tower", StringComparison.Ordinal);

        /// <summary>Walls give a building its name, then whatever else stands, then floors, and roofs last.</summary>
        static int Rank(string called) => IsRoof(called) ? 3 : called.StartsWith("floor", StringComparison.Ordinal) || called.Contains("floor,", StringComparison.Ordinal) && !called.Contains("wall", StringComparison.Ordinal) ? 2
            : open.Any(w => called.StartsWith(w, StringComparison.Ordinal)) ? 1 : 0;

        /// <param name="maps">Each map's objects, both files; those first named count as where a building is from.</param>
        /// <param name="readModel">A record of sappear.flx.</param>
        public static HouseCatalog Build(IEnumerable<(int Map, IReadOnlyList<MapObject> Objects)> maps, TypeTable types, TypeNames names, Func<int, byte[]> readModel)
        {
            var boxes = new Dictionary<int, (Vector3 Min, Vector3 Max)?>();
            (Vector3 Low, Vector3 High)? Box(MapObject o)
            {
                int model = o.Model >= 0 ? o.Model : types[o.Type].DefaultModel;
                if (!boxes.TryGetValue(model, out var b)) boxes[model] = b = KitCatalog.Bounds(model, readModel);
                if (b is not { } box) return null;
                var (sx, sy, sz) = o.Map.ScaleOf(o);
                var q = o.Rotation.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(o.Rotation);
                Vector3 low = new(float.MaxValue), high = new(float.MinValue), size = new Vector3(sx, sy, sz) / 100f, at = new(o.MapX, o.MapY, o.Z);
                for (int i = 0; i < 8; i++)
                {
                    var p = Vector3.Transform(new Vector3((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z) * size, q) + at;
                    low = Vector3.Min(low, p); high = Vector3.Max(high, p);
                }
                return (low, high);
            }
            string Called(int type) => (TypeCatalog.Called(type, names?[type]) ?? "").ToLowerInvariant();

            var standing = new List<House>();
            foreach (var (map, objects) in maps)
            {
                var large = new List<Piece>();
                var small = new List<MapObject>();
                foreach (var o in objects)
                {
                    if (o.Removed || o.Type < FirstThing || o.Type >= types.Count) continue;
                    bool door = SetUps.IsDoor(o, types);
                    if (!door && !Building(o.Type, names?[o.Type])) continue;
                    if (!door && Box(o) is { } b && b.High.X - b.Low.X >= Wide && b.High.Y - b.Low.Y >= Wide) large.Add(new Piece(o, b.Low, b.High)); else small.Add(o);
                }
                int found = 0;
                foreach (var first in large)
                {
                    if (first.Group >= 0) continue;
                    var group = new List<Piece> { first };
                    first.Group = found++;
                    for (int i = 0; i < group.Count; i++)
                        foreach (var p in large)
                            if (p.Group < 0 && Belong(group[i], p)) { p.Group = first.Group; group.Add(p); }
                    var body = group.OrderBy(p => Rank(Called(p.O.Type))).ThenByDescending(p => p.Area).ThenBy(p => p.O.Z).ToList();
                    if (IsRoof(Called(body[0].O.Type))) continue;           // a roof without walls
                    Vector3 low = body.Select(p => p.Low).Aggregate(Vector3.Min), high = body.Select(p => p.High).Aggregate(Vector3.Max);
                    if (high.Z - low.Z < OneStorey) continue;               // a floor or a path
                    standing.Add(new House { Map = map, Body = body.Select(p => p.O).ToList(), Low = low, High = high, IsHouse = Rank(Called(body[0].O.Type)) == 0, Name = TypeCatalog.Called(body[0].O.Type, names?[body[0].O.Type]) ?? $"type {body[0].O.Type}" });
                }
                // what is in and on each: the smallest building round a thing has it
                var here = standing.Where(h => h.Map == map).OrderBy(h => (h.High.X - h.Low.X) * (h.High.Y - h.Low.Y)).ToList();
                House Of(MapObject o, float more) => here.FirstOrDefault(h => o.MapX > h.Low.X - more && o.MapX < h.High.X + more && o.MapY > h.Low.Y - more && o.MapY < h.High.Y + more && o.Z > h.Low.Z - 64 && o.Z < h.High.Z + more);
                foreach (var g in small.Select(o => (O: o, House: Of(o, Around))).Where(x => x.House != null).GroupBy(x => x.House)) g.Key.Fittings = g.Select(x => x.O).ToList();
                var used = here.SelectMany(h => h.Shown).ToHashSet();
                foreach (var g in objects.Where(o => !o.Removed && o.Type >= FirstThing && !used.Contains(o) && (TypeCatalog.HelperName(o.Type) == null || o.Type == Spawns.DetectorType))
                                         .Select(o => (O: o, House: Of(o, 0))).Where(x => x.House != null)
                                         // plants and stones of a garden on a slope lie deeper than its lowest floor
                                         .Where(x => x.O.Type == Spawns.DetectorType || x.O.Z >= x.House.Body.Min(o => o.Z) - 24).GroupBy(x => x.House)) g.Key.Furniture = g.Select(x => x.O).ToList();
            }
            // the same building again: the one with the most in it stands for all
            var once = new List<House>();
            foreach (var g in standing.GroupBy(Likeness))
            {
                var best = g.OrderByDescending(h => h.Fittings.Count + h.Furniture.Count).First();
                best.Places.AddRange(g.Select(h => (h.Map, h.Main.MapX, h.Main.MapY)));
                once.Add(best);
            }
            return new HouseCatalog { Houses = once.OrderByDescending(h => h.IsHouse).ThenBy(h => h.Name, StringComparer.Ordinal).ThenBy(h => h.Main.Type).ToList(), standing = standing };
        }

        static bool Belong(Piece a, Piece b)
        {
            if (Same(a.O, b.O) && a.O.Type != b.O.Type) return MathF.Max(a.Low.Z, b.Low.Z) - MathF.Min(a.High.Z, b.High.Z) < 400;
            float x = MathF.Min(a.High.X, b.High.X) - MathF.Max(a.Low.X, b.Low.X), y = MathF.Min(a.High.Y, b.High.Y) - MathF.Max(a.Low.Y, b.Low.Y);
            if (x <= 0 || y <= 0 || MathF.Max(a.Low.Z, b.Low.Z) - MathF.Min(a.High.Z, b.High.Z) > 32) return false;
            return x * y >= 0.5f * MathF.Min(a.Area, b.Area);
        }

        static bool Same(MapObject a, MapObject b) => Math.Abs(a.MapX - b.MapX) <= SameSpot && Math.Abs(a.MapY - b.MapY) <= SameSpot;

        static (Vector3 Offset, float Turn) Relative(MapObject o, MapObject to)
        {
            float yaw = MapEditor.Yaw(to.Rotation), turn = MapEditor.Yaw(o.Rotation) - yaw;
            return (KitCatalog.ToLocal(new Vector3(o.MapX - to.MapX, o.MapY - to.MapY, o.Z - to.Z), yaw), turn - 360 * MathF.Round(turn / 360));
        }

        static string Likeness(House h) => string.Join(' ', h.Body.Select(o =>
        {
            var (at, _) = Relative(o, h.Main);
            return (o.Type, FormattableString.Invariant($"{o.Type}:{MathF.Round(at.X / 64)},{MathF.Round(at.Y / 64)},{MathF.Round(at.Z / 64)}"));
        }).OrderBy(x => x).Select(x => x.Item2));

        /// <summary>
        /// The walls, floors and roofs that stand with a type of building part on any map, those made for it first. Empty for what is no large building part.
        /// </summary>
        public List<HousePart> PartsFor(int type)
        {
            var seen = new List<HousePart>();
            int times = standing.Sum(h => h.Body.Count(o => o.Type == type));
            foreach (var h in standing)
                foreach (var with in h.Body.Where(o => o.Type == type))
                    foreach (var o in h.Body)
                    {
                        if (o == with || o.Type == type) continue;
                        var (offset, turn) = Relative(o, with);
                        if (new Vector2(offset.X, offset.Y).Length() > 1600) continue;      // the far side of a castle
                        int i = seen.FindIndex(p => p.Type == o.Type && Vector3.Distance(p.Offset, offset) <= 24 && MathF.Abs(MathF.IEEERemainder(p.Turn - turn, 360)) < 8);
                        if (i < 0) seen.Add(new HousePart(o, with, offset, turn, Same(o, with), 1)); 
                        else if (Same(o, with) && !seen[i].Exact) seen[i] = new HousePart(o, with, offset, turn, true, seen[i].Seen + 1);     // placed by hand a little off elsewhere
                        else seen[i] = seen[i] with { Seen = seen[i].Seen + 1 };
                    }
            // one way for each part: as it is made, else as it stands most often
            return seen.GroupBy(p => p.Type).Select(g => g.OrderByDescending(p => p.Exact).ThenByDescending(p => p.Seen).First() with { Of = times })
                .OrderByDescending(p => p.Exact).ThenByDescending(p => p.Seen).ThenBy(p => p.Type).ToList();
        }

        /// <summary>Whether a part stands there already, next to one that it goes with.</summary>
        public static bool Stands(MapEditor ed, MapObject with, HousePart part)
        {
            var at = PlaceOf(with, part);
            return ed.Objects.All.Any(o => !o.Source.Removed && o.Source.Type == part.Type && Vector3.Distance(new(o.Source.MapX, o.Source.MapY, o.Source.Z), at) < 24);
        }

        static Vector3 PlaceOf(MapObject with, HousePart part) => new Vector3(with.MapX, with.MapY, with.Z) + KitCatalog.ToMap(part.Offset, MapEditor.Yaw(with.Rotation));

        /// <summary>Puts parts on the object they go with, as one undo step.</summary>
        public static PasteResult Add(MapEditor ed, MapObject with, IReadOnlyList<HousePart> parts)
        {
            if (parts.Count == 0) throw new InvalidOperationException("No part is picked.");
            float yaw = MapEditor.Yaw(with.Rotation);
            // each part lies in the prefab as it does round an object that is not turned
            var p = new Prefab { Name = "building parts", Width = 2, Height = 2 };
            foreach (var part in parts)
            {
                var tree = part.Example.Map.TreeOf(part.Example);
                Prefab.SetRotation(tree.Record, Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MapEditor.Yaw(part.With.Rotation) * MathF.PI / 180) * Prefab.RotationOf(tree.Record)));
                if (part.Example.Map.Kind == ObjectFileKind.Nonfixed && tree.Link > 0) tree.Link = 0;
                p.Objects.Add(new PrefabObject { Kind = part.Example.Map.Kind, Tree = tree, X = (int)MathF.Round(part.Offset.X), Y = (int)MathF.Round(part.Offset.Y), Z = (int)MathF.Round(part.Offset.Z) });
            }
            return ed.PastePrefab(p, 0, 0, new PasteOptions { Exact = (new Vector3(with.MapX, with.MapY, with.Z), yaw), Description = parts.Count == 1 ? "a building part" : $"{parts.Count} building parts" });
        }

        /// <summary>A building as a prefab, to be pasted with all its parts at one height.</summary>
        /// <param name="groundZ">The ground's height at a place on the building's own map, in object units.</param>
        /// <param name="scripts">For doors and zones that run one; null leaves the scripts out.</param>
        public static Prefab ToPrefab(House h, bool furniture, Func<int, int, int> groundZ, U9.Formats.Triggers.TriggerScripts scripts)
        {
            var all = h.Shown.Concat(furniture ? h.Furniture : Array.Empty<MapObject>()).ToList();
            int x0 = (int)MathF.Floor(Math.Min(h.Low.X, all.Min(o => o.MapX)) / 128), y0 = (int)MathF.Floor(Math.Min(h.Low.Y, all.Min(o => o.MapY)) / 128);
            int x1 = (int)MathF.Ceiling(Math.Max(h.High.X, all.Max(o => o.MapX)) / 128), y1 = (int)MathF.Ceiling(Math.Max(h.High.Y, all.Max(o => o.MapY)) / 128);
            var p = new Prefab { Name = h.Name, SourceMap = h.Map, Width = x1 - x0 + 1, Height = y1 - y0 + 1, Together = true };
            var zones = StandingGround.Furnished(all);
            foreach (var o in all)
            {
                var tree = o.Map.TreeOf(o);
                // without its detector zone a thing that waits for it would never show
                if (o.Map.Kind == ObjectFileKind.Nonfixed && (o.Flags & StandingGround.AbsentFlags) == StandingGround.AbsentFlags && !zones.Contains(o.Link))
                    BitConverter.TryWriteBytes(tree.Record.AsSpan(0x14), o.Flags & ~StandingGround.AbsentFlags);
                p.Objects.Add(new PrefabObject { Kind = o.Map.Kind, Tree = tree, X = o.MapX - x0 * 128, Y = o.MapY - y0 * 128, Z = o.Z, GroundZ = groundZ(o.MapX, o.MapY) });
                if (scripts == null) continue;
                foreach (var s in Prefab.SlotsOf(tree)) if (!p.Scripts.ContainsKey(s.Slot) && scripts.IsUsed(s.Slot)) p.Scripts[s.Slot] = scripts[s.Slot];
            }
            return p;
        }
    }
}
