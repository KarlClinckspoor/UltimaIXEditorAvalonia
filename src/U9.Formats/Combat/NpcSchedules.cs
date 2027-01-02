using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using U9.Formats.Flx;

namespace U9.Formats.Combat
{
    /// <summary>One entry of a schedule: what an NPC does next.</summary>
    /// <param name="Tag">1 / 2 walk / run along the highway, 3 be at a highway point, 4 activity A with parameter B, 5 use itself with
    /// number A, 6 use the nearest object of type A, 7 push schedule A, 8 pop, 9 run its script A (0, 1 OO; 2, 3 SF), 10 switch to
    /// schedule A, 11 label A, 12 go to label A, 0 nothing.</param>
    /// <param name="Minute">The minute of the day it starts at; 0 for none.</param>
    /// <param name="Seconds">How long; 0 for no end.</param>
    public readonly record struct ScheduleEntry(int Tag, int A, int B, int Minute, int Seconds)
    {
        /// <summary>The two lowest bits of the seconds' word, which the game drops. Some shipped entries have them.</summary>
        public int Unused { get; init; }
    }

    public sealed record NpcSchedule(int Number, string Name, IReadOnlyList<ScheduleEntry> Entries)
    {
        /// <summary>The name's 15 bytes as read: there is garbage after the end of most.</summary>
        public byte[] NameBytes { get; init; }
    }

    /// <summary>
    /// static/activity.flx: the schedules of the NPCs, a record for each NPC number (u9.exe 0x4033D0). u32 count, u32 bytes
    /// that follow, then the schedules: u8 number, 15 bytes name, up to 32 entries of 9 bytes (u8 tag, u16 A, u16 B, u16
    /// start minute, u16 seconds x 4), closed by an entry with tag 0xFF.
    /// </summary>
    public static class NpcSchedules
    {
        /// <summary>NPC numbers are below this, and the entries of a schedule at most so many (the game keeps no end after 32).</summary>
        public const int Npcs = 0x160, MaxEntries = 31, MaxName = 14, MaxSeconds = 0x3FFF;

        static string NameOf(byte[] b)
        {
            int z = Array.IndexOf(b, (byte)0);
            return Encoding.Latin1.GetString(b, 0, z < 0 ? b.Length : z);
        }

        /// <summary>The record of an NPC with these schedules; null for none.</summary>
        public static byte[] Write(IReadOnlyList<NpcSchedule> list)
        {
            if (list == null || list.Count == 0) return null;
            var o = new MemoryStream();
            var w = new BinaryWriter(o);
            w.Write(list.Count);
            w.Write(0);
            foreach (var s in list)
            {
                w.Write(checked((byte)s.Number));
                var name = s.NameBytes is { Length: 15 } had && NameOf(had) == s.Name ? had : new byte[15];
                if (name != s.NameBytes) Encoding.Latin1.GetBytes(s.Name.Length > MaxName ? s.Name[..MaxName] : s.Name).CopyTo(name, 0);
                w.Write(name);
                foreach (var e in s.Entries)
                {
                    w.Write(checked((byte)e.Tag));
                    w.Write(checked((ushort)e.A));
                    w.Write(checked((ushort)e.B));
                    w.Write(checked((ushort)e.Minute));
                    w.Write(checked((ushort)(e.Seconds << 2 | e.Unused)));
                }
                if (s.Entries.Count < 32) { w.Write((byte)0xFF); w.Write(0L); }
            }
            var r = o.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(4), r.Length - 8);
            return r;
        }

        public static IReadOnlyList<NpcSchedule> Read(byte[] r)
        {
            var list = new List<NpcSchedule>();
            if (r == null || r.Length < 8) return list;
            int count = BinaryPrimitives.ReadInt32LittleEndian(r), at = 8;
            int U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(o));
            for (int i = 0; i < count; i++)
            {
                if (at + 16 > r.Length) throw new InvalidDataException("The schedules are cut short");
                int number = r[at];
                var name = r.AsSpan(at + 1, 15).ToArray();
                at += 16;
                var entries = new List<ScheduleEntry>();
                for (int k = 0; k < 32; k++)
                {
                    if (at + 9 > r.Length) throw new InvalidDataException("The schedules are cut short");
                    int tag = r[at];
                    if (tag != 0xFF) entries.Add(new ScheduleEntry(tag, U16(at + 1), U16(at + 3), U16(at + 5), U16(at + 7) >> 2) { Unused = U16(at + 7) & 3 });
                    at += 9;
                    if (tag == 0xFF) break;
                }
                list.Add(new NpcSchedule(number, NameOf(name), entries) { NameBytes = name });
            }
            return list;
        }

        public static Dictionary<int, IReadOnlyList<NpcSchedule>> Load(string path)
        {
            using var a = FlxArchive.Open(path);
            var all = new Dictionary<int, IReadOnlyList<NpcSchedule>>();
            foreach (int i in a.UsedIndices()) all[i] = Read(a.Read(i));
            return all;
        }
    }

    /// <summary>static/activity.flx, to be changed.</summary>
    public sealed class NpcScheduleFile
    {
        readonly FlxArchive flx;
        readonly Dictionary<int, IReadOnlyList<NpcSchedule>> all = new();

        NpcScheduleFile(byte[] file, string path)
        {
            flx = FlxArchive.Open(new MemoryStream(file));
            Path = path;
            foreach (int i in flx.UsedIndices()) all[i] = NpcSchedules.Read(flx.Read(i));
        }

        public string Path { get; }
        public static NpcScheduleFile Load(string path) => new(File.ReadAllBytes(path), path);
        public static NpcScheduleFile Read(byte[] file) => new(file, null);

        /// <summary>The schedules of every NPC that has any.</summary>
        public IReadOnlyDictionary<int, IReadOnlyList<NpcSchedule>> All => all;
        public IReadOnlyList<NpcSchedule> Of(int npc) => all.TryGetValue(npc, out var s) ? s : Array.Empty<NpcSchedule>();
        /// <summary>An NPC's record as stored; null without one.</summary>
        public byte[] Record(int npc) => npc >= 0 && npc < flx.Count && flx.Has(npc) ? flx.Read(npc) : null;

        public void Put(int npc, byte[] record)
        {
            if ((uint)npc >= NpcSchedules.Npcs) throw new ArgumentOutOfRangeException(nameof(npc), $"Schedules are for NPC numbers below {NpcSchedules.Npcs}.");
            if (npc >= flx.Count) flx.Resize(NpcSchedules.Npcs);
            flx.Write(npc, record);
            if (record == null) all.Remove(npc); else all[npc] = NpcSchedules.Read(record);
        }

        public byte[] ToBytes()
        {
            var o = new MemoryStream();
            flx.Save(o, FlxLayout.Preserve);
            return o.ToArray();
        }
    }
}
