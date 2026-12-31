using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Play > The clang build: gets the rebuilt program from its release page, puts it into the game folder and takes it away (<see cref="ClangBuild"/>).</summary>
    public partial class MainWindow
    {
        async void OnClangBuild(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            string root = game.Root;
            bool windows = OperatingSystem.IsWindows();
            var build = ClangBuild.FromEnvironment();
            ClangBuild.Release found = null;
            using var stop = new CancellationTokenSource();

            var dlg = new Window { Title = "The clang build", Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            ManualWindow.Attach(dlg, "The clang build");
            TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            Button B(string text) => new() { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            var state = Line("");
            state.FontWeight = FontWeight.SemiBold;
            var notes = Line("");
            var says = Line("");
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, IsVisible = false };
            var aside = new CheckBox { Content = "Set U9GL aside while the clang build is there", FontSize = 12 };
            Button look = B("Look for the newest"), install = B("Install"), remove = B("Take away"), close = B("Close");
            close.IsCancel = true;
            close.Click += (s, a) => dlg.Close();

            void Show(bool busy = false)
            {
                ClangBuild.State now;
                try { now = ClangBuild.Look(root); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { says.Text = ex.Message; now = new(null, windows, false, false); }
                state.Text = !now.Installed ? "Not installed in this game folder." : now.Version == "" ? "Installed by hand in this game folder." : $"Version {now.Version} is installed in this game folder.";
                string text = windows ? "The Windows version is a beta: it was tested in Wine only, nobody has tried it on real Windows yet. Windows may warn about its programs, which are not signed. Keep a copy of your saved games."
                                      : "It needs the 32-bit versions of SDL2 and OpenGL (Debian, Ubuntu: libsdl2-2.0-0:i386 and libgl1:i386).";
                if (windows && now.U9gl) text += "\n\nU9GL is installed here (dsound.dll). It was made for the original program, and nobody has tried the two together.";
                if (now.ModdedExe) text += "\n\nThis game has changes to its program (combat, or where and with what a new game starts). They do not work in the clang build. Changed maps, scripts and texts do.";
                notes.Text = text;
                aside.IsVisible = windows && now.U9gl;
                look.IsEnabled = !busy;
                install.IsEnabled = !busy && found != null;
                install.Content = found == null ? "Install" : now.Version == found.Version ? $"Install {found.Version} again" : now.Installed ? $"Update to {found.Version}" : $"Install {found.Version}";
                remove.IsEnabled = !busy && now.Installed;
                bar.IsVisible = busy;
            }

            async Task Do(Func<Task<string>> work)
            {
                says.Text = "";
                bar.Value = 0;
                Show(busy: true);
                try { says.Text = await work(); }
                catch (HttpRequestException) { says.Text = "The download broke off. Nothing was changed."; }
                catch (OperationCanceledException) { says.Text = "Stopped. Nothing was changed."; }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { says.Text = ex.Message; }
                Show();
            }

            look.Click += async (s, a) => await Do(async () =>
            {
                (found, string why) = await build.Latest(windows, stop.Token);
                return found == null ? why : $"The newest release is {found.Version}.";
            });
            install.Click += async (s, a) => await Do(async () =>
            {
                bool setAside = aside.IsVisible && aside.IsChecked == true;
                var said = await build.Install(root, found, windows, setAside, new Progress<double>(v => bar.Value = v), stop.Token);
                said.Insert(0, $"Version {found.Version} is installed. Your u9.exe is as it was.");
                if (windows) said.Add($"Start {ClangPatch.ResultName} in the game folder.");
                else
                {
                    string loader = Path.Combine(root, "u9linux");
                    if (settings.LinuxPort == null || !File.Exists(settings.LinuxPort)) { settings.LinuxPort = loader; settings.Save(); }
                    said.Add(Path.GetFullPath(settings.LinuxPort) == Path.GetFullPath(loader) ? "To try it from here, choose Play > In the Linux port, rebuilt program."
                        : $"Play from here goes on using {settings.LinuxPort}; Play > Where the Linux port is… changes that.");
                    said.Add($"To play, start ./u9linux {ClangPatch.Name} in the game folder.");
                }
                return string.Join("\n", said);
            });
            remove.Click += async (s, a) => await Do(async () =>
            {
                var changed = ClangBuild.ChangedFiles(root);
                string answer = changed.Count == 0
                    ? await Ask("Take the clang build away", "Its files go, and the settings and keys made in its own menu. Saved games and mods stay.", ("Take away", "yes"), ("Cancel", null))
                    : await Ask("Take the clang build away", "Its files go, and the settings and keys made in its own menu. Saved games and mods stay.\n\nThese files were changed since: " + string.Join(", ", changed) + ".",
                        ("Leave those", "yes"), ("Take those away too", "all"), ("Cancel", null));
                if (answer == null) return "";
                var said = await Task.Run(() => ClangBuild.Remove(root, answer == "all"));
                said.Insert(0, "The clang build is taken away.");
                return string.Join("\n", said);
            });
            dlg.Closed += (s, a) => stop.Cancel();
            dlg.Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 10,
                Children =
                {
                    Line("A new build of the game's program, with faults corrected, a menu of its own (Ctrl+F11), sharper pictures and text mods. The editor downloads it from its release page, checks it and makes it from your own u9.exe, which stays as it is."),
                    state, notes, aside, bar, says,
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { look, install, remove, close } },
                },
            };
            Show();
            await dlg.ShowDialog(this);
        }
    }
}
