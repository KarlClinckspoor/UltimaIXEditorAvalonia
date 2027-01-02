using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace U9.Mods
{
    /// <summary>
    /// The clang build of u9.exe in a game folder: finds its newest release, downloads and checks the package, puts it beside
    /// u9.exe and takes it away again. u9.exe itself is only read. No checksum of a release is known here: they come from the
    /// release's own lists. Nothing of the package is passed on with the editor.
    /// </summary>
    public sealed class ClangBuild
    {
        public const string Repo = "KarlClinckspoor/u9_decomp";
        public const string ReleasePage = "https://github.com/" + Repo + "/releases/latest";
        /// <summary>Where the package's papers and the notes for taking it away go.</summary>
        public const string Folder = "clang-build";
        const string Sums = "SHA256SUMS", Notes = "installed.json", Kept = ".before-clang", Fresh = ".clang-new";
        const string Glide = "glide2x.dll", Sound = "dsound.dll", Options = "Options.ini";
        static readonly byte[] OurGlide = Encoding.ASCII.GetBytes("U9 fix switches1");
        /// <summary>What the build and its menu write, beside what the package lists.</summary>
        static readonly string[] Written = { ClangPatch.ResultName, "fixes.txt", "fixes_log.txt", "custom.kmp" };
        const long LargestPackage = 256L << 20;

        readonly string releaseUrl;
        readonly bool trial;

        /// <param name="releaseUrl">Another address for the newest release (a trial with a local server); null: GitHub's.</param>
        public ClangBuild(string releaseUrl = null)
        {
            trial = !string.IsNullOrEmpty(releaseUrl);
            this.releaseUrl = trial ? releaseUrl : $"https://api.github.com/repos/{Repo}/releases/latest";
        }

        /// <summary>As the environment says: U9_CLANG_RELEASE names another address, for trials.</summary>
        public static ClangBuild FromEnvironment() => new(Environment.GetEnvironmentVariable("U9_CLANG_RELEASE"));

        // ---- the release

        /// <param name="Limits">What the release's notes say under "Known limits", or null.</param>
        public sealed record Release(string Version, string PackageName, string PackageUrl, string SumsUrl, string Limits = null);

        /// <summary>The newest release's package for a system. When there is none to be had (not published yet, no network, GitHub's limit), Why says so and Release is null.</summary>
        public async Task<(Release Release, string Why)> Latest(bool windows, CancellationToken ct = default)
        {
            try
            {
                using var resp = await ModLibrary.Http.GetAsync(releaseUrl, ct);
                if ((int)resp.StatusCode == 404) return (null, "The clang build has no public release yet.");
                if ((int)resp.StatusCode is 403 or 429) return (null, "GitHub answers no more questions for now. Try again in an hour.");
                if (!resp.IsSuccessStatusCode) return (null, $"The release cannot be read now (answer {(int)resp.StatusCode}).");
                return ParseRelease(await resp.Content.ReadAsStringAsync(ct), windows, trial);
            }
            catch (HttpRequestException) { return (null, "The release cannot be reached. Is there a network?"); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, "The release does not answer."); }
        }

        internal static (Release Release, string Why) ParseRelease(string json, bool windows, bool anyScheme = false)
        {
            try
            {
                var j = JsonNode.Parse(json);
                var assets = (j["assets"] as JsonArray ?? new()).Select(a => (Name: (string)a["name"] ?? "", Url: (string)a["browser_download_url"] ?? ""))
                    .Where(a => Uri.TryCreate(a.Url, UriKind.Absolute, out var u) && (anyScheme || u.Scheme == Uri.UriSchemeHttps)).ToList();
                // the name becomes a file's name here: nothing but what such names hold
                var package = assets.FirstOrDefault(a => Regex.IsMatch(a.Name, @"^ultima9-clang-[0-9A-Za-z.]+-" + (windows ? @"windows\.zip\z" : @"linux\.tar\.gz\z")));
                var sums = assets.FirstOrDefault(a => a.Name == Sums);
                if (package.Url == null) return (null, $"The newest release has no package for {(windows ? "Windows" : "Linux")}.");
                if (sums.Url == null) return (null, "The newest release lists no checksums, so its package cannot be checked.");
                return (new Release(((string)j["tag_name"] ?? "").TrimStart('v'), package.Name, package.Url, sums.Url, LimitsIn((string)j["body"])), null);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException) { return (null, "The release's description cannot be read."); }
        }

        // ---- known problems

        /// <summary>The section "Known limits" of a package's README or a release's notes, as plain text; null when there is none.</summary>
        internal static string LimitsIn(string markdown)
        {
            var m = Regex.Match((markdown ?? "").Replace("\r", ""), @"(?ms)^##+ *Known limits *\n(.*?)(?=^#|\z)");
            if (!m.Success) return null;
            string text = Regex.Replace(m.Groups[1].Value.Replace("**", "").Replace("`", ""), @"(?m)^\s*[*-] +", "• ").Trim();
            return text == "" ? null : text;
        }

        /// <summary>
        /// What a player should know before installing. The release's own words come from its notes, or from the package when it
        /// is installed, so they are always those of that release; what they do not speak of is added here.
        /// </summary>
        public static string KnownProblems(string root, Release release, bool windows)
        {
            string own = release?.Limits;
            if (own == null && root != null && GamePaths.Find(root, $"{Folder}/README.md") is string readme) own = LimitsIn(File.ReadAllText(readme));
            var add = new List<string>();
            if (windows) add.AddRange(new[] { "The Windows version is a beta: it was tested in Wine only, nobody has tried it on real Windows yet.", "The programs are not signed, so Windows may warn about them." });
            if (own?.Contains("Wizard Eye") != true) add.Add("A game saved while the spell Wizard Eye works crashes when it is loaded.");
            if (own == null || !Regex.IsMatch(own, "(?i)wide ?screen")) add.Add("It has no widescreen sizes: a wide screen shows black bars at the sides.");
            return string.Join('\n', add.Select(a => "• " + a)) + (own == null ? "" : (add.Count > 0 ? "\n\n" : "") + own);
        }

        // ---- what is there

        /// <param name="Version">Null when nothing is installed; "" when it was put there by hand.</param>
        public sealed record State(string Version, bool Windows, bool U9gl, bool ModdedExe)
        {
            public bool Installed => Version != null;
        }

        public static State Look(string root)
        {
            var notes = ReadNotes(root);
            bool byHand = notes == null && GamePaths.Find(root, ClangPatch.Name) != null;
            return new State((string)notes?["version"] ?? (byHand ? "" : null), (bool?)notes?["windows"] ?? GamePaths.Find(root, "u9patch.exe") != null,
                GamePaths.Find(root, Sound) != null, GamePaths.Find(root, GamePaths.ModdedExe) != null || File.Exists(ExePatchFile.PathIn(root)));
        }

        static JsonNode ReadNotes(string root)
        {
            string path = GamePaths.Find(root, $"{Folder}/{Notes}");
            if (path == null) return null;
            try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
            catch (JsonException) { throw new InvalidDataException($"{path} is damaged."); }
        }

        /// <summary>Why the folder cannot be worked in now, or null: no game, the game is running, or no right to write.</summary>
        public static string Problem(string root)
        {
            if (GamePaths.FindExe(root) == null) return $"{root} has no u9.exe.";
            if (Running(root)) return "The game is running. Close it first.";
            string trial = Path.Combine(root, "clang-write-test" + Fresh);
            try { File.WriteAllText(trial, ""); File.Delete(trial); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"{root} cannot be written to: {e.Message}"; }
            return null;
        }

        static bool Running(string root)
        {
            root = Path.GetFullPath(root);
            if (OperatingSystem.IsLinux())
            {
                foreach (var p in Directory.EnumerateDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out _)))
                    try
                    {
                        if (!Regex.IsMatch(File.ReadAllText(Path.Combine(p, "cmdline")), @"(?i)(^|[\0/\\])(u9linux|u9(_clang|-mod)?\.exe)(\0|$)")) continue;
                        if (new DirectoryInfo(Path.Combine(p, "cwd")).LinkTarget is string at && Path.TrimEndingDirectorySeparator(at) == Path.TrimEndingDirectorySeparator(GameFinder.RealPath(root))) return true;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // ended meanwhile, or another user's
                return false;
            }
            foreach (var p in new[] { "u9", "u9_clang", "u9-mod" }.SelectMany(Process.GetProcessesByName))
                using (p)
                    try { if (string.Equals(Path.GetDirectoryName(p.MainModule?.FileName), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase)) return true; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return true; }     // whose it is cannot be told
            return false;
        }

        // ---- putting it there

        /// <summary>Downloads a release's package, checks it against the release's list and installs it. Returns what there is to say about it.</summary>
        public async Task<List<string>> Install(string root, Release rel, bool windows, bool setU9glAside = false, IProgress<double> progress = null, CancellationToken ct = default)
        {
            if (Problem(root) is string problem) throw new InvalidOperationException(problem);
            string temp = Directory.CreateTempSubdirectory("u9clang-").FullName;
            try
            {
                string package = Path.Combine(temp, "package");
                string expected = ModLibrary.ShaFor(await ModLibrary.Http.GetStringAsync(rel.SumsUrl, ct), rel.PackageName)
                                  ?? throw new InvalidDataException($"The release's checksums do not list {rel.PackageName}.");
                string got = await ModLibrary.DownloadTo(rel.PackageUrl, package, LargestPackage, progress, ct);
                if (got != expected) throw new InvalidDataException("The download does not match the SHA-256 its release lists.");
                return await Task.Run(() => InstallPackage(root, package, rel.Version, windows, setU9glAside), ct);
            }
            finally { Directory.Delete(temp, true); }
        }

        /// <summary>Installs a package that is on the disk already. Its own list of checksums must fit.</summary>
        public static List<string> InstallPackage(string root, string package, string version, bool windows, bool setU9glAside = false)
        {
            root = Path.GetFullPath(root);
            if (Problem(root) is string problem) throw new InvalidOperationException(problem);
            var files = windows ? ReadZip(package) : ReadTar(package);
            var listed = CheckPackage(files);
            if (!files.TryGetValue(ClangPatch.Name, out var patch)) throw new InvalidDataException($"The package has no {ClangPatch.Name}.");
            if (!files.ContainsKey(windows ? Glide : "u9linux")) throw new InvalidDataException($"This is not the package for {(windows ? "Windows" : "Linux")}.");
            var program = ClangPatch.Apply(File.ReadAllBytes(GamePaths.FindExe(root)), patch);       // refuses a wrong u9.exe before anything is written

            var old = ReadNotes(root);
            var before = ListIn(root);
            var said = new List<string>();
            string own = GamePaths.Find(root, Glide);
            bool keepGlide = windows && own != null && !IsOurGlide(own);
            if (keepGlide && GamePaths.Find(root, Glide + Kept) != null)
                throw new InvalidOperationException($"There is a {Glide} that is not the clang build's, and a {Glide + Kept} from before. Move one of them elsewhere first.");
            string sound = windows && setU9glAside ? GamePaths.Find(root, Sound) : null;
            if (sound != null && GamePaths.Find(root, Sound + Kept) != null) throw new InvalidOperationException($"There is a {Sound} and a {Sound + Kept} from before. Move one of them elsewhere first.");

            var put = files.ToDictionary(f => PlaceOf(root, f.Key), f => f.Value);
            // on Linux the loader makes the change in memory; a program made by hand there is renewed, so it is not left behind an update
            if (windows || GamePaths.Find(root, ClangPatch.ResultName) != null) put[At(root, ClangPatch.ResultName)] = program;
            string ini = windows ? GamePaths.Find(root, Options) : null;
            string rasterizer = (string)old?["rasterizer"];
            if (ini != null)
            {
                var bytes = File.ReadAllBytes(ini);
                if (WithRasterizer(bytes, "3", out string was) is { } changed) { put[ini] = changed; rasterizer = was; }
                else if (was == null) said.Add($"{Options} has no line \"Game Rasterizer=\": it must say 3 for the clang build.");
            }
            else if (windows) said.Add($"There is no {Options}: its line \"Game Rasterizer=\" must say 3 for the clang build.");
            put[Path.Combine(root, Folder, Notes)] = JsonSerializer.SerializeToUtf8Bytes(new JsonObject
            {
                ["format"] = 1, ["version"] = version, ["windows"] = windows, ["rasterizer"] = rasterizer,
            }, new JsonSerializerOptions { WriteIndented = true });

            // everything is written under other names first, and only then renamed
            try
            {
                foreach (var (to, bytes) in put)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.WriteAllBytes(to + Fresh, bytes);
                    if (OperatingSystem.IsLinux() && Path.GetFileName(to) is "u9linux" or "u9mods")
                        File.SetUnixFileMode(to + Fresh, File.GetUnixFileMode(to + Fresh) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }
                foreach (string changed in ChangedFiles(root))
                {
                    string place = Path.Combine(root, changed), mine = place + ".changed";
                    if (!put.TryGetValue(place, out var with) || File.ReadAllBytes(place).AsSpan().SequenceEqual(with)) continue;
                    for (int n = 2; File.Exists(mine); n++) mine = $"{place}.changed-{n}";
                    File.Copy(place, mine);
                    said.Add($"{changed} had been changed; that version is now {Path.GetFileName(mine)}.");
                }
                if (keepGlide) { File.Move(own, Path.Combine(root, Glide + Kept)); said.Add($"The {Glide} that was there is now {Glide + Kept}."); }
                if (sound != null) { File.Move(sound, Path.Combine(root, Sound + Kept)); said.Add($"U9GL is set aside: its {Sound} is now {Sound + Kept}."); }
                // the notes first: with them and the list, a broken off installation can be taken away
                foreach (var to in put.Keys.OrderBy(p => Path.GetFileName(p) is Notes ? 0 : Path.GetFileName(p) is Sums ? 1 : 2)) File.Move(to + Fresh, to, true);
            }
            finally { foreach (var to in put.Keys) if (File.Exists(to + Fresh)) File.Delete(to + Fresh); }

            foreach (var (name, hash) in before)        // what an older version had and this one has not
                if (!listed.ContainsKey(name))
                    foreach (var place in Places(root, name)) if (HashOf(place) == hash) File.Delete(place);
            return said;
        }

        static string At(string root, string name) => GamePaths.Find(root, name) ?? Path.Combine(root, name);

        /// <summary>Papers and examples go to a folder of their own, the rest beside u9.exe.</summary>
        static bool IsPaper(string name) => name is "README.md" or Sums || name.Contains('/');
        static string PlaceOf(string root, string name) => IsPaper(name) ? Path.Combine(root, Folder, Path.Combine(name.Split('/'))) : At(root, name);

        /// <summary>Where a file of the package may be: where it is put here, or where unpacking by hand puts it.</summary>
        static IEnumerable<string> Places(string root, string name) =>
            new[] { PlaceOf(root, name), Path.Combine(root, Path.Combine(name.Split('/'))) }.Distinct().Where(File.Exists);

        static bool IsOurGlide(string path) => File.ReadAllBytes(path).AsSpan().IndexOf(OurGlide) >= 0;
        static string HashOf(string path) { using var f = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(f)); }

        /// <summary>Options.ini with another rasterizer and every other byte as it was; null when nothing changes. <paramref name="was"/> is null when the line is missing.</summary>
        internal static byte[] WithRasterizer(byte[] ini, string value, out string was)
        {
            string text = Encoding.Latin1.GetString(ini);
            var m = Regex.Match(text, @"(?mi)^(Game Rasterizer[ \t]*=[ \t]*)([^\r\n]*)");
            was = m.Success ? m.Groups[2].Value : null;
            return !m.Success || was.Trim() == value ? null : Encoding.Latin1.GetBytes(text[..m.Groups[2].Index] + value + text[(m.Index + m.Length)..]);
        }

        // ---- the package

        static Dictionary<string, byte[]> ReadZip(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long left = LargestPackage;
            foreach (var e in zip.Entries.Where(e => !e.FullName.EndsWith('/')))
                using (var s = e.Open()) files.Add(Inside(e.FullName), ReadAll(s, ref left));
            return files;
        }

        static Dictionary<string, byte[]> ReadTar(string path)
        {
            using var file = File.OpenRead(path);
            using var gz = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long left = LargestPackage;
            while (tar.GetNextEntry() is { } e)
            {
                if (e.EntryType is TarEntryType.Directory or TarEntryType.GlobalExtendedAttributes) continue;
                if (e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) throw new InvalidDataException($"The package holds something that is no plain file: {e.Name}.");
                files.Add(Inside(e.Name), e.DataStream == null ? Array.Empty<byte>() : ReadAll(e.DataStream, ref left));
            }
            return files;
        }

        static byte[] ReadAll(Stream s, ref long left)
        {
            var all = new MemoryStream();
            var buf = new byte[81920];
            for (int n; (n = s.Read(buf)) > 0; all.Write(buf, 0, n)) if ((left -= n) < 0) throw new InvalidDataException("The package is too large.");
            return all.ToArray();
        }

        /// <summary>A name in the package without the folder all of it lies in. Names that would lead elsewhere, or onto files that are not the build's, are refused.</summary>
        static string Inside(string name)
        {
            var parts = name.Split('/');
            if (parts.Length < 2 || !parts[0].StartsWith("ultima9-clang-", StringComparison.Ordinal) || parts.Any(p => p is "" or "." or ".." || p.AsSpan().ContainsAny("\\:\0")))
                throw new InvalidDataException($"The package holds a file at a place it should not: {name}.");
            string rest = string.Join('/', parts[1..]);
            if (parts.Length == 2 && new[] { GamePaths.Exe, GamePaths.ModdedExe, Options, "Default.kmp", Sound }.Contains(rest, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"The package would replace the game's {rest}.");
            return rest;
        }

        static Dictionary<string, string> CheckPackage(Dictionary<string, byte[]> files)
        {
            if (!files.TryGetValue(Sums, out var sums)) throw new InvalidDataException($"The package has no {Sums}.");
            var listed = ParseList(Encoding.UTF8.GetString(sums));
            foreach (var (name, hash) in listed)
                if (!files.TryGetValue(name, out var bytes) || Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash) throw new InvalidDataException($"The package is damaged: {name}.");
            if (files.Keys.FirstOrDefault(n => n != Sums && !listed.ContainsKey(n)) is string extra) throw new InvalidDataException($"The package's list of checksums leaves out {extra}.");
            return listed;
        }

        static Dictionary<string, string> ParseList(string text)
        {
            var list = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(text, @"(?m)^([0-9a-fA-F]{64})[ \t]+\*?(?:\./)?([^\r\n]+?)\r?$"))
                if (!m.Groups[2].Value.Split('/', '\\').Any(p => p is "" or "." or "..") && !m.Groups[2].Value.Contains(':')) list[m.Groups[2].Value] = m.Groups[1].Value.ToLowerInvariant();
            return list;
        }

        /// <summary>The list of what is installed; empty when there is none.</summary>
        static Dictionary<string, string> ListIn(string root)
        {
            string path = GamePaths.Find(root, $"{Folder}/{Sums}");
            if (path == null && GamePaths.Find(root, ClangPatch.Name) != null) path = GamePaths.Find(root, Sums);      // unpacked by hand
            var list = path == null ? new() : ParseList(File.ReadAllText(path));
            return path != null && !list.ContainsKey(ClangPatch.Name) ? new() : list;
        }

        // ---- taking it away

        /// <summary>Files of the package that somebody has changed since: whether they go too is for the user to say.</summary>
        public static List<string> ChangedFiles(string root) =>
            ListIn(root).SelectMany(f => Places(root, f.Key).Take(1).Where(p => HashOf(p) != f.Value)).Where(p => !(Path.GetFileName(p).Equals(Glide, StringComparison.OrdinalIgnoreCase) && !IsOurGlide(p)))
                .Select(p => Path.GetRelativePath(root, p)).ToList();

        /// <summary>Takes the clang build away. Saved games and mods stay. Returns what there is to say about it.</summary>
        public static List<string> Remove(string root, bool changedToo = false)
        {
            root = Path.GetFullPath(root);
            if (Problem(root) is string problem) throw new InvalidOperationException(problem);
            var notes = ReadNotes(root);
            var list = ListIn(root);
            if (list.Count == 0) throw new InvalidOperationException($"There is no list of the clang build's files ({Folder}/{Sums}), so they cannot be told from others.");
            var said = new List<string>();
            var changed = ChangedFiles(root);
            foreach (var (name, hash) in list)
                foreach (var place in Places(root, name))
                    if (HashOf(place) == hash || changedToo && changed.Contains(Path.GetRelativePath(root, place))) File.Delete(place);
            if (!changedToo && changed.Count > 0) said.Add("Changed since, so left there: " + string.Join(", ", changed) + ".");
            foreach (var name in Written) if (GamePaths.Find(root, name) is string file) File.Delete(file);

            foreach (var name in new[] { Glide, Sound })
                if (GamePaths.Find(root, name + Kept) is string kept)
                {
                    if (GamePaths.Find(root, name) == null) { File.Move(kept, kept[..^Kept.Length]); said.Add($"{name} is the one from before again."); }
                    else said.Add($"There is another {name} now; the one from before stays as {name + Kept}.");
                }
            if ((string)notes?["rasterizer"] is string was && GamePaths.Find(root, Options) is string ini)
            {
                var bytes = File.ReadAllBytes(ini);
                WithRasterizer(bytes, "", out string now);
                if (now?.Trim() == "3" && WithRasterizer(bytes, was, out _) is { } back)
                {
                    File.WriteAllBytes(ini + Fresh, back);
                    File.Move(ini + Fresh, ini, true);
                }
            }
            foreach (var paper in new[] { $"{Folder}/{Notes}", $"{Folder}/{Sums}", GamePaths.Find(root, $"{Folder}/{Sums}") == null ? Sums : null })
                if (paper != null && GamePaths.Find(root, paper) is string file) File.Delete(file);
            foreach (var top in new[] { Folder, "examples", "licenses" }) RemoveEmpty(Path.Combine(root, top));
            return said;
        }

        static void RemoveEmpty(string folder)
        {
            if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget != null) return;
            foreach (var d in Directory.EnumerateDirectories(folder).ToList()) RemoveEmpty(d);
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
    }
}
