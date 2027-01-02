using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// What highway.dat does not say: the map each point is on (that of its marker), and the characters whose schedules use a
    /// highway or a point.
    /// </summary>
    public sealed class HighwayPlaces
    {
        /// <summary>A marker this near a point, in object units, stands on it.</summary>
        public const int Near = 3;
        readonly Dictionary<int, int> maps = new();
        readonly Dictionary<(int From, int To), SortedSet<int>> travellers = new();
        readonly Dictionary<int, SortedSet<int>> goers = new();

        /// <summary>The map a point is on, or -1. Of several maps with a marker there (the game has unused copies of Britannia) the first counts.</summary>
        public int MapOf(int point) => maps.TryGetValue(point, out int m) ? m : -1;
        public void SetMap(int point, int map) => maps[point] = map;

        /// <summary>After an undo or redo of a map: points that are gone have no map, and those that are back are on the map of their marker.</summary>
        public void Again(HighwayFile file, int map, ObjectMap nonfixed)
        {
            foreach (int gone in maps.Keys.Where(k => file[k] == null).ToList()) maps.Remove(gone);
            foreach (var o in nonfixed?.Objects ?? Enumerable.Empty<MapObject>())
                if (IsMarker(o) && file[o.Link] is { } p && !maps.ContainsKey(p.Id) && StandsOn(o, p)) maps[p.Id] = map;
        }

        /// <summary>The NPC numbers whose schedules send them along a highway.</summary>
        public IReadOnlyCollection<int> Travellers(int from, int to) => travellers.TryGetValue((from, to), out var s) ? s : Array.Empty<int>();
        /// <summary>The NPC numbers whose schedules put them at a point at once.</summary>
        public IReadOnlyCollection<int> Goers(int point) => goers.TryGetValue(point, out var s) ? s : Array.Empty<int>();
        /// <summary>The pairs of points schedules ask a highway for.</summary>
        public IEnumerable<(int From, int To)> Asked => travellers.Keys;

        public static HighwayPlaces Find(HighwayFile file, IEnumerable<(int Map, ObjectMap Nonfixed)> maps, IReadOnlyDictionary<int, IReadOnlyList<NpcSchedule>> schedules)
        {
            var h = new HighwayPlaces();
            foreach (var (map, nonfixed) in maps.OrderBy(m => m.Map))
                foreach (var o in nonfixed.Objects)
                    if (IsMarker(o) && file[o.Link] is { } p && !h.maps.ContainsKey(p.Id) && StandsOn(o, p)) h.maps[p.Id] = map;
            h.Take(schedules);
            return h;
        }

        /// <summary>Notes who goes where by these schedules, in place of what was noted before.</summary>
        public void Take(IReadOnlyDictionary<int, IReadOnlyList<NpcSchedule>> schedules)
        {
            travellers.Clear();
            goers.Clear();
            foreach (var (npc, list) in schedules ?? new Dictionary<int, IReadOnlyList<NpcSchedule>>())
                foreach (var e in list.SelectMany(s => s.Entries))
                {
                    if (e.Tag is 1 or 2) Add(travellers, (e.A, e.B), npc);
                    else if (e.Tag == 3) Add(goers, e.A, npc);
                }
            static void Add<K>(Dictionary<K, SortedSet<int>> d, K key, int npc) { if (!d.TryGetValue(key, out var s)) d[key] = s = new(); s.Add(npc); }
        }

        public static bool IsMarker(MapObject o) => !o.Removed && o.Map.Kind == ObjectFileKind.Nonfixed && o.Type == 1134;
        public static bool StandsOn(MapObject marker, HighwayPoint p) => Math.Abs(marker.MapX - p.X) <= Near && Math.Abs(marker.MapY - p.Y) <= Near;
    }

    /// <summary>
    /// The highways NPCs travel by (static/highway.dat). A point is a marker and an entry in that file, and the game goes by the
    /// file; so a point's marker that is moved, in whatever way, takes its entry along.
    /// </summary>
    public sealed partial class MapEditor
    {
        /// <summary>static/highway.dat, shared by every map's editor; null when the game has none.</summary>
        public HighwayFile Highways { get; set; }
        /// <summary>Where its points are; without it markers move alone.</summary>
        public HighwayPlaces HighwayPlaces { get; set; }
        /// <summary>The network changed, by an edit, undo or redo.</summary>
        public event Action HighwaysEdited;

        long highwaysSavedAt;
        long HighwaysTop => TopTouching(s => s.Highways != null);
        public bool HighwaysChanged => HighwaysTop != highwaysSavedAt;

        /// <summary>A place on a new way: a point there is, or a new one at a place (object units).</summary>
        public readonly record struct HighwayStop(int Id, int X, int Y, int Z)
        {
            public static HighwayStop At(int id) => new(id, 0, 0, 0);
            public static HighwayStop New(int x, int y, int z) => new(0, x, y, z);
            public bool IsNew => Id == 0;
        }

        /// <summary>The point an object is the marker of, or null.</summary>
        public HighwayPoint? HighwayPointOf(SceneObject o) =>
            o != null && Highways != null && HighwayPlaces?.MapOf(o.Source.Link) == MapNumber && HighwayPlaces.IsMarker(o.Source) && Highways[o.Source.Link] is { } p &&
            HighwayPlaces.StandsOn(o.Source, p) ? p : null;

        /// <summary>The points on this map with their markers (null: the marker is gone; the game goes on using the point).</summary>
        public Dictionary<int, (HighwayPoint Point, SceneObject Marker)> HighwayPointsHere()
        {
            var here = new Dictionary<int, (HighwayPoint, SceneObject)>();
            if (Highways == null || HighwayPlaces == null) return here;
            foreach (var p in Highways.Points) if (HighwayPlaces.MapOf(p.Id) == MapNumber) here[p.Id] = (p, null);
            foreach (var o in Objects.All) if (HighwayPointOf(o) is { } p) here[p.Id] = (p, o);
            return here;
        }

        /// <summary>The highways that start on this map.</summary>
        public List<Highway> HighwaysHere() =>
            Highways == null || HighwayPlaces == null ? new() : Highways.Highways.Where(h => HighwayPlaces.MapOf(h.From) == MapNumber).ToList();

        Dictionary<MapObject, int> MarkersOnPoints()
        {
            var on = new Dictionary<MapObject, int>();
            if (Highways == null || HighwayPlaces == null || Nonfixed == null) return on;
            foreach (var o in Nonfixed.Objects)
                if (HighwayPlaces.IsMarker(o) && HighwayPlaces.MapOf(o.Link) == MapNumber && Highways[o.Link] is { } p && HighwayPlaces.StandsOn(o, p)) on[o] = p.Id;
            return on;
        }

        /// <summary>After an edit: the entries of points whose markers were moved follow them.</summary>
        void FollowMarkers(Dictionary<MapObject, int> before)
        {
            foreach (var (o, id) in before)
                if (!o.Removed && o.Link == id && Highways[id] is { } p && !HighwayPlaces.StandsOn(o, p)) Highways.SetPoint(new HighwayPoint(id, o.MapX, o.MapY));
        }

        void NeedHighways()
        {
            if (Highways == null) throw new InvalidOperationException("This game folder has no static/highway.dat.");
            if (Nonfixed == null) throw new InvalidOperationException("This map has no nonfixed object file.");
        }

        /// <summary>A number for a new point: one above the highest, or a gap, that no point and nothing on this map has.</summary>
        int FreePoint()
        {
            var used = Nonfixed.Objects.Select(o => o.Link).Concat(Highways.Points.Select(p => p.Id)).ToHashSet();
            int id = Highways.Points.Select(p => p.Id).DefaultIfEmpty(49999).Max() + 1;
            while (id <= 65000 && used.Contains(id)) id++;
            if (id > 65000) for (id = 50000; used.Contains(id);) id++;
            return id <= 65000 ? id : throw new InvalidOperationException("No number is free for another point.");
        }

        int Stop(HighwayStop s, byte[] marker)
        {
            if (!s.IsNew)
            {
                if (HighwayPlaces?.MapOf(s.Id) is int map && map != MapNumber) throw new InvalidOperationException($"Point {s.Id} is on map {map}. A highway stays on one map.");
                return s.Id;
            }
            int id = FreePoint();
            int x = Math.Clamp(s.X, 0, Nonfixed.Width * ObjectMap.ChunkUnits - 1), y = Math.Clamp(s.Y, 0, Nonfixed.Height * ObjectMap.ChunkUnits - 1);
            var m = Nonfixed.Add(marker, null, x, y, Math.Clamp(s.Z, MapObject.MinZ, MapObject.MaxZ));
            Nonfixed.SetLink(m, id);
            Highways.SetPoint(new HighwayPoint(id, m.MapX, m.MapY));
            HighwayPlaces?.SetMap(id, MapNumber);
            return id;
        }

        /// <summary>A new point by itself: its marker and its entry. Returns its number.</summary>
        public int NewHighwayPoint(int x, int y, int z)
        {
            NeedHighways();
            var marker = TemplateFor(ObjectFileKind.Nonfixed, 1134);
            return Apply(Nonfixed, "new highway point", () => Stop(HighwayStop.New(x, y, z), marker));
        }

        /// <summary>
        /// Joins points into a highway from the first to the last, making those that are new; with <paramref name="back"/> the way
        /// back as well. The last point must not come earlier too: the game ends the trip there (some shipped highways end where they
        /// start, and nobody gets past their first point). One undo step.
        /// </summary>
        public Highway NewHighway(IReadOnlyList<HighwayStop> stops, bool back)
        {
            NeedHighways();
            if (stops.Count < 2) throw new InvalidOperationException("A highway needs at least two points.");
            CheckEnds(stops.Select(s => s.IsNew ? -1 : s.Id).ToList(), back);
            if (!stops[0].IsNew && !stops[^1].IsNew && (Highways.Find(stops[0].Id, stops[^1].Id) != null || (back && Highways.Find(stops[^1].Id, stops[0].Id) != null)))
                throw new InvalidOperationException($"There is already a highway between {stops[0].Id} and {stops[^1].Id}. Change its points instead.");
            var marker = TemplateFor(ObjectFileKind.Nonfixed, 1134);
            return Apply(Nonfixed, "new highway", () =>
            {
                var ids = stops.Select(s => Stop(s, marker)).ToList();
                var h = Highways.SetHighway(ids);
                if (back) Highways.SetHighway(Enumerable.Reverse(ids).ToList());
                return h;
            });
        }

        const string EndsEarly = "A highway cannot pass the point where it ends: the game ends the trip there. Make two highways, there and back.";

        static void CheckEnds(List<int> ids, bool back)
        {
            if (ids[^1] >= 0 && ids.IndexOf(ids[^1]) < ids.Count - 1 || back && ids[0] >= 0 && ids.LastIndexOf(ids[0]) > 0) throw new InvalidOperationException(EndsEarly);
        }

        /// <summary>Puts a point into a highway after its <paramref name="after"/>-th (0 the first); the ends stay.</summary>
        public Highway InsertHighwayPoint(Highway h, int after, HighwayStop stop)
        {
            NeedHighways();
            if (after < 0 || after >= h.Points.Count - 1) throw new InvalidOperationException("A point goes between two others. The ends stay, because schedules ask for them.");
            if (!stop.IsNew && stop.Id == h.To) throw new InvalidOperationException(EndsEarly);
            var marker = TemplateFor(ObjectFileKind.Nonfixed, 1134);
            return Apply(Nonfixed, "insert highway point", () =>
            {
                var ids = h.Points.ToList();
                ids.Insert(after + 1, Stop(stop, marker));
                return Highways.SetHighway(ids);
            });
        }

        /// <summary>Takes a point between the ends out of a highway; the point itself stays.</summary>
        public Highway TakeFromHighway(Highway h, int index)
        {
            NeedHighways();
            if (index <= 0 || index >= h.Points.Count - 1) throw new InvalidOperationException("The ends stay, because schedules ask for them. Delete the highway instead.");
            return Apply(Nonfixed, "take out highway point", () => Highways.SetHighway(h.Points.Where((_, i) => i != index).ToList()));
        }

        public void DeleteHighway(Highway h)
        {
            NeedHighways();
            Apply(Nonfixed, "delete highway", () => Highways.RemoveHighway(h.From, h.To));
        }

        /// <summary>Deletes a point that is on no highway: its entry and its marker.</summary>
        public void DeleteHighwayPoint(SceneObject marker)
        {
            NeedHighways();
            if (HighwayPointOf(marker) is not { } p) throw new InvalidOperationException("This is not the marker of a highway point.");
            int ways = Highways.Through(p.Id).Count();
            if (ways > 0) throw new InvalidOperationException($"Point {p.Id} is on {(ways == 1 ? "a highway" : ways + " highways")}. Take it out of {(ways == 1 ? "it" : "them")} first.");
            if (HighwayPlaces.Goers(p.Id).Count > 0) throw new InvalidOperationException($"Schedules send characters straight to point {p.Id}.");
            Apply(Nonfixed, "delete highway point", () => { Highways.RemovePoint(p.Id); Nonfixed.Remove(marker.Source); return 0; });
        }
    }
}
