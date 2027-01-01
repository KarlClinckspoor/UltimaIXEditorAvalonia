using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using U9.Formats.Books;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>One thing with unsaved changes in a recovery copy: its name, the file it would be saved to (null: none yet), and the changes.</summary>
    public sealed record RecoveryPart(string Name, string File, byte[] Data)
    {
        /// <summary>The map a part belongs to ("fixed.9"), or -1.</summary>
        public static int MapOf(string name) =>
            MapEditor.MapParts.Any(p => name.StartsWith(p + ".", StringComparison.Ordinal)) && int.TryParse(name[(name.IndexOf('.') + 1)..], out int n) ? n : -1;
    }

    /// <summary>Numbered entries packed into one part: for each its number and some pieces of bytes, any of which may be missing (null).</summary>
    public static class RecoveryEntries
    {
        public static byte[] Pack(IEnumerable<(int Number, byte[][] Pieces)> entries)
        {
            var o = new MemoryStream();
            using var w = new BinaryWriter(o);
            foreach (var (number, pieces) in entries)
            {
                w.Write(number);
                w.Write(pieces.Length);
                foreach (var p in pieces) { w.Write(p?.Length ?? -1); if (p != null) w.Write(p); }
            }
            w.Flush();
            return o.ToArray();
        }

        public static List<(int Number, byte[][] Pieces)> Unpack(byte[] data)
        {
            var list = new List<(int, byte[][])>();
            using var r = new BinaryReader(new MemoryStream(data));
            try
            {
                while (r.BaseStream.Position < data.Length)
                {
                    int number = r.ReadInt32(), n = r.ReadInt32();
                    if (n is < 0 or > 16) throw new InvalidDataException("The recovery copy is damaged.");
                    var pieces = new byte[n][];
                    for (int i = 0; i < n; i++)
                    {
                        int length = r.ReadInt32();
                        if (length < -1 || length > data.Length - r.BaseStream.Position) throw new InvalidDataException("The recovery copy is damaged.");
                        if (length >= 0) pieces[i] = r.ReadBytes(length);
                    }
                    list.Add((number, pieces));
                }
            }
            catch (EndOfStreamException) { throw new InvalidDataException("The recovery copy is damaged."); }
            return list;
        }
    }

    /// <summary>
    /// The unsaved changes of maps, taken out for a recovery copy and put back. A map's own files are kept whole; of the files all
    /// maps share only the entries that changed, so that a copy stays small and putting it back leaves the other entries alone.
    /// </summary>
    public sealed partial class MapEditor
    {
        internal static readonly string[] MapParts = { "fixed", "nonfixed", "terrain", "groups", "rooms" };
        static readonly string[] SharedParts = { "scripts", "books", "types", "typenames", "characters", "schedules", "textures", "models", "animations", "pieces", "highways" };

        /// <summary>What <see cref="Save"/> would write for this map alone, without what all maps share.</summary>
        public List<RecoveryPart> UnsavedOfMap(string fixedPath, string nonfixedPath)
        {
            var parts = new List<RecoveryPart>();
            if (!HasChanges) return parts;
            if (FixedChanged && Fixed != null) parts.Add(new($"fixed.{MapNumber}", fixedPath, Fixed.ToBytes()));
            if (NonfixedChanged && Nonfixed != null) parts.Add(new($"nonfixed.{MapNumber}", nonfixedPath, Nonfixed.ToBytes()));
            if (TerrainChanged && Terrain != null) parts.Add(new($"terrain.{MapNumber}", TerrainPath, Terrain.ToBytes()));
            // the places of what is in a group say which objects they are, so they go along with the objects
            if ((GroupsChanged || FixedChanged || NonfixedChanged) && (groups.Count > 0 || GroupsChanged))
                parts.Add(new($"groups.{MapNumber}", groupsPath, JsonSerializer.SerializeToUtf8Bytes(GroupMarks())));
            if ((RoomsChanged || FixedChanged) && (rooms.Count > 0 || RoomsChanged)) parts.Add(new($"rooms.{MapNumber}", roomsPath, JsonSerializer.SerializeToUtf8Bytes(RoomMarks())));
            return parts;
        }

        /// <summary>The unsaved changes in the files all maps share, whichever of these maps' editors made them.</summary>
        public static List<RecoveryPart> UnsavedShared(IReadOnlyCollection<MapEditor> editors)
        {
            var parts = new List<RecoveryPart>();
            var any = editors.FirstOrDefault();
            if (any == null) return parts;
            void Entries(string name, string file, IEnumerable<(int, byte[][])> entries)
            {
                var list = entries.ToList();
                if (list.Count > 0) parts.Add(new(name, file, RecoveryEntries.Pack(list)));
            }
            if (any.Scripts != null && editors.Any(e => e.ScriptsChanged))
                Entries("scripts", any.Scripts.Path, any.Scripts.ChangedSlots.Order().Select(s => (s, new[] { any.Scripts.IsUsed(s) ? OpBytes(any.Scripts[s]) : null })));
            if (any.Books != null && editors.Any(e => e.BooksChanged))
                Entries("books", any.Books.Path, any.Books.ChangedNumbers.Order().Select(n => (n, new[] { any.Books.Get(n) is { } b ? BookTexts.Encode(b.Title, b.Text) : null })));
            if (any.Types?.Path != null && editors.Any(e => e.TypesChanged))
            {
                var saved = TypeTable.Load(any.Types.Path);
                Entries("types", any.Types.Path, Enumerable.Range(0, Math.Min(saved.Count, any.Types.Count)).SelectMany(t => Enum.GetValues<TypeField>()
                    .Where(f => saved.Get(t, f) != any.Types.Get(t, f)).Select(f => (t, new[] { new[] { (byte)f }, BitConverter.GetBytes(any.Types.Get(t, f)) }))));
            }
            if (any.TypeNames?.Path != null && editors.Any(e => e.TypeNamesChanged))
            {
                var saved = TypeNames.Load(any.TypeNames.Path);
                byte[] Was(int t) => t < saved.Slots ? saved.Record(t) : null;
                Entries("typenames", any.TypeNames.Path, Enumerable.Range(0, any.TypeNames.Slots).Where(t => !SameBytes(Was(t), any.TypeNames.Record(t))).Select(t => (t, new[] { any.TypeNames.Record(t) })));
            }
            if (any.Characters?.Path != null && editors.Any(e => e.CharactersChanged))
                Entries("characters", any.Characters.Path, any.Characters.ChangedRecords().Select(c => (c.Index, new[] { c.Saved, c.Now })));
            if (any.Schedules?.Path != null && editors.Any(e => e.SchedulesChanged))
            {
                var saved = U9.Formats.Combat.NpcScheduleFile.Load(any.Schedules.Path);
                Entries("schedules", any.Schedules.Path, saved.All.Keys.Union(any.Schedules.All.Keys).Order()
                    .Where(n => !SameBytes(saved.Record(n), any.Schedules.Record(n))).Select(n => (n, new[] { any.Schedules.Record(n) })));
            }
            if (any.TextureFile != null && editors.Any(e => e.TexturesChanged))
                Entries("textures", any.TextureFile.Path, any.TextureFile.Changed.OrderBy(t => t.Key).Select(t => (t.Key, t.Value.Parts)));
            if (any.Pieces != null && editors.Any(e => e.PiecesChanged)) parts.Add(new("pieces", null, JsonSerializer.SerializeToUtf8Bytes(any.Pieces.All)));
            if (any.ModelFile != null && editors.Any(e => e.ModelsChanged))
                Entries("models", any.ModelFile.Path, any.ModelFile.Replaced.OrderBy(m => m.Key).Select(m => (m.Key, new[] { m.Value })));
            if (any.Animations != null && editors.Any(e => e.AnimationsChanged))
                Entries("animations", any.Animations.Path, any.Animations.Changed.OrderBy(a => a.Key).Select(a => (a.Key, new[] { a.Value })));
            if (any.Highways?.Path != null && editors.Any(e => e.HighwaysChanged)) parts.Add(new("highways", any.Highways.Path, any.Highways.ToBytes()));
            return parts;
        }

        static byte[] OpBytes(TriggerOp[] ops) => ops.SelectMany(o => new[] { o.Op, o.A, o.B }).SelectMany(BitConverter.GetBytes).ToArray();

        static TriggerOp[] OpsOf(byte[] b)
        {
            if (b == null) return Array.Empty<TriggerOp>();
            if (b.Length % 6 != 0) throw new InvalidDataException("The recovery copy is damaged.");
            return Enumerable.Range(0, b.Length / 6).Select(i => new TriggerOp(BitConverter.ToUInt16(b, 6 * i), BitConverter.ToUInt16(b, 6 * i + 2), BitConverter.ToUInt16(b, 6 * i + 4))).ToArray();
        }

        /// <summary>
        /// Puts the parts of a recovery copy that are this map's or shared by all maps in place of what is there: unsaved changes
        /// again, as one undo step. Parts of other maps and other kinds are passed over. When one cannot be put back nothing is
        /// changed and the reason is thrown. Returns whether there was anything to change.
        /// </summary>
        public bool PutBack(IReadOnlyCollection<RecoveryPart> parts, string description)
        {
            if (InStroke) EndStroke();
            var all = new Step { Description = description, Parts = new List<Step>() };
            byte[] Mine(string kind) => parts.FirstOrDefault(p => p.Name == $"{kind}.{MapNumber}")?.Data;
            try
            {
                // what the objects lean on first; the objects last, as what listens to them reads the rest
                foreach (var kind in SharedParts) if (parts.FirstOrDefault(p => p.Name == kind)?.Data is { } d) PutBackShared(kind, d, all.Parts);
                if (Mine("terrain") is { } ground && Terrain != null) PutBackTerrain(ground, all.Parts);
                foreach (var (map, data) in new[] { (Fixed, Mine("fixed")), (Nonfixed, Mine("nonfixed")) })
                {
                    if (map == null || data == null || SameBytes(map.Data, data)) continue;
                    map.BeginEdit(description);
                    ObjectEdit e;
                    try { map.Replace(data); }
                    finally { e = map.EndEdit(); }
                    all.Parts.Add(new Step { Map = map, Edit = e });
                    Bump(map, +1);
                    Publish(e);
                }
            }
            catch
            {
                foreach (var p in Enumerable.Reverse(all.Parts)) TakeBack(p);
                throw;
            }
            bool regrouped = false;
            if (Mine("groups") is { } marks && JsonSerializer.Deserialize<string[][]>(marks) is { } saved && !JsonSerializer.SerializeToUtf8Bytes(GroupMarks()).AsSpan().SequenceEqual(marks))
            {
                TakeGroups(saved);
                GroupsChanged = regrouped = true;
            }
            if (Mine("rooms") is { } kept && JsonSerializer.Deserialize<KeptRoom[]>(kept) is { } its && !JsonSerializer.SerializeToUtf8Bytes(RoomMarks()).AsSpan().SequenceEqual(kept))
            {
                var were = rooms;
                TakeRooms(its);
                if (all.Parts.Count > 0) all.Parts[^1].Rooms = (were, rooms);
                RoomsChanged = regrouped = true;
            }
            if (all.Parts.Count == 0) return regrouped;
            undo.Add(all);
            redo.Clear();
            NoteNewPoints();
            if (all.Any(s => s.Highways != null)) HighwaysEdited?.Invoke();
            return true;
        }

        void PutBackTerrain(byte[] data, List<Step> steps)
        {
            var other = TerrainMap.Read(data);
            if (other.Width != Terrain.Width || other.Height != Terrain.Height) throw new InvalidDataException($"The ground in the copy has {other.Width}x{other.Height} points, the map {Terrain.Width}x{Terrain.Height}.");
            if (!Terrain.RoomToEdit()) throw new InvalidOperationException("This terrain file has no room for more changed tiles.");
            var change = new TerrainChange();
            for (int y = 0; y < other.Height; y++)
                for (int x = 0; x < other.Width; x++)
                {
                    uint was = Terrain.GetPoint(x, y).Raw, now = other.GetPoint(x, y).Raw;
                    if (was == now) continue;
                    change.Points[x + y * other.Width] = (was, now);
                    change.Grow(x, y);
                }
            void Do(Step s) { steps.Add(s); terrainVersion++; }
            if (!change.IsEmpty) { Do(new Step { Terrain = change }); ApplyTerrain(change, after: true); }
            if (other.WaterLevel != Terrain.WaterLevel) { Do(new Step { Water = (Terrain.WaterLevel, other.WaterLevel) }); SetWater(other.WaterLevel); }
        }

        void PutBackShared(string kind, byte[] data, List<Step> steps)
        {
            // each step is noted once it is made, so that a fault later on takes back just what was done
            void Done(Step s) => steps.Add(s);
            if (kind == "highways")
            {
                if (Highways == null) return;
                var before = Highways.ToBytes();
                if (SameBytes(before, data)) return;
                Highways.Put(data);
                Done(new Step { Highways = (before, data) });
                return;
            }
            if (kind == "pieces")
            {
                if (Pieces == null || JsonSerializer.Deserialize<OwnPiece[]>(data) is not { } list || JsonSerializer.SerializeToUtf8Bytes(Pieces.All).AsSpan().SequenceEqual(data)) return;
                var was = Pieces.All;
                Pieces.All = System.Collections.Immutable.ImmutableList.Create(list);
                Done(new Step { Pieces = (was, Pieces.All) });
                PiecesEdited?.Invoke();
                return;
            }
            var entries = RecoveryEntries.Unpack(data);
            if (kind == "textures")
            {
                if (TextureFile == null) return;
                var changed = new List<(int, U9.Formats.Bitmaps.TextureRecords, U9.Formats.Bitmaps.TextureRecords)>();
                foreach (var (number, p) in entries)
                {
                    U9.Formats.Bitmaps.TextureRecords before = TextureFile.Records(number), after = U9.Formats.Bitmaps.TextureRecords.Of(p);
                    if (!before.Same(after)) changed.Add((number, before, after));
                }
                if (changed.Count == 0) return;
                foreach (var (number, _, after) in changed) TextureFile.Set(number, after);
                Done(new Step { Textures = changed });
                return;
            }
            if (kind == "animations")
            {
                if (Animations == null) return;
                foreach (var (number, p) in entries)
                {
                    var before = Animations.Read(number);
                    if (before == null || p[0] == null || SameBytes(before, p[0])) continue;
                    PutAnimation(number, p[0]);
                    Done(new Step { Animation = (number, before, p[0]) });
                }
                return;
            }
            if (kind == "scripts" && Scripts != null)
            {
                var changed = new List<(int, TriggerOp[], TriggerOp[])>();
                foreach (var (slot, p) in entries)
                {
                    TriggerOp[] before = Scripts[slot], after = OpsOf(p[0]);
                    if (!before.AsSpan().SequenceEqual(after)) changed.Add((slot, before, after));
                }
                if (changed.Count == 0) return;
                foreach (var (slot, _, after) in changed) Scripts.Set(slot, after);
                scriptVersion++;
                Done(new Step { Scripts = changed });
                RaiseScriptsEdited();
            }
            else if (kind == "types" && Types != null)
            {
                var changed = new List<(int, TypeField, int, int)>();
                foreach (var (type, p) in entries)
                {
                    var f = (TypeField)p[0][0];
                    int before = Types.Get(type, f), after = BitConverter.ToInt32(p[1]);
                    if (before != after) changed.Add((type, f, before, after));
                }
                if (changed.Count == 0) return;
                Done(new Step { Types = changed });
                foreach (var (type, f, _, after) in changed) PutType(type, f, after);
            }
            else if (kind == "books" && Books != null)
                foreach (var (number, p) in entries)
                {
                    var before = Books.Get(number);
                    var after = p[0] == null ? null : BookTexts.Decode(p[0]);
                    if (before == after) continue;
                    PutBook(number, after);
                    Done(new Step { Book = (number, before, after) });
                }
            else if (kind == "typenames" && TypeNames != null)
                foreach (var (type, p) in entries)
                {
                    var before = TypeNames.Record(type);
                    if (SameBytes(before, p[0])) continue;
                    PutTypeName(type, p[0]);
                    Done(new Step { TypeName = (type, before, p[0]) });
                }
            else if (kind == "characters" && Characters != null)
                foreach (var (npc, p) in entries)
                {
                    // only the bytes that were changed: the combat window has changes of its own in these records
                    byte[] before = Characters.RecordBytes(npc), after = (byte[])before.Clone();
                    for (int b = 0; b < after.Length; b++) if (p[0][b] != p[1][b]) after[b] = p[1][b];
                    if (SameBytes(before, after)) continue;
                    PutCharacter(npc, before, after);
                    Done(new Step { Character = (npc, before, after) });
                }
            else if (kind == "schedules" && Schedules != null)
                foreach (var (npc, p) in entries)
                {
                    var before = Schedules.Record(npc);
                    if (SameBytes(before, p[0])) continue;
                    PutSchedules(npc, p[0]);
                    Done(new Step { Schedules = (npc, before, p[0]) });
                }
            else if (kind == "models" && ModelFile != null)
                foreach (var (model, p) in entries)
                {
                    var before = ModelFile.Read(model);
                    if (SameBytes(before, p[0])) continue;
                    PutModel(model, p[0]);
                    Done(new Step { Model = (model, before, p[0]) });
                }
        }

        /// <summary>Notes that highway points whose markers stand on this map, and which no saved file has yet, are on this map.</summary>
        public void NoteNewPoints()
        {
            if (Highways == null || HighwayPlaces == null || Nonfixed == null) return;
            foreach (var o in Nonfixed.Objects)
                if (HighwayPlaces.IsMarker(o) && Highways[o.Link] is { } p && HighwayPlaces.MapOf(p.Id) < 0 && HighwayPlaces.StandsOn(o, p)) HighwayPlaces.SetMap(p.Id, MapNumber);
        }
    }
}
