using System;
using System.Collections.Generic;

namespace U9.Formats.Models
{
    /// <summary>
    /// Which records of anim.flx a character uses, from the tables in u9.exe. The movement controller of an NPC is
    /// NPC.FLX +0xB0 (0x4E91A0); each fills a table of 13 animation numbers, idle first and walking (or flying,
    /// swimming) second (docs/exe-research.md, "Animations").
    /// </summary>
    public static class NpcMotion
    {
        public const int Breathe = 172, Walk = 174, WalkCasual = 188, WalkDress = 705, Avatar = 20, Townsfolk = 8, Ship = 19;

        static readonly Dictionary<int, (int Idle, int Walk)> sets = new()
        {
            [0] = (172, 174), [1] = (172, 174), [2] = (342, 236), [3] = (172, 174), [4] = (361, 366), [5] = (787, 771), [6] = (505, 505),
            [7] = (774, 788), [8] = (172, 188), [9] = (237, 237), [10] = (837, 837), [11] = (807, 807), [12] = (172, 174), [13] = (766, 763),
            [14] = (856, 861), [15] = (172, 174), [17] = (925, 934), [18] = (359, 359), [20] = (172, 174), [21] = (945, 945), [22] = (890, 890),
            [23] = (359, 359), [24] = (1001, 1001), [25] = (1028, 1046), [26] = (989, 992), [27] = (1049, 1049), [28] = (1058, 1058),
            [29] = (172, 174), [30] = (1063, 1063), [31] = (172, 174), [32] = (1071, 1071), [33] = (1073, 1073), [35] = (1091, 1091),
            [36] = (1099, 1099), [37] = (1093, 1098),
        };

        /// <summary>The idle and the walking animation of a movement controller; 0 where it has none (ships) or none is known.</summary>
        public static (int Idle, int Walk) Of(int controller, bool female) =>
            controller == Townsfolk && female ? (Breathe, WalkDress) : sets.TryGetValue(controller, out var s) ? s : (0, 0);

        /// <summary>The animation of a gesture (activity 24) by its number (table 0x77F6E8); 0 past its end.</summary>
        public static int Gesture(int n) => (uint)n < (uint)gestures.Length ? gestures[n] : 0;

        static readonly int[] gestures = MakeGestures();
        static int[] MakeGestures()
        {
            var g = new List<int>();
            void Run(int from, int to, params int[] without) { for (int i = from; i <= to; i++) if (Array.IndexOf(without, i) < 0) g.Add(i); }
            Run(258, 326, 269, 300, 322, 323);
            g.AddRange(new[] { 340, 506, 581, 582, 583, 584, 703, 713, 805 });
            Run(327, 339); Run(449, 451); Run(460, 478); Run(605, 608);
            g.AddRange(new[] { 936, 937, 1084, 1112, 1113, 1113, 1117, 426 });
            return g.ToArray();
        }

        /// <summary>What goes on from a gesture by itself: the middle part of a start, the end of a middle; 0 when it ends there.</summary>
        public static int After(int animation) => animation switch
        {
            477 => 476, 476 => 478, 582 => 583, 583 => 584, 469 => 467, 467 => 468, 438 => 439, 439 => 440, 450 => 449, 449 => 451, 442 => 443, 443 => 444, _ => 0,
        };

        public enum Reach { Touch, Take, Put }
        static readonly int[][] reaches =
        {
            new[] { 508, 523, 517, 529, 520, 511, 514 },
            new[] { 533, 549, 542, 555, 545, 536, 539 },
            new[] { 558, 573, 567, 579, 570, 561, 564 },
        };
        /// <summary>The animation of touching, taking or putting down something (activities 25 to 27), by its height above the feet as a part of the body's height.</summary>
        public static int ReachFor(Reach kind, double part)
        {
            double[] limits = { 0.1, 0.2, 0.4, 0.6, 0.8, 0.95 };
            int row = 0;
            while (row < limits.Length && part >= limits[row]) row++;
            return reaches[(int)kind][row];
        }
    }
}
