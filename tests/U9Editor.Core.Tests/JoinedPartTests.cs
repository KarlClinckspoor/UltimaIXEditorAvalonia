using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class JoinedPartTests
    {
        static (MapEditor Editor, PieceLibrary Library) Open()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            var t = TerrainMap.Load(GamePaths.Find(root, "static/terrain.10"));
            var fx = ObjectMap.Load(GamePaths.Find(root, "static/fixed.10"), ObjectFileKind.Fixed);
            var space = new MapSpace(t.Width, t.Height);
            return (new MapEditor(10, fx, null, SceneObjects.Build(fx, null, space, null), space, new TerrainRaster(t)) { Terrain = t },
                    new PieceLibrary(TypeTable.Load(GamePaths.Find(root, "static/types.dat")), m => m < sap.Count ? sap.Read(m) : null));
        }

        // high over the map, where nothing else is
        static EndMap Ends(MapEditor ed, PieceLibrary lib) => new(lib, ed.Fixed.Objects.Where(o => o.Z > 6000));

        /// <summary>A straight piece and a bend joined to it.</summary>
        static List<SceneObject> Section(MapEditor ed, PieceLibrary lib, Vector3 at, float turn)
        {
            var straight = ed.PlacePiece(new KitPlacement(1410, at, turn));
            var end = Ends(ed, lib).Ends.First(e => e.Object == straight.Source);
            return new() { straight, ed.PlacePiece(EndMap.ByEnd(lib, end, 1422, 0).Placement) };
        }

        [Theory]
        [InlineData(0)]
        [InlineData(35)]
        public void A_copied_section_joins_by_each_of_its_open_ends(float turn)
        {
            var (ed, lib) = Open();
            var made = Section(ed, lib, new Vector3(20000, 20000, 9000), turn);
            var prefab = Prefab.Copy(ed, made, 2, true);
            var part = JoinedPart.Of(lib, prefab);
            Assert.Equal(2, part.Ends.Count);                        // four, and two meet
            var at = Ends(ed, lib).Ends.First(e => e.Open);
            var ways = part.WaysTo(at);
            Assert.Equal(2, ways.Count);
            byte[] before = ed.Fixed.ToBytes();
            foreach (var way in ways)
            {
                var r = ed.PastePrefab(prefab, 0, 0, new PasteOptions { Exact = (way.Position, way.Yaw), Ground = PrefabGround.None });
                Assert.Equal(2, r.Objects.Count);
                var now = Ends(ed, lib).Ends;
                Assert.Equal((8, 2), (now.Count, now.Count(e => e.Open)));
                Assert.NotNull(now.Single(e => e.Object == at.Object && e.Number == at.Number).Joined);
                ed.Undo();
                Assert.Equal(before, ed.Fixed.ToBytes());
            }
        }

        [Fact]
        public void A_group_on_the_map_goes_to_an_end_and_back_with_one_undo()
        {
            var (ed, lib) = Open();
            var first = Section(ed, lib, new Vector3(20000, 20000, 9000), 20);
            var group = Section(ed, lib, new Vector3(30000, 24000, 7000), 75);
            byte[] before = ed.Fixed.ToBytes();
            var map = Ends(ed, lib);
            var at = map.Ends.First(e => e.Open && e.Object == first[1].Source);
            var part = JoinedPart.Of(lib, group);
            var way = part.WaysTo(at)[0];
            var own = group.Select(o => o.Source).ToHashSet();
            Assert.True(part.Overlap(map, way, own) < EndMap.MostOverlap);
            var there = new JoinedPart.Way(0, part.Origin, 0);
            Assert.True(part.Overlap(map, there) > 0.9f);            // where it stands itself
            Assert.Equal(0, part.Overlap(map, there, own));
            ed.JoinGroup(group, part, way);
            var now = Ends(ed, lib);
            Assert.Equal((8, 2), (now.Ends.Count, now.Ends.Count(e => e.Open)));
            Assert.Contains(now.NextOf(own, at.Direction).Object, own);
            ed.Undo();
            Assert.Equal(before, ed.Fixed.ToBytes());
            Assert.Throws<InvalidOperationException>(() => ed.JoinGroup(group, part, way with { Position = new Vector3(-900, 0, 7000) }));
            Assert.Equal(before, ed.Fixed.ToBytes());
        }

        [Theory]
        [InlineData(90, true)]
        [InlineData(180, true)]
        [InlineData(270, true)]
        [InlineData(45, false)]
        public void The_ground_comes_along_at_quarter_turns_only(float yaw, bool comes)
        {
            var (ed, _) = Open();
            var o = ed.Objects.All.First(o => !o.Source.Removed);
            var p = Prefab.Copy(ed, new[] { o }, 2, true);
            for (int i = 0; i < p.Heights.Length; i++) p.Heights[i] = 700 + i;
            // its first point, 20 points from here, by the same turn as the objects
            var position = new Vector3(40 * 128, 40 * 128, 40);
            var others = ed.Objects.All.Where(x => !x.Source.Removed).Select(x => (x, x.Source.Z)).ToList();
            var r = ed.PastePrefab(p, 0, 0, new PasteOptions { Exact = (position, yaw), BlendEdge = false });
            Assert.Equal(comes, r.GroundPasted);
            Assert.Equal(comes ? 0 : 1, r.Notes.Count(n => n.Contains("quarter turns")));
            if (comes)
            {
                var at = position + KitCatalog.ToMap(new Vector3(128, 0, 0), yaw);
                Assert.Equal((700 + 1) * 4 + 40, ed.GroundZ(at.X, at.Y));
            }
            Assert.All(others, x => Assert.Equal(x.Z, x.x.Source.Z));
        }
    }
}
