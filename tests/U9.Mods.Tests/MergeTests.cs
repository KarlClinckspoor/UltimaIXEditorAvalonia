using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using Xunit;

namespace U9.Mods.Tests
{
    /// <summary>Two mods over one file: each gets what it asked for, or the set is refused; never a value neither chose.</summary>
    public class MergeTests
    {
        static ModPackage Mod(string id, params (string Path, byte[] Original, byte[] Edited)[] files) =>
            ModMaker.Make(new ModPackage { Id = id, Name = id, Authors = { "test" }, MadeWith = "tests" },
                files.Select(f => (f.Path, (Func<byte[]>)(() => f.Original), (Func<byte[]>)(() => f.Edited))), null);

        static StackResult Stack(string path, byte[] original, params byte[][] edits) =>
            ModStack.Compose(edits.Select((e, i) => Mod("mod." + (char)('a' + i), (path, original, e))).ToList(), p => original, null);

        static byte[] Game(string path)
        {
            string root = TempGame.Install();
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            return File.ReadAllBytes(GamePaths.Find(root, path));
        }

        static byte[] Types(int count) => new byte[8 + 16 * count];
        static byte[] With(byte[] types, int type, TypeField f, int value)
        {
            var t = TypeTable.Read(types);
            t.Set(type, f, value);
            return t.ToBytes();
        }

        [Fact]
        public void ANumberIsNeverMadeOfTwoModsBytes()
        {
            var o = With(Types(4), 2, TypeField.DefaultModel, 300);
            // 301 and 556 differ from 300 in different bytes: byte by byte they made 557
            var r = Stack("static/types.dat", o, With(o, 2, TypeField.DefaultModel, 301), With(o, 2, TypeField.DefaultModel, 556));
            Assert.Contains("type 2", Assert.Single(r.Clashes));
            Assert.Empty(r.Files);

            r = Stack("static/types.dat", o, With(o, 2, TypeField.DefaultModel, 301), With(With(o, 2, TypeField.Weight, 9), 2, TypeField.DefaultModel, 301));
            Assert.True(r.Ok, string.Join("; ", r.Clashes));
            var t = TypeTable.Read(r.Files["static/types.dat"]);
            Assert.Equal((301, 9), (t[2].DefaultModel, t[2].Weight));
        }

        static byte[] Flx(params byte[][] records)
        {
            using var a = new FlxArchive();
            a.Resize(records.Length);
            for (int i = 0; i < records.Length; i++) a.Write(i, records[i]);
            var ms = new MemoryStream();
            a.Save(ms);
            return ms.ToArray();
        }

        [Fact]
        public void ARecordIsNeverMadeOfTwoMods()
        {
            var o = Flx(new byte[] { 1, 2, 3, 4 }, new byte[] { 5, 6, 7, 8 });
            var first = Flx(new byte[] { 9, 2, 3, 4 }, new byte[] { 5, 6, 7, 8 });
            var last = Flx(new byte[] { 1, 2, 3, 9 }, new byte[] { 5, 6, 7, 8 });
            var other = Flx(new byte[] { 1, 2, 3, 4 }, new byte[] { 5, 0, 7, 8 });
            Assert.Contains("record (0)", Assert.Single(Stack("static/x.flx", o, first, last).Clashes));
            // each mod's own new script
            byte[] More(byte with) => Flx(new byte[] { 1, 2, 3, 4 }, new byte[] { 5, 6, 7, 8 }, new[] { with });
            Assert.Contains("took number 2", Assert.Single(Stack("static/triggers.flx", o, More(1), More(2)).Clashes));
            var r = Stack("static/x.flx", o, first, other);
            Assert.True(r.Ok, string.Join("; ", r.Clashes));
            using var a = FlxArchive.Open(new MemoryStream(r.Files["static/x.flx"]));
            Assert.Equal(new byte[] { 9, 2, 3, 4 }, a.Read(0));
            Assert.Equal(new byte[] { 5, 0, 7, 8 }, a.Read(1));
        }

        [Fact]
        public void NpcsInOneRecordAreMergedFieldByField()
        {
            var o = Game("runtime/npc.flx");
            byte[] Edit(int npc, NpcField f, int add)
            {
                var t = NpcTable.Read(o);
                t.Set(npc, f, (f == NpcField.Hp ? t[npc].Hp : t[npc].Kind) + add);
                return t.ToBytes();
            }
            var r = Stack("runtime/npc.flx", o, Edit(20, NpcField.Hp, 5), Edit(21, NpcField.Hp, 6), Edit(20, NpcField.Kind, 1));
            Assert.True(r.Ok, string.Join("; ", r.Clashes));
            NpcTable was = NpcTable.Read(o), now = NpcTable.Read(r.Files["runtime/npc.flx"]);
            Assert.Equal((was[20].Hp + 5, was[21].Hp + 6, was[20].Kind + 1), (now[20].Hp, now[21].Hp, now[20].Kind));
            Assert.Contains("NPC 20", Assert.Single(Stack("runtime/npc.flx", o, Edit(20, NpcField.Hp, 5), Edit(20, NpcField.Hp, 6)).Clashes));
        }

