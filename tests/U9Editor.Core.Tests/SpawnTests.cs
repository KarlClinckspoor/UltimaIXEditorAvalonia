using System;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Objects;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Generators, spawning areas and zones of the shipped maps.</summary>
    public class SpawnTests
    {
        static readonly EnumerationOptions AnyCase = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };

        [Fact]
        public void GeneratorsOfTheShippedMaps()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            var all = Directory.EnumerateFiles(Path.Combine(g.Root, "runtime"), "nonfixed.*", AnyCase)
                .SelectMany(f => ObjectMap.Load(f, ObjectFileKind.Nonfixed).Objects).Where(o => o.Type == Spawns.GeneratorType).ToList();
            Assert.True(all.Count > 400, $"{all.Count} generators");
            var made = all.Select(Spawns.GeneratorOf).ToList();
            Assert.All(made, m => Assert.InRange(m.Most, 0, 5));
            Assert.Equal(5, made.Count(m => m.Creature == 0));
            Assert.Equal(48, made.Count(m => m.Creature == 192));      // Goblin Grunt
            Assert.Equal(45, made.Count(m => m.Creature == 194));      // Giant Rat
        }

        [Fact]
        public void ThirteenAreasFillThemselves()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            using var f = FlxArchive.Open(Directory.EnumerateFiles(g.StaticFolder, "areas.flx", AnyCase).First());
            var areas = Spawns.AreasOf(f);
            Assert.Equal(13, areas.Count);
            Assert.Equal(12, areas.Count(a => a.Map == 9));
            var goblins = areas.Single(a => a.Map == 140);
            Assert.Equal((49, 50), (goblins.Number, goblins.Chance));
            Assert.Equal(new[] { (192, 2), (198, 1) }, goblins.Creatures);
            Assert.All(areas, a => Assert.All(a.Boxes, b => Assert.True(b.X0 < b.X1 && b.Y0 < b.Y1)));
        }
    }
}
