using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using U9.Formats.Flx;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// What the game keeps out of sight and acts on: monster generators, the areas that fill themselves with creatures,
    /// and the reach of trigger zones and proximity sensors.
    /// </summary>
    public static class Spawns
    {
        public const int GeneratorType = 3803, ZoneType = 1111, DetectorType = 5608, SensorType = 5113;

        /// <summary>The type each Creature Type number stands for (u9.exe, table 0x785BE4); 0 for none.</summary>
        static readonly int[] creatures =
        {
            0, 0, 193, 35, 187, 142, 184, 130, 326, 206, 220, 16, 217, 202, 210, 192, 34, 0, 186, 199, 45, 194, 28, 203, 242, 195, 198, 198, 47,
            183, 87, 304, 37, 209, 293, 85, 332, 15, 19, 50, 76, 44, 207, 302, 298, 46, 155, 300, 204, 205, 288, 0, 106, 158, 208, 185, 97, 160,
            74, 297, 144, 145, 66, 302,
        };

        /// <summary>The creatures a generator can make: the number it is told, and the type.</summary>
        public static System.Collections.Generic.IEnumerable<(int Row, int Type)> Creatures
        {
            get
            {
                var seen = new System.Collections.Generic.HashSet<int>();
                for (int i = 0; i < creatures.Length; i++) if (creatures[i] != 0 && seen.Add(creatures[i])) yield return (i, creatures[i]);
            }
        }

        static uint Prop(MapObject o, int id) => (uint)(o.Map.PropertiesOf(o).Find(p => p.Id == id)?.Offset32 ?? 0);

        /// <summary>
        /// A generator's settings (u9.exe 0x5E9A30): the creature's type (0: none), the chance in percent, how many of its
        /// kind may be within 1900 units, and the link number the creature gets. It tries once each time its part of the
        /// map is loaded, and only without object flag 0x4000.
        /// </summary>
        public static (int Creature, int Chance, int Most, int Link) GeneratorOf(MapObject o)
        {
            uint kind = Prop(o, 0x80);
            return (kind < creatures.Length ? creatures[kind] : 0, (int)Prop(o, 0x81), (int)Prop(o, 0x82), (int)Prop(o, 0x83));
        }

        /// <summary>
        /// The box of a trigger zone or detector in object units: width and depth around its place, height upwards (Trigger
        /// Area, 0x40; u9.exe 0x4CBD80). Who: 0 everything, 1 and 2 the Avatar, 3 things with the zone's link.
        /// </summary>
        public static (int Width, int Depth, int Height, int Who) ZoneOf(MapObject o)
        {
            uint v = Prop(o, 0x40);
            int unit = (int)(v >> 2 & 0x3F);
            return (Math.Max(2, (int)(v >> 8 & 0xFF) * unit), Math.Max(2, (int)(v >> 16 & 0xFF) * unit), Math.Max(1, (int)(v >> 24) * unit), (int)(v & 3));
        }

        /// <summary>How near the Avatar sets a proximity sensor off, and how far resets it, in object units (0x3D; 0x636330).</summary>
        public static (int Near, int Far) SensorOf(MapObject o)
        {
            uint v = Prop(o, 0x3D);
            return ((int)(v & 0xFFF), (int)(v >> 16 & 0xFFF));
        }

        /// <summary>
        /// A place where creatures appear at random as its parts are loaded (areas.flx; u9.exe 0x4135E0, 0x413660). Chance
        /// is as stored: the try succeeds one percent more often. Boxes are in object units.
        /// </summary>
        public sealed record Area(int Number, int Map, int Chance, List<(int Type, int Weight)> Creatures, List<(int X0, int Y0, int X1, int Y1)> Boxes);

        /// <summary>The areas of areas.flx that make creatures: its records of kind 2 and 3.</summary>
        public static List<Area> AreasOf(FlxArchive areas)
        {
            var list = new List<Area>();
            for (int i = 0; i < areas.Count; i++)
            {
                var r = areas.Read(i);
                if (r == null || r.Length < 102) continue;
                int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at));
                int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(at));
                if (I32(0x14) is not (2 or 3)) continue;
                int count = I32(0x20), boxes = I32(98);
                if (count < 0 || count > 15 || boxes < 0 || 102 + boxes * 24L > r.Length) continue;
                var a = new Area(I32(4), I32(94), I32(0x18), new(), new());
                for (int k = 0; k < count; k++) a.Creatures.Add((U16(0x24 + k * 4), U16(0x26 + k * 4)));
                for (int k = 0; k < boxes; k++)
                {
                    int at = 102 + k * 24, x0 = I32(at), y0 = I32(at + 4), x1 = I32(at + 12), y1 = I32(at + 16);
                    a.Boxes.Add((Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1)));
                }
                list.Add(a);
            }
            return list;
        }
    }
}