        [Fact]
        public void ObjectsOfOneChunkAreRefusedAndOfTwoAreMerged()
        {
            var o = Game("runtime/nonfixed.9");
            byte[] Without(params int[] ids)
            {
                var m = ObjectMap.Read((byte[])o.Clone(), ObjectFileKind.Nonfixed);
                foreach (var x in ids.Select(i => m.Objects[i]).ToList()) m.Remove(x);
                return m.Data;
            }
            var map = ObjectMap.Read((byte[])o.Clone(), ObjectFileKind.Nonfixed);
            var plain = Enumerable.Range(0, map.Objects.Count).Where(i => map.PropertiesOf(map.Objects[i]).Count == 0).ToList();
            (int, int) Chunk(int i) => (map.Objects[i].ChunkX, map.Objects[i].ChunkY);
            var here = plain.GroupBy(Chunk).First(g => g.Count() >= 2).Take(2).ToArray();
            int there = plain.First(i => Chunk(i) != Chunk(here[0]));

            // two deletions on a page: the counts and lists of neither would be right
            var r = Stack("runtime/nonfixed.9", o, Without(here[0]), Without(here[1]));
            Assert.Contains("same chunk", Assert.Single(r.Clashes));

            r = Stack("runtime/nonfixed.9", o, Without(here[0]), Without(there));
            Assert.True(r.Ok, string.Join("; ", r.Clashes));
            Assert.Equal(Without(here[0], there), r.Files["runtime/nonfixed.9"]);
            Assert.True(ObjectMap.Read(r.Files["runtime/nonfixed.9"], ObjectFileKind.Nonfixed).IsSound);
            Assert.Empty(r.Notes);

            // both give a thing the next free link number: merged, with a note
            byte[] Linked(int i, int link)
            {
                var m = ObjectMap.Read((byte[])o.Clone(), ObjectFileKind.Nonfixed);
                m.SetLink(m.Objects[i], link);
                return m.Data;
            }
            int free = Enumerable.Range(1, 29999).First(l => map.Objects.All(x => x.Link != l));
            r = Stack("runtime/nonfixed.9", o, Linked(here[0], free), Linked(there, free));
            Assert.True(r.Ok, string.Join("; ", r.Clashes));
            Assert.Contains($"link number {free}", Assert.Single(r.Notes));
            Assert.Empty(Stack("runtime/nonfixed.9", o, Linked(here[0], free), Linked(there, free + 1)).Notes);
        }

        // ---- packages that break

