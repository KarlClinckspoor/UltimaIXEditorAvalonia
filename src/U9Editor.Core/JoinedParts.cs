using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Several pieces that go as one, such as a ready room or a stretch of tunnel: the ends of its pieces that none of its own meets
    /// are the ends of the whole, and by them it joins what is on a map, at any turn.
    /// </summary>
    public sealed class JoinedPart
    {
        /// <summary>A way to put the whole to an end: by which of its ends, where its origin goes, and its turn in degrees.</summary>
        public sealed record Way(int Number, Vector3 Position, float Yaw);

        readonly PieceLibrary library;
        readonly List<(Vector3 At, float Yaw, int Model)> pieces = new();

        /// <summary>The point its places count from, in the frame the objects were given in.</summary>
        public Vector3 Origin { get; }
        /// <summary>The ends still open, about the origin.</summary>
        public List<PieceEnd> Ends { get; } = new();

        /// <param name="things">Places, turns and models; what does not stand upright has no ends, and does not count for what is in the way.</param>
        public JoinedPart(PieceLibrary library, Vector3 origin, IEnumerable<(Vector3 At, Quaternion Rotation, int Model)> things)
        {
            (this.library, Origin) = (library, origin);
            foreach (var (at, rotation, model) in things)
                if (model > 0 && KitCatalog.UprightYaw(rotation) is { } yaw) pieces.Add((at - origin, yaw, model));
            var all = pieces.SelectMany((p, i) => library.EndsOfModel(p.Model).Where(PieceLibrary.IsPassageEnd).Select(e => (Piece: i, End: Turned(e, p.At, p.Yaw)))).ToList();
            foreach (var (piece, end) in all)
                if (!all.Any(o => o.Piece != piece && Vector3.Distance(o.End.Place, end.Place) <= EndMap.Reach && MathF.Abs(KitBuilding.Wrap(o.End.Direction - end.Direction + 180)) <= EndMap.Turn)) Ends.Add(end);
        }

        /// <summary>Objects of a map as one part, about their middle.</summary>
        public static JoinedPart Of(PieceLibrary library, IReadOnlyCollection<SceneObject> objects)
        {
            var middle = MapEditor.TurningPoint(objects);
            return new JoinedPart(library, new Vector3(MathF.Round(middle.X), MathF.Round(middle.Y), MathF.Round(middle.Z)),
                                  objects.Where(o => !o.Source.Removed).Select(o => (new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z), o.Source.Rotation, library.ModelOf(o.Source))));
        }

        /// <summary>A prefab as one part, about its own corner at height 0.</summary>
        public static JoinedPart Of(PieceLibrary library, Prefab p) =>
            new(library, Vector3.Zero, p.Objects.Select(o => (new Vector3(o.X, o.Y, o.Z), Prefab.RotationOf(o.Tree.Record), o.Kind == ObjectFileKind.Nonfixed && BitConverter.ToUInt16(o.Tree.Record, 0x18) is > 0 and var m ? m : library.ModelOf(o.Type))));

        static PieceEnd Turned(PieceEnd e, Vector3 at, float yaw) => e with
        {
            Place = at + KitCatalog.ToMap(e.Place, yaw), Direction = KitBuilding.Wrap(e.Direction + yaw),
            Outline = e.Outline.Select(l => (at + KitCatalog.ToMap(l.A, yaw), at + KitCatalog.ToMap(l.B, yaw))).ToList(),
        };

        /// <summary>The ways it joins an end of a map, one for each of its ends that fits.</summary>
        public List<Way> WaysTo(PlacedEnd at)
        {
            var ways = new List<Way>();
            for (int i = 0; i < Ends.Count; i++)
            {
                if (!Ends[i].Fits(at.End)) continue;
                var (position, yaw) = PieceEnd.Meet(at.Place, at.Direction, Ends[i], at.End);
                ways.Add(new Way(i, position, yaw));
            }
            return ways;
        }

        /// <summary>How much of it would stand in what is on the map, from 0 to 1; <paramref name="but"/>: objects that do not count, such as itself before it moves.</summary>
        public float Overlap(EndMap map, Way way, IReadOnlySet<MapObject> but = null)
        {
            float cells = 0, hit = 0;
            foreach (var (at, yaw, model) in pieces)
            {
                int n = library.PlanOf(model).Cells.Count;
                cells += n;
                hit += n * map.Overlap(model, way.Position + KitCatalog.ToMap(at, way.Yaw), yaw + way.Yaw, but);
            }
            return cells == 0 ? 0 : hit / cells;
        }

        /// <summary>The squares it covers seen from above, turned by some degrees: the middle of each, and its greatest height.</summary>
        public IEnumerable<(Vector2 At, float Height)> Floor(float degrees)
        {
            foreach (var (at, yaw, model) in pieces)
                foreach (var ((x, y), (_, high)) in library.PlanOf(model).Cells)
                {
                    var p = KitCatalog.ToMap(at + KitCatalog.ToMap(new Vector3((x + 0.5f) * FloorPlan.Cell, (y + 0.5f) * FloorPlan.Cell, high), yaw), degrees);
                    yield return (new Vector2(p.X, p.Y), p.Z);
                }
        }
    }

    public sealed partial class MapEditor
    {
        /// <summary>Moves and turns objects together so that one of their open ends meets another; one undo step.</summary>
        public void JoinGroup(IReadOnlyCollection<SceneObject> objects, JoinedPart part, JoinedPart.Way way, string description = null)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, way.Yaw * MathF.PI / 180);
            var shift = way.Position - part.Origin;
            // at the edge of the map a move stops short, and then the ends do not meet
            foreach (var o in objects.Where(o => !o.Source.Removed))
            {
                var p = part.Origin + Vector3.Transform(new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z) - part.Origin, turn) + shift;
                if (!OnMap(o.Source.Map, p)) throw new InvalidOperationException("A part of the group would be outside the map.");
            }
            MoveRigid(objects, shift, turn, part.Origin);
            if (description != null && undo.Count > 0) undo[^1].Description = description;
        }

        bool OnMap(ObjectMap map, Vector3 p) => p.X >= 0 && p.Y >= 0 && p.X < Math.Min(map.Width * ObjectMap.ChunkUnits, Raster.Width * 128) && p.Y < Math.Min(map.Height * ObjectMap.ChunkUnits, Raster.Height * 128)
                                                && p.Z >= MapObject.MinZ && p.Z <= MapObject.MaxZ;
    }
}
