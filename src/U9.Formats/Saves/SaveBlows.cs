using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Models;

namespace U9.Formats.Saves
{
    public sealed partial class SavedGame
    {
        const int AnimationType = 0x62, AvatarAnimationType = 0xD5, TrackCount = 5;     // everybody else's, the Avatar's own

        /// <summary>
        /// Gives an animation of static/anim.flx, null when there is none. Without it a blow about to land
        /// (<see cref="SaveFault.Blow"/>) is not looked for: only the animation says when that is.
        /// </summary>
        public Func<int, ModelAnimation> Animations { get; set; }

        /// <summary>
        /// The playing animations of everybody, as (start of the track, its animation). A track is a version (1.0), the number
        /// or -1, speed, time, time looked at last, and 80 bytes more; five are behind each controller's own numbers.
        /// </summary>
        IEnumerable<(int At, int Animation)[]> Tracks()
        {
            for (int at = processes; at + 8 + BaseSize + 400 < characters2; at++)
            {
                if (I32(at) is not (AnimationType or AvatarAnimationType) || F32(at + 4) != 1.2f || !IsProcessPart(at + 8)) continue;
                int t = EndOfProcessPart(at + 8) + 4 + 12 + 1 + 1 + 4 + 12 + 12 + 1 + 132 + 132 + 12 + 1 + 1 + 4 + 4 + 4;
                bool good = true;
                for (int k = 0; k < 2 && good; k++)         // two lists of bones
                {
                    good = t + 4 <= characters2 && I32(t) is >= 0 and <= 200;
                    if (good) t += 4 + 4 * I32(t);
                }
                var l = new List<(int, int)>();
                for (int k = 0; k < TrackCount && good; k++)
                {
                    good = t + 101 <= characters2 && F32(t) == 1f && I32(t + 4) >= -1;
                    if (!good) break;
                    l.Add((t, I32(t + 4)));
                    t += I32(t + 4) == -1 ? 8 : 101;
                }
                if (good) yield return l.ToArray();
            }
        }

        /// <summary>Events that are no blow: trails, drawing and sheathing (253 to 255) and what tells the end (994 to 999).</summary>
        static bool Strikes(ModelAnimation.Event e) => e.Kind == 2 && e.Value is not (>= 253 and <= 255) and not (>= 994 and <= 999);

        /// <summary>
        /// Who is told about an animation's events, as a number at 53 of its track: 13 the fighting code. Others wait for
        /// events that are no blows: 0x18 a spell, 0x12 a conversation; 0 nobody.
        /// </summary>
        const int BlowListener = 13;

        /// <summary>One picture at 10 a second. Measured at 30 a second: a blow 30 ms ahead crashes the game, one 50 ms ahead does not.</summary>
        const int FirstPicture = 100;

        /// <summary>
        /// The tracks with a blow that can land in the first picture after loading, and the time behind it. What the game
        /// keeps about blows is not made yet then, and it crashes (0x4F5780).
        /// </summary>
        List<(int At, int Behind)> Blows()
        {
            var l = new List<(int, int)>();
            if (Animations == null) return l;
            foreach (var tracks in Tracks())
                foreach (var (at, number) in tracks)
                {
                    if (number < 0 || I32(at + 53) != BlowListener) continue;
                    int time = I32(at + 12), last = I32(at + 16);
                    var next = Animations(number)?.Events.Where(e => e.Kind == 2 && e.Ms >= last && e.Ms <= time + FirstPicture).OrderBy(e => e.Ms);
                    var hits = next?.TakeWhile(Strikes).ToList();           // not past an end somebody waits for
                    if (hits is { Count: > 0 }) l.Add((at, Math.Max(time, hits.Max(e => e.Ms) + 1)));
                }
            return l;
        }

        /// <summary>Those blows miss: the animations go on right behind them.</summary>
        void SkipBlows()
        {
            // again while the next blow of the same attack is as near
            for (var l = Blows(); l.Count > 0; l = Blows())
                foreach (var (at, behind) in l)
                {
                    Put(at + 12, behind);
                    Put(at + 16, behind + 1);
                }
        }
    }
}
