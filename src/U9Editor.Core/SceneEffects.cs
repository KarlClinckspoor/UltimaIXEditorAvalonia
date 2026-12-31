using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    /// <summary>One piece of an effect at a moment: a type whose model is drawn. Position in object units across the map.</summary>
    /// <param name="Opacity">1 for solid.</param>
    /// <param name="Model">The model itself, for a piece that has no type.</param>
    /// <param name="AgeMs">How long it is there; its texture's frames run from its start.</param>
    public readonly record struct EffectPiece(int Type, Vector3 Position, Quaternion Rotation, Vector3 Scale, float Opacity, double AgeMs, int Model = 0);

    /// <summary>A light of an effect. Position and radius in object units; colour 0 to 1.</summary>
    public readonly record struct EffectLight(Vector3 Position, Vector3 Colour, float Radius);

    /// <summary>
    /// An effect a script starts on an object (command 0F), step by step as the game's particle engine runs it
    /// (docs/exe-research.md, "Effects"): pieces with a life, a speed and forces, sent out by pieces that are not seen.
    /// Chance is the same each time, so any moment can be asked for in any order.
    /// </summary>
    public sealed partial class SceneEffect
    {
        /// <summary>The engine makes one step in this time (ms).</summary>
        public const double StepMs = 66;
        /// <summary>How many pieces the engine has room for, all effects together.</summary>
        const int MostPieces = 1024;
        const int Endless = 999999999;
        static readonly int[] Sizes = { 1, 8, 20, 40, 90, 170, 300, 500 };
        /// <summary>The effects whose recipe is known here; of the others nothing is shown.</summary>
        static readonly HashSet<int> known = new() { 2, 3, 6, 8, 10, 21, 25, 27, 28, 47 };
        public static bool Knows(int number) => known.Contains(number);
        /// <summary>Effects that go to a marker near the object when there is one.</summary>
        // a table of 16 bytes (0x7A35D8); for effects past 16 the game reads what lies behind it, so most of those aim too
        public static bool Aims(int number) => number is 3 or 11 or 13 or 17 or 18 or 25 or 26 or 27 or 29 or 30 or 31 or 33 or 34 or 35 or 37 or 38 or 39 or 41 or 42 or 43 or 45 or 46 or 47;

        public int Number { get; private init; }
        public int Style { get; }
        public int Size { get; }
        public int Size2 { get; }
        /// <summary>The pieces look like the object itself.</summary>
        public bool OwnModel { get; }
        public SceneActor Actor { get; }
        public Vector3 Target { get; }
        public double StartMs { get; }
        /// <summary>When a script ends it (command 10); pieces already sent out live on.</summary>
        public double? StopMs { get; set; }
        /// <summary>The effect shows, hides and tints the object itself.</summary>
        public bool ChangesObject => FadesObject || Spell == LightHeal;
        public bool FadesObject => Number == 47;
        public bool Known => Spell != 0 || Knows(Number);

        /// <param name="b">The command's B: number, own model, style and two sizes.</param>
        /// <param name="target">Where an aimed effect goes; the game takes the map's corner when no marker is near.</param>
        /// <param name="water">The height of the water, under the ground too (object units).</param>
        /// <param name="body">The height and radius of the cylinder a model takes up.</param>
        internal SceneEffect(SceneActor actor, int b, Vector3 target, double ms, int seed, Func<int, int, int> water, Func<int, (float Height, float Radius)> body)
        {
            Actor = actor; Target = target; StartMs = ms;
            Number = (b & 0x3F) + 1;
            OwnModel = (b & 0x40) != 0;
            Style = ((b >> 7) & 7) + 1;
            Size = Sizes[(b >> 10) & 7];
            Size2 = Sizes[(b >> 13) & 7];
            random = new Random(seed);
            this.water = water;
            this.body = body;
        }

        readonly Random random;
        readonly Func<int, int, int> water;
        readonly Func<int, (float Height, float Radius)> body;

        // ---- what a moment looks like

        sealed record Moment(EffectPiece[] Pieces, EffectLight[] Lights, float Opacity, Vector3 Tint);
        readonly List<Moment> moments = new();
        static readonly Moment nothing = new(Array.Empty<EffectPiece>(), Array.Empty<EffectLight>(), 1, Vector3.One);

        Moment At(double ms)
        {
            if (ms < StartMs || !Known) return nothing;
            int step = (int)((ms - StartMs) / StepMs);
            lock (moments)
            {
                if (moments.Count == 0) { Build(); Keep(); }
                while (moments.Count <= step)
                {
                    if (pieces.Count == 0) return moments[^1];
                    Step();
                    Keep();
                }
                return moments[step];
            }
        }

        public IReadOnlyList<EffectPiece> PiecesAt(double ms) => At(ms).Pieces;
        public IReadOnlyList<EffectLight> LightsAt(double ms) => At(ms).Lights;
        /// <summary>How the object itself is changed: its opacity and a factor for its colours.</summary>
        public (float Opacity, Vector3 Tint) ObjectAt(double ms) { var m = At(ms); return (m.Opacity, m.Tint); }

        /// <summary>The types its pieces can have.</summary>
        public IEnumerable<int> Types => Spell != 0 ? SpellTypes : !Knows(Number) ? Array.Empty<int>() : Number switch
        {
            2 => new[] { Bubble, Ripple },
            3 => bolts.Concat(sparks).Append(BoltCore),
            6 => new[] { OwnModel ? Actor.Type : Fire, Smoke },
            8 => new[] { Smoke },
            10 => new[] { Explosion },
            47 => new[] { Pillar, GlitterType },
            _ => Look(),
        };

        // ---- the engine

        const int Bubble = 4472, Ripple = 4470, BoltCore = 4354, Fire = 4493, Smoke = 4494, Explosion = 4253, Pillar = 3739, GlitterType = 4383;
        static readonly int[] bolts = { 4361, 4362, 4363, 4365, 4366, 4367, 4368 }, sparks = { 4370, 4371, 4372, 4373, 4374, 4375, 4376, 4377, 4378 };

        enum Shape { Point, Box, Ball, Ring }

        /// <summary>What a kind of piece is like.</summary>
        sealed class Kind
        {
            /// <summary>One of these by chance; none for a piece that is not seen.</summary>
            public int[] Types = Array.Empty<int>();
            /// <summary>A model without a type, held by a limb of the object.</summary>
            public int Model;
            /// <summary>Where the piece is held at a moment; null while it is held nowhere.</summary>
            public Func<double, Vector3?> Held;
            /// <summary>Another of them each step.</summary>
            public bool Flickers;
            public int Life, LifeSpread;
            public Shape Shape;
            public float Inner, Outer, HalfHeight;
            /// <summary>Ball: away from the middle.</summary>
            public float Speed, SpeedSpread;
            public Vector3 Velocity, Offset, Scale = Vector3.One;
            public float ScaleSpread;
            /// <summary>Its size over its life, instead of <see cref="ScaleSpread"/>.</summary>
            public (float From, float To)? Grow;
            /// <summary>Starts at <see cref="Offset"/> on the map, not from the piece that sends it out.</summary>
            public bool OnMap;
            /// <summary>Moves and turns with the piece it belongs to.</summary>
            public bool Bound;
            public float Spin;
            // sends out pieces: how many a step, for how many steps, and how long not
            public Kind Birth, Child, Death;
            public Kind[] Parts = Array.Empty<Kind>();
            public int PerStep = 1, On, Off, Births = 1;
            public bool Waits;
            /// <summary>See-through over its life (0 solid, 255 not seen), evenly spread or at certain ages.</summary>
            public int[] Fade, FadeAt;
            /// <summary>The object's own see-through and tint over the piece's life, at certain ages.</summary>
            public int[] ObjectFade, ObjectFadeAt;
            public (int Age, Vector3 Tint)[] ObjectTint;
            public Vector3[] LightColours;
            public int[] LightAt;
            public float LightRadius;
            /// <summary>The light's size after each step, by chance.</summary>
            public Func<float> LightFlicker;
            /// <summary>The light is at the object.</summary>
            public bool LightOnObject;
            public Action<Piece> AtStart, Force, Late;
            public Action AtEnd;
        }

        sealed class Piece
        {
            public Kind Kind;
            public Piece Parent;
            public int Life, Age, Count = 1, Type;
            public bool Sending, Dead;
            public Vector3 Position, Velocity, Scale;
            public bool Lost;
            public Quaternion Rotation = Quaternion.Identity;
            public readonly List<Piece> Parts = new();
        }

        readonly List<Piece> pieces = new();
        int steps;
        bool stopped;
        float objectOpacity = 1;
        Vector3 objectTint = Vector3.One;

        float Within(float a, float b) => a + (b - a) * random.NextSingle();
        float Spread(float a) => a == 0 ? 0 : Within(-a, a);

        double Now => StartMs + steps * StepMs;
        Vector3 ObjectPosition => Actor.Position.At(Now);

        Piece Send(Kind k, Piece parent)
        {
            if (pieces.Count >= MostPieces) return null;
            var p = new Piece { Kind = k, Parent = parent, Life = k.Life + (k.LifeSpread == 0 ? 0 : random.Next(-k.LifeSpread, k.LifeSpread + 1)), Sending = !k.Waits };
            switch (k.Shape)
            {
                case Shape.Box:
                    p.Position = new Vector3(Spread(k.Outer), Spread(k.Outer), Spread(k.Outer));
                    p.Velocity = k.Velocity + new Vector3(Spread(k.SpeedSpread), Spread(k.SpeedSpread), Spread(k.SpeedSpread));
                    break;
                case Shape.Ball:
                    float round = Within(0, MathF.Tau), down = random.Next(0, 360) * MathF.PI / 180;
                    var way = new Vector3(MathF.Cos(round) * MathF.Sin(down), MathF.Sin(round) * MathF.Sin(down), MathF.Cos(down));
                    p.Position = way * Within(k.Inner, k.Outer);
                    p.Velocity = way * (k.Speed + Spread(k.SpeedSpread));
                    break;
                case Shape.Ring:
                    var side = new Vector2(Within(-1, 1), Within(-1, 1));
                    side = side.LengthSquared() < 1e-9f ? Vector2.UnitX : Vector2.Normalize(side);
                    side *= Within(k.Inner, k.Outer);
                    p.Position = new Vector3(side, Spread(k.HalfHeight));
                    p.Velocity = k.Velocity + new Vector3(Spread(k.SpeedSpread), Spread(k.SpeedSpread), Spread(k.SpeedSpread));
                    break;
                default: p.Velocity = k.Velocity; break;
            }
            p.Position += k.Offset;
            if (k.Bound) { p.Position = parent.Position; p.Rotation = parent.Rotation; p.Life = Endless; }
            else if (parent != null && !k.OnMap) p.Position += parent.Position;
            Hold(p);
            p.Scale = k.Scale + new Vector3(Spread(k.ScaleSpread));
            p.Type = k.Types.Length == 0 ? 0 : k.Types[random.Next(k.Types.Length)];
            pieces.Add(p);
            k.AtStart?.Invoke(p);
            if (k.Birth != null) for (int i = 0; i < k.Births; i++) Send(k.Birth, p);
            foreach (var part in k.Parts) if (Send(part, p) is { } made) p.Parts.Add(made);
            return p;
        }

        void Hold(Piece p)
        {
            if (p.Kind.Held == null) return;
            var at = p.Kind.Held(Now);
            p.Lost = at == null;
            if (at is { } place) p.Position = place;
        }

        void End(Piece p, bool quietly = false)
        {
            if (p.Dead) return;
            p.Dead = true;
            p.Kind.AtEnd?.Invoke();
            if (p.Kind.Death != null && !quietly) Send(p.Kind.Death, p);
            foreach (var part in p.Parts) End(part, quietly);
        }

        void Step()
        {
            steps++;
            if (StopMs <= Now && !stopped)
            {
                // what hangs on the object ends, and what follows from that; its last pieces go on
                stopped = true;
                bool comes = ChangesObject && pieces.Exists(p => p.Kind.Death?.ObjectFade != null);
                foreach (var p in pieces.ToList()) if (p.Kind.Types.Length == 0 || Number == 3) End(p, quietly: ChangesObject);
                if (comes) (objectOpacity, objectTint) = (1, Vector3.One);          // it stays, and is seen
            }
            for (int i = 0; i < pieces.Count; i++)      // what is sent out now makes its first step at once
            {
                var p = pieces[i];
                if (p.Dead) continue;
                if (p.Age >= p.Life) { End(p); continue; }
                p.Age++;
                var k = p.Kind;
                k.Force?.Invoke(p);
                if (k.Flickers) p.Type = k.Types[random.Next(k.Types.Length)];
                if (k.Bound) { p.Position = p.Parent.Position; p.Rotation = p.Parent.Rotation; }
                else if (k.Held != null) Hold(p);
                else p.Position += p.Velocity;
                if (k.Spin != 0) p.Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, k.Spin) * p.Rotation);
                k.Late?.Invoke(p);
                if (p.Sending)
                {
                    if (k.Child != null) for (int c = 0; c < k.PerStep; c++) Send(k.Child, p);
                    if (k.On > 0 && ++p.Count >= k.On) { p.Count = 1; p.Sending = false; }
                }
                else if (k.Off > 0 && ++p.Count >= k.Off) { p.Count = 1; p.Sending = true; }
            }
            pieces.RemoveAll(p => p.Dead);
        }

        /// <summary>A value at an age from values at certain ages, or spread evenly over the life.</summary>
        static float Along(int[] values, int[] at, int age, int life)
        {
            if (at == null)
            {
                float t = Math.Clamp(age / (float)Math.Max(1, life), 0, 1) * (values.Length - 1);
                int k = Math.Min((int)t, values.Length - 2);
                return values[k] + (values[k + 1] - values[k]) * (t - k);
            }
            int i = 0;
            while (i < at.Length - 1 && at[i + 1] < age) i++;
            int j = Math.Min(i + 1, at.Length - 1);
            return i == j ? values[i] : values[i] + (values[j] - values[i]) * Math.Clamp((age - at[i]) / (float)(at[j] - at[i]), 0, 1);
        }

        static Vector3 Along(Vector3[] values, int[] at, int age, int life) => new(
            Along(values.Select(v => (int)(v.X * 255)).ToArray(), at, age, life) / 255,
            Along(values.Select(v => (int)(v.Y * 255)).ToArray(), at, age, life) / 255,
            Along(values.Select(v => (int)(v.Z * 255)).ToArray(), at, age, life) / 255);

        void Keep()
        {
            var seen = new List<EffectPiece>();
            var lights = new List<EffectLight>();
            foreach (var p in pieces)
            {
                var k = p.Kind;
                if ((p.Type != 0 || k.Model != 0) && !p.Lost)
                {
                    float opacity = k.Fade == null ? 1 : 1 - Along(k.Fade, k.FadeAt, p.Age, p.Life) / 255;
                    if (opacity > 0.004f) seen.Add(new EffectPiece(p.Type, p.Position, p.Rotation, k.Grow is { } g ? new Vector3(g.From + (g.To - g.From) * Math.Clamp(p.Age / (float)p.Life, 0, 1)) * k.Scale : p.Scale, opacity, p.Age * StepMs, k.Model));
                }
                if (k.LightColours != null)
                {
                    var colour = k.LightColours.Length == 1 ? k.LightColours[0] : Along(k.LightColours, k.LightAt, p.Age, p.Life);
                    float radius = k.LightFlicker != null && p.Age > 0 ? k.LightFlicker() : k.LightRadius;
                    if (colour != Vector3.Zero) lights.Add(new EffectLight(k.LightOnObject ? ObjectPosition : p.Position, colour, radius));
                }
                if (k.ObjectFade != null) objectOpacity = 1 - Along(k.ObjectFade, k.ObjectFadeAt, p.Age, p.Life) / 255;
                if (k.ObjectTint != null)
                {
                    int i = 0;
                    while (i < k.ObjectTint.Length - 2 && k.ObjectTint[i + 1].Age < p.Age) i++;
                    var (a, b) = (k.ObjectTint[i], k.ObjectTint[i + 1]);
                    objectTint = Vector3.Lerp(a.Tint, b.Tint, Math.Clamp((p.Age - a.Age) / (float)(b.Age - a.Age), 0, 1));
                }
            }
            moments.Add(new Moment(seen.ToArray(), lights.ToArray(), objectOpacity, objectTint));
        }

        // ---- forces

        static Action<Piece> Fall(float by) => p => p.Velocity.Z -= by;
        static Action<Piece> Slow(float by) => p => p.Velocity *= 1 - by;

        /// <summary>Draws pieces to a point, the more the nearer they are, up to a speed.</summary>
        static Action<Piece> DrawTo(Vector3 to, float reach, float strength, float fastest) => p =>
        {
            var d = p.Position - to;
            float far = d.LengthSquared();
            if (far <= 0.001f || far >= reach * reach) return;
            p.Velocity -= d * (-MathF.Log(far / (reach * reach)) * strength * 0.005f);
            float speed = p.Velocity.LengthSquared();
            if (speed > fastest * fastest) p.Velocity *= fastest * fastest / speed;
        };

        /// <summary>Keeps pieces between two heights around a middle.</summary>
        static void Hold(Piece p, float middle, float height, float strength)
        {
            if (p.Position.Z > middle + height / 2) p.Velocity.Z -= strength * 0.05f;
            else if (p.Position.Z < middle - height / 2) p.Velocity.Z += strength * 0.05f;
            else if (height > 1) p.Velocity.Z -= p.Velocity.Z / MathF.Log(height);
        }

        static Vector2 Turned(Vector2 v, float by) => new(v.X * MathF.Cos(by) - v.Y * MathF.Sin(by), v.X * MathF.Sin(by) + v.Y * MathF.Cos(by));

        /// <summary>A whirl that pieces are drawn into, to a ring around its middle.</summary>
        static Action<Piece> WhirlRing(Func<Vector3> middle, float outer, float ring, float height, float strength, float swirl) => p =>
        {
            var m = middle();
            var d = new Vector2(p.Position.X - m.X, p.Position.Y - m.Y);
            float far = d.LengthSquared();
            if (far >= outer * outer) return;
            var e = d;
            var v = Vector2.Zero;
            if (far >= 0.001f)
            {
                e = Turned(d, -swirl * 0.01f * MathF.Log(MathF.Sqrt(far) / (outer - ring)));
                v = d - e;
            }
            // inside the ring the game's formula has no value; the piece only goes round there
            if (ring > 0 && far - ring * ring >= 0.001f) v += e * (MathF.Log(MathF.Sqrt(far) / ring - 1) * strength * -0.01f);
            p.Velocity = new Vector3(v, p.Velocity.Z);
            Hold(p, m.Z, height, strength);
        };

        /// <summary>A whirl that pieces are drawn into, to its middle.</summary>
        static Action<Piece> WhirlIn(Func<Vector3> middle, float outer, float height, float strength, float swirl) => p =>
        {
            var m = middle();
            var d = new Vector2(p.Position.X - m.X, p.Position.Y - m.Y);
            float far = d.LengthSquared();
            if (far >= outer * outer || far <= 0.001f) return;
            float k = MathF.Log(far / (outer * outer)) * -0.5f;
            var e = Turned(d, swirl * 0.01f * k);
            p.Velocity = new Vector3(d - e - e * (k * strength * 0.01f), p.Velocity.Z);
            Hold(p, m.Z, height, strength);
        };

        /// <summary>Its -y side points along a way, as for models that face south.</summary>
        internal static Quaternion Towards(Vector3 way) =>
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.Atan2(way.X, -way.Y)) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Atan2(way.Z, new Vector2(way.X, way.Y).Length()));

        // ---- the recipes

        static readonly int[] smokeFade = { 255, 128, 192, 255 }, glowFade = { 255, 1, 1, 1, 1, 255 };
        static Vector3 Rgb(int r, int g, int b) => new Vector3(r, g, b) / 255;

        /// <summary>What the pieces of the styled effects look like. The object's own model takes the first place of three.</summary>
        int[] Look()
        {
            var look = StyleTypes();
            if (OwnModel) look[0] = Actor.Type;
            return look;
        }
        int[] StyleTypes() => Style switch
        {
            1 => new[] { 0x10DF }, 2 => new[] { 0x111F }, 3 => new[] { 0x10A1 }, 4 => new[] { 0x10AD },
            5 => new[] { 0x11AE, 0x11AF, 0x11B0 }, 6 => new[] { 0x1361, 0x1362, 0x1363 }, _ => new[] { 0x107E },
        };
        Vector3 LookScale() => OwnModel ? Actor.Scale.At(StartMs) : Vector3.One;

        void Build()
        {
            if (Spell != 0) { BuildSpell(); return; }
            var at = ObjectPosition;
            Action<Piece> follow = p => p.Position = ObjectPosition;
            Kind Sender(Kind child, int off, Vector3 where, int life = Endless) => new() { Life = life, Child = child, On = 1, Off = off, Offset = where };
            Kind Glow(int life, int lifeSpread, float up) => new()
            {
                Types = Look(), Life = life, LifeSpread = lifeSpread, Shape = Shape.Ring, Outer = Size * 0.5f, Velocity = new Vector3(0, 0, up),
                Scale = LookScale(), ScaleSpread = 0.3f, Fade = glowFade,
            };
            // the whirl is over when its sender ends: after one more step the pieces fly straight on
            int over = int.MaxValue;
            Kind Whirled(int life, int lifeSpread, Action<Piece> force) => new()
            {
                Types = Look(), Life = life, LifeSpread = lifeSpread, Shape = Shape.Ring, Outer = Size, HalfHeight = Size2,
                Scale = LookScale(), ScaleSpread = 0.3f, Fade = glowFade, Force = p => { if (steps <= over) force(p); },
            };
            switch (Number)
            {
                case 2:         // bubbles that rise and burst at the water's surface
                {
                    var ripple = new Kind { Types = new[] { Ripple }, Life = 18, Scale = new Vector3(0.5f), AtStart = p => p.Position.Z = Surface(p) - 2 };
                    ripple.Force = p => { p.Position.Z = Surface(p) - 2; p.Velocity = Vector3.Zero; };
                    var bubble = new Kind
                    {
                        Types = new[] { Bubble }, Life = 70, Shape = Shape.Ball, Outer = Size, Speed = 5, Scale = new Vector3(0.05f), ScaleSpread = 0.02f, Death = ripple,
                        Force = p =>
                        {
                            p.Velocity.Z += 1;
                            p.Velocity *= 0.9f;
                            float h = Surface(p), z = p.Position.Z, before = z - p.Velocity.Z;
                            if ((h >= before && h <= z) || (h <= before && h >= z)) { p.Age = p.Life; p.Position.Z = h - p.Velocity.Z - 1; }
                        },
                    };
                    Send(new Kind { Life = Endless, Child = bubble, Offset = at }, null);
                    break;
                }
                case 3:         // lightning from the object to the marker
                {
                    Action<Piece> reach = p =>
                    {
                        var way = Target - p.Position;
                        p.Rotation = Towards(way);
                        p.Scale.Y = way.Length() / 64;
                    };
                    var thin = new Vector3(1, 1, 1);
                    Send(new Kind
                    {
                        Life = 5, Offset = at, Types = bolts, Flickers = true, Scale = thin, AtStart = reach,
                        Parts = new[]
                        {
                            new Kind { Bound = true, Types = sparks, Flickers = true, Scale = thin, AtStart = reach },
                            new Kind { Bound = true, Types = new[] { BoltCore }, Scale = new Vector3(0.5f, 1, 0.5f), AtStart = reach },
                        },
                    }, null);
                    Send(new Kind { Life = 5, Offset = (at + Target) / 2, LightColours = new[] { Rgb(206, 203, 222) }, LightRadius = 1500,
                        // the game keeps only the lowest byte of the size it works out, so the flash is wide for one step
                        LightFlicker = () => Math.Max(1, (int)(1500 - 1500 * MathF.Abs(Spread(0.5f))) & 0xFF) }, null);
                    break;
                }
                case 6:         // a fire; one with the smallest second size smokes as well
                {
                    var f = FireOf(Size);
                    bool small = Size < 8;
                    var flame = new Kind
                    {
                        Types = new[] { OwnModel ? Actor.Type : Fire }, Life = f.Life, LifeSpread = f.LifeSpread, Shape = Shape.Ring, Outer = small ? 3 : Size,
                        Scale = new Vector3(f.Flame) * (OwnModel ? Actor.Scale.At(StartMs) : Vector3.One), ScaleSpread = f.Spread, Fade = new[] { 255, 128, 128, 128, 128, 128, 255 },
                        Force = small ? Fall(-0.25f) : DrawTo(at + new Vector3(0, 0, f.Height), f.Height * 2, f.Pull, 10),
                    };
                    var fire = new Kind { Life = Endless, Child = flame, PerStep = 5, Offset = at };
                    if (!OwnModel) { fire.LightColours = new[] { Rgb(241, 166, 27) }; fire.LightRadius = f.Light; }
                    Send(fire, null);
                    if ((Size2 & 1) != 0)
                    {
                        var smoke = new Kind
                        {
                            Types = new[] { Smoke }, Life = f.SmokeLife, LifeSpread = f.LifeSpread, Shape = Shape.Ring, Outer = f.SmokeRing,
                            Scale = new Vector3(f.SmokeScale), ScaleSpread = f.Spread, Fade = smokeFade,
                            Force = small ? Fall(-0.25f) : DrawTo(at + new Vector3(0, 0, f.SmokeHeight), f.SmokeHeight, f.Pull, 10),
                        };
                        var smoking = Sender(smoke, 3, at + new Vector3(0, 0, f.SmokeStart));
                        smoking.OnMap = true;
                        Send(new Kind { Life = 15, Offset = at, Death = smoking }, null);
                    }
                    break;
                }
                case 8:         // smoke
                {
                    var s = SmokeOf(Size);
                    Send(Sender(new Kind
                    {
                        Types = new[] { Smoke }, Life = s.Life, LifeSpread = s.LifeSpread, Shape = Shape.Ring, Outer = Size < 8 ? 3 : Size,
                        Scale = new Vector3(s.Scale), ScaleSpread = s.Spread, Fade = smokeFade,
                        Force = DrawTo(at + new Vector3(0, 0, s.Height), s.Height * 1.1f, 1, 7),
                    }, 3, at), null);
                    break;
                }
                case 10:        // explosions, one after another
                    Send(Sender(new Kind
                    {
                        Types = new[] { Explosion }, Life = 15, Shape = Shape.Ball, Outer = Size == 1 ? 3 : Math.Min(Size, 170), Scale = new Vector3(2), ScaleSpread = 0.5f,
                        LightColours = new[] { Rgb(241, 166, 27), Rgb(255, 241, 100), Rgb(131, 60, 11) }, LightAt = new[] { 0, 4, 15 }, LightRadius = 800,
                    }, 1, at, 4 + 4 * Array.IndexOf(Sizes, Size2)), null);
                    break;
                case 21:        // sparks that fly off and fall
                {
                    var sender = Sender(new Kind
                    {
                        Types = Look(), Life = 8, LifeSpread = 3, Shape = Shape.Ball, Inner = Size2, Outer = Size, Speed = 10, SpeedSpread = 5,
                        Scale = LookScale(), ScaleSpread = 0.3f, Force = Fall(1) + Slow(0.3f),
                    }, 1, at);
                    sender.Force = follow;
                    Send(sender, null);
                    break;
                }
                case 25:        // a glow that rises, higher in its middle; the third kind of piece the game makes is never seen
                {
                    var high = Glow((int)(Size2 / 6f), 5, 6);
                    var low = Glow((int)(Size2 / 4f), 5, 4);
                    var pulse = Sender(high, 2, Vector3.Zero, 5);
                    pulse.Waits = true;
                    pulse.Death = low;
                    var sender = Sender(pulse, 2, at);
                    sender.Force = follow;
                    Send(sender, null);
                    break;
                }
                case 27:        // a whirl around the object
                {
                    var middle = at;
                    var sender = Sender(Whirled(40, 5, WhirlRing(() => middle, Size, Size - 1, Size2 * 2, 10, 50)), 2, at);
                    sender.Force = follow;
                    sender.Late = p => middle = p.Position;
                    sender.AtEnd = () => over = steps;
                    Send(sender, null);
                    break;
                }
                case 28:        // a whirl into the object
                {
                    var middle = at;
                    var sender = Sender(Whirled(80, 0, WhirlIn(() => middle, (int)(Size * 1.05), Size2 * 2, 2, 10)), 2, at);
                    sender.Force = follow;
                    sender.Late = p => middle = p.Position;
                    sender.AtEnd = () => over = steps;
                    Send(sender, null);
                    break;
                }
                case 47:        // a pillar of light in which the object comes; it goes again when it is moved away or the effect ends
                {
                    var (height, wide) = body(Actor.Model.At(StartMs));
                    if (Actor.IsNpc) { height *= Actor.Scale.At(StartMs).Z; wide *= Actor.Scale.At(StartMs).Z; }       // the game leaves items' as they are
                    int[] fade = { 255, 1, 1, 255 }, fadeAt = { 0, 10, 20, 30 };
                    var core = new Kind { Bound = true, Types = new[] { Pillar }, Scale = new Vector3(0.35f, 0.35f, 0.55f), Fade = fade, FadeAt = fadeAt };
                    var pillar = new Kind
                    {
                        Types = new[] { Pillar }, Life = 30, Offset = at, OnMap = true, Scale = new Vector3(wide * 0.03f), Velocity = new Vector3(0, 0, height * 0.03f),
                        Spin = height * 0.0053333333f, Fade = fade, FadeAt = fadeAt, Parts = new[] { core },
                    };
                    var glitter = new Kind
                    {
                        Types = new[] { GlitterType }, Life = 10, LifeSpread = 2, Offset = at, OnMap = true, Shape = Shape.Ring, Inner = 20, Outer = 25,
                        Velocity = new Vector3(0, 0, 10), ScaleSpread = 0.5f,
                    };
                    var coming = new Kind
                    {
                        Life = 30, Offset = at + new Vector3(0, 0, height / 2), OnMap = true, Birth = pillar, Child = glitter,
                        ObjectFade = new[] { 255, 1 }, ObjectFadeAt = new[] { 0, 10 },
                        ObjectTint = new[] { (0, Vector3.One), (10, new Vector3(1, 6, 6)), (30, Vector3.One) },
                        LightColours = new[] { Vector3.Zero, Rgb(181, 255, 255), Vector3.Zero }, LightAt = new[] { 0, 10, 30 }, LightRadius = 600, LightOnObject = true,
                    };
                    var going = new Kind { Life = 10, Offset = at, OnMap = true, ObjectFade = new[] { 1, 255 }, ObjectFadeAt = new[] { 0, 10 } };
                    Send(new Kind
                    {
                        Life = Endless, Offset = at + new Vector3(0, 0, height / 2), Birth = coming, Death = going,
                        Force = p => { if (Vector3.Distance(ObjectPosition, p.Position) > 99) p.Age = p.Life; },
                    }, null);
                    break;
                }
            }
        }

        float Surface(Piece p) => water((int)p.Position.X, (int)p.Position.Y);

        readonly record struct FireSize(int Life, int LifeSpread, float Flame, float Spread, float Height, float Pull, float Light,
                                        int SmokeLife, float SmokeScale, float SmokeRing, float SmokeStart, float SmokeHeight);
        static FireSize FireOf(int size) => size switch
        {
            >= 500 => new(30, 8, 4, 1.8f, 800, 6, 1000, 50, 4, 200, 200, 3000),
            >= 300 => new(30, 8, 3, 1.2f, 800, 6, 800, 50, 3, 150, 200, 3000),
            >= 170 => new(30, 8, 2.5f, 0.8f, 500, 3, 500, 50, 2.5f, 30, 200, 2000),
            >= 90 => new(20, 8, 2, 0.8f, 220, 0.8f, 400, 40, 2, 20, 100, 1200),
            >= 40 => new(15, 3, 1, 0.4f, 150, 0.8f, 400, 30, 1, 8, 60, 800),
            >= 20 => new(10, 3, 0.5f, 0.2f, 140, 0.8f, 350, 25, 0.4f, 6, 40, 500),
            >= 8 => new(15, 3, 0.2f, 0.05f, 70, 0.8f, 350, 30, 0.2f, 4, 25, 100),
            _ => new(12, 3, 0.15f, 0.03f, 50, 0.8f, 300, 10, 0.1f, 2, 18, 80),
        };

        readonly record struct SmokeSize(int Life, int LifeSpread, float Scale, float Spread, float Height);
        static SmokeSize SmokeOf(int size) => size switch
        {
            >= 500 => new(100, 16, 4, 1.8f, 800),
            >= 300 => new(100, 16, 3, 1.2f, 800),
            >= 170 => new(100, 16, 2.5f, 0.8f, 500),
            >= 90 => new(80, 16, 2, 0.8f, 220),
            >= 40 => new(60, 6, 1, 0.4f, 150),
            >= 20 => new(50, 6, 0.5f, 0.2f, 140),
            >= 8 => new(40, 6, 0.2f, 0.05f, 70),
            _ => new(30, 6, 0.15f, 0.03f, 50),
        };
    }
}
