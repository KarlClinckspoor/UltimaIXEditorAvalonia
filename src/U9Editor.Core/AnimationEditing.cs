using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Models;

namespace U9Editor.Core
{
    /// <summary>static/anim.flx with the animations changed in this session, which stay in memory until saved. Shared by every map's editor.</summary>
    public sealed class AnimationStore : IDisposable
    {
        readonly Dictionary<int, byte[]> changed = new();
        FlxArchive archive;
        public string Path { get; }

        public AnimationStore(string path) { Path = path; archive = FlxArchive.Open(path); }

        /// <summary>The animations changed since they were saved.</summary>
        public IReadOnlyDictionary<int, byte[]> Changed => changed;

        /// <summary>An animation's record; null for none.</summary>
        public byte[] Read(int number)
        {
            lock (changed) return changed.TryGetValue(number, out var r) ? r : number >= 0 && number < archive.Count && archive.Has(number) ? archive.Read(number) : null;
        }

        /// <summary>The record as the game came with it: from the copy kept at the first save, if there is one.</summary>
        public byte[] Original(int number)
        {
            string kept = Path + SafeFiles.Original;
            if (!File.Exists(kept)) lock (changed) return number >= 0 && number < archive.Count && archive.Has(number) ? archive.Read(number) : null;
            using var a = FlxArchive.Open(kept);
            return number >= 0 && number < a.Count && a.Has(number) ? a.Read(number) : null;
        }

        public void Set(int number, byte[] record)
        {
            if (Read(number) == null) throw new ArgumentOutOfRangeException(nameof(number), $"The game has no animation {number}.");
            lock (changed) changed[number] = record;
        }

        /// <summary>Writes the changed animations into the file, keeping it as .orig the first time.</summary>
        public void Save()
        {
            lock (changed)
            {
                if (changed.Count == 0) return;
                SafeFiles.KeepCopy(Path);
                // added to a copy that then takes the file's place: the file may be a link to another game folder's
                File.Copy(Path, Path + ".new", true);
                FlxArchive.Append(Path + ".new", changed);
                archive.Dispose();      // Windows does not replace a file that is open
                try { U9.Formats.SafeFile.Place(Path + ".new", Path); changed.Clear(); }
                finally { archive = FlxArchive.Open(Path); }
            }
        }

        public void Dispose() { lock (changed) archive.Dispose(); }
    }

    /// <summary>Small changes to an animation that need no other program. Each gives a new one; every limb has a key at every frame, as in the shipped ones.</summary>
    public static class AnimationEditing
    {
        const int Root = 1, EndValue = 999;

        static bool Holds(ModelAnimation.Event loop) => ModelAnimation.FrameMs(loop.Value) >= loop.Ms;
        static bool IsEnd(ModelAnimation.Event e) => e.Kind == 2 && e.Value == EndValue;
        /// <summary>The frame nearest to a time.</summary>
        public static int FrameAt(double ms) => (int)Math.Round(ms * 3 / 100);

        /// <summary>An event in an animation that becomes longer or shorter.</summary>
        /// <param name="was">How long it was, in milliseconds.</param>
        /// <param name="last">The last frame of the new one.</param>
        internal static ModelAnimation.Event Retimed(ModelAnimation.Event e, int was, int last, double by)
        {
            int ms = (int)Math.Round(e.Ms * by), end = ModelAnimation.FrameMs(last);
            if (e.Ms > was) return e with { Ms = Math.Max(ms, end + 1) };       // never comes in the game, and shall not now
            ms = Math.Min(end, ms);
            if (e.Kind != ModelAnimation.LoopEvent) return e with { Ms = ms };
            // exactly on a frame: an event that goes back to its own frame holds the pose, and a millisecond off it would repeat
            int at = Math.Min(last, FrameAt(ms)), back = (int)Math.Round(e.Value * by);
            if (Holds(e)) back = at;
            else if (back >= at) { at = Math.Max(1, at); back = at - 1; }
            return e with { Ms = ModelAnimation.FrameMs(at), Value = back };
        }

        /// <summary>The animation at another speed: 2 takes half as long. The events move along.</summary>
        public static ModelAnimation Speed(ModelAnimation a, double speed)
        {
            if (!(speed >= 0.1 && speed <= 10)) throw new InvalidDataException("A speed from 10 to 1000 percent.");
            if (a.FrameCount < 2) throw new InvalidDataException("This animation is a single pose.");
            int last = Math.Max(1, (int)Math.Round((a.FrameCount - 1) / speed));
            double by = last / (double)(a.FrameCount - 1);
            int end = ModelAnimation.FrameMs(last);
            var events = a.Events.Select(e => Retimed(e, a.Milliseconds, last, by));
            return a.With(Keys(a, last, i => a.Milliseconds * (double)i / last), events.ToList());
        }

