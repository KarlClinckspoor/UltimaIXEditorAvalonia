using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    /// <summary>What a jump and a run between two places come to, in words.</summary>
    public static class MoveReport
    {
        static string N(float v) => MathF.Round(v).ToString("0", CultureInfo.InvariantCulture);
        static string Where(Vector3 p) => string.Create(CultureInfo.InvariantCulture, $"{p.X / 128:0.0}, {p.Y / 128:0.0}");

        public static string Needs(Vector3 from, Vector3 to)
        {
            float up = to.Z - from.Z;
            return $"{N(Vector2.Distance(new(from.X, from.Y), new(to.X, to.Y)))} units across" + (MathF.Abs(up) < 1 ? ", level" : $", {N(MathF.Abs(up))} {(up > 0 ? "up" : "down")}");
        }

        /// <summary>Whether a jump gets there, and if not, why.</summary>
        public static string Of(JumpPlan j)
        {
            if (j.End == JumpEnd.NoJump) return "no jump: something is in the way at once";
            string what = j.End switch
            {
                JumpEnd.Slides => "slides back down, too steep to stand on",
                JumpEnd.Falls => "falls",
                JumpEnd.Water => "lands in the water",
                _ => "lands",
            };
            if (j.Arrives) return "gets there";
            bool across = j.Missing > AvatarMoves.Near, up = MathF.Abs(j.Rise) > AvatarMoves.Near;
            string level = $"{N(MathF.Abs(j.Rise))}{(across ? "" : " units")} {(j.Rise > 0 ? "below" : "above")} the aim";
            string near = across ? $"{N(j.Missing)} units short" + (up ? " and " + level : "") : up ? level : "there";
            string why = j.Blocked ? "something is in the way: " : j.Cut ? "out of reach: " : "";
            return $"{why}{what} {near}";
        }

        public static string Of(WayTrouble t) => t switch
        {
            WayTrouble.StepTooHigh => "a wall or a step too high",
            WayTrouble.TooSteep => "too steep to climb",
            WayTrouble.Slide => "so steep that the Avatar slides",
            WayTrouble.Fall => "a drop: the Avatar falls",
            WayTrouble.DeepWater => "water so deep that the Avatar swims",
            _ => "no ground",
        };

        public static string Time(double seconds) => seconds < 60 ? seconds.ToString(seconds < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " s"
            : $"{(int)Math.Round(seconds) / 60} min {(int)Math.Round(seconds) % 60} s";

        /// <summary>The run's length and time.</summary>
        public static string Of(RunPlan r) => $"{Time(r.Seconds)} for {N(r.Length)} units along the ground"
            + (MathF.Abs(r.Rise) > AvatarMoves.Near ? $", but it ends {N(MathF.Abs(r.Rise))} units {(r.Rise > 0 ? "below" : "above")} the aim" : "");

        /// <summary>What is in the way of a run, one line each, at most so many.</summary>
        public static List<string> Troubles(RunPlan r, int most)
        {
            var lines = r.Troubles.Take(most).Select(t => $"{Of(t.What)} at {Where(t.At)}").ToList();
            if (r.Troubles.Count > most) lines.Add($"and {r.Troubles.Count - most} more");
            return lines;
        }
    }
}
