using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Examples > Open Lantern Isle: the island, built into a copy of the game and opened there.</summary>
    public partial class MainWindow
    {
        bool openingSample;

        async void OnExampleAdventure(object sender, RoutedEventArgs e)
        {
            if (openingSample) return;
            if (game == null) { StatusText.Text = "Open your game folder first (File > Open game folder…): the example is built from it."; return; }
            openingSample = true;
            try { await ExampleAdventure(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is InvalidOperationException) { StatusText.Text = "Example adventure not opened: " + ex.Message; }
            finally { openingSample = false; }
        }

        /// <summary>The menu says what it does in the open game.</summary>
        void ShowExamples() => IsleItem.Header = SampleGame.SourceOf(game.Root) != null ? "Back to my _game…" : "Open _Lantern Isle…";

        async Task ExampleAdventure()
        {
            const string About = "Lantern Isle is a small finished adventure to play and take apart: an island with a lighthouse, a cave, three characters, a scene and a story.";
            string folder = SampleGame.DefaultFolder, source = SampleGame.SourceOf(game.Root), answer;
            string made = source != null ? game.Root : folder;
            string old = SampleGame.LacksFurniture(made) ? "\n\nIt was made by an earlier editor: in the game its house lacks the stairs, crates and other things. Making it again puts that right, and adds the cave and the lighthouse of the longer story."
                : SampleGame.LacksCave(made) ? "\n\nIt was made by an earlier editor. Making it again gives the longer story, with a cave and a lighthouse to climb." : "";
            if (source != null)
            {
                bool there = GameFolder.TryOpen(source) != null;
                if (!there) { StatusText.Text = $"This is the example adventure. The game it was made from is no longer at {source}."; return; }
                answer = await Ask("Example adventure", $"This is the example adventure, in {game.Root}.\n\nMaking it again throws away what you changed in it.{old}",
                                   ("Back to my game", "back"), ("Make it again", "make"), ("Cancel", null));
            }
            else if (SampleGame.SourceOf(folder) != null)
                answer = await Ask("Example adventure", $"{About}\n\nIt is in {folder}, with what you changed in it. Making it again throws those changes away.{old}",
                                   ("Open it", "open"), ("Make it again", "make"), ("Cancel", null));
            else
            {
                if (SampleGame.Problem(game.Root) is string problem) { StatusText.Text = problem; return; }
                string root = game.Root;
                long size = await Task.Run(() => SampleGame.Size(root));
                answer = await Ask("Example adventure", $"{About}\n\nThe editor builds it into a copy of your game, so your own game folder stays as it is. The copy takes {size / 1e9:0.0} GB, in {folder}.",
                                   ("Make it", "make"), ("Cancel", null));
            }
            if (answer == null || !await MayLeave(answer == "back" ? "going back to your game" : "opening the example adventure")) return;
            if (answer == "back") { LeaveGame(); OpenGame(GameFolder.TryOpen(source), 9); return; }
            if (answer == "make")
            {
                // the folder is about to be replaced: nothing of it may stay open
                if (source != null) { LeaveGame(); OpenGame(GameFolder.TryOpen(source), 9); }
                if (!await MakeSample(game.Root, folder)) { StatusText.Text = "The example adventure was not made."; return; }
            }
            var g = GameFolder.TryOpen(folder) ?? throw new IOException($"{folder} is not a game folder.");
            LeaveGame();
            OpenGame(g, SampleAdventure.Map);
            StatusText.Text = "Lantern Isle, in a copy of your game. Play > Play from the start plays it; the Examples menu goes back.";
        }

        /// <summary>Makes the copy while a window shows how far it is. False when it was cancelled.</summary>
        async Task<bool> MakeSample(string source, string folder)
        {
            using var cancel = new CancellationTokenSource();
            var what = new TextBlock { Text = "Copying the game…", FontSize = 13 };
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 360 };
            var stop = new Button { Content = "Cancel", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
            var dlg = new Window
            {
                Title = "Making the example adventure", SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
                Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { what, bar, stop } },
            };
            bool ended = false;
            void Stop() { cancel.Cancel(); stop.IsEnabled = false; what.Text = "Stopping…"; }
            stop.Click += (s, e) => Stop();
            dlg.Closing += (s, e) => { if (!ended) { e.Cancel = true; Stop(); } };
            string names = ShippedNamesFile;
            Exception wrong = null;
            dlg.Opened += async (s, e) =>
            {
                try
                {
                    await Task.Run(() => SampleGame.Make(source, folder, names, done => Dispatcher.UIThread.Post(() =>
                    {
                        bar.Value = done;
                        if (done >= 1 && !cancel.IsCancellationRequested) { what.Text = "Building the island…"; bar.IsIndeterminate = true; }
                    }), cancel.Token));
                }
                catch (Exception ex) { wrong = ex; }
                ended = true;
                dlg.Close();
            };
            await dlg.ShowDialog(this);
            if (wrong is OperationCanceledException) return false;
            if (wrong != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(wrong);
            return true;
        }
    }
}
