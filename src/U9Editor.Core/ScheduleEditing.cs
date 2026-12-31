using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Highways;

namespace U9Editor.Core
{
    /// <summary>A kind of schedule entry: what it is called, what its two numbers are (null: not used) and what it does.</summary>
    public sealed record EntryKind(int Tag, string Name, string A, string B, bool Lasts, string Help);

    /// <summary>An activity: its number, what an NPC does, and what its target is (null: not used).</summary>
    public sealed record NpcActivity(int Number, string Name, string Target);

    /// <summary>The schedules of NPCs in words, and what is wrong with them. How the game runs them: docs/mechanics/npc-schedules.md.</summary>
    public static class ScheduleGuide
    {
        public static readonly IReadOnlyList<EntryKind> Kinds = new EntryKind[]
        {
            new(4, "Do an activity", "Activity", "Target", true, "Lasts the seconds given. With none it lasts until the next entry with a time, or until a script changes the schedule."),
            new(1, "Walk a highway", "From point", "To point", true, "Walks from point to point. Near the Avatar they go at their normal pace; the seconds only set the speed while they are far away. The character should be at the first point."),
            new(2, "Run a highway", "From point", "To point", true, "Runs from point to point. Near the Avatar they go at their normal pace; the seconds only set the speed while they are far away. The character should be at the first point."),
            new(3, "Be at a point", "Point", "Map", false, "Puts the character at a highway point at once and makes it their home. They take the height and turn of its marker, whose script SF Trigger A runs, only when the point is on the map where the Avatar is. Map 0 stays on the same map."),
            new(10, "Switch schedule", "Schedule", null, false, "Goes on with another schedule of this character, from its first entry."),
            new(7, "Do another schedule, then return", "Schedule", null, false, "Starts another schedule, whose Return comes back to this one and starts it again. At most seven deep."),
            new(8, "Return", null, null, false, "Goes back to the schedule that started this one, from its first entry."),
            new(11, "Label", "Number", null, false, "A place for Go to label. Does nothing itself."),
            new(12, "Go to label", "Number", null, false, "Goes on after the label with this number in the same schedule. Between a label and a jump back to it something must take time, or the game freezes."),
            new(6, "Use nearest object", "Class", null, false, "Uses the nearest object of a usecode class within 10 points, when the character is near the Avatar. The class is the usecode class in the type's values, not the type; for people and creatures the two are the same."),
            new(9, "Run own script", "Script", null, false, "Runs one of the character's own trigger scripts, when they are near the Avatar: 0 and 1 are OO Trigger A and B, 2 and 3 SF Trigger A and B."),
            new(5, "Use the character", "Code", null, false, "Uses the character itself with this trigger code, as code in the game may expect, when they are near the Avatar."),
            new(0, "Nothing", null, null, false, "Goes straight on."),
        };

        /// <summary>The activities the game can start (u9.exe 0x404D70). Any other number does nothing.</summary>
        public static readonly IReadOnlyList<NpcActivity> Activities = new NpcActivity[]
        {
            new(0, "none", null), new(1, "stand", null), new(2, "stroll near home", null), new(3, "wander", null), new(13, "pass the time", null),
            new(38, "pass the time while in view", null), new(33, "make gestures", null), new(24, "make one gesture", "gesture; + 4096 for each tenth slower, + 32768 to repeat it"),
            new(23, "listen", "class to face"), new(28, "turn to face", "link to face, 0 the Avatar"),
            new(5, "pace", "degrees"), new(4, "patrol markers", "first marker's link"), new(36, "patrol without detours", "first marker's link"),
            new(35, "patrol with pauses", "first marker's link"), new(31, "sit in a chair", "0: a random free one, 1: the nearest"), new(32, "sleep in a bed", "0: a random free one, 1: the nearest"),
            new(34, "drink", null), new(20, "pray", "link to face"), new(17, "beg", null), new(18, "keep shop", null), new(16, "work as a smith", null),
            new(25, "touch", "object's link"), new(26, "take", "object's link"), new(27, "put down", "marker's link"),
            new(30, "sail a ship", "first marker's link"), new(29, "idle as a creature", null), new(37, "die", null),
        };

        public static EntryKind KindOf(int tag) => Kinds.FirstOrDefault(k => k.Tag == tag);
        public static NpcActivity ActivityOf(int number) => Activities.FirstOrDefault(a => a.Number == number);

        public static string Clock(int minute) => $"{minute / 60 % 24:00}:{minute % 60:00}";

        /// <summary>A time of day as minutes: "6:30"; 0 for an empty text. The game takes midnight as 0:01. False when it is none.</summary>
        public static bool TryClock(string text, out int minute)
        {
            minute = 0;
            if (string.IsNullOrWhiteSpace(text)) return true;
            var p = text.Trim().Split(':');
            if (p.Length != 2 || p[1].Length != 2 || !int.TryParse(p[0], out int h) || !int.TryParse(p[1], out int m) || h is < 0 or > 23 || m is < 0 or > 59) return false;
            minute = Math.Max(1, h * 60 + m);
            return true;
        }

