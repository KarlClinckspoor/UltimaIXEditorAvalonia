using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;

namespace U9Editor.Core
{
    /// <summary>What the list of animations says of one, and what tells which models it is made for.</summary>
    /// <param name="Kind">The body it was made for (humanoid, wolf, dragon), from the folder of its source file.</param>
    /// <param name="Bones">The limbs it moves, each with its place on the limb it hangs on.</param>
    public sealed record AnimationEntry(int Number, string Name, string Kind, int Milliseconds, bool Loops, IReadOnlyDictionary<int, Vector3> Bones)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Number,4}  {Name}  {Milliseconds / 1000.0:0.0} s{(Loops ? ", loops" : "")}");

        /// <summary>
        /// Whether a model with these limbs is built like the body the animation was made for: most of the animated limbs are
        /// there and as long. Of the shipped models with a body each fits its own kind, and those that walk like people one another.
        /// </summary>
        public bool Suits(IReadOnlyDictionary<int, Vector3> limbs)
        {
            if (limbs == null || Bones.Count == 0) return false;
            int shared = 0, compared = 0;
            float apart = 0, length = 0;
            foreach (var (limb, place) in Bones)
            {
                if (!limbs.TryGetValue(limb, out var own)) continue;
                shared++;
                if (limb is 1 or ModelAnimation.Pelvis) continue;      // these two are moved
                compared++;
                apart += Vector3.Distance(own, place);
                length += own.Length();
            }
            return compared > 0 && shared >= 0.6 * Bones.Count && apart < 0.35 * Math.Max(1e-3f, length);
        }
    }

    /// <summary>The animations of static/anim.flx for the object viewer.</summary>
    public static class AnimationList
    {
        /// <summary>Reads all of them (about 60 MB); one that cannot be read is left out.</summary>
        public static List<AnimationEntry> Read(string file)
        {
            var list = new List<AnimationEntry>();
            using var flx = FlxArchive.Open(file);
            foreach (int i in flx.UsedIndices())
                try
                {
                    var a = ModelAnimation.Read(flx.Read(i));
                    list.Add(EntryOf(i, a));
                }
                catch (InvalidDataException) { }
            return list;
        }

        public static AnimationEntry EntryOf(int number, ModelAnimation a) =>
            new(number, a.Name, a.Kind, a.EndMs, a.Loop != null, a.Tracks.Where(t => t.Keys.Length > 0).GroupBy(t => t.Limb).ToDictionary(g => g.Key, g => g.First().Keys[0].Position));

        /// <summary>What an event of an animation does in the game (u9.exe 0x4BAD10 for people); null for one that does nothing.</summary>
        public static string Say(ModelAnimation.Event e) => e.Kind switch
        {
            ModelAnimation.LoopEvent => e.Value * 100 / 3 < e.Ms ? string.Create(CultureInfo.InvariantCulture, $"back to {e.Value / 30.0:0.00} s") : "stays as it is",
            2 => e.Value switch
            {
                999 => "the end", 998 => null, 997 => "weapon trail on", 996 => "weapon trail off", 995 => "blood trail off", 994 => "sound of the swing",
                255 => "weapon to the hand or away", 254 => "arrow taken", 253 => "arrow shot", _ => $"blow or touch ({e.Value})",
            },
            3 => $"sound {e.Value}",
            4 => $"footstep ({e.Value})",
            _ => null,
        };

        /// <summary>How far the root has carried the object from where the model stands, in object units; zero without a root track.</summary>
        public static Vector3 Way(ModelAnimation a, byte[] model, double ms) =>
            a?.At(1, ms) is { } root && SappearModel.LimbPlaces(model).TryGetValue(1, out var stands) ? root.Position - stands : Vector3.Zero;

        /// <summary>The box a model takes up over a whole animation, so that the picture keeps still while it plays.</summary>
        public static (Vector3 Low, Vector3 High)? Box(byte[] model, int lod, ModelAnimation a, bool travels)
        {
            var low = new Vector3(float.MaxValue); var high = new Vector3(float.MinValue);
            const int Steps = 12;
            for (int i = 0; i <= Steps; i++)
            {
                double ms = a.EndMs * (double)i / Steps;
                var way = travels ? Way(a, model, ms) : Vector3.Zero;
                foreach (var t in SappearModel.Triangles(model, lod, a, ms))
                {
                    if (t.Invisible) continue;
                    low = Vector3.Min(low, Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2)) + way);
                    high = Vector3.Max(high, Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2)) + way);
                }
            }
            return low.X > high.X ? null : (low, high);
        }
    }
}
