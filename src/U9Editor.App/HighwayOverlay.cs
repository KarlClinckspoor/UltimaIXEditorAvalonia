using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// The highways drawn over the 3D view: their legs, their points, the picked highway with its points numbered, and one being
    /// made. Lines are not hidden by the ground, so a way behind a hill can be followed too.
    /// </summary>
    public sealed class HighwayOverlay : Control
    {
        static readonly IPen edge = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4).ToImmutable(),
                             way = new Pen(new SolidColorBrush(Color.FromRgb(255, 176, 32)), 2).ToImmutable(),
                             picked = new Pen(new SolidColorBrush(Color.FromRgb(64, 224, 255)), 3.5).ToImmutable(),
                             making = new Pen(new SolidColorBrush(Color.FromRgb(255, 255, 90)), 3, new DashStyle(new double[] { 3, 2 }, 0)).ToImmutable(),
                             ring = new Pen(Brushes.White, 1.5).ToImmutable();
        static readonly IBrush onWay = new SolidColorBrush(Color.FromRgb(255, 176, 32)).ToImmutable(), alone = new SolidColorBrush(Color.FromRgb(170, 170, 170)).ToImmutable(),
                               pickedBrush = new SolidColorBrush(Color.FromRgb(64, 224, 255)).ToImmutable(), makingBrush = new SolidColorBrush(Color.FromRgb(255, 255, 90)).ToImmutable();

        public sealed record Dot(int Id, Vector3 At, bool OnWay, bool HasMarker);

        /// <summary>The view whose camera the lines go by.</summary>
        public MapView View { get; set; }
        public IReadOnlyList<Dot> Dots { get; set; } = Array.Empty<Dot>();
        public IReadOnlyList<(Vector3 A, Vector3 B)> Legs { get; set; } = Array.Empty<(Vector3, Vector3)>();
        public IReadOnlyList<Vector3> Picked { get; set; } = Array.Empty<Vector3>();
        public IReadOnlyList<Vector3> Making { get; set; } = Array.Empty<Vector3>();

        public HighwayOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        Matrix4x4 ViewProjection() => View.Camera.View * View.Camera.Projection((float)(View.Bounds.Width / Math.Max(1, View.Bounds.Height)));

        Point? Project(Vector3 p, Matrix4x4 m) => Cut(Vector4.Transform(p, m));
        Point? Cut(Vector4 c) => c.W <= 0.05f ? null : new Point((c.X / c.W * 0.5 + 0.5) * View.Bounds.Width, (0.5 - c.Y / c.W * 0.5) * View.Bounds.Height);

        /// <summary>The point drawn nearest to a place in the view, at most ten pixels away; 0 for none.</summary>
        public int PointAt(Point at)
        {
            var m = ViewProjection();
            int best = 0;
            double nearest = 10;
            foreach (var d in Dots)
            {
                if (Project(d.At, m) is not { } p) continue;
                double far = Math.Sqrt(Math.Pow(p.X - at.X, 2) + Math.Pow(p.Y - at.Y, 2));
                if (far < nearest) { nearest = far; best = d.Id; }
            }
            return best;
        }

        public override void Render(DrawingContext g)
        {
            if (View?.Space == null) return;
            var m = ViewProjection();
            var frame = new Rect(Bounds.Size).Inflate(20);
            void Line(Vector3 a, Vector3 b, IPen pen, bool dark = true)
            {
                Vector4 p = Vector4.Transform(a, m), q = Vector4.Transform(b, m);
                const float near = 0.06f;
                if (p.W < near && q.W < near) return;
                if (p.W < near) p = Vector4.Lerp(p, q, (near - p.W) / (q.W - p.W));
                else if (q.W < near) q = Vector4.Lerp(q, p, (near - q.W) / (p.W - q.W));
                if (Cut(p) is not { } from || Cut(q) is not { } to) return;
                if (!frame.Intersects(new Rect(from, to).Normalize().Inflate(1))) return;
                if (dark) g.DrawLine(edge, from, to);
                g.DrawLine(pen, from, to);
            }
            foreach (var (a, b) in Legs) Line(a, b, way);
            for (int i = 1; i < Picked.Count; i++) Line(Picked[i - 1], Picked[i], picked);
            for (int i = 1; i < Making.Count; i++) Line(Making[i - 1], Making[i], making, dark: false);
            foreach (var d in Dots)
                if (Project(d.At, m) is { } p && frame.Contains(p)) g.DrawEllipse(d.HasMarker ? d.OnWay ? onWay : alone : null, ring, p, 4, 4);
            Numbers(Picked, pickedBrush);
            Numbers(Making, makingBrush);

            void Numbers(IReadOnlyList<Vector3> list, IBrush brush)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (Project(list[i], m) is not { } p || !frame.Contains(p)) continue;
                    g.DrawEllipse(brush, ring, p, 6, 6);
                    var t = new FormattedText((i + 1).ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 13, Brushes.White);
                    var back = new Rect(p.X + 9, p.Y - 9, t.Width + 6, t.Height);
                    g.FillRectangle(edge.Brush, back, 3);
                    g.DrawText(t, new Point(p.X + 12, p.Y - 9));
                }
            }
        }
    }
}
