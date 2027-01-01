using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9Editor.Core;

namespace U9Editor.App
{
    // View > Jump to after its script: objects drawn where a script leaves them, while the map keeps them where they are.
    public sealed partial class MapView
    {
        readonly Dictionary<SceneObject, Matrix4x4?> afterPlaces = new();
        readonly List<ModelDraw> afterDraws = new();

        /// <summary>Whether an object is shown as after a script: then no click finds it, as it is not where it seems.</summary>
        bool IsAfter(SceneObject o) => afterPlaces.ContainsKey(o);

        /// <summary>Draws objects as scripts leave them; an empty list puts all back. What is later in the list counts.</summary>
        public void SetAfter(IReadOnlyList<AfterState> states)
        {
            var back = afterPlaces.Keys.ToList();
            afterPlaces.Clear();
            afterDraws.Clear();
            if (stage == null) HideObjects(back, false);
            if (objects != null && models != null)
            {
                foreach (var s in states)
                {
                    var place = Matrix4x4.CreateScale(s.Scale) * ModelScene.Placement(s.Position.X, s.Position.Y, s.Position.Z, s.Rotation, space);
                    var o = s.IsCopy ? null : objects.Of(s.Source);
                    if (!s.IsCopy && o == null) continue;
                    bool own = o != null && s.Model == o.Model && s.Opacity > 0.995f;
                    if (o != null) { afterPlaces[o] = s.Shown && own ? place : null; afterDraws.RemoveAll(d => d.ObjectId == o.Id); }
                    if (s.Shown && !own && s.Model > 0 && models.Posed(s.Model, null, 0) is { Length: > 0 } v)
                        afterDraws.Add(new ModelDraw(v, place, o?.Id ?? -1, new Vector4(1, 1, 1, s.Opacity), s.Opacity < 0.995f ? ModelBlend.SeeThrough : ModelBlend.Solid));
                }
                if (afterDraws.Count > 0) renderer.SetInstances(models);      // the textures of models the map has not
            }
            DrawAfter();
        }

        /// <summary>Puts them where they are shown, after something drew them where the map has them.</summary>
        void DrawAfter()
        {
            if (stage != null) return;
            foreach (var (o, m) in afterPlaces)
            {
                renderer.UpdateMarker(o.Id, m == null ? new Vector3(-100000, -100000, -100000) : Vector3.Transform(Vector3.Zero, m.Value));
                if (models.SlotOf(o.Id) is >= 0 and var slot) renderer.UpdateInstance(slot, m ?? Matrix4x4.CreateScale(0), o.Id);
            }
            DrawPeople();
        }
    }
}
