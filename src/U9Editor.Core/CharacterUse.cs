using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// Which characters and creatures of NPC.FLX a player can meet: the maps a game can get to from its start, and what
    /// on them names a character. What u9.exe itself names is not in the files and not looked at here (docs/characters.md).
    /// </summary>
    public sealed class CharacterUse
    {
        /// <summary>Maps the program goes to without a script: the eight moongates (0x65B840: 9 and 22) and the ritual of Pyros (0x65F280).</summary>
        public static readonly int[] FromTheProgram = { 9, 22, 54 };

        public sealed record Way(int From, int To, string By);
        public sealed record Use(int Npc, string By, int Map, bool Reached);

        public int Start { get; private init; }
        /// <summary>Each map that can be got to, with the way that found it (null for the start).</summary>
        public Dictionary<int, Way> Reached { get; } = new();
        public List<int> Unreached { get; } = new();
        public List<Use> Uses { get; } = new();

        public static CharacterUse Of(GameFolder game)
        {
            string Find(string n) => GamePaths.Find(game.Root, n) ?? throw new IOException($"There is no {n}.");
            int start = NewGameStart.Of(game.Root)?.Place.Map ?? throw new IOException("The start of a new game is not known for this u9.exe.");
            var result = new CharacterUse { Start = start };
            var scripts = TriggerScripts.Load(Find("static/triggers.flx"));
            var people = NpcTable.Load(Find("runtime/npc.flx"));
            var types = TypeTable.Load(Find("static/types.dat"));
            var maps = new Dictionary<int, ObjectMap>();
            foreach (var m in game.Maps())
                if (GamePaths.Find(game.Root, $"runtime/nonfixed.{m.Number}") is { } f) maps[m.Number] = ObjectMap.Load(f, ObjectFileKind.Nonfixed);
            var links = new MapLinks(scripts, n => maps.GetValueOrDefault(n));

            var open = new Queue<int>();
            void Reach(int map, Way way) { if (map != 0 && result.Reached.TryAdd(map, way)) open.Enqueue(map); }
            void Fill()
            {
                while (open.TryDequeue(out int map))
                    foreach (var l in links.From(map))
                        // without its arrival marker the game stays where it is
                        if (l.Resolved) Reach(l.DestinationMap, new Way(map, l.DestinationMap, $"script {l.TriggerSlot} at {l.Zone.PointX:0},{l.Zone.PointRow:0}"));
            }
            Reach(start, null);
            Fill();
            foreach (int m in FromTheProgram) Reach(m, new Way(0, m, "the program"));
            Fill();
            result.Unreached.AddRange(game.Maps().Select(m => m.Number).Where(m => m != 0 && !result.Reached.ContainsKey(m)));

            void Add(int npc, string by, int map) { if (npc > 0 && npc < people.Count) result.Uses.Add(new Use(npc, by, map, map < 0 || result.Reached.ContainsKey(map))); }
            for (int i = 1; i < people.Count; i++)
                if (people.PlaceOf(i) is { } p) Add(i, "home", p.Map);
            foreach (var (map, m) in maps)
            {
                if (map == 0) continue;
                foreach (var o in m.Objects)
                {
                    if (o.Removed) continue;
                    if (o.Type < 512) Add(o.Type, "object", map);
                    if (o.Type == Spawns.GeneratorType) Add(Spawns.GeneratorOf(o).Creature, "generator", map);
                }
            }
            using (var areas = FlxArchive.Open(Find("static/areas.flx")))
                foreach (var a in Spawns.AreasOf(areas))
                    foreach (var (type, weight) in a.Creatures) if (weight > 0) Add(type, "area", a.Map);

            // scripts: whoever runs them. A class is that of all types with the usecode
            var byClass = Enumerable.Range(1, people.Count - 1).ToLookup(i => types[i].Usecode);
            var runBy = new Dictionary<int, HashSet<int>>();
            foreach (var (map, m) in maps)
                foreach (var o in m.Objects)
                    if (!o.Removed && o.Properties is { } props)
                        foreach (int s in props.TriggerSlots()) { if (!runBy.TryGetValue(s, out var set)) runBy[s] = set = new(); set.Add(map); }
            for (int s = 0; s < scripts.Count; s++)
            {
                if (!scripts.IsUsed(s)) continue;
                int where = !runBy.TryGetValue(s, out var on) ? 0 : on.OrderBy(m => result.Reached.ContainsKey(m) ? 0 : 1).First();
                foreach (var op in scripts[s])
                {
                    switch (op.Command)
                    {
                        case TriggerOp.End or 0x00 or 0x11 or 0x12 or 0x13 or 0x14 or 0x16 or 0x17 or 0x0D or 0x0E or 0x5B or TriggerOp.ChangeMap or TriggerOp.Range or 0x2F or 0x33 or 0x35 or 0x36 or 0x37 or 0x3F: break;
                        case 0x31: Add(op.A & 0x1FF, $"script {s} sets the schedule", where); break;
                        case 0x55 when (op.B >> 12) == 0 && op.B is > 0 and < 512: Add(op.B, $"script {s} fights", where); goto default;
                        case 0x04 when op.B < 512: Add(op.B, $"script {s} makes", where); goto default;
                        default:
                            if (op.TargetType is > 0 and < 512) foreach (int i in byClass[op.TargetType]) Add(i, $"script {s} op {op.Command:X2}", where);
                            break;
                    }
                }
            }
            return result;
        }

        /// <summary>The bodies: each model's kind of skeleton, named by the kinds of animations made for it.</summary>
        public static string Skeleton(byte[] model, IReadOnlyList<AnimationEntry> animations)
        {
            var limbs = SappearModel.LimbPlaces(model);
            var kinds = animations.Where(a => a.Suits(limbs)).GroupBy(a => a.Kind == "" ? "?" : a.Kind).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            return kinds.Count == 0 ? "" : string.Join("/", kinds);
        }
    }
}
