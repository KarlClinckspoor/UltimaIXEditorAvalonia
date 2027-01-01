using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Moving and turning the selection along one axis, by the arrows and rings that <see cref="GizmoOverlay"/> draws.</summary>
    public sealed partial class MapView
    {
        int axisLit = -1, axisHeld = -1;
        List<SceneObject> axisObjects;
        MapCharacter axisPerson;
        Vector3 axisCentre, axisAbout, axisShift;
        float axisFrom, axisDegrees;
        Vector2 axisLast;
        Quaternion? axisTurn;

        /// <summary>While an arrow or ring is dragged: how far (object units east, north, up), the axis, and the degrees about it (0: a move).</summary>
        public event Action<Vector3, int, float> AxisDragging;
        /// <summary>It was let go: the objects, their move, their turn about the map's axes (null: none) and the place it goes about.</summary>
        public event Action<IReadOnlyList<SceneObject>, Vector3, Quaternion?, Vector3> AxisDragged;
        /// <summary>The view is about to be drawn again.</summary>
        public event Action Drawing;

        public Vector3 EyeOnMap => space == null ? default : Gizmo.ToMap(Camera.Eye, space);

        /// <summary>The middle of what is seen of an object, in map points.</summary>
        public Vector3 MiddleOf(SceneObject o) => Gizmo.ToMap(ModelsDrawn && o.Model >= 0 ? o.BoundCentre : o.World, space);

        Vector3 GizmoCentre(bool rings)
        {
            if (SelectedPerson is { } who) return Gizmo.ToMap(who.World(space), space) + new Vector3(0, 0, 0.6f);
            if (rings) return MapEditor.TurningPoint(selection) / MapSpace.ObjectUnitsPerPoint;
            var low = new Vector3(float.MaxValue);
            var high = new Vector3(float.MinValue);
            foreach (var o in selection) { var m = MiddleOf(o); low = Vector3.Min(low, m); high = Vector3.Max(high, m); }
            return (low + high) / 2;
        }

        /// <summary>What to draw over the selection: its place, rings or arrows, and the axis lit; null for nothing.</summary>
        public (Gizmo Gizmo, Vector3 Centre, bool Rings, int Active)? GizmoNow()
        {
            bool rings = mode == ViewMode.Rotate;
            if (Editor == null || space == null || brush != null || paste != null || stage != null || !(rings || mode == ViewMode.Move)) return null;
            if (SelectedPerson != null ? rings : selection.Count == 0 || selection.All(o => o.Source.Removed)) return null;
            if (dragObject != null && dragging) return null;       // dragged by its body
            var g = new Gizmo(Camera, space, (float)Bounds.Width, (float)Bounds.Height);
            var centre = axisHeld >= 0 ? axisCentre + axisShift / MapSpace.ObjectUnitsPerPoint : GizmoCentre(rings);
            return (g, centre, rings, axisHeld >= 0 ? axisHeld : axisLit);
        }

        int AxisAt(Point p) => GizmoNow() is not { } n ? -1
            : n.Rings ? n.Gizmo.RingAt(new Vector2((float)p.X, (float)p.Y), n.Centre) : n.Gizmo.ArrowAt(new Vector2((float)p.X, (float)p.Y), n.Centre);

        void LightAxis(Point p)
        {
            int a = AxisAt(p);
            if (a == axisLit) return;
            axisLit = a;
            Redraw();
        }

        bool StartAxisDrag(Point p)
        {
            int a = AxisAt(p);
            if (a < 0 || GizmoNow() is not { } n) return false;
            axisLast = new Vector2((float)p.X, (float)p.Y);
            float from = 0;
            if (!n.Rings) { if (n.Gizmo.Along(axisLast, n.Centre, a) is not { } t) return false; from = t; }
            axisFrom = from;
            axisCentre = n.Centre;
            axisPerson = SelectedPerson;
            axisObjects = selection.Where(o => !o.Source.Removed).ToList();
            axisAbout = MapEditor.TurningPoint(axisObjects);
            axisShift = default;
            axisDegrees = 0;
            axisTurn = null;
            axisHeld = a;
            return true;
        }

        void DragAxisTo(Point p, bool steps)
        {
            var at = new Vector2((float)p.X, (float)p.Y);
            var g = new Gizmo(Camera, space, (float)Bounds.Width, (float)Bounds.Height);
            bool rings = mode == ViewMode.Rotate;
            float shown = 0;
            if (rings)
            {
                axisDegrees += g.Turn(axisLast, at, axisCentre, axisHeld);
                axisLast = at;
                shown = steps ? MathF.Round(axisDegrees / 15) * 15 : MathF.Round(axisDegrees);
                axisTurn = Quaternion.CreateFromAxisAngle(Gizmo.Axes[axisHeld], shown * MathF.PI / 180);
            }
            else
            {
                if (g.Along(at, axisCentre, axisHeld) is not { } t) return;
                float units = (t - axisFrom) * MapSpace.ObjectUnitsPerPoint;
                axisShift = Gizmo.Axes[axisHeld] * (steps ? MathF.Round(units / 16) * 16 : MathF.Round(units));
            }
            if (axisPerson is { } who) DrawPeople(PersonAt(who));
            else
                foreach (var (o, x, y, z, q) in Editor.RigidTargets(axisObjects, axisShift, axisTurn, axisAbout)) Preview(o, x, y, z, q);
            AxisDragging?.Invoke(axisShift, axisHeld, shown);
            Redraw();
        }

        (int X, int Y, int Z) PersonAt(MapCharacter who)
        {
            int unit = (int)MapSpace.ObjectUnitsPerPoint;
            return (Math.Clamp(who.MapX + (int)axisShift.X, 0, space.Width * unit - 1), Math.Clamp(who.MapY + (int)axisShift.Y, 0, space.Height * unit - 1), Math.Clamp(who.Z + (int)axisShift.Z, 0, 0xFFFF));
        }

        /// <summary>Ends a drag of an arrow or ring; false when there was none.</summary>
        bool EndAxisDrag(bool keep)
        {
            if (axisHeld < 0) return false;
            var (list, who, shift, turn, about) = (axisObjects, axisPerson, axisShift, axisTurn, axisAbout);
            var at = who != null ? PersonAt(who) : default;
            axisHeld = -1;
            axisObjects = null;
            axisPerson = null;
            axisShift = default;
            axisTurn = null;
            bool moved = shift != default || turn is { IsIdentity: false };
            if (who != null) { if (keep && moved) PersonDragged?.Invoke(who, at.X, at.Y, at.Z); else DrawPeople(); }
            else if (keep && moved) AxisDragged?.Invoke(list, shift, turn, about);
            else RefreshEdited(list, false);
            Redraw();
            return true;
        }
    }
}
