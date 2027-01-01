using System;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    /// <summary>
    /// The arrows and rings drawn over the selection to move and turn it along one axis: where they are on the screen, which one is
    /// under the mouse, and how far a drag goes. Places are in map points (x east, y north, z up), pixels count from the top left.
    /// </summary>
    public sealed class Gizmo
    {
        /// <summary>How long an arrow, and how wide a ring's radius, is on the screen.</summary>
        public const float Pixels = 90;
        public static readonly Vector3[] Axes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        readonly OrbitCamera camera;
        readonly MapSpace space;
        readonly float width, height;
        readonly Matrix4x4 viewProjection;

        public Gizmo(OrbitCamera camera, MapSpace space, float width, float height)
        {
            this.camera = camera;
            this.space = space;
            this.width = Math.Max(1, width);
            this.height = Math.Max(1, height);
            viewProjection = camera.View * camera.Projection(this.width / this.height);
        }

        public static Vector3 ToMap(Vector3 world, MapSpace s) => new Vector3(world.X, s.Row(world.Z), world.Y);
        public static Vector3 ToWorld(Vector3 map, MapSpace s) => new Vector3(map.X, map.Z, s.WorldZ(map.Y));

        /// <summary>Where a place is on the screen; null behind the camera.</summary>
        public Vector2? Screen(Vector3 map)
        {
            var c = Vector4.Transform(new Vector4(ToWorld(map, space), 1), viewProjection);
            return c.W < 0.02f ? null : new Vector2((c.X / c.W * 0.5f + 0.5f) * width, (0.5f - c.Y / c.W * 0.5f) * height);
        }

        /// <summary>The length in points of <see cref="Pixels"/> at a place.</summary>
        public float Length(Vector3 centre)
        {
            float half = camera.Orthographic ? camera.OrthoHalfHeight
                : Math.Max(0.05f, Vector3.Dot(ToWorld(centre, space) - camera.Eye, camera.Forward)) * MathF.Tan(camera.FieldOfView * MathF.PI / 360);
            return Pixels * 2 * half / height;
        }

        /// <summary>The points of an axis's ring; the last is the first again.</summary>
        public Vector3[] Ring(Vector3 centre, int axis)
        {
            float r = Length(centre);
            Vector3 e1 = Axes[(axis + 1) % 3], e2 = Axes[(axis + 2) % 3];
            return Enumerable.Range(0, 49).Select(i => i * MathF.Tau / 48).Select(a => centre + (e1 * MathF.Cos(a) + e2 * MathF.Sin(a)) * r).ToArray();
        }

        static float ToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
            return Vector2.Distance(p, a + d * t);
        }

        /// <summary>The arrow under the mouse (0 X, 1 Y, 2 Z), or -1. The middle is left to the object itself, which may be as small as a marker. One that points at the viewer cannot be dragged.</summary>
        public int ArrowAt(Vector2 p, Vector3 centre)
        {
            if (Screen(centre) is not { } c || Vector2.Distance(p, c) < 12) return -1;
            int best = -1;
            float near = 8;
            for (int a = 0; a < 3; a++)
            {
                if (Screen(centre + Axes[a] * Length(centre)) is not { } tip || Vector2.Distance(tip, c) < 14) continue;
                float d = ToSegment(p, Vector2.Lerp(c, tip, 0.12f), tip + Vector2.Normalize(tip - c) * 8);
                if (d < near) { near = d; best = a; }
            }
            return best;
        }

        /// <summary>The ring under the mouse (0 X, 1 Y, 2 Z), or -1.</summary>
        public int RingAt(Vector2 p, Vector3 centre)
        {
            int best = -1;
            float near = 7;
            for (int a = 0; a < 3; a++)
            {
                var ring = Ring(centre, a).Select(Screen).ToArray();
                for (int i = 1; i < ring.Length; i++)
                    if (ring[i - 1] is { } u && ring[i] is { } v && ToSegment(p, u, v) is var d && d < near) { near = d; best = a; }
            }
            return best;
        }

        (Vector3 Origin, Vector3 Dir) Ray(Vector2 p)
        {
            camera.Ray(p.X, p.Y, width, height, out var o, out var d);
            var origin = ToMap(o, space);
            return (origin, Vector3.Normalize(ToMap(o + d, space) - origin));
        }

        /// <summary>How far along an axis through a place the mouse points, in points; null when it looks along the axis.</summary>
        public float? Along(Vector2 p, Vector3 centre, int axis)
        {
            var (o, d) = Ray(p);
            var u = Axes[axis];
            float b = Vector3.Dot(d, u), apart = 1 - b * b;
            if (apart < 0.002f) return null;
            var w = o - centre;
            float t = (Vector3.Dot(u, w) - b * Vector3.Dot(d, w)) / apart;
            float s = (b * Vector3.Dot(u, w) - Vector3.Dot(d, w)) / apart;
            return s > 0 ? t : null;        // else that place is behind the camera
        }

        /// <summary>
        /// The turn about an axis, in degrees counter-clockwise when it points at the viewer, that a drag from one place to a near one
        /// makes. A ring seen from its edge turns as a wheel does.
        /// </summary>
        public float Turn(Vector2 from, Vector2 to, Vector3 centre, int axis)
        {
            var u = Axes[axis];
            float? Angle(Vector2 p)
            {
                var (o, d) = Ray(p);
                float across = Vector3.Dot(d, u);
                if (MathF.Abs(across) < 0.2f) return null;
                float t = Vector3.Dot(centre - o, u) / across;
                if (t <= 0) return null;
                var r = o + d * t - centre;
                return MathF.Atan2(Vector3.Dot(r, Axes[(axis + 2) % 3]), Vector3.Dot(r, Axes[(axis + 1) % 3]));
            }
            if (Angle(from) is { } a && Angle(to) is { } b) return MathF.IEEERemainder((b - a) * 180 / MathF.PI, 360);
            var toViewer = -Ray(Screen(centre) ?? to).Dir;
            var along = Vector3.Normalize(Vector3.Cross(u, toViewer)) * Length(centre) * 0.1f;
            if (Screen(centre) is not { } c || Screen(centre + along) is not { } next || Vector2.Distance(c, next) < 1e-3f) return 0;
            return Vector2.Dot(to - from, Vector2.Normalize(next - c)) / Pixels * 180 / MathF.PI;
        }
    }
}