        public static string Describe(ScheduleEntry e, Func<int, string> typeName = null, Func<int, string> scheduleName = null)
        {
            string Named(int n) => scheduleName?.Invoke(n) is { Length: > 0 } s ? $"{n} ({s})" : n.ToString();
            string text = e.Tag switch
            {
                0 => "nothing",
                1 or 2 => $"{(e.Tag == 1 ? "walk" : "run")} from {e.A} to {e.B}" + (e.Seconds > 0 ? $" in {e.Seconds} s" : ""),
                3 => $"be at point {e.A}" + (e.B > 0 ? $" on map {e.B}" : ""),
                4 => (ActivityOf(e.A) is { } a ? a.Name + (e.B != 0 && a.Target != null ? $" ({a.Target}: {e.B})" : "") : $"unknown activity {e.A}, target {e.B}") + (e.Seconds > 0 ? $", {e.Seconds} s" : ""),
                5 => $"use the character with code {e.A}",
                6 => $"use the nearest {(e.A < 0x200 ? typeName?.Invoke(e.A) : null) ?? "object of class " + e.A}",
                7 => $"do schedule {Named(e.A)}, then return",
                8 => "return",
                9 => "run own script " + (e.A switch { 0 => "OO A", 1 => "OO B", 2 => "SF A", 3 => "SF B", _ => e.A.ToString() }),
                10 => $"switch to schedule {Named(e.A)}",
                11 => $"label {e.A}",
                12 => $"go to label {e.A}",
                _ => $"unknown entry {e.Tag}: {e.A}, {e.B}",
            };
            return (e.Minute > 0 ? $"at {Clock(e.Minute)}  " : "") + text;
        }

        /// <summary>
        /// The jumps back to a label with nothing in between that takes time: the game (0x4043D0) goes round these for good and
        /// hangs. Only a trip, an activity and another schedule leave the round; a start time does so only while it does not
        /// hold, and a Return only when another schedule started this one (Perhaps).
        /// </summary>
        public static List<(int Label, int Jump, bool Perhaps)> EndlessRounds(NpcSchedule s)
        {
            var found = new List<(int, int, bool)>();
            for (int i = 0; i < s.Entries.Count; i++)
            {
                if (s.Entries[i].Tag != 12) continue;
                int label = 0;
                while (label < s.Entries.Count && !(s.Entries[label].Tag == 11 && s.Entries[label].A == s.Entries[i].A)) label++;
                if (label >= i) continue;
                var between = s.Entries.Skip(label).Take(i - label).ToList();
                if (!between.Any(x => x.Tag is 1 or 2 or 4 or 7 or 10)) found.Add((label, i, between.Any(x => x.Tag == 8)));
            }
            return found;
        }

        /// <summary>What will not work in the game, a line for each.</summary>
        public static List<string> Problems(IReadOnlyList<NpcSchedule> list, HighwayFile highways = null, HighwayPlaces places = null)
        {
            var said = new List<string>();
            if (list.Count > 0 && list[0].Number != 1) said.Add("Schedule 1 is not the first: only a script or the game's code can start these.");
            foreach (var s in list)
            {
                void Say(int i, string what) => said.Add($"Schedule {s.Number}, entry {i + 1}: {what}");
                foreach (var (_, jump, perhaps) in EndlessRounds(s))
                    Say(jump, $"nothing between the label and this takes time: the game {(perhaps ? "may freeze" : "freezes")} here. Put an activity, a trip or another schedule between them.");
                int last = 0;
                // the day turns once: a second step back, the one from the last time to the first counted, is a fault
                var times = s.Entries.Where(x => x.Minute > 0).Select(x => x.Minute).ToList();
                bool twice = times.Where((t, k) => times[(k + 1) % times.Count] < t).Count() > 1;
                bool onlyTime = s.Entries.Where(x => x.Minute > 0).Select(x => x.Minute).Distinct().Count() == 1;
                for (int i = 0; i < s.Entries.Count; i++)
                {
                    var e = s.Entries[i];
                    if (onlyTime && e.Minute > 0) Say(i, "it is the only time in this schedule. A character who gets to it later than that minute waits until the next day. Give a second entry a time.");
                    if (e.Tag is 1 or 2 && highways != null && highways.Find(e.A, e.B) == null) Say(i, $"there is no highway from {e.A} to {e.B}. The character stops here and does nothing more until an entry with a time comes" + (s.Entries.Any(x => x.Minute > 0) ? "." : ", and this schedule has none."));
                    if (e.Tag == 3 && highways != null)
                    {
                        if (!highways.Has(e.A)) Say(i, $"there is no highway point {e.A}. The entry does nothing.");
                        else if (e.B > 0 && places != null && places.MapOf(e.A) is >= 0 and int on && on != e.B) Say(i, $"point {e.A} is on map {on}, not {e.B}.");
                    }
                    if (e.Tag == 4 && e.A is 65534 or 65535) Say(i, "the game uses this number itself for fights and talks. Do not use it.");
                    else if (e.Tag == 4 && ActivityOf(e.A) == null) Say(i, $"the game has no activity {e.A}. The entry does nothing.");
                    if (e.Tag is 7 or 10 && !list.Any(x => x.Number == e.A)) Say(i, $"this character has no schedule {e.A}. The game goes back to schedule 1.");
                    if (e.Tag == 12 && !s.Entries.Any(x => x.Tag == 11 && x.A == e.A)) Say(i, $"there is no label {e.A} in this schedule.");
                    if (KindOf(e.Tag) == null) Say(i, "the game does not know this kind of entry.");
                    if (twice && e.Minute > 0 && e.Minute < last) Say(i, "its time is earlier than the one before, and the round goes past midnight more than once. Put the entries in the order of the day.");
                    if (e.Minute > 0) last = e.Minute;
                    // what never ends keeps what follows from running, unless a time comes
                    if (i + 1 < s.Entries.Count && !s.Entries.Skip(i + 1).Any(x => x.Minute > 0) &&
                        (e.Tag is 8 or 10 or 12 || e.Tag == 4 && e.Seconds == 0 && ActivityOf(e.A) is { Number: not (0 or 24 or 25 or 26 or 27 or 28 or 37) }) &&
                        !(e.Tag == 12 || s.Entries.Skip(i + 1).Any(x => x.Tag == 11)))
                    {
                        Say(i, e.Tag == 4 ? "it has no end, so what follows never runs. Give it seconds." : e.Tag == 8 ? "what follows runs only when nothing started this schedule." : "what follows never runs.");
                        break;
                    }
                }
            }
            return said;
        }
    }

