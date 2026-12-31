using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using U9.Formats.Books;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What maps have in common (scripts, books, types, models), each map with its own undo; repairs; backups; damaged files.</summary>
    public sealed class SharedEditTests : IDisposable
    {
        readonly string temp = Path.Combine(Path.GetTempPath(), "u9shared-" + Guid.NewGuid().ToString("N"));
        public SharedEditTests() { Directory.CreateDirectory(temp); }
        public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } }

        static GameFolder Game()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g;
        }

        static string Find(string folder, string name) => Directory.EnumerateFiles(folder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();

        static MapEditor Map(GameFolder g, int n, TriggerScripts scripts = null)
        {
            var t = TerrainMap.Load(Find(g.StaticFolder, $"terrain.{n}"));
            var space = new MapSpace(t.Width, t.Height);
            var fx = ObjectMap.Load(Find(g.StaticFolder, $"fixed.{n}"), ObjectFileKind.Fixed);
            var nf = ObjectMap.Load(Find(Path.Combine(g.Root, "runtime"), $"nonfixed.{n}"), ObjectFileKind.Nonfixed);
            return new MapEditor(n, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t, Scripts = scripts };
        }

        static TriggerOp[] Ops(ushort b) => new[] { new TriggerOp(0x1011, 0, b), new TriggerOp(0x10FF, 0, 0) };

        // ---- H7

        [Fact]
        public void AScriptChangedFromAnotherMapSinceIsNotUndoneOver()
        {
            var g = Game();
            var scripts = TriggerScripts.Load(Find(g.StaticFolder, "triggers.flx"));
            MapEditor a = Map(g, 4, scripts), b = Map(g, 11, scripts);
            int slot = Enumerable.Range(1, scripts.Count - 1).First(scripts.IsUsed);
            var shipped = scripts[slot];
            a.SetScriptOps(slot, Ops(1));
            b.SetScriptOps(slot, Ops(2));

            Assert.Contains("another map", Assert.Throws<InvalidOperationException>(() => a.Undo()).Message);
            Assert.Equal(Ops(2), scripts[slot]);
            Assert.NotNull(a.UndoDescription);        // the step is still there

            b.Undo();
            a.Undo();
            Assert.Equal(shipped, scripts[slot]);
            Assert.Throws<InvalidOperationException>(() => b.Redo());      // it was made over a's script, which is not there
            Assert.Equal(shipped, scripts[slot]);
            a.Redo();
            Assert.Equal(Ops(1), scripts[slot]);
            b.Redo();
            Assert.Equal(Ops(2), scripts[slot]);
            Assert.Throws<InvalidOperationException>(() => a.Undo());
        }

        [Fact]
        public void ANewScriptOfOneMapIsNotTakenAwayFromAnother()
        {
            var g = Game();
            var scripts = TriggerScripts.Load(Find(g.StaticFolder, "triggers.flx"));
            MapEditor a = Map(g, 4, scripts), b = Map(g, 11, scripts);
            int free = Enumerable.Range(1, scripts.Count - 1).Last(i => !scripts.IsUsed(i));
            a.SetScriptOps(free, Ops(1));
            a.Undo();
            b.SetScriptOps(free, Ops(2));
            Assert.Throws<InvalidOperationException>(() => a.Redo());
            Assert.Equal(Ops(2), scripts[free]);
        }

        [Fact]
        public void TypesAndBooksAreCheckedToo()
        {
            var g = Game();
            var types = TypeTable.Load(Find(g.StaticFolder, "types.dat"));
            var books = BookTexts.Load(BookTexts.FilesIn(g.StaticFolder).First());
            MapEditor a = Map(g, 4), b = Map(g, 11);
            foreach (var e in new[] { a, b }) { e.Types = types; e.Books = books; }
            int hp = types[66].HitPoints, book = books.Numbers.First();
            a.SetTypeField(66, TypeField.HitPoints, hp + 1);
            b.SetTypeField(66, TypeField.HitPoints, hp + 2);
            Assert.Throws<InvalidOperationException>(() => a.Undo());
            Assert.Equal(hp + 2, types[66].HitPoints);
            b.SetTypeField(66, TypeField.HitPoints, hp + 1);
            a.Undo();                                  // the value it left, whoever put it there
            Assert.Equal(hp, types[66].HitPoints);

            // a character the file has no code for is kept as "?", and undo and redo still know the text
            a.SetBook(book, "Title", "one \u2014 dash");
            a.Undo(); a.Redo();
            b.SetBook(book, "Title", "two");
            Assert.Throws<InvalidOperationException>(() => a.Undo());
            Assert.Equal("two", books.Get(book).Value.Text);
        }

        // ---- M10

        [Fact]
        public void AReplacedModelWaitsForSaveAndCanBeUndone()
        {
            var g = Game();
            string path = Path.Combine(temp, "sappear.flx");
            using (var all = FlxArchive.Open(Find(g.StaticFolder, "sappear.flx")))
            using (var few = new FlxArchive())
            {
                few.Resize(8);
                int k = 0;
                foreach (int i in all.UsedIndices().Where(i => SappearModel.IsModel(all.Read(i)) && SappearModel.Triangles(all.Read(i)).Count > 0).Take(4)) few.Write(k++, all.Read(i));
                few.Save(path);
            }
            var shipped = File.ReadAllBytes(path);
            string sizes = Path.Combine(temp, "dimension.dat");
            File.WriteAllBytes(sizes, new byte[ModelBounds.FileSize]);
            using var store = new ModelStore(path);
            MapEditor a = Map(g, 4), b = Map(g, 11);
            a.ModelFile = b.ModelFile = store;
            var seen = new List<int>();
            a.ModelReplaced += seen.Add;
            byte[] was = store.Read(1), other = store.Read(2);

            a.ReplaceModel(1, other);
            Assert.True(a.ModelsChanged && a.HasChanges);
            Assert.Equal(shipped, File.ReadAllBytes(path));
            Assert.Equal(other, store.Read(1));
            a.Undo();
            Assert.Equal(was, store.Read(1));
            Assert.False(a.HasChanges);
            a.Redo();
            Assert.Equal(new[] { 1, 1, 1 }, seen);

            Assert.Equal(new[] { path, sizes }, a.Save(null, null));
            var written = File.ReadAllBytes(sizes);
            Assert.Equal(other.AsSpan(0x28, 4).ToArray(), written.AsSpan(4, 4).ToArray());
            Assert.Equal(other.AsSpan(0x1C, 12).ToArray(), written.AsSpan(32012, 12).ToArray());
            Assert.Equal(other.AsSpan(0x30, 12).ToArray(), written.AsSpan(128012, 12).ToArray());
            Assert.Equal(other.AsSpan(0x3C, 12).ToArray(), written.AsSpan(160012, 12).ToArray());
            Assert.True(File.Exists(sizes + ".orig"));
            Assert.False(a.HasChanges);
            Assert.Equal(shipped, File.ReadAllBytes(path + ".orig"));
            using (var f = FlxArchive.Open(path)) { Assert.Equal(other, f.Read(1)); Assert.Equal(store.Read(3), f.Read(3)); }

            b.ReplaceModel(1, store.Read(0));
            Assert.Throws<InvalidOperationException>(() => a.Undo());
            b.Undo();
            a.Undo();
            Assert.True(a.HasChanges);
            a.Save(null, null);
            using (var f = FlxArchive.Open(path)) Assert.Equal(was, f.Read(1));
            Assert.Equal(shipped, File.ReadAllBytes(path + ".orig"));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.ReplaceModel(99, was));
        }

        // ---- repair on save

        [Fact]
        public void ADamagedMapIsPutRightOnSaveAndTheDamagedFileKept()
        {
            var g = Game();
            Directory.CreateDirectory(Path.Combine(temp, "runtime"));
            string nf = Path.Combine(temp, "runtime", "nonfixed.4");
            File.Copy(Find(Path.Combine(g.Root, "runtime"), "nonfixed.4"), nf);
            var shipped = File.ReadAllBytes(nf);

            // sound: opening and saving writes nothing
            var clean = Loaded(g, nf);
            Assert.Null(clean.PrepareFiles(temp));
            Assert.Empty(clean.Save(null, nf));

            // the page's list of free slots leads into an object: the game's next new one would go over it
            var bad = (byte[])shipped.Clone();
            var m = ObjectMap.Read((byte[])shipped.Clone(), ObjectFileKind.Nonfixed);
            int page = m.DataStart + m.PagesOf(m.Objects[0].ChunkX / 4096, m.Objects[0].ChunkY / 4096)[0];
            BitConverter.TryWriteBytes(bad.AsSpan(page + 4), m.Objects[0].FileOffset - m.DataStart);
            File.WriteAllBytes(nf, bad);
            File.WriteAllBytes(nf + ".orig", shipped);

            var ed = Loaded(g, nf);
            Assert.Contains("nonfixed.4", ed.PrepareFiles(temp));
            Assert.True(ed.RepairPending);
            Assert.False(ed.HasChanges);               // nothing of the user's to lose
            Assert.Null(ed.UndoDescription);
            Assert.Equal(new[] { nf }, ed.Save(null, nf));
            Assert.False(ed.RepairPending);
            Assert.Equal(bad, File.ReadAllBytes(nf + ".before-repair"));
            Assert.Equal(shipped, File.ReadAllBytes(nf + ".orig"));
            var after = ObjectMap.Load(nf, ObjectFileKind.Nonfixed);
            Assert.True(after.IsSound);
            Assert.Equal(m.Objects.Count, after.Objects.Count);
            Assert.Empty(ed.Save(null, nf));
        }

        static MapEditor Loaded(GameFolder g, string nonfixed)
        {
            var t = TerrainMap.Load(Find(g.StaticFolder, "terrain.4"));
            var space = new MapSpace(t.Width, t.Height);
            var nf = ObjectMap.Load(nonfixed, ObjectFileKind.Nonfixed);
            return new MapEditor(4, null, nf, SceneObjects.Build(null, nf, space, null), space, new TerrainRaster(t)) { Terrain = t };
        }

        [Fact]
        public void OnMapZeroTheRecordsNpcsPointAtStayPut()
        {
            var g = Game();
            var ed = Map(g, 0);
            Assert.Null(ed.PrepareFiles(g.Root));
            Assert.Equal(219, ed.Nonfixed.Pinned.Count);
            var pinned = ed.Nonfixed.Objects.First(o => ed.Nonfixed.Pinned.Contains(o.FileOffset - ed.Nonfixed.DataStart));
            Assert.False(ed.Nonfixed.CanLeaveChunk(pinned));
            Assert.Throws<InvalidOperationException>(() => ed.Remove(ed.Objects.Of(pinned)));
            Assert.False(pinned.Removed);
        }

        [Fact]
        public void ABackupCutShortIsNotTakenForTheOriginal()
        {
            string f = Path.Combine(temp, "x.dat");
            File.WriteAllBytes(f, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(f + ".orig.part", new byte[] { 1 });     // a copy that was cut off
            SafeFiles.KeepCopy(f);
            SafeFiles.Write(f, new byte[] { 9 });
            SafeFiles.KeepCopy(f);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(f + ".orig"));
            Assert.Equal(new[] { "x.dat", "x.dat.orig" }, Directory.EnumerateFiles(temp).Select(Path.GetFileName).Order());
        }

        // ---- M7

        static ObjectTree Egg(int link, params (int Id, int A, int B)[] props)
        {
            var t = new ObjectTree { Record = new byte[32] };
            BitConverter.TryWriteBytes(t.Record.AsSpan(0x0A), (ushort)1134);
            t.Link = link;
            var s = new byte[16];
            s[0] = (byte)props.Length;
            for (int i = 0; i < props.Length; i++)
            {
                s[1 + i] = (byte)props[i].Id;
                BitConverter.TryWriteBytes(s.AsSpan(4 + 4 * i), (ushort)props[i].A);
                BitConverter.TryWriteBytes(s.AsSpan(6 + 4 * i), (ushort)props[i].B);
            }
            t.Segments.Add(s);
            return t;
        }

        [Fact]
        public void LinksInPropertiesAndContentsMoveWithThePrefab()
        {
            var ed = Map(Game(), 4);
            // a link the map uses, so that the prefab's must move
            int used = ed.Nonfixed.Objects.Select(o => o.Link).First(l => l > 0 && l < 0xF000);
            const int Outside = 0xE000;
            var chest = Egg(used, (PropertyNames.Contents, 0, 0));
            chest.Contents.Add(new TreeContents { Segment = 0, Place = 0, Items = { Egg(used + 1) } });
            var p = new Prefab { Name = "test", Width = 4, Height = 4 };
            foreach (var t in new[] { Egg(used, (PropertyNames.CreatureLink, used + 1, 0), (PropertyNames.PathFollowLink, used, 7)),
                                      Egg(used + 1, (PropertyNames.HighwayLinks, used, Outside), (0x76, used, used)), chest })
                p.Objects.Add(new PrefabObject { Kind = ObjectFileKind.Nonfixed, Tree = t, X = 128, Y = 128, Z = 0 });
            var spot = ed.Nonfixed.Objects[0];
            var r = ed.PastePrefab(p, Math.Max(0, spot.MapX / 128 - 1), Math.Max(0, spot.MapY / 128 - 1), new PasteOptions { Ground = PrefabGround.None });
            int s = r.LinkShift;
            Assert.True(s > 0);
            Assert.Equal(3, r.Objects.Count);
            Assert.Equal(new[] { used + s, used + 1 + s, used + s }, r.Objects.Select(o => o.Source.Link));
            (int, int) Prop(int k, int id) => ed.Nonfixed.PropertiesOf(r.Objects[k].Source).Where(q => q.Id == id).Select(q => (q.A, q.B)).Single();
            Assert.Equal((used + 1 + s, 0), Prop(0, PropertyNames.CreatureLink));
            Assert.Equal((used + s, 7), Prop(0, PropertyNames.PathFollowLink));
            Assert.Equal((used + s, Outside), Prop(1, PropertyNames.HighwayLinks));      // a marker outside the prefab stays
            Assert.Equal((used, used), Prop(1, 0x76));                                    // and damage is no link
            Assert.Equal(used + 1 + s, Assert.Single(ed.Nonfixed.ContentsOf(r.Objects[2].Source)).Link);
        }

        [Fact]
        public void ADamagedPrefabFileIsOneKindOfError()
        {
            var ed = Map(Game(), 4);
            var some = ed.Objects.All.Where(o => o.Kind == ObjectFileKind.Nonfixed).Take(3).ToList();
            string f = Path.Combine(temp, "p.u9prefab");
            Prefab.Copy(ed, some, 1, true).Save(f);
            string good = File.ReadAllText(f);
            Assert.Equal(3, Prefab.Load(f).Objects.Count);
            void Bad(Action<JsonNode> change)
            {
                var n = JsonNode.Parse(good);
                change(n);
                File.WriteAllText(f, n.ToJsonString());
                Assert.Throws<InvalidDataException>(() => Prefab.Load(f));
            }
            Bad(n => n["objects"][0]["tree"]["contents"] = new JsonArray(new JsonObject { ["segment"] = 9, ["place"] = 0, ["items"] = new JsonArray() }));
            Bad(n => n["objects"][0]["tree"]["contents"] = new JsonArray(new JsonObject { ["segment"] = 0, ["place"] = -1, ["items"] = new JsonArray() }));
            Bad(n => n["objects"][0]["tree"]["record"] = "zz");
            Bad(n => n["width"] = "wide");
            Bad(n => ((JsonObject)n).Remove("objects"));
            Bad(n => n["quads"] = "!");
            File.WriteAllText(f, good[..(good.Length / 2)]);
            Assert.Throws<InvalidDataException>(() => Prefab.Load(f));
        }

        // ---- M9

        static byte[] Glb(string json, byte[] bin)
        {
            var j = System.Text.Encoding.UTF8.GetBytes(json);
            Array.Resize(ref j, (j.Length + 3) / 4 * 4);
            for (int i = 0; i < j.Length; i++) if (j[i] == 0) j[i] = 32;
            var o = new MemoryStream();
            var w = new BinaryWriter(o);
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + j.Length + 8 + bin.Length));
            w.Write((uint)j.Length); w.Write(0x4E4F534Au); w.Write(j);
            w.Write((uint)bin.Length); w.Write(0x004E4942u); w.Write(bin);
            return o.ToArray();
        }

        static (JsonNode Json, byte[] Bin) Parts(byte[] glb)
        {
            int jl = BitConverter.ToInt32(glb, 12);
            return (JsonNode.Parse(System.Text.Encoding.UTF8.GetString(glb, 20, jl)), glb[(28 + jl)..]);
        }

        static readonly byte[] Triangle = GltfModel.Export(new[]
        {
            new ModelTriangle { P0 = new Vector3(0, 0, 0), P1 = new Vector3(128, 0, 0), P2 = new Vector3(0, 128, 0), N0 = Vector3.UnitZ, N1 = Vector3.UnitZ, N2 = Vector3.UnitZ, Texture = -1, Colour = 0xFF0000FF },
        }, null);

        [Theory]
        [InlineData(-1, 1, 1)]
        [InlineData(1, -1, 1)]
        [InlineData(-1, -1, -1)]
        [InlineData(-1, -1, 1)]
        public void AMirroredPartFacesTheWayItsNormalsDo(float x, float y, float z)
        {
            var (json, bin) = Parts(Triangle);
            json["nodes"][0]["scale"] = new JsonArray(x, y, z);
            var t = Assert.Single(GltfModel.Import(Glb(json.ToJsonString(), bin)));
            var face = Vector3.Normalize(Vector3.Cross(t.P1 - t.P0, t.P2 - t.P0));
            Assert.True(Vector3.Dot(face, t.N0) > 0.99f, $"face {face}, normal {t.N0}");
        }

        [Fact]
        public void EveryDamagedGlbIsOneKindOfError()
        {
            var (json, bin) = Parts(Triangle);
            string text = json.ToJsonString();
            Assert.Throws<InvalidDataException>(() => GltfModel.Import(Glb(text[..(text.Length / 2)], bin)));
            Assert.Throws<InvalidDataException>(() => GltfModel.Import(Glb(text, bin[..8])));
            Assert.Throws<InvalidDataException>(() => GltfModel.Import(Glb("[]", bin)));
            var random = new Random(9);
            int refused = 0;
            for (int i = 0; i < 2000; i++)
            {
                var b = (byte[])Triangle.Clone();
                for (int k = 0; k < 2; k++) b[random.Next(b.Length)] = (byte)random.Next(32, 127);
                try { GltfModel.Import(b); } catch (InvalidDataException) { refused++; }
            }
            Assert.True(refused > 100, $"{refused} refused");
        }

        // ---- voices

        [Fact]
        public void ARecordingAtAHigherRateGetsNoFalseTones()
        {
            static double Loudness(int hz)
            {
                const int Rate = 44100;
                var s = new short[Rate / 2];
                for (int i = 0; i < s.Length; i++) s[i] = (short)(10000 * Math.Sin(2 * Math.PI * hz * i / Rate));
                var r = WavReader.ToMono16(U9.Formats.Text.MicroTalk.Wav(s, Rate), 22050);
                return Math.Sqrt(r.Skip(500).Take(r.Length - 1000).Average(v => (double)v * v)) / (10000 / Math.Sqrt(2));
            }
            Assert.InRange(Loudness(1000), 0.98, 1.02);
            Assert.InRange(Loudness(5000), 0.9, 1.02);
            Assert.InRange(Loudness(16000), 0, 0.02);       // came back as a loud 6,050 Hz tone
        }

    }
}
