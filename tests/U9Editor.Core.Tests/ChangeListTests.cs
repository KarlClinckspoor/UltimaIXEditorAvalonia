using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ChangeListTests
    {
        static (GameFolder Game, CheckedGame Original) Open()
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            var g = !string.IsNullOrEmpty(env) ? GameFolder.TryOpen(env) : GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return (g, ProblemCheck.Read(g).Original);
        }

        [Theory]
        [InlineData(ObjectFileKind.Fixed)]
        [InlineData(ObjectFileKind.Nonfixed)]
        public void Each_edit_is_told_once_as_what_it_was(ObjectFileKind kind)
        {
            var (g, original) = Open();
            var map = ObjectMap.Read(original.Objects(9, kind).ToBytes(), kind);
            List<GameChange> Changes() => ChangeList.Of(ProblemCheck.Read(g, (n, k) => (n, k) == (9, kind) ? map : original.Objects(n, k)).Now, original);
            Assert.Empty(Changes());
            var free = map.Objects.Where(o => o.Type >= 0x200 && map.CanLeaveChunk(o)).ToList();

            var moved = free[100];
            float was = (float)moved.PointX;
            moved.MoveTo(moved.MapX + 300, moved.MapY, moved.Z);
            var far = free[200];                                     // to another square of the file
            far.MoveTo((far.MapX + 9000) % (1024 * 128), far.MapY, far.Z);
            var turned = free[300];
            turned.SetRotation(MapEditor.Turned(turned.Rotation, 37));
            var gone = free[400];
            var (type, x) = (gone.Type, (float)gone.PointX);
            map.Remove(gone);
            var copy = map.Duplicate(free[500], free[500].MapX + 900, free[500].MapY, free[500].Z);

            var found = Changes();
            Assert.Equal(5, found.Count);
            Assert.All(found, c => Assert.Equal((9, kind), (c.Map, c.File)));
            var moves = found.Where(c => c.Kind == ChangeKind.Moved).ToList();
            Assert.Equal(new[] { (float)moved.PointX, (float)far.PointX }.Order(), moves.Select(c => c.X).Order());
            Assert.Contains(FormattableString.Invariant($"it was at ({was:0.#}, "), moves.Single(c => c.X == (float)moved.PointX).Text);
            var change = Assert.Single(found, c => c.Kind == ChangeKind.Changed);
            Assert.Equal((turned.Type, (float)turned.PointX), (change.Type, change.X));
            Assert.EndsWith(": turned.", change.Text);
            Assert.Equal((type, x), found.Where(c => c.Kind == ChangeKind.Gone).Select(c => (c.Type, c.X)).Single());
            Assert.Equal((copy.Type, (float)copy.PointX), found.Where(c => c.Kind == ChangeKind.New).Select(c => (c.Type, c.X)).Single());
        }

        [Fact]
        public void Links_properties_and_types_are_named()
        {
            var (g, original) = Open();
            var map = ObjectMap.Read(original.Objects(9, ObjectFileKind.Nonfixed).ToBytes(), ObjectFileKind.Nonfixed);
            var a = map.Objects.First(o => o.Type >= 0x200 && o.Link == 0);
            map.SetLink(a, 4321);
            var b = map.Objects.First(o => o.Type >= 0x200 && o != a && map.PropertiesOf(o).Count == 0);
            map.AddProperty(b, PropertyNames.Home, 3, 4);
            var c = map.Objects.First(o => o.Type >= 0x200 && o != a && o != b && o.Type != 1025);
            int old = c.Type;
            map.SetType(c, 1025, c.Flags, c.Model);
            var found = ChangeList.Of(ProblemCheck.Read(g, (n, k) => (n, k) == (9, ObjectFileKind.Nonfixed) ? map : original.Objects(n, k)).Now, original);
            Assert.Equal(3, found.Count);
            Assert.All(found, f => Assert.Equal(ChangeKind.Changed, f.Kind));
            Assert.Contains(found, f => f.Text.Contains("link number 0 → 4321"));
            Assert.Contains(found, f => f.Text.Contains("other properties"));
            Assert.Contains(found, f => f.Type == 1025 && f.Text.Contains($"({old})"));
        }

        [Fact]
        public void Two_places_of_changed_ground_are_two_entries()
        {
            var (g, _) = Open();
            var t = TerrainMap.Load(System.IO.Path.Combine(g.StaticFolder, "terrain.9"));
            var points = new TerrainRaster(t).Points.ToArray();
            for (int i = 0; i < 20; i++) points[100 + i + 200 * t.Width] ^= 1;
            points[700 + 800 * t.Width] ^= 1u << 12;
            var (now, original) = ProblemCheck.Read(g, ground: n => n == 9 ? new GroundState(t.Width, points, t.WaterHeight + 2) : null);
            var found = ChangeList.Of(now, original);
            Assert.Equal(3, found.Count);
            Assert.All(found, f => Assert.Equal((ChangeKind.Ground, 9), (f.Kind, f.Map)));
            Assert.Contains(found, f => f.Text == "20 heights, from (100, 200) to (119, 200).");
            Assert.Contains(found, f => f.Text == "1 holes, from (700, 800) to (700, 800).");
            Assert.Contains(found, f => f.Text.StartsWith("the water height was"));
        }
    }
}
