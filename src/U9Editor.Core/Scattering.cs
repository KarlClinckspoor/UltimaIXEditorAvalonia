using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>What a scatter brush strews over the ground, and where it may.</summary>
    public sealed class ScatterBrush
    {
        /// <summary>The types, each as likely as the others.</summary>
        public IReadOnlyList<int> Types = Array.Empty<int>();
        /// <summary>In points.</summary>
        public float Radius = 6;
        /// <summary>The least distance between the middles of two of them, in points; it is up to a third more, so that no pattern shows.</summary>
        public float Apart = 3;
        /// <summary>The steepest ground, in degrees.</summary>
        public float Steepest = 35;
        /// <summary>Each turned another way; else all as a placed object is.</summary>
        public bool Turn = true;
        /// <summary>Not under the water level.</summary>
        public bool Dry = true;
        /// <summary>Not where another object stands.</summary>
        public bool Clear = true;
        /// <summary>Only on the ground texture a stroke begins on.</summary>
        public bool SameGround;
        /// <summary>The file they go into; null for the one the type is usually in.</summary>
        public ObjectFileKind? File;
    }

    /// <summary>One stroke of a <see cref="ScatterBrush"/>: shown while it goes on, and one undo step when it ends.</summary>
    public sealed class ScatterStroke
    {
        const float Point = MapSpace.ObjectUnitsPerPoint;
        readonly MapEditor editor;
        readonly ScatterBrush brush;
        readonly Func<int, byte[]> readModel;
        readonly Random random;
        readonly int texture = -1;
        readonly HashSet<int> types;
        readonly Dictionary<int, FloorPlan> plans;
        // the scattered ones by squares of Cell units, and all others by squares of Wide
        const int Cell = 512, Wide = 2048;
        readonly Dictionary<(int, int), List<Vector2>> own = new();
        readonly Dictionary<(int, int), List<(MapObject Object, int Model)>> others = new();
        readonly List<long> steps = new();

        /// <summary>How many it put down or took away.</summary>
        public int Count { get; private set; }

        /// <param name="readModel">A model's record, to see what other objects cover; null: they are not looked at.</param>
        /// <param name="plans">Floor plans by model, kept from stroke to stroke.</param>
        public ScatterStroke(MapEditor editor, ScatterBrush brush, float x, float row, Func<int, byte[]> readModel, Dictionary<int, FloorPlan> plans = null, int? seed = null)
        {
            (this.editor, this.brush, this.readModel, this.plans) = (editor, brush, readModel, plans ?? new());
            random = seed is { } s ? new Random(s) : new Random();
            types = brush.Types.ToHashSet();
            if (brush.SameGround) texture = TextureAt(x, row);
            foreach (var o in editor.Objects.All)
            {
                if (o.Source.Removed) continue;
                if (types.Contains(o.Source.Type)) AddOwn(new Vector2(o.Source.MapX, o.Source.MapY));
                else if (brush.Clear && readModel != null && TypeCatalog.HelperName(o.Source.Type) == null && Model(o.Source) is > 0 and var m) In(others, Wide, o.Source.MapX, o.Source.MapY).Add((o.Source, m));
            }
        }

        int Model(MapObject o) => o.Model > 0 ? o.Model : editor.Types is { } t && o.Type < t.Count ? t[o.Type].DefaultModel : 0;
        static List<T> In<T>(Dictionary<(int, int), List<T>> squares, int size, float x, float y)
        {
            var key = ((int)MathF.Floor(x / size), (int)MathF.Floor(y / size));
            if (!squares.TryGetValue(key, out var l)) squares[key] = l = new();
            return l;
        }
        static IEnumerable<T> Near<T>(Dictionary<(int, int), List<T>> squares, int size, Vector2 p, float reach)
        {
            for (int i = (int)MathF.Floor((p.X - reach) / size); i <= (int)MathF.Floor((p.X + reach) / size); i++)
                for (int j = (int)MathF.Floor((p.Y - reach) / size); j <= (int)MathF.Floor((p.Y + reach) / size); j++)
                    if (squares.TryGetValue((i, j), out var l)) foreach (var t in l) yield return t;
        }
        void AddOwn(Vector2 p) => In(own, Cell, p.X, p.Y).Add(p);
        int TextureAt(float x, float row) => editor.Raster[Math.Clamp((int)x, 0, editor.Raster.Width - 1), Math.Clamp((int)row, 0, editor.Raster.Height - 1)].Texture;

        /// <summary>Fills the circle round a point, as far as there is room; returns how many were put down.</summary>
        public int Dab(float x, float row)
        {
            if (types.Count == 0) return 0;
            float apart = Math.Max(0.25f, brush.Apart);
            // enough tries to fill the circle, and no more than a dab can take
            int tries = (int)Math.Clamp(8 * brush.Radius * brush.Radius / (apart * apart), 12, 1500);
            var spots = new List<(int Type, Vector2 At, float Turn)>();
            for (int i = 0; i < tries; i++)
            {
                float r = brush.Radius * MathF.Sqrt(random.NextSingle()), a = MathF.Tau * random.NextSingle();
                var p = new Vector2(x + r * MathF.Cos(a), row + r * MathF.Sin(a)) * Point;
                p = new Vector2(MathF.Round(p.X), MathF.Round(p.Y));
                float room = apart * (1 + random.NextSingle() / 3) * Point;
                if (!Takes(p) || Near(own, Cell, p, room).Any(o => Vector2.Distance(o, p) < room)) continue;
                AddOwn(p);
                spots.Add((brush.Types[random.Next(brush.Types.Count)], p, 360 * random.NextSingle()));
            }
            if (spots.Count == 0) return 0;
            Did(() => editor.PlaceMany(spots.Select(s => (brush.File ?? editor.KindFor(s.Type), s.Type, s.At, brush.Turn ? s.Turn : (float?)null)).ToList()));
            Count += spots.Count;
            return spots.Count;
        }

        /// <summary>Takes the brush's types away within the circle; returns how many.</summary>
        public int Erase(float x, float row)
        {
            var at = new Vector2(x, row) * Point;
            var hit = editor.Objects.All.Where(o => !o.Source.Removed && !o.PutAway && !o.Locked && types.Contains(o.Source.Type) && Vector2.Distance(new Vector2(o.Source.MapX, o.Source.MapY), at) <= brush.Radius * Point).ToList();
            if (hit.Count == 0) return 0;
            Did(() => editor.RemoveGroup(hit));
            Count += hit.Count;
            return hit.Count;
        }

        void Did(Action edit)
        {
            long before = editor.TopStep;
            edit();
            if (editor.TopStep != before) steps.Add(editor.TopStep);
        }

        /// <summary>Makes the stroke one undo step.</summary>
        public void End(string description) { editor.OneStep(steps, description); steps.Clear(); }

        bool Takes(Vector2 p)
        {
            float x = p.X / Point, row = p.Y / Point;
            var ground = editor.Raster;
            if (x < 0 || row < 0 || x >= ground.Width - 1 || row >= ground.Height - 1) return false;
            int i = (int)x, j = (int)row;
            if (ground[i, j].Hole || ground.SlopeAt(i, j) * 180 / MathF.PI > brush.Steepest) return false;
            if (texture >= 0 && ground[i, j].Texture != texture) return false;
            if (brush.Dry && editor.Terrain != null && ground.HeightAt(x, row) <= editor.Terrain.WaterHeight) return false;
            if (!brush.Clear || readModel == null) return true;
            float z = ground.HeightAt(x, row) * 4;
            return !Near(others, Wide, p, 2 * Wide).Any(o => Covers(o.Object, o.Model, p, z));
        }

        // Something on the ground or above it, over the spot or within half a point of it. Under the crown of a tree there is room.
        bool Covers(MapObject o, int model, Vector2 p, float z)
        {
            if (!plans.TryGetValue(model, out var plan)) plans[model] = plan = FloorPlan.Of(model, readModel);
            var away = new Vector3(p.X - o.MapX, p.Y - o.MapY, 0);
            if (KitCatalog.UprightYaw(o.Rotation) is not { } yaw) return away.Length() < Math.Min(plan.Max.X - plan.Min.X, plan.Max.Y - plan.Min.Y) / 2 + 32;
            float top = TypeCatalog.GroupsOf(o.Type, editor.Objects.Of(o)?.Name).Contains("Trees") ? z + 200 : float.MaxValue;
            // a wall or a pillar has only upright faces, which cover nothing seen from above: its box counts
            if (top == float.MaxValue && Math.Min(plan.Max.X - plan.Min.X, plan.Max.Y - plan.Min.Y) is > 0 and < 256 && o.Z + plan.Max.Z > z - 32)
            {
                var l = KitCatalog.ToLocal(away, yaw);
                if (l.X > plan.Min.X - 64 && l.Y > plan.Min.Y - 64 && l.X < plan.Max.X + 64 && l.Y < plan.Max.Y + 64) return true;
            }
            for (int i = 0; i < 5; i++)
            {
                var l = KitCatalog.ToLocal(away + i switch { 1 => new Vector3(64, 0, 0), 2 => new Vector3(-64, 0, 0), 3 => new Vector3(0, 64, 0), 4 => new Vector3(0, -64, 0), _ => default }, yaw);
                if (plan.Cells.TryGetValue(((int)MathF.Floor(l.X / FloorPlan.Cell), (int)MathF.Floor(l.Y / FloorPlan.Cell)), out var c) && o.Z + c.Low < top && o.Z + c.High > z - 32) return true;
            }
            return false;
        }
    }

    public sealed partial class MapEditor
    {
        /// <summary>Places objects of some types on the ground, with a turn about the upright or as a placed one has it; one undo step.</summary>
        public void PlaceMany(IReadOnlyList<(ObjectFileKind File, int Type, Vector2 At, float? Turn)> spots)
        {
            var records = new Dictionary<(ObjectFileKind, int), byte[]>();
            foreach (var key in spots.Select(s => (s.File, s.Type)).Distinct())
            {
                CheckPlaceable(key.File, key.Type);
                if ((key.File == ObjectFileKind.Fixed ? Fixed : Nonfixed) == null) throw new InvalidOperationException($"This map has no {(key.File == ObjectFileKind.Fixed ? "fixed" : "nonfixed")} object file.");
                records[key] = TemplateFor(key.File, key.Type);
            }
            ApplyGroup($"scatter {Count(spots.Count)}", () =>
            {
                foreach (var s in spots)
                {
                    var map = s.File == ObjectFileKind.Fixed ? Fixed : Nonfixed;
                    int x = Math.Clamp((int)MathF.Round(s.At.X), 0, map.Width * ObjectMap.ChunkUnits - 1), y = Math.Clamp((int)MathF.Round(s.At.Y), 0, map.Height * ObjectMap.ChunkUnits - 1);
                    var o = map.Add(records[(s.File, s.Type)], null, x, y, Math.Clamp(GroundZ(x, y), MapObject.MinZ, MapObject.MaxZ));
                    if (s.Turn is { } turn) o.SetRotation(Turned(Quaternion.Identity, turn));
                }
                return 0;
            });
        }

        /// <summary>Makes the newest steps, when they are still the newest, one.</summary>
        internal void OneStep(IReadOnlyList<long> ids, string description)
        {
            if (ids.Count == 0 || undo.Count < ids.Count || !undo.Skip(undo.Count - ids.Count).Select(s => s.Id).SequenceEqual(ids)) return;
            var parts = undo.GetRange(undo.Count - ids.Count, ids.Count);
            undo.RemoveRange(undo.Count - ids.Count, ids.Count);
            undo.Add(parts.Count == 1 ? parts[0] : new Step { Parts = parts });
            undo[^1].Description = description;
        }
    }
}
