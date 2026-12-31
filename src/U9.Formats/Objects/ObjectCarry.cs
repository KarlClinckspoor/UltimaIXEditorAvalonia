using System;
using System.Linq;

namespace U9.Formats.Objects
{
    public sealed partial class ObjectMap
    {
        /// <summary>
        /// Moves a unique character's object within this file as itself, also to another chunk: its properties stay as
        /// they are, also the offsets of its belongings, which are in map 0's file wherever it stands. (Move would take such
        /// an offset for one into this file.) Returns the object's new data offset.
        /// </summary>
        internal int CarryCharacter(MapObject o, int mapX, int mapY, int z)
        {
            if (Kind != ObjectFileKind.Nonfixed) throw new InvalidOperationException("Characters are in nonfixed files.");
            if (mapX < 0 || mapY < 0 || mapX >= Width * ChunkUnits || mapY >= Height * ChunkUnits) throw new ArgumentOutOfRangeException(nameof(mapX), "Outside the map.");
            if (z < MapObject.MinZ || z > MapObject.MaxZ) throw new ArgumentOutOfRangeException(nameof(z));
            int chunk = mapX / ChunkUnits + mapY / ChunkUnits * Width;
            int x = mapX % ChunkUnits, y = mapY % ChunkUnits, sub = x / SubchunkUnits + y / SubchunkUnits * 4;
            if (chunk == o.Chunk)
            {
                Move(o, mapX, mapY, z);
                return o.FileOffset - DataStart;
            }
            int old = o.FileOffset - DataStart;
            var tree = new ObjectTree
            {
                Record = Data.AsSpan(o.FileOffset, RecordSize).ToArray(),
                Segments = SegmentsOf(old).Select(s => Data.AsSpan(DataStart + s, SegmentSize).ToArray()).ToList(),
            };
            int rec = WriteTree(chunk, tree, 0, 0, keep: true);
            Unlink(o);
            foreach (int s in SegmentsOf(old)) if (OnGrid(s, SegmentSize)) GiveBackSegment(s);
            if (OnGrid(old, RecordSize)) GiveBackRecord(old);
            byOffset.Remove(o.FileOffset);
            Objects.Remove(o);
            o.Removed = true;

            var n = new MapObject { Owner = this, FileOffset = DataStart + rec, ChunkX = chunk % Width * ChunkUnits, ChunkY = chunk / Width * ChunkUnits, Subchunk = sub };
            byOffset[n.FileOffset] = n;
            Objects.Add(n);
            LinkHead(chunk, sub, n);
            PutU16(n.FileOffset + 4, x);
            PutU16(n.FileOffset + 6, y);
            PutU16(n.FileOffset + 8, z);
            return rec;
        }
    }
}
