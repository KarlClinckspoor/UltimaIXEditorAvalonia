using System;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Terrain;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class FarPictureTests
    {
        [Fact]
        public void ChangedGroundLosesItsFarPictureAndGetsItBack()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            string Source(string name)
            {
                var f = Directory.EnumerateFiles(g.StaticFolder).First(p => Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase));
                return File.Exists(f + ".orig") ? f + ".orig" : f;
            }
            string dir = Path.Combine(Path.GetTempPath(), "u9far-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string terrain = Path.Combine(dir, "terrain.14");
                string[] pictures = { Path.Combine(dir, "Texture8.14"), Path.Combine(dir, "texture16.14") };
                File.Copy(Source("terrain.14"), terrain);
                foreach (var p in pictures) File.Copy(Source(Path.GetFileName(p)), p);
                var before = pictures.Select(File.ReadAllBytes).ToArray();
                int[] used;
                using (var a = FlxArchive.Open(pictures[0])) used = a.UsedIndices().ToArray();
                int block = used[used.Length / 2];

                var map = TerrainMap.Load(terrain);
                int x = block % (map.Width / 8) * 8 + 7, y = block / (map.Width / 8) * 8 + 7;
                var old = map.GetPoint(x, y);
                void Save() { FarPictures.Match(map, terrain); SafeFiles.KeepCopy(terrain); SafeFiles.Write(terrain, map.ToBytes()); }

                // height is not in the pictures
                map.SetPoint(x, y, old.WithHeight(old.Height ^ 1));
                Assert.Empty(FarPictures.Match(map, terrain));
                Assert.False(File.Exists(pictures[0] + ".orig"));

                map.SetPoint(x, y, old.WithRotation(old.Rotation + 1));
                Save();
                foreach (var p in pictures)
                    using (var a = FlxArchive.Open(p))
                        Assert.Equal(used.Where(i => i != block), a.UsedIndices());
                Assert.Empty(FarPictures.Match(map, terrain));      // nothing more to do

                map.SetPoint(x, y, old);
                Save();
                for (int i = 0; i < pictures.Length; i++) Assert.Equal(before[i], File.ReadAllBytes(pictures[i]));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
