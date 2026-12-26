using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Editing what characters do, in Hairam's scene (map 43): six moves, 34 s, he speaks at 8, 12, 20 and 28 s.</summary>
    public class SceneActionTests
    {
        const int Hairam = 96;

        sealed class Bench
        {
            public MapEditor Ed;
            public SceneFiles Files;
            public TypeTable Types;
            public CameraPath Path;
            public SceneRun Run;
            public int StarterType, StarterLink;

            public Bench(int map, int type, int link)
            {
                var g = GameFolder.FindNear(AppContext.BaseDirectory);
                Assert.SkipWhen(g == null, "Ultima IX game data not found");
                string F(string f) => GamePaths.Find(g.Root, f);
                var t = TerrainMap.Load(F("static/terrain." + map));
                var space = new MapSpace(t.Width, t.Height);
                var fx = ObjectMap.Load(F("static/fixed." + map), ObjectFileKind.Fixed);
                var nf = ObjectMap.Load(F("runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
                Types = TypeTable.Load(F("static/types.dat"));
                Ed = new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = Types, Scripts = TriggerScripts.Load(F("static/triggers.flx")) };
                Files = new SceneFiles(g.Root);
                (StarterType, StarterLink) = (type, link);
                Read();
            }

            public Bench Read()
            {
                Path = Cutscenes.Find(Ed.Nonfixed, Ed.Scripts, Ed.Space).First(p => p.Starter.Type == StarterType && p.Starter.Link == StarterLink);
                Run = SceneRun.Of(Path, Files.World(Ed.MapNumber, Ed.Nonfixed, Ed.Scripts, Ed.Space, Types, (x, y) => Ed.GroundZ(x, y)));
                return this;
            }

            public string State => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Ed.Nonfixed.Data)) + string.Join(" ", Ed.Scripts[Path.StarterSlot].Select(o => o.ToString()));
            public SceneActor Who(int type) => Run.Actors.First(a => a.Type == type && !a.IsAvatar);
            public string Brief => string.Join("; ", Run.Actions.Select(a => $"{a.Ms} {a.Who} {a.Command:x}:{a.Op.B:x}"));
        }

        static Bench Scene() => new(43, 1094, 5);

        [Fact]
        public void TheActionsOfAShippedSceneAreFound()
        {
            var b = Scene();
            Assert.Equal(new[] { 8000, 12000, 20000, 28000 }, b.Run.Actions.Where(a => a.Who == Hairam && a.Command == SceneAction.Talk && a.Op.B != 0).Select(a => a.Ms));
            Assert.All(b.Run.Actions, a => Assert.Equal(a.Op, b.Ed.Scripts[a.Slot][a.OpIndex]));
        }

        [Fact]
        public void AGestureIsAddedMovedChangedAndTakenOut()
        {
            var b = Scene();
            string shipped = b.State, before = b.Brief;
            int scripts = b.Ed.Scripts.FreeSlot(), objects = b.Ed.Nonfixed.Objects.Count(o => !o.Removed);
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(Hairam, SceneAction.Gesture, 5), 3210);
            b.Read();
            Assert.True(b.Run.CameraAgrees(b.Path));
            var a = Assert.Single(b.Run.Actions, x => x.Doing == SceneAction.Gesture && x.Target == 5 && x.Command == SceneAction.Activity);
            Assert.Equal((3210, Hairam), (a.Ms, a.Who));
            Assert.Equal(NpcMotion.Gesture(5), b.Who(Hairam).At(3300).Animation);
            Assert.NotEqual(NpcMotion.Gesture(5), b.Who(Hairam).At(3100).Animation);

            // another time: the same timer, no new objects
            b.Ed.ChangeSceneAction(b.Path, b.Run, a, SceneAsk.Do(Hairam, SceneAction.Gesture, 6), 15000);
            b.Read();
            a = Assert.Single(b.Run.Actions, x => x.Command == SceneAction.Activity && x.Doing == SceneAction.Gesture && x.Who == Hairam && x.Target == 6);
            Assert.Equal(15000, a.Ms);
            Assert.Equal(objects + 1, b.Ed.Nonfixed.Objects.Count(o => !o.Removed));

            b.Ed.RemoveSceneAction(b.Run, a);
            b.Read();
            Assert.Equal(before, b.Brief);
            Assert.Equal(scripts, b.Ed.Scripts.FreeSlot());
            Assert.Equal(objects, b.Ed.Nonfixed.Objects.Count(o => !o.Removed));

            for (int i = 0; i < 3; i++) b.Ed.Undo();
            Assert.Equal(shipped, b.State);
            for (int i = 0; i < 3; i++) b.Ed.Redo();
            Assert.Equal(before, b.Read().Brief);
        }

        [Fact]
        public void ACharacterWalksWhereTheyAreToldAndStaysThere()
        {
            var b = Scene();
            int objects = b.Ed.Nonfixed.Objects.Count(o => !o.Removed);
            var from = b.Who(Hairam).At(1000).Position;
            var to = ((int)from.X + 5 * 128, (int)from.Y, (int)from.Z);
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(Hairam, SceneAction.Walk) with { From = from, To = to }, 1000);
            b.Read();
            var a = Assert.Single(b.Run.Actions, x => x.Ms == 1000 && x.Who == Hairam && x.Doing == SceneAction.Walk);
            Assert.InRange(to.Item1 - b.Who(Hairam).At(b.Path.TotalMs).Position.X, 0, 14);          // a lone marker is walked to all the way
            Assert.Equal(b.Who(Hairam).At(b.Path.TotalMs - 1500).Position, b.Who(Hairam).At(b.Path.TotalMs).Position);
            b.Ed.RemoveSceneAction(b.Run, a);
            Assert.Equal(objects, b.Ed.Nonfixed.Objects.Count(o => !o.Removed));       // the markers too
        }

        [Fact]
        public void AWalkOfAnyLengthNeverLeadsBackToItsStart()
        {
            var from = new Vector3(40000, 40000, 500);
            for (int far = 10; far < 12000; far += 7)
                foreach (var (x, y) in new[] { (far, 0), (-far, far / 3), (far / 2, -far), (far, far) })
                {
                    var way = MapEditor.MarkersTo(from, ((int)from.X + x, (int)from.Y + y, 600));
                    var at = new Vector2(from.X, from.Y);
                    foreach (var m in way)
                    {
                        var to = new Vector2(m.X, m.Y);
                        Assert.True(Sees(at, to), $"{far}: the next marker is out of sight");
                        float d = Vector2.Distance(at, to);
                        if (d > 64) at = Vector2.Lerp(at, to, (d - 64) / d);
                    }
                    Assert.InRange(Vector2.Distance(at, new Vector2(from.X + x, from.Y + y)), 0, 100);
                    if (way.Count > 1) Assert.False(Sees(at, new Vector2(way[0].X, way[0].Y)), $"{far}: goes back to the first");
                }
            static bool Sees(Vector2 a, Vector2 b) => Math.Abs(a.X - b.X) <= 0x500 && Math.Abs(a.Y - b.Y) <= 0x500;
        }

        [Fact]
        public void AShippedLineIsSaidLaterAndAnotherTaken()
        {
            var b = Scene();
            var a = b.Run.Actions.First(x => x.Who == Hairam && x.Command == SceneAction.Talk && x.Ms == 12000);
            int other = SceneTalk.All.First(t => t.Npc == Hairam && t.Number != a.Op.B && t.Steps.Any(s => s.Line != 0)).Number;
            b.Ed.ChangeSceneAction(b.Path, b.Run, a, SceneAsk.Say(Hairam, other), a.Ms);
            b.Read();
            Assert.Contains(b.Run.Actions, x => x.Ms == 12000 && x.Op.B == other);
            b.Ed.Undo();
            b.Read();
            a = b.Run.Actions.First(x => x.Who == Hairam && x.Command == SceneAction.Talk && x.Ms == 12000);
            if (a.Op.UsesLink) return;
            b.Ed.ChangeSceneAction(b.Path, b.Run, a, SceneAsk.Say(Hairam, a.Op.B), 16000);
            b.Read();
            Assert.DoesNotContain(b.Run.Actions, x => x.Ms == 12000 && x.Command == SceneAction.Talk);
            Assert.Contains(b.Run.Actions, x => x.Ms == 16000 && x.Op.B == a.Op.B && x.Who == Hairam);
            Assert.Contains(b.Run.Lines, l => l.StartMs == 16000 && l.Speaker == Hairam);
        }

        [Fact]
        public void AStartThatBranchesGetsItsTimerFirstAndKeepsItsLink()
        {
            var b = Scene();
            // a test in the scene's first script: the end may not be reached
            var ops = b.Ed.Scripts[b.Path.StarterSlot].ToList();
            ops.Insert(ops.Count - 1, new TriggerOp(0x1016, 0, 1));
            b.Ed.SetScriptOps(b.Path.StarterSlot, ops.ToArray());
            b.Read();
            string before = b.Brief;
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(Hairam, SceneAction.Pray), 2000);
            b.Read();
            Assert.Equal(TriggerOp.Activate, b.Ed.Scripts[b.Path.StarterSlot][1].Command);
            Assert.True(b.Run.CameraAgrees(b.Path));
            var a = Assert.Single(b.Run.Actions, x => x.Ms == 2000 && x.Doing == SceneAction.Pray && x.Command == SceneAction.Activity);
            b.Ed.RemoveSceneAction(b.Run, a);
            Assert.Equal(before, b.Read().Brief);
            Assert.Equal(ops, b.Ed.Scripts[b.Path.StarterSlot]);
        }

        [Fact]
        public void CharactersAreKeptAwakeInASceneThatDoesNotSaySo()
        {
            var b = Scene();
            b.Ed.SetScriptOps(b.Path.StarterSlot, b.Ed.Scripts[b.Path.StarterSlot].Where(o => o.Command != 0x5C).ToArray());
            b.Read();
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(Hairam, SceneAction.Pray), 2000);
            b.Read();
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(Hairam, SceneAction.Gesture, 7), 4000);
            b.Read();
            Assert.Single(b.Ed.Scripts[b.Path.StarterSlot], o => o.Command == 0x5C && o.B == 1);
            Assert.True(b.Run.CameraAgrees(b.Path));
            Assert.Equal(new[] { 2000, 4000 }, b.Run.Actions.Where(a => a.Who == Hairam && a.Command == SceneAction.Activity).Select(a => a.Ms));
        }

        [Fact]
        public void TheAvatarCanBeToldToo()
        {
            var b = Scene();
            b.Ed.AddSceneAction(b.Path, SceneAsk.Do(0, SceneAction.Gesture, 3), 4000);
            b.Read();
            Assert.Contains(b.Run.Actions, x => x.Ms == 4000 && x.Who == 0 && x.Actor.IsAvatar);
        }
    }
}
