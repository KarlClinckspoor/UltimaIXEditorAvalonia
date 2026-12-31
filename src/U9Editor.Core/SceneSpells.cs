using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    // The spells characters cast in scenes (command 49; docs/exe-research.md, "Spells in scenes"). A character whom a script
    // tells to cast needs no mana, and for these two spells makes no gesture: what is seen is the spell's effect, run by the same engine as others.
    public sealed partial class SceneRun
    {
        /// <summary>A spell's sound: the event's text is "template/category".</summary>
        internal const int SpellSound = -3;

        /// <summary>Command 49: B is the spell (6 bits), 0x40 to end it, and the link of the marker it goes to.</summary>
        /// <returns>False for what is not shown here.</returns>
        bool Cast(SceneActor a, int b)
        {
            int spell = b & 0x3F;
            if (!SceneEffect.KnowsSpell(spell) || !a.IsNpc) return false;
            if ((b & 0x40) != 0)
            {
                foreach (var e in Effects) if (e.Actor == a && e.Spell == spell && e.StopMs == null) e.StopMs = now;
                return true;
            }
            var marker = Marker(a.Position.At(now), (b >> 7) & 0x1FF);
            if (spell == SceneEffect.Fireball && marker == null) return false;      // at a character it seeks its way; no scene does that
            var made = SceneEffect.Of(spell, a, marker?.Position.At(now) ?? a.Position.At(now), now, Effects.Count + 1, world);
            Effects.Add(made);
            Hear(SceneEventKind.Spell, a, spell);
            if (made.ChangesObject) Touch(a);
            if (spell == SceneEffect.LightHeal)
            {
                Hear(SceneEventKind.Sound, null, SpellSound, "Spell 1W Light Heal/Spell FX 1");
                Hear(SceneEventKind.Sound, null, SpellSound, "Spell Summon Water/Spell FX 1");
                return true;
            }
            // the sounds go with the ball, and the one of its flight ends where it bursts
            var (from, to, ms) = made.Flight();
            var ball = new SceneActor { Shown = new(true), Position = new(from), Rotation = new(Quaternion.Identity), Scale = new(Vector3.One), Model = new(0) };
            ball.Position.Add(now, now + ms, f => Vector3.Lerp(from, to, (float)f));
            Hear(SceneEventKind.Sound, ball, SpellSound, "Spell 3F Fireball/Spell Pitch 1");
            At(now + ms, () => Hear(SceneEventKind.Sound, ball, SpellSound, "Spell 3F Fireball/Spell Strike 1"));
            return true;
        }
    }

    public sealed partial class SceneEffect
    {
        public const int LightHeal = 8, Fireball = 15;
        public static bool KnowsSpell(int spell) => spell is LightHeal or Fireball;

        /// <summary>The spell this is the effect of; 0 for an effect a script starts.</summary>
        public int Spell { get; private init; }

        SceneWorld world;

        internal static SceneEffect Of(int spell, SceneActor actor, Vector3 target, double ms, int seed, SceneWorld world) =>
            new(actor, 0, target, ms, seed, (_, _) => 0, world.ModelBody) { Spell = spell, Number = 0, world = world };

        const int Ball = 4252, Burst = 4253, Ember = 4257, HealGlitter = 4269, HealGlow = 2882, HandGlow = 2901;
        const int Torso = 13, LeftHand = 20, RightHand = 24;
        /// <summary>Steps a fireball flies, and object units a step.</summary>
        const int BallSteps = 25, BallSpeed = 60;

        IEnumerable<int> SpellTypes => Spell == LightHeal ? new[] { HealGlitter } : new[] { Ball, Burst, Ember, Smoke };
        /// <summary>The models of pieces that have no type.</summary>
        public IEnumerable<int> Models => Spell == LightHeal ? new[] { HealGlow, HandGlow } : Array.Empty<int>();

        /// <summary>Where a limb of the object is on the map at a moment; null when its model has none like it.</summary>
        Vector3? Limb(int limb, double ms)
        {
            var a = Actor.At(ms);
            return world.LimbPlace(a.Model, limb, a.Animation, a.AnimationMs, a.Repeat) is { } p ? a.Position + Vector3.Transform(p * a.Scale, a.Rotation) : null;
        }

        /// <summary>A fireball's way: where it starts and bursts, and how long it takes. Nothing stops it here.</summary>
        internal (Vector3 From, Vector3 To, double Ms) Flight()
        {
            var from = Limb(RightHand, StartMs) ?? Actor.Position.At(StartMs);
            var way = Target - from;
            return (from, way.Length() < 1 ? from : from + Vector3.Normalize(way) * BallSpeed * BallSteps, (BallSteps + 1) * StepMs);
        }

        void BuildSpell()
        {
            if (Spell == Fireball) BuildFireball(); else BuildLightHeal();
        }

        void BuildFireball()
        {
            var (from, to, _) = Flight();
            var fire = Rgb(241, 166, 27);
            var smoke = new Kind { Types = new[] { Smoke }, Life = 30, Shape = Shape.Box, Outer = 10, Scale = new Vector3(0.5f), ScaleSpread = 0.2f, Fade = new[] { 128, 255 } };
            var embers = new Kind { Types = new[] { Ember }, Life = 10, LifeSpread = 5, Shape = Shape.Ball, Outer = 15, Speed = 30, Scale = new Vector3(2), ScaleSpread = 0.4f, Force = Slow(0.3f) };
            var burst = new Kind
            {
                Types = new[] { Burst }, Life = 15, Scale = new Vector3(2), Birth = embers, Births = 20,
                LightColours = new[] { fire, Rgb(255, 241, 100), Rgb(131, 60, 11) }, LightAt = new[] { 0, 4, 15 }, LightRadius = 800,
            };
            Send(new Kind
            {
                Types = new[] { Ball }, Life = BallSteps, Offset = from, Velocity = (to - from) / BallSteps, Scale = new Vector3(0.5f), Child = smoke, Death = burst,
                LightColours = new[] { fire }, LightRadius = 800,
            }, null);
        }

        void BuildLightHeal()
        {
            var at = ObjectPosition;
            var size = Actor.Scale.At(StartMs);
            float height = body(Actor.Model.At(StartMs)).Height * size.Z;       // creatures' bodies grow with them
            var middle = at + new Vector3(0, 0, height / 2);
            Vector3? Torsos(double ms) => Limb(Torso, ms);

            // first the hands glow and glitter comes to the body from all around
            var spark = new Kind { Types = new[] { HealGlitter }, Life = 11, LifeSpread = 3, Shape = Shape.Box, Outer = 5, SpeedSpread = 2, ScaleSpread = 0.2f };
            var draw = DrawTo(middle, 210, 6, 40);
            var gathered = new Kind
            {
                Types = new[] { HealGlitter }, Life = 10, Shape = Shape.Ring, Inner = 80, Outer = 100, HalfHeight = 100, ScaleSpread = 0.2f,
                Force = p => { if (Vector3.Distance(p.Position, middle) < 30) p.Age = p.Life; else draw(p); },
            };

            // after ten steps a glow swells around the chest, four pieces of glitter whirl off, and the body lights up
            var centre = at;
            int over = int.MaxValue;
            var whirl = WhirlRing(() => centre, 120, 8, 20, 10, 40);
            var whirling = new Kind
            {
                Types = new[] { HealGlitter }, Life = 60, LifeSpread = 3, Shape = Shape.Ring, Inner = 10, Outer = 10, SpeedSpread = 5, ScaleSpread = 0.5f,
                Force = p => { if (steps <= over) whirl(p); },
            };
            var rising = new Kind { Life = 50, Offset = new Vector3(0, 0, height * 0.2f), Velocity = new Vector3(0, 0, 2), Birth = whirling, Births = 4 };
            var swelling = new Kind
            {
                Model = HealGlow, Held = Torsos, Life = 14, Scale = size, Grow = (0.5f, 2), Fade = new[] { 128, 128, 255 }, FadeAt = new[] { 0, 5, 14 },
                Birth = rising, Late = p => centre = p.Position, AtEnd = () => over = steps,
            };
            var lit = new Kind { Life = 50, Offset = at, OnMap = true, Birth = swelling, ObjectTint = new[] { (0, Vector3.One), (25, new Vector3(3.5f, 4.6f, 5)), (50, Vector3.One) } };

            Send(new Kind { Life = 10, Offset = at, Death = lit }, null);
            Send(new Kind { Life = 12, Offset = middle, Child = gathered, PerStep = 2, On = 8 }, null);
            foreach (int hand in new[] { LeftHand, RightHand })
                if (Limb(hand, StartMs) != null)
                    Send(new Kind { Model = HandGlow, Held = ms => Limb(hand, ms), Life = 12, Scale = size * 0.5f, Child = spark }, null);
        }
    }
}
