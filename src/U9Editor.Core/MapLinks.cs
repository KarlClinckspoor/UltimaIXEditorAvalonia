using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>Where a map change lands: an object in the destination map.</summary>
    public sealed class LinkArrival
    {
        public double PointX { get; init; }
        public double PointRow { get; init; }
        public double TerrainHeight { get; init; }
        public int Type { get; init; }
        /// <summary>The arrival object in the destination map's nonfixed file.</summary>
        public MapObject Object { get; init; }
    }

    /// <summary>One map change: a trigger zone object and where its trigger sends the player.</summary>
    public sealed class MapLink
    {
        public int SourceMap { get; init; }
        public MapObject Zone { get; init; }
        public int TriggerSlot { get; init; }
        public string Ops { get; init; }
        /// <summary>Which op of the script changes the map.</summary>
        public int OpIndex { get; init; }
        /// <summary>The script's link when it gets there.</summary>
        public int LinkBefore { get; init; }
        public int DestinationMap { get; init; }
        public int DestinationLink { get; init; }
        /// <summary>The op's A, a marker type in most shipped scripts. The game does not read it.</summary>
        public int MarkerType { get; init; }
        /// <summary>
        /// High byte of the change-map op's B: 0x01 the teleport effect, 0x40 running processes go on, 0x80
        /// <see cref="KeepOffset"/>.
        /// </summary>
        public int Flags { get; init; }
        /// <summary>
        /// The Avatar arrives as far from the arrival as they stood from a marker (type 1134) on the map they leave, whose
        /// link number is one below the arrival's. Without that marker the game crashes.
        /// </summary>
        public const int KeepOffset = 0x80;
        /// <summary>The type of an arrival marker.</summary>
        public const int ArrivalType = 1134;
        public List<LinkArrival> Arrivals { get; init; } = new List<LinkArrival>();
        public bool Resolved => Arrivals.Count > 0;
        public LinkArrival Arrival => Arrivals.FirstOrDefault();
    }

    /// <summary>
    /// Finds the map changes on a map. A map change is a nonfixed object (usually type 1111, invisible) whose
    /// property segment names a TRIGGERS.FLX script; a change-map op (0x1F) in that script sends the player to the
    /// first marker (type 1134) in the destination map with the script's link at that point plus the op's offset. The
    /// script's link starts as the zone's own; op 0x11 sets it, 0x12 adds to it. Resolves 586 of the 603 map changes in
    /// the shipped maps.
    /// </summary>
    public sealed class MapLinks
    {
        readonly TriggerScripts scripts;
        readonly Func<int, ObjectMap> loadNonfixed;
        readonly Dictionary<int, ObjectMap> cache = new Dictionary<int, ObjectMap>();

        /// <param name="loadNonfixed">Loads runtime/nonfixed.N, null when the map has none.</param>
        public MapLinks(TriggerScripts scripts, Func<int, ObjectMap> loadNonfixed)
        {
            this.scripts = scripts;
            this.loadNonfixed = loadNonfixed;
        }

        ObjectMap Nonfixed(int map)
        {
            if (!cache.TryGetValue(map, out var m)) cache[map] = m = loadNonfixed(map);
            return m;
        }

        /// <summary>Uses an already loaded nonfixed map instead of reading it again.</summary>
        public void Remember(int map, ObjectMap nonfixed) => cache[map] = nonfixed;

        /// <summary>The script's link after an op, from what it was before.</summary>
        public static int After(TriggerOp op, int link) => op.Command switch
        {
            TriggerOp.SetLink => op.B,
            TriggerOp.AddLink => op.B < 0x8000 ? link + op.B : link - (op.B & 0x7FFF),
            _ => link,
        };

        public List<MapLink> From(int map)
        {
            var list = new List<MapLink>();
            var objects = Nonfixed(map);
            if (objects == null) return list;
            foreach (var zone in objects.Objects)
            {
                var props = zone.Properties;
                if (props == null) continue;
                foreach (int slot in props.TriggerSlots())
                {
                    var ops = scripts[slot];
                    int current = zone.Link;
                    for (int i = 0; i < ops.Length; i++)
                    {
                        var op = ops[i];
                        current = After(op, current);
                        if (op.Command != TriggerOp.ChangeMap) continue;
                        int dest = op.B & 0xFF;
                        if (dest == 0) dest = map;
                        int link = (current + op.LinkOffset) & 0xFFFF;
                        var arrivals = new List<LinkArrival>();
                        var target = Nonfixed(dest);
                        if (target != null)
                            foreach (var t in target.Objects)
                                if (t.Link == link && t.Type == MapLink.ArrivalType)
                                    arrivals.Add(new LinkArrival { PointX = t.PointX, PointRow = t.PointRow, TerrainHeight = t.TerrainHeight, Type = t.Type, Object = t });
                        list.Add(new MapLink
                        {
                            SourceMap = map, Zone = zone, TriggerSlot = slot, OpIndex = i, LinkBefore = current & 0xFFFF, Ops = string.Join(" ", ops.Select(o => o.ToString())),
                            DestinationMap = dest, DestinationLink = link, MarkerType = op.A, Flags = op.B >> 8, Arrivals = arrivals,
                        });
                    }
                }
            }
            return list;
        }
    }
}
