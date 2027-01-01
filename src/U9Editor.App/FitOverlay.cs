using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace U9Editor.App
{
    /// <summary>The faces that the tool Fit by faces takes, lit over the 3D view. Not hidden by what is in front.</summary>
    public sealed class FitOverlay : Control
    {
        public static readonly Color Moves = Color.FromRgb(255, 150, 40), Stays = Color.FromRgb(70, 180, 255);
        public MapView View { get; set; }
        /// <summary>Triangles in the world, three corners each; dashed for a side of the box.</summary>
        public List<(IReadOnlyList<Vector3> Shape, Color Colour, bool OfBox)> Faces { get; } = new();

        public FitOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        public override void Render(DrawingContext g)
        {
            if (View?.Space == null) return;
            var m = View.Camera.View * View.Camera.Projection((float)(View.Bounds.Width / Math.Max(1, View.Bounds.Height)));
            foreach (var (shape, colour, ofBox) in Faces)
            {
                var fill = new StreamGeometry();
                var edges = new Dictionary<(Vector3, Vector3), (Point, Point)?>();
                using (var c = fill.Open())
                {
                    c.SetFillRule(FillRule.NonZero);
                    for (int i = 0; i + 2 < shape.Count; i += 3)
                    {
                        var p = new Point[3];
                        bool seen = true;
                        for (int k = 0; k < 3 && seen; k++)
                        {
                            var v = Vector4.Transform(shape[i + k], m);
                            seen = v.W > 0.06f;
                            p[k] = new((v.X / v.W * 0.5 + 0.5) * View.Bounds.Width, (0.5 - v.Y / v.W * 0.5) * View.Bounds.Height);
                        }
                        if (!seen) continue;
                        // all the same way round, or two triangles side by side could cancel each other out
                        bool flip = (p[1].X - p[0].X) * (p[2].Y - p[0].Y) - (p[1].Y - p[0].Y) * (p[2].X - p[0].X) < 0;
                        c.BeginFigure(p[0], true);
                        c.LineTo(p[flip ? 2 : 1]);
                        c.LineTo(p[flip ? 1 : 2]);
                        c.EndFigure(true);
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 a = shape[i + k], b = shape[i + (k + 1) % 3];
                            // an edge of two triangles lies inside the face
                            if (edges.ContainsKey((b, a))) edges[(b, a)] = null; else if (edges.ContainsKey((a, b))) edges[(a, b)] = null; else edges[(a, b)] = (p[k], p[(k + 1) % 3]);
                        }
                    }
                }
                g.DrawGeometry(new SolidColorBrush(colour, 0.45), null, fill);
                var pen = new Pen(new SolidColorBrush(colour), 2.5, ofBox ? new DashStyle(new double[] { 4, 3 }, 0) : null);
                foreach (var e in edges.Values) if (e is var (a, b)) g.DrawLine(pen, a, b);
            }
        }
    }
}
