using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// What the view shows of a scene at a moment. Objects a script moves, hides or turns keep the instance they are drawn
    /// with and only its placement changes; characters, copies and what gets another model are drawn on their own, characters
    /// with their limbs as the animation has them. Nothing here changes the map.
    /// </summary>
    public sealed class SceneStage
    {
        /// <summary>Characters further from the camera's target than this (in points) do not move their limbs.</summary>
        const float PosedWithin = 45;
        const int MostPosed = 48;

        readonly ModelScene models;
        readonly MapSpace space;
        readonly Func<int, ModelAnimation> animation;
        readonly List<(SceneActor Actor, SceneObject Object)> placed = new(), alone = new();
        readonly Dictionary<SceneObject, Matrix4x4?> last = new();
        readonly Dictionary<int, float[]> still = new();

        public SceneRun Run { get; }
        /// <summary>Objects that are not seen in the game: markers, zones, what is still concealed.</summary>
        public List<SceneObject> Unseen { get; } = new();
        /// <summary>Everything whose instance the scene may change; to be put back when it is over.</summary>
        public IEnumerable<SceneObject> Changed => Unseen.Concat(last.Keys);

        public SceneStage(SceneRun run, SceneObjects objects, ModelScene models, MapSpace space, Func<int, ModelAnimation> animation)
        {
            Run = run;
            this.models = models;
            this.space = space;
            this.animation = animation;
            foreach (var a in run.Actors)
            {
                var so = a.IsCopy || a.Source == null ? null : objects.Of(a.Source);
                if (a.Touched && !a.IsNpc && so != null && !a.Model.Changes) placed.Add((a, so));
                else if (a.IsNpc && (a.Touched || !a.IsAvatar) || a.IsCopy || a.Touched) alone.Add((a, so));
                else if (so != null && (!a.Shown.Initial || so.Source.Type == CameraPoint.Type)) Unseen.Add(so);
            }
            // their textures go to the graphics card before the scene starts
            foreach (int m in alone.SelectMany(x => x.Actor.Models).Distinct()) Still(m);
        }

        float[] Still(int model) => still.TryGetValue(model, out var v) ? v : still[model] = models.Posed(model, null, 0);

        Matrix4x4 Placement(in ActorPose p) =>
            Matrix4x4.CreateScale(p.Scale) * ModelScene.Placement(p.Position.X, p.Position.Y, p.Position.Z, p.Rotation, space);

        /// <summary>
        /// The scene at a moment: the instances whose placement is new since the last call (null: hidden), and what is drawn
        /// on its own.
        /// </summary>
        /// <param name="target">What the camera looks at, in the editor's world.</param>
        public (List<(SceneObject Object, Matrix4x4? Placement)> Instances, List<(float[] Vertices, Matrix4x4 Placement, int ObjectId)> Alone) At(double ms, Vector3 target)
        {
            var changes = new List<(SceneObject, Matrix4x4?)>();
            var draws = new List<(float[], Matrix4x4, int)>();
            void Place(SceneObject o, Matrix4x4? m)
            {
                if (last.TryGetValue(o, out var old) && old == m) return;
                last[o] = m;
                changes.Add((o, m));
            }
            foreach (var (a, so) in placed)
            {
                var p = a.At(ms);
                Place(so, p.Shown ? Placement(p) : null);
            }
            var near = new List<(float Distance, ActorPose Pose, SceneObject Object)>();
            foreach (var (a, so) in alone)
            {
                if (so != null) Place(so, null);
                var p = a.At(ms);
                if (!p.Shown || p.Model <= 0) continue;
                near.Add((Vector3.Distance(Vector3.Transform(Vector3.Zero, Placement(p)), target), p, so));
            }
            int posed = 0;
            foreach (var (distance, p, so) in near.OrderBy(n => n.Distance))
            {
                float[] v = null;
                if (p.Animation > 0 && distance < PosedWithin && posed < MostPosed && animation(p.Animation) is ModelAnimation clip)
                {
                    v = models.Posed(p.Model, clip, clip.Wrap(Math.Max(0, p.AnimationMs), p.Repeat));
                    posed++;
                }
                v ??= Still(p.Model);
                if (v is { Length: > 0 }) draws.Add((v, Placement(p), so?.Id ?? -1));
            }
            return (changes, draws);
        }

        /// <summary>The lines being said at a moment.</summary>
        public IEnumerable<SceneLine> LinesAt(double ms) => Run.Lines.Where(l => l.StartMs <= ms && ms < l.EndMs);
    }
}