        /// <summary>Only the part between two moments. What came at the end (the end itself, going back to repeat) comes at the new end.</summary>
        /// <param name="lost">How many other events were outside.</param>
        public static ModelAnimation Cut(ModelAnimation a, double fromMs, double toMs, out int lost)
        {
            int first = Math.Clamp(FrameAt(Math.Min(fromMs, toMs)), 0, a.FrameCount - 1), last = Math.Clamp(FrameAt(Math.Max(fromMs, toMs)), 0, a.FrameCount - 1);
            if (last - first < 1) throw new InvalidDataException("Nothing would be left: the two moments are the same.");
            int start = ModelAnimation.FrameMs(first), end = ModelAnimation.FrameMs(last - first), outside = 0;
            var events = new List<ModelAnimation.Event>();
            foreach (var e in a.Events)
            {
                bool loop = e.Kind == ModelAnimation.LoopEvent, stays = loop && Holds(e);
                int at = e.Ms - start;
                if ((loop || IsEnd(e)) && at > end) at = end;
                if (at < 0 || at > end) { if (e.Ms <= a.Milliseconds) outside++; continue; }
                if (loop) at = ModelAnimation.FrameMs(FrameAt(at));
                int back = stays ? FrameAt(at) : Math.Clamp(e.Value - first, 0, last - first);
                if (loop && !stays && back >= FrameAt(at)) back = 0;
                events.Add(e with { Ms = at, Value = loop ? back : e.Value });
            }
            lost = outside;
            var keys = Keys(a, last - first, i => ModelAnimation.FrameMs(first + i));
            // the root's way is counted from where the object stands, so it begins again where it began
            if (first > 0)
                keys = keys.Select(t =>
                {
                    if (t.Limb != Root || t.Keys.Length == 0 || a.At(Root, 0) is not { } began) return t;
                    var shift = began.Position - t.Keys[0].Position;
                    return t with { Keys = t.Keys.Select(k => k with { Position = k.Position + shift }).ToArray() };
                }).ToList();
            return a.With(keys, events);
        }

        static List<ModelAnimation.Track> Keys(ModelAnimation a, int last, Func<int, double> time) => a.Tracks.Select(t => t.Keys.Length == 0 ? t : t with
        {
            Keys = Enumerable.Range(0, last + 1).Select(i => a.At(t.Limb, time(i)) is var k ? new ModelAnimation.Key(ModelAnimation.FrameMs(i), k.Value.Rotation, k.Value.Position) : default).ToArray(),
        }).ToList();

        public static ModelAnimation Add(ModelAnimation a, ModelAnimation.Event e) => a.With(a.Tracks, a.Events.Append(Within(a, e)).ToList());
        public static ModelAnimation Remove(ModelAnimation a, int index) => a.With(a.Tracks, a.Events.Where((_, i) => i != index).ToList());
        public static ModelAnimation Put(ModelAnimation a, int index, ModelAnimation.Event e) => a.With(a.Tracks, a.Events.Select((was, i) => i == index ? Within(a, e) : was).ToList());

        /// <summary>After this moment it goes back to the other one and repeats; the event it had for this is replaced.</summary>
        public static ModelAnimation Repeat(ModelAnimation a, double atMs, double backMs)
        {
            int at = FrameAt(atMs), back = FrameAt(backMs);
            if (back >= at) throw new InvalidDataException("It can only go back to an earlier moment.");
            return a.With(a.Tracks, a.Events.Where(e => e.Kind != ModelAnimation.LoopEvent).Append(Within(a, new(ModelAnimation.FrameMs(at), ModelAnimation.LoopEvent, back))).ToList());
        }

        // an event after the last key never comes
        static ModelAnimation.Event Within(ModelAnimation a, ModelAnimation.Event e) => e with { Ms = Math.Clamp(e.Ms, 0, a.Milliseconds) };
    }

    public sealed partial class MapEditor
    {
        /// <summary>The game's animations, for changing them; null when the game has none.</summary>
        public AnimationStore Animations { get; set; }

        /// <summary>An animation changed (its number), by an edit, undo or redo.</summary>
        public event Action<int> AnimationEdited;

        long animationsSavedAt;
        long AnimationsTop => TopTouching(s => s.Animation != null);
        public bool AnimationsChanged => AnimationsTop != animationsSavedAt;

        /// <summary>Puts a record in place of an animation; one undo step, written with the maps. False when it is the same already.</summary>
        public bool ChangeAnimation(int number, byte[] record, string what)
        {
            if (Animations == null) throw new InvalidOperationException("This game folder has no anim.flx.");
            var before = Animations.Read(number) ?? throw new InvalidOperationException($"The game has no animation {number}.");
            if (SameBytes(before, record)) return false;
            PutAnimation(number, record);
            undo.Add(new Step { Description = $"{what} animation {number}", Animation = (number, before, record) });
            redo.Clear();
            return true;
        }

        void PutAnimation(int number, byte[] record)
        {
            Animations.Set(number, record);
            AnimationEdited?.Invoke(number);
        }
    }
}
