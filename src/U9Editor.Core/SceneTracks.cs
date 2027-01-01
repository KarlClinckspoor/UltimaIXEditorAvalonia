using System;
using System.Collections.Generic;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// A value over the time of a scene: pieces, each from its start until the next one starts. A piece is a function of
    /// how far along it is (0 to 1; 1 for good after its end), so any moment can be read, forwards and backwards.
    /// </summary>
    public sealed class SceneTrack<T>
    {
        readonly List<(double Start, double End, Func<double, T> Value)> pieces = new();
        public T Initial { get; private set; }
        public SceneTrack(T initial) { Initial = initial; }
        public bool Changes => pieces.Count > 0;

        /// <summary>What it starts with and is set to (the ends of the pieces).</summary>
        public IEnumerable<T> Values { get { yield return Initial; foreach (var p in pieces) yield return p.Value(1); } }

        /// <summary>From when on it stays as it is; 0 when it never changes.</summary>
        public double SettledAt => pieces.Count == 0 ? 0 : Math.Max(pieces[^1].Start, pieces[^1].End);

        public void Set(double ms, T value) => Add(ms, ms, _ => value);
        public void Add(double start, double end, Func<double, T> value)
        {
            // what was to start later is replaced; pieces are added in the order of the scene's time
            while (pieces.Count > 0 && pieces[^1].Start > start) pieces.RemoveAt(pieces.Count - 1);
            pieces.Add((start, end, value));
        }

        public T At(double ms)
        {
            int lo = 0, hi = pieces.Count;
            while (lo < hi) { int m = (lo + hi) / 2; if (pieces[m].Start <= ms) lo = m + 1; else hi = m; }
            if (lo == 0) return Initial;
            var p = pieces[lo - 1];
            return p.Value(p.End <= p.Start ? 1 : Math.Clamp((ms - p.Start) / (p.End - p.Start), 0, 1));
        }
    }

    /// <summary>An animation (record of anim.flx) from a moment on.</summary>
    /// <param name="Repeat">Starts again at its end even when the file has no loop in it.</param>
    /// <param name="Speed">1 as it is, less for slower.</param>
    public readonly record struct ScenePlayed(int Animation, double FromMs, bool Repeat, double Speed = 1);

    /// <summary>How an actor is drawn at one moment. Position in object units across the map.</summary>
    public readonly record struct ActorPose(bool Shown, Vector3 Position, Quaternion Rotation, Vector3 Scale, int Model, int Animation, double AnimationMs, bool Repeat, float Opacity = 1);

    /// <summary>An object that takes part in a scene: what it is at each moment, and (while the scene is worked out) what it is now.</summary>
    public sealed class SceneActor
    {
        public const int Dormant = 0x40100;

        /// <summary>The object on the map; the pattern for a copy; null for the Avatar, who is on no map file.</summary>
        public MapObject Source { get; init; }
        public bool IsCopy { get; init; }
        public bool IsAvatar { get; init; }
        /// <summary>Whether a script of the scene did something to it that can be seen.</summary>
        public bool Touched { get; internal set; }
        public bool IsNpc => Type < 0x200;

        public SceneTrack<bool> Shown { get; internal init; }
        public SceneTrack<Vector3> Position { get; internal init; }
        public SceneTrack<Quaternion> Rotation { get; internal init; }
        /// <summary>1 for full size.</summary>
        public SceneTrack<Vector3> Scale { get; internal init; }
        public SceneTrack<int> Model { get; internal init; }
        public SceneTrack<ScenePlayed> Animation { get; } = new(default);
        /// <summary>1 for solid (property 0x20 the other way round).</summary>
        public SceneTrack<float> Opacity { get; internal init; } = new(1);
        /// <summary>Its picture bobs and circles from a moment on (command 38), while the object itself stays.</summary>
        internal SceneTrack<SceneFloat> Floating { get; } = new(default);
        /// <summary>A ship: it rolls on the waves. Whether it sails, and until when it goes to the quay.</summary>
        internal bool OnWaves, Sails;
        internal double DockedAt;

        public ActorPose At(double ms)
        {
            var a = Animation.At(ms);
            return new ActorPose(Shown.At(ms), Position.At(ms) + Floating.At(ms).Offset(ms) + (OnWaves ? new Vector3(0, 0, SceneWaves.Up(ms)) : Vector3.Zero), OnWaves ? Rotation.At(ms) * SceneWaves.Roll(ms) : Rotation.At(ms), Scale.At(ms), Model.At(ms), a.Animation, (ms - a.FromMs) * a.Speed, a.Repeat, Opacity.At(ms));
        }

        /// <summary>Every model it has in the scene.</summary>
        public IEnumerable<int> Models => Model.Values;

        // the state the scripts see
        public int Type { get; internal set; }
        public int Link { get; internal set; }
        internal int Variable, Translucency, HitPoints;
        internal uint Flags;
        internal bool Gone;
        /// <summary>Grows whenever what moves or plays on it is ended: what was started before must not go on.</summary>
        internal int MoveRun, PlayRun;
        /// <summary>The activity asked for in this moment (command 40), its target; the last one asked for counts.</summary>
        internal (int Activity, int Target)? Asked;
        internal bool TimerOn;
        /// <summary>What it took (activity 26) and will put down.</summary>
        internal SceneActor Holds;
        internal SceneTimerStart StartedBy;
        internal bool IsDormant => (Flags & Dormant) == Dormant;
        internal int TurnRun, TimerRun, ScheduleRun;
        // activated: the timer that shuts a door, how it stands when shut, and a lift's track
        internal int DoorTimer;
        internal bool DoorTimed;
        internal float? ShutAt;
        internal Quaternion? Shut;
        internal SceneLift Lift;
        internal int[] Slots;
    }

    /// <summary>How a floating object's picture moves: once up and down in 3 s, once round in about 12.6 s. Object units.</summary>
    internal readonly record struct SceneFloat(double FromMs, float Radius, float Height, bool Back, float Up, float Round)
    {
        public Vector3 Offset(double ms)
        {
            if (Radius == 0 && Height == 0) return Vector3.Zero;
            float t = (float)((ms - FromMs) / 3000 + Up) * (Back ? -1 : 1), a = Round + (float)(ms - FromMs) * 0.0005f * (Back ? -1 : 1);
            return new Vector3(-MathF.Sin(a) * Radius, MathF.Cos(a) * Radius, MathF.Sin(t * MathF.Tau) * Height);
        }
    }

    public enum SceneEventKind { Sound, LoopSound, StopSound, Music, StopMusic, Talk, Effect, Spell, Movie, Armor, Schedule, Other }

    /// <summary>Something of a scene that is heard or that the view does not draw: a sound, talk, an effect.</summary>
    /// <param name="Actor">The object it comes from; null for what is heard everywhere.</param>
    /// <param name="Extra">Sounds heard everywhere: the channel (0 for none of its own); music: how long it fades in or out, in ms.</param>
    public sealed record SceneEvent(int Ms, SceneEventKind Kind, SceneActor Actor, int Value, string Text, int Extra = 0)
    {
        /// <summary>For music: the link of the script that asks, since only its own piece is stopped.</summary>
        public int Link { get; init; }
    }
}
