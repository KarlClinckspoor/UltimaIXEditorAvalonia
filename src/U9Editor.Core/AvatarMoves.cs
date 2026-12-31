using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// What the Avatar stands on and runs into, as the game looks for it (u9.exe 0x56EAB0, 0x56E6A0, 0x569D90): an upright
    /// cylinder finds the highest surface under its feet, and whatever above leaves less room than its height raises the
    /// ground to its own top. The surfaces are the terrain's quads and the faces of the solid objects near a line.
    /// Lengths are object units, 128 to a terrain point.
    /// </summary>
    public sealed class StandingGround
    {
        public const float None = float.NegativeInfinity;
        const int Cell = 128;
        const uint SolidFlag = 2;
        /// <summary>Both set: a thing that is not there until a script shows it. Hidden alone hides it as well, but no script can bring it back.</summary>
        internal const uint AbsentFlags = 0x40100, Hidden = 0x40000;
        const int MeshCollision = 0x100, Immovable = 255, FaceNotTouched = 0x10, NpcTypes = 512;

        /// <summary>The links of the objects that come with the Avatar: a detector zone around a building shows its furniture when they walk in, and hides it when they leave.</summary>
        public static HashSet<int> Furnished(IEnumerable<MapObject> objects) =>
            objects.Where(o => !o.Removed && o.Type == Spawns.DetectorType && o.Link > 0).Select(o => o.Link).ToHashSet();

        /// <summary>Whether an object holds the Avatar up and stands in the way. Characters do too, but they move about, so they do not count.</summary>
        public static bool Solid(MapObject o, HashSet<int> furnished) =>
            !o.Removed && o.Type >= NpcTypes && o.Type != TypeTable.PlaceholderType && (o.Flags & SolidFlag) != 0
            && ((o.Flags & Hidden) == 0 || (o.Flags & AbsentFlags) == AbsentFlags && furnished.Contains(o.Link));

        /// <summary>Things that can be moved and have no mesh of their own count as the box around them (0x5650D0) when they are one part.</summary>
        static bool Movable(MapObject o, TypeTable types) =>
            o.Map.Kind == ObjectFileKind.Nonfixed && types[o.Type].Weight != Immovable && (types[o.Type].Flags & MeshCollision) == 0;

        /// <summary>
        /// The objects (their numbers in the scene) whose own faces hold the Avatar up, so that the steep ones make them slide.
        /// Not those that count as a box, whose top is flat.
        /// </summary>
        public static HashSet<int> WithSlopes(SceneObjects objects, TypeTable types, Func<int, byte[]> readModel)
        {
            var furnished = Furnished(objects.All.Select(o => o.Source));
            var parts = new Dictionary<int, int>();
            var ids = new HashSet<int>();
            foreach (var o in objects.All)
            {
                if (o.Model < 0 || !Solid(o.Source, furnished)) continue;
                if (Movable(o.Source, types))
                {
                    if (!parts.TryGetValue(o.Model, out int n)) parts[o.Model] = n = SappearModel.Parts(readModel(o.Model));
                    if (n == 1) continue;
                }
                ids.Add(o.Id);
            }
            return ids;
        }

        readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, float Slope);
        readonly record struct Shape(Vector3[] Corners, float Radius);

        readonly TerrainRaster terrain;
        readonly Dictionary<(int, int), List<Face>> cells = new();
        readonly float radius, height;

        /// <summary>The solid objects within <paramref name="margin"/> of the line from a to b are taken in.</summary>
        public StandingGround(TerrainRaster terrain, IEnumerable<MapObject> objects, TypeTable types, Func<int, byte[]> readModel,
                              Vector2 a, Vector2 b, float radius, float height, float margin = 64)
        {
            this.terrain = terrain;
            this.radius = radius;
            this.height = height;
            if (types == null || readModel == null) return;
            var shapes = new Dictionary<(int, bool), Shape?>();
            var furnished = Furnished(objects);
            foreach (var o in objects)
            {
                if (!Solid(o, furnished)) continue;
                var at = new Vector2(o.MapX, o.MapY);
                float far = Away(at, a, b);
                if (far > 8192) continue;                       // larger than any model
                int model = o.Model >= 0 ? o.Model : types[o.Type].DefaultModel;
                if (model <= 0) continue;
                bool box = Movable(o, types);
                if (!shapes.TryGetValue((model, box), out var shape)) shapes[(model, box)] = shape = Read(readModel(model), box);
                if (shape is not { } s) continue;
                var (sx, sy, sz) = o.Map.ScaleOf(o);
                if (far > s.Radius * Math.Max(sx, Math.Max(sy, sz)) / 100f + radius + margin) continue;
                var q = o.Rotation.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(o.Rotation);
                var size = new Vector3(sx, sy, sz) / 100f;
                var place = new Vector3(o.MapX, o.MapY, o.Z);
                Vector3 Put(Vector3 v) => Vector3.Transform(v * size, q) + place;
                for (int i = 0; i < s.Corners.Length; i += 3) Add(Put(s.Corners[i]), Put(s.Corners[i + 1]), Put(s.Corners[i + 2]), a, b, radius + margin);
            }
        }

        static float Away(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
            return Vector2.Distance(p, a + d * t);
        }

        static Shape? Read(byte[] r, bool box)
        {
            if (r == null || !SappearModel.IsModel(r)) return null;
            List<ModelTriangle> tris;
            try { tris = SappearModel.Triangles(r, 0); }
            catch (InvalidDataException) { return null; }
            if (tris.Count == 0) return null;
            var corners = new List<Vector3>();
            if (box && SappearModel.Parts(r) == 1)
            {
                var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                foreach (var t in tris)
                {
                    lo = Vector3.Min(lo, Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2)));
                    hi = Vector3.Max(hi, Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2)));
                }
                Vector3 C(int i) => new((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z);
                foreach (var f in new[] { (0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5) })
                    corners.AddRange(new[] { C(f.Item1), C(f.Item2), C(f.Item3), C(f.Item1), C(f.Item3), C(f.Item4) });
            }
            else
                foreach (var t in tris)
                    if ((t.Flags & FaceNotTouched) == 0) corners.AddRange(new[] { t.P0, t.P1, t.P2 });
            return corners.Count == 0 ? null : new Shape(corners.ToArray(), corners.Max(c => c.Length()));
        }

        void Add(Vector3 p, Vector3 q, Vector3 r, Vector2 a, Vector2 b, float near)
        {
            var n = Vector3.Cross(q - p, r - p);
            if (n.LengthSquared() < 1e-6f) return;
            var face = new Face(p, q, r, MathF.Acos(Math.Clamp(MathF.Abs(Vector3.Normalize(n).Z), 0, 1)));
            int x0 = Index(Min(p.X, q.X, r.X) - radius), x1 = Index(Max(p.X, q.X, r.X) + radius), y0 = Index(Min(p.Y, q.Y, r.Y) - radius), y1 = Index(Max(p.Y, q.Y, r.Y) + radius);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (Away(new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell), a, b) > near + Cell) continue;
                    if (!cells.TryGetValue((x, y), out var list)) cells[(x, y)] = list = new();
                    list.Add(face);
                }
        }

        static int Index(float v) => (int)MathF.Floor(v / Cell);
        static float Min(float a, float b, float c) => Math.Min(a, Math.Min(b, c));
        static float Max(float a, float b, float c) => Math.Max(a, Math.Max(b, c));

        /// <summary>The ground under a body whose feet are at a point, and its slope in radians; <see cref="None"/> without any.</summary>
        public (float Z, float Slope) Under(Vector3 feet)
        {
            var spans = new List<(float Low, float High, float Slope)>();
            var at = new Vector2(feet.X, feet.Y);
            void Look(in Face f) { if (Part(f, at, radius) is { } p) spans.Add((p.Low, p.High, f.Slope)); }
            int cx = Index(feet.X), cy = Index(feet.Y);
            if (cells.TryGetValue((cx, cy), out var list)) foreach (var f in list) Look(f);
            for (int y = Math.Max(0, Index(feet.Y - radius)); y <= Math.Min(terrain.Height - 2, Index(feet.Y + radius)); y++)
                for (int x = Math.Max(0, Index(feet.X - radius)); x <= Math.Min(terrain.Width - 2, Index(feet.X + radius)); x++)
                {
                    var p = terrain[x, y];
                    if (p.Hole) continue;
                    Vector3 V(int i, int j) => new((x + i) * Cell, (y + j) * Cell, terrain.HeightAt(x + i, y + j) * 4);
                    Vector3 sw = V(0, 0), se = V(1, 0), nw = V(0, 1), ne = V(1, 1);
                    if (p.Bit15) { Look(Of(sw, se, nw)); Look(Of(ne, nw, se)); }
                    else { Look(Of(sw, se, ne)); Look(Of(sw, ne, nw)); }
                }
            static Face Of(Vector3 p, Vector3 q, Vector3 r) => new(p, q, r, MathF.Acos(Math.Clamp(MathF.Abs(Vector3.Normalize(Vector3.Cross(q - p, r - p)).Z), 0, 1)));

            float ground = None, from = feet.Z;
            foreach (var s in spans) if (s.High <= feet.Z + 0.01f && s.High > ground) ground = s.High;
            for (bool again = true; again;)
            {
                again = false;
                foreach (var s in spans)
                    if (s.High > from + 0.01f && s.Low < from + height) { ground = from = s.High; again = true; }
            }
            if (ground == None) return (None, 0);
            float slope = float.MaxValue;
            foreach (var s in spans) if (MathF.Abs(s.High - ground) <= 2) slope = Math.Min(slope, s.Slope);
            return (ground, slope == float.MaxValue ? 0 : slope);
        }

        /// <summary>The lowest and highest place of a triangle inside an upright cylinder; null when it is outside.</summary>
        static (float Low, float High)? Part(in Face f, Vector2 at, float r)
        {
            float low = float.MaxValue, high = float.MinValue;
            void Take(float z) { low = Math.Min(low, z); high = Math.Max(high, z); }
            Vector3 a = f.A, b = f.B, c = f.C;
            if (Min(a.X, b.X, c.X) > at.X + r || Max(a.X, b.X, c.X) < at.X - r || Min(a.Y, b.Y, c.Y) > at.Y + r || Max(a.Y, b.Y, c.Y) < at.Y - r) return null;
            Edge(a, b); Edge(b, c); Edge(c, a);
            void Edge(Vector3 p, Vector3 q)
            {
                var o = new Vector2(p.X, p.Y) - at;
                var d = new Vector2(q.X - p.X, q.Y - p.Y);
                float inside = o.LengthSquared() - r * r, dd = d.LengthSquared();
                if (inside < 0) Take(p.Z);
                if (dd < 1e-6f) { if (inside < 0) Take(q.Z); return; }
                float half = Vector2.Dot(o, d), root = half * half - dd * inside;
                if (root <= 0) return;
                root = MathF.Sqrt(root);
                foreach (float t in new[] { (-half - root) / dd, (-half + root) / dd }) if (t >= 0 && t <= 1) Take(p.Z + (q.Z - p.Z) * t);
            }
            // where the plane is highest and lowest on the rim, when that is inside the triangle
            var n = Vector3.Cross(b - a, c - a);
            if (MathF.Abs(n.Z) > 1e-4f)
            {
                var up = new Vector2(-n.X / n.Z, -n.Y / n.Z);
                float steep = up.Length();
                var rim = steep > 1e-6f ? up / steep * r : new Vector2(0, 0);
                foreach (var p in new[] { at + rim, at - rim })
                    if (Inside(p, a, b, c)) Take(a.Z + up.X * (p.X - a.X) + up.Y * (p.Y - a.Y));
            }
            return high == float.MinValue ? null : (low, high);
        }

        static bool Inside(Vector2 p, Vector3 a, Vector3 b, Vector3 c)
        {
            float S(Vector3 u, Vector3 v) => (v.X - u.X) * (p.Y - u.Y) - (v.Y - u.Y) * (p.X - u.X);
            float x = S(a, b), y = S(b, c), z = S(c, a);
            return x >= 0 && y >= 0 && z >= 0 || x <= 0 && y <= 0 && z <= 0;
        }
    }

    public enum JumpEnd
    {
        /// <summary>On ground that can be stood on.</summary>
        Lands,
        /// <summary>On ground steeper than 48 degrees: down it goes.</summary>
        Slides,
        /// <summary>The ground is too far below: a fall follows.</summary>
        Falls,
        Water,
        /// <summary>Something is in the way at the first step: the key does nothing.</summary>
        NoJump,
    }

    /// <summary>One jump as the game plans it.</summary>
    /// <param name="Path">The feet through the air, from the start to where the jump's animation ends.</param>
    /// <param name="Tested">The two straight legs that must be free: start, middle, end.</param>
    /// <param name="Cut">The aim was beyond the reach, so it was brought nearer.</param>
    /// <param name="Blocked">Something stopped the jump before its aim.</param>
    /// <param name="Missing">From where it ends to the aim, along the ground plan.</param>
    public sealed record JumpPlan(JumpEnd End, IReadOnlyList<Vector3> Path, IReadOnlyList<Vector3> Tested, bool Cut, bool Blocked, float Missing, float Rise, double Seconds, int Animation)
    {
        /// <summary>How far the Avatar falls when the jump ends in a fall; 0 when nothing is below.</summary>
        public float Fall { get; init; }
        /// <summary>It comes down where it was meant to, and stays there.</summary>
        public bool Arrives => End == JumpEnd.Lands && Missing <= AvatarMoves.Near && MathF.Abs(Rise) <= AvatarMoves.Near;
    }

    public enum WayTrouble { StepTooHigh, TooSteep, Slide, Fall, DeepWater, NoGround }

    /// <summary>A run in a straight line over the ground.</summary>
    /// <param name="Length">Along the ground, up and down included.</param>
    /// <param name="Flat">As the map shows it.</param>
    /// <param name="Rise">How far the aim is above where the run ends: a run stays on the ground, whatever is over it.</param>
    /// <param name="Troubles">What keeps the Avatar from running it as it is, from the start on.</param>
    public sealed record RunPlan(IReadOnlyList<Vector3> Path, float Length, float Flat, double Seconds, IReadOnlyList<(WayTrouble What, Vector3 At, float Fall)> Troubles, float Rise)
    {
        public bool Arrives => Troubles.Count == 0 && MathF.Abs(Rise) <= AvatarMoves.Near;
    }

    /// <summary>
    /// How far the Avatar jumps and how fast they run, read in u9.exe and measured in the game (docs/exe-research.md 17).
    /// All numbers but the tolerance of the way count for a character of full size; the Avatar's is 80 %.
    /// </summary>
    public sealed class AvatarMoves
    {
        public const float JumpReach = 450, JumpRise = 200, LegsReach = 675, LegsRise = 250;
        /// <summary>A stride of the running animation, 201 units in 11/15 s.</summary>
        public const float RunSpeed = 201f / 0.7333333f;
        /// <summary>Speeding up from standing takes 0.15 s, which costs half of that.</summary>
        public const double StartSeconds = 0.075;
        public const float Near = 32;
        const float Radius = 20, Body = 128, StepUp = 50, Drop = 150, Wading = 101, MiddleUp = 35, Tolerance = 25;
        /// <summary>The limit is 40 degrees (0.698), but the game takes the arctangent of an angle and compares that, so it is 48.</summary>
        public static readonly float Steep = MathF.Tan(0.698131739f);
        static readonly int[] jumps = { 479, 480, 481 };

        /// <summary>Of full size: 0.8 for the Avatar as the game comes.</summary>
        public float Scale { get; }
        public float Speed => RunSpeed * Scale;
        public (float Reach, float Rise) Limits(bool legs) => legs ? (LegsReach * Scale, LegsRise * Scale) : (JumpReach * Scale, JumpRise * Scale);

        readonly TerrainRaster terrain;
        readonly IReadOnlyList<ObjectMap> maps;
        readonly TypeTable types;
        readonly Func<int, byte[]> readModel;
        readonly Func<int, int, int> waterAt;
        readonly ModelAnimation[] clips;

        /// <param name="readModel">A record of sappear.flx.</param>
        /// <param name="animation">A record of anim.flx.</param>
        /// <param name="waterAt">The water's height at a place; null without water.</param>
        public AvatarMoves(TerrainRaster terrain, IEnumerable<ObjectMap> maps, TypeTable types, Func<int, byte[]> readModel, Func<int, ModelAnimation> animation, Func<int, int, int> waterAt, float scale)
        {
            this.terrain = terrain;
            this.maps = maps.Where(m => m != null).ToList();
            this.types = types;
            this.readModel = readModel;
            this.waterAt = waterAt;
            Scale = scale;
            clips = jumps.Select(n => animation(n) ?? throw new InvalidDataException($"static/anim.flx has no jump animation {n}.")).ToArray();
        }

        /// <summary>For the map of an editor, with what is changed and not saved.</summary>
        public static AvatarMoves Of(MapEditor editor, SceneFiles files, TypeTable types, Func<int, byte[]> readModel)
        {
            float scale = files.Npcs is { } npcs ? npcs.ScaleOf(0).X / 100f : 0.8f;
            var water = editor.Terrain == null ? null : types == null ? (x, y) => editor.Terrain.WaterLevel : LocalWater.WavyHeightOf(editor.Terrain, editor.Nonfixed, types);
            return new AvatarMoves(editor.Raster, new[] { editor.Fixed, editor.Nonfixed }, types, readModel, files.Animation, water, scale);
        }

        StandingGround Ground(Vector3 a, Vector3 b) =>
            new(terrain, maps.SelectMany(m => m.Objects).ToList(), types, readModel, new Vector2(a.X, a.Y), new Vector2(b.X, b.Y), Radius * Scale, Body * Scale);

        float Water(Vector3 p) => waterAt == null || p.X < 0 || p.Y < 0 ? float.NegativeInfinity : waterAt((int)p.X, (int)p.Y);

        /// <summary>Where the feet are on the surface at a point someone clicked.</summary>
        Vector3 Stand(StandingGround g, Vector3 p)
        {
            var (z, _) = g.Under(p with { Z = p.Z + StepUp * Scale / 2 });
            return z == StandingGround.None ? p : p with { Z = z };
        }

        /// <summary>
        /// The nearest place to a point on the ground where the Avatar's body has room, as they cannot stand right at the foot of
        /// a wall; null when there is none within half a terrain point.
        /// </summary>
        public Vector3? Room(Vector3 p)
        {
            var g = Ground(p, p);
            for (int r = 0; r <= 64; r += 4)
                for (int i = 0; i < (r == 0 ? 1 : 16); i++)
                {
                    var (s, c) = MathF.SinCos(i * MathF.Tau / 16);
                    var at = new Vector3(p.X + c * r, p.Y + s * r, p.Z);
                    if (at.X < 0 || at.Y < 0) continue;
                    var q = Stand(g, at);
                    if (g.Under(at with { Z = at.Z + StepUp * Scale / 2 }) is var u && u.Z != StandingGround.None && MathF.Abs(u.Z - p.Z) <= StepUp * Scale + r && u.Slope <= Steep) return q;
                }
            return null;
        }

        /// <summary>The jump from one place on the ground at another, with or without the Legs of Sentri.</summary>
        public JumpPlan Jump(Vector3 from, Vector3 to, bool legs)
        {
            var flat = new Vector2(to.X - from.X, to.Y - from.Y);
            var (reach, rise) = Limits(legs);
            var end2 = new Vector2(from.X, from.Y) + (flat.Length() > reach ? flat / flat.Length() * reach : flat);
            var ground = Ground(from, new Vector3(end2, from.Z));
            var start = Stand(ground, from);
            float up = Math.Clamp(to.Z - start.Z, -Drop, rise);
            bool cut = flat.Length() > reach + 0.5f || to.Z - start.Z > rise + 0.5f;
            var aim = new Vector3(end2, start.Z + up);
            aim.Z = Math.Max(aim.Z, Water(aim) - Wading * Scale);

            var middle = start + (aim - start) / 2 + new Vector3(0, 0, MiddleUp * Scale);
            var tested = new[] { start, middle, aim };
            bool blocked = false;
            var last = middle;
            if (!Leg(ground, start, middle, out var free))
            {
                if (free == start) return new JumpPlan(JumpEnd.NoJump, new[] { start }, tested, cut, true, flat.Length(), to.Z - start.Z, 0, 0);
                (blocked, last) = (true, free);
            }
            else { blocked = !Leg(ground, middle, aim, out free); last = free; }

            // what is under the end of the way
            var (z, slope) = ground.Under(last);
            if (z == StandingGround.None) z = last.Z;
            float swim = Water(last) - Wading * Scale;
            JumpEnd how;
            float fall = 0;
            if (last.Z - z > Drop * Scale)
            {
                if (swim > z && last.Z - swim <= Drop * Scale) { how = JumpEnd.Water; last.Z = swim; }
                else { how = JumpEnd.Falls; if (swim <= z) fall = last.Z - z; last.Z -= Drop * Scale / 2; }
            }
            else if (swim > z) { how = JumpEnd.Water; last.Z = swim; }
            else { how = slope > Steep ? JumpEnd.Slides : JumpEnd.Lands; last.Z = z; }

            var (path, seconds, number) = Arc(start, last, how == JumpEnd.Lands);
            return new JumpPlan(how, path, tested, cut, blocked, Vector2.Distance(new Vector2(last.X, last.Y), new Vector2(to.X, to.Y)), to.Z - last.Z, seconds, number) { Fall = fall };
        }

        /// <summary>One straight part of the way, tried every body's radius; false when it is not free, with the last free place.</summary>
        bool Leg(StandingGround g, Vector3 a, Vector3 b, out Vector3 free)
        {
            free = a;
            float length = Vector3.Distance(a, b), step = Radius * Scale;
            if (length < 1e-3f) return true;
            var dir = (b - a) / length;
            for (float t = 0; t < length;)
            {
                t = Math.Min(t + step, length);
                var p = a + dir * t;
                var (z, _) = g.Under(p);
                if (z != StandingGround.None && z - p.Z > Tolerance) return false;
                free = p;
            }
            free = b;
            return true;
        }

        /// <summary>
        /// The way of the feet: the root of the jump animation whose own length is nearest, drawn out to this one's and
        /// tilted to its height. A jump that ends in a fall, a slide or water stops at the animation's first contact.
        /// </summary>
        (List<Vector3> Path, double Seconds, int Animation) Arc(Vector3 start, Vector3 end, bool whole)
        {
            var way = new Vector2(end.X - start.X, end.Y - start.Y);
            float distance = way.Length(), nearest = float.MaxValue;
            ModelAnimation clip = null;
            int until = 0;
            foreach (var c in clips)
            {
                int stop = whole ? c.Milliseconds : c.Events.Where(e => e.Kind == 2).Select(e => e.Ms).DefaultIfEmpty(c.Milliseconds).First();
                float off = MathF.Abs(distance / Scale - Along(c, stop));
                if (off < nearest) (nearest, clip, until) = (off, c, stop);
            }
            float total = Along(clip, until), last = Up(clip, until) * Scale;
            var dir = distance > 1e-3f ? way / distance : Vector2.Zero;
            var path = new List<Vector3>();
            for (int i = 0; i <= 40; i++)
            {
                double ms = until * i / 40.0;
                float part = total > 0 ? Along(clip, ms) / total : 0;
                var at = dir * distance * part;
                path.Add(new Vector3(start.X + at.X, start.Y + at.Y, start.Z + Up(clip, ms) * Scale + (end.Z - start.Z - last) * part));
            }
            return (path, until / 1000.0, clip.Number);

            static Vector3 Root(ModelAnimation c, double ms) => (c.At(1, ms)?.Position ?? default) - (c.At(1, 0)?.Position ?? default);
            static float Along(ModelAnimation c, double ms) { var r = Root(c, ms); return new Vector2(r.X, r.Y).Length(); }
            static float Up(ModelAnimation c, double ms) => Root(c, ms).Z;
        }

        /// <summary>The run from one place to another in a straight line, over the ground and what stands on it.</summary>
        public RunPlan Run(Vector3 from, Vector3 to)
        {
            var ground = Ground(from, to);
            var at = Stand(ground, from);
            var path = new List<Vector3> { at };
            var troubles = new List<(WayTrouble, Vector3, float)>();
            var way = new Vector2(to.X - from.X, to.Y - from.Y);
            float flat = way.Length(), step = Radius * Scale, length = 0;
            var dir = flat > 1e-3f ? way / flat : Vector2.Zero;
            WayTrouble? had = null;
            for (float t = 0; t < flat;)
            {
                t = Math.Min(t + step, flat);
                // a stride is two radii long, and what is in it counts from where it began
                float began = path[(path.Count - 1) & ~1].Z;
                var p = new Vector3(from.X + dir.X * t, from.Y + dir.Y * t, began);
                var (z, slope) = ground.Under(p);
                float swim = Water(p) - Wading * Scale;
                WayTrouble? now = null;
                if (z == StandingGround.None) { now = WayTrouble.NoGround; z = at.Z; }
                else if (swim > z) { now = WayTrouble.DeepWater; z = swim; }
                else if (z - began > StepUp * Scale && !Climbs(at, p, slope))
                {
                    now = WayTrouble.StepTooHigh;
                    z = Math.Max(at.Z, terrain.HeightAt(p.X / 128, p.Y / 128) * 4);      // past a wall, not over it
                }
                else if (z > began && slope > Steep) now = WayTrouble.TooSteep;
                else if (began - z > Drop * Scale) now = WayTrouble.Fall;
                else if (z <= began && slope > Steep) now = WayTrouble.Slide;
                p.Z = z;
                if (now is { } trouble && now != had) troubles.Add((trouble, p, trouble == WayTrouble.Fall ? began - z : 0));
                had = now;
                length += Vector3.Distance(at, p);
                path.Add(at = p);
            }
            // a stride the game refuses it tries again with half, a quarter and an eighth of the length, each from its own start
            bool Climbs(Vector3 a, Vector3 b, float steep)
            {
                for (int parts = 1; parts <= 4; parts *= 2)
                {
                    float z = a.Z;
                    bool fits = true;
                    for (int i = 1; i <= parts && fits; i++)
                    {
                        var q = Vector3.Lerp(a, b, i / (float)parts);
                        var (up, slope) = ground.Under(q with { Z = z });
                        fits = up != StandingGround.None && up - z <= StepUp * Scale && (up <= z || slope <= Steep);
                        z = up;
                    }
                    if (fits) return true;
                }
                return false;
            }
            return new RunPlan(path, length, flat, length > 0 ? length / Speed + StartSeconds : 0, troubles, to.Z - at.Z);
        }
    }
}
