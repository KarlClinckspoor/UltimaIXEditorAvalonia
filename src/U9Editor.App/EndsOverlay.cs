using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>The arrows at the open ends of tunnels and corridors, over the 3D view, and the box of a piece that is being tried. Not hidden by what is in front.</summary>
    public sealed class EndsOverlay : Control
    {
        static readonly IBrush red = Brush(Color.FromArgb(235, 226, 40, 40)), grey = Brush(Color.FromArgb(190, 135, 135, 135)), lit = Brush(Color.FromRgb(255, 226, 70));
        static readonly IPen edge = new Pen(Brush(Color.FromRgb(255, 235, 235)), 1.2, lineJoin: PenLineJoin.Round).ToImmutable(), dark = new Pen(Brush(Color.FromArgb(160, 0, 0, 0)), 3.4, lineJoin: PenLineJoin.Round).ToImmutable();
        static IBrush Brush(Color c) => new SolidColorBrush(c).ToImmutable();
        static readonly IPen fits = new Pen(Brush(Color.FromRgb(120, 230, 120)), 2).ToImmutable(), stands = new Pen(Brush(Color.FromRgb(255, 150, 30)), 3).ToImmutable();

        /// <summary>How long an arrow is on the map, in object units, and the least and most on the screen.</summary>
        const float Long = 130, Least = 22, Most = 90;

        public MapView View { get; set; }
        public IReadOnlyList<PlacedEnd> Ends { get; set; } = Array.Empty<PlacedEnd>();
        /// <summary>The end whose panel is open, and the one under the mouse.</summary>
        public PlacedEnd Picked { get; set; }
        public PlacedEnd Lit { get; set; }
        /// <summary>The eight corners of the tried piece's box on the map, the lower four first; null for none.</summary>
        public Vector3[] Box { get; set; }
        public bool BoxStands { get; set; }

        /// <summary>The Room tool: the room whose squares show, and those of the stroke under way.</summary>
        public Room Floor { get; set; }
        public IReadOnlyList<(int X, int Y)> Stroke { get; set; } = Array.Empty<(int, int)>();
        public bool Erasing { get; set; }
        static readonly IBrush painted = Brush(Color.FromArgb(50, 90, 170, 255)), adds = Brush(Color.FromArgb(110, 90, 220, 110)), takes = Brush(Color.FromArgb(120, 235, 70, 50));
        static readonly IPen square = new Pen(Brush(Color.FromArgb(210, 235, 245, 255)), 1).ToImmutable();

        void DrawFloor(DrawingContext d, Gizmo g)
        {
            void Square((int X, int Y) s, IBrush fill)
            {
                var c = new[] { (0, 0), (1, 0), (1, 1), (0, 1) }.Select(q => g.Screen(MapView.OnMap(Floor.OnMap(s.X + q.Item1, s.Y + q.Item2)))).ToList();
                if (c.Any(p => p == null)) return;
                var shape = new StreamGeometry();
                using (var q = shape.Open())
                {
                    q.BeginFigure(P(c[0].Value), true);
                    foreach (var p in c.Skip(1)) q.LineTo(P(p.Value));
                    q.EndFigure(true);
                }
                d.DrawGeometry(fill, square, shape);
            }
            foreach (var s in Floor.Squares) Square(s, painted);
            foreach (var s in Stroke) Square(s, Erasing ? takes : adds);
        }

        public EndsOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        static Point P(Vector2 v) => new(v.X, v.Y);

        /// <summary>An arrow's foot, direction and length on the screen; Dot: too far away for an arrow.</summary>
        (Vector2 Foot, Vector2 Way, float Length, bool Dot)? OnScreen(Gizmo g, PlacedEnd e)
        {
            if (View.CutHeight is { } cut && e.Place.Z > cut) return null;
            var at = e.Place + new Vector3(0, 0, e.End.Height * 0.3f);
            if (g.Screen(MapView.OnMap(at)) is not { } foot || g.Screen(MapView.OnMap(at + new Vector3(e.Out * Long, 0))) is not { } tip) return null;
            if (foot.X < -50 || foot.Y < -50 || foot.X > Bounds.Width + 50 || foot.Y > Bounds.Height + 50) return null;
            float whole = Gizmo.Pixels * Long / 128 / g.Length(MapView.OnMap(at));       // as long as it would be seen from the side
            var d = tip - foot;
            return (foot, d.Length() > 0.5f ? Vector2.Normalize(d) : new Vector2(0, -1), Math.Clamp(Math.Max(d.Length(), whole * 0.35f), Least, Most), whole < 7);
        }

        /// <summary>The end whose arrow is at a point of the screen, the nearest to the eye first; null for none.</summary>
        public PlacedEnd At(Point p)
        {
            if (View?.ScreenNow() is not { } g) return null;
            var v = new Vector2((float)p.X, (float)p.Y);
            return Ends.Select(e => (End: e, At: OnScreen(g, e))).Where(e => e.At is { } a && Near(a)).OrderBy(e => Vector3.DistanceSquared(View.EyeOnMap, MapView.OnMap(e.End.Place))).Select(e => e.End).FirstOrDefault();

            bool Near((Vector2 Foot, Vector2 Way, float Length, bool Dot) a)
            {
                if (a.Dot) return Vector2.Distance(a.Foot, v) <= 7;
                float along = Vector2.Dot(v - a.Foot, a.Way), across = Math.Abs(a.Way.X * (v.Y - a.Foot.Y) - a.Way.Y * (v.X - a.Foot.X));
                return along >= -4 && along <= a.Length + 4 && across <= Math.Max(9, a.Length * 0.34f);
            }
        }

        public Point? PlaceOf(PlacedEnd e) => View?.ScreenNow() is { } g && OnScreen(g, e) is { } a ? P(a.Foot + a.Way * a.Length) : null;

        public override void Render(DrawingContext d)
        {
            if (View?.ScreenNow() is not { } g) return;
            if (Floor != null) DrawFloor(d, g);
            if (Box != null)
            {
                var c = Box.Select(b => g.Screen(MapView.OnMap(b))).ToArray();
                void Line(int i, int j) { if (c[i] is { } a && c[j] is { } b) { d.DrawLine(dark, P(a), P(b)); d.DrawLine(BoxStands ? stands : fits, P(a), P(b)); } }
                for (int i = 0; i < 4; i++) { Line(i, (i + 1) % 4); Line(i + 4, (i + 1) % 4 + 4); Line(i, i + 4); }
            }
            foreach (var e in Ends.OrderBy(e => e == Picked || e == Lit))
            {
                if (OnScreen(g, e) is not { } a) continue;
                var brush = e == Picked || e == Lit ? lit : e.Blocked ? grey : red;
                if (a.Dot) { d.DrawEllipse(brush, null, P(a.Foot), 3.5, 3.5); continue; }
                var n = new Vector2(-a.Way.Y, a.Way.X);
                float w = a.Length * 0.13f, h = a.Length * 0.32f, neck = a.Length * 0.52f;
                var shape = new StreamGeometry();
                using (var s = shape.Open())
                {
                    s.BeginFigure(P(a.Foot + n * w), true);
                    foreach (var q in new[] { a.Foot + a.Way * neck + n * w, a.Foot + a.Way * neck + n * h, a.Foot + a.Way * a.Length, a.Foot + a.Way * neck - n * h, a.Foot + a.Way * neck - n * w, a.Foot - n * w }) s.LineTo(P(q));
                    s.EndFigure(true);
                }
                d.DrawGeometry(null, dark, shape);
                d.DrawGeometry(brush, edge, shape);
            }
        }
    }
}
