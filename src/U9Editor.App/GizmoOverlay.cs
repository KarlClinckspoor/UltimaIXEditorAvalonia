using System;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Draws the arrows (Move) or rings (Rotate) of the selection over the 3D view; <see cref="MapView"/> takes the mouse for them.</summary>
    public sealed class GizmoOverlay : Control
    {
        static readonly Color[] colours = { Color.FromRgb(255, 84, 84), Color.FromRgb(98, 220, 98), Color.FromRgb(96, 160, 255) };
        static readonly string[] names = { "X", "Y", "Z" };
        static readonly Color lit = Color.FromRgb(255, 230, 80);
        static readonly IPen dark = new Pen(new SolidColorBrush(Color.FromArgb(130, 0, 0, 0)), 5, lineCap: PenLineCap.Round).ToImmutable();

        public MapView View { get; set; }

        public GizmoOverlay() { IsHitTestVisible = false; ClipToBounds = true; }

        public override void Render(DrawingContext g)
        {
            if (View?.GizmoNow() is not { } now) return;
            var (gizmo, centre, rings, active) = now;
            static Point P(Vector2 v) => new(v.X, v.Y);
            if (gizmo.Screen(centre) is not { } c) return;
            for (int a = 0; a < 3; a++)
            {
                if (active >= 0 && View.IsDraggingObject && a != active) continue;
                var colour = a == active ? lit : colours[a];
                var pen = new Pen(new SolidColorBrush(colour), a == active ? 3.5 : 2.5, lineCap: PenLineCap.Round);
                Point label;
                if (rings)
                {
                    var ring = gizmo.Ring(centre, a);
                    // the half behind is fainter
                    var faint = new Pen(new SolidColorBrush(colour, 0.35), 1.5);
                    float depth = Vector3.Distance(View.EyeOnMap, centre);
                    var at = ring.Select(gizmo.Screen).ToArray();
                    for (int i = 1; i < ring.Length; i++)
                    {
                        if (at[i - 1] is not { } u || at[i] is not { } v) continue;
                        bool front = Vector3.Distance(View.EyeOnMap, ring[i]) <= depth + 1e-3f;
                        if (front) g.DrawLine(dark, P(u), P(v));
                        g.DrawLine(front ? pen : faint, P(u), P(v));
                    }
                    int near = Enumerable.Range(0, 48).MinBy(i => Vector3.Distance(View.EyeOnMap, ring[i]));
                    if (at[near] is not { } l) continue;
                    label = P(l);
                }
                else
                {
                    if (gizmo.Screen(centre + Gizmo.Axes[a] * gizmo.Length(centre)) is not { } tip || Vector2.Distance(tip, c) < 14) continue;
                    var d = Vector2.Normalize(tip - c);
                    var n = new Vector2(-d.Y, d.X);
                    g.DrawLine(dark, P(c), P(tip));
                    g.DrawLine(pen, P(c), P(tip));
                    var head = new StreamGeometry();
                    using (var s = head.Open()) { s.BeginFigure(P(tip + d * 12), true); s.LineTo(P(tip + n * 6)); s.LineTo(P(tip - n * 6)); s.EndFigure(true); }
                    g.DrawGeometry(new SolidColorBrush(colour), null, head);
                    label = P(tip + d * 22);
                }
                var t = new FormattedText(names[a], System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 12, new SolidColorBrush(colour));
                g.DrawEllipse(new SolidColorBrush(Color.FromArgb(150, 20, 20, 20)), null, label, 9, 9);
                g.DrawText(t, new Point(label.X - t.Width / 2, label.Y - t.Height / 2));
            }
            g.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), P(c), 3.5, 3.5);
        }
    }
}
