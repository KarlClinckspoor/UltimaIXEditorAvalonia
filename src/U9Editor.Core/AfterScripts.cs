using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>How a script leaves an object: where, how turned and how large (1 for full size), with which model, and whether it is seen at all.</summary>
    /// <param name="Source">The object on the map; of a copy the script made, its pattern.</param>
    public sealed record AfterState(MapObject Source, bool IsCopy, bool Shown, Vector3 Position, Quaternion Rotation, Vector3 Scale, int Model, float Opacity);

    /// <summary>
    /// What a map looks like after a script of an object has run: a lever's, a trigger zone's. Worked out as a scene is, from the map as it
    /// is now; nothing on the map changes. Characters are left out: their day goes on.
    /// </summary>
    public sealed class AfterScripts
    {
        /// <summary>How long a script and what it starts are followed.</summary>
        public const int LongestMs = 120_000;

        public MapObject Starter { get; private init; }
        public int Script { get; private init; }
        public IReadOnlyList<AfterState> Changed { get; private init; }
        /// <summary>It never comes to rest, as a timer that starts itself again: this is one moment of it.</summary>
        public bool GoesOn { get; private init; }
        /// <summary>Tests that depend on a running game, such as on story flags, and were taken as in a new one.</summary>
        public int Guesses { get; private init; }

        public static AfterScripts Of(MapObject starter, int script, SceneWorld world)
        {
            var run = SceneRun.Of(starter, script, world, LongestMs);
            var changed = new List<AfterState>();
            double rest = 0;
            foreach (var a in run.Actors)
            {
                if (!a.Touched && !a.IsCopy || a.IsNpc || a.IsAvatar) continue;
                double at = new[] { a.Shown.SettledAt, a.Position.SettledAt, a.Rotation.SettledAt, a.Scale.SettledAt, a.Model.SettledAt, a.Opacity.SettledAt }.Max();
                rest = Math.Max(rest, at);
                var end = new AfterState(a.Source, a.IsCopy, a.Shown.At(at), a.Position.At(at), a.Rotation.At(at), a.Scale.At(at), a.Model.At(at), a.Opacity.At(at));
                if (a.IsCopy ? end.Shown : Differs(a, end)) changed.Add(end);
            }
            return new AfterScripts { Starter = starter, Script = script, Changed = changed, Guesses = run.Guesses, GoesOn = run.GoesOn && rest > LongestMs / 2 };
        }

        static bool Differs(SceneActor a, AfterState e) =>
            a.Shown.Initial != e.Shown || e.Shown && (Vector3.Distance(a.Position.Initial, e.Position) > 1 || MathF.Abs(Quaternion.Dot(a.Rotation.Initial, e.Rotation)) < 0.99999f
            || Vector3.Distance(a.Scale.Initial, e.Scale) > 0.005f || a.Model.Initial != e.Model || MathF.Abs(a.Opacity.Initial - e.Opacity) > 0.01f);

        /// <summary>The scripts an object has: 0 and 1 its OO Trigger scripts, 2 and 3 its SF Trigger scripts.</summary>
        public static List<int> ScriptsOf(MapObject o, SceneWorld world)
        {
            if (o.Removed || o.Map == null || o.Map.Kind != ObjectFileKind.Nonfixed) return new();
            var slots = Cutscenes.ScriptSlots(o);
            return Enumerable.Range(0, 4).Where(k => slots[k] > 0 && world.Scripts.IsUsed(slots[k])).ToList();
        }

        /// <summary>The first script, nearest first, that leaves an object otherwise than it is; null when none of those near does.</summary>
        /// <param name="most">How many scripts to try.</param>
        public static AfterScripts ThatChanges(MapObject o, SceneWorld world, int most = 300)
        {
            static double Far(MapObject a, MapObject b) => Math.Sqrt(Math.Pow(a.MapX - b.MapX, 2) + Math.Pow(a.MapY - b.MapY, 2));
            foreach (var s in world.Objects.Objects.Where(s => !s.Removed && s != o && s.Link != 0).SelectMany(s => ScriptsOf(s, world).Select(k => (Object: s, Script: k)))
                         .OrderBy(s => Far(s.Object, o)).Take(most))
                if (Of(s.Object, s.Script, world) is { } a && a.Changed.Any(c => c.Source == o && !c.IsCopy)) return a;
            return null;
        }
    }
}
