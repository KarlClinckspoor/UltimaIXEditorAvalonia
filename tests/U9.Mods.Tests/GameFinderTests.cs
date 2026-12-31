using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using U9.Mods;
using Xunit;

namespace U9.Mods.Tests
{
    public sealed class GameFinderTests : IDisposable
    {
        readonly string top = Directory.CreateTempSubdirectory("u9find-").FullName;
        public void Dispose() => Directory.Delete(top, true);

        sealed record Said(string Path) : IInstallRegistry { public string GogFolder(string product) => product == "1207659093" ? Path : null; }

        string Put(string folder, string info = "goggame-1207659093.info", bool upper = false, params string[] without)
        {
            string at = Path.Combine(top, folder);
            Directory.CreateDirectory(at);
            string N(string n) => upper ? n.ToUpperInvariant() : n;
            foreach (var d in new[] { "static", "runtime" }.Except(without)) { Directory.CreateDirectory(Path.Combine(at, N(d))); File.WriteAllText(Path.Combine(at, N(d), "a.1"), d); }
            foreach (var f in new[] { "u9.exe", "Options.ini", info }.Except(without)) File.WriteAllText(Path.Combine(at, N(f)), f);
            return at;
        }

        List<string> Find(string registry = null) => new GameFinder(new Said(registry), GameFinder.LinuxPlaces(top)).Find().Select(g => g.Folder).ToList();

        [Fact]
        public void Games_are_found_in_the_usual_places_and_nothing_else_is_taken_for_one()
        {
            Assert.Empty(Find());
            string a = Put("GOG Games/Ultima IX"), b = Put(".wine/drive_c/Program Files (x86)/GOG Galaxy/Games/Ultima 9", upper: true), c = Put(".local/share/wineprefixes/u9/drive_c/GOG Games/U9");
            string d = Put("Games/mine/drive_c/GOG Games/U9");
            Put("GOG Games/Other", "goggame-1207658000.info");
            Put("GOG Games/No static", without: "static");
            Put("GOG Games/No runtime", without: "runtime");
            Put("GOG Games/No options", without: "Options.ini");
            Put("GOG Games/No program", without: "u9.exe");
            Put(".wine/drive_c/users/me/GOG Games/U9");
            Put("Documents/Ultima IX");
            Put("Games/1/2/3/4/too deep");
            File.WriteAllText(Path.Combine(Put("GOG Games/A file", without: "static"), "static"), "no folder");
            Assert.Equal(new[] { a, b, c, d }.Order(), Find().Order());
            Assert.All(new GameFinder(null, GameFinder.LinuxPlaces(top)).Find(), g => Assert.Equal(GameProgram.Unknown, g.Program));
        }

        [Fact]
        public void What_the_registry_says_is_looked_at_and_a_stale_or_senseless_path_is_no_error()
        {
            string far = Put("elsewhere/D/U9"), near = Put("GOG Games/U9");
            Assert.Equal(new[] { far, near }, Find(far));
            Assert.Equal(new[] { near }, Find(near));                   // once, though both ways lead there
            Assert.Equal(new[] { near }, Find(near + Path.DirectorySeparatorChar).Select(Path.TrimEndingDirectorySeparator));
            foreach (var bad in new[] { Path.Combine(top, "gone"), "", "\0", Path.Combine(top, "GOG Games") }) Assert.Equal(new[] { near }, Find(bad));
            Assert.Null(OperatingSystem.IsWindows() ? null : new WindowsRegistry().GogFolder("1207659093"));
        }

