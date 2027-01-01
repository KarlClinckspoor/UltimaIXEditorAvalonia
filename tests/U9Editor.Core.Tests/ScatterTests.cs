using System;
using System.Diagnostics;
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
    public class ScatterTests
    {
        static readonly int[] Trees = { 4274, 4272 };

        static (MapEditor Editor, Func<int, byte[]> Models) Open(int map)
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return (new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")) },
                    m => m >= 0 && m < sap.Count ? sap.Read(m) : null);
        }

        static Vector2 At(MapObject o) => new(o.MapX / 128f, o.MapY / 128f);

        [Fact]
        public void A_stroke_keeps_its_rules_and_is_one_undo_step()
        {
            var (ed, models) = Open(9);
            byte[] before = ed.Fixed.ToBytes(), items = ed.Nonfixed.ToBytes();
            var old = ed.Objects.All.Where(o => !o.Source.Removed).Select(o => o.Source).ToHashSet();
            var brush = new ScatterBrush { Types = Trees, Radius = 8, Apart = 2.5f, Steepest = 20, File = ObjectFileKind.Fixed };
            var stroke = new ScatterStroke(ed, brush, 470, 520, models, seed: 1);
            for (int x = 470; x <= 500; x += 4) stroke.Dab(x, 520);
            stroke.End("scatter trees");
            var made = ed.Fixed.Objects.Where(o => !o.Removed && !old.Contains(o)).ToList();
            Assert.Equal(stroke.Count, made.Count);
            Assert.InRange(made.Count, 20, 120);
            Assert.Equal(Trees.Order(), made.Select(o => o.Type).Distinct().Order());
            var all = ed.Objects.All.Where(o => !o.Source.Removed && Trees.Contains(o.Source.Type)).Select(o => o.Source).ToList();
            foreach (var o in made)
            {
                var p = At(o);
                Assert.InRange(Vector2.Distance(p, new Vector2(Math.Clamp(p.X, 470, 498), 520)), 0, 8.1f);
                Assert.All(all, b => Assert.True(b == o || Vector2.Distance(At(b), p) > 2.45f));
                Assert.InRange(ed.Raster.SlopeAt((int)p.X, (int)p.Y) * 180 / MathF.PI, 0, 20.1f);
                Assert.True(ed.Raster.HeightAt(p.X, p.Y) > ed.Terrain.WaterHeight);
                Assert.Equal(ed.GroundZ(o.MapX, o.MapY), o.Z);
            }
            Assert.True(made.Select(o => MathF.Round(MapEditor.Yaw(o.Rotation) / 10)).Distinct().Count() > 8);
            Assert.Equal("scatter trees", ed.UndoDescription);
            ed.Undo();
            Assert.Equal(before, ed.Fixed.ToBytes());
            Assert.Equal(items, ed.Nonfixed.ToBytes());
            ed.Redo();
            Assert.Equal(made.Count, ed.Objects.All.Count(o => !o.Source.Removed && !old.Contains(o.Source)));
            // and taken away again
            var erase = new ScatterStroke(ed, brush, 485, 520, models);
            int gone = erase.Erase(485, 520);
            Assert.InRange(gone, 1, made.Count);
            Assert.DoesNotContain(ed.Objects.All, o => !o.Source.Removed && Trees.Contains(o.Source.Type) && Vector2.Distance(At(o.Source), new Vector2(485, 520)) < 8);
        }

        [Fact]
        public void Nothing_goes_into_houses_water_or_other_ground()
        {
            var (ed, models) = Open(9);
            var throne = ed.Objects.All.Single(o => !o.Source.Removed && o.Source.Type == 2894);      // in Castle British
            var at = At(throne.Source);
            var brush = new ScatterBrush { Types = Trees, Radius = 2, Apart = 0.5f, Steepest = 90, File = ObjectFileKind.Fixed };
            // but for two hollows in the thick wall behind it, that the castle's model has
            int had = ed.Fixed.Objects.Count();
            for (int k = 0; k < 40; k++) new ScatterStroke(ed, brush, at.X, at.Y, models, seed: k).Dab(at.X, at.Y);
            Assert.All(ed.Fixed.Objects.Skip(had), o => Assert.InRange(o.MapY - throne.Source.MapY, 240, 256));
            Assert.InRange(ed.Fixed.Objects.Count() - had, 0, 2);
            brush.Clear = false;
            Assert.NotEqual(0, new ScatterStroke(ed, brush, at.X, at.Y, models).Dab(at.X, at.Y));
            ed.Undo();
            // the corner of Britannia is sea
            Assert.Equal(0, new ScatterStroke(ed, brush, 10, 10, models).Dab(10, 10));
            // on one ground only
            brush.Radius = 12;
            brush.SameGround = true;
            int ground = ed.Raster[470, 520].Texture, n = ed.Fixed.Objects.Count();
            new ScatterStroke(ed, brush, 470, 520, models).Dab(470, 520);
            var made = ed.Fixed.Objects.Skip(n).ToList();
            Assert.NotEmpty(made);
            Assert.All(made, o => Assert.Equal(ground, ed.Raster[o.MapX / 128, o.MapY / 128].Texture));
        }

        [Fact]
        public void A_person_cannot_be_scattered()
        {
            var (ed, _) = Open(9);
            Assert.Throws<InvalidOperationException>(() => new ScatterStroke(ed, new ScatterBrush { Types = new[] { 0 }, File = ObjectFileKind.Nonfixed, Clear = false }, 470, 520, null).Dab(470, 520));
        }
    }
}
