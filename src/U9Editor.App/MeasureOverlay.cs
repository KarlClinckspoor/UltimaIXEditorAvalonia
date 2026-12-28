using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>What the measuring tool draws over the 3D view: the run along the ground, the two jumps through the air, and the two places. Not hidden by what is in front.</summary>
    public sealed class MeasureOverlay : Control
    {
        public static readonly Color RunColour = Color.FromRgb(255, 226, 70), JumpColour = Color.FromRgb(255, 122, 60), LegsColour = Color.FromRgb(80, 215, 255);
        static readonly IPen dark = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 5).ToImmutable(), ring = new Pen(Brushes.White, 1.5).ToImmutable(),
                             cross = new Pen(new SolidColorBrush(Color.FromRgb(255, 60, 60)), 3).ToImmutable();
        static readonly IBrush place = new SolidColorBrush(Color.FromRgb(40, 40, 40)).ToImmutable();
        static IPen Solid(Color c, double w) => new Pen(new SolidColorBrush(c), w).ToImmutable();

        public MapView View { get; set; }
        /// <summary>World places.</summary>
        public IReadOnlyList<(IReadOnlyList<Vector3> Points, Color Colour)> Ways { get; set; } = Array.Empty<(IReadOnlyList<Vector3>, Color)>();
        public IReadOnlyList<Vector3> Crosses { get; set; } = Array.Empty<Vector3>();
        public Vector3? A { get; set; }
        public Vector3? B { get; set; }

        public MeasureOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        public override void Render(DrawingContext g)
        {
            if (View?.Space == null) return;
            var m = View.Camera.View * View.Camera.Projection((float)(View.Bounds.Width / Math.Max(1, View.Bounds.Height)));
            var frame = new Rect(Bounds.Size).Inflate(30);
            const float near = 0.06f;
            Point On(Vector4 c) => new((c.X / c.W * 0.5 + 0.5) * View.Bounds.Width, (0.5 - c.Y / c.W * 0.5) * View.Bounds.Height);
            Point? At(Vector3 p) => Vector4.Transform(p, m) is { W: > near } c && frame.Contains(On(c)) ? On(c) : null;

            foreach (var (points, colour) in Ways)
                foreach (var pen in new[] { dark, Solid(colour, 2.5) })
                    for (int i = 1; i < points.Count; i++)
                    {
                        Vector4 p = Vector4.Transform(points[i - 1], m), q = Vector4.Transform(points[i], m);
                        if (p.W < near && q.W < near) continue;
                        if (p.W < near) p = Vector4.Lerp(p, q, (near - p.W) / (q.W - p.W));
                        else if (q.W < near) q = Vector4.Lerp(q, p, (near - q.W) / (p.W - q.W));
                        Point from = On(p), to = On(q);
                        if (frame.Intersects(new Rect(from, to).Normalize().Inflate(1))) g.DrawLine(pen, from, to);
                    }
            foreach (var c in Crosses)
                if (At(c) is { } p)
                {
                    g.DrawLine(cross, p + new Point(-6, -6), p + new Point(6, 6));
                    g.DrawLine(cross, p + new Point(-6, 6), p + new Point(6, -6));
                }
            Mark(A, "A");
            Mark(B, "B");

            void Mark(Vector3? where, string name)
            {
                if (where is not { } w || At(w) is not { } p) return;
                g.DrawEllipse(place, ring, p, 9, 9);
                var t = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 12, Brushes.White);
                g.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
            }
        }
    }
}
