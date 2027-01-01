using System;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Things against walls, paste in place and repeat.</summary>
    public class SmallHelperTests
    {
        static (MapEditor Editor, string Root, MapSpace Space) Open(int map)
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            var types = TypeTable.Load(GamePaths.Find(root, "static/types.dat"));
            return (new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = types, Scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx")) }, root, space);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(0, 1)]
        [InlineData(-1, 0)]
        [InlineData(0, -1)]
        [InlineData(0.6f, 0.8f)]
        public void The_back_touches_the_wall_and_the_rest_is_before_it(float x, float y)
        {
            Vector3 hit = new(5000, 6000, 700), outward = new(x, y, 0), min = new(-10, -4, -20), max = new(30, 8, 40);
            foreach (var back in new Vector2[] { new(0, 1), new(0, -1), new(1, 0), new(-1, 0) })
            {
                var (at, yaw) = WallSide.Stand(hit, outward, min, max, back);
                var corners = Enumerable.Range(0, 8).Select(i => at + KitCatalog.ToMap(new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z), yaw) - hit).ToList();
                Assert.Equal(1, corners.Min(c => Vector3.Dot(c, outward)), 1);
                var along = new Vector3(-y, x, 0);
                Assert.Equal(0, corners.Min(c => Vector3.Dot(c, along)) + corners.Max(c => Vector3.Dot(c, along)), 1);
                Assert.Equal(0, corners.Min(c => c.Z) + corners.Max(c => c.Z), 1);
            }
        }

        [Fact]
        public void Things_on_the_walls_of_the_game_would_go_back_as_they_hang()
        {
            var (ed, root, space) = Open(9);
            using FlxArchive sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx")), bmp = FlxArchive.Open(GamePaths.Find(root, "static/bitmap16.flx"));
            var names = TypeNames.Load(GamePaths.Find(root, "static/typename.flx"));
            var scene = ModelScene.Build(ed.Objects, space, ed.Types, m => m < sap.Count ? sap.Read(m) : null, _ => null);
            int right = 0, wrong = 0;
            foreach (var o in ed.Objects.All.Where(o => !o.Source.Removed && o.Model > 0 && WallSide.Hangs(names[o.Source.Type]) && KitCatalog.UprightYaw(o.Source.Rotation) != null))
            {
                if (scene.Geometry(o.Model) is not { } g) continue;
                float yaw = KitCatalog.UprightYaw(o.Source.Rotation).Value;
                var middle = new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z) + KitCatalog.ToMap((g.BoxMin + g.BoxMax) / 2, yaw);
                // the nearest wall on any of its four sides
                (float T, Vector3 Hit, Vector3 Out)? near = null;
                for (int q = 0; q < 4; q++)
                {
                    var side = q switch { 0 => new Vector3(1, 0, 0), 1 => new(-1, 0, 0), 2 => new(0, 1, 0), _ => new(0, -1, 0) };
                    var d = KitCatalog.ToMap(side, yaw);
                    float half = Vector3.Dot(Vector3.Abs(side), (g.BoxMax - g.BoxMin) / 2);
                    Vector3 from = new(middle.X / 128, MapSpace.WorldYFromObject(middle.Z), space.Row(middle.Y / 128)), dir = Vector3.Normalize(new(d.X, d.Z, space.Row(d.Y) - space.Row(0)));
                    if (ed.Objects.PickModel(scene, space, from, dir, (half + 30) / 128, w => w != o && !WallSide.Hangs(names[w.Source.Type]), out float t) is not { } wall) continue;
                    if (scene.NormalAt(wall, ModelScene.Placement(wall.Source, space), from, dir) is not { } n) continue;
                    var outward = new Vector3(n.X, space.Row(n.Z) - space.Row(0), n.Y);
                    float gap = MathF.Abs(t * 128 - half);
                    if (WallSide.IsWall(outward) && (near == null || gap < near.Value.T)) near = (gap, middle + d * t * 128, outward);
                }
                if (near is not { } at) continue;
                var (_, stood) = WallSide.Stand(at.Hit, at.Out, g.BoxMin, g.BoxMax, WallSide.BackOf(o.Source.Type, names[o.Source.Type]));
                float off = MathF.Abs(MathF.IEEERemainder(stood - yaw, 360));
                if (off < 15) right++; else wrong++;
            }
            TestContext.Current.TestOutputHelper?.WriteLine($"{right} right, {wrong} wrong");
            Assert.True(right > 60 && right > 3 * wrong, $"{right} right, {wrong} wrong");
        }

        [Fact]
        public void Repeat_steps_turns_and_is_one_undo_step()
        {
            var (ed, _, _) = Open(9);
            byte[] before = ed.Fixed.ToBytes();
            var o = ed.Objects.All.First(x => x.Kind == ObjectFileKind.Fixed && !x.Source.Removed && x.Source.MapX is > 50000 and < 60000 && x.Source.MapY is > 50000 and < 60000 && KitCatalog.UprightYaw(x.Source.Rotation) != null);
            var from = new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z);
            var row = ed.Repeat(new[] { o }, 4, new Vector3(100, 20, 8), 0, false);
            Assert.Equal(Enumerable.Range(1, 4).Select(k => from + k * new Vector3(100, 20, 8)), row.Select(c => new Vector3(c.Source.MapX, c.Source.MapY, c.Source.Z)));
            ed.Undo();
            Assert.Equal(before, ed.Fixed.ToBytes());

            // a square: four sides of 200, back where it began
            row = ed.Repeat(new[] { o }, 4, new Vector3(200, 0, 0), 90, false);
            Assert.Equal(from, new Vector3(row[3].Source.MapX, row[3].Source.MapY, row[3].Source.Z));
            Assert.Equal(200, Vector2.Distance(new(row[0].Source.MapX, row[0].Source.MapY), new(row[1].Source.MapX, row[1].Source.MapY)), 1);
            float turned = MapEditor.Yaw(row[0].Source.Rotation) - MapEditor.Yaw(o.Source.Rotation);
            Assert.Equal(90, turned - 360 * MathF.Floor(turned / 360), 1);
            ed.Undo();

            row = ed.Repeat(new[] { o }, 3, new Vector3(300, 0, 0), 0, true);
            int over = o.Source.Z - ed.GroundZ(o.Source.MapX, o.Source.MapY);
            Assert.All(row, c => Assert.InRange(c.Source.Z - ed.GroundZ(c.Source.MapX, c.Source.MapY) - over, -1, 1));
            ed.Undo();
            Assert.Throws<InvalidOperationException>(() => ed.Repeat(new[] { o }, 4, default, 0, false));
            Assert.Throws<InvalidOperationException>(() => ed.Repeat(new[] { o }, 1000, new Vector3(1000, 0, 0), 0, false));
            Assert.Equal(before, ed.Fixed.ToBytes());
        }

        [Fact]
        public void What_was_cut_goes_back_just_as_it_was()
        {
            var (ed, _, _) = Open(9);
            string[] Told() => ed.Nonfixed.Objects.Where(o => !o.Removed).Select(o => { var t = ed.Nonfixed.TreeOf(o); return $"{o.Type} {o.MapX},{o.MapY},{o.Z} {o.Rotation} {o.Flags:X} {o.Link} {string.Join(' ', t.Properties().Select(p => (p.Id, p.A, p.B)))} {t.Inside.Count()}"; }).Order(StringComparer.Ordinal).ToArray();
            var before = Told();
            // a building's furniture: absent until the Avatar comes, with links and scripts among it
            var zones = StandingGround.Furnished(ed.Objects.All.Select(o => o.Source));
            var hidden = ed.Objects.All.First(o => o.Kind == ObjectFileKind.Nonfixed && !o.Source.Removed && zones.Contains(o.Source.Link) && (o.Source.Flags & StandingGround.AbsentFlags) == StandingGround.AbsentFlags);
            var scripted = ed.Objects.All.First(o => o.Kind == ObjectFileKind.Nonfixed && !o.Source.Removed && o.Source.Type >= 0x200 && o.Source.Link > 0 && o.Source.Properties?.TriggerSlots().Any(ed.Scripts.IsUsed) == true
                && Math.Abs(o.Source.MapX - hidden.Source.MapX) < 20000);
            var clip = Prefab.Copy(ed, new[] { hidden, scripted }, 0, false);
            ed.RemoveGroup(new[] { hidden, scripted });
            Assert.NotEqual(before, Told());
            var r = ed.PastePrefab(clip, clip.FromX, clip.FromRow, new PasteOptions { Ground = PrefabGround.None, Exact = (new Vector3(clip.FromX * 128, clip.FromRow * 128, 0), 0), KeepAbsent = true, NewLinks = false, CopyScripts = false });
            Assert.Equal(2, r.Objects.Count);
            Assert.Empty(r.Slots);
            Assert.Equal(before, Told());
        }
    }
}
