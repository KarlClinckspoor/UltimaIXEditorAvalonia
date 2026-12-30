using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The work of Open Lantern Isle in the Examples tab: the sample in a copy of the game.</summary>
    public sealed class SampleGameTests : IDisposable
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        readonly string work = Directory.CreateTempSubdirectory("u9sample").FullName;
        string Source => Path.Combine(work, "game");
        string Folder => Path.Combine(work, "made", "lantern-isle");

        /// <summary>A game folder with what building needs: without sound, films, pictures and models, which fill a gigabyte.</summary>
        public SampleGameTests()
        {
            foreach (var d in new[] { "static", "runtime" })
            {
                Directory.CreateDirectory(Path.Combine(Source, d));
                foreach (var f in Directory.EnumerateFiles(Path.Combine(game.Root, d)))
                    if (new FileInfo(f).Length < 25_000_000 && !Path.GetFileName(f).StartsWith("texture", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".orig"))
                        File.Copy(f, Path.Combine(Source, d, Path.GetFileName(f)));
            }
            File.Copy(GamePaths.FindExe(game.Root), Path.Combine(Source, "u9.exe"));
        }

        public void Dispose() => Directory.Delete(work, true);

        static string Names => Path.Combine(Directory.GetParent(game.Root).FullName, "names", "trigger-names.txt");

        static Dictionary<string, (long, DateTime)> State(string root) =>
            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => (new FileInfo(f).Length, File.GetLastWriteTimeUtc(f)));

        [Fact]
        public void TheSampleIsMadeFromTheOriginalFilesAndLeavesTheGameAlone()
        {
            // the user's own work: a changed file with its .orig, a map of their own with the sample's number, a text mod, a saved game
            string types = GamePaths.Find(Source, "static/types.dat");
            var original = File.ReadAllBytes(types);
            File.Move(types, types + ".orig");
            File.WriteAllBytes(types, new byte[original.Length]);
            NewMap.Create(Source, new NewMapOptions(SampleAdventure.Map, "Mine", 64));
            Directory.CreateDirectory(Path.Combine(Source, "mods", "mine"));
            File.WriteAllText(Path.Combine(Source, "mods", "mine", "a.txt"), "a");
            Directory.CreateDirectory(Path.Combine(Source, "savegame"));
            File.WriteAllText(Path.Combine(Source, "savegame", "one"), "1");
            var before = State(Source);

            var parts = new List<double>();
            SampleGame.Make(Source, Folder, Names, parts.Add);

            Assert.Equal(before, State(Source));
            Assert.Equal(1, parts[^1], 6);
            Assert.Equal(Path.GetFullPath(Source), SampleGame.SourceOf(Folder));
            Assert.Null(SampleGame.SourceOf(Source));
            Assert.Equal("Lantern Isle", GameFolder.TryOpen(Folder).Maps().Single(m => m.Number == SampleAdventure.Map).Name);
            Assert.Equal(original, File.ReadAllBytes(GamePaths.Find(Folder, "static/types.dat")));
            var things = ObjectMap.Load(GamePaths.Find(Folder, $"runtime/nonfixed.{SampleAdventure.Map}"), ObjectFileKind.Nonfixed).Objects;
            Assert.Contains(things, o => o.Type == 1886);                       // the crates of the house
            Assert.DoesNotContain(things, o => o.Type != Spawns.ZoneType && (o.Flags & 0x40100) == 0x40100);        // nobody would show them
            Assert.False(SampleGame.LacksFurniture(Folder));
            var start = NewGameStart.Of(Folder).Value;
            Assert.Equal((SampleAdventure.Map, true), (start.Place.Map, start.Changed));
            Assert.Equal(new[] { "bram.txt", "names.txt", "orla.txt", "pip.txt" }, Directory.GetFiles(Path.Combine(Folder, "mods", "lantern-isle", "dialogue")).Select(Path.GetFileName).Order());
            Assert.False(Directory.Exists(Path.Combine(Folder, "mods", "mine")));
            Assert.Empty(Directory.GetFiles(Path.Combine(Folder, "savegame")));
            Assert.Throws<InvalidOperationException>(() => SampleGame.Make(Folder, Path.Combine(work, "again"), Names));

            // cancelled halfway, the one that is there stays, with what was changed in it; made to the end, it is new
            string mine = Path.Combine(Folder, "static", "mine.txt");
            File.WriteAllText(mine, "changed");
            using (var stop = new CancellationTokenSource())
                Assert.ThrowsAny<OperationCanceledException>(() => SampleGame.Make(Source, Folder, Names, done => { if (done > 0.5) stop.Cancel(); }, stop.Token));
            Assert.True(File.Exists(mine));
            Assert.False(Directory.Exists(Folder + ".part"));
            SampleGame.Make(Source, Folder, Names);
            Assert.False(File.Exists(mine));
        }

        [Fact]
        public void AFolderOfTheUsersIsNeverReplaced()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "mine.txt"), "mine");
            Assert.Throws<IOException>(() => SampleGame.Make(Source, Folder, Names));
            Assert.Equal("mine", File.ReadAllText(Path.Combine(Folder, "mine.txt")));
            File.Delete(Path.Combine(Source, "u9.exe"));
            Assert.NotNull(SampleGame.Problem(Source));
        }
    }
}
