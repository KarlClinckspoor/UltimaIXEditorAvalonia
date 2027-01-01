using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using U9Editor.Core;

namespace U9Editor.App
{
    // What is put out of sight, locked and cut away. All of it is the editor's: nothing is saved.
    public sealed partial class MapView
    {
        /// <summary>Objects were hidden, shown, locked or unlocked, or the height cut moved.</summary>
        public event Action SeeingChanged;
        /// <summary>Alt and the wheel while there is a height cut: up is above 0.</summary>
        public event Action<double> CutWheel;

        /// <summary>Everything above this height (object units) is cut away, in the view and for clicks; null for nothing.</summary>
        public float? CutHeight
        {
            get => State.Cut < float.PositiveInfinity ? MapSpace.ObjectZFromWorld(State.Cut) : null;
            set { State.Cut = value is { } z ? MapSpace.WorldYFromObject(z) : float.PositiveInfinity; Redraw(); SeeingChanged?.Invoke(); }
        }

        IEnumerable<SceneObject> Live => objects?.All.Where(o => !o.Source.Removed) ?? Enumerable.Empty<SceneObject>();
        public int AwayCount => Live.Count(o => o.PutAway);
        public int LockedCount => Live.Count(o => o.Locked);

        /// <summary>Changes what is hidden and locked, then draws it.</summary>
        public void Seeing(Action<SceneObject> change)
        {
            foreach (var o in Live) change(o);
            var left = selection.Where(o => !o.PutAway && !o.Locked).ToList();
            if (left.Count < selection.Count) SetSelection(left, null);
            State.HoverObject = -1;
            SeeingEdited();
        }

        void SeeingEdited()
        {
            State.Away = objects?.All.Where(o => o.PutAway).Select(o => o.Id).ToList() ?? new List<int>();
            State.GroupVersion++;
            Redraw();
            SeeingChanged?.Invoke();
        }

        /// <summary>
        /// The ray through a screen point from where things are seen: under a height cut it begins at the cut, or ends there when the eye
        /// is below. False when all of it is cut away.
        /// </summary>
        bool SeenRay(Point p, out Vector3 origin, out Vector3 dir, out float most)
        {
            Camera.Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height, out origin, out dir);
            most = float.PositiveInfinity;
            if (State.Cut == float.PositiveInfinity) return true;
            float over = origin.Y - State.Cut;
            if (over > 0)
            {
                if (dir.Y >= -1e-5f) return false;
                origin += dir * (over / -dir.Y);
            }
            else if (dir.Y > 1e-5f) most = -over / dir.Y;
            return true;
        }

        TerrainHit GroundOn(Point p, bool throughHoles)
        {
            if (raster == null || !SeenRay(p, out var o, out var d, out float most)) return TerrainHit.None;
            var hit = TerrainPicker.Pick(raster, space, o, d, throughHoles);
            return hit.Hit && Vector3.Dot(hit.World - o, d) <= most ? hit : TerrainHit.None;
        }
    }
}
