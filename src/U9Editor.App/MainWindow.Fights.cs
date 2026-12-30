using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Creature fights, from the Examples menu: what <see cref="CreatureFightWindow"/> needs of the open game.</summary>
    public partial class MainWindow
    {
        CreatureFightWindow fights;

        void OnCreatureFights(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open your game folder first (File > Open game folder…)."; return; }
            if (fights != null) { fights.Activate(); return; }
            fights = new CreatureFightWindow(ReadyToFight, StartFight);
            fights.Closed += (s, a) => fights = null;
            fights.Show(this);
        }

        /// <summary>Asks about unsaved work and, once, where the port is. Null when fights can start, "" when it was called off, else why not.</summary>
        async Task<string> ReadyToFight()
        {
            if (game == null) return "No game folder is open.";
            if (startingPlay || playing is { HasExited: false }) return "The game started from the editor is still running: close it first.";
            if (!await SavedForPlay()) return "";
            var o = FightOptions();
            if (OperatingSystem.IsLinux() && (o.Loader == null || !File.Exists(o.Loader)))
            {
                if (!await FindLoader(PlayWith.LinuxPort)) return "";
                o = FightOptions();
            }
            return PlayTest.Problem(o);
        }

        PlayOptions FightOptions() => new()
        {
            With = PlayWith.LinuxPort, Invulnerable = true, Loader = settings.LinuxPort ?? GamePaths.Find(game.Root, "u9linux"), Mods = TextMods(),
        };

        async Task<(Process Game, string Folder, (string, string) Names)> StartFight(CreatureFight f)
        {
            var o = FightOptions();
            string root = game.Root;
            var names = CreatureFights.NamesIn(root, f);
            startingPlay = true;
            try
            {
                string folder = await Task.Run(() => CreatureFights.Prepare(root, PlayTest.DefaultPlayRoot, f, o));
                playing = Process.Start(PlayTest.StartInfo(folder, o));
                return (playing, folder, names);
            }
            finally { startingPlay = false; }
        }
    }
}
