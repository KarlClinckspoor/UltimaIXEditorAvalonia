using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The folder "Play from here" runs the game in, on a small made-up game folder (no game files needed).</summary>
    public sealed class PlayTestTests : IDisposable
    {
        readonly string top = Path.Combine(Path.GetTempPath(), "u9play-" + Guid.NewGuid().ToString("N"));
        string Game => Path.Combine(top, "game");
        string Play => Path.Combine(top, "play");
        static readonly PlaySpot Spot = new PlaySpot(9, 59776, 64640, 3000);

        public PlayTestTests()
        {
            foreach (var d in new[] { "static", "runtime", "Movies", "savegame" }) Directory.CreateDirectory(Path.Combine(Game, d));
            Put("u9.exe", "MZ original"); Put("Options.ini", "[Game]\r\nGame Rasterizer=2\r\nGameScreenDepth=32\r\n");
            Put("Default.kmp", "[CHEAT COMMANDS]\r\n\r\n[COMMENTS]\r\n");
            Put("static/fixed.9", "fixed"); Put("runtime/nonfixed.9", "nonfixed"); Put("savegame/u9game1.sav", "save");
            Put("Movies/Column.dat", "logo"); Put("Movies/intro.dat", "intro"); Put("Movies/raven.dat", "raven");
        }

        public void Dispose() { try { Directory.Delete(top, true); } catch (IOException) { } }

        void Put(string name, string text) => File.WriteAllText(Path.Combine(Game, name), text, Encoding.Latin1);
        static string Read(string folder, string name) => File.ReadAllText(Path.Combine(folder, name), Encoding.Latin1);

        [Fact]
        public void The_run_is_a_new_game_without_the_opening_movies()
        {
            if (!OperatingSystem.IsLinux()) return;
            string f = PlayTest.Prepare(Game, Play, Spot, new PlayOptions());
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(f, "savegame")));
            Assert.Equal(new[] { "raven.dat" }, Directory.GetFiles(Path.Combine(f, "Movies")).Select(Path.GetFileName));
            Assert.Equal("fixed", Read(f, "static/fixed.9"));
            Assert.Equal("nonfixed", Read(f, "runtime/nonfixed.9"));
        }

        [Fact]
        public void What_the_game_writes_does_not_reach_the_game_folder()
        {
            if (!OperatingSystem.IsLinux()) return;
            string f = PlayTest.Prepare(Game, Play, Spot, new PlayOptions());
            foreach (var n in new[] { "runtime/nonfixed.9", "Options.ini", "Default.kmp", "u9.exe", "savegame/u9game1.sav", "runtime/temp" }) File.WriteAllText(Path.Combine(f, n), "written");
            Assert.Equal("nonfixed", Read(Game, "runtime/nonfixed.9"));
            Assert.Equal("save", Read(Game, "savegame/u9game1.sav"));
            Assert.Equal("MZ original", Read(Game, "u9.exe"));
            Assert.Contains("Rasterizer=2", Read(Game, "Options.ini"));
            Assert.DoesNotContain("pass_one_hour", Read(Game, "Default.kmp"));
            Assert.False(File.Exists(Path.Combine(Game, "runtime/temp")));
        }

        [Fact]
        public void Old_runs_are_removed_but_not_the_files_behind_their_links_nor_a_running_game()
        {
            if (!OperatingSystem.IsLinux()) return;
            string ended = PlayTest.Prepare(Game, Play, Spot, new PlayOptions()), running = PlayTest.Prepare(Game, Play, Spot, new PlayOptions());
            File.WriteAllText(Path.Combine(running, "u9editor-play.txt"), Environment.ProcessId.ToString());
            string foreign = Path.Combine(Play, "play-notes");
            Directory.CreateDirectory(foreign);
            Directory.CreateDirectory(ended);
            File.WriteAllText(Path.Combine(ended, "u9editor-play.txt"), "");
            PlayTest.RemoveEnded(Play);
            Assert.False(Directory.Exists(ended));
            Assert.True(Directory.Exists(running));
            Assert.True(Directory.Exists(foreign));
            Assert.Equal("fixed", Read(Game, "static/fixed.9"));
        }

        [Fact]
        public void The_script_sends_the_avatar_to_the_spot_and_switches_the_cheats()
        {
            string plain = PlayTest.Calls(Spot, new PlayOptions()), both = PlayTest.Calls(Spot, new PlayOptions { Invulnerable = true, Fly = true });
            Assert.Contains("4DF250 ecx=9\n", plain);
            Assert.Contains("(59776.0,64640.0,3008.0)", plain);
            Assert.DoesNotContain("49B7", plain);
            Assert.Contains("49B7C0", both);
            Assert.Contains("49B7F0", both);
        }

        [Fact]
        public void Cheat_keys_leave_the_players_own_bindings_alone()
        {
            string k = PlayTest.WithCheatKeys("ctrl+h = my_own\r\n[CHEAT COMMANDS]\r\n");
            Assert.DoesNotContain("pass_one_hour", k);
            Assert.EndsWith("[CHEAT COMMANDS]\r\nctrl+y = toggle_avatar_fly\r\n", k);
            Assert.Equal(k, PlayTest.WithCheatKeys(k));
        }

        [Fact]
        public void U9gl_gets_its_files_and_the_start_point()
        {
            if (!OperatingSystem.IsLinux()) return;
            string u = Path.Combine(top, "u9gl build");
            Directory.CreateDirectory(u);
            foreach (var n in new[] { "dsound.dll", "u9log.dll" }) File.WriteAllText(Path.Combine(u, n), n);
            var o = new PlayOptions { With = PlayWith.U9gl, U9glFolder = u, Invulnerable = true };
            Assert.Contains("u9gl.ini", PlayTest.Problem(o));
            File.WriteAllText(Path.Combine(u, "u9gl.ini"), "gl_aa = 1\n");
            Assert.Contains("start_at", PlayTest.Problem(o));
            File.WriteAllText(Path.Combine(u, "u9gl.ini"), "start_at =\n");
            Assert.Null(PlayTest.Problem(o));
            string f = PlayTest.Prepare(Game, Play, Spot, o);
            Assert.Contains("\nstart_at = 9,59776,64640,3008\nstart_fly = 0\nstart_god = 1\n", Read(f, "u9gl/u9gl.ini"));
            Assert.Equal("dsound.dll", Read(f, "dsound.dll"));
            Assert.Contains("Game Rasterizer=3\r\nGameScreenDepth=16", Read(f, "Options.ini"));
        }

        [Fact]
        public void The_loader_runs_in_the_folder_and_its_messages_are_kept()
        {
            if (!OperatingSystem.IsLinux()) return;
            string loader = Path.Combine(top, "my loader");
            File.WriteAllText(loader, "#!/bin/sh\necho \"test: noise\"\necho \"u9linux: $1 in $(basename \"$PWD\"), window $U9_WINDOW\" >&2\ntest -f \"$U9_TEST\"\n");
            File.SetUnixFileMode(loader, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var o = new PlayOptions { Loader = loader };
            Assert.Null(PlayTest.Problem(o));
            string f = PlayTest.Prepare(Game, Play, Spot, o);
            using var p = Process.Start(PlayTest.StartInfo(f, o));
            Assert.True(p.WaitForExit(10000));
            Assert.Equal(0, p.ExitCode);
            Assert.Equal($"u9linux: u9.exe in {Path.GetFileName(f)}, window 1", PlayTest.Complaint(f));
            o.With = PlayWith.LinuxPortRebuilt;
            Assert.NotNull(PlayTest.Problem(o));
            File.WriteAllText(Path.Combine(top, "u9_hybrid.exe"), "MZ");
            Assert.Null(PlayTest.Problem(o));
        }
    }
}
