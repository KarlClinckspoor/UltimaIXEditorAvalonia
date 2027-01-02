using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public sealed class OwnPieceTests : IDisposable
    {
        readonly string root = Path.Combine(Path.GetTempPath(), "u9pieces-" + Guid.NewGuid());
        public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

        // ---- a .glb as other programs write it

        static byte[] Png(int w, int h, Func<int, int, (int R, int G, int B, int A)> at)
        {
            var p = new byte[4 * w * h];
            for (int i = 0; i < w * h; i++) { var (r, g, b, a) = at(i % w, i / w); (p[4 * i], p[4 * i + 1], p[4 * i + 2], p[4 * i + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a); }
            return PngWriter.EncodeRgba(w, h, p);
        }

        sealed record Mat(byte[] Picture = null, string Name = "Picture", string Alpha = null, JsonObject Extension = null, string Extras = null);

        /// <summary>One upright square of two metres for each material, one behind the other.</summary>
        static byte[] Glb(params Mat[] mats)
        {
            var bin = new MemoryStream();
            JsonArray views = new(), accessors = new(), images = new(), textures = new(), materials = new(), prims = new();
            int View(byte[] d) { while (bin.Length % 4 != 0) bin.WriteByte(0); views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = d.Length }); bin.Write(d); return views.Count - 1; }
            int Acc(string type, int n, params float[] f) { accessors.Add(new JsonObject { ["bufferView"] = View(f.SelectMany(BitConverter.GetBytes).ToArray()), ["componentType"] = 5126, ["count"] = f.Length / n, ["type"] = type }); return accessors.Count - 1; }
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                var pbr = new JsonObject();
                if (m.Picture != null)
                {
                    images.Add(new JsonObject { ["bufferView"] = View(m.Picture), ["mimeType"] = "image/png", ["name"] = m.Name });
                    textures.Add(new JsonObject { ["source"] = images.Count - 1 });
                    var info = new JsonObject { ["index"] = textures.Count - 1 };
                    if (m.Extension != null) info["extensions"] = new JsonObject { ["KHR_texture_transform"] = m.Extension };
                    pbr["baseColorTexture"] = info;
                }
                else pbr["baseColorFactor"] = new JsonArray(1f, 0f, 0f, 1f);
                var mat = new JsonObject { ["name"] = "M" + i, ["pbrMetallicRoughness"] = pbr };
                if (m.Alpha != null) mat["alphaMode"] = m.Alpha;
                if (m.Extras != null) mat["extras"] = JsonNode.Parse(m.Extras);
                materials.Add(mat);
                float z = -i;
                prims.Add(new JsonObject
                {
                    ["material"] = i, ["attributes"] = new JsonObject { ["POSITION"] = Acc("VEC3", 3, -1, 0, z, 1, 0, z, 1, 2, z, -1, 0, z, 1, 2, z, -1, 2, z), ["TEXCOORD_0"] = Acc("VEC2", 2, 0, 1, 1, 1, 1, 0, 0, 1, 1, 0, 0, 0) },
                });
            }
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var j = Encoding.UTF8.GetBytes(new JsonObject
            {
                ["asset"] = new JsonObject { ["version"] = "2.0" }, ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) }), ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0 }),
                ["meshes"] = new JsonArray(new JsonObject { ["primitives"] = prims }), ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }), ["bufferViews"] = views, ["accessors"] = accessors,
                ["materials"] = materials, ["images"] = images, ["textures"] = textures,
            }.ToJsonString());
            j = j.Concat(Enumerable.Repeat((byte)' ', (4 - j.Length % 4) % 4)).ToArray();
            var o = new MemoryStream();
            foreach (uint u in new[] { 0x46546C67u, 2u, (uint)(28 + j.Length + bin.Length), (uint)j.Length, 0x4E4F534Au }) o.Write(BitConverter.GetBytes(u));
            o.Write(j);
            o.Write(BitConverter.GetBytes((uint)bin.Length)); o.Write(BitConverter.GetBytes(0x004E4942u)); o.Write(bin.ToArray());
            return o.ToArray();
        }

        static byte[] Bricks(int red = 200) => Png(100, 60, (x, y) => (red, x, y, 255));

        // ---- reading

        [Fact]
        public void Pictures_of_a_file_become_textures_and_the_games_stay_the_games()
        {
            var f = PieceFile.Read(Glb(new Mat(Bricks(), "Bricks"), new Mat(Bricks(), "bitmap16_38_0"), new Mat(), new Mat(Extras: "{\"u9_texture\":52,\"u9_frame\":0}")));
            var t = Assert.Single(f.New);
            Assert.Equal(("Bricks", 128, 64, (100, 60)), (t.Name, t.Picture.Width, t.Picture.Height, t.Size));
            Assert.Equal(new[] { 38, 52 }, f.OfGame);
            Assert.Equal(new[] { -2, 38, -1, 52 }, f.Triangles.Where((_, i) => i % 2 == 0).Select(x => x.Texture));
            Assert.Equal(0xFF0000FFu, f.Triangles[4].DrawnColour);
            Assert.Equal(new Vector3(256, 384, 256), f.Size);
            Assert.Empty(f.Warnings);
        }

        [Fact]
        public void Clear_parts_are_holes_only_when_the_material_says_so()
        {
            var half = Png(64, 64, (x, _) => (9, 9, 9, x < 32 ? 255 : 0));
            bool Holes(string alpha) => PieceFile.Read(Glb(new Mat(half, Alpha: alpha))).New[0].Picture.Rgba.Where((_, i) => i % 4 == 3).Any(a => a == 0);
            Assert.True(Holes("MASK"));
            Assert.True(Holes("BLEND"));
            Assert.False(Holes(null));
        }

        [Fact]
        public void A_mapping_node_moves_the_uv_map()
        {
            var f = PieceFile.Read(Glb(new Mat(Bricks(), Extension: new JsonObject { ["scale"] = new JsonArray(3f, 2f), ["offset"] = new JsonArray(0.5f, 0f), ["rotation"] = 1f })));
            Assert.Equal(new Vector2(3.5f, 2), f.Triangles[0].T1);
            Assert.Contains(f.Warnings, w => w.Contains("Mapping node"));
        }

        [Fact]
        public void What_cannot_be_used_is_said()
        {
            var f = PieceFile.Read(Glb(new Mat(new byte[] { 0xFF, 0xD8, 1, 2 }, "Photo")));
            Assert.Empty(f.New);
            Assert.Contains(f.Warnings, w => w.Contains("Photo") && w.Contains("PNG"));
            Assert.Single(PieceFile.Read(Glb(new Mat(new byte[] { 0xFF, 0xD8, 1, 2 }, "Photo")), _ => new Picture(1, 1, new byte[] { 1, 2, 3, 255 })).New);
            Assert.Throws<InvalidDataException>(() => PieceFile.Read(Glb()));
            Assert.Throws<InvalidDataException>(() => PieceFile.Read(new byte[40]));
        }

        [Fact]
        public void A_png_of_any_filter_is_read_as_it_was_written()
        {
            // rows filtered each in another way, by hand: 2 x 5 pixels of grey and alpha
            byte[] px = { 10, 255, 20, 200, 30, 255, 50, 100, 12, 1, 200, 2, 90, 3, 80, 4, 7, 5, 9, 6 };
            var rows = new MemoryStream();
            int At(int x, int y) => x < 0 || y < 0 ? 0 : px[y * 4 + x];
            for (int y = 0; y < 5; y++)
            {
                rows.WriteByte((byte)y);
                for (int x = 0; x < 4; x++)
                {
                    int a = At(x - 2, y), b = At(x, y - 1), c = x < 2 ? 0 : At(x - 2, y - 1), p = a + b - c;
                    int paeth = Math.Abs(p - a) <= Math.Abs(p - b) && Math.Abs(p - a) <= Math.Abs(p - c) ? a : Math.Abs(p - b) <= Math.Abs(p - c) ? b : c;
                    rows.WriteByte((byte)(At(x, y) - y switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => paeth, _ => 0 }));
                }
            }
            var packed = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(rows.ToArray());
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 });
            void Chunk(string n, byte[] d) { png.Write(BitConverter.GetBytes(d.Length).Reverse().ToArray()); png.Write(Encoding.ASCII.GetBytes(n)); png.Write(d); png.Write(new byte[4]); }
            Chunk("IHDR", new byte[] { 0, 0, 0, 2, 0, 0, 0, 5, 8, 4, 0, 0, 0 });
            Chunk("IDAT", packed.ToArray());
            var got = PngReader.Read(png.ToArray());
            Assert.Equal(px, got.Rgba.Chunk(4).SelectMany(c => new[] { c[0], c[3] }));
        }

        // ---- adding

        /// <summary>The game's types, names and models, and texture files with one texture.</summary>
        MapEditor Open(bool fresh = true)
        {
            string game = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(game == null, "Ultima IX game data not found");
            string st = Path.Combine(root, "static");
            if (fresh)
            {
                Directory.CreateDirectory(st);
                foreach (string n in new[] { "types.dat", "typename.flx", "sappear.flx", "dimension.dat", "ankh.pal" }) File.Copy(GamePaths.Find(game, "static/" + n), Path.Combine(st, n));
                foreach (string n in TextureRecords.Files) { var a = new FlxArchive(); a.Resize(8000); a.Write(5, new byte[30]); a.Save(Path.Combine(st, n)); }
            }
            var terrain = U9.Formats.Terrain.TerrainMap.Load(GamePaths.Find(game, "static/terrain.28"));
            var space = new MapSpace(terrain.Width, terrain.Height);
            var types = TypeTable.Load(Path.Combine(st, "types.dat"));
            return new MapEditor(28, null, null, SceneObjects.Build(null, null, space, null), space, new TerrainRaster(terrain))
            {
                Types = types, TypeNames = TypeNames.Load(Path.Combine(st, "typename.flx")), ModelFile = new ModelStore(Path.Combine(st, "sappear.flx")), TextureFile = new TextureStore(st), Pieces = new OwnPieces(root),
            };
        }

        static readonly HashSet<int> OnMaps = new() { 524 };

        [Fact]
        public void A_piece_gets_numbers_of_its_own_and_undo_gives_them_back()
        {
            var ed = Open();
            var file = PieceFile.Read(Glb(new Mat(Bricks()), new Mat(Bricks(90))));
            var p = ed.AddPiece(file, "My house", 3931, "house.glb", OnMaps);
            Assert.Equal((p.Model, 3931), (ed.Types[p.Type].DefaultModel, ed.Types[p.Type].Usecode));
            Assert.Equal("My house", ed.TypeNames[p.Type]);
            Assert.Equal(p.Textures, SappearModel.Triangles(ed.ModelFile.Read(p.Model), 0).Select(t => t.Texture).Distinct().Order().ToArray().OrderBy(t => Array.IndexOf(p.Textures, t)));
            Assert.Equal(2, p.Textures.Distinct().Count());
            Assert.All(p.Textures, t => Assert.Equal(128, Bitmap16.ReadFrame(ed.TextureFile.Read(t), 0).Width));
            Assert.Throws<InvalidOperationException>(() => ed.AddPiece(file, "my HOUSE", 3931, null, OnMaps));
            Assert.Throws<InvalidOperationException>(() => ed.AddPiece(file, "Like nothing", 524, null, OnMaps));
            var q = ed.AddPiece(file, "Another", 3931, null, OnMaps);
            Assert.Empty(p.Textures.Intersect(q.Textures));
            Assert.NotEqual(p.Type, q.Type);
            Assert.NotEqual(p.Model, q.Model);
            ed.Undo(); ed.Undo();
            Assert.Empty(ed.Pieces.All);
            Assert.False(ed.ModelFile.Has(p.Model));
            Assert.Null(ed.TextureFile.Read(p.Textures[0]));
            Assert.Equal(0, ed.Types[p.Type].DefaultModel);
            Assert.True(string.IsNullOrEmpty(ed.TypeNames[p.Type]));
            Assert.False(ed.HasChanges);
            ed.Redo();
            Assert.Equal(p, Assert.Single(ed.Pieces.All));
            Assert.NotNull(ed.TextureFile.Read(p.Textures[1]));
        }

        [Fact]
        public void A_piece_is_saved_and_taken_in_again()
        {
            var ed = Open();
            var p = ed.AddPiece(PieceFile.Read(Glb(new Mat(Bricks()), new Mat(Bricks(90)))), "My house", 3931, "house.glb", OnMaps);
            var written = ed.Save(null, null);
            Assert.False(ed.HasChanges);
            foreach (string n in TextureRecords.Files.Append("sappear.flx").Append("types.dat").Append("typename.flx").Append("dimension.dat")) Assert.True(File.Exists(Path.Combine(root, "static", n + ".orig")), n);

            var again = Open(fresh: false);
            p = Assert.Single(again.Pieces.All);
            Assert.NotNull(again.TextureFile.Read(p.Textures[0]));
            Assert.All(again.TextureFile.Records(p.Textures[0]).Parts, Assert.NotNull);
            Assert.NotNull(again.TextureFile.Read(5));
            // one picture the same, one other, one more
            var same = again.TextureFile.Records(p.Textures[1]);
            var now = again.UpdatePiece(p, PieceFile.Read(Glb(new Mat(Bricks(90)), new Mat(Bricks(10)), new Mat(Bricks(50)))), "house2.glb");
            Assert.Equal((p.Type, p.Model, "house2.glb", 3), (now.Type, now.Model, now.Source, now.Textures.Length));
            Assert.Equal((p.Textures[1], p.Textures[0]), (now.Textures[0], now.Textures[1]));
            Assert.True(same.Same(again.TextureFile.Records(now.Textures[0])));
            // and then only one: the others are free again
            var last = again.UpdatePiece(now, PieceFile.Read(Glb(new Mat(Bricks(50)))), "house3.glb");
            Assert.Equal(new[] { now.Textures[2] }, last.Textures);
            Assert.Null(again.TextureFile.Read(now.Textures[0]));
            again.Undo(); again.Undo();
            Assert.True(same.Same(again.TextureFile.Records(p.Textures[1])));
            Assert.False(again.HasChanges);
            again.Save(null, null);
            ed.ModelFile.Dispose(); ed.TextureFile.Dispose(); again.ModelFile.Dispose(); again.TextureFile.Dispose();
        }

        [Fact]
        public void A_corridor_of_ones_own_joins_the_games()
        {
            // a straight piece 256 long, its opening 192 wide and 288 high, seen from inside
            Vector3 P(int x, int y, int z) => new(x * 128, y * 96, z * 288);
            var tris = new List<ModelTriangle>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                foreach (var (p, q, r) in new[] { (a, b, c), (a, c, d) })
                {
                    var n = Vector3.Normalize(Vector3.Cross(q - p, r - p));
                    tris.Add(new ModelTriangle { P0 = p, P1 = q, P2 = r, N0 = n, N1 = n, N2 = n, Texture = 38, Flags = 0x400, Colour = 0xFFFFFFFF });
                }
            }
            Quad(P(-1, -1, 0), P(1, -1, 0), P(1, 1, 0), P(-1, 1, 0));
            Quad(P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1));
            Quad(P(1, -1, 0), P(-1, -1, 0), P(-1, -1, 1), P(1, -1, 1));
            Quad(P(-1, 1, 0), P(1, 1, 0), P(1, 1, 1), P(-1, 1, 1));
            var file = PieceFile.Read(GltfModel.Export(tris, null));
            Assert.Equal(new[] { (192f, 288f), (192f, 288f) }, file.Ends.Select(e => (MathF.Round(e.Width), MathF.Round(e.Height))));
            Assert.Empty(file.New);
            var ed = Open();
            var piece = ed.AddPiece(file, "My corridor", 3931, null, OnMaps);
            Assert.Empty(piece.Textures);
            var library = new PieceLibrary(ed.Types, ed.ModelFile.Read);
            var passages = library.Passages();
            Assert.Contains(piece.Type, passages);
            var own = library.EndsOf(piece.Type)[0];
            Assert.True(passages.Count(t => t != piece.Type && library.EndsOf(t).Any(own.Fits)) >= 5);
        }

        [Fact]
        public void A_texture_file_that_is_a_link_is_replaced_and_not_written_through()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need a right there");
            var ed = Open();
            ed.TextureFile.Dispose();
            string file = Path.Combine(root, "static", "bitmap16.flx"), real = Path.Combine(root, "real.flx");
            File.Move(file, real);
            File.CreateSymbolicLink(file, real);
            var before = File.ReadAllBytes(real);
            ed.TextureFile = new TextureStore(Path.Combine(root, "static"));
            ed.AddPiece(PieceFile.Read(Glb(new Mat(Bricks()))), "My house", 3931, null, OnMaps);
            ed.Save(null, null);
            Assert.Equal(before, File.ReadAllBytes(real));
            Assert.Null(new FileInfo(file).LinkTarget);
            Assert.True(new FileInfo(file).Length > before.Length);
        }

        [Fact]
        public void A_piece_read_in_from_its_own_export_keeps_its_pictures()
        {
            var ed = Open();
            var a = ed.AddPiece(PieceFile.Read(Glb(new Mat(Bricks()), new Mat(Bricks(90)))), "My house", 3931, null, OnMaps);
            // as the editor exports it: the faces name the texture by its number, and the picture is in the file too
            PieceFile Exported(Func<int, bool> has = null) => PieceFile.Read(Glb(new Mat(Bricks(), Extras: $"{{\"u9_texture\":{a.Textures[0]},\"u9_frame\":0}}")), null, has);
            var now = ed.UpdatePiece(a, Exported(), null);
            Assert.Equal(new[] { a.Textures[0] }, now.Textures);
            Assert.NotNull(ed.TextureFile.Read(a.Textures[0]));
            Assert.Null(ed.TextureFile.Read(a.Textures[1]));

            // a second piece shows the same one: it stays when the first goes or changes
            var b = ed.AddPiece(Exported(), "Another", 3931, null, OnMaps);
            Assert.Equal(new[] { a.Textures[0] }, b.Textures);
            byte[] picture = ed.TextureFile.Read(a.Textures[0]);
            now = ed.UpdatePiece(now, PieceFile.Read(Glb(new Mat(Bricks(10)))), null);
            Assert.DoesNotContain(a.Textures[0], now.Textures);
            ed.RemovePiece(now, OnMaps);
            Assert.Equal(picture, ed.TextureFile.Read(a.Textures[0]));
            ed.RemovePiece(b, OnMaps);
            Assert.Null(ed.TextureFile.Read(a.Textures[0]));

            // where the game has no such texture, the picture of the file becomes one
            Assert.Single(Exported(_ => false).New);
            Assert.Empty(Exported(_ => true).New);
        }

        [Fact]
        public void A_piece_that_stands_on_another_map_is_not_undone()
        {
            var ed = Open();
            var p = ed.AddPiece(PieceFile.Read(Glb(new Mat(Bricks()))), "My house", 3931, null, OnMaps);
            ed.TypesInUse = () => new HashSet<int> { p.Type };
            Assert.Throws<InvalidOperationException>(() => ed.Undo());
            Assert.True(ed.ModelFile.Has(p.Model));
            ed.TypesInUse = () => new HashSet<int>();
            ed.Undo();
            Assert.Empty(ed.Pieces.All);
        }

        [Fact]
        public void A_piece_is_taken_out_when_none_is_left_on_a_map()
        {
            var ed = Open();
            var file = PieceFile.Read(Glb(new Mat(Bricks())));
            byte[] name = null;
            var free = ed.FreeTypes(OnMaps);
            var p = ed.AddPiece(file, "My house", 3931, null, OnMaps);
            name = p.WasName;
            Assert.Throws<InvalidOperationException>(() => ed.RemovePiece(p, new HashSet<int> { p.Type }));
            ed.RemovePiece(p, OnMaps);
            Assert.Empty(ed.Pieces.All);
            Assert.False(ed.ModelFile.Has(p.Model));
            Assert.Null(ed.TextureFile.Read(p.Textures[0]));
            Assert.Equal(name, ed.TypeNames.Record(p.Type));
            Assert.Equal(free, ed.FreeTypes(OnMaps));
            ed.Undo();
            Assert.Equal("My house", ed.TypeNames[p.Type]);
            Assert.NotNull(ed.TextureFile.Read(p.Textures[0]));
        }

        [Fact]
        public void A_piece_not_saved_comes_back_from_a_recovery_copy()
        {
            var ed = Open();
            var p = ed.AddPiece(PieceFile.Read(Glb(new Mat(Bricks()))), "My house", 3931, "house.glb", OnMaps);
            var parts = MapEditor.UnsavedShared(new[] { ed });
            var other = Open(fresh: false);
            Assert.True(other.PutBack(parts, "put back"));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(p), System.Text.Json.JsonSerializer.Serialize(other.Pieces.All.Single()));
            Assert.True(ed.TextureFile.Records(p.Textures[0]).Same(other.TextureFile.Records(p.Textures[0])));
            Assert.Equal(ed.ModelFile.Read(p.Model), other.ModelFile.Read(p.Model));
            other.Undo();
            Assert.Empty(other.Pieces.All);
            Assert.False(other.HasChanges);
        }
    }
}
