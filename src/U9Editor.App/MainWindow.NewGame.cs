using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Game > Where a new game starts: the map, place and time u9.exe begins with (<see cref="NewGameStart"/>).</summary>
    public partial class MainWindow
    {
        async void OnNewGameStart(object sender, RoutedEventArgs e)
        {
            if (game == null || current == null) { StatusText.Text = "Open a game folder first."; return; }
            (StartPlace Place, bool Changed) now;
            try
            {
                if (NewGameStart.Of(game.Root) is not { } n) { StatusText.Text = "Only version 1.19f of u9.exe (GOG's) can get another start, and the game folder has none."; return; }
                now = n;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { StatusText.Text = "The start cannot be read: " + ex.Message; return; }
            DropKitTemporaries();
            var middle = View.KitPointAt(new Point(View.Bounds.Width / 2, View.Bounds.Height / 2));
            int map = current.Number;
            StartPlace? here = middle is { } k ? new StartPlace(map, MathF.Round(k.MapX), MathF.Round(k.MapY), MathF.Round(k.Z) + 8, now.Place.Minute) : null;

            var dlg = new Window { Title = "Where a new game starts", Width = 480, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            ManualWindow.Attach(dlg, "Where a new game starts");
            TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            var time = new TextBox { Text = ScheduleGuide.Clock(now.Place.Minute), Width = 80, FontSize = 12 };
            var problem = Line("");
            problem.Foreground = Brushes.IndianRed;
            if (File.Exists(Path.Combine(game.Root, "static", "u9game0.sav"))) problem.Text = "The game has a ready made start (static/u9game0.sav). New Game in the menu loads that one.";
            Button B(string text) => new() { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            var set = B("Start here");
            var own = B("As the game came");
            var cancel = B("Cancel");
            cancel.IsCancel = true;
            set.IsEnabled = here != null;
            own.IsEnabled = now.Changed;
            string done = null;
            void Do(StartPlace? place, string say)
            {
                try { NewGameStart.Set(game.Root, place); done = say; dlg.Close(); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is UnauthorizedAccessException) { problem.Text = ex.Message; }
            }
            set.Click += (s, a) =>
            {
                if (string.IsNullOrWhiteSpace(time.Text) || !ScheduleGuide.TryClock(time.Text, out int minute)) { problem.Text = "The time must be one such as 6:30."; return; }
                var p = here.Value with { Minute = minute };
                Do(p, $"New games start on {p}. Play > Play from the start tries it; Export changes as mod carries it.");
            };
            own.Click += (s, a) => Do(null, "New games start as the game came.");
            cancel.Click += (s, a) => dlg.Close();
            dlg.Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 10, Children =
                {
                    Line($"Now: {now.Place}{(now.Changed ? "" : ", as the game came")}."),
                    Line(here is { } h ? $"The middle of the view: map {h.Map} at ({h.X / 128:0.0}, {h.Y / 128:0.0}) z {h.Z:0}." : "There is no ground in the middle of the view to start on."),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Time of day", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, time } },
                    Line("Away from map 14 there is no fortune teller, so the Avatar starts without the attributes and things given there."),
                    problem,
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { set, own, cancel } },
                },
            };
            await dlg.ShowDialog(this);
            if (done != null) StatusText.Text = done;
        }
    }
}
