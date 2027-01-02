using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using U9.Mods;
using Xunit;

namespace U9.Mods.Tests
{
    /// <summary>
    /// The manager's promises about files it did not write itself: small made-up game folders, so these run without the
    /// game. Two folders with one executable, edits between two applies, and changes cut off half way.
    /// </summary>
    public sealed class InstallTests : IDisposable
    {
        const string A = "static/a.dat", B = "static/b.dat";
        readonly string root = Path.Combine(Path.GetTempPath(), "u9install-" + Guid.NewGuid().ToString("N"));
        string Home => Path.Combine(root, "home");

        public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

        static byte[] Fill(byte value, int length = 64) => Enumerable.Repeat(value, length).ToArray();

        string Folder(string name)
        {
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(Path.Combine(dir, "static"));
            File.WriteAllBytes(Path.Combine(dir, "u9.exe"), Fill(7, 256));
            File.WriteAllBytes(Path.Combine(dir, A), Fill(1));
            File.WriteAllBytes(Path.Combine(dir, B), Fill(2));
            return dir;
        }

        static ModPackage Mod(string id, params (string Path, byte[] Original, byte[] Edited)[] files) =>
            ModMaker.Make(new ModPackage { Id = id, Name = id, Authors = { "test" }, MadeWith = "tests" },
                files.Select(f => (f.Path, (Func<byte[]>)(() => f.Original), (Func<byte[]>)(() => f.Edited))), null);

        static byte[] Bytes(string dir, string path) => File.ReadAllBytes(Path.Combine(dir, path));

        static void AssertOk(StackResult r) => Assert.True(r.Ok, string.Join("; ", r.Clashes));

        string JournalFile() => Directory.EnumerateFiles(Home, "journal-*.json").Single();

        // ---- maps of their own

        const string T = "static/terrain.91", N = "runtime/nonfixed.91";

        static ModPackage Adding(string id, params (string Path, byte[] Content)[] files) =>
            ModMaker.Make(new ModPackage { Id = id, Name = id }, Array.Empty<(string, Func<byte[]>, Func<byte[]>)>(), null, null,
                files.Select(f => (f.Path, (Func<byte[]>)(() => f.Content))));

        [Fact]
        public void ANewMapIsPutInAndTakenOutAgain()
        {
            string dir = Folder("game");
            Directory.CreateDirectory(Path.Combine(dir, "Runtime"));
            var ms = new MemoryStream();
            Adding("mod.map", (T, Fill(3, 5000)), (N, Fill(4))).Write(ms);
            ms.Position = 0;
            var map = ModPackage.Read(ms);
            Assert.Equal("new map 91", map.Summary());
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { map, Mod("mod.a", (A, Fill(1), Fill(9))) }));
            Assert.Equal(Fill(3, 5000), Bytes(dir, T));
            Assert.Equal(Fill(4), Bytes(dir, "Runtime/nonfixed.91"));      // in the folder that is there, whatever its case
            Assert.Empty(new GameInstall(dir, Home).ChangedSince());
            AssertOk(new GameInstall(dir, Home).Apply(new[] { map }));      // again, by another run of the manager
            Assert.Equal(Fill(1), Bytes(dir, A));
            Assert.True(File.Exists(Path.Combine(dir, T)));

