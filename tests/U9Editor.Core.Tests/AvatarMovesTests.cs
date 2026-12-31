using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The Avatar's jumps and runs against what the game itself did on the same ground (the Linux port, 2026-12-28).</summary>
    public class AvatarMovesTests
    {
        const float G = 1024;
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);

        /// <summary>The ground of the measurements: flat, with ramps, a platform, a pit and a ridge.</summary>
        static TerrainRaster Terrain()
        {
            var m = new TerrainMap(128, 128, "Measure");
            m.Chunks.Clear();
            for (int i = 0; i < m.TileChunks.Length; i++) { m.Chunks.Add(new TerrainChunk()); m.TileChunks[i] = (ushort)i; }
            void Set(int x, int y, float units) => m.SetPoint(x, y, m.GetPoint(x, y).WithHeight((int)(G + units) / 4));
            for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++) Set(x, y, 0);
            for (int x = 5; x <= 120; x++) for (int y = 90; y <= 120; y++) Set(x, y, (y - 90) * 48);
            for (int x = 5; x <= 120; x++) for (int y = 60; y <= 85; y++) Set(x, y, (85 - y) * 48);
            for (int x = 60; x <= 70; x++) for (int y = 40; y <= 50; y++) Set(x, y, 160);
            for (int x = 80; x <= 90; x++) for (int y = 40; y <= 50; y++) Set(x, y, -400);
            for (int x = 40; x <= 50; x++) Set(x, 45, 120);
            return new TerrainRaster(m);
        }

        static AvatarMoves Moves(params ObjectMap[] maps)
        {
            var files = new SceneFiles(game.Root);
            return new AvatarMoves(Terrain(), maps, TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat")), _ => null, files.Animation, null, files.Npcs.ScaleOf(0).X / 100f);
        }

        static Vector3 P(float x, float row, float z = G) => new(x * 128, row * 128, z);

        [Fact]
        public void TheAvatarsSizeAndLimitsAreTheGames()
        {
            var m = Moves();
            Assert.Equal(0.8f, m.Scale, 3);
            Assert.Equal((360f, 160f), m.Limits(false));
            Assert.Equal((540f, 200f), m.Limits(true));
            Assert.Equal(219.27f, m.Speed, 1);
        }

        [Theory]
        [InlineData(60, false, 60, 480)]
        [InlineData(120, false, 120, 479)]
        [InlineData(300, false, 300, 479)]
        [InlineData(900, false, 360, 479)]
        [InlineData(900, true, 540, 479)]
        public void AJumpOnFlatGroundGoesAsFarAsInTheGame(float aim, bool legs, float reached, int animation)
        {
            var j = Moves().Jump(P(10, 20), P(10, 20) + new Vector3(0, aim, 0), legs);
            Assert.Equal(JumpEnd.Lands, j.End);
            Assert.Equal(animation, j.Animation);
            Assert.Equal(2560 + reached, j.Path[^1].Y, 1);
            Assert.Equal(G, j.Path[^1].Z, 1);
            Assert.Equal(aim == reached, j.Arrives);
            Assert.Equal(aim - reached, j.Missing, 1);
            Assert.Equal(1.333, j.Seconds, 2);
        }

        [Fact]
        public void TheArcIsTheGames()
        {
            // the drawn Avatar of the game, 360 units: highest 16 to 18 over the start, lowest about 29 under it (the body crouches)
            var j = Moves().Jump(P(10, 20), P(10, 25), false);
            Assert.InRange(j.Path.Max(p => p.Z) - G, 16, 18);
            Assert.InRange(j.Path.Min(p => p.Z) - G, -30, -27);
            // the game was at 220 along and 13.9 up between 0.76 and 0.80 s
            var at = j.Path.First(p => p.Y - 2560 > 220);
            Assert.InRange(at.Z - G, 12, 16);
            var near = Moves().Jump(P(10, 20), P(10, 20) + new Vector3(0, 60, 0), false);
            Assert.InRange(near.Path.Max(p => p.Z) - G, 29, 31);
        }

        [Theory]
        // from row, to row and height, legs; the row where the game's jump ended before the slide or fall, how
        [InlineData(65, 38.5f, 41, 160, false, 39.63f, JumpEnd.Slides)]
        [InlineData(65, 37, 41, 160, true, 39.70f, JumpEnd.Slides)]
        [InlineData(65, 38.6f, 39.4f, 0, false, 39.10f, JumpEnd.Slides)]
        [InlineData(85, 38.5f, 42, 0, false, 41.28f, JumpEnd.Falls)]
        public void WhatIsInTheWayStopsItWhereItDoesInTheGame(float x, float from, float to, float up, bool legs, float row, JumpEnd end)
        {
            var j = Moves().Jump(P(x, from), P(x, to, G + up), legs);
            Assert.Equal(end, j.End);
            Assert.InRange(j.Path[^1].Y / 128, row - 0.1f, row + 0.1f);
            Assert.False(j.Arrives);
        }

        [Fact]
        public void ARidgeStopsAJump()
        {
            var j = Moves().Jump(P(45, 43.5f), P(45, 46.5f), false);     // in the game: 79 on, 29 up
            Assert.True(j.Blocked);
            Assert.Equal(JumpEnd.Lands, j.End);
            Assert.InRange(j.Path[^1].Y - 43.5f * 128, 78, 80);
            Assert.InRange(j.Path[^1].Z - G, 27, 31);
        }

        [Fact]
        public void RunningTakesAsLongAsInTheGame()
        {
            var m = Moves();
            // measured: 1063.4 units in the 4.9 s after the first 0.075
            var flat = m.Run(P(10, 20), P(10, 20) + new Vector3(0, 1063.4f, 0));
            Assert.InRange(flat.Seconds, 4.85, 5.0);
            Assert.Empty(flat.Troubles);
            // 1024 along the map and 384 down, or up, from a running start
            foreach (var (a, b) in new[] { (P(30, 118, G + 28 * 48), P(30, 110, G + 20 * 48)), (P(30, 83, G + 96), P(30, 75, G + 480)) })
            {
                var r = m.Run(a, b);
                Assert.Empty(r.Troubles);
                Assert.Equal(1024, r.Flat, 0);
                Assert.InRange(r.Length, 1090, 1097);
                Assert.InRange(r.Seconds, 4.95, 5.15);
            }
            Assert.Contains(m.Run(P(65, 36), P(65, 39.5f)).Troubles[0].What, new[] { WayTrouble.StepTooHigh, WayTrouble.TooSteep });
            Assert.Equal((0, 1, 5, 9, 30), (MoveReport.FallDamage(50), MoveReport.FallDamage(120), MoveReport.FallDamage(500), MoveReport.FallDamage(1000), MoveReport.FallDamage(9000)));
            Assert.Contains(m.Run(P(85, 36), P(85, 42)).Troubles, t => t.What is WayTrouble.Fall or WayTrouble.Slide);
        }

        [Fact]
        public void APlaceAtTheFootOfAWallMovesToOneWithRoom()
        {
            var m = Moves();
            Assert.Equal(P(10, 20), m.Room(P(10, 20)));
            var by = m.Room(P(65, 38.95f));                 // the platform begins between rows 39 and 40
            Assert.NotNull(by);
            Assert.InRange(by.Value.Y / 128, 38.4f, 38.95f);
            Assert.InRange(by.Value.Z - G, -1, 45);
        }

        [Fact]
        public void FurnitureThatComesWithTheAvatarStandsInTheWay()
        {
            var (ed, _, _) = MapFiles.Open(game, 9);
            using var store = new ModelStore(GamePaths.Find(game.Root, "static/sappear.flx"));
            var m = AvatarMoves.Of(ed, new SceneFiles(game.Root), TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat")), store.Read);
            // a table a script shows as the Avatar walks into the house; the game stopped them at row 462.22
            var start = P(510.0859f, 463.625f, 2745);
            var r = m.Run(start, start with { Y = start.Y - 8.3f * 128 });
            Assert.InRange(r.Troubles[0].At.Y / 128, 462.0f, 462.3f);
        }

        [Fact]
        public void WallsOfBritanniaStandInTheWay()
        {
            var (ed, _, _) = MapFiles.Open(game, 9);
            using var store = new ModelStore(GamePaths.Find(game.Root, "static/sappear.flx"));
            var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            var m = AvatarMoves.Of(ed, new SceneFiles(game.Root), types, store.Read);
            // every solid wall-sized fixed object near which the ground is flat: some must stop a run through them
            int stopped = 0, tried = 0;
            foreach (var o in ed.Fixed.Objects.Where(o => (o.Flags & 2) != 0 && types[o.Type].DefaultModel > 0 && MathF.Abs(o.Z - ed.GroundZ(o.MapX, o.MapY)) < 16).Where((_, i) => i % 60 == 0).Take(40))
            {
                var at = new Vector3(o.MapX, o.MapY, 0);
                Vector3 On(Vector3 d) { var p = at + d; return p with { Z = ed.GroundZ(p.X, p.Y) }; }
                tried++;
                if (m.Run(On(new(-400, 10, 0)), On(new(400, 10, 0))).Troubles.Count > 0) stopped++;
            }
            Assert.True(tried > 10, $"{tried} tried");
            Assert.InRange(stopped, tried / 4, tried);
        }
    }
}
