using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    public sealed partial class MapEditor
    {
        /// <summary>
        /// Places kit pieces (one undo step): in the fixed file unless <paramref name="kind"/> says otherwise, each a
        /// copy of one of its type on this map or on <paramref name="source"/> (the kit's map). Returns the new objects.
        /// </summary>
        public List<SceneObject> PlaceKit(IReadOnlyList<KitPlacement> plan, ObjectMap source, ObjectFileKind kind = ObjectFileKind.Fixed, string description = null)
        {
            if (plan.Count == 0) return new List<SceneObject>();
            var map = kind == ObjectFileKind.Fixed ? Fixed : Nonfixed;
            if (map == null) throw new InvalidOperationException($"This map has no {(kind == ObjectFileKind.Fixed ? "fixed" : "nonfixed")} object file.");
            var made = Apply(map, description ?? (plan.Count == 1 ? "place piece" : $"build {plan.Count} pieces"),
                             () => KitBuilding.AddAll(map, source, plan, t => TemplateFor(kind, t)));
            return made.Select(o => Objects.Of(o)).Where(o => o != null).ToList();
        }

        /// <summary>Puts one piece down, turned, in the fixed file (one undo step), as the game's maps hold its type.</summary>
        public SceneObject PlacePiece(KitPlacement p, string description = "join piece")
        {
            if (Fixed == null) throw new InvalidOperationException("This map has no fixed object file.");
            CheckPlaceable(ObjectFileKind.Fixed, p.Type);
            var record = TemplateFor(ObjectFileKind.Fixed, p.Type);
            int x = Math.Clamp(p.MapX, 0, Fixed.Width * ObjectMap.ChunkUnits - 1), y = Math.Clamp(p.MapY, 0, Fixed.Height * ObjectMap.ChunkUnits - 1);
            var made = Apply(Fixed, description, () =>
            {
                var o = Fixed.Add(record, null, x, y, Math.Clamp(p.Z, MapObject.MinZ, MapObject.MaxZ));
                o.SetRotation(p.Rotation);
                return o;
            });
            return Objects.Of(made);
        }

        /// <summary>Clears the redo list (a temporary edit, such as a ghost piece, was just undone and must not come back).</summary>
        public void ForgetRedo()
        {
            redo.Clear();
            if (heldRedo is { } h && h.At == undo.Count) redo.AddRange(h.Steps);
            heldRedo = null;
        }

        (int At, List<Step> Steps)? heldRedo;

        /// <summary>Before an edit that is only shown and taken out again with Undo and <see cref="ForgetRedo"/>: what could be redone can be redone after it.</summary>
        public void HoldRedo() { if (heldRedo?.At != undo.Count || redo.Count > 0) heldRedo = (undo.Count, redo.ToList()); }
    }
}