    /// <summary>What NPCs do through the day (static/activity.flx): each change of an NPC's schedules is an undo step.</summary>
    public sealed partial class MapEditor
    {
        /// <summary>static/activity.flx, shared by every map's editor; null when the game has none.</summary>
        public NpcScheduleFile Schedules { get; set; }
        /// <summary>The schedules of an NPC changed, by an edit, undo or redo.</summary>
        public event Action<int> SchedulesEdited;

        long schedulesSavedAt;
        long SchedulesTop => TopTouching(s => s.Schedules != null);
        public bool SchedulesChanged => SchedulesTop != schedulesSavedAt;

        void PutSchedules(int npc, byte[] record)
        {
            Schedules.Put(npc, record);
            HighwayPlaces?.Take(Schedules.All);
            SchedulesEdited?.Invoke(npc);
        }

        /// <summary>Gives an NPC these schedules; false when nothing changed.</summary>
        public bool SetSchedules(int npc, IReadOnlyList<NpcSchedule> list, string description)
        {
            if (Schedules == null) throw new InvalidOperationException("This game folder has no static/activity.flx.");
            if ((uint)npc >= NpcSchedules.Npcs) throw new InvalidOperationException($"Only NPCs 0 to {NpcSchedules.Npcs - 1} have schedules.");
            var had = Schedules.Of(npc);
            foreach (var s in list)
            {
                if (s.Number is < 1 or > 255) throw new InvalidOperationException("A schedule's number is 1 to 255.");
                if (list.Count(x => x.Number == s.Number) > 1) throw new InvalidOperationException($"There is already a schedule {s.Number}.");
                if (s.Entries.Count > NpcSchedules.MaxEntries && s.Entries.Count > (had.FirstOrDefault(x => x.Number == s.Number)?.Entries.Count ?? 0))
                    throw new InvalidOperationException($"A schedule holds at most {NpcSchedules.MaxEntries} entries. Switch to another schedule for more.");
                // one the schedule has already may stay, so that it can still be edited
                int Sure(NpcSchedule x) => x == null ? 0 : ScheduleGuide.EndlessRounds(x).Count(r => !r.Perhaps);
                if (Sure(s) > Sure(had.FirstOrDefault(x => x.Number == s.Number)))
                    throw new InvalidOperationException("Nothing between the label and Go to label takes time, so the game would freeze. Put an activity, a trip or another schedule between them first.");
                foreach (var e in s.Entries)
                {
                    if (e.A is < 0 or > 0xFFFF || e.B is < 0 or > 0xFFFF) throw new InvalidOperationException("The numbers of an entry are 0 to 65535.");
                    if (e.Seconds is < 0 or > NpcSchedules.MaxSeconds) throw new InvalidOperationException($"The seconds are 0 to {NpcSchedules.MaxSeconds}.");
                    if (e.Minute is < 0 or > 1439) throw new InvalidOperationException("The time is 0:00 to 23:59.");
                }
            }
            byte[] before = Schedules.Record(npc), after = NpcSchedules.Write(list);
            if (SameBytes(before, after)) return false;
            undo.Add(new Step { Description = description, Schedules = (npc, before, after) });
            redo.Clear();
            PutSchedules(npc, after);
            return true;
        }
    }
}
