using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class FitFacesTests
    {
        static (MapEditor Ed, FaceFitting Fit, Func<int, (Vector3 Min, Vector3 Max)> Box) Open()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var t = TerrainMap.Load(GamePaths.Find(root, "static/terrain.9"));
            var fx = ObjectMap.Load(GamePaths.Find(root, "static/fixed.9"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.9"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            var types = TypeTable.Load(GamePaths.Find(root, "static/types.dat"));
            var models = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            byte[] Read(int i) => i >= 0 && i < models.Count ? models.Read(i) : null;
            var ed = new MapEditor(9, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = types, Templates = new ObjectTemplates(root) };
            return (ed, new FaceFitting(o => o.Source.Model >= 0 ? o.Source.Model : types[o.Source.Type].DefaultModel, Read), type => KitCatalog.Bounds(types[type].DefaultModel, Read).Value);
        }

        static Vector3 At(SceneObject o) => new(o.Source.MapX, o.Source.MapY, o.Source.Z);

        /// <summary>A place on an object's model, given as parts of its box.</summary>
        static Vector3 On(SceneObject o, (Vector3 Min, Vector3 Max) box, float x, float y, float z) => At(o) + Vector3.Transform(box.Min + (box.Max - box.Min) * new Vector3(x, y, z), o.Source.Rotation);

        [Theory]
        [InlineData(37f)]
        [InlineData(-120f)]
        [InlineData(0f)]
        public void A_wall_put_down_anyhow_meets_the_next_and_lies_in_line(float turned)
        {
            var (ed, fit, boxOf) = Open();
            const int wall = 666;
            var box = boxOf(wall);
            bool alongX = box.Max.X - box.Min.X > box.Max.Y - box.Min.Y;
            Vector3 Spot(SceneObject o, float along, float across) => On(o, box, alongX ? along : across, alongX ? across : along, 0.5f);
            Vector3 Ray(SceneObject o) => Vector3.Transform(alongX ? Vector3.UnitY : Vector3.UnitX, o.Source.Rotation);       // from the near long side
            var a = ed.Place(ObjectFileKind.Fixed, wall, new Vector3(60000, 60000, 3000), 20);
            var b = ed.Place(ObjectFileKind.Fixed, wall, new Vector3(60900, 60500, 3100), 20 + turned);
            byte[] before = ed.Fixed.ToBytes();

            // the far end of A, the near end of B
            var endA = fit.FaceAt(a, Spot(a, 0.9f, 0), Ray(a), FitWay.Meet, false);
            var endB = fit.FaceAt(b, Spot(b, 0.1f, 0), Ray(b), FitWay.Meet, false);
            var along = Vector3.Normalize(Vector3.Transform(alongX ? Vector3.UnitX : Vector3.UnitY, a.Source.Rotation));
            Assert.InRange(Vector3.Dot(endA.Normal, along), 0.99f, 1.001f);
            var move = FaceFitting.MoveTo(endB, endA, FitWay.Meet, true, 0);
            ed.MoveEach(new[] { ((IReadOnlyList<SceneObject>)new[] { b }, move) }, "fit");
            endB = fit.FaceAt(b, Spot(b, 0.1f, 0), Ray(b), FitWay.Meet, false);
            Assert.InRange(Vector3.Dot(endB.Normal, endA.Normal), -1.001f, -0.9999f);
            Assert.InRange(MathF.Abs(Vector3.Dot(endB.At - endA.At, endA.Normal)), 0, 1.5f);
            Assert.Equal(3100, b.Source.Z);          // only square to the face

            var sideA = fit.FaceAt(a, Spot(a, 0.4f, 0), Ray(a), FitWay.InLine, false);
            var sideB = fit.FaceAt(b, Spot(b, 0.4f, 0), Ray(b), FitWay.InLine, false);
            Assert.InRange(MathF.Abs(Vector3.Dot(sideA.Normal, along)), 0, 0.05f);
            ed.MoveEach(new[] { ((IReadOnlyList<SceneObject>)new[] { b }, FaceFitting.MoveTo(sideB, sideA, FitWay.InLine, true, 0)) }, "fit");
            sideB = fit.FaceAt(b, Spot(b, 0.4f, 0), Ray(b), FitWay.InLine, false);
            Assert.InRange(MathF.Abs(Vector3.Dot(sideB.At - sideA.At, sideA.Normal)), 0, 1.5f);
            // and the ends still meet
            endB = fit.FaceAt(b, Spot(b, 0.1f, 0), Ray(b), FitWay.Meet, false);
            Assert.InRange(MathF.Abs(Vector3.Dot(endB.At - endA.At, endA.Normal)), 0, 2f);
            ed.Undo();
            ed.Undo();
            Assert.Equal(before, ed.Fixed.ToBytes());
        }

        [Fact]
        public void Every_straight_wall_of_the_game_has_two_ends_and_two_sides()
        {
            var (ed, fit, boxOf) = Open();
            int n = 0, flat = 0;
            foreach (int type in Enumerable.Range(512, ed.Types.Loaded - 512))
            {
                string name = TypeCatalog.Called(type, null) ?? "";
                if (!name.Contains("wall,", StringComparison.Ordinal) || name.Contains("house", StringComparison.Ordinal)) continue;
                (Vector3 Min, Vector3 Max) box;
                try { box = boxOf(type); } catch (InvalidOperationException) { continue; }
                var s = box.Max - box.Min;
                if (MathF.Max(s.X, s.Y) < 2 * MathF.Min(s.X, s.Y)) continue;
                var o = ed.Place(ObjectFileKind.Fixed, type, new Vector3(60000, 60000, 3000), 30);
                bool x = s.X > s.Y;
                foreach (float end in new[] { 0.05f, 0.95f })
                {
                    var f = fit.FaceAt(o, On(o, box, x ? end : 0, x ? 0 : end, 0.5f), Vector3.Transform(x ? Vector3.UnitY : Vector3.UnitX, o.Source.Rotation), FitWay.Meet, false);
                    var outward = Vector3.Transform((x ? Vector3.UnitX : Vector3.UnitY) * (end < 0.5f ? -1 : 1), o.Source.Rotation);
                    Assert.True(Vector3.Dot(f.Normal, outward) > 0.99f, $"{type} {name} {end}: looks {f.Normal}");
                    float most = Vector3.Dot(On(o, box, x ? MathF.Round(end) : 0.5f, x ? 0.5f : MathF.Round(end), 0.5f) - f.At, outward);
                    Assert.True(most > -2 && most < MathF.Max(s.X, s.Y) / 4 + 2, $"{type} {name}: its end lies {most} in");
                    if (!f.OfBox) flat++;
                }
                ed.Undo();
                n++;
            }
            Assert.InRange(n, 20, 200);
            Assert.InRange(flat, n / 2, 2 * n);
        }

        [Fact]
        public void Walls_with_leaning_sides_stay_level_and_several_follow_one()
        {
            var (ed, fit, _) = Open();
            SceneObject Wall(int x, int y, float yaw) => ed.Place(ObjectFileKind.Fixed, 2324, new Vector3(x, y, 3000), yaw);
            SceneObject a = Wall(60000, 60000, 0), b = Wall(60700, 60500, -30), c = Wall(61300, 59700, 75);
            // the sloping front as a click on it finds it
            var front = fit.FaceAt(a, new Vector3(60050, 60062, 3020), new Vector3(0, -0.8f, -0.6f), FitWay.InLine, false);
            Assert.InRange(front.Normal.Z, 0.05f, 0.2f);
            ed.MoveEach(new[] { b, c }.Select(o => ((IReadOnlyList<SceneObject>)new[] { o }, FaceFitting.MoveTo(fit.LongSide(o, front.Normal), front, FitWay.InLine, true, 0))).ToList(), "in line");
            foreach (var o in new[] { b, c })
            {
                Assert.Equal(3000, o.Source.Z);
                Assert.InRange(o.Source.MapY, 59999, 60001);
                Assert.InRange(MathF.Abs(MathF.IEEERemainder(MapEditor.Yaw(o.Source.Rotation), 180)), 0, 0.1f);
            }
            ed.Undo();
            Assert.Equal(60500, b.Source.MapY);
            Assert.Equal(59700, c.Source.MapY);
        }

        [Fact]
        public void Gap_and_faces_that_do_not_fit()
        {
            var (ed, fit, boxOf) = Open();
            var a = ed.Place(ObjectFileKind.Fixed, 666, new Vector3(60000, 60000, 3000), 0);
            var b = ed.Place(ObjectFileKind.Fixed, 666, new Vector3(60900, 60500, 3000), 40);
            FitFace fa = fit.LongSide(a, Vector3.UnitX), fb = fit.LongSide(b, fa.Normal);
            Assert.Throws<InvalidOperationException>(() => FaceFitting.MoveTo(fb, fa, FitWay.InLine, false, 0));
            var m = FaceFitting.MoveTo(fb, fa, FitWay.InLine, true, 16);
            Assert.InRange(Vector3.Dot(m.Of(fb.At) - fa.At, fa.Normal), 15.9f, 16.1f);
            var level = fb with { Normal = Vector3.UnitZ };
            Assert.Throws<InvalidOperationException>(() => FaceFitting.MoveTo(level, fa, FitWay.Meet, true, 0));
            Assert.Throws<InvalidOperationException>(() => FaceFitting.MoveTo(fa with { }, fa, FitWay.Meet, false, 0));
        }
    }
}
