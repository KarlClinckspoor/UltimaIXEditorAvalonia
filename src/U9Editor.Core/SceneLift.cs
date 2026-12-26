using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace U9Editor.Core
{
    /// <summary>
    /// A lift on its track: a smooth curve through markers whose links count up, turning as the markers are turned
    /// (docs/exe-research.md, "Activated objects"). Worked out frame by frame, as the game does it.
    /// </summary>
    public sealed class SceneLift
    {
        /// <summary>How far off its markers can be, in object units.</summary>
        public const int Reach = 0xF00;
        const double FrameMs = 33;

        /// <summary>Object units a second.</summary>
        public float Speed = 70;
        /// <summary>At the end of the track: 0 it stops, 1 it turns back, 2 it starts again.</summary>
        public int Mode = 1;
        /// <summary>1 forward, -1 back.</summary>
        public float Way = 1;
        public bool Runs;
        public bool HasTrack => points != null;

        int first;
        Vector3[] points;
        float[] along;              // the length of the track up to each point
        float[] markersAlong;
        Quaternion[] rotations;
        SceneActor firstMarker, lastMarker;
        float distance;
        bool coming;                // it is off its track and goes there

        // what was worked out from the last order on
        readonly record struct Moment(Vector3 Position, Quaternion Rotation, float Distance, float Way, bool Coming, bool Runs);
        List<Moment> moments = new();
        double began;

        /// <summary>When it comes to an end of its track, and the marker there, whose script then runs.</summary>
        public List<(double Ms, SceneActor Marker)> Ends { get; } = new();
        public double? StopsAt { get; private set; }

        /// <summary>Lays the track through the markers from a link on; false when there are fewer than two.</summary>
        public bool Take(int link, Vector3 at, List<(SceneActor Marker, Vector3 At, Quaternion Rotation)> near)
        {
            if (link == 0) return false;
            if (HasTrack && first == link) return true;
            points = null;
            var track = new List<(SceneActor Marker, Vector3 At, Quaternion Rotation)>();
            while (true)
            {
                var here = near.Where(m => m.Marker.Link == link + track.Count).ToList();
                // two markers with one link end the track, and the game leaves out the one before them as well
                if (here.Count > 1 && track.Count > 0) track.RemoveAt(track.Count - 1);
                if (here.Count != 1) break;
                track.Add(here[0]);
            }
            if (track.Count < 2) return false;
            first = link;
            (firstMarker, lastMarker) = (track[0].Marker, track[^1].Marker);

            float longest = 0;
            for (int i = 1; i < track.Count; i++) longest = Math.Max(longest, Vector3.Distance(track[i - 1].At, track[i].At));
            var control = new List<Vector3> { track[0].At };
            for (int i = 1; i < track.Count - 1; i++) { control.Add(track[i].At); control.Add(track[i].At); }
            control.Add(track[^1].At);
            points = Curve(control, Math.Max(2, (int)MathF.Ceiling(longest / 32) * track.Count));
            along = new float[points.Length];
            for (int i = 1; i < points.Length; i++) along[i] = along[i - 1] + Vector3.Distance(points[i - 1], points[i]);

            markersAlong = track.Select(m => along[Nearest(m.At)]).ToArray();
            rotations = track.Select(m => m.Rotation).ToArray();
            distance = Closest(at);
            coming = false;
            return true;
        }

        /// <summary>How far along the track the place on it is that is closest to a point.</summary>
        float Closest(Vector3 p)
        {
            int n = Nearest(p);
            float best = Vector3.DistanceSquared(points[n], p), found = along[n];
            for (int i = Math.Max(1, n); i <= Math.Min(points.Length - 1, n + 1); i++)
            {
                var way = points[i] - points[i - 1];
                if (way.LengthSquared() < 1e-6f) continue;
                float t = Math.Clamp(Vector3.Dot(p - points[i - 1], way) / way.LengthSquared(), 0, 1), d = Vector3.DistanceSquared(points[i - 1] + way * t, p);
                if (d < best) (best, found) = (d, along[i - 1] + t * (along[i] - along[i - 1]));
            }
            return found;
        }

        int Nearest(Vector3 p)
        {
            int best = 0;
            for (int i = 1; i < points.Length; i++) if (Vector3.DistanceSquared(points[i], p) < Vector3.DistanceSquared(points[best], p)) best = i;
            return best;
        }

        /// <summary>One Bezier curve over all its control points, as many points along it as asked for.</summary>
        public static Vector3[] Curve(IReadOnlyList<Vector3> control, int count)
        {
            var curve = new Vector3[count];
            var p = new Vector3[control.Count];
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                for (int k = 0; k < p.Length; k++) p[k] = control[k];
                for (int n = p.Length - 1; n > 0; n--) for (int k = 0; k < n; k++) p[k] = Vector3.Lerp(p[k], p[k + 1], t);
                curve[i] = p[0];
            }
            return curve;
        }

        (Vector3, Quaternion) Pose()
        {
            int i = Array.FindIndex(along, d => d >= distance);
            var at = i < 0 ? points[^1] : i == 0 || along[i] <= along[i - 1] ? points[i] : Vector3.Lerp(points[i - 1], points[i], (distance - along[i - 1]) / (along[i] - along[i - 1]));
            int m = Array.FindIndex(markersAlong, d => d >= distance);
            var turn = m < 0 ? rotations[^1] : m == 0 || markersAlong[m] <= markersAlong[m - 1] ? rotations[m]
                : Quaternion.Slerp(rotations[m - 1], rotations[m], (distance - markersAlong[m - 1]) / (markersAlong[m] - markersAlong[m - 1]));
            return (at, turn);
        }

        /// <summary>Works out where it is from a moment until another; gives that by the part of this time that is over.</summary>
        public Func<double, (Vector3 Position, Quaternion Rotation)> Go(double start, double end, Vector3 position, Quaternion rotation)
        {
            began = start;
            moments = new();                // the earlier ones still say where it was before this order
            Ends.Clear();
            StopsAt = null;
            moments.Add(new Moment(position, rotation, distance, Way, coming, true));
            var goal = position;
            for (int n = 1; began + (n - 1) * FrameMs < end; n++)
            {
                if (Runs)
                {
                    float step = Speed * (float)FrameMs / 1000;
                    if (!coming)
                    {
                        bool ended = Advance(step, began + n * FrameMs);
                        (var at, rotation) = Pose();
                        if (ended && Mode == 0) { Runs = false; StopsAt = began + n * FrameMs; }
                        if (Off(at - position)) (goal, coming, rotation) = (at, true, moments[^1].Rotation);
                        else position = at;
                    }
                    else if (!Off(goal - position)) { coming = false; position = goal; }
                    if (coming)
                    {
                        var d = goal - position;
                        position += new Vector3(Math.Clamp(d.X, -step, step), Math.Clamp(d.Y, -step, step), Math.Clamp(d.Z, -step, step));
                    }
                }
                moments.Add(new Moment(position, rotation, distance, Way, coming, Runs));
                if (!Runs) break;
            }
            Runs = true;
            var all = moments;
            return part => Between(all, part * (end - start) / FrameMs);
        }

        static bool Off(Vector3 d) => new Vector2(d.X, d.Y).Length() > 16 || Math.Abs(d.Z) > 24;

        /// <summary>Whether it came to an end of the track.</summary>
        bool Advance(float step, double ms)
        {
            distance += Way * step;
            float whole = along[^1];
            if (distance < 0)
            {
                Ends.Add((ms, firstMarker));
                if (Mode == 1) Way = 1;
                distance = Mode == 2 ? Math.Max(0, whole - 1) : 0;
                return true;
            }
            if (distance <= whole) return false;
            Ends.Add((ms, lastMarker));
            if (Mode == 1) Way = -1;
            distance = Mode == 2 ? 0 : Math.Max(0, whole - 1);
            return true;
        }

        /// <summary>Takes the state it has at a moment, for the next order.</summary>
        public void Stand(double ms)
        {
            if (moments.Count == 0) return;
            var m = moments[Math.Clamp((int)((ms - began) / FrameMs + 0.001), 0, moments.Count - 1)];
            (distance, Way, coming, Runs) = (m.Distance, m.Way, m.Coming, m.Runs && Runs);
            moments = new();
        }

        static (Vector3 Position, Quaternion Rotation) Between(List<Moment> moments, double at)
        {
            int i = (int)Math.Min(at, moments.Count - 1);
            if (i >= moments.Count - 1) return (moments[^1].Position, moments[^1].Rotation);
            return (Vector3.Lerp(moments[i].Position, moments[i + 1].Position, (float)(at - i)), Quaternion.Slerp(moments[i].Rotation, moments[i + 1].Rotation, (float)(at - i)));
        }
    }
}
