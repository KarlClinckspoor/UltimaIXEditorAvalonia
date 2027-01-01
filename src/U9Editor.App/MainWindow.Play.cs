using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Play from here: a new game that starts at a point of the map, in the Linux port or with U9GL (see <see cref="PlayTest"/>).</summary>
    public partial class MainWindow
    {
        Process playing;
        bool startingPlay;

        void InitPlay() => ShowPlaySettings();

        void ShowPlaySettings()
        {
            PlayPortItem.IsChecked = settings.PlayWith == PlayWith.LinuxPort;
            PlayRebuiltItem.IsChecked = settings.PlayWith == PlayWith.LinuxPortRebuilt;
            PlayWineItem.IsChecked = settings.PlayWith == PlayWith.Wine;
            PlayU9glItem.IsChecked = settings.PlayWith == PlayWith.U9gl;
            PlaySafeItem.IsChecked = settings.PlayInvulnerable;
            PlayFlyItem.IsChecked = settings.PlayFlying;
            PlayModsItem.IsChecked = settings.PlayTextMods;
            PlayGameModsItem.IsEnabled = settings.TextModsFolder != null;
            ToolTip.SetTip(PlayGameModsItem, settings.TextModsFolder == null ? null : "Now from " + settings.TextModsFolder);
        }

        void OnPlayWith(object sender, RoutedEventArgs e)
        {
            settings.PlayWith = sender == PlayU9glItem ? PlayWith.U9gl : sender == PlayWineItem ? PlayWith.Wine : sender == PlayRebuiltItem ? PlayWith.LinuxPortRebuilt : PlayWith.LinuxPort;
            settings.Save();
            ShowPlaySettings();
        }

        void OnPlayCheats(object sender, RoutedEventArgs e)
        {
            settings.PlayInvulnerable = PlaySafeItem.IsChecked;
            settings.PlayFlying = PlayFlyItem.IsChecked;
            settings.PlayTextMods = PlayModsItem.IsChecked;
            settings.Save();
        }

        async void OnPlayFindPort(object sender, RoutedEventArgs e) => await FindLoader(PlayWith.LinuxPort);
        async void OnPlayFindU9gl(object sender, RoutedEventArgs e) => await FindLoader(PlayWith.U9gl);

        async void OnPlayFindMods(object sender, RoutedEventArgs e)
        {
            string path = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The folder of text mods (each mod is a folder in it)" })).FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            settings.TextModsFolder = path;
            settings.PlayTextMods = true;
            settings.Save();
            ShowPlaySettings();
            StatusText.Text = $"Play from here loads the text mods in {path}.";
        }

        void OnPlayGameMods(object sender, RoutedEventArgs e)
        {
            settings.TextModsFolder = null;
            settings.Save();
            ShowPlaySettings();
            StatusText.Text = "Play from here loads the text mods in the game's own mods folder" + (settings.PlayTextMods ? "." : ", once With text mods is on.");
        }

        /// <summary>The folder of text mods for a run: the one chosen, else the game's mods/; null for none.</summary>
        string TextMods()
        {
            if (!settings.PlayTextMods) return null;
            if (ChosenTextMods is string chosen) return chosen;
            return Directory.EnumerateDirectories(game.Root).FirstOrDefault(d => Path.GetFileName(d).Equals("mods", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>File > Export changes as text mod: combat and dialogue changes for the mod-friendly port.</summary>
        async void OnExportTextMod(object sender, RoutedEventArgs e)
        {
            if (game == null) return;
            if (DialogueUnsaved || CombatUnsaved) { StatusText.Text = "Save the dialogue and combat changes first: the text mod is made from saved files."; return; }
            string path = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The mod's folder (a new, empty one in the game's mods folder)" })).FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                var r = TextMod.Export(game.Root, path);
                string left = r.LeftOut.Count > 0 ? $" Not in it: {string.Join("; ", r.LeftOut)}." : "";
                StatusText.Text = r.Written.Count == 0 ? "No text mod made: no changes to combat numbers or dialogue lines are saved." + left
                                                       : $"Text mod written: {string.Join(", ", r.Written.Select(f => Path.GetRelativePath(path, f)))} in {path}.{left}";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is InvalidOperationException) { StatusText.Text = "No text mod made: " + ex.Message; }
        }

        /// <summary>Asks where u9linux, or the U9GL build, is, and remembers it once it is the right one. False when cancelled.</summary>
        async Task<bool> FindLoader(PlayWith with)
        {
            while (true)
            {
                string path;
                if (with == PlayWith.U9gl)
                    path = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The U9GL build with start_at (the folder with dsound.dll, u9log.dll and u9gl.ini)" })).FirstOrDefault()?.TryGetLocalPath();
                else
                    path = (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "The Linux port's program, u9linux" })).FirstOrDefault()?.TryGetLocalPath();
                if (path == null) return false;
                if ((with == PlayWith.U9gl ? PlayTest.U9glProblem(path) : PlayTest.LoaderProblem(path)) is string wrong)
                {
                    string near = with == PlayWith.U9gl ? null : PlayTest.LoaderNear(path);
                    string answer = await AskFor("This cannot be used", wrong, near, "Choose another…");
                    if (answer == null) return false;
                    if (answer != "near") continue;
                    path = near;
                }
                if (with == PlayWith.U9gl) settings.U9glFolder = path; else settings.LinuxPort = path;
                settings.Save();
                StatusText.Text = $"Play from here uses {path}.";
                return true;
            }
        }

        /// <summary>A problem with a program's place: "near" for the one found close by, "choose", or null.</summary>
        Task<string> AskFor(string title, string wrong, string near, string choose) =>
            near == null ? Ask(title, wrong, (choose, "choose"), ("Cancel", null))
                         : Ask(title, $"{wrong}\n\nThere is one at {near}.", ("Use that one", "near"), (choose, "choose"), ("Cancel", null));

        async Task<bool> FindRebuilt()
        {
            string path = (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "The rebuilt program: u9_clang.exe, or u9_clang.patch" })).FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return false;
            settings.RebuiltProgram = path;
            settings.Save();
            return true;
        }

        /// <summary>Says in a window why the game does not start, and lets the user put it right. True once nothing is in the way.</summary>
        async Task<bool> ReadyToPlay(PlayOptions o)
        {
            while (PlayTest.Problem(o) is string problem)
            {
                StatusText.Text = "Not started: " + problem;
                bool linux = OperatingSystem.IsLinux(), port = o.With is PlayWith.LinuxPort or PlayWith.LinuxPortRebuilt;
                bool rebuilt = port && o.Loader != null && PlayTest.LoaderProblem(o.Loader) == null;        // then it is the program for it that is missing
                bool place = linux && (port || o.With == PlayWith.U9gl && o.U9glFolder != null && PlayTest.U9glProblem(o.U9glFolder) == problem);
                if (!place) { await NotStarted(problem); return false; }
                string near = port && !rebuilt && o.Loader != null ? PlayTest.LoaderNear(o.Loader) : null;
                string answer = await AskFor("The game was not started", problem, near, "Show where it is…");
                if (answer == null) return false;
                if (answer == "near") { settings.LinuxPort = near; settings.Save(); }
                else if (!await (rebuilt ? FindRebuilt() : FindLoader(o.With))) return false;
                o.Loader = settings.LinuxPort;
                o.U9glFolder = settings.U9glFolder;
                o.Rebuilt = settings.RebuiltProgram;
            }
            return true;
        }

        /// <summary>In the status line, and in a window: a game that does not come up must not go unnoticed.</summary>
        async Task NotStarted(string why, string title = "The game was not started")
        {
            StatusText.Text = title + ": " + why;
            await Ask(title, why, ("OK", null));
        }

        async void OnPlayHere(object sender, RoutedEventArgs e) => await PlayFrom(new Point(View.Bounds.Width / 2, View.Bounds.Height / 2), "in the middle of the view");

        /// <summary>F5: at the mouse, or in the middle of the view when the mouse is elsewhere.</summary>
        void PlayAtMouse()
        {
            if (View.MouseAt is { } p) _ = PlayFrom(p, "under the mouse");
            else OnPlayHere(null, null);
        }

        async void OnPlayStart(object sender, RoutedEventArgs e) => await PlayFrom(null, null);

        /// <summary>At a point of the view, or (null) as any new game starts.</summary>
        async Task PlayFrom(Point? at, string where)
        {
            if (game == null || current == null || startingPlay) return;
            if (playing is { HasExited: false }) { await NotStarted("The game started from here before is still running. Close it first."); return; }
            DropKitTemporaries();       // a ghost or wall preview is nothing to stand on
            PlaySpot? spot = null;
            string begins = "as set in Where a new game starts";
            if (at is { } point)
            {
                if (View.KitPointAt(point) is not { } k) { StatusText.Text = $"There is no ground {where} to start on."; return; }
                spot = new PlaySpot(current.Number, (int)MathF.Round(k.MapX), (int)MathF.Round(k.MapY), (int)MathF.Round(k.Z), View.Camera.Yaw);
                begins = $"at ({k.MapX / 128:0.0}, {k.MapY / 128:0.0}) z {spot.Value.Z}{(k.On != null ? $", on {k.On.Called ?? "type " + k.On.Source.Type}" : "")}, {where}";
            }
            startingPlay = true;
            try
            {
                if (!await SavedForPlay()) return;
                var o = new PlayOptions
                {
                    With = settings.PlayWith, Invulnerable = settings.PlayInvulnerable, Fly = settings.PlayFlying,
                    Loader = settings.LinuxPort ?? GamePaths.Find(game.Root, "u9linux"), U9glFolder = settings.U9glFolder, Rebuilt = settings.RebuiltProgram,
                    Mods = settings.PlayWith is PlayWith.U9gl or PlayWith.Wine ? null : TextMods(),
                };
                if (spot == null && NewGameStart.Of(game.Root) is { } start)
                {
                    begins = $"on {start.Place}";
                    if (start.Changed && maps.All(m => m.Number != start.Place.Map)) { await NotStarted($"There is no map {start.Place.Map}, where a new game is to start."); return; }
                }
                if (OperatingSystem.IsLinux() && o.With != PlayWith.Wine && (o.With == PlayWith.U9gl ? o.U9glFolder == null || !Directory.Exists(o.U9glFolder) : o.Loader == null || !File.Exists(o.Loader)))
                {
                    if (!await FindLoader(o.With)) { StatusText.Text = $"Not started: Set the program's place first, with Play > {(o.With == PlayWith.U9gl ? "Where the U9GL build is…" : "Where the Linux port is…")}"; return; }
                    o.Loader = settings.LinuxPort;
                    o.U9glFolder = settings.U9glFolder;
                }
                if (!await ReadyToPlay(o)) return;
                StatusText.Text = "Starting the game…";
                string root = game.Root;
                string folder = await Task.Run(() => PlayTest.Prepare(root, PlayTest.DefaultPlayRoot, spot, o));
                var p = new Process { StartInfo = PlayTest.StartInfo(folder, o), EnableRaisingEvents = true };
                var since = Stopwatch.StartNew();
                p.Exited += (s, a) => { var ran = since.Elapsed; Dispatcher.UIThread.Post(() => PlayEnded(p, folder, o.With, ran)); };
                p.Start();
                playing = p;
                bool multipliers = o.With == PlayWith.LinuxPortRebuilt && TextMod.OtherChanges(File.ReadAllBytes(GamePaths.FindExe(root)), File.ReadAllBytes(Path.Combine(folder, "u9.exe")));
                StatusText.Text = $"A new game starts {begins}. Any key gets the Avatar up; {PlayTest.CheatKeysHelp}. Games saved in it are not kept." +
                                  (multipliers ? " The rebuilt program does not use changed damage multipliers." : "");
                if (Directory.Exists(Path.Combine(folder, "mods"))) ShowModReport(p, folder);
                if (o.With is PlayWith.LinuxPort or PlayWith.LinuxPortRebuilt) WatchPlace(p, folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                await NotStarted(ex.Message);
            }
            finally { startingPlay = false; }
        }

        /// <summary>The loader reads the text mods as it starts: what it says about them follows the message.</summary>
        async void ShowModReport(Process p, string folder)
        {
            string before = StatusText.Text;
            for (int i = 0; i < 20 && playing == p; i++)
            {
                await Task.Delay(500);
                if (PlayTest.ModReport(folder) is not string report) continue;
                await Task.Delay(300);      // it writes one problem after another
                if (playing == p && StatusText.Text == before) StatusText.Text = (PlayTest.ModReport(folder) ?? report) + ".  " + before;
                return;
            }
        }

        /// <summary>A start program may still go somewhere else than the folder made for it; then what is played is another game.</summary>
        async void WatchPlace(Process p, string folder)
        {
            for (int i = 0; i < 6 && playing == p; i++)
            {
                await Task.Delay(500);
                if (playing != p || p.HasExited) return;
                if (PlayTest.PlaysElsewhere(p.Id, folder) is not string there) continue;
                await NotStarted($"The game that came up is not the one from the editor: its start program went to {there} and plays there, with the saved games in that folder. Close it, then set Play > Where the Linux port is… to u9linux itself.", "Another game was started");
                return;
            }
        }

        /// <summary>Under Wine a game that fails ends as quietly as one that was closed, only sooner.</summary>
        static readonly TimeSpan TooSoon = TimeSpan.FromSeconds(8);

        /// <summary>The rebuilt program can end by itself with code 0; nobody closes a game before its first picture.</summary>
        static readonly TimeSpan BeforeThePicture = TimeSpan.FromSeconds(3);

        async void PlayEnded(Process p, string folder, PlayWith with, TimeSpan ran)
        {
            int code = p.ExitCode;
            if (playing == p) playing = null;
            p.Dispose();
            bool wine = with is PlayWith.U9gl or PlayWith.Wine;
            if (wine ? ran > TooSoon : code == 0 && ran > BeforeThePicture) { StatusText.Text = "The game was closed."; return; }
            string said = PlayTest.Complaint(folder) is string c ? ": " + c : ", without a message.";
            await NotStarted($"It ended after {ran.TotalSeconds:0.#} seconds (code {code}){said}\n\nLog: {PlayTest.LogIn(folder)}", "The game stopped");
        }

        /// <summary>The game reads the saved files, so unsaved work is saved first, or left out if so wished. False: do not start.</summary>
        async Task<bool> SavedForPlay()
        {
            var what = Unsaved();
            if (what.Count == 0) return true;
            if (asking) return false;
            asking = true;
            try
            {
                string answer = await Ask("Unsaved changes", $"The game reads the saved files.\n\nNot saved: {string.Join(", ", what)}.", ("Save and play", "save"), ("Play without them", "play"), ("Cancel", null));
                return answer == "play" || answer == "save" && SaveEverything();
            }
            finally { asking = false; }
        }
    }
}
