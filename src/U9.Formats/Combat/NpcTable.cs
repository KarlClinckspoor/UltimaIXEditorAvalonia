using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Flx;

namespace U9.Formats.Combat
{
    /// <summary>An editable field of an NPC.FLX record. Protection: the milliseconds a character cannot be hurt again after a hit (0x43F410).</summary>
    public enum NpcField { Hp, Defence, Kind, Mana, Protection }

    /// <summary>One NPC.FLX record: a character or creature template (its type number is the record number).</summary>
    public readonly record struct NpcRecord(int Index, string Name, int Hp, int MaxHp, int BaseHp, int Mana, int Defence, int Kind, uint Flags48, uint FlagsC4, int Strength = 0)
    {
        /// <summary>Takes no damage: +0x48 bit 0 or +0xC4 bit 2 (0x43FA10, audit.md).</summary>
        public bool Invulnerable => (Flags48 & 1) != 0;      // +0xC4 bit 2 is only the short protection after a hit
        /// <summary>Hostile: looks for enemies by itself (+0x48 0x08000000); others fight only who attacked them.</summary>
        public bool Fighter => (Flags48 & 0x08000000) != 0;
        /// <summary>A kind of person or creature, of which the maps hold many, not one character (+0x48 bit 0x800).</summary>
        public bool IsTemplate => (Flags48 & 0x800) != 0;
        // +0xC4 bit 0x400, x 1.1 on blows: no record has it; serpent venom sets it while it works.
        /// <summary>Undead or demon: the Staff of the Dead and Gringolet add 10 (+0xC4 bit 0x200).</summary>
        public bool UndeadOrDemon => (FlagsC4 & 0x200) != 0;
        /// <summary>Its attacks do a tenth more (+0xC4 bit 0x400).</summary>
        public bool HitsHarder => (FlagsC4 & 0x400) != 0;
        public override string ToString() => $"{Index} {Name}";
    }

    /// <summary>
    /// runtime/NPC.FLX: record 0 holds 352 NPC records of 316 bytes (analysis/item-stats/report.md, audited). The game
    /// copies them into a new game; saved games keep their own copy, so changes reach new games only.
    /// </summary>
    public sealed class NpcTable
    {
        public const int RecordSize = 316, NameOffset = 4, NameLength = 0x20;
        readonly FlxArchive flx;
        readonly byte[] data;
        /// <summary>As it was when loaded or last saved: what differs is this copy's own change.</summary>
        byte[] saved;
        public string Path { get; }

        NpcTable(FlxArchive archive, string path)
        {
            flx = archive;
            Path = path;
            saved = archive.Count > 0 ? archive.Read(0) : null;
            data = (byte[])saved?.Clone() ?? throw new InvalidDataException("NPC.FLX has no record 0.");
            if (data.Length % RecordSize != 0) throw new InvalidDataException($"NPC.FLX record 0 is {data.Length} bytes, not a whole number of {RecordSize}-byte records.");
        }

        public static NpcTable Load(string path)
        {
            using var s = File.OpenRead(path);
            var ms = new MemoryStream();
            s.CopyTo(ms);
            ms.Position = 0;
            return new NpcTable(FlxArchive.Open(ms), path);
        }

        public static NpcTable Read(byte[] flxBytes) => new NpcTable(FlxArchive.Open(new MemoryStream(flxBytes)), null);

        public int Count => data.Length / RecordSize;

