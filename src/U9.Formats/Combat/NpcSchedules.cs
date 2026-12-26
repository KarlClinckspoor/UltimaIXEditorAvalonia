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
    public readonly record struct ScheduleEntry(int Tag, int A, int B, int Minute, int Seconds);

    public sealed record NpcSchedule(int Number, string Name, IReadOnlyList<ScheduleEntry> Entries);

    /// <summary>
    /// static/activity.flx: the schedules of the NPCs, a record for each NPC number (u9.exe 0x4033D0). u32 count, u32 bytes
    /// that follow, then the schedules: u8 number, 15 bytes name, up to 32 entries of 9 bytes (u8 tag, u16 A, u16 B, u16
    /// start minute, u16 seconds x 4), closed by an entry with tag 0xFF.
    /// </summary>
    public static class NpcSchedules
    {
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
                string name = Encoding.Latin1.GetString(r, at + 1, 15);
                int z = name.IndexOf('\0');
                at += 16;
                var entries = new List<ScheduleEntry>();
                for (int k = 0; k < 32; k++)
                {
                    if (at + 9 > r.Length) throw new InvalidDataException("The schedules are cut short");
                    int tag = r[at];
                    if (tag != 0xFF) entries.Add(new ScheduleEntry(tag, U16(at + 1), U16(at + 3), U16(at + 5), U16(at + 7) >> 2));
                    at += 9;
                    if (tag == 0xFF) break;
                }
                list.Add(new NpcSchedule(number, z < 0 ? name : name[..z], entries));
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
}
