using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9Editor.Core;
using U9.Mods;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The effects of scenes, each started on a chest of the opening's map by a command added to its first script.</summary>
    public class SceneEffectTests
    {
        const int Chest = 807;

        static string Root()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g.Root;
        }

        static readonly Lazy<(SceneFiles Files, TypeTable Types)> game = new(() => (new SceneFiles(Root()), TypeTable.Load(GamePaths.Find(Root(), "static/types.dat"))));

        /// <summary>B of the command for an effect with a style and two of the eight sizes.</summary>
        static int B(int number, int style = 1, int size = 3, int size2 = 3, bool own = false) => (number - 1) | (own ? 0x40 : 0) | (style - 1) << 7 | size << 10 | size2 << 13;

        static SceneRun With(params (int Command, int B)[] more)
        {
            string root = Root();
            var scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
            int cls = game.Value.Types[Chest].Usecode;
            scripts.Set(6323, scripts[6323].Where(x => x.Command != TriggerOp.End)
                .Concat(more.Select(m => new TriggerOp((ushort)m.Command, (ushort)cls, (ushort)m.B))).Append(new TriggerOp(0x10FF, 0, 0)).ToArray());
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.14"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(1024, 1024);
            var path = Cutscenes.Find(nf, scripts, space).First(p => p.Starter.Type == 1094 && p.Starter.Link == 1504);
            return SceneRun.Of(path, game.Value.Files.World(14, nf, scripts, space, game.Value.Types, (_, _) => 0, (_, _) => 5000));
        }

        static SceneEffect One(int b) => With((0x0F, b)).Effects.First(e => e.Actor.Type == Chest);

        [Fact]
        public void TheCommandSaysNumberStyleAndSizes()
        {
            var e = One(B(21, style: 6, size: 5, size2: 2, own: false));
            Assert.Equal((21, 6, 170, 20, false), (e.Number, e.Style, e.Size, e.Size2, e.OwnModel));
            Assert.True(One(B(25, own: true)).OwnModel);
            Assert.All(One(B(25, own: true)).PiecesAt(1500), p => Assert.Equal(Chest, p.Type));
        }

        [Theory]
        [InlineData(2)] [InlineData(3)] [InlineData(6)] [InlineData(8)] [InlineData(10)] [InlineData(21)] [InlineData(25)] [InlineData(27)] [InlineData(28)] [InlineData(47)]
        public void AMomentIsTheSameHoweverItIsReached(int number)
        {
            Assert.True(SceneEffect.Knows(number));
            SceneEffect a = One(B(number)), b = One(B(number));
            Assert.Empty(a.PiecesAt(-1));
            var late = b.PiecesAt(4000).ToArray();
            var seen = new HashSet<int>();
            for (double ms = 0; ms <= 4000; ms += 50)
            {
                var pieces = a.PiecesAt(ms);
                Assert.InRange(pieces.Count, 0, 1024);
                foreach (var p in pieces)
                {
                    seen.Add(p.Type);
                    Assert.True(float.IsFinite(p.Position.Length()) && float.IsFinite(p.Scale.Length()) && float.IsFinite(p.Rotation.Length()), $"at {ms} ms");
                    Assert.InRange(p.Opacity, 0, 1);
                }
                if (ms == 1000) Assert.Equal(pieces, b.PiecesAt(1000));
            }
            Assert.NotEmpty(seen);
            Assert.Subset(a.Types.ToHashSet(), seen);
            Assert.Equal(late, a.PiecesAt(4000));
        }

        [Fact]
        public void AFireStaysOverItsObjectAndGivesLight()
        {
            var e = One(B(6, size: 3));
            var at = e.Actor.Position.At(0);
            var pieces = e.PiecesAt(5000);
            Assert.InRange(pieces.Count, 40, 120);              // five a step, each 12 to 18 steps long; the youngest and oldest are not seen
            Assert.All(pieces, p => Assert.InRange(Vector2.Distance(new(p.Position.X, p.Position.Y), new(at.X, at.Y)), 0, 60));
            Assert.All(pieces, p => Assert.True(p.Position.Z >= at.Z - 1));
            Assert.Contains(pieces, p => p.Position.Z > at.Z + 20);
            Assert.Equal(400, Assert.Single(e.LightsAt(5000)).Radius);
        }

        static SceneRun Shipped(int map, int type, int link, double? x = null)
        {
            var nf = ObjectMap.Load(GamePaths.Find(Root(), "runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var scripts = TriggerScripts.Load(GamePaths.Find(Root(), "static/triggers.flx"));
            var space = new MapSpace(1024, 1024);
            var path = Cutscenes.Find(nf, scripts, space).First(p => p.Starter.Type == type && p.Starter.Link == link && (x == null || Math.Abs(p.Starter.MapX / 128.0 - x.Value) < 1));
            return SceneRun.Of(path, game.Value.Files.World(map, nf, scripts, space, game.Value.Types));
        }

        [Fact]
        public void AFireballFliesFromTheHandThroughItsMarkerAndBursts()
        {
            var run = Shipped(46, 1111, 4);
            var e = Assert.Single(run.Effects, x => x.Spell == SceneEffect.Fireball);
            Vector3 At(int step, int type) => Assert.Single(e.PiecesAt(e.StartMs + step * SceneEffect.StepMs + 1), p => p.Type == type).Position;
            // as measured in the game
            Assert.InRange(Vector3.Distance(new(7277.8f, 8325.2f, 1940.6f), At(1, 4252)), 0, 2);
            Assert.InRange(Vector3.Distance(new(7590.7f, 6924.5f, 1823.8f), At(25, 4252)), 0, 2);
            Assert.InRange(Vector3.Distance(new(7590.7f, 6924.5f, 1823.8f), At(26, 4253)), 0, 2);
            Assert.Equal(20, e.PiecesAt(e.StartMs + 26 * SceneEffect.StepMs + 1).Count(p => p.Type == 4257));
            Assert.Empty(e.PiecesAt(e.StartMs + 5000));
            var sounds = run.Events.Where(x => x.Kind == SceneEventKind.Sound && x.Text?.StartsWith("Spell 3F Fireball/") == true).ToList();
            Assert.Equal(2, sounds.Count);
            Assert.Equal(1716, sounds[1].Ms - sounds[0].Ms);
        }

        /// <summary>In the game the ship is off its quay after 1.07 s, measured each 0.1 s.</summary>
        [Fact]
        public void AShipCastsOffUntilNothingSolidIsUnderIt()
        {
            ObjectMap Map(string file, ObjectFileKind kind) => ObjectMap.Load(GamePaths.Find(Root(), file), kind);
            var nf = Map("runtime/nonfixed.9", ObjectFileKind.Nonfixed);
            var things = Map("static/fixed.9", ObjectFileKind.Fixed).Objects.Concat(nf.Objects).Where(o => !o.Removed && o.Type >= 512).ToList();
            var ground = new TerrainRaster(U9.Formats.Terrain.TerrainMap.Load(GamePaths.Find(Root(), "static/terrain.9")));
            using var sap = U9.Formats.Flx.FlxArchive.Open(GamePaths.Find(Root(), "static/sappear.flx"));
            byte[] Model(int m) => m > 0 && m < sap.Count && sap.Has(m) ? sap.Read(m) : null;
            var space = new MapSpace(1024, 1024);
            var scripts = TriggerScripts.Load(GamePaths.Find(Root(), "static/triggers.flx"));
            var path = Cutscenes.Find(nf, scripts, space).First(p => p.Starter.Type == 1094 && p.Starter.Link == 401 && Math.Abs(p.Starter.MapX / 128.0 - 537.8) < 1);
            var run = SceneRun.Of(path, game.Value.Files.World(9, nf, scripts, space, game.Value.Types, modelBody: m => U9.Formats.Models.SappearModel.BodyOf(Model(m)),
                solid: (a, b, radius, height) => new StandingGround(ground, things, game.Value.Types, Model, a, b, radius, height)));
            var ship = run.Actors.Single(a => a.Type == 185);
            var at = Enumerable.Range(0, 200).Select(i => ship.Position.At(i * 20)).ToList();
            // it leaves the quay at 144 units a second, then sails at 200 units a second
            int moves = at.FindIndex(p => p.X != at[0].X || p.Y != at[0].Y);
            int sails = Enumerable.Range(moves + 1, 150).First(i => Vector2.Distance(new(at[i].X, at[i].Y), new(at[i + 1].X, at[i + 1].Y)) > 3.5f);
            Assert.InRange((sails - moves) * 20, 850, 1170);
        }

        /// <summary>Where Raven's ship is in the game, measured in both of its scenes; the last place is where it ends.</summary>
        [Theory]
        [InlineData(55000, 548.7, new[] { 0.5, 69019, 55055, 1.5, 69210, 55002, 5.0, 69204, 55004, 7.0, 69003, 55059, 20, 68930, 55080 })]
        [InlineData(401, 537.8, new[] { 0.5, 68919, 55014, 1.0, 68907, 54944, 4.0, 69088, 54371, 7.0, 69269, 53798, 20, 69306, 53683 })]
        public void RavensShipSailsAsInTheGame(int link, double x, double[] places)
        {
            var run = Shipped(9, 1094, link, x);
            var ship = Assert.Single(run.Actors, a => a.Type == 185);
            for (int i = 0; i < places.Length; i += 3)
            {
                var p = ship.At(places[i] * 1000);
                Assert.InRange(Vector2.Distance(new((float)places[i + 1], (float)places[i + 2]), new(p.Position.X, p.Position.Y)), 0, 20);
                Assert.InRange(p.Position.Z, 2000, 2016);
            }
            // moored it lies as before; at sea it looks where it went
            float yaw = MapEditor.Yaw(ship.Rotation.At(20000)), wanted = link == 401 ? 17.5f : -90;
            Assert.InRange(MathF.Abs(MathF.IEEERemainder(yaw - wanted, 360)), 0, 2);
        }

        [Fact]
        public void HealingGlowsWhirlsAndLightsUpTheCaster()
        {
            var run = Shipped(9, 3400, 18);
            var e = run.Effects.First(x => x.Spell == SceneEffect.LightHeal);
            IReadOnlyList<EffectPiece> At(int step) => e.PiecesAt(e.StartMs + step * SceneEffect.StepMs + 1);
            // pieces of glitter in the first steps, as counted in the game (later ones live by chance)
            Assert.Equal(new[] { 0, 4, 8, 12, 16, 20, 24 }, Enumerable.Range(0, 7).Select(i => At(i).Count(p => p.Type == 4269)));
            Assert.Equal(2, At(5).Count(p => p.Model == 2901));
            Assert.Single(At(15), p => p.Model == 2882);
            var chest = At(15).First(p => p.Model == 2882).Position;
            float[] Away(int step) => At(step).Where(p => p.Type == 4269).Select(p => Vector2.Distance(new(p.Position.X, p.Position.Y), new(chest.X, chest.Y))).ToArray();
            Assert.All(Away(24), r => Assert.InRange(r, 40, 52));
            Assert.Equal(4, Away(40).Length);
            Assert.All(Away(40).Zip(Away(44)), r => Assert.InRange(r.Second - r.First, 70, 80));
            Assert.InRange(e.ObjectAt(e.StartMs + 36 * SceneEffect.StepMs).Tint.Z, 4.5f, 5);
            Assert.Equal(Vector3.One, e.ObjectAt(e.StartMs + 80 * SceneEffect.StepMs).Tint);
            Assert.DoesNotContain(run.Events, x => x.Kind == SceneEventKind.Other && x.Text == "cast");
        }

        [Fact]
        public void SparksFlyOffAndFall()
        {
            var pieces = One(B(21, style: 3)).PiecesAt(3000);
            Assert.InRange(pieces.Count, 2, 8);                 // one every second step, 5 to 11 steps long
            Assert.All(pieces, p => Assert.Equal(0x10A1, p.Type));
        }

        [Fact]
        public void LightningIsOverAtOnceAndReachesItsTarget()
        {
            var e = One(B(3));
            var p = e.PiecesAt(100);
            Assert.Equal(3, p.Count);
            foreach (var bolt in p)
            {
                // the models are 64 long, to the south
                var end = bolt.Position + Vector3.Transform(new Vector3(0, -64 * bolt.Scale.Y, 0), bolt.Rotation);
                Assert.InRange(Vector3.Distance(end, e.Target), 0, bolt.Scale.Y * 0.1f);
            }
            Assert.Equal(1500, Assert.Single(e.LightsAt(0)).Radius);
            Assert.InRange(Assert.Single(e.LightsAt(100)).Radius, 1, 255);
            Assert.Empty(e.PiecesAt(600));
            Assert.Empty(e.LightsAt(600));
        }

        [Fact]
        public void ExplosionsComeOneAfterAnother()
        {
            var e = One(B(10, size: 3, size2: 0));
            Assert.InRange(Enumerable.Range(0, 20).Max(i => e.PiecesAt(i * 66).Count), 2, 3);
            Assert.NotEmpty(e.LightsAt(500));
            Assert.Empty(e.PiecesAt(3000));
        }

        [Fact]
        public void BubblesBurstAtTheSurface()
        {
            var run = With((0x0F, B(2)));
            var e = run.Effects.First(x => x.Actor.Type == Chest);
            var seen = Enumerable.Range(0, 200).SelectMany(i => e.PiecesAt(i * 66)).ToList();
            Assert.All(seen.Where(p => p.Type == 4470), p => Assert.Equal(4998, p.Position.Z));
            Assert.All(seen.Where(p => p.Type == 4472), p => Assert.True(p.Position.Z < 5010 || p.Position.Z > e.Actor.Position.At(0).Z));
        }

        [Fact]
        public void EndingEffectsLetsTheLastPiecesGo()
        {
            var run = With((0x0F, B(6)), (0x10, 0));
            var e = run.Effects.First(x => x.Actor.Type == Chest);
            Assert.Equal(e.StartMs, e.StopMs);
            Assert.Empty(e.PiecesAt(e.StartMs + 3000));
            Assert.Empty(e.LightsAt(e.StartMs + 3000));
            Assert.NotEmpty(One(B(6)).PiecesAt(60000));         // without an end it goes on
        }

        [Fact]
        public void AWhirlThatIsEndedFliesStraightOn()
        {
            var e = One(B(27, size: 3, size2: 2));
            e.StopMs = e.StartMs + 3000;
            Vector3 Of(double age, int i) => e.PiecesAt(e.StartMs + age)[i].Position;
            int late = 3000 + 66 * 3;
            Assert.NotEmpty(e.PiecesAt(e.StartMs + late + 132));
            // the youngest is last in the list and still there two steps on
            int back = e.PiecesAt(e.StartMs + late).Count, on = e.PiecesAt(e.StartMs + late + 66).Count, end = e.PiecesAt(e.StartMs + late + 132).Count;
            Vector3 a = Of(late, back - 1), b = Of(late + 66, on - 1), c = Of(late + 132, end - 1);
            Assert.True(Vector3.Distance(a, b) > 0.5f);
            Assert.InRange(Vector3.Distance(b - a, c - b), 0, 0.01f);
            Assert.Empty(e.PiecesAt(e.StartMs + 3000 + 66 * 50));
        }

        [Fact]
        public void AnEndedPillarLeavesTheObjectSeen()
        {
            var e = One(B(47));
            e.StopMs = e.StartMs + 400;
            Assert.InRange(e.ObjectAt(e.StartMs + 330).Opacity, 0.3f, 0.7f);
            Assert.Equal((1, Vector3.One), e.ObjectAt(e.StartMs + 500));
            Assert.Empty(e.LightsAt(e.StartMs + 500));
        }

        [Fact]
        public void AnObjectComesInAPillarOfLight()
        {
            var e = One(B(47));
            Assert.True(e.ChangesObject && e.Actor.Touched);
            Assert.Equal(0, e.ObjectAt(0).Opacity, 2);
            Assert.InRange(e.ObjectAt(330).Opacity, 0.3f, 0.7f);
            var (opacity, tint) = e.ObjectAt(700);
            Assert.InRange(opacity, 0.98f, 1);
            Assert.InRange(tint.Y, 5, 6.01f);
            Assert.Contains(e.PiecesAt(700), p => p.Type == 3739);
            var later = e.ObjectAt(5000);
            Assert.InRange(later.Opacity, 0.98f, 1);
            Assert.Equal(1, later.Tint.Y, 2);
            Assert.Empty(e.PiecesAt(5000));
        }

        [Fact]
        public void AFloatingObjectsPictureMovesAndTheObjectStays()
        {
            var run = With((0x38, 50 | 25 << 8));               // 10 units round, 5 up and down
            var a = run.Actors.First(x => x.Source?.Type == Chest && x.Touched);
            var home = a.Position.At(0);
            var places = Enumerable.Range(0, 130).Select(i => a.At(100 + i * 100).Position - home).ToList();
            Assert.All(places, p => Assert.Equal(10, new Vector2(p.X, p.Y).Length(), 1));
            Assert.InRange(places.Max(p => p.Z), 4.5f, 5.01f);
            Assert.InRange(places.Min(p => p.Z), -5.01f, -4.5f);
            Assert.Equal(home, a.Position.At(9000));
        }

        [Fact]
        public void PiecesTurnToTheCameraAndFireIsAddedToWhatIsBehind()
        {
            string root = Root();
            using var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            using var bmp = FlxArchive.Open(GamePaths.Find(root, "static/bitmap16.flx"));
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.14"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(128, 128) { NorthIsRowZero = true };
            var objects = SceneObjects.Build(null, nf, space, null);
            var models = ModelScene.Build(objects, space, game.Value.Types, sap.Read, i => i < bmp.Count ? bmp.Read(i) : null);
            foreach (var (number, blend) in new[] { (6, ModelBlend.Added), (8, ModelBlend.Over) })
            {
                var run = With((0x0F, B(number)));
                run.Effects.RemoveAll(e => e.Actor.Type != Chest);
                run.Effects.RemoveRange(1, run.Effects.Count - 1);
                var stage = new SceneStage(run, objects, models, space, game.Value.Files.Animation);
                var p = run.Effects[0].Actor.Position.At(0);
                var eye = new Vector3(p.X / 128 + 3, p.Z / 128 + 4, space.WorldZ(p.Y / 128 - 5));
                var pieces = stage.EffectsAt(4000, eye).Pieces;
                Assert.NotEmpty(pieces);
                float far = float.MaxValue;
                foreach (var d in pieces)
                {
                    Assert.Equal(blend, d.Blend);
                    var at = Vector3.Transform(Vector3.Zero, d.Placement);
                    var front = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitY, d.Placement));
                    Assert.Equal(1, Vector3.Dot(front, Vector3.Normalize(eye - at)), 3);
                    float now = Vector3.Distance(at, eye);
                    Assert.True(now <= far + 0.001f, "not the furthest first");
                    far = now;
                }
            }
        }
    }
}
