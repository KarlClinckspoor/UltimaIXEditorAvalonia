using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace U9.Formats.Models
{
    /// <summary>
    /// A record of static/anim.flx: how the limbs of a model turn over time.
    /// <para>+0x00 u32 number (its record), +4 u32 first and +8 u32 last frame, +0xC u32 frame count, +0x10 u32 frames a
    /// second (30), +0x14 u32 ms a frame (33), then the source file's name (u32 length, bytes), a list of limb ids (u32
    /// count, u32 each, with leftover values at its end) and the tracks (u32 count): u32 limb id, name (u32 length,
    /// bytes), u32 key count, keys of 44 bytes (i32 time in ms, quaternion w x y z, position, scale (always 1)). Last the
    /// events (u32 count, 12 bytes each): i32 time in ms, i32 kind, i32 value.</para>
    /// <para>The limb ids are those of the submeshes of sappear.flx (1 BIP01, 2 PELVIS ... 24 RIGHT_HAND). The game takes
    /// only the rotation of a key; a limb keeps the place its model gives it, but for the hips, which take the key's
    /// position too, and the root, whose way from its place in the model moves the whole object (u9.exe 0x55A8B0).
    /// For 197 animations u9.exe has a table (0x411020) that leaves out this way on single axes.</para>
    /// </summary>
    public sealed class ModelAnimation
    {
        public readonly record struct Key(int Ms, Quaternion Rotation, Vector3 Position);
        /// <summary>Kinds: 1 go back to frame Value (a loop), 2 contact, 3 a sound, 4 a footstep; 8 does nothing in the game.</summary>
        public readonly record struct Event(int Ms, int Kind, int Value);
        public sealed record Track(int Limb, string Name, Key[] Keys);

        public const int LoopEvent = 1;
        public const int Pelvis = 2;

        public int Number { get; private init; }
        /// <summary>The name of the file it was made from, without folders and ending.</summary>
        public string Name { get; private init; }
        /// <summary>The body it was made for, from the folder of that file: humanoid, wolf, dragon; "" when it is not told.</summary>
        public string Kind { get; private init; }
        public IReadOnlyList<Track> Tracks { get; private init; }
        public IReadOnlyList<Event> Events { get; private init; }
        public int FrameCount { get; private init; }
        /// <summary>From the first key to the end.</summary>
        public int Milliseconds { get; private init; }
        readonly Dictionary<int, Track> byLimb = new();

        public static ModelAnimation Read(byte[] r)
        {
            int at = 0;
            int Int() { Need(4); int v = BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at)); at += 4; return v; }
            void Need(long n) { if (n < 0 || at + n > r.Length) throw new InvalidDataException("The animation is cut short"); }
            int Count(int size) { int n = Int(); if (n < 0) throw new InvalidDataException("The animation has a negative count"); Need((long)n * size); return n; }
            string Text() { int n = Count(1); var s = Encoding.Latin1.GetString(r, at, n).TrimEnd('\0'); at += n; return s; }
            float F(int o) => BinaryPrimitives.ReadSingleLittleEndian(r.AsSpan(o));

            if (r == null) throw new InvalidDataException("No animation");
            int number = Int();
            at += 8;
            int frames = Int();
            at += 8;
            string path = Text();
            int ids = Count(4);       // reads on in the record, so not inside the sum
            at += 4 * ids;
            var tracks = new List<Track>();
            int n = Count(12), end = 0;
            for (int i = 0; i < n; i++)
            {
                int limb = Int();
                string name = Text();
                var keys = new Key[Count(44)];
                for (int k = 0; k < keys.Length; k++, at += 44)
                    keys[k] = new Key(BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at)), new Quaternion(F(at + 8), F(at + 12), F(at + 16), F(at + 4)),
                                      new Vector3(F(at + 20), F(at + 24), F(at + 28)));
                if (keys.Length > 0) end = Math.Max(end, keys[^1].Ms);
                tracks.Add(new Track(limb, name, keys));
            }
            var events = new Event[Count(12)];
            for (int i = 0; i < events.Length; i++) events[i] = new Event(Int(), Int(), Int());
            string file = path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            int dot = file.LastIndexOf('.');
            var folders = path.Split('\\', '/');
            int motions = Array.FindIndex(folders, f => f.Equals("Motions", StringComparison.OrdinalIgnoreCase));
            string kind = motions >= 0 && motions + 2 < folders.Length ? folders[motions + 1].ToLowerInvariant() : "";
            var a = new ModelAnimation { Number = number, Kind = kind, Name = dot > 0 ? file.Substring(0, dot) : file, Tracks = tracks, Events = events, FrameCount = frames, Milliseconds = end };
            foreach (var t in tracks) a.byLimb.TryAdd(t.Limb, t);
            return a;
        }

        public bool Moves(int limb) => byLimb.TryGetValue(limb, out var t) && t.Keys.Length > 0;

        /// <summary>A limb's rotation and position at a time (held before the first and after the last key); null when it has no keys.</summary>
        public (Quaternion Rotation, Vector3 Position)? At(int limb, double ms)
        {
            if (!byLimb.TryGetValue(limb, out var t) || t.Keys.Length == 0) return null;
            var k = t.Keys;
            if (ms <= k[0].Ms) return (k[0].Rotation, k[0].Position);
            if (ms >= k[^1].Ms) return (k[^1].Rotation, k[^1].Position);
            int lo = 0, hi = k.Length - 1;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (k[m].Ms <= ms) lo = m; else hi = m; }
            float f = k[hi].Ms == k[lo].Ms ? 1 : (float)((ms - k[lo].Ms) / (k[hi].Ms - k[lo].Ms));
            return (Quaternion.Slerp(k[lo].Rotation, k[hi].Rotation, f), Vector3.Lerp(k[lo].Position, k[hi].Position, f));
        }

        /// <summary>The loop event: where it is and the time it goes back to; null for an animation that plays once.</summary>
        public (int AtMs, int BackMs)? Loop
        {
            get
            {
                foreach (var e in Events)
                    if (e.Kind == LoopEvent && e.Value * 100 / 3 < e.Ms) return (e.Ms, e.Value * 100 / 3);
                return null;
            }
        }

        /// <summary>The event that says it has ended (kind 2, value 999); its last key when it has none.</summary>
        public int EndMs { get { foreach (var e in Events) if (e.Kind == 2 && e.Value == 999) return e.Ms; return Milliseconds; } }

        /// <summary>How fast it carries its object forward, in object units a second at full size: the root's way over the loop (or the whole).</summary>
        public double ForwardSpeed
        {
            get
            {
                int to = Milliseconds, from = 0;
                if (Loop is { } l) (to, from) = l;
                if (to <= from || At(1, from) is not { } a || At(1, to) is not { } b) return 0;
                return Math.Abs(b.Position.Y - a.Position.Y) * 1000.0 / (to - from);
            }
        }

        /// <summary>The time inside the animation after playing it for so long: loops where it has a loop event (or, when asked, at its end), else stays on its last frame.</summary>
        public double Wrap(double ms, bool loopAlways = false)
        {
            int at = Milliseconds, back = 0;
            if (Loop is { } l) (at, back) = l;
            else if (!loopAlways) return Math.Min(ms, Milliseconds);
            if (ms < at || at <= back) return Math.Min(ms, at);
            return back + (ms - at) % (at - back);
        }
    }
}