        int U16(int i, int o) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * RecordSize + o));
        int I32(int i, int o) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i * RecordSize + o));

        public NpcRecord this[int i]
        {
            get
            {
                var raw = data.AsSpan(i * RecordSize + NameOffset, NameLength);
                int z = raw.IndexOf((byte)0);
                string name = Encoding.Latin1.GetString(z < 0 ? raw : raw[..z]);
                return new NpcRecord(i, name, U16(i, 0x34), U16(i, 0x36), U16(i, 0x38), U16(i, 0x3C), data[i * RecordSize + 0x26],
                    I32(i, 0x44), (uint)I32(i, 0x48), (uint)I32(i, 0xC4), I32(i, 0x28));
            }
        }

        /// <summary>
        /// Where the NPCs' own object records are: data offsets into runtime/nonfixed.0 (each record's +0x00, 0 for none).
        /// All 219 shipped ones are the record of an object listed there, of the NPC's type.
        /// </summary>
        public IEnumerable<int> MapRecordOffsets() => Enumerable.Range(0, Count).Select(i => I32(i, 0)).Where(o => o > 0);

        /// <summary>
        /// Where a new game puts a character that has an object record in runtime/nonfixed.0 (+0x00): the map (+0x58) and
        /// the place on it (+0x5C, object units; of the height only the low 16 bits count). The game makes the object
        /// when the map is loaded (0x4F2620). Null for a template without a record.
        /// </summary>
        public (int RecordOffset, int Map, int MapX, int MapY, int Z)? PlaceOf(int i)
        {
            if ((uint)i >= (uint)Count || I32(i, 0) <= 0) return null;
            return (I32(i, 0), I32(i, 0x58), I32(i, 0x5C), I32(i, 0x60), U16(i, 0x64));
        }

        /// <summary>The movement controller (+0xB0), which says what animations the character stands and walks with.</summary>
        public int ControllerOf(int i) => (uint)i < (uint)Count ? data[i * RecordSize + 0xB0] : -1;
        /// <summary>
        /// Whether another record has this kind together with record i's movement controller. The kind is the class of the
        /// creature's brain, which calls on its own controller, animations and bones: with another body the creature may
        /// stand still, or crash the game at its first blow.
        /// </summary>
        public bool KindFits(int i, int kind) => Get(i, NpcField.Kind) == kind || Enumerable.Range(0, Count).Any(k => k != i && Get(k, NpcField.Kind) == kind && ControllerOf(k) == ControllerOf(i));
        public const string KindWarning = "No character in the game has this kind with this way of moving. It may stand still or stop the game.";
        public bool IsFemale(int i) => (uint)i < (uint)Count && data[i * RecordSize + 0x24] == 1;
        /// <summary>The size of the character in percent along its model's axes (+0x6C to +0x6E, 0 for 100); the object's Scale property comes on top.</summary>
        public (int X, int Y, int Z) ScaleOf(int i)
        {
            if ((uint)i >= (uint)Count) return (100, 100, 100);
            int Of(int o) => data[i * RecordSize + o] is byte b && b != 0 ? b : 100;
            return (Of(0x6C), Of(0x6D), Of(0x6E));
        }

        public IEnumerable<NpcRecord> Records() => Enumerable.Range(0, Count).Select(i => this[i]);

        /// <summary>Where a field is: (offsets, size). HP writes current, maximum and base maximum; mana its maximum and base.</summary>
        static (int[] Offsets, int Size) Where(NpcField f) => f switch
        {
            NpcField.Hp => (new[] { 0x34, 0x36, 0x38 }, 2),
            NpcField.Mana => (new[] { 0x3A, 0x3C, 0x3E }, 2),
            NpcField.Defence => (new[] { 0x26 }, 1),
            NpcField.Kind => (new[] { 0x44 }, 4),
            NpcField.Protection => (new[] { 0xAC }, 4),
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };

        /// <summary>The places of all that is changed here and has more than one byte.</summary>
        static readonly (int At, int Size)[] Numbers = Enum.GetValues<NpcField>().SelectMany(f => Where(f).Offsets.Select(o => (o, Where(f).Size)))
            .Concat(new[] { (NameOffset, NameLength), (0x58, 4), (0x5C, 4), (0x60, 4), (0x64, 2) }).ToArray();

        public static (int Min, int Max) RangeOf(NpcField f) => f switch
        {
            NpcField.Hp or NpcField.Mana => (0, 0xFFFF), NpcField.Defence => (0, 255), NpcField.Kind => (-1, CombatTables.Kinds - 1), NpcField.Protection => (0, 10000), _ => (0, 0),
        };

        public int Get(int i, NpcField f)
        {
            var (o, size) = Where(f);
            int at = o[f == NpcField.Hp || f == NpcField.Mana ? 1 : 0];
            return size switch { 1 => data[i * RecordSize + at], 2 => U16(i, at), _ => I32(i, at) };
        }

        /// <summary>The bytes of a record (for undo).</summary>
        public byte[] RecordBytes(int i) => data.AsSpan(i * RecordSize, RecordSize).ToArray();
        /// <summary>Takes a change of a record from one state to another: only the bytes that differ, so that other changes stay.</summary>
        public void PutRecord(int i, byte[] from, byte[] to)
        {
            for (int b = 0; b < RecordSize; b++) if (from[b] != to[b]) data[i * RecordSize + b] = to[b];
        }

        /// <summary>Whether a record holds this state where it differs from another.</summary>
        public bool Has(int i, byte[] other, byte[] state)
        {
            for (int b = 0; b < RecordSize; b++) if (other[b] != state[b] && data[i * RecordSize + b] != state[b]) return false;
            return true;
        }

        /// <summary>Whether something differs from the file as loaded or last saved.</summary>
        public bool Changed => !data.AsSpan().SequenceEqual(saved);

        /// <summary>The records that differ from the file as loaded or last saved: as they were there, and as they are.</summary>
        public IEnumerable<(int Index, byte[] Saved, byte[] Now)> ChangedRecords()
        {
            for (int i = 0; i < Count; i++)
            {
                var was = saved.AsSpan(i * RecordSize, RecordSize).ToArray();
                var now = RecordBytes(i);
                if (!was.AsSpan().SequenceEqual(now)) yield return (i, was, now);
            }
        }

        /// <summary>The longest name: one byte of its field ends it.</summary>
        public const int MaxName = NameLength - 1;

        public void Rename(int i, string name)
        {
            var raw = data.AsSpan(i * RecordSize + NameOffset, NameLength);
            raw.Clear();
            Encoding.Latin1.GetBytes(name.Length > MaxName ? name[..MaxName] : name).CopyTo(raw);
        }

        /// <summary>Where a new game puts a character (see <see cref="PlaceOf"/>), in object units.</summary>
        public void SetPlace(int i, int map, int mapX, int mapY, int z)
        {
            if (PlaceOf(i) == null) throw new InvalidOperationException("This record has no character of its own in the world.");
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * RecordSize + 0x58), map);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * RecordSize + 0x5C), mapX);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * RecordSize + 0x60), mapY);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * RecordSize + 0x64), checked((ushort)z));
        }

        public void Set(int i, NpcField f, int value)
        {
            var (min, max) = RangeOf(f);
            value = Math.Clamp(value, min, max);
            var (offsets, size) = Where(f);
            foreach (int o in offsets)
            {
                var span = data.AsSpan(i * RecordSize + o);
                if (size == 1) span[0] = (byte)value;
                else if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)value);
                else BinaryPrimitives.WriteInt32LittleEndian(span, value);
            }
        }

        public byte[] ToBytes()
        {
            flx.Write(0, (byte[])data.Clone());
            var ms = new MemoryStream();
            flx.Save(ms, FlxLayout.Preserve);
            return ms.ToArray();
        }

        /// <summary>
        /// Writes the file (through a temporary file). What another window changed in it since it was loaded is taken in first,
        /// so that only this copy's own changes are written over it.
        /// </summary>
        public void Save(string path = null)
        {
            path ??= Path ?? throw new InvalidOperationException("Loaded from bytes: give a path");
            if (path == Path && File.Exists(path))
            {
                using var now = FlxArchive.Open(new MemoryStream(File.ReadAllBytes(path)));
                if (now.Read(0) is { } other && other.Length == data.Length)
                {
                    // a number of several bytes is one person's or the other's, never half of each
                    var mine = new bool[data.Length];
                    for (int b = 0; b < data.Length; b++) mine[b] = data[b] != saved[b];
                    foreach (var (at, size) in Numbers)
                        for (int b = at; b < data.Length; b += RecordSize)
                            if (mine.AsSpan(b, size).Contains(true)) mine.AsSpan(b, size).Fill(true);
                    for (int b = 0; b < data.Length; b++) if (!mine[b]) data[b] = other[b];
                }
            }
            string temp = path + ".new";
            File.WriteAllBytes(temp, ToBytes());
            SafeFile.Place(temp, path);
            saved = (byte[])data.Clone();
        }
    }
}
