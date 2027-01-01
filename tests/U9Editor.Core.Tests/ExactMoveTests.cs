using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Exact moves and turns, groups, the arrows and rings, and picking from under the ground.</summary>
    public sealed class ExactMoveTests : IDisposable
    {
        readonly string folder = Directory.CreateTempSubdirectory("u9groups").FullName;
        public void Dispose() => Directory.Delete(folder, true);

        static MapEditor Earth()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return MapFiles.Open(g, 14).Item1;
        }

        static SceneObject[] Some(MapEditor ed, int n) => ed.Objects.All.Where(o => o.Kind == ObjectFileKind.Fixed && !o.Source.Removed)
            .OrderBy(o => Math.Abs(o.Source.MapX - ed.Fixed.Width * ObjectMap.ChunkUnits / 2)).Take(n).ToArray();

        static void Near(Quaternion a, Quaternion b) => Assert.True(MathF.Abs(Quaternion.Dot(a, b)) > 0.99999f, $"{a} {b}");

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(30, -20, 100)]
        [InlineData(-170, 85, -45)]
        [InlineData(0, 90, 40)]
        [InlineData(0, -90, 40)]
        public void ThreeAnglesAreARotationAndBack(float x, float y, float z)
        {
            var q = MapEditor.FromAngles(x, y, z);
            var a = MapEditor.Angles(q);
            Near(q, MapEditor.FromAngles(a.X, a.Y, a.Z));
            Assert.Equal(y, a.Y, 1);
            Assert.Equal(z, a.Z, 1);
            if (MathF.Abs(y) < 89) Assert.Equal(MapEditor.Yaw(q), a.Z, 2);
            // a turn about the upright adds to Z only
            var t = MapEditor.Angles(MapEditor.Turned(q, 10));
            Assert.Equal(0, MathF.IEEERemainder(t.Z - a.Z - 10, 360), 1);
        }

        [Fact]
        public void SeveralObjectsMoveAndTurnAsOnePieceAndUndoAtOnce()
        {
            var ed = Earth();
            var g = Some(ed, 5);
            var before = g.Select(o => (P: new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z), o.Source.Rotation)).ToArray();
            var about = MapEditor.TurningPoint(g);
            var q = MapEditor.FromAngles(20, 0, 30);
            ed.MoveRigid(g, new Vector3(10, -20, 40), q, about);
            for (int i = 0; i < g.Length; i++)
            {
                var at = about + Vector3.Transform(before[i].P - about, q) + new Vector3(10, -20, 40);
                Assert.True(Vector3.Distance(at, new Vector3(g[i].Source.MapX, g[i].Source.MapY, g[i].Source.Z)) < 1);
                Near(Quaternion.Concatenate(before[i].Rotation, q), g[i].Source.Rotation);
            }
            ed.Undo();
            Assert.Equal(before.Select(b => b.P), g.Select(o => new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z)));
            Assert.Null(ed.UndoDescription);
        }

        [Fact]
        public void AMovePastTheEdgeKeepsTheObjectsTogether()
        {
            var ed = Earth();
            var g = Some(ed, 4);
            var gap = g.Select(o => o.Source.MapX - g[0].Source.MapX).ToArray();
            ed.MoveRigid(g, new Vector3(10_000_000, 0, 0), null, default);
            Assert.Equal(gap, g.Select(o => o.Source.MapX - g[0].Source.MapX));
            Assert.Equal(ed.Fixed.Width * ObjectMap.ChunkUnits - 1, g.Max(o => o.Source.MapX));
        }

        [Fact]
        public void ARunOfStepsIsOneUndoStep()
        {
            var ed = Earth();
            var o = Some(ed, 1);
            int x = o[0].Source.MapX;
            long run = 0;
            for (int i = 1; i <= 5; i++) { int to = i; run = ed.Instead(run, () => ed.MoveRigid(o, new Vector3(x + to * 16 - o[0].Source.MapX, 0, 0), null, default)); }
            Assert.Equal(x + 80, o[0].Source.MapX);
            // one that is refused leaves the last
            Assert.Throws<InvalidOperationException>(() => ed.Instead(run, () => throw new InvalidOperationException()));
            Assert.Equal(x + 80, o[0].Source.MapX);
            // back at the start nothing is left to undo, and the step before is not taken for the run's
            run = ed.Instead(run, () => ed.MoveRigid(o, default, null, default));
            Assert.Equal(0, run);
            Assert.Equal(x, o[0].Source.MapX);
            Assert.Null(ed.UndoDescription);
        }

        [Fact]
        public void OnlyWhatStandsOnTheGroundFollowsIt()
        {
            var ed = Earth();
            var o = Some(ed, 1)[0];
            int dx = Enumerable.Range(1, 40).Select(i => i * 128).First(d => ed.GroundZ(o.Source.MapX + d, o.Source.MapY) != ed.GroundZ(o.Source.MapX, o.Source.MapY));
            int ground = ed.GroundZ(o.Source.MapX, o.Source.MapY), there = ed.GroundZ(o.Source.MapX + dx, o.Source.MapY);
            ed.Move(o, o.Source.MapX, o.Source.MapY, ground);
            Assert.Equal(there - ground, ed.GroundShift(new[] { o }, dx, 0));
            ed.Move(o, o.Source.MapX, o.Source.MapY, ground + 300);
            Assert.Equal(0, ed.GroundShift(new[] { o }, dx, 0));
        }

        [Fact]
        public void GroupsAreSavedWithThePlacesOfWhatIsInThem()
        {
            var ed = Earth();
            ed.LoadGroups(folder);
            var g = Some(ed, 5);
            Assert.Throws<InvalidOperationException>(() => ed.MakeGroup(g.Take(1)));
            ed.MakeGroup(g.Take(2));
            Assert.True(ed.HasChanges);
            Assert.Equal(3, ed.MakeGroup(g.Skip(1).Take(2)).Count);        // the first two come along
            Assert.Equal(3, ed.GroupOf(g[0]).Count);
            Assert.Null(ed.GroupOf(g[4]));
            var copies = ed.DuplicateGroup(ed.GroupOf(g[0]), 128, 0);
            Assert.Equal(copies.ToHashSet(), ed.GroupOf(copies[0]).ToHashSet());
            ed.MoveRigid(ed.GroupOf(g[0]), new Vector3(0, 0, 77), null, default);
            string f = Path.Combine(folder, "f"), n = Path.Combine(folder, "n");
            Assert.Contains(Path.Combine(folder, MapEditor.GroupsFile), ed.Save(f, n));
            Assert.False(ed.HasChanges);

            var fx = ObjectMap.Load(f, ObjectFileKind.Fixed);
            var again = new MapEditor(14, fx, ed.Nonfixed, SceneObjects.Build(fx, ed.Nonfixed, ed.Space, null), ed.Space, ed.Raster);
            again.LoadGroups(folder);
            var same = again.Objects.All.First(o => o.Source.Type == g[0].Source.Type && o.Source.MapX == g[0].Source.MapX && o.Source.MapY == g[0].Source.MapY && o.Source.Z == g[0].Source.Z);
            Assert.Equal(3, again.GroupOf(same).Count);
            Assert.Equal(1, again.TakeApart(new[] { same }));
            Assert.Null(again.GroupOf(same));
        }

        [Fact]
        public void ADeletedMemberComesBackToItsGroup()
        {
            var ed = Earth();
            var g = Some(ed, 3);
            ed.MakeGroup(g);
            ed.Remove(g[0]);
            Assert.Equal(2, ed.GroupOf(g[1]).Count);
            ed.Undo();
            Assert.Equal(3, ed.GroupOf(g[1]).Count);
        }

        [Fact]
        public void APropertyAndALinkGoToAllThatCanHaveThem()
        {
            var ed = Earth();
            var things = ed.Objects.All.Where(o => o.Kind == ObjectFileKind.Nonfixed && !o.Source.Removed && o.Source.Type >= 0x200 && ed.PropertiesOf(o.Source).All(p => p.Id != 0x4E)).Take(3).ToList();
            var all = things.Concat(Some(ed, 2)).ToList();
            Assert.Equal(3, ed.PutProperty(all, 0x4E, 5, 6));
            Assert.All(things, o => Assert.Equal((5, 6), ed.PropertiesOf(o.Source).Where(p => p.Id == 0x4E).Select(p => (p.A, p.B)).Single()));
            Assert.Equal(3, ed.TakeProperty(all, 0x4E));
            Assert.Equal(3, ed.SetObjectLinks(all, 23456));
            for (int i = 0; i < 3; i++) ed.Undo();
            Assert.Null(ed.UndoDescription);
            Assert.All(things, o => Assert.NotEqual(23456, o.Source.Link));
        }

        // ---- the arrows and rings

        static readonly MapSpace space = new(64, 64);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnArrowUnderTheMouseIsFoundAndDraggedAlongItsLine(bool fly)
        {
            var cam = new OrbitCamera { Target = new Vector3(30, 10, 30), Yaw = 33, Pitch = 35, Distance = 20 };
            if (fly) cam.SetFly(true);
            var g = new Gizmo(cam, space, 800, 600);
            var c = Gizmo.ToMap(new Vector3(30, 10, 30), space);
            for (int a = 0; a < 3; a++)
            {
                var from = c + Gizmo.Axes[a] * g.Length(c) * 0.7f;
                var p = g.Screen(from).Value;
                Assert.Equal(a, g.ArrowAt(p, c));
                Assert.Equal(g.Length(c) * 0.7f, g.Along(p, c, a).Value, 2);
                Assert.Equal(3, g.Along(g.Screen(c + Gizmo.Axes[a] * 3).Value, c, a).Value, 2);
            }
            Assert.Equal(-1, g.ArrowAt(new Vector2(5, 5), c));
            Assert.Equal(-1, g.ArrowAt(g.Screen(c).Value + new Vector2(3, -5), c));       // the object itself, however small
        }

        [Theory]
        [InlineData(35)]
        [InlineData(3)]     // from here the ring round the upright is seen from its edge
        public void ARingTurnsTheWayTheMouseGoes(float pitch)
        {
            var cam = new OrbitCamera { Target = new Vector3(30, 10, 30), Yaw = 33, Pitch = pitch, Distance = 20 };
            var g = new Gizmo(cam, space, 800, 600);
            var c = Gizmo.ToMap(new Vector3(30, 10, 30), space);
            for (int a = 0; a < 3; a++)
            {
                var ring = g.Ring(c, a);
                // the place of the ring nearest to the eye
                int near = Enumerable.Range(0, 48).MinBy(i => Vector3.Distance(Gizmo.ToMap(cam.Eye, space), ring[i]));
                Vector2 from = g.Screen(ring[near]).Value, to = g.Screen(ring[(near + 1) % 48]).Value;
                Assert.InRange(g.Turn(from, to, c, a), 5.5f, 9.5f);      // a 48th of a turn is 7.5
                Assert.InRange(g.Turn(to, from, c, a), -9.5f, -5.5f);
            }
        }

        // ---- picking under the ground

        [Fact]
        public void FromUnderTheGroundTheRayGoesOnUntilItComesOut()
        {
            var t = new TerrainMap(64, 64, "flat");
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) t.SetPoint(x, y, t.GetPoint(x, y).WithHeight(320).WithHole(x == 30));
            var r = new TerrainRaster(t);
            var up = Vector3.Normalize(new Vector3(1, 0.5f, 0));
            var hit = TerrainPicker.Pick(r, space, new Vector3(10, 5, 20), up);
            Assert.True(hit.Hit);
            Assert.Equal(20f, hit.World.X, 1);       // 5 up, 10 along
            Assert.False(TerrainPicker.Pick(r, space, new Vector3(10, 5, 20), Vector3.UnitX).Hit);       // it stays under
            // a hole is ground to the brush, and open to the eye
            var down = new Vector3(0, -1, 0);
            Assert.True(TerrainPicker.Pick(r, space, new Vector3(30.5f, 50, 20), down).Hit);
            Assert.False(TerrainPicker.Pick(r, space, new Vector3(30.5f, 50, 20), down, throughHoles: true).Hit);
            Assert.True(TerrainPicker.Pick(r, space, new Vector3(31.5f, 50, 20), down, throughHoles: true).Hit);
        }
    }
}
