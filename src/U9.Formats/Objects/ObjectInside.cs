using System;
using System.Linq;

namespace U9.Formats.Objects
{
    // Putting things into containers and taking them out. What is inside is a chain of records that starts at the
    // container's Contents property; see ObjectTrees.cs.
    public sealed partial class ObjectMap
    {
        /// <summary>
        /// Puts an object (with what it holds itself) into a container of this file, behind what is there. Its record's X and
        /// Y then are its place in the container's window: column and row from 1, 0 for none. Undoable inside an edit.
        /// </summary>
        public MapObject AddInside(MapObject container, ObjectTree item, int column = 0, int row = 0)
        {
            if (Kind != ObjectFileKind.Nonfixed) throw new InvalidOperationException("Only nonfixed objects hold something.");
            if (container?.Map != this || container.Removed) throw new ArgumentException("The container is not in this file.", nameof(container));
            if (item?.Record == null || item.Record.Length != RecordSize) throw new ArgumentException($"A record is {RecordSize} bytes.", nameof(item));
            if (HoldsNothingHere(container.FileOffset - DataStart)) throw new InvalidOperationException("This is one person, and what they carry is kept on map 0, not here.");
            var inside = ItemsIn(container.FileOffset - DataStart).ToList();
            if (inside.Count >= MaxContents) throw new InvalidOperationException("It holds too much already.");
            if (byOffset.TryGetValue(container.FileOffset, out var listed) && listed == container) Touch(container);
            int chunk = container.ChunkX / ChunkUnits + container.ChunkY / ChunkUnits * Width;
            int rec = WriteTree(chunk, item.ForCopy(), 1, container.FileOffset - DataStart, keep: false);
            PutU16(DataStart + rec + 4, column);
            PutU16(DataStart + rec + 6, row);
            PutU16(DataStart + rec + 8, 0);
            if (inside.Count > 0) PutU32(DataStart + inside[^1], (U32(DataStart + inside[^1]) & 1u) | (uint)rec);
            else if (PropertiesOf(container).Find(p => p.Id == PropertyNames.Contents) is { } p) SetOffset(p, rec);
            else AddAnyProperty(container, PropertyNames.Contents, rec & 0xFFFF, (int)((uint)rec >> 16));
            return View(container, rec);
        }

        /// <summary>Takes an object out of the container it is directly in, and out of the file with everything it holds. Undoable inside an edit.</summary>
        public void RemoveInside(MapObject container, MapObject item)
        {
            int at = item.FileOffset - DataStart;
            var inside = ItemsIn(container.FileOffset - DataStart).ToList();
            int i = inside.IndexOf(at);
            if (i < 0) throw new ArgumentException("That is not in this container.", nameof(item));
            if (byOffset.TryGetValue(container.FileOffset, out var listed) && listed == container) Touch(container);
            uint next = U32(DataStart + at) & ~1u;
            var first = PropertiesOf(container).Find(p => p.Id == PropertyNames.Contents && (p.Offset32 & ~1) == at);
            if (first == null) PutU32(DataStart + inside[i - 1], (U32(DataStart + inside[i - 1]) & 1u) | next);
            else if (next != 0) SetOffset(first, (int)next);
            else TakeOffProperty(container, first);
            GiveBackTree(at);
        }

        /// <summary>Gives a contained object its place in the container's window. Undoable inside an edit.</summary>
        public void SetPlaceInside(MapObject item, int column, int row)
        {
            if ((U32(item.FileOffset + 0x14) & ContainedFlag) == 0) throw new ArgumentException("It is not inside anything.", nameof(item));
            PutU16(item.FileOffset + 4, column);
            PutU16(item.FileOffset + 6, row);
        }

        /// <summary>A contained object's place in the container's window as stored: column and row from 1. Objects the game's maps came with hold leftovers here, far outside any window.</summary>
        public (int Column, int Row) PlaceInside(MapObject item) => (U16(item.FileOffset + 4), U16(item.FileOffset + 6));

        MapObject View(MapObject container, int rec) =>
            new MapObject { Owner = this, FileOffset = DataStart + rec, ChunkX = container.ChunkX, ChunkY = container.ChunkY, Subchunk = -1 };

        void SetOffset(ObjectProperty p, int offset)
        {
            PutU16(DataStart + p.SegmentOffset + 4 + 4 * p.Place, offset & 0xFFFF);
            PutU16(DataStart + p.SegmentOffset + 6 + 4 * p.Place, (int)((uint)offset >> 16));
        }
    }
}
