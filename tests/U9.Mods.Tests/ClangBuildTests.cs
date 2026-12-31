using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using U9.Mods;
using Xunit;

namespace U9.Mods.Tests
{
    public sealed class ClangBuildTests : IDisposable
    {
        readonly string top = Directory.CreateTempSubdirectory("u9clangtest-").FullName;
        string Game => Path.Combine(top, "game");
        static readonly byte[] Gog = Bytes(5000, 1), Unofficial = Bytes(4900, 2);
        const string Ini = "[Video]\r\nGame Rasterizer=2\r\nName=Caf\u00e9\r\n";

        public ClangBuildTests()
        {
            Directory.CreateDirectory(Path.Combine(Game, "savegame"));
            File.WriteAllBytes(Path.Combine(Game, "U9.EXE"), Gog);
            File.WriteAllText(Path.Combine(Game, "options.ini"), Ini, Encoding.Latin1);
            File.WriteAllText(Path.Combine(Game, "Glide2x.dll"), "the game's own");
            File.WriteAllText(Path.Combine(Game, "savegame", "u9game1.sav"), "a game");
        }

        public void Dispose() => Directory.Delete(top, true);

        static byte[] Bytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

        /// <summary>A patch for both programs: the result is GOG's with a few bytes changed and some more at the end.</summary>
        static byte[] Patch(out byte[] fromGog, out byte[] fromUnofficial)
        {
            byte[] Result(byte[] program, params (int At, byte[] New)[] pieces)
            {
                var r = new byte[5200];
                program.CopyTo(r, 0);
                foreach (var (at, bytes) in pieces) bytes.CopyTo(r, at);
                return r;
            }
            (int, byte[])[] main = { (10, new byte[] { 1, 2, 3 }), (5000, Bytes(200, 3)) }, more = { (100, new byte[] { 9 }), (4900, Bytes(100, 4)) };
            fromGog = Result(Gog, main);
            fromUnofficial = Result(Unofficial, main.Concat(more).ToArray());
            var s = new MemoryStream();
            var w = new BinaryWriter(s);
            void Pieces((int At, byte[] New)[] all) { w.Write(all.Length); foreach (var (at, b) in all) { w.Write(at); w.Write(b.Length); w.Write(b); } }
            w.Write("U9PATCH1"u8); w.Write(Gog.Length); w.Write(SHA256.HashData(Gog)); w.Write(5200); w.Write(SHA256.HashData(fromGog)); Pieces(main);
            w.Write("U9ALSO01"u8); w.Write(Unofficial.Length); w.Write(SHA256.HashData(Unofficial)); w.Write(SHA256.HashData(fromUnofficial)); Pieces(more);
            return s.ToArray();
        }

