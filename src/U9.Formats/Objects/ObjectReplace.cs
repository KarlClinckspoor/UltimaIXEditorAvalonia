using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Formats.Objects
{
    public sealed partial class ObjectMap
    {
        /// <summary>
        /// Takes over the whole content of another version of this map's file, as a part of the open edit, so that it can be
        /// undone. A record of the same type at the same place in the file stays the same object.
        /// </summary>
        public void Replace(byte[] content)
        {
            if (journal == null) throw new InvalidOperationException("No edit is open.");
            var other = new ObjectMap(Kind, (byte[])content.Clone());
            if (other.Width != Width || other.Height != Height) throw new InvalidDataException($"The file is for a map of {other.Width}x{other.Height} chunks, this one has {Width}x{Height}.");
            var types = Objects.ToDictionary(o => o, o => o.Type);
            foreach (var o in Objects) Touch(o);
            for (int c = 0; c < chunkPages.Length; c++) TouchPages(c);

            int most = Math.Max(Data.Length, content.Length);
            byte[] old = new byte[most], now = new byte[most];
            Data.CopyTo(old, 0);
            content.CopyTo(now, 0);
            journal.Writes.Add((0, old, now));
            Data = (byte[])content.Clone();

            for (int c = 0; c < chunkPages.Length; c++) { chunkPages[c].Clear(); chunkPages[c].AddRange(other.chunkPages[c]); }
            var had = new Dictionary<int, MapObject>(byOffset);
            byOffset.Clear();
            Objects.Clear();
            foreach (var n in other.Objects)
            {
                if (!had.TryGetValue(n.FileOffset, out var o) || types[o] != n.Type)
                {
                    o = new MapObject { Owner = this, FileOffset = n.FileOffset, ChunkX = n.ChunkX, ChunkY = n.ChunkY, Subchunk = n.Subchunk, Removed = true };
                    Touch(o);
                    o.Removed = false;
                }
                else { had.Remove(n.FileOffset); o.ChunkX = n.ChunkX; o.ChunkY = n.ChunkY; o.Subchunk = n.Subchunk; }
                Objects.Add(o);
                byOffset[o.FileOffset] = o;
            }
            foreach (var o in had.Values) o.Removed = true;
        }
    }
}
