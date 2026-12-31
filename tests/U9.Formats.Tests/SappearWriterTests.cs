using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Models;
using Xunit;

namespace U9.Formats.Tests
{
    public class SappearWriterTests
    {
        static string Key(ModelTriangle t) =>
            $"{t.Texture} {t.Frame} {t.Flags:X} {t.Colour:X} " + string.Join(" ", new[] { t.P0, t.P1, t.P2 }.Select(p => $"{p.X:0.00},{p.Y:0.00},{p.Z:0.00}")) +
            " " + string.Join(" ", new[] { t.T0, t.T1, t.T2 }.Select(p => $"{p.X:0.0000},{p.Y:0.0000}")) +
            " " + string.Join(" ", new[] { t.N0, t.N1, t.N2 }.Select(p => $"{p.X:0.000},{p.Y:0.000},{p.Z:0.000}"));

        static float F(byte[] r, int o) => BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(o));
        static int U32(byte[] r, int o) => BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(o));

        [Fact]
        public void RebuiltModelsReadBackTheSameAndTheirBoundsMatchTheGames()
        {
            using var sap = FlxArchive.Open(GameData.PathOf(Path.Combine("static", "sappear.flx")));
            int rebuilt = 0, boundsChecked = 0;
            var mismatched = new System.Collections.Generic.List<string>();
            foreach (int i in sap.UsedIndices().Where(i => i % 5 == 0))
            {
                var r = sap.Read(i);
                if (!SappearModel.IsModel(r) || U32(r, 0) != 1) continue;
                var tris = SappearModel.Triangles(r);
                if (tris.Count == 0) continue;
                var built = SappearWriter.Build(tris, r);
                Assert.True(SappearModel.IsModel(built));
                Assert.Equal(1, SappearModel.LodCount(built));
                var back = SappearModel.Triangles(built);
                Assert.Equal(tris.Select(Key).OrderBy(k => k, StringComparer.Ordinal), back.Select(Key).OrderBy(k => k, StringComparer.Ordinal));
                rebuilt++;
                // one LOD, no mount points: the header's box, centre, height and radius are the game's own
                int L = U32(r, 0x94);
                if (U32(r, 4) == 1 && U32(r, L + 0x40) == 0 && U32(r, L + 0x48) == 0)
                {
                    // some models keep vertices no face uses, which a rebuild cannot know about
                    var off = new[] { 0x08, 0x0C, 0x10, 0x14, 0x18, 0x30, 0x34, 0x38, 0x3C, 0x40, 0x44 }
                        .Where(o => Math.Abs(F(r, o) - F(built, o)) >= 0.05f + (o == 0x18 ? 0.01f : 0.001f) * Math.Abs(F(r, o))).ToList();
                    if (off.Count > 0) mismatched.Add($"model {i} +0x{off[0]:X2}: game {F(r, off[0])}, built {F(built, off[0])}");
                    boundsChecked++;
                }
            }
            Assert.True(rebuilt > 400, $"{rebuilt} rebuilt");
            Assert.True(boundsChecked > 200, $"{boundsChecked} bounds checked");
            Assert.True(mismatched.Count <= boundsChecked / 20, $"{mismatched.Count} of {boundsChecked}: " + string.Join("; ", mismatched.Take(8)));
        }

        [Fact]
        public void FacePlanesAndListsAreAsTheGameKeepsThem()
        {
            using var sap = FlxArchive.Open(GameData.PathOf(Path.Combine("static", "sappear.flx")));
            var r = sap.Read(0);      // a 320-unit cube
            var built = SappearWriter.Build(SappearModel.Triangles(r), r);
            int L = U32(built, 0x94), B = L + 4, faces = U32(built, L + 0x3C), fo = U32(built, L + 0x54);
            Assert.Equal(12, faces);
            for (int i = 0; i < faces; i++)
            {
                int f = B + fo + SappearWriter.FaceSize * i;
                var n = new System.Numerics.Vector3(F(built, f + 0x5C), F(built, f + 0x60), F(built, f + 0x64));
                Assert.Equal(1f, n.Length(), 3);
                Assert.Equal(-160f, F(built, f + 0x68), 2);      // every face of the cube is 160 from its middle
            }
            Assert.Equal(U32(built, 0) == 1 ? U32(built, L) + L + 4 : 0, built.Length);
        }

        static int U16(byte[] r, int o) => BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(o));

        /// <summary>What is wrong with the data of the collision test in a model's first part and level, by the game's rules.</summary>
        static System.Collections.Generic.List<string> CollisionFaults(byte[] r)
        {
            var bad = new System.Collections.Generic.List<string>();
            int L = U32(r, 0x94), B = L + 4, n = U32(r, L + 0x3C), fo = U32(r, L + 0x54), vo = U32(r, L + 0x5C);
            var ps = new System.Numerics.Vector3[n][];
            for (int i = 0; i < n; i++)
            {
                int f = B + fo + 0x7C * i;
                ps[i] = new System.Numerics.Vector3[3];
                for (int k = 0; k < 3; k++)
                {
                    int c = f + 0x1C * k, v = c + U32(r, c + 4);
                    if (v != B + vo + 12 * U32(r, c)) { bad.Add($"face {i} corner {k}: +4 leads to {v}"); return bad; }
                    ps[i][k] = new System.Numerics.Vector3(F(r, v), F(r, v + 4), F(r, v + 8));
                }
                var p = ps[i];
                var cross = System.Numerics.Vector3.Cross(p[2] - p[0], p[1] - p[0]);
                var plane = new System.Numerics.Vector3(F(r, f + 0x5C), F(r, f + 0x60), F(r, f + 0x64));
                float area = cross.Length() / 2;
                if (area > 0.01f && System.Numerics.Vector3.Dot(plane, cross) <= 0) bad.Add($"face {i}: the plane is on the wrong side");
                for (int e = 0; e < 6; e++)
                {
                    int axis = e < 4 ? e % 2 : 2;
                    bool highest = e is 2 or 3 or 5;
                    float want = highest ? p.Max(q => q[axis]) : p.Min(q => q[axis]);
                    if (r[f + 0x74 + e] > 2 || Math.Abs(p[r[f + 0x74 + e]][axis] - want) > 0.001f) bad.Add($"face {i}: +0x{0x74 + e:X}");
                }
                if (Math.Abs(U16(r, f + 0x7A) - Math.Clamp(Math.Floor(Math.Sqrt(area)), 1, 65535)) > 1) bad.Add($"face {i}: +0x7A");
                int size = area < 11 ? 0x1000 : area < 110 ? 0x2000 : area < 1100 ? 0x4000 : 0x8000;
                bool onTheEdge = new[] { 11f, 110f, 1100f }.Any(x => Math.Abs(area - x) < x * 0.001f);
                if (!onTheEdge && (U32(r, f + 0x54) & 0xF000) != size) bad.Add($"face {i}: size class");
            }
            Func<int, float>[] keys = { i => ps[i].Min(p => p.X), i => ps[i].Min(p => p.Y), i => -ps[i].Max(p => p.X), i => -ps[i].Max(p => p.Y) };
            for (int k = 0; k < 4; k++)
            {
                int at = B + U32(r, L + 0x68 + 4 * k);
                if (U16(r, at) != 0xFFFF || U16(r, at + 2 * (n + 1)) != 0xFFFF) { bad.Add($"list {k}: no end mark"); continue; }
                var order = Enumerable.Range(1, n).Select(j => U16(r, at + 2 * j)).ToList();
                if (!order.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, n))) { bad.Add($"list {k}: not every face once"); continue; }
                for (int j = 1; j < n; j++) if (keys[k](order[j]) < keys[k](order[j - 1]) - 0.001f) { bad.Add($"list {k}: out of order at {j}"); break; }
            }
            return bad;
        }

        [Fact]
        public void TheCollisionDataIsAsTheGameWantsIt()
        {
            using var sap = FlxArchive.Open(GameData.PathOf(Path.Combine("static", "sappear.flx")));
            int shipped = 0, right = 0;
            foreach (int i in sap.UsedIndices().Where(i => i % 5 == 0))
            {
                var r = sap.Read(i);
                if (!SappearModel.IsModel(r) || U32(r, 0) != 1) continue;
                var tris = SappearModel.Triangles(r);
                if (tris.Count == 0) continue;
                shipped++;
                if (CollisionFaults(r).Count == 0) right++;      // the rules themselves, held against the game's own files
                var faults = CollisionFaults(SappearWriter.Build(tris, r));
                Assert.True(faults.Count == 0, $"model {i}: " + string.Join("; ", faults.Take(5)));
            }
            Assert.True(shipped > 400, $"{shipped} models");
            Assert.True(right > shipped * 0.98, $"only {right} of {shipped} shipped models follow the rules");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ANewMeshBlocksWhicheverWayItIsWound(bool turned)
        {
            var up = System.Numerics.Vector3.UnitZ;
            var tris = new[] { 0, 1, 2 }.Select(i =>        // an odd number of faces: the lists need their padding
            {
                var t = new ModelTriangle { P0 = new(i * 50, 0, 7), P1 = new(i * 50 + 40, 0, 7), P2 = new(i * 50, 40, 7), N0 = up, N1 = up, N2 = up, T1 = new(1, 0), T2 = new(0, 1), Texture = -1 };
                if (turned) (t.P1, t.P2, t.T1, t.T2) = (t.P2, t.P1, t.T2, t.T1);
                return t;
            }).ToList();
            var r = SappearWriter.Build(tris);
            Assert.Empty(CollisionFaults(r));
            var back = SappearModel.Triangles(r);
            Assert.All(back, t => Assert.True(System.Numerics.Vector3.Dot(System.Numerics.Vector3.Cross(t.P2 - t.P0, t.P1 - t.P0), up) > 0));
            Assert.All(back, t => Assert.Equal(t.P1.X > t.P0.X ? new(1, 0) : new System.Numerics.Vector2(0, 1), t.T1));
        }
    }
}
