using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What activated objects do in the game's own scenes: gates, doors, lifts, force fields and lights.</summary>
    public class SceneActivationTests
    {
        static string Root()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g.Root;
        }

        static readonly Lazy<(SceneFiles Files, TypeTable Types, TriggerScripts Scripts)> game = new(() =>
            (new SceneFiles(Root()), TypeTable.Load(GamePaths.Find(Root(), "static/types.dat")), TriggerScripts.Load(GamePaths.Find(Root(), "static/triggers.flx"))));

        /// <summary>The first scene of a map that starts at an object, by its type and link; its orders can be replaced.</summary>
        static SceneRun Scene(int map, int type, int link, int size = 256, Func<TriggerOp, TriggerOp> change = null)
        {
            string root = Root();
            var scripts = change == null ? game.Value.Scripts : TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
            if (change != null)
                for (int i = 0; i < scripts.Count; i++)
                    if (scripts[i] is { } ops && ops.Any(o => o.Command == TriggerOp.Activate && !o.Equals(change(o)))) scripts.Set(i, ops.Select(change).ToArray());
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var space = new MapSpace(size, size);
            var path = Cutscenes.Find(nf, scripts, space).First(p => p.Starter.Type == type && p.Starter.Link == link);
            return SceneRun.Of(path, game.Value.Files.World(map, nf, scripts, space, game.Value.Types));
        }

        static TriggerOp Order(TriggerOp o, int target, int b) => o.Command == TriggerOp.Activate && o.TargetType == target ? o.WithB(b) : o;

        [Fact]
        public void APortcullisRisesAfterTheSoundOfItsOpening()
        {
            var run = Scene(46, 2397, 12);
            var gate = run.Actors.Single(a => a.Touched && a.Source?.Type == 1033);
            var home = gate.Position.At(0);
            Assert.Equal(gate.Source.Z, home.Z);
            var open = run.Events.First(e => e.Actor == gate);
            var moving = run.Events.First(e => e.Actor == gate && e.Kind == SceneEventKind.LoopSound);
            Assert.Equal(("Open", "Transition"), (open.Text, moving.Text));
            Assert.InRange(moving.Ms - open.Ms, 1000, 1300);
            Assert.Equal(home, gate.Position.At(moving.Ms - 1));
            double end = moving.Ms + 39 * 50;                   // 39 steps of 3.2 units, two a tenth of a second at this order's speed
            Assert.InRange(gate.Position.At(end - 1).Z, home.Z + 118, home.Z + 124);
            Assert.Equal(home.Z + 124, gate.Position.At(end + 1).Z, 1);
            Assert.DoesNotContain(run.Events, e => e.Kind == SceneEventKind.Other);
        }

        [Fact]
        public void APortcullisThatIsDownStaysThereWhenToldToGoDown()
        {
            var run = Scene(46, 2397, 12, change: o => Order(o, 1033, 1));
            var gate = run.Actors.First(a => a.Source?.Type == 1033 && a.Link == 12);
            Assert.False(gate.Position.Changes);
            // and one told to change goes up
            Assert.True(Scene(46, 2397, 12, change: o => Order(o, 1033, 0x10)).Actors.First(a => a.Source?.Type == 1033 && a.Link == 12).Position.Changes);
        }

        [Fact]
        public void ALiftsAndADoorsSoundsStartAndStopWithThem()
        {
            var run = Scene(24, 3414, 15);
            var heard = run.Events.Where(e => e.Actor?.Source?.Type == 2032 && e.Text != null && e.Kind is (SceneEventKind.Sound or SceneEventKind.LoopSound)).ToList();
            Assert.Equal(new[] { "Reserved 0", "Spell FX 1" }, heard.Select(e => e.Text));
            Assert.InRange(heard[1].Ms - heard[0].Ms, 2000, 3500);
            var doors = Scene(126, 1022, 29, 128);
            foreach (var e in doors.Events.Where(e => e.Kind == SceneEventKind.Sound && e.Text == "Transition").ToList())
                Assert.InRange(doors.Events.First(x => x.Actor == e.Actor && x.Kind == SceneEventKind.StopSound).Ms - e.Ms, 990, 1010);
        }

        [Fact]
        public void ASlidingGateMovesAtFiftyUnitsASecond()
        {
            var run = Scene(50, 1094, 69, 128);
            var gate = run.Actors.Single(a => a.Touched && a.Source?.Type == 0xCD4);
            var way = gate.Position.At(2500) - gate.Position.At(500);
            Assert.Equal(new Vector3(0, 0, 100), way);
            Assert.Equal(180, gate.Position.At(99999).Z - gate.Position.At(0).Z, 2);
        }

        [Fact]
        public void DoubleDoorsSwingAQuarterApartInASecond()
        {
            var run = Scene(126, 1022, 29, 128);
            var doors = run.Actors.Where(a => a.Touched && a.Source?.Type is 0x448 or 0x449).ToList();
            Assert.Equal(2, doors.Count);
            static double Turned(SceneActor a, double ms)
            {
                var d = Quaternion.Inverse(a.Rotation.At(0)) * a.Rotation.At(ms);
                return 2 * Math.Atan2(d.Z, d.W) * 180 / Math.PI;
            }
            var ends = doors.Select(d => Turned(d, 3600)).OrderBy(x => x).ToArray();
            Assert.Equal(-90, ends[0], 1);
            Assert.Equal(90, ends[1], 1);
            Assert.All(doors, d => Assert.Equal(45, Math.Abs(Turned(d, 3000)), 1));
            Assert.All(doors, d => Assert.Equal(0, Turned(d, 2500), 3));
        }

        [Fact]
        public void ALiftFollowsItsMarkersAndStops()
        {
            var run = Scene(24, 3414, 15);
            var lift = run.Actors.Single(a => a.Touched && a.Source?.Type == 2032);
            var from = lift.Position.At(500);
            var to = lift.Position.At(run.EndMs);
            Assert.InRange(from.Z - to.Z, 600, 700);
            Assert.InRange(lift.Position.At(3000).Z - lift.Position.At(4000).Z, 68, 72);        // 70 units a second
            Assert.Contains(run.Events, e => e.Actor == lift && e.Kind == SceneEventKind.StopSound);
            Assert.Equal(to, lift.Position.At(run.EndMs + 5000));
            // asked again in any order, a moment is the same
            Assert.Equal(lift.Position.At(4321), Scene(24, 3414, 15).Actors.Single(a => a.Touched && a.Source?.Type == 2032).Position.At(4321));
        }

        [Fact]
        public void ALiftWithoutATrackIsSaidNotToBeShown()
        {
            var run = Scene(24, 3414, 15, change: o => Order(o, 2032, 0x107 | 60 << 10));       // no marker has this link
            Assert.Contains(run.Events, e => e.Kind == SceneEventKind.Other && e.Text == "activate");
            var lift = run.Actors.First(a => a.Source?.Type == 2032 && a.Link == 15);
            Assert.Equal(lift.Position.At(0), lift.Position.At(9000));
        }

        [Fact]
        public void ForceFieldsLightUpAndGoOut()
        {
            var run = Scene(35, 2414, 94);
            var fields = run.Actors.Where(a => a.Touched && a.Source?.Type == 0x8EB).ToList();
            Assert.NotEmpty(fields);
            Assert.All(fields, f => Assert.Contains(f.Opacity.Values, o => Math.Abs(o - (1 - 0x80 / 255f)) < 0.001));
            Assert.Contains(fields, f => f.Opacity.At(run.EndMs) == 0);
            Assert.DoesNotContain(run.Events, e => e.Kind == SceneEventKind.Other && e.Text == "activate");
        }

        [Fact]
        public void ABrazierIsPutOutAndLit()
        {
            string root = Root();
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.9"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(1024, 1024);
            var world = game.Value.Files.World(9, nf, game.Value.Scripts, space, game.Value.Types);
            var run = Cutscenes.Find(nf, game.Value.Scripts, space)
                .Where(p => p.Shots.Count > 0).Select(p => SceneRun.Of(p, world)).First(r => r.Flames.Count > 0);
            var f = run.Flames[0];
            Assert.Equal((0x2EE, 0xECE, 1), (f.Actor.Type, f.Flame, f.Count));
            Assert.True(f.Lit.Changes);
            Assert.Contains(run.Events, e => e.Actor == f.Actor && e.Kind == SceneEventKind.Sound && e.Text.StartsWith("Reserved"));
        }

        [Fact]
        public void ABraziersModelMarksItsFlame()
        {
            using var sap = FlxArchive.Open(GamePaths.Find(Root(), "static/sappear.flx"));
            var at = Assert.Single(SappearModel.Marks(sap.Read(241), 0x32));
            Assert.InRange(new Vector2(at.X, at.Y).Length(), 0, 1);
            Assert.InRange(at.Z, 10, 40);
            Assert.Empty(SappearModel.Marks(sap.Read(241), 0x31));
        }

        [Fact]
        public void ATracksCurveStartsAndEndsAtItsMarkers()
        {
            var straight = SceneLift.Curve(new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 100) }, 11);
            Assert.All(Enumerable.Range(0, 11), i => Assert.Equal(i * 10, straight[i].Z, 3));
            var bent = SceneLift.Curve(new[] { Vector3.Zero, new Vector3(100, 0, 0), new Vector3(100, 0, 0), new Vector3(100, 100, 0) }, 21);
            Assert.Equal((Vector3.Zero, new Vector3(100, 100, 0)), (bent[0], bent[^1]));
            Assert.Equal(new Vector3(87.5f, 12.5f, 0), bent[10]);
        }
    }
}
