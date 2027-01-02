using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>Exact moves and turns in all three directions, of one object or of several as if they were one piece.</summary>
    public sealed partial class MapEditor
    {
        /// <summary>
        /// A rotation as three turns in degrees, all counter-clockwise when the axis points at the viewer: first about X (east), then
        /// about Y (north), then about Z (up). Z is the same as <see cref="Yaw"/>.
        /// </summary>
        public static (float X, float Y, float Z) Angles(Quaternion q)
        {
            const float deg = 180f / MathF.PI;
            var x = Vector3.Transform(Vector3.UnitX, q);
            var y = Vector3.Transform(Vector3.UnitY, q);
            var z = Vector3.Transform(Vector3.UnitZ, q);
            float pitch = MathF.Asin(Math.Clamp(-x.Z, -1f, 1f)) * deg;
            // on end: X and Z turn about the same line, so all of it counts as Z
            if (MathF.Abs(x.Z) > 0.99999f) return (0, pitch, MathF.Atan2(-y.X, y.Y) * deg);
            return (MathF.Atan2(y.Z, z.Z) * deg, pitch, MathF.Atan2(x.Y, x.X) * deg);
        }

        /// <summary>The rotation that <see cref="Angles"/> takes apart.</summary>
        public static Quaternion FromAngles(float x, float y, float z)
        {
            static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);
            return Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(About(Vector3.UnitX, x), About(Vector3.UnitY, y)), About(Vector3.UnitZ, z)));
        }

        /// <summary>The point several objects turn about: the middle of the box round their places; one object turns about its own place.</summary>
        public static Vector3 TurningPoint(IEnumerable<SceneObject> objects)
        {
            var l = LiveOf(objects);
            if (l.Count == 0) return default;
            return new Vector3((l.Min(o => o.Source.MapX) + l.Max(o => o.Source.MapX)) / 2f, (l.Min(o => o.Source.MapY) + l.Max(o => o.Source.MapY)) / 2f,
                               (l.Min(o => o.Source.Z) + l.Max(o => o.Source.Z)) / 2f);
        }

        /// <summary>
        /// Where objects go when all are turned about <paramref name="about"/> and then moved, keeping their places to each other: at
        /// the edge of the map or of the heights the whole stops.
        /// </summary>
        /// <param name="shift">East, north and up, in object units.</param>
        /// <param name="turn">About the map's axes; null for none.</param>
        public List<(SceneObject Object, int X, int Y, int Z, Quaternion Rotation)> RigidTargets(IEnumerable<SceneObject> objects, Vector3 shift, Quaternion? turn, Vector3 about) => RigidTargets(objects, ref shift, turn, about);

        /// <param name="shift">Becomes the shift there is room for on the map.</param>
        List<(SceneObject Object, int X, int Y, int Z, Quaternion Rotation)> RigidTargets(IEnumerable<SceneObject> objects, ref Vector3 shift, Quaternion? turn, Vector3 about)
        {
            var list = Live(objects);
            var at = list.Select(o =>
            {
                var p = new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z);
                return turn is { } q ? about + Vector3.Transform(p - about, q) : p;
            }).ToList();
            if (list.Count == 0) return new();
            float Fit(float d, Func<Vector3, float> of, float least, float most)
            {
                float low = at.Min(of), high = at.Max(of);
                return Math.Clamp(d, Math.Min(least - low, most - high), Math.Max(least - low, most - high));
            }
            var map = list[0].Source.Map;
            shift = new Vector3(Fit(shift.X, p => p.X, 0, map.Width * ObjectMap.ChunkUnits - 1), Fit(shift.Y, p => p.Y, 0, map.Height * ObjectMap.ChunkUnits - 1),
                                Fit(shift.Z, p => p.Z, MapObject.MinZ, MapObject.MaxZ));
            var by = shift;
            return list.Select((o, i) =>
            {
                var p = at[i] + by;
                return (o, ClampX(o.Source, (int)MathF.Round(p.X)), ClampY(o.Source, (int)MathF.Round(p.Y)), Math.Clamp((int)MathF.Round(p.Z), MapObject.MinZ, MapObject.MaxZ),
                        turn is { } q ? Quaternion.Normalize(Quaternion.Concatenate(o.Source.Rotation, q)) : o.Source.Rotation);
            }).ToList();
        }

        /// <summary>Turns and moves objects as <see cref="RigidTargets"/> says; one undo step.</summary>
        public void MoveRigid(IEnumerable<SceneObject> objects, Vector3 shift, Quaternion? turn, Vector3 about)
        {
            var targets = RigidTargets(objects, ref shift, turn, about);
            if (targets.Count == 0) return;
            var whole = WholeRooms(targets.Select(t => t.Object.Source), shift, turn, about);
            CheckChunks(targets.Select(t => (t.Object.Source, t.X, t.Y)));
            string what = turn == null ? "move" : shift == default ? "turn" : "move and turn";
            ApplyGroup(targets.Count == 1 ? what : $"{what} {Count(targets.Count)}", () =>
            {
                PutRigid(targets, turn != null);
                foreach (var r in whole) PutRoom(r);
                return 0;
            });
        }

        /// <summary>
        /// The rooms of which all pieces are among the objects, as they will be. Their pieces then go where the room has them: turned
        /// again and again, each rounded for itself, they would drift apart.
        /// </summary>
        List<Room> WholeRooms(IEnumerable<MapObject> objects, Vector3 shift, Quaternion? turn, Vector3 about)
        {
            float by = 0;
            if (rooms.Count == 0 || turn is { } t && (KitCatalog.UprightYaw(t) is not { } yaw || (by = yaw) is float.NaN)) return new();
            var all = objects.ToHashSet();
            return Rooms().Where(r => r.Pieces.Count > 0 && r.Pieces.Values.All(all.Contains))
                          .Select(r => r with { Turn = KitBuilding.Wrap(r.Turn + by), Origin = (turn is { } q ? about + Vector3.Transform(r.Origin - about, q) : r.Origin) + shift }).ToList();
        }

        void PutRoom(Room r)
        {
            var places = r.Places();
            foreach (var (key, o) in r.Pieces)
            {
                var p = r.Spot(key, places[key], r.Family.Piece(o.Type));
                o.MoveTo(p.MapX, p.MapY, Math.Clamp(p.Z, MapObject.MinZ, MapObject.MaxZ));
                o.SetRotation(p.Rotation);
            }
            rooms = rooms.SetItem(rooms.FindIndex(x => x.Id == r.Id), r);
        }

        void PutRigid(List<(SceneObject Object, int X, int Y, int Z, Quaternion Rotation)> targets, bool turned)
        {
            foreach (var (o, x, y, z, q) in targets)
            {
                if (x != o.Source.MapX || y != o.Source.MapY || z != o.Source.Z)
                {
                    o.Source.MoveTo(x, y, z);
                    Forget(o.Source, p => p.Id is PropertyNames.Home or PropertyNames.Home2);
                }
                if (turned) Turn(o.Source, q);
            }
        }

        /// <summary>
        /// How far up a move over the ground takes objects: with the ground when they stand on it, else not at all, so that what lies on
        /// a table, hangs or is sunk into a hill keeps its height.
        /// </summary>
        public int GroundShift(IEnumerable<SceneObject> objects, int dx, int dy)
        {
            var lowest = Live(objects).MinBy(o => o.Source.Z - GroundZ(o.Source.MapX, o.Source.MapY));
            if (lowest == null || !StandsOnGround(lowest)) return 0;
            var s = lowest.Source;
            return GroundZ(ClampX(s, s.MapX + dx), ClampY(s, s.MapY + dy)) - GroundZ(s.MapX, s.MapY);
        }

        /// <summary>Whether an object's place is on the ground, give or take an eighth of a point.</summary>
        public bool StandsOnGround(SceneObject o) => Math.Abs(o.Source.Z - GroundZ(o.Source.MapX, o.Source.MapY)) <= 16;

        // ---- runs of small steps

        /// <summary>The newest step on the undo stack; 0 for none.</summary>
        public long NewestStep => TopStep;
        internal long TopStep => undo.Count > 0 ? undo[^1].Id : 0;

        /// <summary>
        /// Does an edit in place of the last one, when that is the one given: turning a wheel by ten notches is then one undo step.
        /// Returns what to give the next time (0 when nothing changed). A refused edit leaves the last one as it was.
        /// </summary>
        public long Instead(long last, Action edit)
        {
            bool replace = last != 0 && TopStep == last;
            if (replace) Undo();
            long before = TopStep;
            try { edit(); }
            catch { if (replace) Redo(); throw; }
            return TopStep == before ? 0 : TopStep;
        }

        // ---- what objects carry, for several at once

        /// <summary>Gives all of the objects that can have properties this one, with these values; returns how many changed. One undo step.</summary>
        public int PutProperty(IEnumerable<SceneObject> objects, int id, int a, int b)
        {
            if ((uint)a > 0xFFFF || (uint)b > 0xFFFF) throw new ArgumentOutOfRangeException(nameof(a), "Property values are 0 to 65535.");
            CheckValue(id, a, b);
            return EachNonfixed(objects, $"set {PropertyNames.NameOf(id)}", o =>
            {
                var have = o.Map.PropertiesOf(o).Find(p => p.Id == id);
                if (have != null && have.A == a && have.B == b) return false;
                if (have != null) o.Map.SetProperty(o, have, a, b); else o.Map.AddProperty(o, id, a, b);
                return true;
            });
        }

        /// <summary>Takes a property off all of the objects that have it; returns how many. One undo step.</summary>
        public int TakeProperty(IEnumerable<SceneObject> objects, int id) =>
            EachNonfixed(objects, $"remove {PropertyNames.NameOf(id)}", o =>
            {
                if (o.Map.PropertiesOf(o).Find(p => p.Id == id) is not { } have) return false;
                o.Map.RemoveProperty(o, have);
                return true;
            });

        /// <summary>Gives several objects one link number; returns how many changed. One undo step.</summary>
        public int SetObjectLinks(IEnumerable<SceneObject> objects, int link)
        {
            if (link is < 0 or > 0xFFFF) throw new InvalidOperationException("A link number is 0 to 65535.");
            return EachNonfixed(objects, "change link number", o => { if (o.Link == link) return false; o.Map.SetLink(o, link); return true; });
        }

        int EachNonfixed(IEnumerable<SceneObject> objects, string what, Func<MapObject, bool> change)
        {
            var list = Live(objects).Where(o => o.Kind == ObjectFileKind.Nonfixed).ToList();
            return list.Count == 0 ? 0 : ApplyGroup(what, () => list.Count(o => change(o.Source)));
        }
    }
}
