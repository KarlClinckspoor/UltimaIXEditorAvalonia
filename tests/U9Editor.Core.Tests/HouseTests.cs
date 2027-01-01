using System;
using System.Collections.Generic;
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
    public class HouseTests
    {
        static string Root() { string r = GameFolder.FindNear(AppContext.BaseDirectory)?.Root; Assert.SkipWhen(r == null, "Ultima IX game data not found"); return r; }

        static readonly Lazy<HouseCatalog> catalog = new(() =>
        {
            string root = Root();
            using var models = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            return HouseCatalog.Build(new[] { (9, (IReadOnlyList<MapObject>)new[] { ObjectMap.Load(GamePaths.Find(root, "static/fixed.9"), ObjectFileKind.Fixed), ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.9"), ObjectFileKind.Nonfixed) }.SelectMany(m => m.Objects).ToList()) },
                TypeTable.Load(GamePaths.Find(root, "static/types.dat")), TypeNames.Load(GamePaths.Find(root, "static/typename.flx")), i => i >= 0 && i < models.Count ? models.Read(i) : null);
        });

        static MapEditor Open(int map)
        {
            string root = Root();
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t))
            { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root), Scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx")) };
        }

        [Fact]
        public void A_hut_has_its_roof_and_a_city_wall_is_no_house()
        {
            var hut = catalog.Value.Houses.First(h => h.Main.Type == 3931);
            Assert.True(hut.IsHouse);
            Assert.Contains(hut.Body, o => o.Type == 3932);
            Assert.Contains(catalog.Value.Houses, h => h.Name.StartsWith("wall, brown stone", StringComparison.Ordinal) && !h.IsHouse && h.Places.Count > 5);
            Assert.InRange(catalog.Value.Houses.Count(h => h.IsHouse), 60, 200);
            // no plants of a garden below the house on a slope
            Assert.All(catalog.Value.Houses, h => Assert.All(h.Furniture.Where(o => o.Type != Spawns.DetectorType), o => Assert.True(o.Z >= h.Body.Min(b => b.Z) - 24)));
            // no object is in two houses
            Assert.Equal(catalog.Value.Houses.Sum(h => h.Shown.Count() + h.Furniture.Count), catalog.Value.Houses.SelectMany(h => h.Shown.Concat(h.Furniture)).Distinct().Count());
        }

        [Fact]
        public void Parts_go_back_where_they_were()
        {
            var ed = Open(9);
            byte[] before = ed.Fixed.ToBytes();
            int tried = 0;
            foreach (var h in catalog.Value.Houses.Where(h => h.IsHouse && h.Body.Count is > 1 and < 7))
                foreach (var part in catalog.Value.PartsFor(h.Main.Type).Where(p => p.Exact))
                {
                    var with = ed.Objects.All.First(o => o.Source.Type == h.Main.Type && o.Source.MapX == h.Main.MapX && o.Source.MapY == h.Main.MapY).Source;
                    if (part.With.MapX != with.MapX || part.With.MapY != with.MapY || part.With.Z != with.Z) continue;
                    Assert.True(HouseCatalog.Stands(ed, with, part));
                    var r = HouseCatalog.Add(ed, with, new[] { part });
                    var o = Assert.Single(r.Objects).Source;
                    Assert.Equal(part.Example.Type, o.Type);
                    Assert.InRange(Vector3.Distance(new(o.MapX, o.MapY, o.Z), new(part.Example.MapX, part.Example.MapY, part.Example.Z)), 0, 2);
                    Assert.InRange(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(o.Rotation), Quaternion.Normalize(part.Example.Rotation))), 0.9999f, 1.001f);
                    ed.Undo();
                    tried++;
                }
            Assert.InRange(tried, 20, 2000);
            Assert.Equal(before, ed.Fixed.ToBytes());
        }

        [Fact]
        public void Parts_turn_with_the_wall()
        {
            var ed = Open(9);
            var roof = catalog.Value.PartsFor(3931).First(p => p.Type == 3932);
            Assert.True(roof.Always && roof.Seen > 1 && roof.Seen <= roof.Of);
            var walls = ed.Place(ObjectFileKind.Fixed, 3931, new Vector3(60000, 60000, 3000), 0);
            ed.Rotate(walls, MapEditor.Turned(walls.Source.Rotation, 90));
            Assert.False(HouseCatalog.Stands(ed, walls.Source, roof));
            var o = Assert.Single(HouseCatalog.Add(ed, walls.Source, new[] { roof }).Objects).Source;
            Assert.True(HouseCatalog.Stands(ed, walls.Source, roof));
            Assert.Equal((60000, 60000), (o.MapX, o.MapY));
            Assert.InRange(MathF.Abs(MathF.IEEERemainder(MapEditor.Yaw(o.Rotation) - MapEditor.Yaw(walls.Source.Rotation) - roof.Turn, 360)), 0, 0.5f);
        }

        [Fact]
        public void A_furnished_house_keeps_its_zone_on_another_map_and_stays_level()
        {
            var ed = Open(46);
            var h = catalog.Value.Houses.First(h => h.IsHouse && h.Furniture.Any(o => o.Type == Spawns.DetectorType && o.Link > 0) && h.Furniture.Count > 20 && h.Body.Count == 3);
            var ground = new TerrainRaster(TerrainMap.Load(GamePaths.Find(Root(), "static/terrain.9")));
            var p = HouseCatalog.ToPrefab(h, true, (x, y) => (int)MathF.Round(ground.HeightAt(x / 128f, y / 128f) * 4), ed.Scripts);
            var r = ed.PastePrefab(p, 100, 100, new PasteOptions { ObjectsFollowGround = false });
            Assert.Equal(p.Objects.Count, r.Objects.Count + r.People);
            var up = r.Objects.Zip(p.Objects.Where(o => o.Tree.Type >= 512), (a, b) => a.Source.Z - b.Z).Distinct().ToList();
            Assert.Single(up);
            var zone = r.Objects.Select(o => o.Source).First(o => o.Type == Spawns.DetectorType && o.Link > 0);
            Assert.InRange(zone.Link, MapEditor.FirstWipedLink, MapEditor.LastWipedLink);
            Assert.Contains(r.Objects, o => o.Source.Type != Spawns.DetectorType && o.Source.Link == zone.Link && (o.Source.Flags & StandingGround.AbsentFlags) == StandingGround.AbsentFlags);
            Assert.All(zone.Properties.TriggerSlots(), s => Assert.True(ed.Scripts.IsUsed(s)));
            var bare = HouseCatalog.ToPrefab(h, false, (x, y) => 0, ed.Scripts);
            Assert.Equal(h.Shown.Count(), bare.Objects.Count);
        }
    }
}
