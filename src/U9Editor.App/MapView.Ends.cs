using System;
using System.Numerics;
using U9Editor.Core;

namespace U9Editor.App
{
    public sealed partial class MapView
    {
        /// <summary>A place in object units as <see cref="Gizmo"/> takes it: map points, z in the world's height.</summary>
        public static Vector3 OnMap(Vector3 objectUnits) =>
            new(objectUnits.X / MapSpace.ObjectUnitsPerPoint, objectUnits.Y / MapSpace.ObjectUnitsPerPoint, MapSpace.WorldYFromObject(objectUnits.Z));

        /// <summary>Where places are on the screen now; null without a map.</summary>
        public Gizmo ScreenNow() => space == null || Bounds.Width < 2 ? null : new Gizmo(Camera, space, (float)Bounds.Width, (float)Bounds.Height);

        /// <summary>The direction on the map, in degrees from east to north, that is up on the screen.</summary>
        public float UpOnMap()
        {
            if (space == null) return 90;
            // looking down, what is up on the screen; looking level, what is ahead: both are the same way
            var v = Camera.Up + Camera.Forward;
            var m = Gizmo.ToMap(Camera.Target + v, space) - Gizmo.ToMap(Camera.Target, space);
            return MathF.Atan2(m.Y, m.X) * 180 / MathF.PI;
        }
    }
}
