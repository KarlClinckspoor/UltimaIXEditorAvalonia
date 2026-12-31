using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace U9.Formats.Models
{
    /// <summary>
    /// Builds a sappear.flx model record from triangles: one limb (no transform), one LOD.
    /// <para>What is written, as read from the shipped models: header +0x08 the box's centre, +0x14 its height, +0x18
    /// the distance from the centre to the farthest vertex, +0x1C and +0x28 the same centre and radius again, +0x30 / +0x3C the box,
    /// +0x48 the LOD thresholds the shipped models use, +0x58 the centre once more; the limb table at +0x90, the limb
    /// header at 0x98 and the LOD block at 0xC8, as in every one-limb, one-LOD model. The LOD block: +0x04 flags,
    /// +0x0C centre, +0x18 radius, +0x1C box, counts, offsets; then the faces, vertices (shared corners merged),
    /// materials (runs of faces with one texture, frame and look) and the four face lists.</para>
    /// <para>What the game's collision test reads, and nothing repairs when it is wrong (the model then looks right but
    /// does not block): each corner's +4, the signed distance in bytes from the corner to its vertex; the face's plane
    /// at +0x5C (normal, always (c2 - c0) x (c1 - c0)) and +0x68 (distance, n·p + d = 0); the bytes +0x74 to +0x79, the
    /// corners with the lowest x, lowest y, highest x, highest y, lowest z and highest z; the u16 +0x7A, the root of the
    /// area; the flags 0x1000 to 0x8000, the size class of the area; and the four lists, the faces by lowest x rising,
    /// lowest y rising, highest x falling and highest y falling, with 0xFFFF before and after each, padded to 4 bytes.
    /// Every one of the 530,695 faces of the shipped models has its +4, plane, area and size class this way.</para>
    /// <para>Taken from <paramref name="template"/> when given (the model being replaced): the header's value at +0x64
    /// (the mass, made larger or smaller with the box) and the LOD flags but 0x400, which says that a material's texture moves, and
    /// the size class (4, 8 or 0x10). The materials' +0x02, +0x06 and +0x10 are left 0.</para>
    /// </summary>
    public static class SappearWriter
    {
        public const int FaceSize = 0x7C, MaterialSize = 0x18;
        static readonly uint[] Thresholds = { 0x3D090, 0x225510, 0x3D0900, 0xFFFFFFFF };

        public static byte[] Build(IReadOnlyList<ModelTriangle> tris, byte[] template = null)
        {
            if (tris == null || tris.Count == 0) throw new ArgumentException("A model needs at least one triangle.", nameof(tris));
            // the game's collision code reads the numbers of faces as signed 16-bit ones
            if (tris.Count > 0x7FFF) throw new ArgumentException("Too many triangles for a model (32767 at most).", nameof(tris));
            bool haveTemplate = SappearModel.IsModel(template);
            const int lodAt = 0xC8;
            uint flags = 4;
            if (haveTemplate)
            {
                int tl = BinaryPrimitives.ReadInt32LittleEndian(template.AsSpan(0x90 + 4));
                if (tl > 0 && tl + 8 <= template.Length) flags = BinaryPrimitives.ReadUInt32LittleEndian(template.AsSpan(tl + 4));
            }
            var lod = Block(InGameOrder(tris), flags, tris.Count, out var min, out var max, out var centre, out float radius);
            float height = max.Z - min.Z;
            var r8 = new byte[lodAt + lod.Length + 4];
            lod.CopyTo(r8, lodAt);

            void F(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(r8.AsSpan(at), v);
            void U(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(r8.AsSpan(at), v);
            void V(int at, Vector3 v) { F(at, v.X); F(at + 4, v.Y); F(at + 8, v.Z); }

            // header
            U(0, 1); U(4, 1);
            V(0x08, centre); F(0x14, height); F(0x18, radius); V(0x1C, centre); F(0x28, radius);
            V(0x30, min); V(0x3C, max);
            for (int i = 0; i < 4; i++) U(0x48 + 4 * i, Thresholds[i]);
            V(0x58, centre);
            // the physics uses +0x64 as the mass; for a new size it grows with the box
            float Box(Vector3 a, Vector3 b) { var s = Vector3.Max(b - a, Vector3.One); return s.X * s.Y * s.Z; }
            Vector3 T(int at) => new(BinaryPrimitives.ReadSingleLittleEndian(template.AsSpan(at)), BinaryPrimitives.ReadSingleLittleEndian(template.AsSpan(at + 4)), BinaryPrimitives.ReadSingleLittleEndian(template.AsSpan(at + 8)));
            if (haveTemplate) F(0x64, BinaryPrimitives.ReadSingleLittleEndian(template.AsSpan(0x64)) * (T(0x30) == min && T(0x3C) == max ? 1 : Box(min, max) / Box(T(0x30), T(0x3C))));
            else F(0x64, Math.Max(1, MathF.Abs(tris.Sum(t => Vector3.Dot(t.P0, Vector3.Cross(t.P1, t.P2))) / 6)));
            U(0x90, 0x98); U(0x94, lodAt);
            // limb: id 0, parent 0 (root), scale 1, no move, quaternion (w, x, y, z) = (1, 0, 0, 0)
            V(0x98 + 8, Vector3.One); F(0x98 + 0x20, 1);

            return r8;
        }

        /// <summary>One LOD block: the faces of a limb in its own space. Counts and lists as in the shipped models.</summary>
        /// <param name="allFaces">The faces of the whole model at this level.</param>
        static byte[] Block(IReadOnlyList<ModelTriangle> tris, uint flags, int allFaces, out Vector3 min, out Vector3 max, out Vector3 centre, out float radius)
        {
            // faces sorted into material runs; corners merged into shared vertices by position
            var faces = tris.Select((t, i) => (t, i)).OrderBy(x => x.t.Texture).ThenBy(x => x.t.Frame).ThenBy(x => LookOf(x.t)).ThenBy(x => x.i).Select(x => x.t).ToList();
            var verts = new List<Vector3>();
            var vertexOf = new Dictionary<Vector3, int>();
            int Vertex(Vector3 p)
            {
                if (!vertexOf.TryGetValue(p, out int k)) { k = verts.Count; verts.Add(p); vertexOf[p] = k; }
                return k;
            }
            var corners = faces.Select(f => (Vertex(f.P0), Vertex(f.P1), Vertex(f.P2))).ToList();
            var runs = new List<(int First, int Count)>();
            for (int i = 0; i < faces.Count; i++)
            {
                if (runs.Count > 0 && faces[runs[^1].First] is var f && f.Texture == faces[i].Texture && f.Frame == faces[i].Frame && LookOf(f) == LookOf(faces[i])) runs[^1] = (runs[^1].First, runs[^1].Count + 1);
                else runs.Add((i, 1));
            }

            min = new Vector3(float.MaxValue); max = new Vector3(float.MinValue);
            foreach (var v in verts) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
            // the game's tool started its maximum at FLT_MIN (the smallest positive float), not at -FLT_MAX, so no maximum
            // in the shipped headers is below ~0 (3,008 of 3,112 one-limb models match that way, 2,986 without it)
            max = Vector3.Max(max, new Vector3(1.17549435E-38f));
            var middle = centre = (min + max) / 2;
            radius = verts.Max(v => Vector3.Distance(middle, v));

            int faceBytes = faces.Count * FaceSize, vertBytes = verts.Count * 12, matBytes = runs.Count * MaterialSize;
            int listBytes = ((faces.Count + 2) * 2 + 3) & ~3;
            const int lodHeader = 0x80;
            int lodSize = lodHeader + faceBytes + vertBytes + matBytes + 4 * listBytes;
            var r8 = new byte[lodSize];

            void F(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(r8.AsSpan(at), v);
            void U(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(r8.AsSpan(at), v);
            void V(int at, Vector3 v) { F(at, v.X); F(at + 4, v.Y); F(at + 8, v.Z); }

            int L = 0, B = L + 4;
            U(L, (uint)lodSize);
            flags = runs.Any(r => (faces[r.First].Material & Moving) != 0) ? flags | 0x400 : flags & ~0x400u;      // as in every shipped model; without it moving textures stand still
            float across = (max - min).Length();       // the size class, by the box's diagonal as in every shipped model
            flags = flags & ~0x1Eu | (across < 110 ? 4u : across < 1100 ? 8u : 0x10u);
            U(L + 4, flags);
            V(L + 0x0C, centre); F(L + 0x18, radius); V(L + 0x1C, min); V(L + 0x28, max);
            int fo = 0x7C, vo = fo + faceBytes, mo = vo + vertBytes, lo = mo + matBytes;
            uint[] counts = { (uint)faces.Count, 0, (uint)verts.Count, 0, (uint)allFaces, (uint)runs.Count };
            for (int i = 0; i < 6; i++) U(L + 0x3C + 4 * i, counts[i]);
            int[] offs = { fo, vo, vo, mo, mo, lo, lo + listBytes, lo + 2 * listBytes, lo + 3 * listBytes };
            for (int i = 0; i < 9; i++) U(L + 0x54 + 4 * i, (uint)offs[i]);

            for (int i = 0; i < faces.Count; i++)
            {
                var t = faces[i];
                int f = B + fo + FaceSize * i;
                var (a, b, c) = corners[i];
                var ns = new[] { t.N0, t.N1, t.N2 };
                var uvs = new[] { t.T0, t.T1, t.T2 };
                int[] idx = { a, b, c };
                for (int k = 0; k < 3; k++)
                {
                    int cn = f + 0x1C * k;
                    U(cn, (uint)idx[k]);
                    U(cn + 4, (uint)(vo + 12 * idx[k] - (fo + FaceSize * i + 0x1C * k)));
                    V(cn + 8, ns[k]);
                    F(cn + 0x14, uvs[k].X); F(cn + 0x18, uvs[k].Y);
                }
                var n = Vector3.Cross(t.P2 - t.P0, t.P1 - t.P0);
                float area = n.Length() / 2;
                U(f + 0x54, (t.Flags & ~0xF000u) | (area < 11 ? 0x1000u : area < 110 ? 0x2000u : area < 1100 ? 0x4000u : 0x8000u));
                n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
                V(f + 0x5C, n);
                F(f + 0x68, -Vector3.Dot(n, t.P0));
                U(f + 0x70, t.Colour);
                Vector3[] ps = { t.P0, t.P1, t.P2 };
                for (int e = 0; e < 6; e++)
                {
                    var (axis, highest) = Extremes[e];
                    int best = 0;
                    for (int k = 1; k < 3; k++)
                        if (highest ? ps[k][axis] > ps[best][axis] : ps[k][axis] < ps[best][axis]) best = k;
                    r8[f + 0x74 + e] = (byte)best;
                }
                BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(f + 0x7A), (ushort)Math.Clamp(MathF.Sqrt(area), 1, 65535));
            }
            for (int i = 0; i < verts.Count; i++) V(B + vo + 12 * i, verts[i]);
            for (int i = 0; i < runs.Count; i++)
            {
                int m = B + mo + MaterialSize * i;
                var (first, count) = runs[i];
                var look = faces[first];
                int tex = look.Texture;
                BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(m), (ushort)(tex < 0 ? 0xFFFF : tex));
                BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(m + 4), (ushort)look.Material);
                BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(m + 8), (ushort)first);
                BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(m + 0xA), (ushort)count);
                r8[m + 0xC] = 0xFF; r8[m + 0xD] = (byte)(255 - look.SeeThrough);
                r8[m + 0xE] = (byte)look.Frame; r8[m + 0xF] = (byte)Math.Max(look.Frame, look.LastFrame);
                r8[m + 0x11] = (byte)look.FrameRate; r8[m + 0x12] = (byte)look.FrameMode;
            }
            var lowest = faces.Select(t => Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2))).ToArray();
            var highest4 = faces.Select(t => Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2))).ToArray();
            Func<int, float>[] keys = { i => lowest[i].X, i => lowest[i].Y, i => -highest4[i].X, i => -highest4[i].Y };
            r8.AsSpan(B + lo, 4 * listBytes).Fill(0xFF);        // 0xFFFF ends the walk through a list, in both directions
            for (int k = 0; k < 4; k++)
            {
                int at = B + lo + listBytes * k;
                var order = Enumerable.Range(0, faces.Count).OrderBy(keys[k]).ThenBy(i => i).ToArray();
                for (int i = 0; i < order.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(r8.AsSpan(at + 2 + 2 * i), (ushort)order[i]);
            }
            return r8;
        }

        /// <summary>
        /// A model of several limbs on the skeleton of another: each triangle goes to its <see cref="ModelTriangle.Limb"/>,
        /// in model space as the model stands. One LOD.
        /// </summary>
        /// <param name="skeleton">The model whose limbs, order and stance are taken.</param>
        /// <param name="places">New places for limbs, in model space; those left out keep theirs.</param>
        public static byte[] BuildLimbs(IReadOnlyList<ModelTriangle> tris, byte[] skeleton, IReadOnlyDictionary<int, Vector3> places = null)
        {
            if (tris == null || tris.Count == 0) throw new ArgumentException("A model needs at least one triangle.", nameof(tris));
            if (tris.Count > 0x7FFF) throw new ArgumentException("Too many triangles for a model (32767 at most).", nameof(tris));
            if (!SappearModel.IsModel(skeleton)) throw new ArgumentException("The skeleton is not a model.", nameof(skeleton));
            int nm = BinaryPrimitives.ReadInt32LittleEndian(skeleton), levels = BinaryPrimitives.ReadInt32LittleEndian(skeleton.AsSpan(4));
            int Header(int m) => BinaryPrimitives.ReadInt32LittleEndian(skeleton.AsSpan(0x90 + 4 * m * (levels + 1)));
            float R(int at) => BinaryPrimitives.ReadSingleLittleEndian(skeleton.AsSpan(at));
            for (int m = 0; m < nm; m++)
                for (int k = 0; k < 3; k++)
                    if (MathF.Abs(R(Header(m) + 8 + 4 * k) - 1) > 0.001f) throw new ArgumentException("This model's limbs are scaled, which cannot be taken over.", nameof(skeleton));
            var pose = SappearModel.Skeleton(skeleton);
            var index = new Dictionary<int, int>();
            for (int m = 0; m < nm; m++) index.TryAdd(pose[m].Id, m);
            var at = pose.Select(l => places != null && places.TryGetValue(l.Id, out var p) ? p : l.Place).ToArray();
            var own = new List<ModelTriangle>[nm];
            foreach (var t in InGameOrder(tris))
            {
                if (!index.TryGetValue(t.Limb, out int m)) throw new ArgumentException($"The skeleton has no limb {t.Limb}.", nameof(tris));
                var back = Quaternion.Conjugate(pose[m].Turn);
                var o = t;
                o.P0 = Vector3.Transform(t.P0 - at[m], back); o.P1 = Vector3.Transform(t.P1 - at[m], back); o.P2 = Vector3.Transform(t.P2 - at[m], back);
                o.N0 = Vector3.Transform(t.N0, back); o.N1 = Vector3.Transform(t.N1, back); o.N2 = Vector3.Transform(t.N2, back);
                (own[m] ??= new()).Add(o);
            }

            var record = new MemoryStream();
            record.Write(skeleton, 0, 0x90);
            record.SetLength(0x90 + 8 * nm);
            record.Position = record.Length;
            var offsets = new byte[8 * nm];
            var header = new byte[0x30];
            for (int m = 0; m < nm; m++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(offsets.AsSpan(8 * m), (int)record.Position);
                skeleton.AsSpan(Header(m), 0x30).CopyTo(header);
                if (places != null)
                {
                    int p = index[pose[m].Parent];
                    var local = p == m ? at[m] : Vector3.Transform(at[m] - at[p], Quaternion.Conjugate(pose[p].Turn));
                    for (int k = 0; k < 3; k++) BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(0x14 + 4 * k), local[k]);
                }
                record.Write(header);
                BinaryPrimitives.WriteInt32LittleEndian(offsets.AsSpan(8 * m + 4), (int)record.Position);
                record.Write(own[m] == null ? new byte[4] : Block(own[m], 4, tris.Count, out _, out _, out _, out _));
            }
            record.Write(new byte[4]);
            var r = record.ToArray();
            offsets.CopyTo(r, 0x90);
            BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(4), 1);

            // Sizes of the whole. The makers took the boxes over movements the file does not have, so they grow with the figure
            static (Vector3 Low, Vector3 High) Box(IEnumerable<ModelTriangle> of)
            {
                var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
                foreach (var t in of) { lo = Vector3.Min(lo, Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2))); hi = Vector3.Max(hi, Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2))); }
                return (lo, hi);
            }
            var (a0, a1) = Box(SappearModel.Triangles(skeleton));
            var (b0, b1) = Box(tris);
            float by = Math.Max(1, (b1 - b0).Length() / Math.Max(1, (a1 - a0).Length()));
            if (by > 1.001f)
                foreach (int o in new[] { 0x08, 0x0C, 0x10, 0x14, 0x18, 0x28, 0x30, 0x34, 0x38, 0x3C, 0x40, 0x44 })
                    BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(o), BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(o)) * by);
            // one level now, never swapped for another
            for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(0x48 + 4 * i), Thresholds[i]);
            return r;
        }

        /// <summary>Material flag: its texture is animated.</summary>
        const int Moving = 0x10;
        static (int, int, int, int, int) LookOf(ModelTriangle t) => (t.Material, t.LastFrame, t.FrameRate, t.FrameMode, t.SeeThrough);

        /// <summary>What the bytes +0x74 to +0x79 of a face name: the axis, and whether its highest or lowest corner.</summary>
        static readonly (int Axis, bool Highest)[] Extremes = { (0, false), (1, false), (0, true), (1, true), (2, false), (2, true) };

        /// <summary>
        /// The faces with their corners in the game's order, where (c2 - c0) x (c1 - c0) points out of the solid side: a
        /// mesh made new in Blender runs the other way round, and would let everything through. Decided for each piece
        /// of joined faces, by the way most of its area looks against its corner normals, not face by face: 1,481 faces
        /// of the shipped models have normals that lean against their own winding, and are right as they are.
        /// </summary>
        static List<ModelTriangle> InGameOrder(IReadOnlyList<ModelTriangle> tris)
        {
            var piece = Enumerable.Range(0, tris.Count).ToArray();
            int Of(int i) { while (piece[i] != i) i = piece[i] = piece[piece[i]]; return i; }
            var at = new Dictionary<Vector3, int>();
            for (int i = 0; i < tris.Count; i++)
                foreach (var p in new[] { tris[i].P0, tris[i].P1, tris[i].P2 })
                    if (at.TryGetValue(p, out int other)) piece[Of(i)] = Of(other); else at[p] = i;
            var against = new float[tris.Count];
            var all = new float[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                var t = tris[i];
                var n = Vector3.Cross(t.P2 - t.P0, t.P1 - t.P0);
                float side = Vector3.Dot(n, t.N0 + t.N1 + t.N2);
                if (side == 0) continue;
                all[Of(i)] += n.Length();
                if (side < 0) against[Of(i)] += n.Length();
            }
            return tris.Select((t, i) =>
            {
                if (against[Of(i)] <= all[Of(i)] * 0.501f) return t;
                (t.P1, t.P2) = (t.P2, t.P1);
                (t.N1, t.N2) = (t.N2, t.N1);
                (t.T1, t.T2) = (t.T2, t.T1);
                return t;
            }).ToList();
        }
    }
}
