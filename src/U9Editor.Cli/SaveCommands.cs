using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using U9.Formats.Saves;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>Saved games: look at one, change numbers and flags, repair, move the Avatar. The file read is never written.</summary>
    static class SaveCommands
    {
        const float Point = 128;       // object units to a point of the ground, as the editor counts
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static readonly (string Key, WeaponSkill Skill)[] Skills =
        {
            ("barehands", WeaponSkill.BareHands), ("onehanded", WeaponSkill.OneHanded), ("twohanded", WeaponSkill.TwoHanded),
            ("staff", WeaponSkill.Staff), ("bow", WeaponSkill.Bow),
        };

        public static int Info(string path, string gamedata)
        {
            var g = Open(path, gamedata);
            var a = g.Character(0);
            var (x, y, z) = g.Place;
            Console.WriteLine($"name         {(g.Name.Length == 0 ? g.Description : g.Name + (g.Description.Length > 0 ? $" ({g.Description})" : ""))}");
            Console.WriteLine(string.Create(Inv, $"place        map {g.Map}, x {x / Point:0.0}, row {y / Point:0.0}, z {z}"));
            Console.WriteLine($"health       {a.Health} of {a.MaxHealth}");
            Console.WriteLine($"mana         {a.Mana} of {a.MaxMana}");
            Console.WriteLine($"attributes   strength {a.Strength}, dexterity {a.Dexterity}, intelligence {a.Intelligence}");
            Console.WriteLine("skills       " + string.Join(", ", Skills.Select(s => $"{s.Key} {a.Skill(s.Skill)}")));
            Console.WriteLine("spells       " + string.Join(", ", Enumerable.Range(1, 47).Where(a.KnowsSpell).Select(U9.Formats.Combat.Spells.Say)));
            Console.WriteLine("story flags  " + string.Join(" ", Enumerable.Range(0, 1024).Where(n => g.GetFlag(n) != 0).Select(n => g.GetFlag(n) == 1 ? $"{n}" : $"{n}={g.GetFlag(n)}")));
            Console.WriteLine("maps         " + string.Join(" ", g.Maps));
            if (g.DamagedMaps() is { Count: > 0 } bad) { Console.WriteLine($"damaged      the objects of map {string.Join(", ", bad)} cannot be read; faults were not looked for"); return 1; }
            var faults = g.Faults();
            Console.WriteLine(faults.Count == 0 ? "faults       none known" : "faults       " + string.Join(Environment.NewLine + "             ", faults.Select(f => $"{f}: {Describe(g, f)}")));
            return 0;
        }

        /// <summary>A saved game with the game's animations, from the folder given or the one its savegame folder is in.</summary>
        static SavedGame Open(string path, string gamedata)
        {
            var g = SavedGame.Load(path);
            string root = gamedata ?? Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(path)));
            if (SaveFiles.Attach(g, root)) return g;
            if (gamedata != null) throw new FileNotFoundException($"static/anim.flx is not in {gamedata}.");
            Console.WriteLine("(Blows about to land are not looked for: add --game <gamedata>, the game's folder.)");
            return g;
        }

        static string Describe(SavedGame g, SaveFault f) =>
            SaveFiles.Describe(g, f) + (SavedGame.OnlyWhenNamed(f) ? $"; to repair it, name {f}" : "");

        /// <param name="only">The faults to take out, by the names save-info gives them; none for all.</param>
        public static int Repair(string input, string output, IReadOnlyList<string> only, string gamedata)
        {
            var g = Open(input, gamedata);
            var faults = g.Faults();
            if (only.Count > 0)
            {
                foreach (string n in only)
                    if (!faults.Any(f => f.ToString().Equals(n, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"The saved game has no fault named '{n}'; save-info lists them.");
                faults = faults.Where(f => only.Contains(f.ToString(), StringComparer.OrdinalIgnoreCase)).ToList();
            }
            else
            {
                foreach (var f in faults.Where(SavedGame.OnlyWhenNamed)) Console.WriteLine("not changed: " + Describe(g, f));
                faults = faults.Where(f => !SavedGame.OnlyWhenNamed(f)).ToList();
            }
            if (faults.Count == 0) { Console.WriteLine("Nothing to repair; nothing was written."); return 0; }
            var what = faults.Select(f => "repaired: " + SaveFiles.Describe(g, f)).ToList();
            var notes = SaveFiles.Repair(g, faults);
            foreach (string line in what.Concat(notes)) Console.WriteLine(line);
            return Write(g, output);
        }

        public static int Set(string input, string output, IReadOnlyList<string> changes)
        {
            var g = SavedGame.Load(input);
            var a = g.Character(0);
            // the largest values first: they fill up the present ones
            foreach (string c in changes.OrderBy(c => c.StartsWith("max", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                int eq = c.IndexOf('=');
                if (eq < 1 || !int.TryParse(c.AsSpan(eq + 1), NumberStyles.Integer, Inv, out int v)) throw new ArgumentException($"'{c}' is not name=number.");
                string key = c[..eq].ToLowerInvariant();
                int number = 0, colon = key.IndexOf(':');
                if (colon > 0)
                {
                    if (!int.TryParse(key.AsSpan(colon + 1), NumberStyles.Integer, Inv, out number)) throw new ArgumentException($"'{c}': a number belongs behind the colon.");
                    key = key[..colon];
                }
                if (colon > 0 != key is "flag" or "spell") throw new ArgumentException($"'{c}' is not known; flags and spells are written flag:480=1 and spell:12=1.");
                switch (key)
                {
                    case "health": a.SetHealth(v); break;
                    case "maxhealth": a.SetMaxHealth(v); break;
                    case "mana": a.SetMana(v); break;
                    case "maxmana": a.SetMaxMana(v); break;
                    case "strength": a.Strength = v; break;
                    case "dexterity": a.Dexterity = v; break;
                    case "intelligence": a.Intelligence = v; break;
                    case "flag": g.SetFlag(number, v); break;
                    case "spell": a.SetSpell(number, v is 0 or 1 ? v == 1 : throw new ArgumentException($"'{c}': 1 for known, 0 for not known.")); break;
                    default:
                        int s = Array.FindIndex(Skills, k => k.Key == key);
                        if (s < 0) throw new ArgumentException($"'{key}' is not known.");
                        a.SetSkill(Skills[s].Skill, v);
                        break;
                }
            }
            return Write(g, output);
        }

        /// <summary>
        /// Puts the Avatar elsewhere. On another map that is the arrival of a door, the nearest to the place asked for: a door
        /// of the game that leads there is put where the Avatar stands, and the game changes the map itself at their first step.
        /// </summary>
        public static int Move(string gamedata, string input, string output, string[] to)
        {
            var g = SavedGame.Load(input);
            int map = int.Parse(to[0], Inv);
            float px = float.Parse(to[1], Inv), row = float.Parse(to[2], Inv);
            if (map == g.Map)
            {
                if (to.Length < 4) throw new ArgumentException("On the same map a height is needed too.");
                g.MoveAvatar((int)MathF.Round(px * Point), (int)MathF.Round(row * Point), int.Parse(to[3], Inv));
                return Write(g, output);
            }

            var at = SaveDoors.SendTo(g, gamedata, map, px, row);
            Console.WriteLine(string.Create(Inv, $"Load it and take a step: the game then takes the Avatar to map {map}, x {at.PointX:0.0}, row {at.PointRow:0.0}, the arrival nearest to the place asked for. Save there and run save-repair on that saved game, which takes the used door away. Then save-move can go anywhere else on that map."));
            return Write(g, output);
        }

        static int Write(SavedGame g, string output)
        {
            var bytes = g.ToBytes();
            SavedGame.Read(bytes);              // what is written can be read again
            U9.Formats.SafeFile.WriteNew(output, bytes);      // never over another file
            Console.WriteLine($"written: {output}");
            // where a record lies in the file decides it, so a change elsewhere can bring it about
            if (g.PoisonStopsLoading) Console.WriteLine("The game cannot load this file as it is: take out the fault PoisonEdge with save-repair.");
            return 0;
        }
    }
}
