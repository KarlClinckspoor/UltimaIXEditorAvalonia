using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The folder "Play from here" runs the game in, on a small made-up game folder (no game files needed).</summary>
    public sealed class PlayTestTests : IDisposable
    {
        readonly string top = Path.Combine(Path.GetTempPath(), "u9play-" + Guid.NewGuid().ToString("N")[..8]);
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
        public void The_saved_games_of_text_mods_stay_out_of_the_run()
        {
            if (!OperatingSystem.IsLinux()) return;
            Directory.CreateDirectory(Path.Combine(Game, "savegame_mymod"));
            Put("savegame_mymod/u9game1.sav", "save");
            string f = PlayTest.Prepare(Game, Play, Spot, new PlayOptions());
            Assert.False(Directory.Exists(Path.Combine(f, "savegame_mymod")));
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
            Assert.Contains("5BEC10 ecx=0x13206D8\n", plain);
            Assert.Contains("(59776.0,64640.0,3008.0) (1.0,0.0,0.0,0.0)", plain);
            // the game turns counter-clockwise: tried, this one walks east
            Assert.Contains("(0.70711,0.0,0.0,-0.70711)", PlayTest.Calls(Spot with { Facing = 90 }, new PlayOptions()));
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
        public void A_folder_with_a_path_too_long_for_the_game_is_refused()
        {
            if (!OperatingSystem.IsLinux()) return;
            var o = new PlayOptions { With = PlayWith.Wine };
            File.WriteAllBytes(Path.Combine(Game, "u9.exe"), MadeUpExe());
            string deep = Path.Combine(top, new string('d', 60));
            Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => PlayTest.Prepare(Game, deep, Spot, o)).Message);
            Assert.False(Directory.Exists(Path.Combine(deep, "play-1")));
            PlayTest.Prepare(Game, deep, Spot, new PlayOptions());       // the Linux port goes by other paths
        }

        /// <summary>A made-up program with what the start needs at its places: .text at 401000, and room for one more section.</summary>
        static byte[] MadeUpExe()
        {
            const int raw = 0x400, size = 0x1E0000;
            var b = new byte[raw + size + 0x33];        // something behind the last section too, as u9.exe has
            void I(int at, int v) => BitConverter.GetBytes(v).CopyTo(b, at);
            b[0] = (byte)'M'; b[1] = (byte)'Z'; I(0x3C, 0x80);
            b[0x80] = (byte)'P'; b[0x81] = (byte)'E'; b[0x86] = 1; b[0x94] = 0xE0;
            I(0x98 + 28, 0x400000); I(0x98 + 32, 0x1000); I(0x98 + 36, 0x200); I(0x98 + 56, 0x1000 + size); I(0x98 + 60, raw);
            I(0x178 + 8, size); I(0x178 + 12, 0x1000); I(0x178 + 16, size); I(0x178 + 20, raw);
            foreach (var (va, hex) in new[] { (0x5D6FBA, "FF1574037400"), (0x4DF250, "6AFF68ABD07200"), (0x5BEC10, "33C0BAFFFF00"), (0x49ED20, "558BEC6AFF682CB17200"), (0x49B7C0, "8B442418A820"), (0x49B7F0, "64A1000000006AFF") })
                Convert.FromHexString(hex).CopyTo(b, va - 0x401000 + raw);
            return b;
        }

        [Fact]
        public void The_original_program_gets_the_start_point_in_the_runs_copy_only()
        {
            if (!OperatingSystem.IsLinux()) return;
            var o = new PlayOptions { With = PlayWith.Wine, Fly = true };
            Assert.Contains("1.19f", Assert.Throws<InvalidOperationException>(() => PlayTest.Prepare(Game, Play, Spot, o)).Message);
            var exe = MadeUpExe();
            File.WriteAllBytes(Path.Combine(Game, "u9.exe"), exe);
            Put("dsound.dll", "U9GL");
            string f = PlayTest.Prepare(Game, Play, Spot, o);
            Assert.False(File.Exists(Path.Combine(f, "dsound.dll")));
            Assert.Contains("Game Rasterizer=2", Read(f, "Options.ini"));       // drawn as the player set it
            Assert.Equal(exe, File.ReadAllBytes(Path.Combine(Game, "u9.exe")));

            var with = File.ReadAllBytes(Path.Combine(f, "u9.exe"));
            const int loop = 0x5D6FBA - 0x401000 + 0x400, table = 0x178 + 40;
            Assert.Equal((2, 0), ((int)with[0x86], with.Length % 0x200));
            int rva = BitConverter.ToInt32(with, table + 12), raw = BitConverter.ToInt32(with, table + 20);
            Assert.Equal((0x1E1000, 0x1E0600), (rva, raw));
            Assert.Equal(0x1E2000, BitConverter.ToInt32(with, 0x98 + 56));
            Assert.Equal(0xE8, with[loop]);
            Assert.Equal(0x400000 + rva + 44, 0x5D6FBA + 5 + BitConverter.ToInt32(with, loop + 1));       // to the code behind its data
            Assert.Equal((9, 59776f, 64640f, 3008f, 2), (BitConverter.ToInt32(with, raw + 8), BitConverter.ToSingle(with, raw + 12), BitConverter.ToSingle(with, raw + 16), BitConverter.ToSingle(with, raw + 20), BitConverter.ToInt32(with, raw + 40)));
            foreach (int at in new[] { 0x86, 0x98 + 56, 0x98 + 57, 0x98 + 58 }.Concat(Enumerable.Range(table, 40)).Concat(Enumerable.Range(loop, 6))) with[at] = exe[at];
            Assert.Equal(exe, with[..exe.Length]);                              // nothing else is changed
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
            o.Rebuilt = Path.Combine(top, "elsewhere.exe");
            Assert.NotNull(PlayTest.Problem(o));
            File.WriteAllText(o.Rebuilt, "MZ");
            Assert.Null(PlayTest.Problem(o));
            Assert.Contains(o.Rebuilt, PlayTest.StartInfo(f, o).ArgumentList);
            string beside = Path.Combine(top, "u9_hybrid.exe");
            File.WriteAllText(beside, "MZ");
            Assert.Null(PlayTest.Problem(o));
            Assert.Contains(beside, PlayTest.StartInfo(f, o).ArgumentList);
        }

        /// <summary>A patch with one piece, as the clang build's packages have it.</summary>
        static byte[] SmallPatch(byte[] program, byte[] result)
        {
            var s = new MemoryStream();
            var w = new BinaryWriter(s);
            w.Write("U9PATCH1"u8); w.Write(program.Length); w.Write(SHA256.HashData(program)); w.Write(result.Length); w.Write(SHA256.HashData(result));
            w.Write(1); w.Write(0); w.Write(result.Length); w.Write(result);
            return s.ToArray();
        }

        [Fact]
        public void The_release_has_only_the_patch_and_the_run_gets_the_program_made_from_the_unchanged_one()
        {
            if (!OperatingSystem.IsLinux()) return;
            string loader = Path.Combine(top, "u9linux"), patch = Path.Combine(top, "u9_clang.patch");
            File.WriteAllBytes(loader, new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F' });
            var o = new PlayOptions { Loader = loader, With = PlayWith.LinuxPortRebuilt };
            Assert.Contains("u9_clang.patch", PlayTest.Problem(o));
            File.WriteAllBytes(patch, SmallPatch(File.ReadAllBytes(Path.Combine(Game, "u9.exe")), Encoding.ASCII.GetBytes("MZ rebuilt program")));
            Assert.Null(PlayTest.Problem(o));
            // the mod manager's program is not what the patch takes; and a rebuilt program in the game folder must not be written through a link
            Put("u9-mod.exe", "MZ modded!!"); Put("u9_clang.exe", "MZ the player's"); Put("custom.kmp", "keys");
            string f = PlayTest.Prepare(Game, Play, Spot, o);
            Assert.Equal("MZ rebuilt program", Read(f, "u9_clang.exe"));
            Assert.Equal("MZ modded!!", Read(f, "u9.exe"));
            Assert.Equal("u9_clang.exe", PlayTest.StartInfo(f, o).ArgumentList[^1]);
            File.WriteAllText(Path.Combine(f, "custom.kmp"), "written");
            Assert.Equal(("MZ the player's", "keys"), (Read(Game, "u9_clang.exe"), Read(Game, "custom.kmp")));
            Put("u9.exe", "MZ something else");
            Assert.Contains("1.19f", Assert.Throws<InvalidDataException>(() => PlayTest.Prepare(Game, Play, Spot, o)).Message);
        }

        [Fact]
        public void The_rebuilt_program_gets_the_map_it_begins_on_also_in_the_example_that_lacks_it()
        {
            if (!OperatingSystem.IsLinux()) return;
            string exe = U9.Mods.GamePaths.FindExe(GameFolder.FindNear(AppContext.BaseDirectory).Root), source = Path.Combine(top, "source");
            File.Copy(exe, Path.Combine(Game, "u9.exe"), true);
            string loader = Path.Combine(top, "u9linux");
            File.WriteAllBytes(loader, new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F' });
            File.WriteAllText(Path.Combine(top, "u9_clang.exe"), "MZ");
            var o = new PlayOptions { Loader = loader, With = PlayWith.LinuxPortRebuilt };
            Assert.Contains("map 14", Assert.Throws<InvalidOperationException>(() => PlayTest.Prepare(Game, Play, Spot, o)).Message);
            Assert.Empty(Directory.GetDirectories(Play));
            foreach (var f in new[] { "static/terrain.14", "static/fixed.14", "runtime/NONFIXED.14" })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, f)));
                File.WriteAllText(Path.Combine(source, f), "of the source");
            }
            Put("u9editor-sample.txt", source);
            string run = PlayTest.Prepare(Game, Play, Spot, o);
            foreach (var f in new[] { "static/terrain.14", "static/fixed.14", "runtime/nonfixed.14" }) Assert.Equal("of the source", Read(run, f));
            Assert.Equal("fixed", Read(run, "static/fixed.9"));
            File.WriteAllText(Path.Combine(run, "runtime/nonfixed.14"), "written by the game");
            Assert.Equal("of the source", Read(source, "runtime/NONFIXED.14"));
            Assert.False(File.Exists(Path.Combine(Game, "static", "fixed.14")));
            // the original program begins where the example says, and needs no other map
            o.With = PlayWith.LinuxPort;
            Assert.False(File.Exists(Path.Combine(PlayTest.Prepare(Game, Play, Spot, o), "static", "fixed.14")));
        }

        [Fact]
        public void A_start_script_with_a_game_folder_of_its_own_is_refused_and_the_program_near_it_found()
        {
            string script = Path.Combine(top, "record.sh"), program = Path.Combine(top, "port", "out", "bin", "linux", "u9linux");
            File.WriteAllText(script, "#!/bin/bash\n# cd is only talked about here\nL=x\nexport A=1; cd /some/game && exec \"$L\" \"$@\"\n");
            Assert.Contains("folder of its own", PlayTest.LoaderProblem(script));
            Assert.Contains("folder of its own", PlayTest.Problem(new PlayOptions { Loader = script }));
            Assert.Null(PlayTest.LoaderNear(script));
            Directory.CreateDirectory(Path.GetDirectoryName(program));
            File.WriteAllBytes(program, new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 1 });
            Assert.Equal(program, PlayTest.LoaderNear(script));
            File.WriteAllText(script, "#!/bin/bash\n# cd /some/game\nexec /opt/abcd /x \"$@\"\n");
            Assert.Null(PlayTest.LoaderProblem(script));
            Assert.Contains("not a program", PlayTest.LoaderProblem(Path.Combine(Game, "u9.exe")));
            Assert.Contains("not there", PlayTest.LoaderProblem(Path.Combine(top, "none")));
            Assert.Contains("no u9log.dll", PlayTest.U9glProblem(Game));
        }

        [Fact]
        public void A_program_that_goes_to_another_folder_is_noticed()
        {
            if (!OperatingSystem.IsLinux()) return;
            Process Run(string folder) => Process.Start(new ProcessStartInfo("/bin/sleep", "20") { WorkingDirectory = folder });
            using var here = Run(Play is var play && Directory.CreateDirectory(play) != null ? play : null);
            using var there = Run(Game);
            try
            {
                Assert.Null(PlayTest.PlaysElsewhere(here.Id, Play));
                Assert.Equal(Path.GetFullPath(Game), PlayTest.PlaysElsewhere(there.Id, Play));
            }
            finally { here.Kill(); there.Kill(); }
        }
    }
}
