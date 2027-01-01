using System;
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
    public class KeysAndLocksTests
    {
        static string Root()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            return root;
        }

        static KeysAndLocks Read(string root, TypeTable types, MapEditor live) => new(GameFolder.TryOpen(root).Maps().Select(m => (m.Number,
            m.Number == live?.MapNumber ? live.Nonfixed : GamePaths.Find(root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)), types, TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx")));

        static MapEditor Open(string root, int map)
        {
            var t = TerrainMap.Load(GamePaths.Find(root, $"static/terrain.{map}"));
            var fx = ObjectMap.Load(GamePaths.Find(root, $"static/fixed.{map}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(GamePaths.Find(root, $"runtime/nonfixed.{map}"), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t))
            { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root), TypeNames = TypeNames.Load(GamePaths.Find(root, "static/typename.flx")) };
        }

        static SceneObject Put(MapEditor ed, int type, int x, int y) => ed.Place(ObjectFileKind.Nonfixed, type, x, y, ed.GroundZ(x, y));

        [Fact]
        public void The_game_has_keys_on_people_and_locks_that_only_scripts_open()
        {
            string root = Root();
            var all = Read(root, TypeTable.Load(GamePaths.Find(root, "static/types.dat")), null);
            var raven = all.Keys.Single(k => k.Map == 0 && k.Inside && k.Owner.Type == 9);
            Assert.Equal(40, raven.Link);
            Assert.NotEmpty(all.Fitting(raven));
            Assert.All(all.Fitting(raven), l => Assert.Contains(raven, all.Fitting(l)));
            Assert.Contains(all.Locks, l => all.ByScript(l) && all.Fitting(l).Count == 0);
            Assert.All(all.Locks.Where(l => l.Link == 0), l => Assert.All(all.Fitting(l), k => Assert.Equal(0, k.Link)));       // seen in the game: a key without a number opens a lock without one
        }

        [Fact]
        public void A_key_gets_a_number_that_opens_nothing_else()
        {
            string root = Root();
            var ed = Open(root, 9);
            var all = Read(root, ed.Types, ed);
            SceneObject door = Put(ed, 3645, 60000, 60000), half = Put(ed, 3645, 60200, 60000), bag = Put(ed, Containers.Bag, 60500, 60000), lamp = Put(ed, 1022, 60700, 60000);
            Assert.Equal(0u, (door.Source.Flags | bag.Source.Flags) & KeysAndLocks.LockFlag);       // a new one has no number yet, so the key of the one it is like does not fit
            byte[] before = ed.Nonfixed.ToBytes();
            all.MakeKey(ed, new[] { door, half }, 573, new Vector3(60000, 60500, ed.GroundZ(60000, 60500)), null);
            int link = door.Source.Link;
            Assert.True(link > 0 && half.Source.Link == link && !all.Uses(link));
            Assert.True((door.Source.Flags & half.Source.Flags & KeysAndLocks.LockFlag) != 0);
            var now = Read(root, ed.Types, ed);
            var made = now.Locks.First(l => l.Map == 9 && l.Link == link);
            Assert.Equal(573, Assert.Single(now.Fitting(made)).Object.Type);
            ed.Undo();
            Assert.Equal(before, ed.Nonfixed.ToBytes());

            all.MakeKey(ed, new[] { door }, 873, null, bag);
            var key = Assert.Single(Read(root, ed.Types, ed).Keys, k => k.Map == 9 && k.Inside && k.Owner.FileOffset == bag.Source.FileOffset);
            Assert.Equal((873, (int)door.Source.Link), (key.Object.Type, key.Link));
            ed.Undo();
            Assert.Equal(before, ed.Nonfixed.ToBytes());

            Assert.Throws<InvalidOperationException>(() => all.MakeKey(ed, new[] { lamp }, 573, Vector3.Zero, null));
            Assert.Throws<InvalidOperationException>(() => all.MakeKey(ed, new[] { bag }, 573, null, bag));
            Assert.Throws<InvalidOperationException>(() => all.MakeKey(ed, new[] { door }, 1022, Vector3.Zero, null));
            ed.SetObjectLink(door, 7);
            ed.SetObjectLink(half, 8);
            Assert.Throws<InvalidOperationException>(() => all.MakeKey(ed, new[] { door, half }, 573, Vector3.Zero, null));
        }

        [Fact]
        public void A_number_that_is_there_stays_and_others_with_it_are_told()
        {
            string root = Root();
            var ed = Open(root, 9);
            var all = Read(root, ed.Types, ed);
            var taken = all.Locks.First(l => l.Link != 0 && l.Map != 9);
            var door = Put(ed, 3645, 60000, 60000);
            ed.SetObjectLink(door, taken.Link);
            string said = all.MakeKey(ed, new[] { door }, 573, new Vector3(60000, 60500, 0), null);
            Assert.Equal(taken.Link, (int)door.Source.Link);
            Assert.Contains("more locked", said);
        }
    }
}
