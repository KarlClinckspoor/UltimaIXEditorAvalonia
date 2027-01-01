using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    public sealed partial class MapEditor
    {
        /// <summary>Why no object may become this type here; null when it may.</summary>
        public string WhyNotReplaceBy(int type)
        {
            if (Types != null && (type < 1 || type >= Types.Loaded)) return $"The game has no type {type}: the last one is {Types.Loaded - 1}.";
            return WhyOneBody(Characters, type);
        }

        /// <summary>Whether an object can become another type: not the Avatar, a person the game keeps, or one that NPC.FLX points at.</summary>
        public bool CanReplace(MapObject o) =>
            !o.Removed && o.Map != null && (o.Map == Fixed || o.Map == Nonfixed) && o.Map.CanLeaveChunk(o)
            && (o.Map.Kind == ObjectFileKind.Fixed || o.Type != 0 && WhyOneBody(Characters, o.Type) == null);

        /// <summary>
        /// Makes objects another type, each in its place: turn, size, link number, properties and what is inside stay, groups too. Whether
        /// it is solid and the like goes with the new type; what is hidden until later stays so. One undo step. Returns how many changed.
        /// </summary>
        public int ReplaceType(IEnumerable<MapObject> objects, int type)
        {
            if (WhyNotReplaceBy(type) is string why) throw new InvalidOperationException(why);
            var list = objects.Distinct().Where(o => o.Type != type && CanReplace(o)).ToList();
            if (list.Count == 0) return 0;
            int steps = undo.Count;
            var was = undo.LastOrDefault();
            foreach (var map in list.Select(o => o.Map).Distinct().ToList())
            {
                var like = TemplateFor(map.Kind, type);
                uint flags = BitConverter.ToUInt32(like, 0x14) & 0x1FFFFF;
                int model = map.Kind != ObjectFileKind.Nonfixed ? 0 : Types?[type].DefaultModel is > 0 and int usual ? usual : BitConverter.ToUInt16(like, 0x18);
                Apply(map, "replace type", () =>
                {
                    foreach (var o in list.Where(o => o.Map == map))
                        map.SetType(o, type, flags & ~StandingGround.AbsentFlags | o.Flags & StandingGround.AbsentFlags, model);
                    return 0;
                });
            }
            if (undo.Count > steps + 1)
            {
                var parts = undo.Skip(steps).ToList();
                undo.RemoveRange(steps, parts.Count);
                undo.Add(new Step { Description = "replace type", Parts = parts });
            }
            return list.Count;
        }

        /// <summary>What is worth knowing before a type takes another's place; null for nothing.</summary>
        /// <param name="library">For the open ends; null: they are not compared.</param>
        public static string ReplaceWarning(PieceLibrary library, int from, int to)
        {
            if (from == to) return null;
            if (TypeCatalog.HelperName(from) is string helper) return $"{from} is a {helper}, which does its work unseen. With another type that work ends.";
            if (library == null) return null;
            var (a, b) = (library.EndsOf(from), library.EndsOf(to));
            bool Same(PieceEnd x, PieceEnd y) => x.Fits(y) && Vector3.Distance(x.Place, y.Place) <= 6 && MathF.Abs(KitBuilding.Wrap(x.Direction - y.Direction)) <= 3;
            if (!a.Any(PieceLibrary.IsPassageEnd)) return null;
            if (a.Count == b.Count && a.All(x => b.Any(y => Same(x, y)))) return null;
            return b.Count == 0 ? $"{from} has open ends for tunnels or corridors and {to} has none: what is joined to it would end at nothing."
                 : $"{to} has other open ends than {from}: what is joined to it may come apart.";
        }
    }
}
