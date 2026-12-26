using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace U9Editor.Core
{
    /// <summary>One step of a talk: a line someone says, or (Line 0) an NPC's script that runs before the next line.</summary>
    /// <param name="Speaker">The NPC who says it; for a script the NPC whose script runs.</param>
    /// <param name="Remark">Said beside the scene; without it the talk takes the camera and the player's controls.</param>
    /// <param name="Seconds">How long the line stands when it has no voice.</param>
    /// <param name="Script">0, 1 OO; 2, 3 SF.</param>
    public readonly record struct TalkStep(int Line, int Speaker, bool Remark, int Seconds, int Script);

    /// <summary>What an NPC says when a script uses it with a number (command 30).</summary>
    /// <param name="Varies">What is said depends on the state of the game; these are the longest of the ways it can go.</param>
    /// <param name="AsksPlayer">It ends with replies to choose from.</param>
    public sealed record SceneTalk(int Npc, int Number, bool Varies, bool AsksPlayer, IReadOnlyList<TalkStep> Steps)
    {
        /// <summary>The voice that speaks when a script uses the trigger itself (A = 0xD7).</summary>
        public const int Hawkwind = 0xD7;

        /// <summary>
        /// The talk of (npc, number), or null. The conversations are compiled into u9.exe; Data/talk.tsv holds the numbers of
        /// their lines, for each number the shipped scripts use, worked out by following that code (docs/exe-research.md, "Talk
        /// that scripts start"): npc, number, 1 when it varies, how it ends, then the steps: line:speaker:remark:seconds, or
        /// s npc:script. Every line's speaker is the one its voice clip is named after.
        /// </summary>
        public static SceneTalk Of(int npc, int number) => all.Value.GetValueOrDefault((npc, number));
        public static IEnumerable<SceneTalk> All => all.Value.Values;

        static readonly Lazy<Dictionary<(int, int), SceneTalk>> all = new(Load);

        static Dictionary<(int, int), SceneTalk> Load()
        {
            var d = new Dictionary<(int, int), SceneTalk>();
            using var s = typeof(SceneTalk).Assembly.GetManifestResourceStream("talk.tsv") ?? throw new InvalidOperationException("talk.tsv is not in the program");
            using var r = new StreamReader(s);
            static int N(string t) => int.Parse(t, CultureInfo.InvariantCulture);
            while (r.ReadLine() is string line)
            {
                var c = line.Split('\t');
                if (c.Length < 5) continue;
                var steps = new List<TalkStep>();
                foreach (var item in c[4].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = item.TrimStart('s').Split(':');
                    steps.Add(item[0] == 's' ? new TalkStep(0, N(p[0]), true, 0, N(p[1])) : new TalkStep(N(p[0]), N(p[1]), p[2] == "1", N(p[3]), 0));
                }
                d[(N(c[0]), N(c[1]))] = new SceneTalk(N(c[0]), N(c[1]), c[2] == "1", c[3] == "replies", steps);
            }
            return d;
        }
    }

    /// <summary>A line said in a scene: who says it, and from when to when.</summary>
    public sealed class SceneLine
    {
        public int Line { get; init; }
        public int Speaker { get; init; }
        /// <summary>Who says it, when they are on the map.</summary>
        public SceneActor Actor { get; init; }
        public int StartMs { get; init; }
        public int EndMs { get; internal set; }
        public bool Varies { get; init; }
    }
}
