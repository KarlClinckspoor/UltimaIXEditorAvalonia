using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Who can be given a line in a conversation. The game looks the speaker's object up without a test (0x61DE40, 0x618D90):
    /// it crashes when a line comes up for a kind of person (a record many are made from) of whom nobody takes part, or for a
    /// character who has no object anywhere. One who stands on another map has an object; their line is only skipped.
    /// </summary>
    public static class TalkPeople
    {
        /// <summary>The types of people and creatures that stand on some map: what every nonfixed file of the folder holds.</summary>
        public static HashSet<int> PlacedIn(string runtimeFolder)
        {
            var found = new HashSet<int>();
            if (!Directory.Exists(runtimeFolder)) return found;
            foreach (var path in Directory.EnumerateFiles(runtimeFolder))
            {
                string name = Path.GetFileName(path).ToLowerInvariant();
                if (!name.StartsWith("nonfixed.") || !int.TryParse(name["nonfixed.".Length..], out _)) continue;
                foreach (var o in ObjectMap.Load(path, ObjectFileKind.Nonfixed).Objects) if (o.Type <= TalkFile.LastPerson) found.Add(o.Type);
            }
            return found;
        }

        static bool HasObject(NpcTable people, int n, ICollection<int> placed) => people.PlaceOf(n) != null || placed.Contains(n);

        /// <summary>The characters who can speak in any conversation, by name.</summary>
        public static List<(int Number, string Name)> CanSpeak(NpcTable people, ICollection<int> placed) =>
            Enumerable.Range(0, System.Math.Min(people.Count, TalkFile.LastPerson + 1)).Select(n => people[n])
                .Where(r => !string.IsNullOrWhiteSpace(r.Name) && !r.IsTemplate && HasObject(people, r.Index, placed)).Select(r => (r.Index, r.Name)).ToList();

        /// <summary>The lines that would crash the game, the first of each speaker. Who speaks in the original conversation is taken to be right.</summary>
        public static List<TalkProblem> Problems(TalkFile file, TalkFile original, NpcTable people, ICollection<int> placed)
        {
            var said = new List<TalkProblem>();
            var known = original == null ? new HashSet<int>() : Speakers(original).Select(s => s.Number).ToHashSet();
            foreach (var (number, name, line) in Speakers(file).GroupBy(s => s.Number).Select(g => g.First()))
            {
                if (known.Contains(number) || (uint)number >= (uint)people.Count) continue;
                if (people[number].IsTemplate)
                    said.Add(new TalkProblem(line, 0, $"{name} is a kind of person, not one person. The game stops when they speak here. Write speaker, or take a person with a name of their own."));
                else if (!HasObject(people, number, placed))
                    said.Add(new TalkProblem(line, 0, $"{name} is on no map. The game stops when they speak."));
            }
            return said;
        }

        static IEnumerable<(int Number, string Name, int Line)> Speakers(TalkFile file)
        {
            foreach (var x in file.AllLines())
            {
                string who = x switch { TalkSay s => s.Person, TalkQuestion q => q.Person, TalkInput i => i.Person, _ => null };
                if (who == null) continue;
                foreach (var p in file.Persons) if (p.Name == who) { yield return (p.Number, p.Name, x.Line); break; }
            }
        }
    }
}
