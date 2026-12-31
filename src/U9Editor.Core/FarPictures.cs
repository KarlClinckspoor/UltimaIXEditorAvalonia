using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Terrain;

namespace U9Editor.Core
{
    /// <summary>
    /// The ready-made pictures of the ground, static/texture8.N and texture16.N (Britannia and map 14 have them): one for each block of
    /// 8 by 8 points, record x/8 + (width/8) * (y/8). From 24 points away the game draws a block with its picture, so changed
    /// ground would show its old look until the Avatar comes near. A block without a picture is drawn with its own textures at
    /// any distance.
    /// </summary>
    public static class FarPictures
    {
        const int Block = 8;
        /// <summary>What a picture does not show: the height and the hole.</summary>
        const uint Unseen = 0x1FFF;

        /// <summary>
        /// Takes away the pictures of blocks that no longer look as in the original terrain, and puts back those of blocks that do
        /// again. To be called before the terrain is written. Returns the files changed.
        /// </summary>
        public static List<string> Match(TerrainMap terrain, string terrainPath)
        {
            var written = new List<string>();
            string number = Path.GetExtension(terrainPath), folder = Path.GetDirectoryName(Path.GetFullPath(terrainPath));
            var files = Directory.EnumerateFiles(folder).Where(f => Path.GetFileName(f) is var n &&
                (n.Equals("texture8" + number, StringComparison.OrdinalIgnoreCase) || n.Equals("texture16" + number, StringComparison.OrdinalIgnoreCase))).ToList();
            if (files.Count == 0) return written;
            static string First(string path) => File.Exists(path + ".orig") ? path + ".orig" : path;
            if (!File.Exists(First(terrainPath))) return written;
            var original = TerrainMap.Load(First(terrainPath));
            if (original.Width != terrain.Width || original.Height != terrain.Height) return written;

            int across = terrain.Width / Block, down = terrain.Height / Block;
            var changed = new bool[across * down];
            for (int y = 0; y < terrain.Height; y++)
                for (int x = 0; x < terrain.Width; x++)
                    if (((terrain.GetPoint(x, y).Raw ^ original.GetPoint(x, y).Raw) & ~Unseen) != 0) changed[x / Block + across * (y / Block)] = true;

            foreach (var path in files)
            {
                var bytes = new MemoryStream();
                using (var first = FlxArchive.Open(First(path)))
                using (var now = FlxArchive.Open(path))
                {
                    int n = Math.Min(changed.Length, Math.Min(first.Count, now.Count));
                    bool differs = false;
                    for (int i = 0; i < n && !differs; i++) differs = now.Has(i) != (first.Has(i) && !changed[i]);
                    if (!differs) continue;
                    // from the original, so that a picture put back is the very record it was
                    for (int i = 0; i < n; i++) if (changed[i] && first.Has(i)) first.Write(i, null);
                    first.Save(bytes);
                }
                SafeFiles.KeepCopy(path);
                SafeFiles.Write(path, bytes.ToArray());
                written.Add(path);
            }
            return written;
        }
    }
}
