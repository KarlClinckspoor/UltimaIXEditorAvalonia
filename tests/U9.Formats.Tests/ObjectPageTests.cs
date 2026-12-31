using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;
using Xunit;

namespace U9.Formats.Tests
{
    /// <summary>
    /// Reads an object file the way the game's allocator does, from the bytes alone (nothing of ObjectMap is used), and
    /// lists everything the game would stumble over.
    /// </summary>
    static class GameReader
    {
        public static List<string> Problems(byte[] d, bool isFixed)
        {
            var bad = new List<string>();
            uint U(long at) => at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)at)) : 0xFFFFFFFF;
            int table = isFixed ? 0x1C : 0x20, w = (int)U(isFixed ? 0x10 : 0x14), h = (int)U(isFixed ? 0x14 : 0x18), size = isFixed ? 24 : 32;
            int ds = table + 4 * w * h + 4;
            long dataSize = U(isFixed ? 8 : 0xC);
            var pagesSeen = new HashSet<uint>();
            for (int c = 0; c < w * h; c++)
            {
                var pages = new List<uint>();
                for (uint e = U(table + 4 * c); e != 0; e = U(ds + (e - 1)))
                {
                    if ((e & 0xFFF) != 1 || e - 1 + 4096 > dataSize) { bad.Add($"chunk {c}: page link 0x{e:X}"); break; }
                    if (!pagesSeen.Add(e - 1)) { bad.Add($"chunk {c}: page 0x{e - 1:X} is in two chains"); break; }
                    pages.Add(e - 1);
                }
                var owner = new Dictionary<uint, string>();       // 8-byte steps
                void Claim(uint at, int n, int grid, string what)
                {
                    uint page = at & ~0xFFFu, r = at & 0xFFF;
                    if (!pages.Contains(page)) { bad.Add($"chunk {c}: {what} 0x{at:X} is not in the chunk's pages"); return; }
                    if (r < 0x60 || (r - 0x60) % grid != 0 || r + n > 4096) bad.Add($"chunk {c}: {what} 0x{at:X} is off the grid");
                    for (uint u = at; u < at + n; u += 8) if (!owner.TryAdd(u, what)) { bad.Add($"chunk {c}: {what} 0x{at:X} lies over a {owner[u]}"); return; }
                }
                foreach (uint p in pages)
                {
                    int records = 0, halves = 0;
                    for (uint f = U(ds + p + 4); f != 0 && bad.Count < 50; f = U(ds + f)) { Claim(f, size, size, "free slot"); records++; }
                    if (!isFixed) for (uint f = U(ds + p + 8); f != 0 && bad.Count < 50; f = U(ds + f + 4)) { Claim(f, 16, 16, "free segment"); halves++; }
                    long capacity = isFixed ? 166 : 250;
                    long used = isFixed ? records + U(ds + p + 0x14) : 2 * (records + U(ds + p + 0x14)) + halves + U(ds + p + 0x18);
                    if (used != capacity) bad.Add($"page 0x{p:X}: free and counted slots make {used}, not {capacity}");
                }
                if (pages.Count == 0) continue;
                void Object(uint at, long parent, int depth)
                {
                    if (bad.Count > 50) return;
                    Claim(at, size, size, "record");
                    if (isFixed) return;
                    if (parent >= 0 && U(ds + at + 0xC) != parent) bad.Add($"item 0x{at:X} names container 0x{U(ds + at + 0xC):X}, not 0x{parent:X}");
                    uint seg = U(ds + at + 0x1C) & ~1u;
                    while (seg != 0 && bad.Count < 50)
                    {
                        Claim(seg, 16, 16, "segment");
                        uint next = 0;
                        for (int k = 0; k < Math.Min(3, (int)d[ds + seg]); k++)
                        {
                            uint v = U(ds + seg + 4 + 4 * k);
                            if (d[ds + seg + 1 + k] == 0xFF) next = v & ~1u;
                            if (d[ds + seg + 1 + k] == 5)
                                for (uint i = v & ~1u; i != 0 && ds + (long)i + 32 <= d.Length && (U(ds + i + 0x14) & 0x200) != 0 && bad.Count < 50; i = U(ds + i) & ~1u) Object(i, at, depth + 1);
                        }
                        seg = next;
                    }
                }
                for (int s = 0; s < 16; s++)
                    for (uint o = U(ds + pages[0] + 0x20 + 4 * s) & ~1u; o != 0 && bad.Count < 50; o = U(ds + o) & ~1u) Object(o, -1, 0);
            }
            for (uint e = U(ds - 4); e != 0; e = U(ds + (e - 1)))
                if ((e & 0xFFF) != 1 || e - 1 + 4096 > dataSize || !pagesSeen.Add(e - 1)) { bad.Add($"unused page 0x{e:X}"); break; }
            return bad;
        }

        public static void AssertSound(ObjectMap m) => Assert.Empty(Problems(m.Data, m.Kind == ObjectFileKind.Fixed));
    }

    public class ObjectPageTests
    {
        static ObjectMap Nonfixed(int map) => Load("runtime", $"nonfixed.{map}", ObjectFileKind.Nonfixed);
        static ObjectMap Fixed(int map) => Load("static", $"fixed.{map}", ObjectFileKind.Fixed);

        /// <summary>By name in any case: the GOG release has FIXED.40 beside fixed.9.</summary>
        static ObjectMap Load(string folder, string name, ObjectFileKind kind)
        {
            GameData.Require();
            return ObjectMap.Load(GameData.PathOf(GameData.Files(folder, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)).Single()), kind);
        }

        [Fact]
        public void HeightsAreSignedAndSceneryHasTheHiddenFlag()
        {
            var m = Fixed(143);
            var below = m.Objects.Where(o => o.Z < 0).ToList();
            Assert.Equal(87, below.Count);
            Assert.All(below, o => Assert.InRange(o.Z, -2000, -1));
            var a = m.Objects.First(o => o.Z > 0);
            m.BeginEdit("test");
            a.MoveTo(a.MapX, a.MapY, -12);
            m.EndEdit();
            Assert.Equal(-12, a.Z);
            Assert.Throws<ArgumentOutOfRangeException>(() => a.MoveTo(a.MapX, a.MapY, 40000));
            // blockers nobody sees: all of these types on Britannia are hidden
            var britannia = Fixed(9);
            Assert.All(britannia.Objects.Where(o => o.Type is 5133 or 5134), o => Assert.True(britannia.IsUnseen(o)));
            Assert.Contains(britannia.Objects, o => o.Type == 895 && !britannia.IsUnseen(o));
        }

        /// <summary>A unique character away from map 0 keeps the offset its belongings have there; here somebody else's things may lie at it.</summary>
        [Fact]
        public void ACharacterWhoseThingsAreElsewhereLeavesWhatLiesThereAlone()
        {
            var m = Nonfixed(9);
            var holder = Containers(m).First();
            var things = m.ContentsOf(holder).Select(i => (i.FileOffset, i.Raw)).ToList();
            m.CarriesElsewhere = new HashSet<int> { holder.Type };
            Assert.Empty(m.ContentsOf(holder));
            Assert.Empty(m.TreeOf(holder).Contents);
            m.BeginEdit("delete");
            m.Remove(holder);
            m.EndEdit();
            Assert.All(things, t => Assert.Equal(t.Raw, m.Data.AsSpan(t.FileOffset, t.Raw.Length).ToArray()));
        }

        static List<MapObject> Containers(ObjectMap m) => m.Objects.Where(o => m.ContentsOf(o).Count > 0).ToList();
        static string Items(ObjectMap m, MapObject o) => string.Join(" | ", m.ContentsOf(o).Select(i => $"{i.Type} {i.Model} {string.Join(",", m.PropertiesOf(i).Select(p => (p.Id, p.A, p.B)))}"));

        [Theory]
        [MemberData(nameof(ObjectCrowdingTests.AllFiles), MemberType = typeof(ObjectCrowdingTests))]
        public void ShippedFilesNeedNoRepair(string relative, bool isFixed)
        {
            GameData.Require();
            var bytes = File.ReadAllBytes(GameData.PathOf(relative));
            Assert.Empty(GameReader.Problems(bytes, isFixed));
            var m = ObjectMap.Read((byte[])bytes.Clone(), isFixed ? ObjectFileKind.Fixed : ObjectFileKind.Nonfixed);
            Assert.True(m.IsSound);
            Assert.Null(m.Repair());
            Assert.Equal(bytes, m.Data);
        }

        [Fact]
        public void ACopiedContainerHasItsOwnContentsThatNameIt()
        {
            var m = Nonfixed(9);
            foreach (var o in Containers(m))
            {
                string was = Items(m, o);
                var c = m.Duplicate(o, (o.MapX + 9 * 4096) % (m.Width * 4096), o.MapY, o.Z);
                Assert.Equal(was, Items(m, c));
                Assert.Empty(m.ContentsOf(o).Select(i => i.FileOffset).Intersect(m.ContentsOf(c).Select(i => i.FileOffset)));
                Assert.All(m.ContentsOf(c), i => Assert.Equal((c.ChunkX, c.ChunkY), (i.ChunkX, i.ChunkY)));
            }
            GameReader.AssertSound(m);
            var a = Containers(m)[0];
            var b = m.Duplicate(a, a.MapX + 1, a.MapY, a.Z);
            var item = m.ContentsOf(b)[0];
            int type = m.ContentsOf(a)[0].Link;
            m.SetLink(item, 4321);
            Assert.Equal((type, 4321), (m.ContentsOf(a)[0].Link, m.ContentsOf(b)[0].Link));
        }

        [Fact]
        public void AMovedContainerTakesItsContentsAlongAndLeavesNothingBehind()
        {
            var m = Nonfixed(9);
            long used = Used(m);
            foreach (var o in Containers(m))
            {
                string was = Items(m, o);
                o.MoveTo((o.MapX + 5 * 4096) % (m.Width * 4096), o.MapY, o.Z);
                Assert.Equal(was, Items(m, o));
            }
            GameReader.AssertSound(m);
            Assert.Equal(used, Used(m));
        }

        /// <summary>Records and segments the pages count, in 16-byte units.</summary>
        static long Used(ObjectMap m)
        {
            long n = 0;
            for (int cy = 0; cy < m.Height; cy++)
                for (int cx = 0; cx < m.Width; cx++)
                    foreach (int p in m.PagesOf(cx, cy))
                        n += 2 * BinaryPrimitives.ReadUInt32LittleEndian(m.Data.AsSpan(m.DataStart + p + 0x14)) + BinaryPrimitives.ReadUInt32LittleEndian(m.Data.AsSpan(m.DataStart + p + 0x18));
            return n;
        }

        [Fact]
        public void PlacingAndDeletingAgainAndAgainDoesNotGrowTheFile()
        {
            foreach (var m in new[] { Nonfixed(9), Fixed(9) })
            {
                var o = m.Kind == ObjectFileKind.Nonfixed ? Containers(m).First(c => m.TreeOf(c).Segments.Count > 1 || m.ContentsOf(c).Count > 1) : m.Objects[100];
                m.Remove(m.Duplicate(o, o.MapX, o.MapY, o.Z));
                int size = m.Data.Length;
                long used = Used(m);
                for (int i = 0; i < 1000; i++) m.Remove(m.Duplicate(o, o.MapX, o.MapY, o.Z));
                Assert.Equal((size, used), (m.Data.Length, Used(m)));
                GameReader.AssertSound(m);
            }
        }

        [Fact]
        public void AFileGrowsByFourPagesOfWhichThreeWait()
        {
            var m = Fixed(9);
            var o = m.Objects[0];
            int size = m.Data.Length;
            m.BeginEdit("fill");
            while (m.Data.Length == size) m.Duplicate(o, o.ChunkX + 5, o.ChunkY + 6, o.Z);
            var e = m.EndEdit();
            Assert.Equal(size + 4 * 4096, m.Data.Length);
            GameReader.AssertSound(m);
            var grown = m.ToBytes();
            m.Undo(e);
            Assert.Equal(size, m.Data.Length);
            GameReader.AssertSound(m);
            m.Redo(e);
            Assert.Equal(grown, m.Data);
            for (int i = 0; i < 3 * 166; i++) m.Duplicate(o, o.ChunkX + 5, o.ChunkY + 6, o.Z);
            Assert.Equal(size + 4 * 4096, m.Data.Length);
            GameReader.AssertSound(m);
        }

        [Fact]
        public void ARecordNpcFlxPointsAtStaysWhereItIs()
        {
            var m = Nonfixed(0);
            var npc = m.Objects.First(o => o.Type < 0x200);
            m.Pinned = new HashSet<int> { npc.FileOffset - m.DataStart };
            Assert.False(m.CanLeaveChunk(npc));
            Assert.Throws<InvalidOperationException>(() => m.Remove(npc));
            int at = npc.FileOffset;
            npc.MoveTo(npc.ChunkX + 10, npc.ChunkY + 20, npc.Z);
            Assert.Equal(at, npc.FileOffset);
            Assert.Throws<InvalidOperationException>(() => npc.MoveTo((npc.MapX + 4096) % (m.Width * 4096), (npc.MapY + 4096) % (m.Height * 4096), npc.Z));
            Assert.NotNull(m.Duplicate(npc, npc.MapX, npc.MapY, npc.Z));
        }

        [Fact]
        public void ManyMixedEditsKeepEveryFileSoundAndUndoWhole()
        {
            foreach (var m in new[] { Nonfixed(9), Fixed(9), Nonfixed(145), Nonfixed(41), Fixed(40), Nonfixed(2) })
            {
                if (m.Objects.Count == 0) continue;
                var start = m.ToBytes();
                var rnd = new Random(3);
                var edits = new List<ObjectEdit>();
                for (int i = 0; i < 400; i++)
                {
                    var o = m.Objects[rnd.Next(m.Objects.Count)];
                    int x = rnd.Next(m.Width * 4096), y = rnd.Next(m.Height * 4096);
                    m.BeginEdit("mix");
                    switch (rnd.Next(5))
                    {
                        case 0: m.Remove(o); break;
                        case 1: o.MoveTo(x, y, o.Z); break;
                        case 2: m.Duplicate(o, o.MapX, o.MapY, o.Z); break;
                        case 3: m.Duplicate(o, x, y, o.Z); break;
                        default:
                            if (m.Kind == ObjectFileKind.Nonfixed && m.PropertiesOf(o).All(p => p.Id != 0x76)) m.AddProperty(o, 0x76, 1, 2);
                            break;
                    }
                    if (m.EndEdit() is { } e) edits.Add(e);
                }
                GameReader.AssertSound(m);
                Assert.True(m.IsSound);
                foreach (var e in Enumerable.Reverse(edits)) m.Undo(e);
                Assert.Equal(start, m.Data);
            }
        }

        // ---- files older versions wrote

        /// <summary>What version 0.0.6 did on Ctrl+D: room above the page's last non-zero byte and +0x04, which it then set as "first free byte".</summary>
        static void OldDuplicate(byte[] d, bool isFixed, int page, int ds, int record)
        {
            int size = isFixed ? 24 : 32;
            uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));
            void W(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(at), v);
            int Take(int n)
            {
                int top = Math.Max(page + 0x60, (int)Math.Min(U(ds + page + 4), (uint)(page + 4096)));
                for (int i = page + 4095; i >= page + 0x60; i--) if (d[ds + i] != 0) { top = Math.Max(top, i + 1); break; }
                top = (top + 7) & ~7;
                if (top + n > page + 4096) return -1;
                W(ds + page + 4, (uint)(top + n));
                return top;
            }
            int at = Take(size);
            if (at < 0) return;
            W(ds + page + 0x14, U(ds + page + 0x14) + 1);
            d.AsSpan(ds + record, size).CopyTo(d.AsSpan(ds + at));
            if (!isFixed && U(ds + record + 0x1C) is uint seg && seg != 0)
            {
                int s = Take(16);
                if (s < 0) { W(ds + at + 0x1C, 0); }
                else
                {
                    d.AsSpan(ds + (int)(seg & ~1u), 16).CopyTo(d.AsSpan(ds + s));
                    W(ds + at + 0x1C, (uint)s);
                    W(ds + page + 0x18, U(ds + page + 0x18) + 1);
                }
            }
            // into the same list, in front
            int x = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ds + record + 4)), y = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(ds + record + 6));
            int head = ds + page + 0x20 + 4 * (x / 1024 + y / 1024 * 4);
            W(ds + at, U(head));
            W(head, (uint)at);
        }

        static string What(ObjectMap m, MapObject o) => $"{o.MapX} {o.MapY} {o.Z} {o.Type} {o.Rotation} {o.Flags} {o.Model} {o.Link} " +
            string.Join(",", m.PropertiesOf(o).Where(p => p.Id != PropertyNames.Contents).Select(p => (p.Id, p.A, p.B))) + " [" + Items(m, o) + "]";

        [Theory]
        [InlineData(9, false)]
        [InlineData(9, true)]
        [InlineData(4, false)]
        [InlineData(0, false)]
        public void AFileAnOlderEditorSavedIsPutInOrder(int map, bool isFixed)
        {
            var m = isFixed ? Fixed(map) : Nonfixed(map);
            var kind = m.Kind;
            var d = m.ToBytes();
            var shipped = m.Objects.Select(o => o.FileOffset).ToHashSet();
            int damaged = 0;
            foreach (var chunk in m.Objects.GroupBy(o => (o.ChunkX, o.ChunkY)).ToList())
            {
                int page = m.PagesOf(chunk.Key.ChunkX / 4096, chunk.Key.ChunkY / 4096)[0];
                foreach (var o in chunk.OrderByDescending(o => m.ContentsOf(o).Count).Take(3)) { OldDuplicate(d, isFixed, page, m.DataStart, o.FileOffset - m.DataStart); damaged++; }
            }
            Assert.NotEmpty(GameReader.Problems(d, isFixed));
            var old = ObjectMap.Read((byte[])d.Clone(), kind);
            var was = old.Objects.Select(o => What(old, o)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            Assert.False(old.IsSound);

            var done = old.Repair();
            Assert.InRange(done.Objects, 1, 2 * damaged);
            GameReader.AssertSound(old);
            Assert.True(old.IsSound);
            Assert.Null(old.Repair());
            Assert.Equal(was, old.Objects.Select(o => What(old, o)).OrderBy(k => k, StringComparer.Ordinal));
            var back = ObjectMap.Read(old.ToBytes(), kind);
            Assert.Equal(was, back.Objects.Select(o => What(back, o)).OrderBy(k => k, StringComparer.Ordinal));
            // what the game's own files hold stays in place: NPC.FLX points at some of it
            Assert.Superset(shipped, back.Objects.Select(o => o.FileOffset).ToHashSet());

            // and it is a normal file to edit from here on
            old.BeginEdit("copy");
            old.Duplicate(old.Objects[0], old.Objects[0].MapX, old.Objects[0].MapY, old.Objects[0].Z);
            old.Undo(old.EndEdit());
            GameReader.AssertSound(old);
        }

        /// <summary>Version 0.0.6 left a moved container's contents in the old chunk, naming the place the container had been.</summary>
        [Fact]
        public void ContentsLeftBehindByAnOlderEditorFollowTheirContainer()
        {
            var m = Nonfixed(9);
            var bag = Containers(m).First(o => m.TreeOf(o).Segments.Count == 1);
            string was = Items(m, bag);
            var raw = bag.Raw;
            var seg = m.Data.AsSpan(m.DataStart + bag.PropertyOffset, 16).ToArray();
            // a bare object in another chunk, then the bag's record and segment written over it: the old state of things
            int x = (bag.MapX + 9 * 4096) % (m.Width * 4096);
            var there = m.Add(raw, new byte[] { 1, 0x11, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, x, bag.MapY, 77);
            seg.CopyTo(m.Data.AsSpan(m.DataStart + there.PropertyOffset));
            Assert.Equal(was, Items(m, there));
            Assert.False(m.IsSound);
            Assert.NotNull(m.Repair());
            GameReader.AssertSound(m);
            Assert.Equal(was, Items(m, there));
            Assert.Equal(was, Items(m, bag));
        }
    }
}
