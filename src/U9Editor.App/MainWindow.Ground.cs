using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Mods;
using U9Editor.Core;
using U9Editor.Render;

namespace U9Editor.App
{
    // What the ground does to the Avatar: where they slide, and what their steps sound like.
    public partial class MainWindow
    {
        GroundSteps steps;
        string stepsOf;
        bool slidesWait;

        /// <summary>The game folder's table of footsteps; null with the reason in the status line when it cannot be read.</summary>
        GroundSteps Steps(bool tell)
        {
            if (game == null) return null;
            if (stepsOf == game.Root) return steps;
            try
            {
                steps = GroundSteps.Read(File.ReadAllBytes(GamePaths.FindExe(game.Root) ?? throw new IOException("There is no u9.exe in the game folder.")));
                stepsOf = game.Root;
                return steps;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                if (tell) StatusText.Text = "What steps sound like cannot be read: " + ex.Message;
                return null;
            }
        }

        void OnColourSteps(object sender, RoutedEventArgs e)
        {
            if (Steps(tell: true) is not { } s) return;
            var c = View.State.StepColours;
            for (int t = 0; t < c.Length / 3; t++)
            {
                var (r, g, b) = s.KindOf(t) switch { null => (0.8f, 0f, 0.8f), -1 => GroundSteps.SilentColour, int k => GroundSteps.Colours[k] };
                (c[3 * t], c[3 * t + 1], c[3 * t + 2]) = (r, g, b);
            }
            SetColour(ViewState.Colouring.Footsteps);
            StatusText.Text = "The ground in the colours of its footsteps. The mouse shows them for objects too.";
        }

        void OnToggleSlide(object sender, RoutedEventArgs e)
        {
            ShowSlides();
            StatusText.Text = SlideItem.IsChecked ? "Red: the Avatar slides down here and cannot climb it. Walls are not coloured." : "";
        }

        /// <summary>After an edit: objects may have come, gone or turned solid.</summary>
        void SlidesAgain()
        {
            if (!SlideItem.IsChecked || slidesWait) return;
            slidesWait = true;
            Dispatcher.UIThread.Post(() => { slidesWait = false; ShowSlides(); }, DispatcherPriority.Background);
        }

        void ShowSlides()
        {
            bool on = SlideItem.IsChecked;
            View.State.Slide = on ? MathF.Tan(AvatarMoves.Steep) : 0;
            View.State.StoodOn = on && editor?.Objects != null && models != null && typeTable != null
                ? StandingGround.WithSlopes(editor.Objects, typeTable, models.Read) : Array.Empty<int>();
            View.State.GroupVersion++;
            ShowGroundLegend();
            View.Redraw();
        }

        string SlopeOf(TerrainHit h)
        {
            if (!SlideItem.IsChecked) return "";
            float slope = View.Raster.SlopeAt(h.X, h.Row);
            return $"  slope {slope * 180 / MathF.PI:0}°{(slope > AvatarMoves.Steep ? ", slides" : "")}";
        }

        string StepsOn(int texture) => View.State.Colour == ViewState.Colouring.Footsteps && Steps(false) is { } s ? $" ({s.NameOf(texture)})" : "";

        string StepsOn(SceneObject o)
        {
            if (View.State.Colour != ViewState.Colouring.Footsteps || typeTable == null || game == null) return "";
            if (measureFilesOf != game.Root) (measureFiles, measureFilesOf) = (new SceneFiles(game.Root), game.Root);
            return "  steps on it: " + GroundSteps.OnObject(measureFiles.Sounds, o.Source, typeTable);
        }

        void ShowGroundLegend()
        {
            var rows = GroundLegendText.Children;
            rows.Clear();
            if (SlideItem.IsChecked) Entry((1f, 0.08f, 0.05f), "slides (over 48°)");
            if (View.State.Colour == ViewState.Colouring.Footsteps && View.Raster != null && Steps(false) is { } s)
            {
                // only what this map has
                var kinds = View.Raster.Points.Select(p => (int)(p >> 22)).Distinct().Select(s.KindOf).Distinct().OrderBy(k => k ?? 99).ToList();
                foreach (var k in kinds.Where(k => k >= 0)) Entry(GroundSteps.Colours[k.Value], GroundSteps.Names[k.Value]);
                if (kinds.Contains(-1)) Entry(GroundSteps.SilentColour, "silent");
                if (kinds.Contains(null)) Entry((0.8f, 0f, 0.8f), "not in the game's table");
            }
            GroundLegend.IsVisible = rows.Count > 0;

            void Entry((float R, float G, float B) c, string what) => rows.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 7,
                Children =
                {
                    new Border { Width = 14, Height = 12, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
                                 Background = new SolidColorBrush(Color.FromRgb((byte)(c.R * 255), (byte)(c.G * 255), (byte)(c.B * 255))) },
                    new TextBlock { Text = what, FontSize = 12, Foreground = Brushes.White },
                },
            });
        }
    }
}
