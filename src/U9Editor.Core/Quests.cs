using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    public enum FlagUseKind { Sets, Clears, Asks }

    /// <summary>One place where a story flag is set or asked: an object whose script does it, or a step of a conversation.</summary>
    public sealed record FlagUse(int Flag, FlagUseKind Kind)
    {
        /// <summary>The script, or 0.</summary>
        public int Script { get; init; }
        /// <summary>The object with that script and its map; null and -1 for a script no object on a map has.</summary>
        public MapObject Object { get; init; }
        public int Map { get; init; } = -1;
        /// <summary>The conversation, whose it is (-1: nobody's), the line of its text, and the step.</summary>
        public string Talk { get; init; }
        public int Person { get; init; } = -1;
        public int Line { get; init; }
        public int Step { get; init; }
        /// <summary>A journal entry that sets it.</summary>
        public string Journal { get; init; }
    }

    /// <summary>A thing that is given, taken or asked for in the same step or script as a flag.</summary>
    public sealed record ItemUse(int Flag, int Type, string How, FlagUse Where);

    /// <summary>
    /// Where the story flags are set and asked: by the scripts of things on all maps, and by the conversations. The program itself uses flags as
    /// well, in spells and special scenes; those places are not found here.
    /// </summary>
    public sealed class FlagUses
    {
        /// <summary>Scripts reach the flags 0 to 511; the game has no name for 481 and up.</summary>
        public const int LastForScripts = 511, FirstUnnamed = 481, LastFlag = 1023;
        const int SetFlag = 0x0D, AskFlag = 0x0E, AskFlagHigh = 0x5B, AskCarried = 0x4B;

        public List<FlagUse> All { get; } = new();
        public List<ItemUse> Items { get; } = new();
        readonly ILookup<int, FlagUse> byFlag;
        readonly Dictionary<int, Dictionary<int, int>> with = new();
        readonly Dictionary<int, int> units = new();

        public FlagUses(IEnumerable<(int Map, ObjectMap Nonfixed)> maps, TriggerScripts scripts, IEnumerable<(string Name, int Person, TalkFile File)> talks)
        {
            var used = new Dictionary<int, List<FlagUse>>();
            var carried = new Dictionary<int, List<int>>();
            for (int s = 1; scripts != null && s < scripts.Count; s++)
            {
                if (!scripts.IsUsed(s)) continue;
                var found = new List<FlagUse>();
                foreach (var op in scripts[s])
                {
                    FlagUse u = op.Command switch
                    {
                        SetFlag => new(op.B & 0x1FF, op.B >> 9 == 0 ? FlagUseKind.Clears : FlagUseKind.Sets), AskFlag or AskFlagHigh => new(op.B & 0x1FF, FlagUseKind.Asks), _ => null,
                    };
                    if (u != null && !found.Any(x => x.Flag == u.Flag && x.Kind == u.Kind)) found.Add(u with { Script = s });
                    if (op.Command == AskCarried && op.TargetType is > 0 and < TriggerOp.AnyType) { if (!carried.TryGetValue(s, out var l)) carried[s] = l = new(); if (!l.Contains(op.TargetType)) l.Add(op.TargetType); }
                }
                if (found.Count == 0) continue;
                used[s] = found;
                Together(found);
            }
            var run = new HashSet<int>();
            void Add(FlagUse u)
            {
                All.Add(u);
                if (u.Script > 0 && carried.TryGetValue(u.Script, out var types)) foreach (int t in types) Items.Add(new ItemUse(u.Flag, t, "asked for by", u));
            }
            foreach (var (n, map) in maps)
                foreach (var o in map?.Objects ?? (IEnumerable<MapObject>)Array.Empty<MapObject>())
                {
                    if (o.Removed || o.PropertyOffset == 0) continue;
                    foreach (int s in Cutscenes.ScriptSlots(o).Where(used.ContainsKey).Distinct())
                    {
                        run.Add(s);
                        foreach (var u in used[s]) Add(u with { Object = o, Map = n });
                    }
                }
            foreach (var (s, list) in used) if (!run.Contains(s)) foreach (var u in list) Add(u);

            foreach (var (name, person, file) in talks)
                foreach (var p in file.Steps.Append(file.Before == null ? null : new TalkPart { Body = file.Before }).Where(p => p != null))
                {
                    var found = new List<FlagUse>();
                    var items = new List<(int, string)>();
                    int step = p.Numbers.FirstOrDefault();
                    void Use(int flag, FlagUseKind kind, int line, string journal = null)
                    { if (flag >= 0 && !found.Any(x => x.Flag == flag && x.Kind == kind)) found.Add(new FlagUse(flag, kind) { Talk = name, Person = person, Line = line, Step = step, Journal = journal }); }
                    void Look(TalkValue v, int line)
                    {
                        switch (v)
                        {
                            case TalkNot n: Look(n.A, line); break;
                            case TalkPair x: Look(x.A, line); Look(x.B, line); break;
                            case TalkAsked { Words: "flag F" or "value of flag F" } a when a.Values[0] is TalkNumber f: Use(f.Value, FlagUseKind.Asks, line); break;
                            case TalkAsked a: if (Item(a.Words, a.Values) is int t) items.Add((t, "asked for by")); break;
                        }
                    }
                    foreach (var l in TalkFile.All(p.Body))
                        switch (l)
                        {
                            case TalkIf i: Look(i.Condition, l.Line); break;
                            case TalkSelect s: Look(s.Value, l.Line); break;
                            case TalkLet s: Look(s.Value, l.Line); break;
                            case TalkJournal { Flag: >= 0 } j: Use(j.Flag, FlagUseKind.Sets, l.Line, j.Shown ?? j.Key); break;
                            case TalkDo { Words: "set flag F" } d when d.Values[0] is TalkNumber f: Use(f.Value, FlagUseKind.Sets, l.Line); break;
                            case TalkDo { Words: "clear flag F" } d when d.Values[0] is TalkNumber f: Use(f.Value, FlagUseKind.Clears, l.Line); break;
                            case TalkDo { Words: "set value of flag F to N" } d when d.Values[0] is TalkNumber f: Use(f.Value, d.Values[1] is TalkNumber { Value: 0 } ? FlagUseKind.Clears : FlagUseKind.Sets, l.Line); break;
                            case TalkDo d: if (Item(d.Words, d.Values) is int t) items.Add((t, d.Words.StartsWith("take", StringComparison.Ordinal) ? "taken by" : d.Words.StartsWith("give", StringComparison.Ordinal) ? "given by" : "used by")); break;
                        }
                    Together(found);
                    foreach (var u in found)
                    {
                        All.Add(u);
                        foreach (var (t, how) in items.Distinct()) Items.Add(new ItemUse(u.Flag, t, how, u));
                    }
                }
            byFlag = All.ToLookup(u => u.Flag);
        }

        static int? Item(string words, IReadOnlyList<TalkValue> values)
        {
            int i = 0;
            foreach (string w in words.Split(' '))
                if (TalkWords.IsPlace(w)) { if (w == "I" && values[i] is TalkNumber n) return n.Value; i++; }
            return null;
        }

        void Together(List<FlagUse> found)
        {
            var all = found.Select(u => u.Flag).Distinct().ToList();
            foreach (int f in all) units[f] = units.GetValueOrDefault(f) + 1;
            if (all.Count > 8) return;      // a place that goes through the whole story says nothing about two of its flags
            foreach (int a in all)
                foreach (int b in all)
                    if (a != b) { if (!with.TryGetValue(a, out var s)) with[a] = s = new(); s[b] = s.GetValueOrDefault(b) + 1; }
        }

        public IEnumerable<FlagUse> Of(int flag) => byFlag[flag];
        public IEnumerable<int> Flags => byFlag.Select(g => g.Key).Order();

        /// <summary>The flags that go with one, the closest first: those that stand with it in the same script or step of a conversation, by how much of the places of both they share.</summary>
        public IReadOnlyList<int> Beside(int flag, int most = 6) => !with.TryGetValue(flag, out var s) ? Array.Empty<int>()
            : s.OrderByDescending(x => x.Value / (double)(units[flag] + units[x.Key] - x.Value)).ThenBy(x => x.Key).Take(most).Select(x => x.Key).ToList();

        /// <summary>A flag that scripts can reach and that neither the game names nor anything here uses; -1 for none left.</summary>
        public int Free(Func<int, bool> taken) => Enumerable.Range(FirstUnnamed, LastForScripts - FirstUnnamed + 1).Where(f => !byFlag.Contains(f) && !taken(f)).DefaultIfEmpty(-1).First();
    }

    /// <summary>A person, a thing or a place that belongs to a quest without using its flags. It is found again by its type, nearest to where it was.</summary>
    public sealed record QuestThing(int Map, int Type, int X, int Y, int Z, string Note);

    /// <summary>A quest as its maker sees it: a name, the flags it goes by, and what else belongs to it.</summary>
    public sealed class Quest
    {
        public string Name { get; set; } = "";
        public string Notes { get; set; } = "";
        public List<int> Flags { get; set; } = new();
        public List<QuestThing> Things { get; set; } = new();
        public override string ToString() => Name;
    }

    /// <summary>The quests, kept by the editor and never put into the game.</summary>
    public static class QuestFile
    {
        static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        /// <summary>The file with the quests of one game folder. Until there is one, the list for all games of older versions is read.</summary>
        public static string PathFor(string editorFolder, string gameRoot) => Path.Combine(editorFolder, "quests", RecoveryCopies.NameFor(gameRoot) + ".json");

        public static List<Quest> Load(string path)
        {
            if (!File.Exists(path)) path = Path.Combine(Path.GetDirectoryName(path), "..", "quests.json");
            if (!File.Exists(path)) return new();
            try { return JsonSerializer.Deserialize<List<Quest>>(File.ReadAllText(path), Options) ?? new(); }
            catch (JsonException e) { throw new InvalidDataException($"{path} cannot be read: {e.Message}"); }
        }

        public static void Save(string path, List<Quest> quests)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SafeFiles.Write(path, JsonSerializer.SerializeToUtf8Bytes(quests, Options));
        }
    }
}
