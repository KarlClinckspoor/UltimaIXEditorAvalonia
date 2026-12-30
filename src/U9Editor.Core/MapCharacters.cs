using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// A character where a new game puts it. The game keeps characters in files of their own (runtime/NPC.FLX says where,
    /// runtime/nonfixed.0 has the object), not among a map's objects, and brings them in when the map loads.
    /// </summary>
    public sealed record MapCharacter(int Npc, string Name, int MapX, int MapY, int Z, Quaternion Rotation, (int X, int Y, int Z) Scale, int Model, int Idle)
    {
        public Matrix4x4 Placement(MapSpace space) => ModelScene.Placement(MapX, MapY, Z, Rotation, space, Scale);
        public Vector3 World(MapSpace space) => new(MapX / 128f, MapSpace.WorldYFromObject(Z), space.WorldZ(MapY / 128f));

        /// <summary>Everybody whose home is on a map.</summary>
        /// <param name="objects">runtime/nonfixed.0.</param>
        public static List<MapCharacter> On(int map, NpcTable people, ObjectMap objects, TypeTable types)
        {
            var list = new List<MapCharacter>();
            if (people == null || objects == null) return list;
            var records = objects.Objects.GroupBy(o => o.FileOffset - objects.DataStart).ToDictionary(g => g.Key, g => g.First());
            for (int i = 1; i < people.Count; i++)
            {
                if (people.PlaceOf(i) is not { } p || p.Map != map || !records.TryGetValue(p.RecordOffset, out var o)) continue;
                var (x, y, z) = people.ScaleOf(i);
                var own = objects.ScaleOf(o);
                int model = o.Model >= 0 ? o.Model : types != null && o.Type < types.Count ? types[o.Type].DefaultModel : 0;
                list.Add(new MapCharacter(i, people[i].Name, p.MapX, p.MapY, p.Z, o.Rotation, (x * own.X / 100, y * own.Y / 100, z * own.Z / 100), model,
                                          NpcMotion.Of(people.ControllerOf(i), people.IsFemale(i)).Idle));
            }
            return list;
        }
    }
}
