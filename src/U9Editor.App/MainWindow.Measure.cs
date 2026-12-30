using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9Editor.Core;

namespace U9Editor.App
{
    // The measuring tool (M): two clicks, then whether the Avatar can jump from one to the other and how long running takes.
    public partial class MainWindow
    {
        /// <summary>Clicks in the view set the places; what was measured stays in view until the panel is closed.</summary>
        bool measuring;
        Vector3? measureA, measureB;        // object units
        SceneFiles measureFiles;
        string measureFilesOf;
        bool measureWaits;

        void OnMeasure(object sender, RoutedEventArgs e)
        {
            if (measuring) { CloseMeasure(); View.Focus(); return; }
            if (editor == null || View.Raster == null) { MeasureButton.IsChecked = false; StatusText.Text = "Open a map first."; return; }
            SetMode(ViewMode.Select);
            StopHighwayPick(null);
            if (View.Paste != null) StopPasting();
            if (MeasureLines.View == null)
            {
                MeasureLines.View = View;
                View.FrameDrawn += () => { if (MeasureLines.IsVisible) MeasureLines.InvalidateVisual(); };
            }
            measuring = true;
            MeasureButton.IsChecked = true;
            measureA = measureB = null;
            ShowMeasure();
            StatusText.Text = "Measure: click where the Avatar starts, then where to. Esc stops.";
            View.Focus();
        }

        /// <summary>Clicks select again; the last measurement stays in view.</summary>
        void StopMeasuring()
        {
            if (!measuring) return;
            measuring = false;
            MeasureButton.IsChecked = false;
            if (measureB == null) CloseMeasure();
        }

        void CloseMeasure()
        {
            measuring = false;
            measureA = measureB = null;
            MeasureButton.IsChecked = false;
            MeasurePanel.IsVisible = MeasureLines.IsVisible = false;
            ShowAbout(selected);
        }

        bool OnMeasureClick(Point at)
        {
            if (!measuring) return false;
            if (View.StandingPointAt(at) is not { } k) { StatusText.Text = "There is no ground there."; return true; }
            var p = new Vector3(k.MapX, k.MapY, k.Z);
            if (measureA == null || measureB != null) (measureA, measureB) = (p, null);
            else measureB = p;
            ShowMeasure();
            StatusText.Text = measureB == null ? "Now click where the Avatar is to get to." : "Click again to measure from another place. Backspace takes the last click back, Esc stops.";
            return true;
        }

        bool MeasureKey(Key key)
        {
            if (key == Key.Escape && (measuring || MeasurePanel.IsVisible)) { CloseMeasure(); StatusText.Text = "Measuring stopped."; return true; }
            if (key != Key.Back || !measuring || measureA == null) return false;
            if (measureB != null) measureB = null; else measureA = null;
            ShowMeasure();
            return true;
        }

        /// <summary>After an edit: the same two places on the map as it is now.</summary>
        void MeasureAgain()
        {
            if (measureB == null || measureWaits) return;
            measureWaits = true;
            Dispatcher.UIThread.Post(() => { measureWaits = false; if (measureB != null) ShowMeasure(); }, DispatcherPriority.Background);
        }

        void ShowMeasure()
        {
            MeasurePanel.IsVisible = MeasureLines.IsVisible = true;
            ShowAbout(null);
            MeasureLines.A = measureA is { } a ? World(a) : null;
            MeasureLines.B = measureB is { } b ? World(b) : null;
            MeasureLines.Ways = Array.Empty<(IReadOnlyList<Vector3>, Color)>();
            MeasureLines.Crosses = Array.Empty<Vector3>();
            MeasureText.Children.Clear();
            if (measureA == null) Say("Click where the Avatar starts.");
            else if (measureB == null) Say("Click where the Avatar is to get to.");
            else
                try { Measured(measureA.Value, measureB.Value); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { Say("This cannot be measured: " + ex.Message); }
            MeasureLines.InvalidateVisual();
        }

        void Measured(Vector3 a, Vector3 b)
        {
            if (models == null || typeTable == null) throw new IOException("the game folder has no models (static/sappear.flx).");
            if (measureFilesOf != game.Root) (measureFiles, measureFilesOf) = (new SceneFiles(game.Root), game.Root);
            var moves = AvatarMoves.Of(editor, measureFiles, typeTable, models.Read);
            if (moves.Room(a) is not { } start) { Say("The Avatar has no room to stand at A."); return; }
            a = start;
            b = moves.Room(b) ?? b;
            (MeasureLines.A, MeasureLines.B) = (World(a), World(b));
            JumpPlan jump = moves.Jump(a, b, false), legs = moves.Jump(a, b, true);
            var run = moves.Run(a, b);

            Say("A to B: " + MoveReport.Needs(a, b), bold: true);
            Row(MeasureOverlay.JumpColour, Limits("Jump", moves.Limits(false)), MoveReport.Of(jump), jump.Arrives);
            Row(MeasureOverlay.LegsColour, Limits("Jump with the Legs of Sentri", moves.Limits(true)), MoveReport.Of(legs), legs.Arrives);
            Row(MeasureOverlay.RunColour, $"Run in a straight line, {moves.Speed:0} units a second", MoveReport.Of(run), run.Arrives);
            if (run.Troubles.Count > 0) Say("In the way, so going round takes longer:\n" + string.Join("\n", MoveReport.Troubles(run, 4)), small: true);
            var close = new Button { Content = "Close", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
            close.Click += (s, e) => { CloseMeasure(); View.Focus(); };
            MeasureText.Children.Add(close);

            // the run a little above the ground, so that the line and the ground do not run into each other
            MeasureLines.Ways = new (IReadOnlyList<Vector3>, Color)[]
            {
                (run.Path.Select(p => World(p with { Z = p.Z + 8 })).ToList(), MeasureOverlay.RunColour),
                (legs.Path.Select(World).ToList(), MeasureOverlay.LegsColour),
                (jump.Path.Select(World).ToList(), MeasureOverlay.JumpColour),
            };
            MeasureLines.Crosses = run.Troubles.Select(t => World(t.At)).ToList();

            static string Limits(string what, (float Reach, float Rise) l) => $"{what} (to {l.Reach:0} across, {l.Rise:0} up)";
        }

        Vector3 World(Vector3 p) => new(p.X / MapSpace.ObjectUnitsPerPoint, MapSpace.WorldYFromObject(p.Z), View.Space.WorldZ(p.Y / MapSpace.ObjectUnitsPerPoint));

        void Say(string text, bool bold = false, bool small = false) => MeasureText.Children.Add(new TextBlock
        {
            Text = text, Foreground = Brushes.White, FontSize = small ? 11 : 12, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap,
        });

        void Row(Color colour, string what, string result, bool good)
        {
            var line = new Border { Width = 14, Height = 4, Background = new SolidColorBrush(colour), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 8, 0) };
            DockPanel.SetDock(line, Dock.Left);
            MeasureText.Children.Add(new DockPanel
            {
                Children =
                {
                    line,
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = what, FontSize = 11, Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = (good ? "✓ " : "✗ ") + result, FontSize = 12, Foreground = good ? Brushes.LightGreen : Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap },
                        },
                    },
                },
            });
        }
    }
}
