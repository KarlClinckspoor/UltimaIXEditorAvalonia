using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using U9.Formats.Combat;
using U9.Formats.Objects;

namespace U9.Mods
{
    /// <summary>
    /// The smallest parts of a file that mean something on their own (docs/mod-format.md, rule 6): two mods may change
    /// different ones, but not the same one differently, or the result would be a value neither asked for. A field of
    /// TYPES.DAT, a chunk of an object file (the lists in its pages run through the whole chunk), a terrain point.
    /// </summary>
    sealed class MergeUnits
    {
        readonly Func<int, long> unitOf;
        readonly Func<long, int, string> describe;

        MergeUnits(Func<int, long> unitOf, Func<long, int, string> describe) { this.unitOf = unitOf; this.describe = describe; }

        /// <summary>The unit a byte belongs to.</summary>
        public long Of(int offset) => unitOf(offset);
        /// <summary>A unit in words, given a changed byte of it.</summary>
        public string Describe(long unit, int offset) => describe(unit, offset);

        static readonly Regex Numbered = new Regex(@"^(static/fixed|runtime/nonfixed|static/terrain)\.\d+$");

        /// <summary>The units of a file, from its original. Throws InvalidDataException when it cannot be read as what it is.</summary>
        public static MergeUnits For(string path, byte[] original)
        {
            if (path == "static/types.dat") return new MergeUnits(TypeField, (u, at) => at < 8 ? "its header" : $"the same field of type {(at - 8) / 16} (at 0x{at:X})");
            var m = Numbered.Match(path);
            if (!m.Success) return new MergeUnits(at => at / 4, (u, at) => $"the same number (at 0x{at:X})");
            if (m.Groups[1].Value == "static/terrain") return Terrain(original);
            return Objects(original, m.Groups[1].Value == "static/fixed" ? ObjectFileKind.Fixed : ObjectFileKind.Nonfixed);
        }

        /// <summary>The units inside NPC.FLX's one record, a table of NPCs: the name as a whole, other fields by four bytes.</summary>
        public static MergeUnits NpcRecords() => new MergeUnits(at =>
        {
            int f = at % NpcTable.RecordSize;
            return f >= NpcTable.NameOffset && f < NpcTable.NameOffset + NpcTable.NameLength ? at - f + NpcTable.NameOffset : at / 4 * 4;
        }, (u, at) => $"the same field of NPC {at / NpcTable.RecordSize}");

        static long TypeField(int at)
        {
            if (at < 8) return 0;
            int f = (at - 8) % 16, start = at - f;
            return start + (f < 4 ? 0 : f < 0xA || f >= 0xE ? f & ~1 : f);
        }

        static MergeUnits Terrain(byte[] original)
        {
            if (original.Length < 0x98) throw new InvalidDataException("The terrain file is cut short.");
            long tiles = (long)(BitConverter.ToUInt32(original, 0) / 16) * (BitConverter.ToUInt32(original, 4) / 16);
            long points = 0x98 + 2 * tiles;
            return new MergeUnits(at => at < 0x98 ? (at >= 8 && at < 0x88 ? 8 : at & ~3) : at < points ? at & ~1 : at - (at - points) % 4,
                                  (u, at) => at < points ? $"the same setting or tile (at 0x{at:X})" : $"the same terrain point (at 0x{at:X})");
        }

        static MergeUnits Objects(byte[] original, ObjectFileKind kind)
        {
            const int Page = 0x1000;
            var map = ObjectMap.Read((byte[])original.Clone(), kind);
            var owner = new Dictionary<int, int>();          // page number in the data -> chunk + 1
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    foreach (int p in map.PagesOf(x, y)) owner[p / Page] = x + y * map.Width + 1;
            int start = map.DataStart, width = map.Width;
            // everything outside the chunks' pages (the header, the chunk table, the free pages) is one unit
            return new MergeUnits(at => at >= start && owner.TryGetValue((at - start) / Page, out int c) ? c : 0,
                                  (u, at) => u == 0 ? "the file's list of pages" : $"objects in the same chunk ({(u - 1) % width}, {(u - 1) / width})");
        }
    }
}
