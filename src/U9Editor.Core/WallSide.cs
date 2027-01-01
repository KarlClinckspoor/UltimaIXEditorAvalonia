using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Which side of a thing goes to the wall. A count over eight maps of the game: banners, pictures, plaques, buttons and shields
    /// have their back at the model's +y nearly without exception; a few others are listed here.
    /// </summary>
    public static class WallSide
    {
        static readonly Dictionary<int, Vector2> Others = new()
        {
            [861] = new(1, 0), [3542] = new(1, 0),              // a torch in its holder, a sign
            [2999] = new(-1, 0), [4713] = new(0, -1),           // a wooden torch holder, a light switch
        };
        static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
        {
            "torch", "sign", "lever", "switch", "button", "tapestry", "painting", "picture", "portrait", "banner", "flag", "plaque", "shield", "mirror", "sconce", "holder", "trophy", "clock", "relief", "mask",
        };

        /// <summary>Whether a thing of this name hangs on walls.</summary>
        public static bool Hangs(string name) => name != null && name.Split(' ', ',').Any(Words.Contains);

        /// <summary>The side of the model that goes to the wall, as the model has it unturned.</summary>
        public static Vector2 BackOf(int type, string name) =>
            Others.TryGetValue(type, out var side) ? side
            : name != null && name.Split(' ', ',').Contains("sign", StringComparer.OrdinalIgnoreCase) ? new(-1, 0)      // signs stick out from the wall
            : new(0, 1);

        /// <summary>Whether a surface that looks this way (map space) is a wall: within 30 degrees of upright.</summary>
        public static bool IsWall(Vector3 outward) => outward.LengthSquared() > 0 && MathF.Abs(Vector3.Normalize(outward).Z) < 0.5f;

        /// <summary>
        /// Where a model with this box goes and how it is turned, so that <paramref name="back"/> lies against the wall and its middle
        /// at the point clicked. Positions in object units, x east and y along the rows.
        /// </summary>
        public static (Vector3 Position, float Yaw) Stand(Vector3 hit, Vector3 outward, Vector3 min, Vector3 max, Vector2 back)
        {
            static float Angle(float x, float y) => MathF.Atan2(y, x) * 180 / MathF.PI;
            var y90 = KitCatalog.ToMap(Vector3.UnitX, 90);
            float way = y90.Y > 0 ? 1 : -1, yaw = way * (Angle(-outward.X, -outward.Y) - Angle(back.X, back.Y));
            yaw -= 360 * MathF.Floor(yaw / 360);
            const float gap = 1;                // a flat picture in the wall's own plane would flicker
            var middle = (min + max) / 2;
            if (back.X != 0) middle.X = back.X > 0 ? max.X + gap : min.X - gap;
            else middle.Y = back.Y > 0 ? max.Y + gap : min.Y - gap;
            return (hit - KitCatalog.ToMap(middle, yaw), yaw);
        }
    }

    public sealed partial class MapEditor
    {
        /// <summary>Places a new object, turned about the upright; one undo step.</summary>
        public SceneObject Place(ObjectFileKind kind, int type, Vector3 at, float yaw)
        {
            CheckPlaceable(kind, type);
            var map = kind == ObjectFileKind.Fixed ? Fixed : Nonfixed;
            if (map == null) throw new InvalidOperationException($"This map has no {(kind == ObjectFileKind.Fixed ? "fixed" : "nonfixed")} object file.");
            var record = TemplateFor(kind, type);
            if (!OnMap(map, at)) throw new InvalidOperationException("That is outside the map.");
            return Objects.Of(ApplyGroup("place", () =>
            {
                var o = map.Add(record, null, (int)MathF.Round(at.X), (int)MathF.Round(at.Y), Math.Clamp((int)MathF.Round(at.Z), MapObject.MinZ, MapObject.MaxZ));
                o.SetRotation(Turned(Quaternion.Identity, yaw));
                return o;
            }));
        }

        /// <summary>
        /// Copies objects many times, each copy a step and a turn on from the last; with a turn the step turns too, so that the row goes round
        /// a bend. With <paramref name="onGround"/> each goes up and down with the ground. One undo step; returns the copies.
        /// </summary>
        public List<SceneObject> Repeat(IEnumerable<SceneObject> objects, int times, Vector3 step, float turn, bool onGround)
        {
            var list = Live(objects);
            if (list.Count == 0) throw new InvalidOperationException("Nothing is selected to repeat.");
            if (times < 1) throw new InvalidOperationException("It must be one copy or more.");
            if (list.Count * (long)times > 5000) throw new InvalidOperationException("That would be more than 5000 objects.");
            if (step == Vector3.Zero && turn == 0) throw new InvalidOperationException("All copies would be in the same place: give a step or a turn.");
            foreach (var o in list) if (o.Kind == ObjectFileKind.Nonfixed) CheckOneBody(o.Source.Type);
            var about = TurningPoint(list);
            var passes = new List<List<(MapObject From, Vector3 At)>>();
            var shift = Vector3.Zero;
            for (int k = 1; k <= times; k++)
            {
                shift += KitCatalog.ToMap(step, (k - 1) * turn);
                float ground = onGround ? GroundZ((int)MathF.Round(about.X + shift.X), (int)MathF.Round(about.Y + shift.Y)) - GroundZ((int)MathF.Round(about.X), (int)MathF.Round(about.Y)) : 0;
                var pass = list.Select(o => (o.Source, about + shift + new Vector3(0, 0, ground) + KitCatalog.ToMap(new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z) - about, k * turn))).ToList();
                foreach (var (o, at) in pass)
                {
                    if (!OnMap(o.Map, at)) throw new InvalidOperationException($"Copy {k} would be outside the map.");
                    if (at.Z < MapObject.MinZ || at.Z > MapObject.MaxZ) throw new InvalidOperationException($"Copy {k} would be higher or lower than the game allows.");
                }
                passes.Add(pass);
            }
            var copies = ApplyGroup($"repeat {Count(list.Count)} {times} {(times == 1 ? "time" : "times")}", () => passes.Select((pass, k) => pass.Select(p =>
            {
                var c = p.From.Map.Duplicate(p.From, (int)MathF.Round(p.At.X), (int)MathF.Round(p.At.Y), (int)MathF.Round(p.At.Z));
                if (turn != 0) Turn(c, Turned(p.From.Rotation, (k + 1) * turn));
                return c;
            }).ToList()).ToList());
            var from = list.Select(o => o.Source).ToList();
            foreach (var c in copies) { GroupCopies(from, c); RoomCopies(from, c); }
            return copies.SelectMany(c => c).Select(c => Objects.Of(c)).Where(c => c != null).ToList();
        }
    }
}