            File.WriteAllBytes(Path.Combine(dir, T), Fill(8));              // edited since: not thrown away unasked
            Assert.Equal(new[] { T }, g.Original().Drifted);
            Assert.Equal(new[] { T }, ModMaker.NewMapFiles(dir, Home).Select(f => f.Path));
            File.Delete(Path.Combine(dir, "Runtime/nonfixed.91"));          // deleted by hand: no trouble
            AssertOk(g.Original(overwriteChanged: true));
            Assert.False(File.Exists(Path.Combine(dir, T)));
            Assert.False(File.Exists(Path.Combine(dir, GameInstall.MarkerName)));
        }

        // ---- conversations for the Linux port

        const string C = "mods/isle/dialogue/orla.txt";
        static byte[] Utf(string s) => System.Text.Encoding.UTF8.GetBytes(s);

        [Fact]
        public void ConversationsArePutInAndTakenOutWithTheirFolders()
        {
            string dir = Folder("game");
            var ms = new MemoryStream();
            Adding("mod.isle", (C, Utf("program 6F17B0\n")), ("mods/isle/dialogue/names.txt", Utf("name flag A = 500\n"))).Write(ms);
            ms.Position = 0;
            var isle = ModPackage.Read(ms);
            Assert.Equal("2 conversation files for the Linux port", isle.Summary());
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { isle }));
            Assert.Equal(Utf("program 6F17B0\n"), Bytes(dir, C));
            AssertOk(new GameInstall(dir, Home).Apply(new[] { isle }));
            File.WriteAllText(Path.Combine(dir, C), "mine");
            Assert.Equal(new[] { C }, g.Original().Drifted);
            AssertOk(g.Original(overwriteChanged: true));
            Assert.False(Directory.Exists(Path.Combine(dir, "mods/isle")));
            Assert.True(Directory.Exists(Path.Combine(dir, "mods")));

            // what else is in the folder stays
            AssertOk(g.Apply(new[] { isle }));
            File.WriteAllText(Path.Combine(dir, "mods/isle/notes.md"), "mine");
            AssertOk(g.Original());
            Assert.Equal(new[] { "notes.md" }, Directory.EnumerateFileSystemEntries(Path.Combine(dir, "mods/isle")).Select(Path.GetFileName));
        }

        [Fact]
        public void TwoFilesForOneConversationClash()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            var one = Adding("mod.one", (C, Utf("conversation Orla\nprogram 6F17B0 # x\n")));
            Assert.Contains("the same conversation", g.Apply(new[] { one, Adding("mod.two", ("mods/two/dialogue/o.txt", Utf("program 6f17b0\n"))) }).Clashes.Single());
            Assert.Contains("another name", g.Apply(new[] { one, Adding("mod.two", (C, Utf("program 6F17B1\n"))) }).Clashes.Single());
            AssertOk(g.Apply(new[] { one, Adding("mod.two", ("mods/two/dialogue/o.txt", Utf("program 6F17B1\n"))) }));
            AssertOk(g.Original());

            Directory.CreateDirectory(Path.Combine(dir, "mods"));
            File.WriteAllText(Path.Combine(dir, "mods/load.txt"), "other\n");
            Assert.Contains("isle", g.Plan(new[] { one }).Notes.Single());
            File.AppendAllText(Path.Combine(dir, "mods/load.txt"), "isle\n");
            Assert.Empty(g.Plan(new[] { one }).Notes);
        }

        [Fact]
        public void OnlyConversationsGoIntoTheModsFolder()
        {
            foreach (var no in new[] { "mods/load.txt", "mods/isle/tables/weapons.txt", "mods/isle/dialogue/a.exe", "mods/isle/dialogue/sub/a.txt", "mods/extracted/dialogue/a.txt",
                "mods/../dialogue/a.txt", "mods/a.b/dialogue/a.txt", "mods/isle/dialogue/con.txt", "mods/nul/dialogue/a.txt", "mods/isle/dialogue/A.txt", "mods/isle/dialogue/a.txt\n" })
                Assert.Throws<InvalidDataException>(() => Adding("mod.no", (no, Fill(1))));
            Assert.Throws<InvalidDataException>(() => Adding("mod.no", (C, Fill(1, ModPackage.MaxConversation + 1))));
            Assert.Throws<InvalidDataException>(() => Mod("mod.no", (C, Fill(1), Fill(2))));
        }

        [Fact]
        public void TheGamesOwnLinesStayOutOfThePackage()
        {
            string dir = Folder("game");
            const string own = "A line only this mod has, of some length.", games = "This is a long line of the game itself, word for word.";
            string exe = GamePaths.FindExe(dir);
            File.WriteAllBytes(exe, Fill(7, 3000).Concat(Utf(games)).Concat(Fill(6, 3000)).ToArray());
            string talk = Path.Combine(dir, "Mods", "Isle", "dialogue");
            Directory.CreateDirectory(talk);
            string text = $"program 6F17B0\n\nstep 1\n    Orla: \"{games}\"\n    Orla: \"{own}\"\n    end\n";
            File.WriteAllText(Path.Combine(talk, "Orla.txt"), text);
            File.WriteAllText(Path.Combine(talk, "Pip.txt"), $"program 6BDCA0\n\nstep 1\n    Pip: \"{own}\"\n    end\n");
            Assert.Null(GamePaths.TextModFolder(dir, "none"));
            var m = ModMaker.FromEditorCopies(dir, new ModPackage { Id = "mod.isle", Name = "Isle" }, Home, GamePaths.TextModFolder(dir, "Isle"));
            Assert.Equal(new[] { true, false }, m.Files.Select(f => f.FromExe));
            string held = System.Text.Encoding.UTF8.GetString(m.Files[0].Delta);
            Assert.DoesNotContain("long line of the game", held);
            Assert.Contains(own, held);
            var ms = new MemoryStream();
            m.Write(ms);
            ms.Position = 0;
            m = ModPackage.Read(ms);

            string player = Folder("player");
            File.Copy(exe, GamePaths.FindExe(player), true);
            AssertOk(new GameInstall(player, Home).Apply(new[] { m }));
            Assert.Equal(text, File.ReadAllText(Path.Combine(player, "mods/isle/dialogue/orla.txt")));
            string other = Folder("other");
            Assert.Contains("another version", new GameInstall(other, Home).Apply(new[] { m }).Clashes.Single());
            Assert.False(Directory.Exists(Path.Combine(other, "mods")));
        }

        [Fact]
        public void ANewMapTakesNoOnesPlace()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            var one = Adding("mod.one", (T, Fill(3)));
            Assert.Contains("another map number", g.Apply(new[] { one, Adding("mod.two", (T, Fill(4))) }).Clashes.Single());
            AssertOk(g.Apply(new[] { one, Adding("mod.same", (T, Fill(3))) }));
            AssertOk(g.Original());
            File.WriteAllBytes(Path.Combine(dir, T), Fill(5));
            Assert.Contains("already has", g.Apply(new[] { one }, overwriteChanged: true).Clashes.Single());
            Assert.Equal(Fill(5), Bytes(dir, T));
            foreach (var no in new[] { "static/terrain.9", "static/terrain.256", "static/terrain.091", "static/extra.flx", "static/sub/terrain.91" })
                Assert.Throws<InvalidDataException>(() => Adding("mod.no", (no, Fill(1))));
        }

        [Fact]
        public void TakingAMapOutCutOffHalfWayIsFinished()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { Adding("mod.map", (T, Fill(3))), Mod("mod.a", (A, Fill(1), Fill(9))) }));
            g.BeforeRename = _ => throw new IOException("locked");
            Assert.Throws<IOException>(() => g.Original());
            Assert.True(File.Exists(Path.Combine(dir, T)));
            var again = new GameInstall(dir, Home);
            Assert.False(File.Exists(Path.Combine(dir, T)));
            Assert.Equal(Fill(1), Bytes(dir, A));
            Assert.Empty(again.Read().Written);
        }

        [Fact]
        public void AFolderWithANewMapMakesAModThatAddsIt()
        {
            string dir = Folder("maker"), other = Folder("player");
            File.WriteAllBytes(Path.Combine(dir, T), Fill(6));
            File.WriteAllBytes(Path.Combine(dir, T + ".orig"), Fill(2));    // the editor keeps one of its first save too
            var mod = ModMaker.FromEditorCopies(dir, new ModPackage { Id = "mod.map", Name = "Map" }, Home);
            Assert.True(mod.Files.Single().Added);
            AssertOk(new GameInstall(other, Home).Apply(new[] { mod }));
            Assert.Equal(Fill(6), Bytes(other, T));
        }

        // ---- H2

        [Fact]
        public void AnEditMadeOnTheOriginalGameIsNotOverwrittenByTheNextApply()
        {
            string dir = Folder("game");
            var mod = Mod("mod.a", (A, Fill(1), Fill(9)));
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { mod }));
            AssertOk(g.Original());
            File.WriteAllBytes(Path.Combine(dir, A), Fill(5));

            var refused = g.Apply(new[] { mod });
            Assert.False(refused.Ok);
            Assert.Equal(new[] { A }, refused.Drifted);
            Assert.Contains(A, refused.Clashes.Single());
            Assert.Equal(Fill(5), Bytes(dir, A));

            AssertOk(g.Apply(new[] { mod }, overwriteChanged: true));
            Assert.Equal(Fill(9), Bytes(dir, A));
        }

        // ---- H3

        [Fact]
        public void TwoFoldersWithOneExecutableKeepTheirOwnOriginals()
        {
            string one = Folder("one"), two = Folder("two");
            File.WriteAllBytes(Path.Combine(two, A), Fill(3));
            AssertOk(new GameInstall(one, Home).Apply(new[] { Mod("mod.one", (A, Fill(1), Fill(9))) }));
            var g = new GameInstall(two, Home);
            AssertOk(g.Apply(new[] { Mod("mod.two", (A, Fill(3), Fill(8))) }));
            AssertOk(g.Original());
            Assert.Equal(Fill(3), Bytes(two, A));
            AssertOk(new GameInstall(one, Home).Original());
            Assert.Equal(Fill(1), Bytes(one, A));
        }

        [Fact]
        public void AMovedGameFolderStillFindsItsOriginals()
        {
            string dir = Folder("before"), moved = Path.Combine(root, "after");
            AssertOk(new GameInstall(dir, Home).Apply(new[] { Mod("mod.a", (A, Fill(1), Fill(9))) }));
            Directory.Move(dir, moved);
            AssertOk(new GameInstall(moved, Home).Original());
            Assert.Equal(Fill(1), Bytes(moved, A));
        }

        /// <summary>A home written by version 0.0.6: the vault named by the executable alone, and no vault in the marker.</summary>
        [Fact]
        public void OriginalsKeptByAnOlderManagerAreTakenOver()
        {
            string dir = Folder("game");
            AssertOk(new GameInstall(dir, Home).Apply(new[] { Mod("mod.a", (A, Fill(1), Fill(9))) }));
            string exeKey = FileId.Hash(Fill(7, 256))[..16];
            Directory.Move(Directory.EnumerateDirectories(Path.Combine(Home, "vault")).Single(), Path.Combine(Home, "vault", exeKey));
            string marker = Path.Combine(dir, GameInstall.MarkerName);
            var j = JsonNode.Parse(File.ReadAllText(marker)).AsObject();
            j.Remove("vault");
            File.WriteAllText(marker, j.ToJsonString());

            AssertOk(new GameInstall(dir, Home).Original());
            Assert.Equal(Fill(1), Bytes(dir, A));
            Assert.True(File.Exists(Path.Combine(Home, "vault", exeKey, A)), "another folder may still need the old vault");
        }

        [Fact]
        public void AMissingOriginalIsSaidAndNothingIsWritten()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { Mod("mod.a", (A, Fill(1), Fill(9))) }));
            Directory.Delete(Path.Combine(Home, "vault"), true);
            var r = g.Original();
            Assert.False(r.Ok);
            Assert.Contains(A, r.Clashes.Single());
            Assert.Empty(r.Drifted);
            Assert.Equal(Fill(9), Bytes(dir, A));
            // the player puts the clean file back, as the message says
            File.WriteAllBytes(Path.Combine(dir, A), Fill(1));
            Assert.Equal(new[] { A }, g.Original().Drifted);
            AssertOk(g.Original(overwriteChanged: true));
            Assert.Equal(Fill(1), Bytes(dir, A));
        }

        // ---- H8

        /// <summary>Stops an apply before its second rename: a folder stands where that file should go.</summary>
        (string Dir, string Blocked) CutOff()
        {
            string dir = Folder("game");
            var mod = Mod("mod.ab", (A, Fill(1), Fill(9)), (B, Fill(2), Fill(8)));
            var g = new GameInstall(dir, Home);
            g.BeforeRename = target => { if (target.EndsWith("b.dat", StringComparison.Ordinal)) throw new IOException("locked"); };
            Assert.Throws<IOException>(() => g.Apply(new[] { mod }));
            Assert.Equal(Fill(9), Bytes(dir, A));
            Assert.Equal(Fill(2), Bytes(dir, B));
            return (dir, Path.Combine(dir, B));
        }

        [Fact]
        public void AChangeCutOffHalfWayIsFinishedAndKnown()
        {
            var (dir, _) = CutOff();
            var g = new GameInstall(dir, Home);
            Assert.Equal(Fill(8), Bytes(dir, B));
            Assert.Equal(new[] { "mod.ab" }, g.Read().Active.Select(a => a.Id));
            Assert.Equal(new[] { A, B }, g.Read().Written.Keys.OrderBy(k => k));
            Assert.Empty(Directory.EnumerateFiles(Home, "journal-*.json"));
            AssertOk(g.Original());
            Assert.Equal((1, 2), (Bytes(dir, A)[0], Bytes(dir, B)[0]));
        }

        [Fact]
        public void TheOriginalGameAfterALockedFileReallyPutsItBack()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            bool locked = true;
            g.BeforeRename = target => { if (locked && target.EndsWith("b.dat", StringComparison.Ordinal)) throw new IOException("locked"); };
            Assert.Throws<IOException>(() => g.Apply(new[] { Mod("mod.ab", (A, Fill(1), Fill(9)), (B, Fill(2), Fill(8))) }));
            // still locked: says so, and keeps the journal
            Assert.Throws<IOException>(() => g.Original());
            Assert.True(File.Exists(JournalFile()));
            locked = false;
            AssertOk(g.Original());
            Assert.Equal((1, 2), (Bytes(dir, A)[0], Bytes(dir, B)[0]));
            Assert.False(File.Exists(Path.Combine(dir, GameInstall.MarkerName)));
        }

        [Fact]
        public void AJournalOrMarkerCutShortIsReportedAsBadData()
        {
            var (dir, _) = CutOff();
            string journal = JournalFile(), text = File.ReadAllText(journal);
            File.WriteAllText(journal, text[..(text.Length / 2)]);
            Assert.Throws<InvalidDataException>(() => new GameInstall(dir, Home));
            Assert.True(File.Exists(journal));
            File.WriteAllText(journal, text);
            var g = new GameInstall(dir, Home);
            string marker = Path.Combine(dir, GameInstall.MarkerName);
            File.WriteAllText(marker, File.ReadAllText(marker)[..20]);
            Assert.Throws<InvalidDataException>(() => g.Read());
        }

        /// <summary>A journal of version 0.0.6 has no next state: the renames are finished and the files are known as the manager's.</summary>
        [Fact]
        public void AnOlderManagersJournalIsFinishedToo()
        {
            var (dir, _) = CutOff();
            string journal = JournalFile(), exeKey = FileId.Hash(Fill(7, 256))[..16];
            var j = JsonNode.Parse(File.ReadAllText(journal)).AsObject();
            j.Remove("next");
            File.WriteAllText(Path.Combine(Home, "journal-" + exeKey + ".json"), j.ToJsonString());
            File.Delete(journal);
            Directory.Move(Directory.EnumerateDirectories(Path.Combine(Home, "vault")).Single(), Path.Combine(Home, "vault", exeKey));

            var g = new GameInstall(dir, Home);
            Assert.Equal(Fill(8), Bytes(dir, B));
            Assert.Equal(new[] { A, B }, g.Read().Written.Keys.OrderBy(k => k));
            AssertOk(g.Original());
            Assert.Equal((1, 2), (Bytes(dir, A)[0], Bytes(dir, B)[0]));
        }

        [Fact]
        public void AnOlderJournalOfAnotherFolderIsLeftAlone()
        {
            var (dir, _) = CutOff();
            string journal = JournalFile(), old = Path.Combine(Home, "journal-" + FileId.Hash(Fill(7, 256))[..16] + ".json");
            File.Move(journal, old);
            new GameInstall(Folder("other"), Home);
            Assert.True(File.Exists(old));
            Assert.Equal(Fill(2), Bytes(dir, B));
        }

        // ---- the code review of 2027-01-01

        [Fact]
        public void AFileChangedAfterAChangeStoppedHalfWayIsNotWrittenOverUnasked()
        {
            var (dir, _) = CutOff();
            File.WriteAllBytes(Path.Combine(dir, B), Fill(5));
            Assert.True(GameInstall.Look(dir, Home).Unfinished);
            Assert.Equal(Fill(5), Bytes(dir, B));
            Assert.Throws<InvalidOperationException>(() => ModMaker.ChangedByEditor(dir, Home));
            var g = new GameInstall(dir, Home);
            Assert.Equal(new[] { B }, g.Waiting);
            var r = g.Original();
            Assert.Equal(new[] { B }, r.Drifted);
            Assert.Single(r.Clashes);
            Assert.Equal(Fill(5), Bytes(dir, B));
            AssertOk(g.Original(overwriteChanged: true));
            Assert.Equal((1, 2), (Bytes(dir, A)[0], Bytes(dir, B)[0]));
            Assert.Equal(Fill(5), Bytes(dir, B + ".before-mod"));
            Assert.Empty(Directory.EnumerateFiles(Home, "journal-*.json"));
        }

        [Fact]
        public void LookingAtAFolderFinishesNothing()
        {
            var (dir, _) = CutOff();
            Assert.Null(GameInstall.Look(Folder("other"), Path.Combine(Home, "none")));
            GameInstall.Look(dir, Home).Read();
            Assert.Equal(Fill(2), Bytes(dir, B));
            Assert.Single(Directory.EnumerateFiles(Home, "journal-*.json"));
        }

        [Fact]
        public void TheOriginalIsTheManagersAlsoAfterTheModIsTakenOut()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { Mod("mod.a", (A, Fill(1), Fill(9))) }));
            File.WriteAllBytes(Path.Combine(dir, A + ".orig"), Fill(9));        // the editor's first save, on top of the mod
            File.WriteAllBytes(Path.Combine(dir, A), Fill(6));
            AssertOk(g.Original(overwriteChanged: true));
            Assert.Empty(ModMaker.FromEditorCopies(dir, new ModPackage { Id = "mod.mine", Name = "Mine" }, Home).Files);
            File.WriteAllBytes(Path.Combine(dir, A), Fill(7));
            var mine = ModMaker.FromEditorCopies(dir, new ModPackage { Id = "mod.mine", Name = "Mine" }, Home);
            AssertOk(new GameInstall(Folder("clean"), Home).Apply(new[] { mine }));
        }

        [Fact]
        public void ADeletedFileComesBackFromTheKeptOriginal()
        {
            string dir = Folder("game");
            var g = new GameInstall(dir, Home);
            AssertOk(g.Apply(new[] { Mod("mod.a", (A, Fill(1), Fill(9))) }));
            File.Delete(Path.Combine(dir, A));
            AssertOk(g.Original(overwriteChanged: true));
            Assert.Equal(Fill(1), Bytes(dir, A));
        }

        [Theory]
        [InlineData("null")]
        [InlineData("{")]
        [InlineData("[]")]
        [InlineData("{\"format\":1,\"mods\":5}")]
        [InlineData("{\"format\":1,\"mods\":[null]}")]
        [InlineData("{\"format\":1,\"mods\":[{\"size\":\"1 KB\"}]}")]
        public void ADamagedCatalogIsBadData(string json) => Assert.Throws<InvalidDataException>(() => ModLibrary.ParseCatalog(json));

        [Fact]
        public void AFileWithoutAPathIsRefused() => Assert.False(GamePaths.IsAllowed(null));
    }
}
