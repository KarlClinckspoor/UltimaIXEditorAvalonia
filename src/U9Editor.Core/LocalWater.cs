using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;

namespace U9Editor.Core
{
    /// <summary>
    /// The water around a map's "Water" objects (usecode 3030), as the game works it out (u9.exe 0x570480): each block
    /// of 8 x 8 points has its own water heights, which start at the map's water level and are pulled towards the
    /// objects within 4 points. An object with bit 15 of its link number set also fills a whole rectangle at its own
    /// height: the block it is in, or what its Water Area property (0x60) says, four bytes of points west, east, south
    /// and north of it. The link number's other bits: 0-11 the waves' height, 12 always drawn, 13-14 the liquid.
    /// <para>The game draws a block's water when some of its ground is below it, or when it is marked always drawn.</para>
    /// </summary>
    public static class LocalWater
    {
        public const int Usecode = 3030, BlockPoints = 8, BlockUnits = 1024;
        const int WaterArea = 0x60;

        /// <param name="Kind">0 water without a sound of its own, 1 sludge (swamp sound), 2 lava, 3 water with the sound of a river.</param>
        /// <param name="Heights">Object units (4 x a point height), 8 rows of 8 points from the block's south-west one.</param>
        public sealed record Block(int X, int Y, int Kind, bool Always, short[] Heights)
        {
            /// <summary>How high the waves are at each point, in object units.</summary>
            public float[] Waves { get; init; }
        }

        /// <summary>The water's height at a place, both in object units; worked out when first asked for.</summary>
        public static Func<int, int, int> HeightOf(TerrainMap terrain, ObjectMap nonfixed, TypeTable types)
        {
            var blocks = new Lazy<Dictionary<(int, int), Block>>(() => Of(terrain, nonfixed, types).ToDictionary(b => (b.X, b.Y)));
            return (x, y) => x >= 0 && y >= 0 && blocks.Value.TryGetValue((x / BlockUnits, y / BlockUnits), out var b)
                ? b.Heights[y % BlockUnits / 128 * BlockPoints + x % BlockUnits / 128] : terrain.WaterLevel;
        }

        /// <summary>The same with the waves: a pattern of 8 by 8 points that does not move, which the game counts as depth.</summary>
        public static Func<int, int, int> WavyHeightOf(TerrainMap terrain, ObjectMap nonfixed, TypeTable types)
        {
            var blocks = new Lazy<Dictionary<(int, int), Block>>(() => Of(terrain, nonfixed, types).ToDictionary(b => (b.X, b.Y)));
            return (x, y) =>
            {
                int tx = x / 128, ty = y / 128;
                var b = x >= 0 && y >= 0 ? blocks.Value.GetValueOrDefault((x / BlockUnits, y / BlockUnits)) : null;
                int k = ty % BlockPoints * BlockPoints + tx % BlockPoints;
                float wave = b?.Waves[k] ?? terrain.WaveAmplitude;
                return (int)MathF.Round((b?.Heights[k] ?? terrain.WaterLevel) + wave * (MathF.Sin(MathF.PI / 4 * tx) + MathF.Sin(MathF.PI / 4 * ty)) / 2);
            };
        }

