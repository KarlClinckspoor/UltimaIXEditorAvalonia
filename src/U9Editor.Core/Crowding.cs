using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Where a map holds more than the running game has room for. A cell of 8 x 8 points has 2,045 places for objects (0x572CD0), which also
    /// what comes in during play needs, and the game does not test for the end. Of creatures made from a kind, 159 can live at once; the
    /// next ones get no brain and stand still (0x4F29D0). The fullest shipped cell has 267 objects, and at most 84 creatures and generators are as close as counted here.
    /// </summary>
    public static class Crowding
    {
        public const int MostObjects = 1800, MostCreatures = 159;
        /// <summary>Creatures are counted together this many cells to each side.</summary>
        const int Near = 4;
        const int Cell = 1024;

        public static IReadOnlyList<string> Of(IEnumerable<MapObject> objects, NpcTable npcs) => Places(objects, npcs).Select(p => p.Text).ToList();

        /// <summary>The crowded places (their middle, in points), and what is wrong there.</summary>
        public static List<(float X, float Row, string Text)> Places(IEnumerable<MapObject> objects, NpcTable npcs)
        {
            var all = new Dictionary<(int X, int Y), int>();
            var living = new Dictionary<(int X, int Y), int>();
            foreach (var o in objects)
            {
                if (o.Removed) continue;
                var at = (o.MapX / Cell, o.MapY / Cell);
                all[at] = all.GetValueOrDefault(at) + 1;
                if (o.Map.Kind == ObjectFileKind.Nonfixed && (o.Type == Spawns.GeneratorType || npcs != null && o.Type > 0 && o.Type < npcs.Count && npcs[o.Type].IsTemplate))
                    living[at] = living.GetValueOrDefault(at) + 1;
            }
            var said = all.Where(c => c.Value > MostObjects).OrderByDescending(c => c.Value).Take(3)
                .Select(c => (c.Key.X * 8 + 4f, c.Key.Y * 8 + 4f, $"{c.Value} objects in the 8 x 8 points from ({c.Key.X * 8}, {c.Key.Y * 8}): the game has room for 2,045 with what comes in during play, and may crash")).ToList();
            int most = 0;
            (int X, int Y) where = default;
            foreach (var c in living.Keys)
            {
                int n = 0;
                for (int y = c.Y - Near; y <= c.Y + Near; y++) for (int x = c.X - Near; x <= c.X + Near; x++) n += living.GetValueOrDefault((x, y));
                if (n > most) (most, where) = (n, c);
            }
            if (most > MostCreatures) said.Add((where.X * 8 + 4, where.Y * 8 + 4, $"{most} creatures and generators around ({where.X * 8 + 4}, {where.Y * 8 + 4}): only {MostCreatures} can live at once, more stand still"));
            return said;
        }
    }
}
