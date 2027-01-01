using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>A flat side of an object as it stands, in object units: a face of its model, or a side of the box round it where the model has no flat one.</summary>
    /// <param name="Normal">The way it looks, away from the object.</param>
    /// <param name="Shape">Triangles, three corners each.</param>
    public sealed record FitFace(SceneObject Object, Vector3 At, Vector3 Normal, bool OfBox, IReadOnlyList<Vector3> Shape);

    /// <summary>How an object is to lie to another's face.</summary>
    public enum FitWay
    {
        /// <summary>The two faces touch, looking at each other.</summary>
        Meet,
        /// <summary>Both faces lie in one plane, looking the same way.</summary>
        InLine,
    }

    /// <summary>Where objects go: turned about <see cref="About"/>, then shifted.</summary>
    public readonly record struct FitMove(Vector3 Shift, Quaternion? Turn, Vector3 About)
    {
        public Vector3 Of(Vector3 p) => (Turn is { } q ? About + Vector3.Transform(p - About, q) : p) + Shift;
    }

    /// <summary>
    /// Fits one object to another by their faces. Only the distance square to the face changes, and the turn about the upright when that is wanted:
    /// what was right along the face stays so.
    /// </summary>
    public sealed class FaceFitting
    {
        const float SameWay = 0.9986f /* 3 degrees */, Leaning = 0.96f /* 16 degrees */, SamePlane = 2.5f, FlatShare = 0.3f, Long = 1.5f;
        readonly Func<SceneObject, int> modelOf;
        readonly Func<int, byte[]> readModel;
        readonly Dictionary<int, List<(Vector3 A, Vector3 B, Vector3 C)>> models = new();

        public FaceFitting(Func<SceneObject, int> modelOf, Func<int, byte[]> readModel) { this.modelOf = modelOf; this.readModel = readModel; }

        /// <summary>An object's triangles and box sides where it stands.</summary>
        sealed class Body
        {
            public List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal, float Area)> Triangles = new();
            /// <summary>Its own axes: along, across and up, each the middle of the box to a side.</summary>
            public Vector3 Middle;
            public Vector3[] Half = new Vector3[3];
        }

        Body BodyOf(SceneObject o)
        {
            int model = modelOf(o);
            if (!models.TryGetValue(model, out var tris))
            {
                tris = null;
                if (model > 0 && readModel(model) is { } rec && SappearModel.IsModel(rec))
                    tris = SappearModel.Triangles(rec, 0).Where(t => !t.Invisible).Select(t => (t.P0, t.P1, t.P2)).ToList();
                models[model] = tris = tris?.Count > 0 ? tris : null;
            }
            if (tris == null) return null;
            var s = o.Source;
            var (sx, sy, sz) = s.Map.ScaleOf(s);
            var size = new Vector3(sx, sy, sz) / 100f;
            var q = s.Rotation.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(s.Rotation);
            var at = new Vector3(s.MapX, s.MapY, s.Z);
            Vector3 Put(Vector3 p) => Vector3.Transform(p * size, q) + at;
            var b = new Body();
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            foreach (var (p0, p1, p2) in tris)
            {
                low = Vector3.Min(low, Vector3.Min(p0, Vector3.Min(p1, p2)));
                high = Vector3.Max(high, Vector3.Max(p0, Vector3.Max(p1, p2)));
                Vector3 x = Put(p0), y = Put(p1), z = Put(p2), n = Vector3.Cross(y - x, z - x);
                float twice = n.Length();
                if (twice > 0.01f) b.Triangles.Add((x, y, z, n / twice, twice / 2));
            }
            b.Middle = Put((low + high) / 2);
            var half = (high - low) / 2 * size;
            for (int i = 0; i < 3; i++) b.Half[i] = Vector3.Transform(i == 0 ? new Vector3(half.X, 0, 0) : i == 1 ? new Vector3(0, half.Y, 0) : new Vector3(0, 0, half.Z), q);
            return b;
        }

        static Vector3 Unit(Vector3 v, Vector3 or) => v.LengthSquared() > 1e-6f ? Vector3.Normalize(v) : or;

        /// <summary>The side of the box that looks along one of its axes.</summary>
        static FitFace Side(SceneObject o, Body b, int axis, int sign)
        {
            Vector3 u = b.Half[(axis + 1) % 3], v = b.Half[(axis + 2) % 3], n = Unit(b.Half[axis], Unit(Vector3.Cross(u, v), Vector3.UnitZ)) * sign, at = b.Middle + b.Half[axis] * sign;
            return new FitFace(o, at, n, true, new[] { at - u - v, at + u - v, at + u + v, at - u - v, at + u + v, at - u + v });
        }

        /// <summary>All of the model that lies in a plane, when that is a good part of the side it is on; else null.</summary>
        static FitFace Flat(SceneObject o, Body b, Vector3 on, Vector3 normal)
        {
            float d = Vector3.Dot(on, normal), area = 0;
            var shape = new List<Vector3>();
            var middle = Vector3.Zero;
            foreach (var t in b.Triangles)
            {
                // some models have faces the wrong way round, so both ways count
                if (MathF.Abs(Vector3.Dot(t.Normal, normal)) < SameWay || MathF.Abs(Vector3.Dot(t.A, normal) - d) > SamePlane || MathF.Abs(Vector3.Dot(t.B, normal) - d) > SamePlane || MathF.Abs(Vector3.Dot(t.C, normal) - d) > SamePlane) continue;
                area += t.Area;
                middle += (t.A + t.B + t.C) / 3 * t.Area;
                shape.Add(t.A); shape.Add(t.B); shape.Add(t.C);
            }
            if (area == 0) return null;
            int axis = Enumerable.Range(0, 3).MaxBy(i => MathF.Abs(Vector3.Dot(Unit(b.Half[i], Vector3.Zero), normal)));
            float side = 4 * b.Half[(axis + 1) % 3].Length() * b.Half[(axis + 2) % 3].Length();
            return area < FlatShare * side ? null : new FitFace(o, middle / area, normal, false, shape);
        }

        /// <summary>The side of an object at the end of an axis: its flat face there, else the side of the box.</summary>
        static FitFace End(SceneObject o, Body b, int axis, int sign)
        {
            var side = Side(o, b, axis, sign);
            // the outermost flat face within a quarter of the way in: a cap may stand out over the end
            float deepest = Vector3.Dot(side.At, side.Normal) - b.Half[axis].Length() / 2;
            foreach (var t in b.Triangles.Where(t => MathF.Abs(Vector3.Dot(t.Normal, side.Normal)) >= Leaning && Vector3.Dot(t.A, side.Normal) >= deepest).OrderByDescending(t => Vector3.Dot(t.A, side.Normal)))
                if (Flat(o, b, t.A, Vector3.Dot(t.Normal, side.Normal) < 0 ? -t.Normal : t.Normal) is { } flat) return flat;
            return side;
        }

        /// <summary>The face a click means.</summary>
        /// <param name="point">Where the mouse ray meets the object.</param>
        /// <param name="ray">The way the ray goes.</param>
        /// <param name="exact">The face under the mouse and no other. Without it, <see cref="FitWay.Meet"/> takes the nearest end of a long object, and the nearest edge of a floor.</param>
        public FitFace FaceAt(SceneObject o, Vector3 point, Vector3 ray, FitWay way, bool exact)
        {
            if (BodyOf(o) is not { } b) return null;
            var hit = b.Triangles.Where(t => MathF.Abs(Vector3.Dot(point - t.A, t.Normal)) < 4).OrderBy(t => Away(point, t.A, t.B, t.C)).ThenBy(t => Vector3.Dot(t.Normal, ray)).Select(t => (Vector3?)t.Normal).FirstOrDefault();
            var normal = hit ?? -Unit(ray, Vector3.UnitZ);
            if (Vector3.Dot(normal, ray) > 0) normal = -normal;
            if (way == FitWay.Meet && !exact)
            {
                // the two axes that lie most level; the third is the height
                var level = Enumerable.Range(0, 3).OrderBy(i => MathF.Abs(Unit(b.Half[i], Vector3.Zero).Z)).Take(2).OrderByDescending(i => b.Half[i].Length()).ToArray();
                bool longish = b.Half[level[0]].Length() > Long * b.Half[level[1]].Length(), above = MathF.Abs(normal.Z) > 0.7f;
                if (longish || above)
                {
                    var (axis, sign) = (longish ? level.Take(1) : level).SelectMany(i => new[] { (i, 1), (i, -1) })
                        .MinBy(s => b.Half[s.i].Length() - Vector3.Dot(point - b.Middle, Unit(b.Half[s.i], Vector3.UnitX)) * s.Item2);
                    return End(o, b, axis, sign);
                }
            }
            if (Flat(o, b, point, normal) is { } flat) return flat;
            int near = Enumerable.Range(0, 3).MaxBy(i => MathF.Abs(Vector3.Dot(Unit(b.Half[i], Vector3.Zero), normal)));
            return End(o, b, near, Vector3.Dot(b.Half[near], normal) >= 0 ? 1 : -1);
        }

        /// <summary>The long side of an object that needs the least turn to look a way.</summary>
        public FitFace LongSide(SceneObject o, Vector3 toLook)
        {
            if (BodyOf(o) is not { } b) return null;
            int across = Enumerable.Range(0, 3).OrderBy(i => MathF.Abs(Unit(b.Half[i], Vector3.Zero).Z)).Take(2).OrderBy(i => b.Half[i].Length()).First();
            return End(o, b, across, Vector3.Dot(b.Half[across], toLook) >= 0 ? 1 : -1);
        }

        static float Away(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            static float Line(Vector3 p, Vector3 a, Vector3 b) { var d = b - a; return Vector3.Distance(p, a + d * Math.Clamp(Vector3.Dot(p - a, d) / Math.Max(1e-6f, d.LengthSquared()), 0, 1)); }
            var n = Vector3.Cross(b - a, c - a);
            bool inside = Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0 && Vector3.Dot(Vector3.Cross(c - b, p - b), n) >= 0 && Vector3.Dot(Vector3.Cross(a - c, p - c), n) >= 0;
            return inside ? 0 : MathF.Min(Line(p, a, b), MathF.Min(Line(p, b, c), Line(p, c, a)));
        }

        /// <summary>The movement that brings a face to another one.</summary>
        /// <param name="turn">Turns it about the upright first, so that the faces are parallel; without it faces that are not are refused.</param>
        /// <param name="gap">The distance left between them (Meet), or how far before the other's plane it lies (InLine); below 0 they overlap.</param>
        public static FitMove MoveTo(FitFace moving, FitFace to, FitWay way, bool turn, float gap)
        {
            var wanted = way == FitWay.Meet ? -to.Normal : to.Normal;
            Vector2 from = new(moving.Normal.X, moving.Normal.Y), goal = new(wanted.X, wanted.Y);
            Quaternion? q = null;
            var looks = moving.Normal;
            if (turn && from.Length() > 0.3f && goal.Length() > 0.3f)
            {
                float angle = MathF.Atan2(from.X * goal.Y - from.Y * goal.X, Vector2.Dot(from, goal));
                if (MathF.Abs(angle) > 0.0005f)
                {
                    q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
                    looks = Vector3.Transform(looks, q.Value);
                }
            }
            // the sides of many walls lean a little; they count as upright, or the wall would rise and sink
            Vector3 square = to.Normal;
            if (MathF.Abs(looks.Z) < 0.5f && MathF.Abs(wanted.Z) < 0.5f)
            {
                looks = Vector3.Normalize(looks with { Z = 0 });
                wanted = Vector3.Normalize(wanted with { Z = 0 });
                square = Vector3.Normalize(square with { Z = 0 });
            }
            float same = Vector3.Dot(looks, wanted);
            if (MathF.Abs(same) < SameWay) throw new InvalidOperationException(turn ? "These two faces cannot be made parallel by turning about the upright." : "These two faces are not parallel. Tick \"Turn it to fit\", or click another face.");
            if (way == FitWay.Meet && same < 0) throw new InvalidOperationException("These two faces look the same way, so they cannot meet. Tick \"Turn it to fit\", or click the other end.");
            return new FitMove(square * (Vector3.Dot(to.At - moving.At, to.Normal) / Vector3.Dot(square, to.Normal) + gap), q, moving.At);
        }
    }

    public sealed partial class MapEditor
    {
        /// <summary>Moves several things, each in its own way and as one undo step. Those of one entry keep their places to each other.</summary>
        public void MoveEach(IReadOnlyList<(IReadOnlyList<SceneObject> Objects, FitMove Move)> moves, string description)
        {
            var all = moves.Select(m => (Targets: RigidTargets(m.Objects, m.Move.Shift, m.Move.Turn, m.Move.About), Turned: m.Move.Turn != null)).ToList();
            if (all.All(m => m.Targets.Count == 0)) return;
            CheckChunks(all.SelectMany(m => m.Targets).Select(t => (t.Object.Source, t.X, t.Y)));
            ApplyGroup(description, () => { foreach (var m in all) PutRigid(m.Targets, m.Turned); return 0; });
        }
    }
}
