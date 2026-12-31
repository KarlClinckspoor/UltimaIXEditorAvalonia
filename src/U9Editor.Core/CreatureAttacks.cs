using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Combat;

namespace U9Editor.Core
{
    /// <summary>
    /// Which attacks a creature makes, for the combat balance. A choice is a natural-attack row ("n:6"), a weapon type
    /// ("w:5388"), a bash with a shield ("s:754"), a spell or missile ("c:0", see <see cref="Casts"/>), an unarmed blow worked out from strength ("u:0" punch, "u:1" kick, "u:2" headbutt), "none" (never
    /// attacks) or "" (not known). The defaults follow the creature's kind, which picks its AI class in the game
    /// (FUN_004F5DC0; analysis/item-stats/attacks.md and attacks-audit.md).
    /// </summary>
    public static class CreatureAttacks
    {
        /// <summary>Kind → choices: the class's natural rows, or the weapon it creates when its map contents hold none of the class it asks for.</summary>
        public static readonly Dictionary<int, string[]> DefaultsByKind = new()
        {
            [1] = new[] { "n:26" }, [2] = new[] { "n:27" }, [3] = new[] { "n:6" }, [4] = new[] { "n:10", "n:11" }, [5] = new[] { "n:20" },
            [8] = new[] { "n:7" }, [47] = new[] { "n:7" }, [48] = new[] { "n:7" }, [12] = new[] { "n:15", "c:6", "c:7" }, [13] = new[] { "n:17" },
            [14] = new[] { "n:21" }, [17] = new[] { "n:19" }, [19] = new[] { "n:14", "c:8" }, [20] = new[] { "n:5" }, [23] = new[] { "n:12" },
            [24] = new[] { "n:12" }, [52] = new[] { "n:24" }, [25] = new[] { "n:6" }, [26] = new[] { "n:6" }, [27] = new[] { "n:22", "c:7" }, [44] = new[] { "n:23" },
            [28] = new[] { "none" }, [29] = new[] { "none" }, [30] = new[] { "n:4" }, [31] = new[] { "none" }, [51] = new[] { "none" }, [45] = new[] { "c:5" },
            [7] = new[] { "c:0" }, [10] = new[] { "c:1" }, [11] = new[] { "c:2", "c:3" }, [6] = new[] { "c:4" }, [46] = new[] { "c:4" },
            [32] = new[] { "n:9" }, [55] = new[] { "n:16" },
            [36] = new[] { "w:4789" }, [22] = new[] { "w:1042" }, [42] = new[] { "w:5388", "s:754" }, [57] = new[] { "w:5388", "s:754" }, [61] = new[] { "w:5388", "s:754" },
            [62] = new[] { "w:1042", "s:2661" }, [15] = new[] { "w:2640" }, [41] = new[] { "w:4940" }, [9] = new[] { "w:5389" }, [40] = new[] { "w:3692" },
            [38] = new[] { "w:4836" },
            [0] = new[] { "u:0", "u:1", "u:2" }, [34] = new[] { "none" }, [39] = new[] { "u:0", "u:1", "u:2" },
            [49] = new[] { "u:0", "u:1", "u:2" }, [56] = new[] { "u:0", "u:1", "u:2" }, [63] = new[] { "u:0", "u:1", "u:2" },
            [-1] = new[] { "none" }, [16] = new[] { "none" }, [18] = new[] { "none" }, [35] = new[] { "none" }, [37] = new[] { "none" },
            [21] = new[] { "none" }, [33] = new[] { "none" }, [50] = new[] { "none" }, [58] = new[] { "none" }, [59] = new[] { "none" }, [60] = new[] { "none" },
        };

        /// <summary>The special number of an attack that ignores multiplier and armour.</summary>
        public const int Direct = 1000;

        /// <summary>What creatures spit, breathe and cast: rolled in the game's code, so the tables do not change it.</summary>
        public static readonly Attack[] Casts =
        {
            new("dragon breath", 35, 55, 0x240, 0), new("winged gargoyle's missile", 10, 20, 0x210, 0), new("Zhah's egg", 10, 15, 0x20, 0),
            new("big stone", 10, 20, 0x2, 0), new("Lightning Bolt", 22, 25, 0x410, Direct), new("Sea Monster's spit", 20, 35, 0x280, 0),
            new("Gazer's bolt", 15, 25, 0x210, 0), new("Fireball", 30, 35, 0x40, 0), new("Creeper Plant's spit", 30, 40, 0x8, 0),
        };