        /// <summary>The blocks some water object changes, row by row.</summary>
        public static List<Block> Of(TerrainMap terrain, ObjectMap nonfixed, TypeTable types)
        {
            var blocks = new List<Block>();
            var cells = (nonfixed?.Objects ?? new List<MapObject>())
                .Where(o => types[o.Type].Usecode == Usecode && (o.Flags & 0x40100) != 0x40100)
                .GroupBy(o => (X: o.MapX / BlockUnits, Y: o.MapY / BlockUnits)).ToDictionary(g => g.Key, g => g.ToList());
            if (cells.Count == 0) return blocks;
            for (int by = 0; by < terrain.Height / BlockPoints; by++)
                for (int bx = 0; bx < terrain.Width / BlockPoints; bx++)
                    if (BlockAt(bx, by) is Block b) blocks.Add(b);
            return blocks;

            Block BlockAt(int bx, int by)
            {
                var h = new float[64];
                var near = new float[64];
                var wave = new float[64];
                var filled = new bool[64];
                Array.Fill(near, 512f);
                bool touched = false, always = false;
                int kind = 0;
                for (int cy = by - 1; cy <= by + 1; cy++)
                    for (int cx = bx - 1; cx <= bx + 1; cx++)
                    {
                        if (!cells.TryGetValue((cx, cy), out var list)) continue;
                        foreach (var o in list)
                        {
                            int px = o.MapX - bx * BlockUnits, py = o.MapY - by * BlockUnits, z = (short)o.Z;
                            if (Math.Abs(px - 512) > 1024 || Math.Abs(py - 512) > 1024) continue;
                            int x0 = -4 - (int)(-0.5f - px / 128f), y0 = -4 - (int)(-0.5f - py / 128f);
                            for (int x = Math.Max(0, x0); x <= Math.Min(7, x0 + 8); x++)
                                for (int y = Math.Max(0, y0); y < Math.Min(8, y0 + 8); y++)
                                {
                                    int k = y * 8 + x;
                                    if (filled[k]) continue;
                                    touched = true;
                                    always |= (o.Link & 0x1000) != 0;
                                    float dz = z - terrain.WaterLevel, dw = (o.Link & 0xFFF) - terrain.WaveAmplitude, dx = px - x * 128, dy = py - y * 128, r = MathF.Sqrt(dx * dx + dy * dy);
                                    if (r == 0) { h[k] = dz; wave[k] = dw; near[k] = 0; continue; }
                                    h[k] += (dz - h[k]) * near[k] / (r + near[k]);
                                    wave[k] += (dw - wave[k]) * near[k] / (r + near[k]);
                                    near[k] = Math.Min(near[k], r);
                                }
                            kind = (o.Link >> 13) & 3;
                            if ((o.Link & 0x8000) == 0) continue;
                            int w = 0, e = 0, s = 0, n = 0;
                            if (px >= 0 && px < BlockUnits && py >= 0 && py < BlockUnits) e = n = 8;
                            uint area = (uint)(nonfixed.PropertiesOf(o).Find(p => p.Id == WaterArea)?.Offset32 ?? 0);
                            if (area != 0)
                            {
                                int x = o.MapX / 128 - bx * 8, y = o.MapY / 128 - by * 8;
                                w = Math.Clamp(x - (int)(area & 0xFF) + 1, 0, 8);
                                e = Math.Clamp(x + (int)((area >> 8) & 0xFF) + 1, 0, 8);
                                s = Math.Clamp(y - (int)((area >> 16) & 0xFF) + 1, 0, 8);
                                n = Math.Clamp(y + (int)(area >> 24) + 1, 0, 8);
                            }
                            for (int y = s; y < n; y++)
                                for (int x = w; x < e; x++) { h[y * 8 + x] = z; wave[y * 8 + x] = o.Link & 0xFFF; filled[y * 8 + x] = true; }
                        }
                    }
                if (!touched && kind == 0 && !filled.Contains(true)) return null;
                var heights = new short[64];
                for (int k = 0; k < 64; k++)
                    heights[k] = (short)Math.Clamp((int)MathF.Round(filled[k] ? h[k]
                        : h[k] * MathF.Sqrt(Math.Max(0, (512f - near[k]) / 512f)) + terrain.WaterLevel), short.MinValue, short.MaxValue);
                for (int k = 0; k < 64; k++)
                    if (!filled[k]) wave[k] = Math.Max(0, wave[k] * MathF.Sqrt(Math.Max(0, (512f - near[k]) / 512f)) + terrain.WaveAmplitude);
                return new Block(bx, by, kind, always, heights) { Waves = wave };
            }
        }
    }
}