        [Fact]
        public void Links_are_not_followed_in_circles_and_unreadable_folders_are_passed_over()
        {
            if (!OperatingSystem.IsLinux()) return;
            string real = Put("disk/U9"), other = Put("GOG Games/U9");
            Directory.CreateSymbolicLink(Path.Combine(top, "GOG Games", "linked"), real);
            Directory.CreateSymbolicLink(Path.Combine(top, "GOG Games", "again"), other);
            Directory.CreateSymbolicLink(Path.Combine(top, "GOG Games", "round"), Path.Combine(top, "GOG Games"));
            Directory.CreateSymbolicLink(Path.Combine(top, "GOG Games", "self"), Path.Combine(top, "GOG Games", "self"));
            string shut = Path.Combine(top, "GOG Games", "shut");
            Directory.CreateDirectory(shut);
            File.SetUnixFileMode(shut, UnixFileMode.None);
            try { Assert.Equal(new[] { GameFinder.RealPath(other), GameFinder.RealPath(real) }, Find().Select(GameFinder.RealPath)); }
            finally { File.SetUnixFileMode(shut, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        }

        [Fact]
        public void A_copy_is_whole_can_be_written_to_and_is_known_as_a_copy()
        {
            string game = Put("GOG Games/U9", upper: true), exe = Path.Combine(game, "U9.EXE");
            File.SetAttributes(exe, File.GetAttributes(exe) | FileAttributes.ReadOnly);
            Directory.CreateDirectory(Path.Combine(game, "Movies"));
            File.WriteAllText(Path.Combine(game, "Movies", "intro.dat"), "film");
            string to = GameCopy.PlaceIn(top);
            var parts = new List<double>();
            GameCopy.Make(game, to, parts.Add);
            Assert.Equal(1, parts[^1]);
            Assert.Equal(parts.Order(), parts);
            Assert.Equal("static", File.ReadAllText(Path.Combine(to, "static", "a.1")));
            Assert.Equal("film", File.ReadAllText(Path.Combine(to, "Movies", "intro.dat")));
            Assert.True(Directory.Exists(Path.Combine(to, "savegame")));
            File.WriteAllText(Path.Combine(to, "U9.EXE"), "written");
            Assert.Equal("u9.exe", File.ReadAllText(exe));
            Assert.Equal((true, game), (GameFinder.Recognise(to, "").IsCopy, GameCopy.SourceOf(to)));
            Assert.False(GameFinder.Recognise(game, "").IsCopy);
            Assert.NotEqual(to, GameCopy.PlaceIn(top));
            File.SetAttributes(exe, FileAttributes.Normal);
        }

        [Fact]
        public void A_cancelled_or_refused_copy_leaves_nothing_behind()
        {
            string game = Put("GOG Games/U9"), to = Path.Combine(top, "copy");
            var before = Directory.GetFileSystemEntries(top, "*", SearchOption.AllDirectories).Order().ToList();
            using var stop = new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(() => GameCopy.Make(game, to, _ => stop.Cancel(), stop.Token));
            Assert.Contains("inside", Assert.Throws<IOException>(() => GameCopy.Make(game, Path.Combine(game, "copy"))).Message);
            Assert.Contains("already", Assert.Throws<IOException>(() => GameCopy.Make(game, Path.Combine(top, "GOG Games"))).Message);
            Assert.Contains("GB", GameCopy.Problem(game, to, long.MaxValue / 2));
            Assert.Equal(before, Directory.GetFileSystemEntries(top, "*", SearchOption.AllDirectories).Order());
            if (!OperatingSystem.IsLinux()) return;
            Directory.CreateSymbolicLink(Path.Combine(game, "up"), game);
            GameCopy.Make(game, to);
            Assert.False(Directory.Exists(Path.Combine(to, "up")));
        }

        [Fact]
        public void The_releases_own_words_about_its_limits_are_shown()
        {
            const string notes = "# U9\n\n## Known limits\r\n\r\n* No **widescreen** sizes.\r\n* Save away from `ships`.\r\n\r\n## Remove it\r\n* Delete.\r\n";
            Assert.Equal("• No widescreen sizes.\n• Save away from ships.", ClangBuild.LimitsIn(notes));
            Assert.Null(ClangBuild.LimitsIn("## What is new\n* a"));
            Assert.Null(ClangBuild.LimitsIn(null));
            var r = new ClangBuild.Release("1.0", "p", "u", "s", ClangBuild.LimitsIn(notes));
            string text = ClangBuild.KnownProblems(null, r, true);
            Assert.Contains("beta", text);
            Assert.Contains("signed", text);
            Assert.Contains("Wizard Eye", text);
            Assert.Contains("away from ships", text);
            Assert.DoesNotContain("black bars", text);
            Assert.DoesNotContain("Delete", text);
            Assert.Contains("black bars", ClangBuild.KnownProblems(null, null, false));
        }
    }
}
