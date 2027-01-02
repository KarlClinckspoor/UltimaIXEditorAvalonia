using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Objects;

namespace U9.Formats.Saves
{
    public sealed partial class SavedGame
    {
        /// <summary>The size of the zone in object units and "the Avatar only": no zone of the game has it, so it is found again.</summary>
        const uint DoorArea = 231u << 24 | 211u << 16 | 201u << 8 | 1u << 2 | 1u;

        /// <summary>
        /// Puts a trigger zone where the Avatar stands: at the first step after loading, the game runs the zone's script
        /// and changes the map. The zone is a copy of one that leads there, so the game's files stay as they are. It stays on
        /// the old map, where it would take the Avatar away again: <see cref="SaveFault.UsedDoor"/>.
        /// </summary>
        /// <param name="record">The object record of the zone to copy.</param>
        /// <param name="segment">Its properties, which name the script.</param>
        /// <param name="link">The link number of the copy when its script finds the arrival by it, else 0.</param>
        /// <param name="marker">The record of a marker (type 1134) when the script keeps the distance to a marker on this map: the game crashes without that one.</param>
        /// <param name="markerLink">The link number of that marker, one less than the arrival's.</param>
        public void LeaveThrough(byte[] record, byte[] segment, int link, byte[] marker = null, int markerLink = 0)
        {
            var seg = new PropertySegment(segment);
            int area = Array.IndexOf(seg.Ids, PropertySegment.TriggerArea);
            if (area < 0) throw new ArgumentException("The zone has no size.", nameof(segment));
            segment = (byte[])segment.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(segment.AsSpan(4 + 4 * area), DoorArea);
            EndFlight();
            var (x, y, z) = Place;
            var here = ObjectMap.Read((byte[])maps[Map].Clone(), ObjectFileKind.Nonfixed);
            RemoveDoors(here);
            if (marker != null)
            {
                foreach (var o in here.Objects.Where(o => o.Type == 1134 && o.Link == markerLink))
                    throw new InvalidOperationException("The way there needs a marker with a number that is in use on the Avatar's map; ask for a place near another arrival.");
                here.SetLink(here.Add(marker, null, x, y, z), markerLink);
            }
            var zone = here.Add(record, segment, x, y, Math.Max(0, z - 20));
            if (link == 0)
            {
                // without a link number the game does not run the script; this one is nobody else's
                var taken = here.Objects.Select(o => o.Link).ToHashSet();
                link = Enumerable.Range(1, 0x7FFF).Reverse().First(n => !taken.Contains(n));
            }
            here.SetLink(zone, link);
            maps[Map] = here.ToBytes();
        }

        static List<MapObject> Doors(ObjectMap map) =>
            map.Objects.Where(o => o.Type == 1111 && map.PropertiesOf(o).Any(p => p.Id == PropertySegment.TriggerArea && unchecked((uint)p.Offset32) == DoorArea)).ToList();

        /// <summary>Takes out the doors, and with each the marker <see cref="LeaveThrough"/> put at the very same place, 20 units above it.</summary>
        static void RemoveDoors(ObjectMap map)
        {
            foreach (var door in Doors(map))
            {
                foreach (var m in map.Objects.Where(o => o.Type == 1134 && o.MapX == door.MapX && o.MapY == door.MapY && Math.Max(0, o.Z - 20) == door.Z).ToList()) map.Remove(m);
                map.Remove(door);
            }
        }

        /// <summary>The maps where a door of <see cref="LeaveThrough"/> is that the Avatar has gone through.</summary>
        List<int> UsedDoors() => maps.Where(m => m.Key != Map && Doors(ObjectMap.Read(m.Value, ObjectFileKind.Nonfixed)).Count > 0).Select(m => m.Key).ToList();

        bool HasWaitingDoor => maps.TryGetValue(Map, out var here) && Doors(ObjectMap.Read(here, ObjectFileKind.Nonfixed)).Count > 0;

        void RemoveWaitingDoor()
        {
            if (!HasWaitingDoor) return;
            var map = ObjectMap.Read((byte[])maps[Map].Clone(), ObjectFileKind.Nonfixed);
            RemoveDoors(map);
            maps[Map] = map.ToBytes();
        }

        void RemoveUsedDoors()
        {
            foreach (int m in UsedDoors())
            {
                var map = ObjectMap.Read((byte[])maps[m].Clone(), ObjectFileKind.Nonfixed);
                RemoveDoors(map);
                maps[m] = map.ToBytes();
            }
        }
    }
}
