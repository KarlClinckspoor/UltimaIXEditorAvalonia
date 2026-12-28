using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What steps sound like and where the Avatar slides.</summary>
    public class GroundStepsTests
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);

        /// <summary>Heard in the game (the Linux port, 2026-12-28) running over a map with stripes of every texture.</summary>
        [Theory]
        [InlineData("silent", 0, 29, 32, 34, 35, 39, 41, 42, 45, 47, 49, 52)]
        [InlineData("grass", 1, 5, 8, 10, 17, 27, 33, 44, 51, 55)]
        [InlineData("water", 3, 24)]
        [InlineData("sand", 4, 25)]
        [InlineData("mud", 19, 21, 22)]
        [InlineData("snow", 20)]
        [InlineData("leaves", 26)]
        [InlineData("gravel", 30)]
        [InlineData("wood", 31)]
        [InlineData("burned", 43, 48, 50, 53)]
        [InlineData("rock", 9, 11, 18, 28, 36, 37, 38, 40, 46, 54)]
        [InlineData("dirt", 2, 6, 7, 12, 13, 14, 15, 16, 23)]
        public void StepsSoundAsInTheGame(string name, params int[] textures)
        {
            var steps = GroundSteps.Read(File.ReadAllBytes(GamePaths.FindExe(game.Root)));
            foreach (int t in textures) Assert.Equal(name, steps.NameOf(t));
            Assert.Null(steps.KindOf(58));
            Assert.Null(steps.KindOf(-1));
        }

        [Fact]
        public void AnotherU9ExeIsRefused() => Assert.Throws<InvalidDataException>(() => GroundSteps.Read(new byte[5000]));

        [Fact]
        public void EveryKindHasAColourOfItsOwn()
        {
            Assert.Equal(GroundSteps.Names.Length, GroundSteps.Colours.Length);
            Assert.Equal(GroundSteps.Names.Length + 1, GroundSteps.Colours.Append(GroundSteps.SilentColour).Distinct().Count());
        }

        [Fact]
        public void ThingsSoundLikeTheirTemplateOrLikeRock()
        {
            var (editor, _, _) = MapFiles.Open(game, 9, _ => { });
            var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            var files = new SceneFiles(game.Root);
            var heard = editor.Fixed.Objects.Take(3000).GroupBy(o => GroundSteps.OnObject(files.Sounds, o, types)).ToDictionary(g => g.Key, g => g.Count());
            Assert.True(heard.Count > 2, string.Join(", ", heard.Keys));
            Assert.Contains("rock", heard.Keys);
            Assert.Equal("rock", GroundSteps.OnObject(null, editor.Fixed.Objects[0], types));
        }

        [Fact]
        public void TheSteeperTriangleOfASquareCounts()
        {
            var m = new TerrainMap(16, 16, "Slope");
            m.Chunks.Clear();
            for (int i = 0; i < m.TileChunks.Length; i++) { m.Chunks.Add(new TerrainChunk()); m.TileChunks[i] = (ushort)i; }
            // one corner raised by 32 height units, which is as far up as a point is across
            m.SetPoint(5, 5, m.GetPoint(5, 5).WithHeight(32));
            var r = new TerrainRaster(m);
            Assert.False(r[4, 4].Bit15);
            Assert.Equal(0, r.SlopeAt(8, 8), 4);
            Assert.Equal(MathF.Atan(MathF.Sqrt(2)), r.SlopeAt(5, 4), 4);    // the raised corner is the north-west one, away from the diagonal: its triangle tips both ways
            Assert.Equal(MathF.PI / 4, r.SlopeAt(4, 4), 4);                 // the north-east one, on the diagonal: both triangles have it, each tips one way
            Assert.Equal(MathF.PI / 4, r.SlopeAt(5, 5), 4);
            Assert.Equal(0, r.SlopeAt(6, 5), 4);
        }
    }
}