        public static string[] DefaultsOf(NpcRecord n) => DefaultsByKind.TryGetValue(n.Kind, out var c) ? c : Array.Empty<string>();

        static readonly string[] Blows = { "punch", "kick", "headbutt" };

        /// <summary>The game's unarmed damage (FUN_004F82F0): 2·Str+2, 3·(Str+1), 4·Str+4 with the attacker's +0x28.</summary>
        public static int UnarmedDamage(int row, int strength) => row switch { 0 => 2 * strength + 2, 1 => 3 * (strength + 1), _ => 4 * strength + 4 };

        /// <summary>The attack a choice stands for; null for "none", "" and anything unknown.</summary>
        public static Attack? Resolve(CombatTables t, string choice, Func<int, string> typeNames, NpcRecord? attacker = null)
        {
            if (string.IsNullOrEmpty(choice) || choice.Length < 3 || choice[1] != ':' || !int.TryParse(choice[2..], out int v)) return null;
            if (choice[0] == 'n')
            {
                if (v < 0 || v >= CombatTables.NaturalCount) return null;
                var a = t.NaturalAttacks()[v];
                return new Attack($"natural {v} ({a.Bone.ToLowerInvariant()}, {CombatMath.FlagNames(a.Flags)})", a.Min, a.Max, a.Flags, a.Special);
            }
            if (choice[0] == 'c') return v >= 0 && v < Casts.Length ? Casts[v] with { Label = $"{Casts[v].Label} ({CombatMath.FlagNames(Casts[v].Flags)})" } : null;
            if (choice[0] == 's')
            {
                if (t.WeaponOf(v) is not Weapon shield || !shield.IsShield || t.AttackModeOf(v, 5, 3) is not AttackMode bash) return null;
                return new Attack($"bash with {typeNames?.Invoke(v) ?? "type " + v} ({CombatMath.FlagNames(bash.Flags)})", shield.Min, shield.Max, bash.Flags, bash.Special);
            }
            if (choice[0] == 'u' && v >= 0 && v <= 2)
            {
                int str = attacker?.Strength ?? 0;
                if (str < 0 || str > 100) str = 0;
                int d = UnarmedDamage(v, str);
                var row = t.NaturalAttacks()[v];
                return new Attack($"{Blows[v]} (unarmed, strength {str})", d, d, row.Flags, 0);
            }
            if (choice[0] == 'w' && t.WeaponOf(v) is Weapon w && !w.IsShield && !w.IsLight)
            {
                var m = t.AttackModeOf(w.Type, w.Class, 0);
                string name = typeNames?.Invoke(w.Type) ?? "type " + w.Type;
                return new Attack($"{name} ({CombatMath.FlagNames(m?.Flags ?? 0)})", w.Min, w.Max, m?.Flags ?? 0, m?.Special ?? 0);
            }
            return null;
        }

        public static string Describe(string choice) => choice switch { "none" => "never attacks", "" or null => "attack not known", _ => choice };

        /// <summary>Every choice there is: never attacks, unarmed blows, the natural rows, then the weapons (not shields or lights).</summary>
        public static List<(string Choice, string Label)> All(CombatTables t, Func<int, string> typeNames)
        {
            var list = new List<(string, string)> { ("none", "never attacks") };
            for (int i = 0; i < 3; i++) list.Add(($"u:{i}", $"unarmed {Blows[i]} (from its strength)"));
            foreach (var a in t.NaturalAttacks())
                if (a.Max > 0 && a.Index > 2) list.Add(($"n:{a.Index}", $"natural {a.Index}: {a.Min}-{a.Max} {CombatMath.FlagNames(a.Flags)} ({a.Bone.ToLowerInvariant()})"));
            for (int i = 0; i < Casts.Length; i++) list.Add(($"c:{i}", $"{Casts[i].Label}: {Casts[i].Min}-{Casts[i].Max} {CombatMath.FlagNames(Casts[i].Flags)}"));
            var seen = new HashSet<int>();
            foreach (var w in t.Weapons())
                if (!w.IsShield && !w.IsLight && w.Max > 0 && seen.Add(w.Type))
                    list.Add(($"w:{w.Type}", $"{typeNames?.Invoke(w.Type) ?? "type " + w.Type}: {w.Min}-{w.Max}"));
            foreach (var w in t.Weapons())
                if (w.IsShield && w.Max > 0 && seen.Add(w.Type))
                    list.Add(($"s:{w.Type}", $"bash with {typeNames?.Invoke(w.Type) ?? "type " + w.Type}: {w.Min}-{w.Max}"));
            return list;
        }
    }
}
