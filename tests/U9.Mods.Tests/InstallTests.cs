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
    }
}
