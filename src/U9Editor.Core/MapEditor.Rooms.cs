using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Rooms made of painted squares. The game knows no rooms, only their pieces: the squares and what was picked are kept in a file
    /// of the editor's own, as the groups are.
    /// </summary>
    public sealed partial class MapEditor
    {
        public const string RoomsFile = "u9editor-rooms.json";
        ImmutableList<Room> rooms = ImmutableList<Room>.Empty;
        string roomsPath;
        /// <summary>Rooms were copied or restored since the last save; other changes of theirs are changes of objects.</summary>
        public bool RoomsChanged { get; private set; }
        /// <summary>How many rooms of the file are rooms no longer, because another program changed their pieces.</summary>
        public int RoomsLetGo { get; private set; }

        /// <summary>The map's rooms as their pieces stand now.</summary>
        public List<Room> Rooms() => rooms.Select(r => r.Settled()).Where(r => r != null).ToList();

        /// <summary>The room an object is a piece of, and where in it.</summary>
        public (Room Room, RoomKey Key)? RoomOf(MapObject o)
        {
            foreach (var r in rooms)
                if (r.Pieces.Any(p => p.Value == o) && r.Settled() is { } s && s.Pieces.FirstOrDefault(p => p.Value == o) is { Value: not null } at) return (s, at.Key);
            return null;
        }

        /// <summary>
        /// Makes a room what it is to be: of its pieces only those are exchanged that change. One undo step. Without squares it is gone.
        /// </summary>
        /// <param name="next">A new room, or one of <see cref="Rooms"/> changed.</param>
        public Room ChangeRoom(Room next, string description)
        {
            if (Fixed == null) throw new InvalidOperationException("This map has no fixed object file.");
            var plan = next.Plan() ?? throw new InvalidOperationException("No pieces of this kind fit together round that opening: it needs more wall beside it.");
            float most = Fixed.Width * ObjectMap.ChunkUnits - 1, far = Fixed.Height * ObjectMap.ChunkUnits - 1;
            if (plan.Values.Any(p => p.Position.X < 0 || p.Position.Y < 0 || p.Position.X > most || p.Position.Y > far)) throw new InvalidOperationException("The room would reach over the edge of the map.");
            var records = new Dictionary<int, byte[]>();
            foreach (int t in plan.Values.Select(p => p.Type).Distinct()) { CheckPlaceable(ObjectFileKind.Fixed, t); records[t] = TemplateFor(ObjectFileKind.Fixed, t); }
            var hidden = new List<MapObject>();
            var changed = Apply(Fixed, description, () =>
            {
                var pieces = next.Pieces.ToBuilder();
                var group = next.Pieces.Count == 0 ? null : groups.Find(g => next.Pieces.Values.All(o => o.Removed || g.Contains(o)));
                var away = new HashSet<RoomKey>();
                foreach (var (key, o) in next.Pieces)
                {
                    if (!o.Removed && Objects.Of(o) is { } seen)
                    {
                        if (seen.Locked) { plan.Remove(key); continue; }        // as one changed by hand
                        if (seen.PutAway) away.Add(key);
                    }
                    if (plan.TryGetValue(key, out var p) && p.Type == o.Type && Vector3.Distance(p.Position, new Vector3(o.MapX, o.MapY, o.Z)) <= 2.6f && KitCatalog.UprightYaw(o.Rotation) is { } yaw && MathF.Abs(KitBuilding.Wrap(yaw - p.Yaw)) <= 0.5f) { plan.Remove(key); continue; }
                    if (!o.Removed) Fixed.Remove(o);
                    pieces.Remove(key);
                }
                foreach (var (key, p) in plan)
                {
                    var o = Fixed.Add(records[p.Type], null, p.MapX, p.MapY, Math.Clamp(p.Z, MapObject.MinZ, MapObject.MaxZ));
                    o.SetRotation(p.Rotation);
                    pieces[key] = o;
                    group?.Add(o);          // one that is taken back again is left out by itself
                }
                var made = next with { Pieces = pieces.ToImmutable() };
                hidden.AddRange(away.Where(pieces.ContainsKey).Select(k => pieces[k]));
                int i = rooms.FindIndex(r => r.Id == made.Id);
                rooms = made.Squares.Count == 0 ? (i < 0 ? rooms : rooms.RemoveAt(i)) : i < 0 ? rooms.Add(made) : rooms.SetItem(i, made);
                return made;
            });
            foreach (var o in hidden) if (Objects.Of(o) is { } seen) seen.PutAway = true;       // as what was there before
            return changed;
        }

        /// <summary>Exchanges a wall, doorway or tile that belongs to no painted room for another of its family, in its place.</summary>
        public SceneObject ExchangePiece(MapObject o, int type, string description)
        {
            if (Exchanged(o, type) is not { } p) throw new InvalidOperationException("That piece does not fit here.");
            CheckPlaceable(ObjectFileKind.Fixed, type);
            var record = TemplateFor(ObjectFileKind.Fixed, type);
            return Objects.Of(Apply(Fixed, description, () =>
            {
                Fixed.Remove(o);
                var made = Fixed.Add(record, null, p.MapX, p.MapY, Math.Clamp(p.Z, MapObject.MinZ, MapObject.MaxZ));
                made.SetRotation(p.Rotation);
                groups.Find(g => g.Contains(o))?.Add(made);
                return made;
            }));
        }

        /// <summary>Where another piece of its family goes to stand in for one on the map; null when it cannot, as with a cave wall of another thickness.</summary>
        public static KitPlacement? Exchanged(MapObject o, int type)
        {
            if (RoomFamily.With(o.Type) is not { } family || family.Piece(o.Type) is not { } was || family.Piece(type) is not { } p || KitCatalog.UprightYaw(o.Rotation) is not { } yaw || !Room.CanStand(p, was.Corners)) return null;
            int turn = Room.Quarters(p, was.Corners);
            if (Enumerable.Range(0, 4).Any(s => p.Rims[s] != was.Rims[(s + turn) % 4])) return null;
            float to = yaw + 90 * turn;
            return new KitPlacement(type, new Vector3(o.MapX, o.MapY, o.Z) + KitCatalog.ToMap(new Vector3(was.Middle, 0), yaw) - KitCatalog.ToMap(new Vector3(p.Middle, 0), to), KitBuilding.Wrap(to));
        }

        // ---- corridors at walls

        /// <summary>The doorway of a room's family for a corridor's end at one of its walls: where that doorway's own end would be.</summary>
        static IEnumerable<(Room Room, RoomKey Key, int Type, Vector3 Place, float Direction, PieceEnd Door)> DoorsFor(Room room, PieceLibrary library, PieceEnd end)
        {
            var fitting = room.Family.Of(RoomRole.Opening).Select(p => (Piece: p, Door: Room.DoorOf(library, p.Type))).Where(p => p.Door != null && p.Door.Fits(end)).ToList();
            if (fitting.Count == 0) yield break;
            foreach (var (key, corners) in room.Places())
            {
                if (Room.RoleOf(corners) != RoomRole.Wall || room.Chosen.ContainsKey(key) || !room.Pieces.ContainsKey(key)) continue;
                foreach (var (piece, door) in fitting)
                {
                    var s = room.Spot(key, corners, piece);
                    yield return (room, key, piece.Type, s.Position + KitCatalog.ToMap(door.Place, s.Yaw), KitBuilding.Wrap(door.Direction + s.Yaw), door);
                }
            }
        }

        /// <summary>
        /// Opens the plain walls that an open corridor has come to, and closes again those opened so whose corridor is gone. It is part
        /// of the undo step before it. Returns what was done, in words; null for nothing.
        /// </summary>
        public string FitDoorways(EndMap map, PieceLibrary library)
        {
            if (rooms.Count == 0 || undo.Count == 0) return null;
            string said = null;
            var last = undo[^1];
            int steps = undo.Count;
            foreach (var room in Rooms())
            {
                var next = room;
                foreach (var key in room.ByCorridor)
                    if (room.Pieces.TryGetValue(key, out var o) && map.Ends.Where(e => e.Object == o).All(e => e.Open))
                    {
                        next = next.With(key, room.Family.Of(RoomRole.Wall).First().Type);
                        said = "The doorway without its corridor is a plain wall again.";
                    }
                foreach (var e in map.Ends)
                {
                    if (!e.Open || e.End.IsDoor || room.Pieces.Values.Contains(e.Object)) continue;
                    foreach (var d in DoorsFor(next, library, e.End).Where(d => Vector3.Distance(d.Place, e.Place) <= EndMap.Reach && MathF.Abs(KitBuilding.Wrap(d.Direction - e.Direction + 180)) <= EndMap.Turn))
                    {
                        var opened = next.With(d.Key, d.Type, byCorridor: true);
                        if (opened.Types() == null) continue;
                        next = opened;
                        said = $"The wall it came to is a doorway now ({d.Type}).";
                        break;
                    }
                }
                if (next != room) ChangeRoom(next, last.Description);
            }
            if (undo.Count > steps)
            {
                var parts = undo.Skip(steps - 1).ToList();
                undo.RemoveRange(steps - 1, parts.Count);
                undo.Add(new Step { Description = last.Description, Parts = parts });
            }
            return said;
        }

        /// <summary>
        /// The end, doorway or plain wall of a room that an open end nearly meets: where its own end is, and the piece it belongs to. Null
        /// for none within reach, or when it meets already.
        /// </summary>
        public (MapObject Piece, Vector3 Place, float Direction, PieceEnd End)? NearlyMet(EndMap map, PieceLibrary library, PlacedEnd e, float within = 160)
        {
            if (!e.Open) return null;
            bool Faces(float direction) => MathF.Abs(KitBuilding.Wrap(direction - e.Direction + 180)) <= 20;
            var list = new List<(MapObject Piece, Vector3 Place, float Direction, PieceEnd End)>();
            if (map.AlmostMet(e, within) is { } other) list.Add((other.End.Object, other.End.Place, other.End.Direction, other.End.End));
            foreach (var r in Rooms())
                foreach (var d in DoorsFor(r, library, e.End)) if (r.Pieces[d.Key] != e.Object && Faces(d.Direction) && Vector3.Distance(d.Place, e.Place) <= within) list.Add((r.Pieces[d.Key], d.Place, d.Direction, d.Door));
            return list.Count == 0 ? null : list.MinBy(x => Vector3.Distance(x.Place, e.Place));
        }

        /// <summary>A piece and all that hangs together with it: by joined ends, and as the pieces of one room.</summary>
        public HashSet<MapObject> JoinedTo(EndMap map, MapObject piece)
        {
            var found = new HashSet<MapObject> { piece };
            var todo = new Queue<MapObject>(found);
            var by = map.Ends.Where(e => e.Joined != null).ToLookup(e => e.Object, e => e.Joined.Object);
            var its = Rooms();
            while (todo.Count > 0)
            {
                var o = todo.Dequeue();
                foreach (var n in by[o].Concat(its.Where(r => r.Pieces.Values.Contains(o)).SelectMany(r => r.Pieces.Values))) if (found.Add(n)) todo.Enqueue(n);
            }
            return found;
        }

        /// <summary>
        /// Moves what an open end nearly meets, with all that is joined to it and stands in it, so that it meets. Returns how many
        /// objects moved; throws when the end hangs together with it already.
        /// </summary>
        public int BringTo(EndMap map, PieceLibrary library, PlacedEnd e)
        {
            if (NearlyMet(map, library, e) is not { } other) throw new InvalidOperationException("No end or wall is near enough.");
            var pieces = JoinedTo(map, other.Piece);
            if (pieces.Contains(e.Object)) throw new InvalidOperationException("The two are joined by another way already, so the one cannot move without the other.");
            // where a piece with just that end, at its own middle, would go
            var (to, turn) = PieceEnd.Meet(e.Place, e.Direction, other.End with { Place = Vector3.Zero, Direction = 0 }, e.End);
            float by = KitBuilding.Wrap(turn - other.Direction);
            var all = Objects.All.Where(o => !o.Source.Removed && (pieces.Contains(o.Source) || pieces.Any(p => p.Map != null && StandsIn(library, o.Source, p)))).ToList();
            if (all.Count(o => o.Locked) is > 0 and int fast) throw new InvalidOperationException($"{fast} of its pieces or things are locked, so the room stays. Shift+L unlocks everything.");
            MoveRigid(all, to - other.Place, MathF.Abs(by) < 0.01f ? null : KitBuilding.Upright(by), other.Place);
            return all.Count;
        }

        static bool StandsIn(PieceLibrary library, MapObject o, MapObject piece)
        {
            if (Math.Abs(o.MapX - piece.MapX) > 1024 || Math.Abs(o.MapY - piece.MapY) > 1024 || KitCatalog.UprightYaw(piece.Rotation) is not { } yaw) return false;
            var l = KitCatalog.ToLocal(new Vector3(o.MapX - piece.MapX, o.MapY - piece.MapY, o.Z - piece.Z), yaw);
            return library.PlanOf(library.ModelOf(piece)).Cells.TryGetValue(((int)MathF.Floor(l.X / FloorPlan.Cell), (int)MathF.Floor(l.Y / FloorPlan.Cell)), out var c) && l.Z >= c.Low - 24 && l.Z <= c.High;
        }

        // ---- kept

        sealed class KeptRoom
        {
            public string Family { get; set; }
            public float[] Origin { get; set; }
            public float Turn { get; set; }
            public float Step { get; set; }
            public string[] Squares { get; set; }
            public Dictionary<string, int> Chosen { get; set; }
            public string[] ByCorridor { get; set; }
            public string[] Loose { get; set; }
            public Dictionary<string, string> Pieces { get; set; }
        }

        KeptRoom[] RoomMarks() => Rooms().Select(r => new KeptRoom
        {
            Family = r.Family.Name, Origin = new[] { r.Origin.X, r.Origin.Y, r.Origin.Z }, Turn = r.Turn, Step = r.Step,
            Squares = r.Squares.OrderBy(s => (s.Y, s.X)).Select(s => FormattableString.Invariant($"{s.X},{s.Y}")).ToArray(),
            Chosen = r.Chosen.OrderBy(c => (c.Key.Y, c.Key.X)).ToDictionary(c => c.Key.ToString(), c => c.Value),
            ByCorridor = r.ByCorridor.Select(k => k.ToString()).Order().ToArray(), Loose = r.Loose.Select(k => k.ToString()).Order().ToArray(),
            Pieces = r.Pieces.OrderBy(p => (p.Key.Y, p.Key.X, p.Key.Part)).ToDictionary(p => p.Key.ToString(), p => Mark(p.Value)),
        }).ToArray();

        /// <summary>Takes rooms back whose pieces are all still there; the others are rooms no longer.</summary>
        void TakeRooms(KeptRoom[] kept)
        {
            var here = ByMark();
            var list = ImmutableList.CreateBuilder<Room>();
            RoomsLetGo = 0;
            foreach (var k in kept)
            {
                Room room = null;
                try
                {
                    var pieces = k.Pieces.ToDictionary(p => RoomKey.Read(p.Key), p => here.TryGetValue(p.Value, out var q) && q.Count > 0 ? q.Dequeue() : null);
                    if (RoomFamily.Named(k.Family) is { } family && pieces.Values.All(p => p != null))
                        room = new Room
                        {
                            Family = family, Origin = new Vector3(k.Origin[0], k.Origin[1], k.Origin[2]), Turn = k.Turn, Step = k.Step, Pieces = pieces.ToImmutableDictionary(),
                            Squares = k.Squares.Select(RoomKey.Read).Select(s => (s.X, s.Y)).ToImmutableHashSet(), Chosen = k.Chosen.ToImmutableDictionary(c => RoomKey.Read(c.Key), c => c.Value),
                            ByCorridor = k.ByCorridor.Select(RoomKey.Read).ToImmutableHashSet(), Loose = k.Loose.Select(RoomKey.Read).ToImmutableHashSet(),
                        }.Settled();
                }
                catch (Exception e) when (e is NullReferenceException or ArgumentException or FormatException or IndexOutOfRangeException or OverflowException) { }      // not as this editor writes it
                if (room == null) RoomsLetGo++; else list.Add(room);
            }
            rooms = list.ToImmutable();
        }

        static Dictionary<string, KeptRoom[]> ReadRooms(string path)
        {
            return ReadKept<Dictionary<string, KeptRoom[]>>(path, out _);
        }

        void LoadRooms(string gameRoot)
        {
            roomsPath = Path.Combine(gameRoot, RoomsFile);
            rooms = ImmutableList<Room>.Empty;
            RoomsChanged = false;
            RoomsLetGo = 0;
            roomsUnread = true;
            try
            {
                var all = ReadKept<Dictionary<string, KeptRoom[]>>(roomsPath, out var aside);
                roomsUnread = false;
                if (aside != null) MarksProblem = Damaged(roomsPath, aside);
                if (all.TryGetValue(MapNumber.ToString(CultureInfo.InvariantCulture), out var kept) && kept != null) TakeRooms(kept);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MarksProblem = "The painted rooms could not be read: " + e.Message; }
        }

        string SaveRooms()
        {
            if (roomsPath == null) { RoomsChanged = false; return null; }
            try { string wrote = WriteRooms(); RoomsChanged = false; return wrote; }
            catch { RoomsChanged = true; throw; }
        }

        string WriteRooms()
        {
            var all = ReadRooms(roomsPath);
            if (roomsUnread)
            {
                var made = rooms;
                if (all.TryGetValue(MapNumber.ToString(CultureInfo.InvariantCulture), out var kept) && kept != null) TakeRooms(kept);
                rooms = rooms.RemoveAll(r => r.Pieces.Values.Any(o => made.Any(m => m.Pieces.Values.Contains(o)))).AddRange(made);
                roomsUnread = false;
            }
            string Text() => JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true });
            string before = Text(), key = MapNumber.ToString(CultureInfo.InvariantCulture);
            var now = RoomMarks();
            if (now.Length > 0) all[key] = now; else all.Remove(key);
            string after = Text();
            if (after == before) return null;
            SafeFiles.WriteText(roomsPath, after);
            return roomsPath;
        }

        /// <summary>Copies of whole rooms are rooms of their own.</summary>
        void RoomCopies(IReadOnlyList<MapObject> from, IReadOnlyList<MapObject> copies)
        {
            var to = Enumerable.Range(0, from.Count).ToDictionary(i => from[i], i => copies[i]);
            var were = rooms;
            foreach (var r in Rooms().Where(r => r.Pieces.Values.All(to.ContainsKey)))
            {
                if ((r with { Id = Guid.NewGuid(), Pieces = r.Pieces.ToImmutableDictionary(p => p.Key, p => to[p.Value]) }).Settled() is not { } copy) continue;
                rooms = rooms.Add(copy);
                RoomsChanged = true;
            }
            if (rooms != were && undo.Count > 0) undo[^1].Rooms = (undo[^1].Rooms?.Before ?? were, rooms);      // the copy's own step, so that redo brings them too
        }
    }
}
