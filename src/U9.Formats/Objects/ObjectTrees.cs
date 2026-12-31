using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace U9.Formats.Objects
{
    /// <summary>
    /// An object with everything that hangs off it, independent of any file: its record, its chain of 16-byte
    /// property segments (first first) and the objects inside it, each again a tree. The file offsets that tie
    /// them together (the record's segment offset, Next Property Pointer, Contents, a contained record's link to
    /// the next) are written afresh by <see cref="ObjectMap.AddTree"/>, so a tree can go into another chunk or file.
    /// </summary>
    public sealed class ObjectTree
    {
        /// <summary>The record (24 or 32 bytes) as it was; position and offsets are replaced when it is added.</summary>
        public byte[] Record;
        /// <summary>Nonfixed: the property segments, first first (empty for none).</summary>
        public List<byte[]> Segments = new List<byte[]>();
        /// <summary>Nonfixed: each Contents property (segment index, place 0-2) and the objects in it, in order.</summary>
        public List<TreeContents> Contents = new List<TreeContents>();

        public int Type => BinaryPrimitives.ReadUInt16LittleEndian(Record.AsSpan(0x0A));
        /// <summary>Every tree inside this one, at any depth.</summary>
        public IEnumerable<ObjectTree> Inside => Contents.SelectMany(c => c.Items).SelectMany(t => new[] { t }.Concat(t.Inside));

        /// <summary>
        /// The tree as a second object can have it: without Handle (a number the running game gives one object), without the
        /// place it calls home (0x46 and 0x47, which would lead the copy back to the original's), and with
        /// no offsets left that lead to what was not read along (a unique NPC's contents are in map 0's file).
        /// </summary>
        internal ObjectTree ForCopy()
        {
            var t = Clone();
            for (int s = 0; s < t.Segments.Count; s++)
            {
                var seg = t.Segments[s];
                for (int k = 0; k < seg[0] && seg[0] <= 3; k++)
                {
                    var c = t.Contents.FirstOrDefault(x => x.Segment == s && x.Place == k);
                    if (seg[1 + k] is not (PropertyNames.Handle or PropertyNames.Home or PropertyNames.Home2) && (seg[1 + k] != PropertyNames.Contents || c != null)) continue;
                    for (int j = k; j < 2; j++) { seg[1 + j] = seg[2 + j]; Array.Copy(seg, 8 + 4 * j, seg, 4 + 4 * j, 4); }
                    seg[3] = 0;
                    Array.Clear(seg, 12, 4);
                    seg[0]--;
                    foreach (var x in t.Contents) if (x.Segment == s && x.Place > k) x.Place--;
                    k--;
                }
            }
            foreach (var c in t.Contents) c.Items = c.Items.Select(i => i.ForCopy()).ToList();
            return t;
        }

        public ObjectTree Clone() => new ObjectTree
        {
            Record = (byte[])Record.Clone(),
            Segments = Segments.Select(s => (byte[])s.Clone()).ToList(),
            Contents = Contents.Select(c => new TreeContents { Segment = c.Segment, Place = c.Place, Items = c.Items.Select(i => i.Clone()).ToList() }).ToList(),
        };

        /// <summary>The properties stored in the segments (pointers left out): id, A, B, segment index and place.</summary>
        public IEnumerable<(int Id, int A, int B, int Segment, int Place)> Properties()
        {
            for (int s = 0; s < Segments.Count; s++)
            {
                var seg = Segments[s];
                int n = Math.Min(3, (int)seg[0]);
                for (int k = 0; k < n; k++)
                {
                    int id = seg[1 + k];
                    if (id == PropertyNames.NextPropertyPointer) continue;
                    yield return (id, BinaryPrimitives.ReadUInt16LittleEndian(seg.AsSpan(4 + 4 * k)), BinaryPrimitives.ReadUInt16LittleEndian(seg.AsSpan(6 + 4 * k)), s, k);
                }
            }
        }

        /// <summary>Sets a property's parameter (0: A, 1: B) in its segment.</summary>
        public void SetParam(int segment, int place, int which, int value) =>
            BinaryPrimitives.WriteUInt16LittleEndian(Segments[segment].AsSpan(4 + 4 * place + 2 * which), (ushort)value);

        /// <summary>Nonfixed: the link number (+0x1A).</summary>
        public int Link
        {
            get => Record.Length >= 0x1C ? BinaryPrimitives.ReadUInt16LittleEndian(Record.AsSpan(0x1A)) : -1;
            set => BinaryPrimitives.WriteUInt16LittleEndian(Record.AsSpan(0x1A), (ushort)value);
        }
    }

    public sealed class TreeContents
    {
        public int Segment, Place;
        public List<ObjectTree> Items = new List<ObjectTree>();
    }

    public sealed partial class ObjectMap
    {
        const int MaxTreeDepth = 8, MaxContents = 1000;
        /// <summary>The rotation "none" as the game writes it.</summary>
        static readonly byte[] NoRotation = { 0, 0, 0, 0, 0, 0, 0, 0x80 };

        /// <summary>An object with its property chain and contents, as a tree no longer tied to this file.</summary>
        public ObjectTree TreeOf(MapObject o) => TreeAt(o.FileOffset, 0);

        ObjectTree TreeAt(int rec, int depth)
        {
            var t = new ObjectTree { Record = Data.AsSpan(rec, RecordSize).ToArray() };
            if (Kind != ObjectFileKind.Nonfixed) return t;
            foreach (int seg in SegmentsOf(rec - DataStart))
            {
                var s = Data.AsSpan(DataStart + seg, SegmentSize).ToArray();
                t.Segments.Add(s);
                for (int k = 0; k < s[0] && s[0] <= 3 && depth < MaxTreeDepth; k++)
                {
                    if (s[1 + k] != PropertyNames.Contents) continue;
                    var items = ItemsFrom((int)BinaryPrimitives.ReadUInt32LittleEndian(s.AsSpan(4 + 4 * k)));
                    if (items.Count > 0 && !HoldsNothingHere(rec - DataStart))
                        t.Contents.Add(new TreeContents { Segment = t.Segments.Count - 1, Place = k, Items = items.Select(i => TreeAt(DataStart + i, depth + 1)).ToList() });
                }
            }
            return t;
        }

        /// <summary>
        /// Adds an object tree at a position across the map (object units): the record goes into its chunk's list,
        /// its segments and the records inside it into the same chunk's pages, with their offsets written afresh.
        /// What is inside names its container (+0x0C), as the game needs to take it out.
        /// Undoable inside an edit, like <see cref="Add"/>.
        /// </summary>
        public MapObject AddTree(ObjectTree tree, int mapX, int mapY, int z)
        {
            if (tree?.Record == null || tree.Record.Length != RecordSize) throw new ArgumentException($"A record is {RecordSize} bytes.", nameof(tree));
            if (Kind != ObjectFileKind.Nonfixed && (tree.Segments.Count > 0 || tree.Contents.Count > 0)) throw new ArgumentException("Only nonfixed objects carry properties and contents.", nameof(tree));
            if (mapX < 0 || mapY < 0 || mapX >= Width * ChunkUnits || mapY >= Height * ChunkUnits) throw new ArgumentOutOfRangeException(nameof(mapX), "Outside the map.");
            if (z < MapObject.MinZ || z > MapObject.MaxZ) throw new ArgumentOutOfRangeException(nameof(z));
            int chunk = mapX / ChunkUnits + mapY / ChunkUnits * Width;
            int x = mapX % ChunkUnits, y = mapY % ChunkUnits;
            int rec = DataStart + WriteTree(chunk, tree.ForCopy(), 0, 0, keep: false);
            var n = new MapObject
            {
                Owner = this, FileOffset = rec, ChunkX = chunk % Width * ChunkUnits, ChunkY = chunk / Width * ChunkUnits,
                Subchunk = x / SubchunkUnits + y / SubchunkUnits * 4, Removed = true,
            };
            Touch(n);
            n.Removed = false;
            byOffset[rec] = n;
            Objects.Add(n);
            LinkHead(chunk, n.Subchunk, n);
            PutU16(rec + 4, x);
            PutU16(rec + 6, y);
            PutU16(rec + 8, z);
            return n;
        }

        /// <summary>
        /// Writes a tree's record, segments and contents into a chunk's pages, unlinked; returns the record's data offset.
        /// </summary>
        /// <param name="parent">Data offset of the container, for a tree inside one (depth above 0).</param>
        /// <param name="keep">The object itself in a new place, not another one: what its offsets into map 0's file say stays.</param>
        /// <param name="record">Data offset of the slot it already has, 0 to take one.</param>
        int WriteTree(int chunk, ObjectTree t, int depth, int parent, bool keep, int record = 0)
        {
            if (depth > MaxTreeDepth) throw new ArgumentException("Contents nest too deep.");
            int rec = record != 0 ? record : TakeRecord(chunk);
            var raw = (byte[])t.Record.Clone();
            // the list link (or, inside a container, the link to the next item) is set by the caller; keep its flag bit
            BinaryPrimitives.WriteUInt32LittleEndian(raw, BinaryPrimitives.ReadUInt32LittleEndian(raw) & 1u & (depth > 0 ? 1u : 0u));
            if (Kind == ObjectFileKind.Nonfixed)
            {
                uint flags = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x14));
                if (depth > 0)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x0C), (uint)parent);
                    // the sign bit says the offsets are in map 0's file
                    BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x10), keep ? BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x10)) & 0x80000000u : 0);
                    BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x14), flags | ContainedFlag);
                }
                else if ((flags & ContainedFlag) != 0)
                {
                    NoRotation.CopyTo(raw, 0x0C);
                    BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x14), flags & ~(uint)ContainedFlag);
                }
            }
            Put(DataStart + rec, raw);
            if (Kind != ObjectFileKind.Nonfixed) return rec;
            uint flag = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x1C)) & 1u;
            if (t.Segments.Count == 0) { PutU32(DataStart + rec + 0x1C, flag); return rec; }
            var segs = t.Segments.Select(s => (byte[])s.Clone()).ToList();
            var at = segs.Select(_ => TakeSegment(chunk)).ToList();
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                int next = i + 1 < segs.Count ? at[i + 1] : 0;
                if (s[0] > 3) BinaryPrimitives.WriteUInt32LittleEndian(s, s[0] | (uint)next << 8);
                else
                    for (int k = 0; k < s[0]; k++)
                        if (s[1 + k] == PropertyNames.NextPropertyPointer) Offset32(s, k, next);
            }
            foreach (var c in t.Contents)
            {
                if (c.Segment < 0 || c.Segment >= segs.Count || (uint)c.Place > 2) throw new ArgumentException("The contents name a property that is not there.");
                int first = 0, prev = 0;
                foreach (var item in c.Items)
                {
                    int r = WriteTree(chunk, item, depth + 1, rec, keep);
                    if (prev == 0) first = r;
                    else PutU32(DataStart + prev, (U32(DataStart + prev) & 1u) | (uint)r);
                    prev = r;
                }
                Offset32(segs[c.Segment], c.Place, first);
            }
            for (int i = 0; i < segs.Count; i++) Put(DataStart + at[i], segs[i]);
            PutU32(DataStart + rec + 0x1C, (uint)at[0] | flag);
            return rec;
        }

        static void Offset32(byte[] seg, int place, int offset)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(seg.AsSpan(4 + 4 * place), (ushort)(offset & 0xFFFF));
            BinaryPrimitives.WriteUInt16LittleEndian(seg.AsSpan(6 + 4 * place), (ushort)((uint)offset >> 16));
        }
    }
}
