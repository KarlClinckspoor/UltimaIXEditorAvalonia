using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace U9.Formats.Models
{
    /// <summary>One triangle of a model, already in model space.</summary>
    public struct ModelTriangle
    {
        public Vector3 P0, P1, P2;
        public Vector3 N0, N1, N2;
        public Vector2 T0, T1, T2;
        /// <summary>bitmap16.flx record, or -1 for an untextured face drawn in <see cref="Colour"/>.</summary>
        public int Texture;
        /// <summary>Frame of the texture (the material's first animation frame).</summary>
        public int Frame;
        /// <summary>The material's last animation frame, frames a second, and how they run: 1 once, 2 round and round.</summary>
        public int LastFrame, FrameRate, FrameMode;
        /// <summary>Flags of the material (+4): 8 see-through by its texture, 0x800 added to what is behind it (fire, sparks).</summary>
        public int Material;
        /// <summary>How see-through the material is: 255 less its opacity (+0xD), so that 0 is solid.</summary>
        public byte SeeThrough;
        /// <summary>Face colour, RGBA. The game uses it only when bit 0 of <see cref="Flags"/> is set: see <see cref="DrawnColour"/>.</summary>
        public uint Colour;
        /// <summary>
        /// The colour the game multiplies the face by: white without bit 0 of the flags. Many textured faces keep the blue
        /// E56633 their modelling program left there, which the game never shows.
        /// </summary>
        public readonly uint DrawnColour => (Flags & 1) != 0 ? Colour : 0xFFFFFFFF;
        /// <summary>Face flags (+0x54).</summary>
        public uint Flags;
        /// <summary>The limb it belongs to; 0 when it was not read from a model.</summary>
        public int Limb;
        /// <summary>
        /// Flag bit 3: a face the game does not draw (blocking walls and the like). Of the 580 untextured faces in
        /// sappear.flx coloured pure magenta, 579 have it, and no other face does.
        /// </summary>
        public bool Invisible => (Flags & 8) != 0;
    }

    /// <summary>
    /// A record of static/sappear.flx: a model made of submeshes ("limbs") in a parent chain, each with LODs.
    /// <para>Header: +0x00 u32 submesh count, +0x04 u32 LOD count, +0x30 / +0x3C bounding box (vec3 f32), +0x48
    /// four LOD thresholds (squared distances, see <see cref="LodThresholds"/>). +0x90: submesh count x (LOD count + 1) u32 offsets from
    /// the record start: per submesh its header, then one block per LOD.</para>
    /// <para>Submesh header (0x30): +0 u32 limb id, +4 u32 parent limb (itself, or 0, for the root), +8 vec3 scale,
    /// +0x14 vec3 position, +0x20 quaternion as (w, x, y, z) floats. A vertex goes to model space by scale, rotate,
    /// translate at its limb, then at each parent in turn.</para>
    /// <para>LOD block at L: +0 u32 size (0 = empty, the block is only these 4 bytes), +0x3C six u32 counts (faces,
    /// mount faces, vertices, mount vertices, max face, materials), +0x54 offsets (faces, mount faces, vertices, mount
    /// vertices, materials, 4 sorted face lists), all relative to L + 4.</para>
    /// <para>Face (0x7C): three corners of 0x1C bytes (+0 u32 vertex index, +4 i32 distance in bytes from the corner to its vertex, which the collision test goes by, +8 vec3 normal, +0x14
    /// vec2 UV with v = 0 at the texture's top row; UVs wrap), +0x54 u32 flags (0x8: not drawn, 0x400: drawn from both sides), +0x5C vec3 face normal, +0x68 f32 distance (n·p + d = 0), +0x70 RGBA
    /// colour. Vertex: vec3 f32. Material (0x18): +0 u16 texture (bitmap16.flx record, 0xFFFF = use the face colour),
    /// +8 u16 first face, +0xA u16 face count, +0xE u8 first animation frame, +0xF u8 last.</para>
    /// <para>Face flags: 1 own colour, 8 not drawn, 0x10 walk-through, 0x400 two-sided, 0x800 the other corner order for the plane, 0x1000 to
    /// 0x8000 the size class.</para>
    /// <para>Model space: x east, y north, z up, in object units (128 per terrain point); fronts face -y (south).
    /// 16 records begin with u32 169 and are something else; <see cref="IsModel"/> is false for them.</para>
    /// </summary>
    public static class SappearModel
    {
        public static bool IsModel(byte[] r)
        {
            if (r == null || r.Length < 0x90) return false;
            uint nm = BinaryPrimitives.ReadUInt32LittleEndian(r), nl = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(4));
            return nm > 0 && nm < 256 && nl > 0 && nl < 16 && 0x90 + 4L * nm * (nl + 1) <= r.Length;
        }

        /// <summary>How a model turns to the camera by itself: not, about its upright axis only, or fully (its -y side is the front).</summary>
        public enum Facing { None, Upright, Full }

        /// <summary>The upright cylinder a model takes up in the game: height (+0x14) and radius (+0x18).</summary>
        public static (float Height, float Radius) BodyOf(byte[] r) => IsModel(r) ? (F(r, 0x14), F(r, 0x18)) : (0, 0);

        /// <summary>
        /// The places a model marks for something else, such as its flames (0x32): the right-angled corners of the mount
        /// faces with that number (+0x7A), in model space.
        /// </summary>
        public static List<Vector3> Marks(byte[] r, int number) => DamagedFile.Guard("model", () => MarksIn(r, number));

        static List<Vector3> MarksIn(byte[] r, int number)
        {
            var found = new List<Vector3>();
            if (!IsModel(r)) return found;
            var (limbs, toModel) = LimbsOf(r, null, 0);
            int nl = U32(r, 4);
            for (int m = 0; m < limbs.Length; m++)
            {
                int L = U32(r, 0x90 + 4 * (m * (nl + 1) + 1));
                if (L <= 0 || L + 0x7C > r.Length || U32(r, L) == 0) continue;
                int faces = U32(r, L + 0x40), verts = U32(r, L + 0x48), fo = L + 4 + U32(r, L + 0x58), vo = L + 4 + U32(r, L + 0x60);
                if (faces <= 0 || verts <= 0 || fo < 0 || vo < 0 || fo + 0x7CL * faces > r.Length || vo + 12L * verts > r.Length) continue;
                for (int i = 0; i < faces; i++)
                {
                    int f = fo + 0x7C * i, a = U32(r, f), b = U32(r, f + 0x1C), c = U32(r, f + 0x38);
                    if (r[f + 0x7A] != number || (uint)a >= (uint)verts || (uint)b >= (uint)verts || (uint)c >= (uint)verts) continue;
                    Vector3 p = V3(r, vo + 12 * a), q = V3(r, vo + 12 * b), s = V3(r, vo + 12 * c);
                    found.Add(toModel(limbs[m], Vector3.Dot(q - p, s - p) < 0.001f ? p : Vector3.Dot(p - q, s - q) < 0.001f ? q : s, false));
                }
            }
            return found;
        }

        /// <summary>From the flags of the first mesh (LOD block +4: 0x20 fully, 0x80 upright).</summary>
        public static Facing FacingOf(byte[] r)
        {
            if (!IsModel(r)) return Facing.None;
            int block = U32(r, 0x94);
            if (block <= 0 || block + 8 > r.Length || U32(r, block) == 0) return Facing.None;
            int flags = U32(r, block + 4);
            return (flags & 0x80) != 0 ? Facing.Upright : (flags & 0x20) != 0 ? Facing.Full : Facing.None;
        }

        /// <summary>Number of submeshes (header +0x00).</summary>
        public static int Parts(byte[] r) => r != null && IsModel(r) ? U32(r, 0) : 0;

        /// <summary>Number of LODs (header +0x04).</summary>
        public static int LodCount(byte[] r) => IsModel(r) ? (int)BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(4)) : 0;

        /// <summary>
        /// The four LOD thresholds (+0x48), squared distances in object units (250000 = 500 units, 3.9 points);
        /// A level is used up to its threshold and the last level without one. The game compares them as signed numbers
        /// (0x5A83D0), so 2^31 and more on another level means that the level is never used. Since 1.18 the distance is first
        /// scaled by the width of the view.
        /// </summary>
        public static uint[] LodThresholds(byte[] r)
        {
            var t = new uint[4];
            if (!IsModel(r)) return t;
            for (int i = 0; i < 4; i++) t[i] = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(0x48 + 4 * i));
            return t;
        }

        sealed class Limb
        {
            public int Id, Parent;
            public Vector3 Scale, Position;
            public Quaternion Rotation;
        }

        static float F(byte[] r, int o) => BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(o));
        static int U32(byte[] r, int o) => (int)BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(o));
        static int U16(byte[] r, int o) => BinaryPrimitives.ReadUInt16LittleEndian(r.AsSpan(o));
        static Vector3 V3(byte[] r, int o) => new Vector3(F(r, o), F(r, o + 4), F(r, o + 8));

        /// <summary>The ids of the model's limbs, in file order.</summary>
        public static int[] LimbIds(byte[] r) => DamagedFile.Guard("model", () => LimbIdsIn(r));

        static int[] LimbIdsIn(byte[] r)
        {
            if (!IsModel(r)) return Array.Empty<int>();
            if (U32(r, 0) is < 0 or > 10000) throw new InvalidDataException("The model is damaged: it has too many limbs.");
            var ids = new int[U32(r, 0)];
            for (int m = 0; m < ids.Length; m++) ids[m] = U32(r, U32(r, 0x90 + 4 * (m * (U32(r, 4) + 1))));
            return ids;
        }

        /// <summary>The limbs with their places on the limb each hangs on; empty when it is no model.</summary>
        public static Dictionary<int, Vector3> LimbPlaces(byte[] r) => DamagedFile.Guard("model", () => LimbPlacesIn(r));

        static Dictionary<int, Vector3> LimbPlacesIn(byte[] r)
        {
            var places = new Dictionary<int, Vector3>();
            if (IsModel(r)) foreach (var l in LimbsOf(r, null, 0).Item1) places[l.Id] = l.Position;
            return places;
        }

        /// <summary>A limb in model space: the one it hangs on (its own id for a root), where it starts and how it is turned.</summary>
        public readonly record struct LimbPose(int Id, int Parent, Vector3 Place, Quaternion Turn);

        /// <summary>All limbs in model space, in file order, as the model stands or at a moment of an animation.</summary>
        public static List<LimbPose> Skeleton(byte[] r, ModelAnimation animation = null, double ms = 0) => DamagedFile.Guard("model", () => SkeletonIn(r, animation, ms));

        static List<LimbPose> SkeletonIn(byte[] r, ModelAnimation animation, double ms)
        {
            var all = new List<LimbPose>();
            if (!IsModel(r)) return all;
            var (limbs, toModel) = LimbsOf(r, animation, ms);
            foreach (var l in limbs)
            {
                var turn = l.Rotation;
                var on = l;
                for (int guard = 0; guard < 32 && on.Parent != on.Id && Array.Find(limbs, p => p.Id == on.Parent) is { } parent; guard++) { turn = parent.Rotation * turn; on = parent; }
                bool root = l.Parent == l.Id || !Array.Exists(limbs, p => p.Id == l.Parent);
                all.Add(new LimbPose(l.Id, root ? l.Id : l.Parent, toModel(l, Vector3.Zero, false), Quaternion.Normalize(turn)));
            }
            return all;
        }

        /// <summary>Where a limb starts, in model space, at a moment of an animation (null: as the model stands); null without that limb.</summary>
        public static Vector3? LimbPlace(byte[] r, int limb, ModelAnimation animation = null, double ms = 0)
        {
            if (!IsModel(r)) return null;
            var (limbs, toModel) = LimbsOf(r, animation, ms);
            return Array.Find(limbs, l => l.Id == limb) is { } found ? toModel(found, Vector3.Zero, false) : null;
        }

        /// <summary>The model's triangles at one LOD (0 = most detailed), in model space.</summary>
        /// <param name="animation">Turns the limbs as at <paramref name="ms"/> in this animation (null: as the model stands).
        /// The root stays where the model has it: its way moves the object, not the model (see <see cref="ModelAnimation"/>).</param>
        public static List<ModelTriangle> Triangles(byte[] r, int lod = 0, ModelAnimation animation = null, double ms = 0) => DamagedFile.Guard("model", () => TrianglesIn(r, lod, animation, ms));

        static List<ModelTriangle> TrianglesIn(byte[] r, int lod, ModelAnimation animation, double ms)
        {
            if (!IsModel(r)) throw new InvalidDataException("Not a sappear model record");
            int nm = U32(r, 0), nl = U32(r, 4);
            lod = Math.Clamp(lod, 0, nl - 1);
            var (limbs, ToModel) = LimbsOf(r, animation, ms);

            var tris = new List<ModelTriangle>();
            for (int m = 0; m < nm; m++)
            {
                int L = U32(r, 0x90 + 4 * (m * (nl + 1) + 1 + lod));
                if (L <= 0 || L + 0x7C > r.Length || U32(r, L) == 0) continue;
                int B = L + 4;
                int faces = U32(r, L + 0x3C), verts = U32(r, L + 0x44), mats = U32(r, L + 0x50);
                int fo = U32(r, L + 0x54), vo = U32(r, L + 0x5C), mo = U32(r, L + 0x64);
                if (faces == 0) continue;     // two shipped blocks have zero counts and leftover offsets
                if (B + vo + 12L * verts > r.Length || B + fo + 0x7CL * faces > r.Length || (mats > 0 && B + mo + 0x18L * mats > r.Length))
                    throw new InvalidDataException($"Submesh {m} geometry lies outside the record");
                var v = new Vector3[verts];
                for (int i = 0; i < verts; i++) v[i] = ToModel(limbs[m], V3(r, B + vo + 12 * i), false);
                var tex = new int[faces];
                var frame = new int[faces];
                var material = new int[faces];
                Array.Fill(material, -1);
                Array.Fill(tex, -1);
                for (int i = 0; i < mats; i++)
                {
                    int mm = B + mo + 0x18 * i;
                    int t = U16(r, mm), first = U16(r, mm + 8), count = U16(r, mm + 0xA);
                    for (int f = first; f < first + count && f < faces; f++) { tex[f] = t == 0xFFFF ? -1 : t; frame[f] = r[mm + 0xE]; material[f] = mm; }
                }
                for (int i = 0; i < faces; i++)
                {
                    int f = B + fo + 0x7C * i;
                    var t = new ModelTriangle
                    {
                        Limb = limbs[m].Id, Texture = tex[i], Frame = frame[i], Colour = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(f + 0x70)),
                        Flags = BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(f + 0x54)),
                    };
                    if (material[i] >= 0)
                    {
                        int mm = material[i];
                        t.Material = U16(r, mm + 4); t.LastFrame = r[mm + 0xF]; t.FrameRate = r[mm + 0x11]; t.FrameMode = r[mm + 0x12]; t.SeeThrough = (byte)(255 - r[mm + 0xD]);
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        int c = f + 0x1C * k;
                        int idx = U32(r, c);
                        if ((uint)idx >= (uint)verts) throw new InvalidDataException($"Face {i} uses vertex {idx} of {verts}");
                        var p = v[idx];
                        var n = Vector3.Normalize(ToModel(limbs[m], V3(r, c + 8), true));
                        if (float.IsNaN(n.X)) n = Vector3.UnitZ;
                        var uv = new Vector2(F(r, c + 0x14), F(r, c + 0x18));
                        if (k == 0) { t.P0 = p; t.N0 = n; t.T0 = uv; }
                        else if (k == 1) { t.P1 = p; t.N1 = n; t.T1 = uv; }
                        else { t.P2 = p; t.N2 = n; t.T2 = uv; }
                    }
                    tris.Add(t);
                }
            }
            return tris;
        }

        /// <summary>The parts of a model, turned as at a moment of an animation, and what takes a point of one to model space.</summary>
        static (Limb[], Func<Limb, Vector3, bool, Vector3>) LimbsOf(byte[] r, ModelAnimation animation, double ms)
        {
            int nm = U32(r, 0), nl = U32(r, 4);
            var limbs = new Limb[nm];
            var byId = new Dictionary<int, Limb>();
            for (int m = 0; m < nm; m++)
            {
                int o = U32(r, 0x90 + 4 * (m * (nl + 1)));
                if (o < 0 || o + 0x30 > r.Length) throw new InvalidDataException($"Submesh {m} header lies outside the record");
                var l = new Limb
                {
                    Id = U32(r, o), Parent = U32(r, o + 4), Scale = V3(r, o + 8), Position = V3(r, o + 0x14),
                    Rotation = new Quaternion(F(r, o + 0x24), F(r, o + 0x28), F(r, o + 0x2C), F(r, o + 0x20)),
                };
                if (animation?.At(l.Id, ms) is { } pose)
                {
                    l.Rotation = pose.Rotation;
                    if (l.Id == ModelAnimation.Pelvis) l.Position = pose.Position;
                }
                limbs[m] = l;
                byId[l.Id] = l;
            }

            Vector3 ToModel(Limb l, Vector3 v, bool isNormal)
            {
                for (int guard = 0; guard < 32; guard++)
                {
                    if (!isNormal) v *= l.Scale;
                    v = Vector3.Transform(v, l.Rotation);
                    if (!isNormal) v += l.Position;
                    if (l.Parent == l.Id || !byId.TryGetValue(l.Parent, out var p)) break;
                    l = p;
                }
                return v;
            }
            return (limbs, ToModel);
        }
    }
}
