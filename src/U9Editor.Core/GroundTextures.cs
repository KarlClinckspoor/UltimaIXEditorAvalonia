using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using U9.Formats.Terrain;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// Every texture the game's own maps have on their ground, for painting with one the open map does not use yet. Edges
    /// between two of them are left out: the brush makes those (<see cref="TerrainTransitions"/>).
    /// </summary>
    public sealed class GroundTextures
    {
        /// <summary>A texture, the frame most ground has it with, and on how many squares and maps it is.</summary>
        public readonly record struct Ground(int Texture, int Frame, int Squares, int Maps);

        /// <summary>The most used first.</summary>
        public IReadOnlyList<Ground> All { get; private init; }

        /// <summary>The folder with the game's own maps: the sample adventure comes without them, and has only a few while it is built, so for it the game it was made from (while that is there).</summary>
        public static string OwnMaps(string gameRoot) =>
            SampleGame.SourceOf(gameRoot) is string from && GamePaths.Find(from, "static/terrain.9") != null ? from : gameRoot;

        /// <summary>Reads all maps; takes a second or so.</summary>
        public static GroundTextures OfGame(string gameRoot)
        {
            var maps = new List<(Dictionary<int, int> Pairs, HashSet<int> Edges)>();
            var files = Directory.EnumerateFiles(GameFolder.Sub(OwnMaps(gameRoot), "static"), "terrain.*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
                .Where(f => int.TryParse(Path.GetExtension(f).TrimStart('.'), out int n) && n <= GamePaths.LastMap).ToList();
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, f =>
            {
                TerrainRaster r;
                try { var t = TerrainMap.Load(f); if (t.Width == 0) return; r = new TerrainRaster(t); }
                catch (Exception e) when (e is IOException || e is InvalidDataException) { return; }
                var pairs = new Dictionary<int, int>();
                foreach (uint raw in r.Points)
                {
                    var p = new TerrainPoint(raw);
                    if (p.Hole) continue;
                    int k = p.Texture * TerrainTextures.Frames + p.Frame;
                    pairs[k] = pairs.GetValueOrDefault(k) + 1;
                }
                var edges = TerrainTransitions.Learn(r).Sets.Keys.ToHashSet();
                lock (maps) maps.Add((pairs, edges));
            });
            var edge = maps.SelectMany(m => m.Edges).ToHashSet();
            var all = maps.SelectMany(m => m.Pairs.Select(p => (Texture: p.Key / TerrainTextures.Frames, Frame: p.Key % TerrainTextures.Frames, p.Value, Map: m)))
                .Where(p => !edge.Contains(p.Texture) && p.Texture != TerrainTextures.Unseen).GroupBy(p => p.Texture)
                .Select(g => new Ground(g.Key, g.GroupBy(p => p.Frame).OrderByDescending(f => f.Sum(p => p.Value)).ThenBy(f => f.Key).First().Key, g.Sum(p => p.Value), g.Select(p => p.Map.Pairs).Distinct().Count()))
                .OrderByDescending(g => g.Squares).ThenBy(g => g.Texture).ToList();
            return new GroundTextures { All = all };
        }
    }
}