        static byte[] Package(Action<ZipArchive> fill)
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true)) fill(zip);
            return ms.ToArray();
        }

        static void Entry(ZipArchive zip, string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text);
        }

        static string Manifest(string offset) =>
            "{\"format\":1,\"game\":\"u9\",\"id\":\"bad.mod\",\"name\":\"Bad\",\"version\":\"1\",\"files\":[],\"exe\":{\"base\":{\"sha256\":\"" + new string('a', 64) +
            "\",\"size\":4000000},\"patches\":[{\"offset\":" + offset + ",\"old\":\"0000\",\"new\":\"0102\"}]}}";

        [Fact]
        public void EveryBrokenPackageIsReportedAndTheLibraryStillOpens()
        {
            var bad = new List<byte[]>
            {
                Package(z => { Entry(z, "mod.json", Manifest("5")); Entry(z, "mod.json", Manifest("5")); }),
                Package(z => Entry(z, "mod.json", Manifest("2147483647"))),
                Package(z => Entry(z, "mod.json", Manifest("99999999999"))),
                Package(z => Entry(z, "mod.json", Manifest("\"x\""))),
                Package(z => Entry(z, "mod.json", "[1, 2]")),
                Package(z => Entry(z, "mod.json", "null")),
                Package(z => Entry(z, "mod.json", "{\"format\":1,\"game\":\"u9\",\"id\":5}")),
                Package(z => Entry(z, "mod.json", "{\"format\":1,\"game\":\"u9\",\"id\":\"bad.mod\",\"name\":\"n\",\"files\":[7]}")),
                new byte[] { 1, 2, 3 }, Array.Empty<byte>(),
            };
            var good = Package(z => Entry(z, "mod.json", Manifest("5")));
            // and cut short or changed anywhere
            var random = new Random(4);
            for (int i = 0; i < 300; i++)
            {
                var b = (byte[])good.Clone();
                if (i % 3 == 0) b = b[..random.Next(b.Length)];
                else for (int k = 0; k < 3; k++) b[random.Next(b.Length)] = (byte)random.Next(256);
                bad.Add(b);
            }
            foreach (var b in bad.Take(10)) Assert.Throws<InvalidDataException>(() => ModPackage.Read(new MemoryStream(b)));
            foreach (var b in bad.Skip(10))
                try { ModPackage.Read(new MemoryStream(b)); }
                catch (InvalidDataException) { }

            string home = Path.Combine(Path.GetTempPath(), "u9lib-" + Guid.NewGuid().ToString("N"));
            try
            {
                var lib = new ModLibrary(home);
                Directory.CreateDirectory(lib.Folder);
                for (int i = 0; i < 10; i++) File.WriteAllBytes(Path.Combine(lib.Folder, $"b{i}.u9mod"), bad[i]);
                File.WriteAllBytes(Path.Combine(lib.Folder, "good.u9mod"), good);
                Assert.Equal((10, 1), (lib.Items().Count(i => i.Problem != null), lib.Items().Count(i => i.Mod != null)));
            }
            finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
        }

        [Fact]
        public void ADeltaPromisingAnotherLengthIsRefusedBeforeAnythingIsSetAside()
        {
            var o = new byte[64];
            // magic, base 64, target 2147483647
            var delta = new byte[] { (byte)'U', (byte)'9', (byte)'D', (byte)'1', 64, 0xFF, 0xFF, 0xFF, 0xFF, 0x07, 0 };
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<InvalidDataException>(() => Delta.Apply(o, delta, 64));
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1 << 20);
        }

        [Fact]
        public void ImportingTheLibrarysOwnFileKeepsIt()
        {
            string home = Path.Combine(Path.GetTempPath(), "u9lib-" + Guid.NewGuid().ToString("N"));
            try
            {
                var lib = new ModLibrary(home);
                var o = new byte[64];
                var e = (byte[])o.Clone(); e[5] = 1;
                string src = Path.Combine(home, "x.u9mod");
                Directory.CreateDirectory(home);
                var mod = Mod("test.lib", ("static/a.dat", o, e));
                mod.Write(src);
                string kept = lib.Import(src).Path;
                Assert.Equal(kept, lib.Import(kept).Path);
                Assert.Equal("test.lib", Assert.Single(lib.Items()).Mod.Id);

                // under another name, as an older version of the manager or a person may have put it there
                string renamed = Path.Combine(lib.Folder, "mine.u9mod");
                File.Move(kept, renamed);
                Assert.Equal(kept, lib.Import(renamed).Path);
                Assert.Equal(kept, Assert.Single(lib.Items()).Path);

                // a new version replaces it, another mod than the catalog named does not
                mod.Version = "2.0";
                mod.Write(src);
                Assert.Throws<InvalidDataException>(() => lib.Import(src, "test.other"));
                Assert.Equal("1.0.0", Assert.Single(lib.Items()).Mod.Version);
                lib.Import(src, "test.lib");
                Assert.Equal("2.0", Assert.Single(lib.Items()).Mod.Version);
                Assert.Empty(Directory.EnumerateFiles(lib.Folder, "*.part"));
            }
            finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
        }

        // ---- M2

        [Fact]
        public void AModMadeOnTopOfAnotherAppliesToTheOriginalGame()
        {
            string root = Path.Combine(Path.GetTempPath(), "u9top-" + Guid.NewGuid().ToString("N")), home = Path.Combine(root, "home"), game = Path.Combine(root, "game");
            try
            {
                Directory.CreateDirectory(Path.Combine(game, "static"));
                string a = Path.Combine(game, "static", "a.dat"), b = Path.Combine(game, "static", "b.dat");
                byte[] o = new byte[64], first = new byte[64], both = new byte[64];
                first[0] = both[0] = 1; both[32] = 2;
                File.WriteAllBytes(Path.Combine(game, "u9.exe"), new byte[256]);
                File.WriteAllBytes(a, o); File.WriteAllBytes(b, o);
                var one = Mod("mod.one", ("static/a.dat", o, first), ("static/b.dat", o, first));
                Assert.True(new GameInstall(game, home).Apply(new[] { one }).Ok);

                // the editor saves one of its files; the other has a copy but is as the mod left it
                File.Copy(a, a + ".orig"); File.WriteAllBytes(a, both);
                File.Copy(b, b + ".orig");
                Assert.Equal(new[] { "static/a.dat" }, ModMaker.ChangedByEditor(game, home).Select(c => c.Path));
                Assert.Equal(new[] { "mod.one" }, ModMaker.CarriedMods(game, home));
                var two = ModMaker.FromEditorCopies(game, new ModPackage { Id = "mod.two", Name = "two" }, home);
                Assert.True(two.Files.Single().Base.Matches(o));

                var install = new GameInstall(game, home);
                Assert.True(install.Apply(new[] { two }, true).Ok);
                Assert.Equal(both, File.ReadAllBytes(a));
                Assert.Equal(o, File.ReadAllBytes(b));
                Assert.True(install.Apply(new[] { one, two }).Ok);
                Assert.Equal(both, File.ReadAllBytes(a));
                Assert.Equal(first, File.ReadAllBytes(b));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
