using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace U9Editor.App
{
    /// <summary>Straight arrows between objects that name each other in their scripts, over the 3D view. Not hidden by what is in front.</summary>
    public sealed class LinksOverlay : Control
    {
        public static readonly Color Uses = Color.FromRgb(255, 150, 40), UsedBy = Color.FromRgb(70, 190, 255);
        public MapView View { get; set; }
        /// <summary>From and to in map points. Dashed: the script only looks at it.</summary>
        public List<(Vector3 From, Vector3 To, Color Colour, bool Dashed)> Lines { get; } = new();

        static readonly IPen dark = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4.5).ToImmutable();
        static Point P(Vector2 v) => new(v.X, v.Y);

        public LinksOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        public override void Render(DrawingContext d)
        {
            if (Lines.Count == 0 || View?.ScreenNow() is not { } g) return;
            foreach (var (from, to, colour, dashed) in Lines)
            {
                if (g.Screen(from) == null && g.Screen(to) == null) continue;
                var (start, a) = Seen(from, to);
                var (end, b) = Seen(to, from);
                // far outside the view the numbers grow too large to draw
                if (!Clip(ref a, ref b)) continue;
                var brush = new SolidColorBrush(colour);
                d.DrawLine(dark, P(a), P(b));
                d.DrawLine(new Pen(brush, 2.2, dashed ? new DashStyle(new double[] { 4, 3 }, 0) : null), P(a), P(b));
                if (end && Vector2.Distance(a, b) > 14)
                {
                    var way = Vector2.Normalize(b - a);
                    var side = new Vector2(-way.Y, way.X) * 5.5f;
                    var head = new StreamGeometry();
                    using (var s = head.Open()) { s.BeginFigure(P(b), true); s.LineTo(P(b - way * 14 + side)); s.LineTo(P(b - way * 14 - side)); s.EndFigure(true); }
                    d.DrawGeometry(brush, new Pen(Brushes.Black, 0.8), head);
                }
                if (start) d.DrawEllipse(brush, new Pen(Brushes.Black, 0.8), P(a), 3.5, 3.5);
            }

            // an end behind the eye: the line as far as it is in front of it
            (bool Whole, Vector2 At) Seen(Vector3 p, Vector3 other)
            {
                if (g.Screen(p) is { } s) return (Inside(s), s);
                float hidden = 0, seen = 1;
                for (int i = 0; i < 24; i++) { float m = (hidden + seen) / 2; if (g.Screen(Vector3.Lerp(p, other, m)) == null) hidden = m; else seen = m; }
                return (false, g.Screen(Vector3.Lerp(p, other, seen)).Value);
            }
            bool Inside(Vector2 p) => p.X >= 0 && p.Y >= 0 && p.X <= Bounds.Width && p.Y <= Bounds.Height;
        }

        bool Clip(ref Vector2 a, ref Vector2 b)
        {
            const float Edge = 30;
            float t0 = 0, t1 = 1;
            var d = b - a;
            foreach (var (p, q) in new[] { (-d.X, a.X + Edge), (d.X, (float)Bounds.Width + Edge - a.X), (-d.Y, a.Y + Edge), (d.Y, (float)Bounds.Height + Edge - a.Y) })
            {
                if (p == 0) { if (q < 0) return false; continue; }
                float t = q / p;
                if (p < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t);
            }
            if (t0 > t1) return false;
            (a, b) = (a + d * t0, a + d * t1);
            return true;
        }
    }
}
