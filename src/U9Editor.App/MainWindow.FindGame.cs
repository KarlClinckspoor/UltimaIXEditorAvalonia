using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>File > Find installed game: what <see cref="GameFinder"/> finds, a copy of it to work on, or the install itself. Also shown at a start without a game.</summary>
    public partial class MainWindow
    {
        async void OnFindGame(object sender, RoutedEventArgs e) => await FindGame(asked: true);

        /// <param name="asked">False at the start: then nothing is said in a window when no game is found.</param>
        async Task FindGame(bool asked)
        {
            StatusText.Text = "Looking for installed games…";
            var all = await Task.Run(() => GameFinder.Here().Find());
            if (all.Count == 0)
            {
                StatusText.Text = asked ? "No installed game was found in the usual places. Choose its folder with File > Open game folder…"
                    : "Open the Ultima IX folder (File > Open game folder…): the one holding static/ and runtime/.";
                if (asked && await Ask("Find installed game", "No installed game was found in the usual places. You can choose its folder yourself: the one with u9.exe, static and runtime.", ("Choose the folder…", "choose"), ("Close", null)) == "choose") OnOpenFolder(null, null);
                return;
            }
            StatusText.Text = all.Count == 1 ? "One game was found." : $"{all.Count} games were found.";
            string answer = null;
            var dlg = new Window { Title = "Installed games", Width = 620, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            ManualWindow.Attach(dlg, "Finding your game");
            TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            var list = new ListBox
            {
                MaxHeight = 260,
                ItemsSource = all.Select(g => new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = g.Folder, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, FontSize = 12 },
                        Line($"{(g.IsCopy ? "A copy made by the editor" : "Found " + g.Where)}, with {g.ProgramName}"),
                    },
                }).ToList(),
                SelectedIndex = Math.Max(0, all.FindIndex(g => g.IsCopy)),
            };
            Button B(string text, string key)
            {
                var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), IsCancel = key == null };
                b.Click += (s, a) => { answer = key; dlg.Close(); };
                return b;
            }
            Button copy = B("Make a copy and open it…", "copy"), open = B("Open it", "open"), other = B("Another folder…", "other"), close = B("Close", null);
            void Show() => open.Content = all[Math.Max(0, list.SelectedIndex)].IsCopy ? "Open this copy" : "Open the install itself…";
            list.SelectionChanged += (s, a) => Show();
            Show();
            dlg.Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 10,
                Children =
                {
                    Line("The editor writes into the game's files. Work on a copy, so that the game you play stays as it is."),
                    list,
                    new WrapPanel { Children = { copy, open, other, close } },
                },
            };
            await dlg.ShowDialog(this);
            if (answer == null) { if (game == null) StatusText.Text = "Open the Ultima IX folder (File > Open game folder…, or Find installed game…)."; return; }
            if (answer == "other") { OnOpenFolder(null, null); return; }
            var chosen = all[Math.Max(0, list.SelectedIndex)];
            try { if (answer == "copy") await CopyAndOpen(chosen.Folder); else await OpenFound(chosen); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Ask("The copy was not made", ex.Message, ("OK", null)); StatusText.Text = "The copy was not made: " + ex.Message; }
        }

        async Task OpenFound(FoundGame g)
        {
            if (!g.IsCopy)
            {
                string answer = await Ask("Open the install itself", $"{g.Folder}\n\nThis is the game you play. Every save in the editor changes its files. The first time, the editor keeps each original beside it as .orig, but a copy of the whole game is safer.",
                    ("Make a copy instead…", "copy"), ("Open the install", "open"), ("Cancel", null));
                if (answer == "copy") await CopyAndOpen(g.Folder);
                if (answer != "open") return;
            }
            if (GameFolder.TryOpen(g.Folder) == null) { await Ask("This folder cannot be opened", $"The folders in {g.Folder} are written in other letters than static and runtime. Make a copy: it gets the right names.", ("OK", null)); return; }
            await SwitchGame(g.Folder);
        }

        async Task CopyAndOpen(string source)
        {
            long size = await Task.Run(() => GameCopy.Size(source));
            while (true)
            {
                string parent = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = $"Where the copy goes ({size / 1e9:0.0} GB; it gets a folder of its own there)" })).FirstOrDefault()?.TryGetLocalPath();
                if (parent == null) { StatusText.Text = "No copy was made."; return; }
                string folder = GameCopy.PlaceIn(parent);
                if (GameCopy.Problem(source, folder, size) is string problem)
                {
                    if (await Ask("Not there", problem, ("Choose another place…", "again"), ("Cancel", null)) == null) return;
                    continue;
                }
                string answer = await Ask("Copy the game", $"From {source}\nto {folder}\n\nThe copy takes {size / 1e9:0.0} GB; {GameCopy.Free(folder) / 1e9:0.0} GB are free there. Your saved games are copied too. The game itself is only read.",
                    ("Copy", "copy"), ("Another place…", "again"), ("Cancel", null));
                if (answer == null) return;
                if (answer == "again") continue;
                if (!await WithProgress("Copying the game", "Copying the game…", (say, cancel) => GameCopy.Make(source, folder, say, cancel))) { StatusText.Text = "The copy was cancelled. Nothing of it is left."; return; }
                await SwitchGame(folder);
                settings.Save();        // now, not only when the editor is closed: nothing else knows where the copy is
                return;
            }
        }

        /// <summary>Does something long while a window shows how far it is and can stop it. False when it was cancelled; other failures are thrown.</summary>
        async Task<bool> WithProgress(string title, string text, Action<Action<double>, CancellationToken> work, string whenFull = null)
        {
            using var cancel = new CancellationTokenSource();
            var what = new TextBlock { Text = text, FontSize = 13 };
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 360 };
            var stop = new Button { Content = "Cancel", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
            var dlg = new Window
            {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
                Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { what, bar, stop } },
            };
            bool ended = false;
            void Stop() { cancel.Cancel(); stop.IsEnabled = false; what.Text = "Stopping…"; }
            stop.Click += (s, e) => Stop();
            dlg.Closing += (s, e) => { if (!ended) { e.Cancel = true; Stop(); } };
            Exception wrong = null;
            double shown = -1;
            dlg.Opened += async (s, e) =>
            {
                try
                {
                    await Task.Run(() => work(done =>
                    {
                        if (done < 1 && done - shown < 0.002) return;       // not a message for every piece of a file
                        shown = done;
                        Dispatcher.UIThread.Post(() =>
                        {
                            bar.Value = done;
                            if (done >= 1 && whenFull != null && !cancel.IsCancellationRequested) { what.Text = whenFull; bar.IsIndeterminate = true; }
                        });
                    }, cancel.Token));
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
