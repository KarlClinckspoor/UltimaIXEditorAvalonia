using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>What a new, empty map is to be like. Heights are those of terrain points (4 object units each).</summary>
    public sealed record NewMapOptions(int Number, string Name, int Size = 256)
    {
        public int Ground { get; init; } = 256;
        public int Water { get; init; }
        public int Texture { get; init; } = Grass;
        /// <summary>No sky, and the fog of a dungeon.</summary>
        public bool Underground { get; init; }
        /// <summary>The number of the sound surroundings (terrain header +0x90, bits 2 to 8) for places that set none; 0 without.</summary>
        public int Echo { get; init; }
        /// <summary>The echo most of the shipped dungeons have, such as map 89.</summary>
        public const int DungeonEcho = 13;
        /// <summary>The ground texture of meadows (Britannia's most common one, 24, is its sea floor).</summary>
        public const int Grass = 8;
    }

    /// <summary>
    /// A map of its own: flat ground and no objects. The game finds a map by its number alone (static/terrain.N, static/fixed.N,
    /// runtime/nonfixed.N), so a number it does not use needs nothing else.
    /// </summary>
    public static class NewMap
    {
        public static readonly IReadOnlyList<int> Sizes = new[] { 64, 128, 256, 512, 1024 };

        static readonly string[] Files = { "static/terrain", "static/fixed", "runtime/nonfixed" };

        /// <summary>The numbers a new map can have: not one of the game's own, and no file of it there yet.</summary>
        public static List<int> FreeNumbers(string gameRoot)
        {
            var taken = Files.Select(f => f.Split('/')).SelectMany(p =>
            {
                string dir = Path.GetDirectoryName(GamePaths.PlaceFor(gameRoot, p[0] + "/x"));
                return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, p[1] + ".*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }) : Array.Empty<string>();
            }).Select(f => int.TryParse(Path.GetExtension(f).TrimStart('.'), out int n) ? n : -1).ToHashSet();
            return Enumerable.Range(1, GamePaths.LastMap).Where(n => !GamePaths.IsShippedMap(n) && !taken.Contains(n)).ToList();
        }

        /// <summary>Writes the three files; returns their paths. Never overwrites a file.</summary>
        public static List<string> Create(string gameRoot, NewMapOptions o)
        {
            if (!Sizes.Contains(o.Size)) throw new InvalidOperationException($"A map is {string.Join(", ", Sizes)} points wide.");
            if (string.IsNullOrWhiteSpace(o.Name)) throw new InvalidOperationException("Give the map a name.");
            if (o.Name.Length >= TerrainMap.NameSize || o.Name.Any(c => c is < ' ' or > '\xFF')) throw new InvalidOperationException("The name is too long or has letters the game does not know.");
            if (o.Ground is < 0 or > 4095) throw new InvalidOperationException("The ground's height is 0 to 4095.");
            if (o.Water is < 0 or > 4095) throw new InvalidOperationException("The water's height is 0 to 4095.");
            if (o.Texture is < 0 or > 1023) throw new InvalidOperationException("The ground's texture is 0 to 1023.");
            if (o.Echo is < 0 or > 127) throw new InvalidOperationException("The echo is a number from 0 to 127.");
            if (!FreeNumbers(gameRoot).Contains(o.Number)) throw new InvalidOperationException($"Map {o.Number} is taken, or not a number from 1 to {GamePaths.LastMap}.");
            var content = new[] { Terrain(o).ToBytes(), EmptyObjects(ObjectFileKind.Fixed, o.Size / 32), EmptyObjects(ObjectFileKind.Nonfixed, o.Size / 32) };
            var written = new List<string>();
            // the terrain last: with it the map is there
            for (int i = Files.Length - 1; i >= 0; i--)
            {
                string path = GamePaths.PlaceFor(gameRoot, $"{Files[i]}.{o.Number}");
                try { SafeFiles.Write(path, content[i]); }
                catch
                {
                    // without all three there is no map, and its number would count as taken
                    foreach (string f in written) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    throw;
                }
                written.Add(path);
            }
            return written;
        }

        static TerrainMap Terrain(NewMapOptions o)
        {
            var t = new TerrainMap(o.Size, o.Size, o.Name.Trim()) { WaterLevel = o.Water * 4, WaveAmplitude = 0, Flags = (o.Underground ? 1u : 0) | (uint)o.Echo << 2 };
            var r = new Random(o.Number);
            var plain = new TerrainPoint(0).WithHeight(o.Ground).WithTexture(o.Texture);
            // grass is laid in four pictures turned at random, as on the game's maps; other textures may have a pattern
            for (int y = 0; y < o.Size; y++)
                for (int x = 0; x < o.Size; x++)
                    t.SetPoint(x, y, o.Texture == NewMapOptions.Grass ? plain.WithFrame(r.Next(4)).WithRotation(r.Next(4)) : plain);
            return t;
        }

        /// <summary>An object file without objects, laid out as the game's own fresh ones: one chunk with a page, three pages free.</summary>
        public static byte[] EmptyObjects(ObjectFileKind kind, int chunks)
        {
            const int Pages = 4;
            int head = kind == ObjectFileKind.Fixed ? 0x1C : 0x20, table = head + 4 * chunks * chunks, start = table + 4;
            var b = new byte[start + Pages * ObjectMap.PageSize];
            void Put(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
            int sizeAt = kind == ObjectFileKind.Fixed ? 8 : 12;
            Put(sizeAt, Pages * ObjectMap.PageSize);
            Put(sizeAt + 4, 0x00C00000);
            Put(sizeAt + 8, (uint)chunks);
            Put(sizeAt + 12, (uint)chunks);
            if (kind == ObjectFileKind.Nonfixed) Put(0x1C, 1);
            int middle = chunks > 1 ? chunks / 2 - 1 : 0;
            Put(head + 4 * (middle * chunks + middle), 1);
            Put(table, ObjectMap.PageSize | 1);
            int record = kind == ObjectFileKind.Fixed ? 24 : 32;
            for (int p = 0; p < Pages; p++)
            {
                int at = start + p * ObjectMap.PageSize;
                Put(at, p is >= 1 and < Pages - 1 ? (uint)((p + 1) * ObjectMap.PageSize | 1) : 0);
                Put(at + 4, (uint)(p * ObjectMap.PageSize + ObjectMap.PageHeader));
                Put(at + 12, (uint)(middle * ObjectMap.ChunkUnits));
                Put(at + 16, (uint)(middle * ObjectMap.ChunkUnits));
                // each free slot names the next; the last one ends the list
                for (int s = ObjectMap.PageHeader; s + 2 * record <= ObjectMap.PageSize; s += record) Put(at + s, (uint)(p * ObjectMap.PageSize + s + record));
            }
            return b;
        }
    }
}
