using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>How a model is laid over what is behind it: solid; see-through but lit like the rest; a piece of an effect, over it or added to it.</summary>
    public enum ModelBlend { Solid, SeeThrough, Over, Added }

    /// <summary>A model drawn for one moment, with vertices as in <see cref="ModelScene.Vertices"/>.</summary>
    /// <param name="Tint">Factors for its colours, and its opacity.</param>
    public readonly record struct ModelDraw(float[] Vertices, Matrix4x4 Placement, int ObjectId, Vector4 Tint, ModelBlend Blend = ModelBlend.Solid);

    /// <summary>A light in the editor's world; its radius in points.</summary>
    public readonly record struct SceneLight(Vector3 Position, Vector3 Colour, float Radius);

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
                bool solid = !a.Opacity.Changes && a.Opacity.Initial > 0.995f && !run.Effects.Exists(e => e.Actor == a && e.ChangesObject);
                if (a.Touched && !a.IsNpc && so != null && !a.Model.Changes && solid) placed.Add((a, so));
                else if (a.IsNpc && (a.Touched || !a.IsAvatar) || a.IsCopy || a.Touched) alone.Add((a, so));
                else if (so != null && (!a.Shown.Initial || so.Source.Type == CameraPoint.Type)) Unseen.Add(so);
            }
            // their textures go to the graphics card before the scene starts
            foreach (int m in alone.SelectMany(x => x.Actor.Models).Distinct()) Still(m);
            foreach (int m in run.Effects.SelectMany(e => e.Models).Distinct()) models.Piece(m, 0);
            foreach (int t in run.Effects.SelectMany(e => e.Types).Concat(run.Flames.Select(f => f.Flame).Where(f => f != 0)).Distinct()) models.Piece(run.ModelOfType(t), 0);
            foreach (var a in Fields) models.Piece(a.Model.Initial, 0);
        }

        /// <summary>Force fields: panes whose picture moves, so they are drawn like the pieces of effects.</summary>
        IEnumerable<SceneActor> Fields => alone.Where(x => x.Actor.Touched && x.Actor.Type == SceneRun.ForceFieldType).Select(x => x.Actor);

        float[] Still(int model) => still.TryGetValue(model, out var v) ? v : still[model] = models.Posed(model, null, 0);

        Matrix4x4 Placement(in ActorPose p) =>
            Matrix4x4.CreateScale(p.Scale) * ModelScene.Placement(p.Position.X, p.Position.Y, p.Position.Z, p.Rotation, space);

        /// <summary>
        /// The scene at a moment: the instances whose placement is new since the last call (null: hidden), and what is drawn
        /// on its own.
        /// </summary>
        /// <param name="target">What the camera looks at, in the editor's world.</param>
        public (List<(SceneObject Object, Matrix4x4? Placement)> Instances, List<ModelDraw> Alone) At(double ms, Vector3 target)
        {
            var changes = new List<(SceneObject, Matrix4x4?)>();
            var draws = new List<ModelDraw>();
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
            var near = new List<(float Distance, ActorPose Pose, SceneObject Object, Vector3 Tint)>();
            foreach (var (a, so) in alone)
            {
                if (so != null) Place(so, null);
                var p = a.At(ms);
                if (!p.Shown || p.Model <= 0 || a.Touched && a.Type == SceneRun.ForceFieldType) continue;
                var tint = Vector3.One;
                foreach (var e in Run.Effects)
                    if (e.Actor == a && e.ChangesObject && e.StartMs <= ms) { var (o, t) = e.ObjectAt(ms); if (e.FadesObject) p = p with { Opacity = o }; tint *= t; }
                if (p.Opacity <= 0.005f) continue;
                near.Add((Vector3.Distance(Vector3.Transform(Vector3.Zero, Placement(p)), target), p, so, tint));
            }
            int posed = 0;
            foreach (var (distance, p, so, tint) in near.OrderBy(n => n.Distance))
            {
                float[] v = null;
                if (p.Animation > 0 && distance < PosedWithin && posed < MostPosed && animation(p.Animation) is ModelAnimation clip)
                {
                    v = models.Posed(p.Model, clip, clip.Wrap(Math.Max(0, p.AnimationMs), p.Repeat));
                    posed++;
                }
                v ??= Still(p.Model);
                if (v is { Length: > 0 }) draws.Add(new ModelDraw(v, Placement(p), so?.Id ?? -1, new Vector4(tint, p.Opacity), p.Opacity < 0.995f ? ModelBlend.SeeThrough : ModelBlend.Solid));
            }
            return (changes, draws);
        }

        /// <summary>
        /// The pieces of the scene's effects at a moment, those furthest from the camera first, and their lights. Pieces
        /// whose model turns to the camera are turned here.
        /// </summary>
        /// <param name="eye">Where the camera is, in the editor's world.</param>
        public (List<ModelDraw> Pieces, List<SceneLight> Lights) EffectsAt(double ms, Vector3 eye)
        {
            var draws = new List<(float Far, ModelDraw Draw)>();
            var lights = new List<SceneLight>();
            const float unit = MapSpace.ObjectUnitsPerPoint;
            var from = new Vector3(eye.X * unit, space.Row(eye.Z) * unit, MapSpace.ObjectZFromWorld(eye.Y));
            Vector3 World(Vector3 p) => new(p.X / unit, MapSpace.WorldYFromObject(p.Z), space.WorldZ(p.Y / unit));
            void Draw(EffectPiece p, int model = 0)
            {
                if (models.Piece(model != 0 ? model : Run.ModelOfType(p.Type), p.AgeMs) is not { } m) return;
                var way = from - p.Position;
                var turn = m.Facing switch
                {
                    SappearModel.Facing.Full => SceneEffect.Towards(way),
                    SappearModel.Facing.Upright => SceneEffect.Towards(way with { Z = 0 }),
                    _ => p.Rotation,
                };
                var at = Matrix4x4.CreateScale(p.Scale) * ModelScene.Placement(p.Position.X, p.Position.Y, p.Position.Z, turn, space);
                draws.Add((way.LengthSquared(), new ModelDraw(m.Vertices, at, -1, new Vector4(1, 1, 1, p.Opacity), m.Adds ? ModelBlend.Added : ModelBlend.Over)));
            }
            foreach (var field in Fields)
            {
                var a = field.At(ms);
                if (a.Shown && a.Opacity > 0.005f) Draw(new EffectPiece(field.Type, a.Position, a.Rotation, a.Scale, a.Opacity, ms), a.Model);
            }
            foreach (var f in Run.Flames)
            {
                var a = f.Actor.At(ms);
                if (!a.Shown || !f.Lit.At(ms)) continue;
                if (f.Flame != 0)
                    foreach (var mark in models.FlameMarks(a.Model).DefaultIfEmpty(Vector3.Zero).Take(f.Count))
                        Draw(new EffectPiece(f.Flame, a.Position + Vector3.Transform(mark * a.Scale, a.Rotation), a.Rotation, a.Scale, 1, ms));
                lights.Add(new SceneLight(World(a.Position + new Vector3(0, 0, f.Up)), f.Colour, f.Radius / unit));
            }
            foreach (var e in Run.Effects)
            {
                if (e.StartMs > ms) continue;
                foreach (var p in e.PiecesAt(ms)) Draw(p, p.Model);
                foreach (var l in e.LightsAt(ms)) lights.Add(new SceneLight(World(l.Position), l.Colour, l.Radius / unit));
            }
            return (draws.OrderByDescending(d => d.Far).Select(d => d.Draw).ToList(), lights);
        }

        /// <summary>The lines being said at a moment.</summary>
        public IEnumerable<SceneLine> LinesAt(double ms) => Run.Lines.Where(l => l.StartMs <= ms && ms < l.EndMs);
    }
}
