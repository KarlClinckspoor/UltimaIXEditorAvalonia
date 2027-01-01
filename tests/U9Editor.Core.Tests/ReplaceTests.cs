using System;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ReplaceTests
    {
        static string Root()
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            string src = !string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "static")) ? env : GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(src == null, "Ultima IX game data not found");
            return src;
        }

        static MapEditor Editor(string root, int map)
        {
            string O(string name) { string f = GamePaths.Find(root, name); return f == null ? null : File.Exists(f + ".orig") ? f + ".orig" : f; }
            var t = TerrainMap.Load(GamePaths.Find(root, "static/terrain." + map));
            var fx = ObjectMap.Load(O("static/fixed." + map), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(O("runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var space = new MapSpace(t.Width, t.Height);
            return new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Types = TypeTable.Load(GamePaths.Find(root, "static/types.dat")), Templates = new ObjectTemplates(root) };
        }

        [Fact]
        public void An_object_keeps_all_but_its_type_flags_and_model()
        {
            string root = Root();
            var ed = Editor(root, 9);
            var full = ed.Nonfixed.Objects.First(o => o.PropertyOffset > 0 && o.Type > 512 && ed.CanReplace(o) && ed.ContentsOf(o).Count > 0);
            var wall = ed.Fixed.Objects.First(o => o.Type > 512 && o.Type != 666);
            byte[] fixedWas = ed.Fixed.ToBytes(), nonfixedWas = ed.Nonfixed.ToBytes();
            var (raw, inside, link, size) = (full.Raw, ed.ContentsOf(full).Count, full.Link, ed.Nonfixed.ScaleOf(full));
            ed.MakeGroup(new[] { ed.Objects.Of(full), ed.Objects.Of(wall) });

            bool rebuilt = false;
            ed.Changed += (_, structural) => rebuilt |= structural;
            Assert.Equal(2, ed.ReplaceType(new[] { full, wall, wall }, 666));
            Assert.True(rebuilt);
            Assert.Equal((666, 666), (ed.Objects.Of(full).ShownType, ed.Objects.Of(wall).ShownType));
            Assert.Equal((666, 666), (full.Type, wall.Type));
            Assert.Equal((inside, link, size), (ed.ContentsOf(full).Count, full.Link, ed.Nonfixed.ScaleOf(full)));
            Assert.Equal(ed.Types[666].DefaultModel, full.Model);
            var now = full.Raw;
            for (int i = 0; i < raw.Length; i++) if (i is not (0xA or 0xB or 0x14 or 0x15 or 0x16 or 0x18 or 0x19)) Assert.Equal(raw[i], now[i]);
            Assert.Equal(BitConverter.ToUInt32(raw, 0x14) & 0xFFE40100, BitConverter.ToUInt32(now, 0x14) & 0xFFE40100);     // what the game counts by, and what is hidden
            Assert.Equal(2, ed.GroupOf(ed.Objects.Of(wall)).Count);
            Assert.Equal(0, ed.ReplaceType(new[] { full, wall }, 666));

            var (fullType, wallType) = (BitConverter.ToUInt16(raw, 0xA), ed.Objects.Of(wall));
            ed.Undo();                                  // one step for both files
            Assert.Equal(fullType, ed.Objects.Of(full).ShownType);
            Assert.Equal(wall.Type, wallType.ShownType);
            Assert.Equal(fixedWas, ed.Fixed.ToBytes());
            Assert.Equal(nonfixedWas, ed.Nonfixed.ToBytes());
            ed.Redo();
            Assert.Equal((666, 666), (full.Type, wall.Type));
        }

        [Fact]
        public void The_Avatar_is_neither_replaced_nor_put_anywhere()
        {
            string root = Root();
            var ed = Editor(root, 9);
            var wall = ed.Fixed.Objects.First();
            Assert.Throws<InvalidOperationException>(() => ed.ReplaceType(new[] { wall }, 0));
            Assert.Throws<InvalidOperationException>(() => ed.ReplaceType(new[] { wall }, 400));
            Assert.Throws<InvalidOperationException>(() => ed.ReplaceType(new[] { wall }, 60000));
            Assert.Null(ed.UndoDescription);
        }

        [Fact]
        public void Other_open_ends_give_a_warning()
        {
            string root = Root();
            using var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            var lib = new PieceLibrary(TypeTable.Load(GamePaths.Find(root, "static/types.dat")), sap.Read);
            Assert.Contains("other open ends", MapEditor.ReplaceWarning(lib, 1410, 1422));       // straight, bend
            Assert.Contains("has none", MapEditor.ReplaceWarning(lib, 1410, 666));
            Assert.Null(MapEditor.ReplaceWarning(lib, 666, 1410));
            Assert.Null(MapEditor.ReplaceWarning(lib, 1410, 1410));
            Assert.Contains("unseen", MapEditor.ReplaceWarning(lib, 1134, 666));
        }
    }
}
