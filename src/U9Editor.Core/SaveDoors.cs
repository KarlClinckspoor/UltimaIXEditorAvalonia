using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;
using U9.Formats.Saves;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// Sends the Avatar of a saved game to another map: a copy of a trigger zone that leads there is put where they stand, and the
    /// game changes the map itself at their first step. The scripts are the game's own, so its files stay as they are.
    /// </summary>
    public static class SaveDoors
    {
        const int ZoneType = 1111, MarkerType = 1134, KeepOffset = 0x8000, HighestLink = 65000;

        /// <summary>Puts the door there and returns the arrival, the one nearest to a place in points.</summary>
        public static MapObject SendTo(SavedGame game, string gamedata, int map, double pointX, double pointRow)
        {
            if (map == game.Map) throw new InvalidOperationException("The Avatar is on that map already.");
            var scripts = TriggerScripts.Load(GamePaths.Find(gamedata, "static/TRIGGERS.FLX") ?? throw new FileNotFoundException($"static/TRIGGERS.FLX is not in {gamedata}."));
            ObjectMap Shipped(int n) => GamePaths.Find(gamedata, $"runtime/nonfixed.{n}") is { } f ? ObjectMap.Load(f, ObjectFileKind.Nonfixed) : null;
            var there = Shipped(map) ?? throw new InvalidOperationException($"There is no map {map} in {gamedata}.");
            var arrivals = there.Objects.Where(o => o.Type == MarkerType && o.Link != 0).GroupBy(o => o.Link).Where(g => g.Count() == 1).Select(g => g.Single()).ToList();

            var found = new List<(MapObject Zone, MapObject Arrival, int Link, bool Keep)>();
            var seen = new HashSet<int>();
            foreach (int from in Enumerable.Range(1, 255))
                foreach (var zone in Shipped(from)?.Objects ?? Enumerable.Empty<MapObject>())
                {
                    if (zone.Type != ZoneType || zone.Properties == null) continue;
                    if (!zone.Properties.Ids.Contains(PropertySegment.TriggerArea)) continue;
                    var slots = zone.Properties.TriggerSlots().ToArray();       // on entering, on leaving
                    if (slots.Length != 2 || slots[0] == 0 || slots[1] != 0 || !seen.Add(slots[0])) continue;
                    // only scripts that do nothing but change the map
                    var ops = scripts[slots[0]].Where(o => o.Command != TriggerOp.End).ToArray();
                    if (ops.Length is < 1 or > 2 || ops[^1].Command != TriggerOp.ChangeMap || (ops[^1].B & 0xFF) != map || ops[^1].A is not (0 or MarkerType)) continue;
                    if (ops.Length == 2 && ops[0].Command != TriggerOp.SetLink) continue;
                    bool keep = (ops[^1].B & KeepOffset) != 0;
                    foreach (var a in arrivals)
                    {
                        // without a number in the script the zone's own link says where it leads, and the copy can have any
                        int link = ops.Length == 1 ? a.Link - ops[0].LinkOffset : 0;
                        if (ops.Length == 1 ? link is > 0 and < HighestLink : a.Link == ((ops[0].B + ops[0].LinkOffset) & 0xFFFF)) found.Add((zone, a, link, keep));
                    }
                }
            if (found.Count == 0) throw new InvalidOperationException($"No door of the game leads to map {map} without conditions, so the Avatar cannot be sent there.");
            double Far(MapObject o) => Math.Pow(o.PointX - pointX, 2) + Math.Pow(o.PointRow - pointRow, 2);
            // one that puts the Avatar right on the arrival, when there is one
            var best = found.OrderBy(d => Far(d.Arrival)).ThenBy(d => d.Keep).First();
            var tree = best.Zone.Map.TreeOf(best.Zone);
            var marker = arrivals[0].Map.TreeOf(arrivals[0]).Record;
            game.LeaveThrough(MapEditor.Awake(tree.Record), tree.Segments[0], best.Link, best.Keep ? marker : null, best.Arrival.Link - 1);
            return best.Arrival;
        }
    }
}
