using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class AfterScriptsTests
    {
        static SceneWorld World(int map, out ObjectMap nf, Action<ObjectMap, TriggerScripts> change = null)
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            nf = ObjectMap.Load(GamePaths.Find(g.Root, "runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var scripts = TriggerScripts.Load(GamePaths.Find(g.Root, "static/triggers.flx"));
            change?.Invoke(nf, scripts);
            return new SceneFiles(g.Root).World(map, nf, scripts, new MapSpace(1024, 1024), TypeTable.Load(GamePaths.Find(g.Root, "static/types.dat")));
        }

        [Fact]
        public void A_boulder_lies_where_its_lever_sends_it_and_is_found_from_the_boulder()
        {
            MapObject lever = null, boulder = null, marker = null;
            var root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var names = TriggerNames.Build(TypeNames.Load(GamePaths.Find(root, "static/typename.flx")), TypeTable.Load(GamePaths.Find(root, "static/types.dat")));
            var world = World(9, out var nf, (m, scripts) =>
            {
                // as on Lantern Isle: an object with a script slides another to a marker
                lever = m.Objects.First(o => o.Link > 0 && o.Type > 512 && Cutscenes.ScriptSlots(o)[0] > 0 && m.CanLeaveChunk(o));
                var free = m.Objects.Where(o => o.Type is > 512 and not 1134 && m.CanLeaveChunk(o) && o != lever && (o.Flags & 0x40100) == 0 && !m.IsUnseen(o) && Cutscenes.ScriptSlots(o).All(s => s == 0)).ToList();
                boulder = free[0];
                marker = m.Objects.First(o => o.Type == 1134);
                m.SetLink(boulder, 29001);
                m.SetLink(marker, 222);
                boulder.MoveTo(lever.MapX + 100, lever.MapY, lever.Z);
                marker.MoveTo(lever.MapX + 100, lever.MapY + 300, lever.Z);
                var made = TriggerCompiler.Compile("link = 29001\neach(class == any, link).glide_to(222, 4s, LEVEL | THROUGH)", names, 0);
                Assert.True(made.Ok, string.Join("; ", made.Diagnostics));
                scripts.Set(Cutscenes.ScriptSlots(lever)[0], made.Ops);
            });
            var after = AfterScripts.Of(lever, 0, world);
            var end = Assert.Single(after.Changed);
            Assert.Equal(boulder, end.Source);
            Assert.True(Vector3.Distance(end.Position, new Vector3(marker.MapX, marker.MapY, marker.Z)) < 70);
            Assert.False(after.GoesOn);
            Assert.Equal(lever, AfterScripts.ThatChanges(boulder, world).Starter);
            Assert.Equal(lever.MapX + 100, boulder.MapX);           // the map is as it was
        }
    }
}
