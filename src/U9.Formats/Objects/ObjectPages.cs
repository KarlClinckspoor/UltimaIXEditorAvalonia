using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Formats.Objects
{
    /// <summary>What <see cref="ObjectMap.Repair"/> did to a file older versions of the editor had damaged.</summary>
    public sealed class ObjectRepair
    {
        /// <summary>Chunks whose free lists were rebuilt.</summary>
        public int Chunks;
        /// <summary>Objects stored again: off the page's slots, sharing contents with another, or with contents that named another container.</summary>
        public int Objects;
        public override string ToString() => $"{Objects} object{(Objects == 1 ? "" : "s")} stored again, {Chunks} chunk{(Chunks == 1 ? "" : "s")} put in order";
    }

    /// <summary>
    /// The space in an object file's pages, handed out and given back the way the game does it (docs/exe-research.md),
    /// because the game goes on from the lists it finds in the file. A page is a grid of record slots from +0x60. Unused
    /// ones are in a list from the header's +0x04 (offsets from the data start, linked through the slot's first u32, 0 at
    /// the end); a nonfixed slot can be split in two 16-byte property segments, and unused halves are in a list from
    /// +0x08, linked through their +0x04. Only the lists say what is unused: freed slots keep their old bytes.
    /// </summary>
    public sealed partial class ObjectMap
    {
        const int SegmentSize = 16, ContainedFlag = 0x200, FreedType = 0x1FFF;
        /// <summary>The game takes four pages at a time, and at most as many as fit the 12 MB it sets aside per file.</summary>
        const int GrowBy = 4 * PageSize, MaxDataSize = 0xC00000;

        static int PageOf(int offset) => offset & ~(PageSize - 1);
        int PageAt(int offset) => DataStart + PageOf(offset);

        bool OnGrid(int offset, int size)
        {
            int r = offset & (PageSize - 1);
            return offset > 0 && r >= PageHeader && (r - PageHeader) % size == 0 && r + size <= PageSize && DataStart + (long)offset + size <= Data.Length;
        }

        // ---- segments

        /// <summary>The data offset of the segment a segment chains on to, 0 for none.</summary>
        static int NextSegment(ReadOnlySpan<byte> s)
        {
            // a first byte above 3 is a property id of its own, with the next offset in the other three bytes (saves; no shipped file has one)
            if (s[0] > 3) return (int)(BinaryPrimitives.ReadUInt32LittleEndian(s) >> 8);
            for (int k = 0; k < s[0]; k++)
                if (s[1 + k] == PropertyNames.NextPropertyPointer) return (int)(BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(4 + 4 * k)) & ~1u);
            return 0;
        }

        /// <summary>The data offsets of a record's property segments, first first.</summary>
        List<int> SegmentsOf(int record)
        {
            var list = new List<int>();
            if (Kind != ObjectFileKind.Nonfixed) return list;
            int seg = (int)(U32(DataStart + record + 0x1C) & ~1u);
            while (seg > 0 && DataStart + (long)seg + SegmentSize <= Data.Length && !list.Contains(seg) && list.Count < 64)
            {
                list.Add(seg);
                seg = NextSegment(Data.AsSpan(DataStart + seg, SegmentSize));
            }
            return list;
        }

        /// <summary>
        /// The data offsets of the records a Contents property leads to. A unique NPC's contents are in map 0's file wherever
        /// it stands, so on another map the offset means nothing here: what it leads to is not a contained item.
        /// </summary>
        List<int> ItemsFrom(int first)
        {
            var list = new List<int>();
            var seen = new HashSet<int>();
            for (int at = first & ~1; at > 0 && DataStart + (long)at + RecordSize <= Data.Length && seen.Add(at) && list.Count < MaxContents; at = (int)(U32(DataStart + at) & ~1u))
            {
                if ((U32(DataStart + at + 0x14) & ContainedFlag) == 0) break;
                list.Add(at);
            }
            return list;
        }

        /// <summary>
        /// The types of unique characters, on a map other than 0: what they carry is in map 0's file, so their Contents mean
        /// nothing here, though somebody else's things may lie at that offset. Empty while a file is repaired, and on map 0.
        /// </summary>
        public HashSet<int> CarriesElsewhere { get; set; } = new HashSet<int>();

        bool HoldsNothingHere(int record) => CarriesElsewhere.Count > 0 && CarriesElsewhere.Contains(BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(DataStart + record + 0x0A)));

        /// <summary>The records directly inside a record, over all its Contents properties.</summary>
        IEnumerable<int> ItemsIn(int record)
        {
            if (HoldsNothingHere(record)) yield break;
            foreach (int seg in SegmentsOf(record))
                for (int k = 0; k < Data[DataStart + seg] && Data[DataStart + seg] <= 3; k++)
                    if (Data[DataStart + seg + 1 + k] == PropertyNames.Contents)
                        foreach (int item in ItemsFrom((int)U32(DataStart + seg + 4 + 4 * k))) yield return item;
        }

        // ---- taking and giving back

        /// <summary>A free record slot in a chunk, counted and out of the free list; returns its data offset. Its bytes are old ones.</summary>
        int TakeRecord(int chunk)
        {
            foreach (int page in chunkPages[chunk])
            {
                int at = PopRecord(page);
                if (at == 0 && Kind == ObjectFileKind.Nonfixed && MergeSegments(page)) at = PopRecord(page);
                if (at == 0) continue;
                Count(page + 0x14, +1);
                return at;
            }
            int fresh = AddPage(chunk), first = PopRecord(fresh);
            Count(fresh + 0x14, +1);
            return first;
        }

        /// <summary>A free 16-byte segment in a chunk, counted; returns its data offset.</summary>
        int TakeSegment(int chunk)
        {
            for (bool again = false; ; again = true)
            {
                foreach (int page in chunkPages[chunk])
                {
                    int head = DataStart + page + 8, at = (int)U32(head);
                    if (OnGrid(at, SegmentSize) && PageOf(at) == page) PutU32(head, U32(DataStart + at + 4));
                    else
                    {
                        at = PopRecord(page);
                        if (at == 0) continue;
                        Put(DataStart + at + SegmentSize, new byte[SegmentSize]);
                        PutU32(head, (uint)(at + SegmentSize));      // the upper half is what is left
                    }
                    Count(page + 0x18, +1);
                    return at;
                }
                if (again) throw new InvalidDataException("A new page has no room.");
                AddPage(chunk);
            }
        }

        int PopRecord(int page)
        {
            int head = DataStart + page + 4, at = (int)U32(head);
            // anything else than a slot of this page is a list the editor once broke: such a page counts as full
            if (!OnGrid(at, RecordSize) || PageOf(at) != page) return 0;
            PutU32(head, U32(DataStart + at));
            return at;
        }

        /// <summary>Joins free segments that are the two halves of a slot into free slots; false when there are none.</summary>
        bool MergeSegments(int page)
        {
            var free = new List<int>();
            for (int at = (int)U32(DataStart + page + 8); OnGrid(at, SegmentSize) && PageOf(at) == page && !free.Contains(at); at = (int)U32(DataStart + at + 4)) free.Add(at);
            var all = free.ToHashSet();
            var whole = free.Where(at => (at & 0x10) == 0 && all.Contains(at ^ 0x10)).ToList();
            if (whole.Count == 0) return false;
            var rest = free.Where(at => !all.Contains(at ^ 0x10)).ToList();
            PutU32(DataStart + page + 8, rest.Count > 0 ? (uint)rest[0] : 0);
            for (int i = 0; i < rest.Count; i++) PutU32(DataStart + rest[i] + 4, i + 1 < rest.Count ? (uint)rest[i + 1] : 0);
            foreach (int at in whole)
            {
                Put(DataStart + at, new byte[RecordSize]);
                PutU32(DataStart + at, U32(DataStart + page + 4));
                PutU32(DataStart + page + 4, (uint)at);
            }
            return true;
        }

        void GiveBackRecord(int at)
        {
            int page = PageAt(at);
            PutU16(DataStart + at + 0x0A, FreedType);      // as the game marks them
            PutU32(DataStart + at, U32(page + 4));
            PutU32(page + 4, (uint)at);
            Count(PageOf(at) + 0x14, -1);
        }

        void GiveBackSegment(int at)
        {
            int page = PageAt(at);
            var s = new byte[SegmentSize];
            BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan(4), U32(page + 8));
            Put(DataStart + at, s);
            PutU32(page + 8, (uint)at);
            Count(PageOf(at) + 0x18, -1);
        }

        /// <summary>Gives back a record with its segments and everything inside it.</summary>
        void GiveBackTree(int record, int depth = 0)
        {
            var segments = SegmentsOf(record);
            if (depth < MaxTreeDepth) foreach (int item in ItemsIn(record).Distinct().ToList()) GiveBackTree(item, depth + 1);
            foreach (int s in segments) if (OnGrid(s, SegmentSize)) GiveBackSegment(s);
            if (OnGrid(record, RecordSize)) GiveBackRecord(record);
        }

        void Count(int offset, int delta)
        {
            uint n = U32(DataStart + offset);
            if (delta > 0 || n > 0) PutU32(DataStart + offset, (uint)(n + delta));
        }

        /// <summary>
        /// Puts a page in front of a chunk's chain, as the game does (its first page holds the chunk's 16 lists): the first
        /// page of the file's list of unused ones, which gets four more when it is empty.
        /// </summary>
        int AddPage(int chunk)
        {
            TouchPages(chunk);
            int page = (int)(U32(FreePagesAt) & ~1u);
            if (U32(FreePagesAt) == 0 || !IsPage(page) || InUse(page))
            {
                page = (int)((U32(DataSizeAt) + PageSize - 1) / PageSize * PageSize);
                if (page + GrowBy > MaxDataSize) throw new InvalidOperationException("The file is full: the game holds at most 12 MB of objects a map and kind.");
                // what lies after the size the header gives is nothing the game reads
                if (Data.Length < DataStart + page + GrowBy) Grow(DataStart + page + GrowBy);
                PutU32(DataSizeAt, (uint)(page + GrowBy));
                for (int k = 0; k < 4; k++) InitPage(page + k * PageSize, chunk, k < 3 ? (uint)(page + (k + 1) * PageSize) | 1 : 0);
            }
            PutU32(FreePagesAt, U32(DataStart + page));
            var pages = chunkPages[chunk];
            var heads = pages.Count > 0 ? Data.AsSpan(DataStart + pages[0] + 0x20, 64).ToArray() : new byte[64];
            InitPage(page, chunk, pages.Count > 0 ? (uint)pages[0] | 1 : 0);
            Put(DataStart + page + 0x20, heads);
            PutU32(TableStart + 4 * chunk, (uint)page | 1);
            pages.Insert(0, page);
            return page;
        }

        bool IsPage(int page) => page >= 0 && (page & (PageSize - 1)) == 0 && DataStart + (long)page + PageSize <= Data.Length;

        /// <summary>An empty page: every slot in the free list, lowest first.</summary>
        void InitPage(int page, int chunk, uint next)
        {
            var b = new byte[PageSize];
            void W(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
            W(0, next);
            W(4, (uint)(page + PageHeader));
            W(0x0C, (uint)(chunk % Width * ChunkUnits));
            W(0x10, (uint)(chunk / Width * ChunkUnits));
            for (int at = PageHeader; at + 2 * RecordSize <= PageSize; at += RecordSize) W(at, (uint)(page + at + RecordSize));
            Put(DataStart + page, b);
        }

        bool InUse(int page)
        {
            foreach (var l in chunkPages) if (l.Contains(page)) return true;
            return false;
        }

        // ---- checking and repairing

        /// <summary>The slots and segments an object takes up, or null when something of it is not where the game can handle it.</summary>
        List<(int At, int Size)> SoundParts(int record, int parent, List<int> pages, HashSet<int> taken, int depth = 0)
        {
            var parts = new List<(int, int)>();
            bool Good(int at, int size)
            {
                if (!OnGrid(at, size) || !pages.Contains(PageOf(at))) return false;
                for (int u = at; u < at + size; u += 8) if (taken.Contains(u)) return false;
                parts.Add((at, size));
                return true;
            }
            if (!Good(record, RecordSize) || depth > MaxTreeDepth) return null;
            if (parent >= 0 && U32(DataStart + record + 0x0C) != parent) return null;
            foreach (int s in SegmentsOf(record)) if (!Good(s, SegmentSize)) return null;
            foreach (int item in ItemsIn(record))
            {
                var inner = SoundParts(item, record, pages, taken, depth + 1);
                if (inner == null) return null;
                parts.AddRange(inner);
            }
            return parts;
        }

        sealed class ChunkState
        {
            public int Chunk;
            public readonly HashSet<int> Taken = new HashSet<int>();                     // in steps of 8 bytes
            public readonly List<(int At, int Size)> Parts = new List<(int, int)>();
            public readonly List<(MapObject Object, bool KeepRecord, ObjectTree Tree)> Bad = new List<(MapObject, bool, ObjectTree)>();
            public bool Unsafe;
        }

        ChunkState Examine(int chunk, List<MapObject> objects)
        {
            var c = new ChunkState { Chunk = chunk };
            var pages = chunkPages[chunk];
            void Take((int At, int Size) p)
            {
                c.Parts.Add(p);
                for (int u = p.At; u < p.At + p.Size; u += 8) c.Taken.Add(u);
            }
            var bad = new List<MapObject>();
            foreach (var o in objects)
            {
                var parts = SoundParts(o.FileOffset - DataStart, -1, pages, c.Taken);
                if (parts != null && parts.Distinct().Count() == parts.Count) parts.ForEach(Take); else bad.Add(o);
            }
            foreach (var o in bad)
            {
                int at = o.FileOffset - DataStart;
                bool keep = OnGrid(at, RecordSize) && pages.Contains(PageOf(at)) && !Enumerable.Range(0, RecordSize / 8).Any(i => c.Taken.Contains(at + 8 * i));
                if (keep) Take((at, RecordSize));
                c.Bad.Add((o, keep, TreeOf(o)));
            }
            c.Unsafe = c.Bad.Count > 0;
            foreach (int page in pages)
            {
                if (c.Unsafe) break;
                var seen = new HashSet<int>();
                bool List(int at, int size, int link)
                {
                    for (; at != 0; at = (int)U32(DataStart + at + link))
                    {
                        if (!OnGrid(at, size) || PageOf(at) != page) return false;
                        for (int u = at; u < at + size; u += 8) if (c.Taken.Contains(u) || !seen.Add(u)) return false;
                    }
                    return true;
                }
                int records = c.Parts.Count(p => p.Size == RecordSize && PageOf(p.At) == page), segments = c.Parts.Count(p => p.Size == SegmentSize && PageOf(p.At) == page);
                c.Unsafe = !List((int)U32(DataStart + page + 4), RecordSize, 0) || Kind == ObjectFileKind.Nonfixed && !List((int)U32(DataStart + page + 8), SegmentSize, 4) ||
                           U32(DataStart + page + 0x14) < records || Kind == ObjectFileKind.Nonfixed && U32(DataStart + page + 0x18) < segments;
            }
            return c;
        }

        List<ChunkState> UnsafeChunks()
        {
            var byChunk = Objects.GroupBy(o => o.Chunk).ToDictionary(g => g.Key, g => g.ToList());
            var list = new List<ChunkState>();
            for (int i = 0; i < chunkPages.Length; i++)
            {
                if (chunkPages[i].Count == 0) continue;
                var c = Examine(i, byChunk.TryGetValue(i, out var l) ? l : new List<MapObject>());
                if (c.Unsafe) list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// Whether the game can go on from this file's lists of free space without writing over an object, and every
        /// contained object names its container. All shipped files are; those saved by version 0.0.6 or older may not be.
        /// </summary>
        public bool IsSound => UnsafeChunks().Count == 0;

        /// <summary>
        /// Puts a file right that older versions of the editor damaged; null when there is nothing to do. They took a page's
        /// free list for the end of its data, so new records lie across free slots, where the game's next one would go over
        /// them; copies of containers shared the contents of the first, and moved ones left them in the old chunk. Objects
        /// that are fine stay where they are. Not undoable: for a file just read, before any edit.
        /// </summary>
        public ObjectRepair Repair()
        {
            if (journal != null) throw new InvalidOperationException("An edit is open.");
            var chunks = UnsafeChunks();         // reads every tree it will store again before anything is changed
            if (chunks.Count == 0) return null;
            foreach (var c in chunks)
            {
                var order = Objects.Where(o => o.Chunk == c.Chunk).ToList();
                foreach (int page in chunkPages[c.Chunk]) RebuildLists(page, c);
                foreach (var (o, keep, tree) in c.Bad)
                {
                    int rec = WriteTree(c.Chunk, tree, 0, 0, true, keep ? o.FileOffset - DataStart : 0);
                    byOffset.Remove(o.FileOffset);
                    o.FileOffset = DataStart + rec;
                }
                foreach (var o in order) byOffset[o.FileOffset] = o;
                int heads = DataStart + chunkPages[c.Chunk][0] + 0x20;
                for (int s = 0; s < 16; s++)
                {
                    int slot = heads + 4 * s;
                    foreach (var o in order.Where(o => o.Subchunk == s)) { PutU32(slot, (uint)(o.FileOffset - DataStart)); slot = o.FileOffset; }
                    PutU32(slot, 0);
                }
            }
            return new ObjectRepair { Chunks = chunks.Count, Objects = chunks.Sum(c => c.Bad.Count) };
        }

        /// <summary>A page's two free lists and counts, from what its objects take up.</summary>
        void RebuildLists(int page, ChunkState c)
        {
            var slots = new List<int>();
            var halves = new List<int>();
            for (int at = page + PageHeader; at + RecordSize <= page + PageSize; at += RecordSize)
            {
                bool low = !c.Taken.Contains(at) && !c.Taken.Contains(at + 8), high = !c.Taken.Contains(at + 16) && (RecordSize == 24 || !c.Taken.Contains(at + 24));
                if (low && high) slots.Add(at);
                else if (Kind == ObjectFileKind.Nonfixed && (low || high)) halves.Add(low ? at : at + SegmentSize);
            }
            void Thread(List<int> list, int head, int size, int link)
            {
                PutU32(DataStart + page + head, list.Count > 0 ? (uint)list[0] : 0);
                for (int i = 0; i < list.Count; i++)
                {
                    var b = new byte[size];
                    BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(link), i + 1 < list.Count ? (uint)list[i + 1] : 0);
                    Put(DataStart + list[i], b);
                }
            }
            Thread(slots, 4, RecordSize, 0);
            Thread(halves, 8, SegmentSize, 4);
            PutU32(DataStart + page + 0x14, (uint)c.Parts.Count(p => p.Size == RecordSize && PageOf(p.At) == page));
            PutU32(DataStart + page + 0x18, Kind == ObjectFileKind.Nonfixed ? (uint)c.Parts.Count(p => p.Size == SegmentSize && PageOf(p.At) == page) : 0);
        }
    }
}