        static string Hex(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

        string Package(bool windows, string version = "1.0", Action<Dictionary<string, byte[]>> change = null, Action<Dictionary<string, byte[]>> afterList = null)
        {
            var files = new Dictionary<string, byte[]>
            {
                ["README.md"] = "read"u8.ToArray(), ["u9_clang.patch"] = Patch(out _, out _), ["u9patch.py"] = "py"u8.ToArray(),
                ["examples/football/football/pitch.txt"] = "pitch"u8.ToArray(), ["licenses/LICENSE.md"] = "licence"u8.ToArray(),
            };
            if (windows) { files["glide2x.dll"] = Encoding.ASCII.GetBytes("..U9 fix switches1.." + version); files["u9patch.exe"] = "MZ"u8.ToArray(); files["u9mods.exe"] = "MZ2"u8.ToArray(); }
            else { files["u9linux"] = Encoding.ASCII.GetBytes("\u007FELF" + version); files["u9mods"] = "ELF"u8.ToArray(); }
            change?.Invoke(files);
            files["SHA256SUMS"] = Encoding.ASCII.GetBytes(string.Concat(files.Select(f => $"{Hex(f.Value)}  ./{f.Key}\n")));
            afterList?.Invoke(files);
            string folder = $"ultima9-clang-{version}-{(windows ? "windows" : "linux")}", path = Path.Combine(top, folder + (windows ? ".zip" : ".tar.gz"));
            File.Delete(path);
            if (windows)
            {
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var (n, b) in files) using (var o = zip.CreateEntry(folder + "/" + n).Open()) o.Write(b);
            }
            else
            {
                using var gz = new GZipStream(File.Create(path), CompressionLevel.Fastest);
                using var tar = new TarWriter(gz);
                tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, folder + "/"));
                foreach (var (n, b) in files) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, folder + "/" + n) { DataStream = new MemoryStream(b) });
            }
            return path;
        }

        Dictionary<string, string> Everything() => Directory.EnumerateFiles(Game, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(Game, f), f => Hex(File.ReadAllBytes(f)));

        [Fact]
        public void ThePatchTakesBothProgramsAndNoOther()
        {
            var patch = Patch(out var a, out var b);
            Assert.Equal(a, ClangPatch.Apply(Gog, patch));
            Assert.Equal(b, ClangPatch.Apply(Unofficial, patch));
            var changed = (byte[])Gog.Clone();
            changed[7] ^= 1;
            Assert.Contains("1.19f", Assert.Throws<InvalidDataException>(() => ClangPatch.Apply(changed, patch)).Message);
            for (int n = 0; n < patch.Length; n += 7) Assert.Throws<InvalidDataException>(() => ClangPatch.Apply(Unofficial, patch[..n]));
            for (int i = 0; i < patch.Length; i += 3)
            {
                var bad = (byte[])patch.Clone();
                bad[i] ^= 0x80;
                try { Assert.Equal(a, ClangPatch.Apply(Gog, bad)); }        // harm in the part for the other program does not matter
                catch (InvalidDataException) { }
            }
        }

        [Fact]
        public void OnWindowsItIsInstalledUpdatedAndTakenAwayWithoutATrace()
        {
            var before = Everything();
            File.WriteAllText(Path.Combine(Game, "dsound.dll"), "u9gl");
            var said = ClangBuild.InstallPackage(Game, Package(true), "1.0", true, setU9glAside: true);
            Patch(out var program, out _);
            Assert.Equal(program, File.ReadAllBytes(Path.Combine(Game, "u9_clang.exe")));
            Assert.Equal(Ini.Replace("=2", "=3"), File.ReadAllText(Path.Combine(Game, "options.ini"), Encoding.Latin1));
            Assert.Equal("the game's own", File.ReadAllText(Path.Combine(Game, "glide2x.dll.before-clang")));
            Assert.Equal("u9gl", File.ReadAllText(Path.Combine(Game, "dsound.dll.before-clang")));
            Assert.True(File.Exists(Path.Combine(Game, "clang-build", "examples", "football", "football", "pitch.txt")));
            Assert.Equal(2, said.Count);
            Assert.Equal("1.0", ClangBuild.Look(Game).Version);
            Assert.DoesNotContain(Everything().Keys, k => k.EndsWith(".clang-new"));

            File.WriteAllText(Path.Combine(Game, "fixes.txt"), "mine");
            ClangBuild.InstallPackage(Game, Package(true, "1.1", f => { f.Remove("u9patch.py"); f["new.txt"] = "n"u8.ToArray(); }), "1.1", true);
            Assert.Equal("the game's own", File.ReadAllText(Path.Combine(Game, "glide2x.dll.before-clang")));
            Assert.False(File.Exists(Path.Combine(Game, "u9patch.py")));
            Assert.Equal("mine", File.ReadAllText(Path.Combine(Game, "fixes.txt")));
            Assert.Equal("1.1", ClangBuild.Look(Game).Version);

            Assert.Empty(ClangBuild.ChangedFiles(Game));
            ClangBuild.Remove(Game);
            Assert.Equal("u9gl", File.ReadAllText(Path.Combine(Game, "dsound.dll")));
            File.Delete(Path.Combine(Game, "dsound.dll"));
            Assert.Equal(before.OrderBy(k => k.Key.ToLowerInvariant()).Select(k => (k.Key.ToLowerInvariant(), k.Value)), Everything().OrderBy(k => k.Key.ToLowerInvariant()).Select(k => (k.Key.ToLowerInvariant(), k.Value)));
            Assert.False(Directory.Exists(Path.Combine(Game, "clang-build")));
        }

        [Fact]
        public void OnLinuxTheLoaderCanRunAndNothingOfTheGameChanges()
        {
            var before = Everything();
            Assert.Empty(ClangBuild.InstallPackage(Game, Package(false), "1.0", false));
            if (OperatingSystem.IsLinux()) Assert.True(File.GetUnixFileMode(Path.Combine(Game, "u9linux")).HasFlag(UnixFileMode.UserExecute));
            Assert.False(File.Exists(Path.Combine(Game, "u9_clang.exe")));
            Assert.All(before, f => Assert.Equal(f.Value, Everything()[f.Key]));

            // a file somebody changed stays unless it is asked for; a program made by hand is renewed
            File.WriteAllText(Path.Combine(Game, "u9_clang.exe"), "old");
            ClangBuild.InstallPackage(Game, Package(false, "1.1"), "1.1", false);
            Patch(out var program, out _);
            Assert.Equal(program, File.ReadAllBytes(Path.Combine(Game, "u9_clang.exe")));
            string pitch = Path.Combine(Game, "clang-build", "examples", "football", "football", "pitch.txt");
            File.WriteAllText(pitch, "my pitch");
            Assert.Single(ClangBuild.ChangedFiles(Game));
            Assert.Single(ClangBuild.Remove(Game));
            Assert.Equal("my pitch", File.ReadAllText(pitch));
            File.Delete(pitch);
            Assert.Equal(before, Everything().Where(f => true).ToDictionary(f => f.Key, f => f.Value));
        }

        [Fact]
        public void APackageUnpackedByHandIsKnownAndTakenAway()
        {
            var before = Everything();
            string at = Path.Combine(top, "unpacked");
            ZipFile.ExtractToDirectory(Package(true, change: f => f.Remove("glide2x.dll")), at);
            string from = Directory.GetDirectories(at).Single();
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(Game, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(f, to);
            }
            Assert.Equal("", ClangBuild.Look(Game).Version);
            ClangBuild.Remove(Game);
            Assert.Equal(before, Everything());
        }

        [Fact]
        public void WhatDoesNotFitIsRefusedBeforeAnythingIsWritten()
        {
            void Refused(string package, bool windows)
            {
                var before = Everything();
                Assert.ThrowsAny<Exception>(() => ClangBuild.InstallPackage(Game, package, "1.0", windows));
                Assert.Equal(before, Everything());
            }
            foreach (bool windows in new[] { true, false })
            {
                Refused(Package(windows, afterList: f => f["u9patch.py"] = "other"u8.ToArray()), windows);
                Refused(Package(windows, afterList: f => f["extra.dll"] = "x"u8.ToArray()), windows);
                Refused(Package(windows, change: f => f["../out.txt"] = "x"u8.ToArray()), windows);
                Refused(Package(windows, change: f => f["U9.exe"] = "x"u8.ToArray()), windows);
                Refused(Package(windows, change: f => f.Remove("u9_clang.patch")), windows);
            }
            Assert.False(File.Exists(Path.Combine(top, "out.txt")));
            File.WriteAllText(Path.Combine(Game, "glide2x.dll.before-clang"), "older");
            Refused(Package(true), true);
            File.WriteAllBytes(Path.Combine(Game, "U9.EXE"), Bytes(5000, 9));
            Refused(Package(false), false);
        }

        [Fact]
        public void TheReleaseIsReadByItsNames()
        {
            string Json(string scheme, params string[] names) => "{\"tag_name\":\"v1.2\",\"assets\":[" + string.Join(",", names.Select(n => $"{{\"name\":\"{n}\",\"browser_download_url\":\"{scheme}://example.org/{n}\"}}")) + "]}";
            string[] all = { "ultima9-clang-1.2-linux.tar.gz", "ultima9-clang-1.2-windows.zip", "SHA256SUMS" };
            Assert.Equal(("1.2", all[1]), ClangBuild.ParseRelease(Json("https", all), true) is var (r, _) ? (r.Version, r.PackageName) : default);
            Assert.Equal(all[0], ClangBuild.ParseRelease(Json("https", all), false).Release.PackageName);
            Assert.Null(ClangBuild.ParseRelease(Json("http", all), false).Release);
            Assert.Contains("checksums", ClangBuild.ParseRelease(Json("https", all[..2]), false).Why);
            Assert.Contains("Windows", ClangBuild.ParseRelease(Json("https", all[0], all[2]), true).Why);
            Assert.Null(ClangBuild.ParseRelease(Json("https", "ultima9-clang-../x-linux.tar.gz", all[2]), false).Release);
            Assert.NotNull(ClangBuild.ParseRelease("[]", true).Why);
            Assert.NotNull(ClangBuild.ParseRelease("nonsense", true).Why);
        }

        [Fact]
        public async Task ItIsDownloadedAndCheckedAndAMissingReleaseIsNoError()
        {
            string package = Package(false), name = Path.GetFileName(package);
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
            string at = $"http://127.0.0.1:{port}/", sums = $"{Hex(File.ReadAllBytes(package))}  {name}\n";
            using var web = new HttpListener();
            web.Prefixes.Add(at);
            web.Start();
            _ = Task.Run(async () =>
            {
                while (web.IsListening)
                    try
                    {
                        var c = await web.GetContextAsync();
                        byte[] body = c.Request.Url.AbsolutePath switch
                        {
                            "/latest" => Encoding.UTF8.GetBytes($"{{\"tag_name\":\"v1.0\",\"assets\":[{{\"name\":\"{name}\",\"browser_download_url\":\"{at}p\"}},{{\"name\":\"SHA256SUMS\",\"browser_download_url\":\"{at}s\"}}]}}"),
                            "/p" => File.ReadAllBytes(package), "/s" => Encoding.ASCII.GetBytes(sums), _ => null,
                        };
                        c.Response.StatusCode = body != null ? 200 : c.Request.Url.AbsolutePath == "/busy" ? 403 : 404;
                        if (body != null) c.Response.OutputStream.Write(body);
                        c.Response.Close();
                    }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            }, TestContext.Current.CancellationToken);
            var ct = TestContext.Current.CancellationToken;
            Assert.Contains("no public release", (await new ClangBuild(at + "none").Latest(false, ct)).Why);
            Assert.Contains("hour", (await new ClangBuild(at + "busy").Latest(false, ct)).Why);
            Assert.Contains("network", (await new ClangBuild("http://127.0.0.1:1/").Latest(false, ct)).Why);
            var build = new ClangBuild(at + "latest");
            var (rel, _) = await build.Latest(false, ct);
            string right = sums;
            sums = sums.Replace(sums[..4], "0000");
            await Assert.ThrowsAsync<InvalidDataException>(() => build.Install(Game, rel, false, ct: ct));
            Assert.Null(ClangBuild.Look(Game).Version);
            sums = right;
            await build.Install(Game, rel, false, ct: ct);
            Assert.Equal("1.0", ClangBuild.Look(Game).Version);
        }
    }
}
