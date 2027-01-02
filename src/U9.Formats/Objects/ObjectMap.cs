using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace U9.Formats.Objects
{
    public enum ObjectFileKind
    {
        /// <summary>static/fixed.N: scenery that never moves. 24-byte records.</summary>
        Fixed,
        /// <summary>runtime/nonfixed.N: items, NPCs, triggers. 32-byte records.</summary>
        Nonfixed,
    }

    /// <summary>
    /// The objects of one map: static/fixed.N or runtime/nonfixed.N. Both share one layout:
    /// <list type="bullet">
    /// <item>Header. Fixed: 0x1C bytes (0x08 data size, 0x0C the memory set aside, 0x00C00000, 0x10 width, 0x14 height in chunks, 0x18 kind 0).
    /// Nonfixed: 0x20 bytes (0x00 list of objects off the map, 0x0C data size, 0x10 0x00C00000, 0x14 width, 0x18 height, 0x1C kind 1).</item>
    /// <item>Chunk table: width x height u32, x + y * width: the chunk's first page | 1 (offset from the data
    /// start), 0 for an empty chunk. A chunk is 4096 object units (32 points) square.</item>
    /// <item>u32 free page list: the first unused page | 1, 0 for none; an unused page's +0x00 holds the next.
    /// Then the data (data start = table end + 4; file length = data start + data size).</item>
    /// <item>Data: 4 KB pages. A chunk is a chain of pages. Page header: +0x00 next page of the chunk | 1 (0 at the
    /// end), +0x04 list of unused record slots, +0x08 list of unused property segments (nonfixed), +0x0C chunk base x,
    /// +0x10 chunk base y (object units), +0x14 records in this page, +0x18 property segments in this page
    /// (nonfixed), +0x20 16 u32 list heads, one per 4 x 4-tile subchunk (x / 1024 + 4 * (y / 1024) inside the
    /// chunk). Only the chunk's first page's heads are used (later pages hold leftovers there); a list runs
    /// through records in any of the chunk's pages, linked through the record's first u32 (offsets from the data
    /// start, 0 at the end). How the two lists of unused space work is in ObjectPages.cs.</item>
    /// <item>Record: +0x00 next, +0x04 x, +0x06 y, +0x08 z (i16; x and y u16 from the chunk base, 128 per point; z is
    /// 4 x the terrain height), +0x0A type, +0x0C int16 quaternion (x, y, z, w). Fixed (24 bytes, from
    /// +0x60): +0x14 u32 flags. Nonfixed (32 bytes): +0x14 u32 flags, +0x18 u16 model, +0x1A
    /// u16 link, +0x1C u32 property segment offset (16 bytes, usually in the record's page). A record inside a container
    /// is in no list: flag 0x200, and +0x0C holds the container's data offset instead of a rotation.</item>
    /// </list>
    /// Checked on every shipped file: every record in a first page's lists is filed under the subchunk its
    /// position gives. A page's +0x14 counts the records in it, the ones inside containers (in no list) included, and
    /// +0x18 every property segment, chained ones and those of contained records included.
    /// The file is kept as bytes and edited in place, so it writes back unchanged unless edited.
    /// </summary>
    public sealed partial class ObjectMap
    {
        public const int PageSize = 4096, PageHeader = 0x60, ChunkUnits = 4096, SubchunkUnits = 1024;

        public ObjectFileKind Kind { get; }
        public byte[] Data { get; private set; }
        public int Width { get; }
        public int Height { get; }
        public int DataStart { get; }
        public int RecordSize => Kind == ObjectFileKind.Fixed ? 24 : 32;
        /// <summary>The map's objects (removed ones are taken out).</summary>
        public List<MapObject> Objects { get; } = new List<MapObject>();
        /// <summary>List links that pointed outside the file or at something other than a record (skipped).</summary>
        public int BadLinks { get; private set; }

        int TableStart => Kind == ObjectFileKind.Fixed ? 0x1C : 0x20;
        int DataSizeAt => Kind == ObjectFileKind.Fixed ? 0x08 : 0x0C;
        int FreePagesAt => DataStart - 4;

        /// <summary>Per chunk, its pages (offsets from the data start), first page first.</summary>
        readonly List<int>[] chunkPages;
        readonly Dictionary<int, MapObject> byOffset = new Dictionary<int, MapObject>();

        ObjectMap(ObjectFileKind kind, byte[] data)
        {
            Kind = kind;
            Data = data;
            int sizeAt = kind == ObjectFileKind.Fixed ? 0x10 : 0x14;
            if (data.Length < TableStart) throw new InvalidDataException("File is shorter than an object file header.");
            Width = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(sizeAt));
            Height = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(sizeAt + 4));
            if (Width < 0 || Height < 0 || Width > 256 || Height > 256) throw new InvalidDataException($"Object file size {Width}x{Height} chunks is not plausible.");
            DataStart = TableStart + 4 * Width * Height + 4;
            if (DataStart > data.Length) throw new InvalidDataException("Chunk table runs past the end of the file.");

            chunkPages = new List<int>[Width * Height];
            var allPages = new HashSet<int>();
            var seen = new HashSet<int>();
            for (int c = 0; c < Width * Height; c++)
            {
                var pages = chunkPages[c] = new List<int>();
                uint entry = U32(TableStart + 4 * c);
                if (entry == 0) continue;
                int page = (int)(entry & ~1u);
                // a few pages hold something other than a page offset in +0x00: follow only page-aligned values
                while ((page & (PageSize - 1)) == 0 && page >= 0 && allPages.Add(page))
                {
                    // no shipped file has such a page; written again, what was on it would be gone for good
                    if (DataStart + (long)page + PageSize > data.Length) throw new InvalidDataException($"The file is cut short: it ends at {data.Length:N0} bytes, and objects of chunk {c % Width},{c / Width} are further on.");
                    pages.Add(page);
                    uint next = U32(DataStart + page);
                    if (next == 0) break;
                    page = (int)(next & ~1u);
                }
                if (pages.Count == 0) continue;
                int cx = c % Width * ChunkUnits, cy = c / Width * ChunkUnits;
                for (int s = 0; s < 16; s++)
                {
                    int p = (int)U32(DataStart + pages[0] + 0x20 + 4 * s);
                    for (int guard = 0; p != 0 && guard < 100000 && seen.Add(p); guard++)
                    {
                        long at = DataStart + (long)(p & ~1);
                        if (p < 0 || at + RecordSize > data.Length) { BadLinks++; break; }
                        // a few lists run into property data (4 of Britannia's 15,467 nonfixed links): stop there
                        if (U16((int)at + 4) > 4095 || U16((int)at + 6) > 4095) { BadLinks++; break; }
                        var o = new MapObject { Owner = this, FileOffset = (int)at, ChunkX = cx, ChunkY = cy, Subchunk = s };
                        Objects.Add(o);
                        byOffset[o.FileOffset] = o;
                        p = (int)U32((int)at);
                    }
                }
            }
        }

        public static ObjectMap Load(string path, ObjectFileKind kind) => new ObjectMap(kind, File.ReadAllBytes(path));
        public static ObjectMap Read(byte[] data, ObjectFileKind kind) => new ObjectMap(kind, data);

        public byte[] ToBytes() => (byte[])Data.Clone();
        public void Save(string path) => File.WriteAllBytes(path, Data);

        /// <summary>The pages of a chunk (offsets from the data start), first page first.</summary>
        public IReadOnlyList<int> PagesOf(int chunkX, int chunkY) => chunkPages[chunkX + chunkY * Width];

        // ---- reading and journalled writing

        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(at));
        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(at));

        ObjectEdit journal;

        void Put(int at, ReadOnlySpan<byte> bytes)
        {
            if (journal != null) journal.Writes.Add((at, Data.AsSpan(at, bytes.Length).ToArray(), bytes.ToArray()));
            bytes.CopyTo(Data.AsSpan(at));
        }

        void PutU32(int at, uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(b, v);
            Put(at, b);
        }

        void PutU16(int at, int v)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v);
            Put(at, b);
        }

        void Grow(int length)
        {
            var d = Data;
            Array.Resize(ref d, length);
            Data = d;
        }

        void Touch(MapObject o)
        {
            if (journal != null && !journal.Before.ContainsKey(o)) journal.Before[o] = ObjectEdit.State.Of(o);
        }

        void TouchPages(int chunk)
        {
            if (journal != null && !journal.PagesBefore.ContainsKey(chunk)) journal.PagesBefore[chunk] = chunkPages[chunk].ToArray();
        }

        // ---- edits

        /// <summary>Starts collecting changes into one undoable edit.</summary>
        public void BeginEdit(string description)
        {
            if (journal != null) throw new InvalidOperationException("An edit is already open.");
            journal = new ObjectEdit { Description = description, OldLength = Data.Length };
        }

        /// <summary>Ends the edit begun with <see cref="BeginEdit"/>; null if nothing changed.</summary>
        public ObjectEdit EndEdit()
        {
            var e = journal ?? throw new InvalidOperationException("No edit is open.");
            journal = null;
            e.NewLength = Data.Length;
            foreach (var o in e.Before.Keys) e.After[o] = ObjectEdit.State.Of(o);
            foreach (int c in e.PagesBefore.Keys) e.PagesAfter[c] = chunkPages[c].ToArray();
            return e.Writes.Count == 0 && e.OldLength == e.NewLength && e.Before.Count == 0 ? null : e;
        }

        public void Undo(ObjectEdit e)
        {
            if (journal != null) throw new InvalidOperationException("An edit is open.");
            if (Data.Length < e.OldLength) Grow(e.OldLength);       // only a whole file put in place of another gets shorter
            for (int i = e.Writes.Count - 1; i >= 0; i--) e.Writes[i].Old.CopyTo(Data.AsSpan(e.Writes[i].At));
            if (Data.Length != e.OldLength) Grow(e.OldLength);
            Restore(e.Before, e.PagesBefore);
        }

        public void Redo(ObjectEdit e)
        {
            if (journal != null) throw new InvalidOperationException("An edit is open.");
            if (Data.Length < e.NewLength) Grow(e.NewLength);
            foreach (var w in e.Writes) w.New.CopyTo(Data.AsSpan(w.At));
            if (Data.Length != e.NewLength) Grow(e.NewLength);
            Restore(e.After, e.PagesAfter);
        }

        void Restore(Dictionary<MapObject, ObjectEdit.State> states, Dictionary<int, int[]> pages)
        {
            foreach (var kv in pages) { chunkPages[kv.Key].Clear(); chunkPages[kv.Key].AddRange(kv.Value); }
            foreach (var kv in states)
            {
                var o = kv.Key;
                if (byOffset.TryGetValue(o.FileOffset, out var at) && at == o) byOffset.Remove(o.FileOffset);
            }
            foreach (var kv in states)
            {
                var o = kv.Key;
                bool was = !o.Removed;
                kv.Value.ApplyTo(o);
                if (!o.Removed) byOffset[o.FileOffset] = o;
                if (was && o.Removed) Objects.Remove(o);
                else if (!was && !o.Removed) Objects.Add(o);
            }
        }

        internal void Move(MapObject o, int mapX, int mapY, int z)
        {
            if (o.Removed) throw new InvalidOperationException("The object was removed.");
            if (mapX < 0 || mapY < 0 || mapX >= Width * ChunkUnits || mapY >= Height * ChunkUnits) throw new ArgumentOutOfRangeException(nameof(mapX), "Outside the map.");
            if (z < MapObject.MinZ || z > MapObject.MaxZ) throw new ArgumentOutOfRangeException(nameof(z));
            int chunk = mapX / ChunkUnits + mapY / ChunkUnits * Width;
            int x = mapX % ChunkUnits, y = mapY % ChunkUnits, sub = x / SubchunkUnits + y / SubchunkUnits * 4;
            Touch(o);
            if (chunk != o.Chunk)
            {
                CheckMovable(o);
                // as the game does it: the record, its segments and everything inside go into the new chunk's pages
                int rec = DataStart + WriteTree(chunk, TreeOf(o), 0, 0, keep: true);
                Unlink(o);
                GiveBackTree(o.FileOffset - DataStart);
                byOffset.Remove(o.FileOffset);
                o.FileOffset = rec;
                o.ChunkX = chunk % Width * ChunkUnits;
                o.ChunkY = chunk / Width * ChunkUnits;
                byOffset[rec] = o;
                LinkHead(chunk, sub, o);
            }
            else if (sub != o.Subchunk)
            {
                Unlink(o);
                LinkHead(chunk, sub, o);
            }
            o.Subchunk = sub;
            PutU16(o.FileOffset + 4, x);
            PutU16(o.FileOffset + 6, y);
            PutU16(o.FileOffset + 8, z);
        }

        internal void Rotate(MapObject o, Quaternion q)
        {
            if (o.Removed) throw new InvalidOperationException("The object was removed.");
            q = q.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(q);
            if (q.W < 0) q = -q;
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteInt16LittleEndian(b, Q(q.X));
            BinaryPrimitives.WriteInt16LittleEndian(b.Slice(2), Q(q.Y));
            BinaryPrimitives.WriteInt16LittleEndian(b.Slice(4), Q(q.Z));
            BinaryPrimitives.WriteInt16LittleEndian(b.Slice(6), Q(q.W));
            Put(o.FileOffset + 0x0C, b);
        }

        /// <summary>
        /// Makes an object another type, in its place: its turn, link, properties and what is inside stay. The flags (21 bits) and, for
        /// nonfixed objects, the model go with the type.
        /// </summary>
        public void SetType(MapObject o, int type, uint flags, int model)
        {
            if (o.Removed) throw new InvalidOperationException("The object was removed.");
            if (type is < 0 or > 0xFFFF) throw new ArgumentOutOfRangeException(nameof(type));
            Touch(o);
            PutU16(o.FileOffset + 0x0A, type);
            uint was = BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(o.FileOffset + 0x14));
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(b, was & ~0x1FFFFFu | flags & 0x1FFFFF);
            Put(o.FileOffset + 0x14, b);
            if (Kind == ObjectFileKind.Nonfixed) PutU16(o.FileOffset + 0x18, model);
        }

        /// <summary>Sets a nonfixed object's link number (+0x1A), which triggers use to find it.</summary>
        public void SetLink(MapObject o, int link)
        {
            if (Kind != ObjectFileKind.Nonfixed) throw new InvalidOperationException("Only nonfixed objects have a link.");
            Touch(o);
            PutU16(o.FileOffset + 0x1A, link & 0xFFFF);
        }

        /// <summary>Sets one of the six u16 parameters of a nonfixed object's property segment (for a trigger property, its slot).</summary>
        public void SetPropertyParam(MapObject o, int index, int value)
        {
            int p = o.PropertyOffset;
            if (p == 0 || DataStart + p + 16 > Data.Length) throw new InvalidOperationException("The object has no property segment.");
            if ((uint)index > 5) throw new ArgumentOutOfRangeException(nameof(index));
            Touch(o);
            PutU16(DataStart + p + 4 + 2 * index, value & 0xFFFF);
        }

        static short Q(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), -32767, 32767);

        /// <summary>Deletes an object and everything inside it: unlinks it and gives back the space (undoable inside an edit).</summary>
        public void Remove(MapObject o)
        {
            if (o.Owner != this || o.Removed) return;
            if (IsPinned(o)) throw new InvalidOperationException("NPC.FLX points at this record, so it cannot be deleted.");
            Touch(o);
            Unlink(o);
            GiveBackTree(o.FileOffset - DataStart);
            byOffset.Remove(o.FileOffset);
            o.Removed = true;
            Objects.Remove(o);
        }

        /// <summary>A copy of an object, its properties and everything inside it, at a position across the map in object units.</summary>
        public MapObject Duplicate(MapObject o, int mapX, int mapY, int z)
        {
            if (o.Removed) throw new InvalidOperationException("The object was removed.");
            return AddTree(TreeOf(o), mapX, mapY, z);
        }

        /// <summary>
        /// A new object from a record (RecordSize bytes: type, rotation, flags, model, link as wanted; the list link,
        /// position and property offset are filled in) and, for nonfixed files, an optional 16-byte property
        /// segment. Either may come from another file. Position across the map and height in object units.
        /// </summary>
        public MapObject Add(byte[] record, byte[] segment, int mapX, int mapY, int z)
        {
            if (segment != null && (Kind != ObjectFileKind.Nonfixed || segment.Length != 16)) throw new ArgumentException("A property segment is 16 bytes, nonfixed only.", nameof(segment));
            if (segment != null && NextSegment(segment) != 0) throw new ArgumentException("A property segment that chains on cannot be copied.", nameof(segment));
            var t = new ObjectTree { Record = record };
            if (segment != null) t.Segments.Add(segment);
            return AddTree(t, mapX, mapY, z);
        }

        /// <summary>
        /// Data offsets of records something outside this file points at: NPC.FLX holds the offset of each unique NPC's
        /// record in map 0's file. Those can move and change inside their chunk, but not leave it or be deleted.
        /// </summary>
        public HashSet<int> Pinned { get; set; } = new HashSet<int>();

        bool IsPinned(MapObject o) => Pinned.Count > 0 && Pinned.Contains(o.FileOffset - DataStart);

        /// <summary>Whether an object can go to another chunk, which moves its record: not when NPC.FLX points at it.</summary>
        public bool CanLeaveChunk(MapObject o) => !IsPinned(o);

        void CheckMovable(MapObject o)
        {
            if (IsPinned(o)) throw new InvalidOperationException("NPC.FLX points at this record; it can only move inside its chunk.");
        }

        /// <summary>The file offset of the u32 that points at the object (a list head or the previous record), or -1.</summary>
        int LinkSlot(MapObject o)
        {
            var pages = chunkPages[o.Chunk];
            if (pages.Count == 0) return -1;
            int slot = DataStart + pages[0] + 0x20 + 4 * o.Subchunk, target = o.FileOffset - DataStart;
            for (int guard = 0; guard < 100000; guard++)
            {
                uint v = U32(slot);
                if (v == 0) return -1;
                if ((int)(v & ~1u) == target) return slot;
                long next = DataStart + (long)(v & ~1u);
                if (next + 4 > Data.Length) return -1;
                slot = (int)next;
            }
            return -1;
        }

        void Unlink(MapObject o)
        {
            int slot = LinkSlot(o);
            if (slot < 0) throw new InvalidDataException($"Object at 0x{o.FileOffset:X} is not in its subchunk's list.");
            PutU32(slot, U32(o.FileOffset));
            PutU32(o.FileOffset, 0);
        }

        void LinkHead(int chunk, int sub, MapObject o)
        {
            int head = DataStart + chunkPages[chunk][0] + 0x20 + 4 * sub;
            PutU32(o.FileOffset, U32(head));
            PutU32(head, (uint)(o.FileOffset - DataStart));
        }
    }

    /// <summary>One undoable change to an <see cref="ObjectMap"/>: the bytes written, and the objects' and chunks' state before and after.</summary>
    public sealed class ObjectEdit
    {
        public string Description { get; internal set; }
        internal readonly List<(int At, byte[] Old, byte[] New)> Writes = new List<(int, byte[], byte[])>();
        internal int OldLength, NewLength;
        internal readonly Dictionary<MapObject, State> Before = new Dictionary<MapObject, State>(), After = new Dictionary<MapObject, State>();
        internal readonly Dictionary<int, int[]> PagesBefore = new Dictionary<int, int[]>(), PagesAfter = new Dictionary<int, int[]>();
        /// <summary>The objects the edit touched (including ones it moved to make room).</summary>
        public IEnumerable<MapObject> Objects => Before.Keys;

        internal readonly struct State
        {
            readonly int offset, chunkX, chunkY, sub;
            readonly bool removed;
            State(MapObject o) { offset = o.FileOffset; chunkX = o.ChunkX; chunkY = o.ChunkY; sub = o.Subchunk; removed = o.Removed; }
            public static State Of(MapObject o) => new State(o);
            public void ApplyTo(MapObject o) { o.FileOffset = offset; o.ChunkX = chunkX; o.ChunkY = chunkY; o.Subchunk = sub; o.Removed = removed; }
        }
    }
}
