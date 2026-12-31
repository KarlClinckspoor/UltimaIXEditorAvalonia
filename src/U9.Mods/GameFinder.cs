using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Mods
{
    /// <summary>Which u9.exe a game folder has.</summary>
    public enum GameProgram { Unknown, Gog, Unofficial }

    /// <summary>A game that was found: its folder, how it was found, which u9.exe it has, and whether the editor made it as a copy, and whether GOG's paper about the product lies in it.</summary>
    public sealed record FoundGame(string Folder, string Where, GameProgram Program, bool IsCopy, bool FromGog = true)
    {
        public string ProgramName => GameFinder.NameOf(Program);

        /// <summary>How it was found and what it is, in one line.</summary>
        public string About => $"{(IsCopy ? "A copy made by the editor" : "Found " + Where)}, with {ProgramName}{(FromGog ? "" : "; a game folder of unknown origin")}";
    }

    /// <summary>What the registry says. Behind an interface, so that what is done with it can be tested anywhere.</summary>
    public interface IInstallRegistry
    {
        /// <summary>
        /// The folders GOG's installer wrote down for Ultima IX, the best first: where it was installed (`path`), then `Ultima 9` in
        /// the folder last used for games (`DefaultPackPath`). None of them need be there.
        /// </summary>
        IEnumerable<string> GogFolders();
    }

    /// <summary>
    /// Windows' registry. The key and both values are read from the code of GOG's installer, which is a 32-bit program: they are
    /// in the 32-bit view. An installation in Wine wrote them so (`path` without a backslash at its end, `DefaultPackPath`
    /// with one). Never tried on real Windows.
    /// </summary>
    public sealed class WindowsRegistry : IInstallRegistry
    {
        public IEnumerable<string> GogFolders()
        {
            if (Value(@"SOFTWARE\GOG.com\Games\" + GameFinder.GogProduct, "path") is { } path) yield return path;
            if (Value(@"SOFTWARE\GOG.com", "DefaultPackPath") is { } pack) yield return pack.TrimEnd('\\') + @"\" + GameFinder.GogFolderName;
        }

        static string Value(string key, string name)
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32);
                using var at = machine.OpenSubKey(key);
                return at?.GetValue(name) as string;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
        }
    }

    /// <summary>The same entries in Wine prefixes, read from their `system.reg`. Wine itself is not needed and nothing is started.</summary>
    public sealed class WineRegistry : IInstallRegistry
    {
        readonly IReadOnlyList<string> prefixes;
        public WineRegistry(IEnumerable<string> prefixes) => this.prefixes = prefixes.ToList();

        public IEnumerable<string> GogFolders()
        {
            foreach (var prefix in prefixes)
            {
                var (path, pack) = Read(Path.Combine(prefix, "system.reg"));
                if (path != null && UnixPath(prefix, path) is { } a) yield return a;
                if (pack != null && UnixPath(prefix, pack.TrimEnd('\\') + @"\" + GameFinder.GogFolderName) is { } b) yield return b;
            }
        }

        static (string Path, string Pack) Read(string file)
        {
            const string gog = @"gog.com", games = gog + @"\\games\\" + GameFinder.GogProduct;     // a section's name has its backslashes doubled
            string path = null, pack = null, section = "";
            try
            {
                if (!File.Exists(file)) return default;
                foreach (var line in File.ReadLines(file))
                    if (line.StartsWith('['))
                    {
                        int end = line.LastIndexOf(']');
                        section = end < 0 ? "" : line[1..end].ToLowerInvariant();
                        const string soft = @"software\\", wow = @"wow6432node\\";
                        section = section.StartsWith(soft) ? section[soft.Length..] : "";
                        if (section.StartsWith(wow)) section = section[wow.Length..];
                    }
                    else if (section == games) path ??= Text(line, "path");
                    else if (section == gog) pack ??= Text(line, "defaultpackpath");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return (path, pack);
        }

        /// <summary>The text in a line `"name"="text"`, or null when it is another line. Wine writes \\, \" and \x with up to four digits.</summary>
        static string Text(string line, string name)
        {
            string head = $"\"{name}\"=\"";
            if (!line.StartsWith(head, StringComparison.OrdinalIgnoreCase)) return null;
            var text = new System.Text.StringBuilder();
            for (int i = head.Length; i < line.Length && line[i] != '"'; i++)
            {
                if (line[i] != '\\' || i + 1 >= line.Length) { text.Append(line[i]); continue; }
                if (line[++i] != 'x') { text.Append(line[i]); continue; }
                int digits = 0, code = 0;
                while (digits < 4 && i + 1 < line.Length && char.IsAsciiHexDigit(line[i + 1])) { code = code * 16 + Convert.ToInt32(line[++i].ToString(), 16); digits++; }
                text.Append((char)code);
            }
            return text.ToString();
        }

        /// <summary>Where a path like C:\Games\U9 lies on the disk: its drive through the prefix's `dosdevices`, its folders in any case. Null when it is not there.</summary>
        static string UnixPath(string prefix, string path)
        {
            if (path.Length < 3 || path[1] != ':' || !char.IsAsciiLetter(path[0]) || path[2] is not ('\\' or '/')) return null;
            try
            {
                string at = Path.Combine(prefix, "dosdevices", char.ToLowerInvariant(path[0]) + ":");
                if (!Directory.Exists(at)) return null;
                at = GameFinder.RealPath(at);
                foreach (var part in path[3..].Split('\\', '/'))
                {
                    if (part.Length == 0) continue;
                    if (part is "." or "..") return null;
                    string exact = Path.Combine(at, part);
                    at = Directory.Exists(exact) ? exact : Directory.EnumerateDirectories(at).FirstOrDefault(d => Path.GetFileName(d).Equals(part, StringComparison.OrdinalIgnoreCase));
                    if (at == null) return null;
                }
                return at;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }
    }

    /// <summary>
    /// Finds installed games: where GOG's installer says, and in the folders games usually lie in. It goes only a few folders
    /// deep, follows no links on the way down and never searches a whole disk. What is missing, cannot be read or is no
    /// longer there is passed over.
    /// </summary>
    public sealed class GameFinder
    {
        public const string GogProduct = "1207659093";
        /// <summary>The folder's name GOG's installer proposes.</summary>
        internal const string GogFolderName = "Ultima 9";
        const string GogInfo = "goggame-" + GogProduct + ".info";
        const int MostFolders = 20_000;     // of all places together

        /// <summary>A folder to look in, and how many folders below it a game may lie.</summary>
        public readonly record struct Place(string Folder, int Depth, string Where);

        readonly IInstallRegistry registry;
        readonly IReadOnlyList<Place> places;

        public GameFinder(IInstallRegistry registry, IEnumerable<Place> places) { this.registry = registry; this.places = places.ToList(); }

        /// <summary>For this computer.</summary>
        public static GameFinder Here()
        {
            if (OperatingSystem.IsWindows()) return new(new WindowsRegistry(), WindowsPlaces());
            return ForHome(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }

        /// <summary>For a home folder on Linux: its Wine prefixes, and the usual folders.</summary>
        public static GameFinder ForHome(string home) => new(new WineRegistry(WinePrefixes(home)), LinuxPlaces(home));

        static IEnumerable<Place> WindowsPlaces()
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                yield return new(Path.Combine(d.Name, "GOG Games"), 2, "in the folder for GOG's games");
                yield return new(Path.Combine(d.Name, "Program Files (x86)", "GOG Galaxy", "Games"), 2, "among GOG Galaxy's games");
                yield return new(Path.Combine(d.Name, "Program Files", "GOG Galaxy", "Games"), 2, "among GOG Galaxy's games");
                yield return new(Path.Combine(d.Name, "Program Files (x86)", "GOG.com"), 2, "in GOG's older folder");
                yield return new(Path.Combine(d.Name, "Games"), 2, "in a folder for games");
            }
        }

        /// <summary>The usual folders under a home folder, and the C: drives of the Wine prefixes there.</summary>
        public static IEnumerable<Place> LinuxPlaces(string home)
        {
            foreach (var name in new[] { "GOG Games", "Games" }) yield return new(Path.Combine(home, name), 3, "in a folder for games");
            foreach (var p in WinePrefixes(home)) yield return new(Path.Combine(p, "drive_c"), 4, "in a Wine prefix");
        }

        /// <summary>The Wine prefixes in the usual places under a home folder.</summary>
        public static List<string> WinePrefixes(string home)
        {
            var prefixes = new List<string> { Path.Combine(home, ".wine") };
            foreach (var parent in new[] { ".local/share/wineprefixes", "Games", "Games/Heroic/Prefixes", "Games/Heroic/Prefixes/default", ".local/share/bottles/bottles", ".var/app/com.usebottles.bottles/data/bottles/bottles" })
                prefixes.AddRange(Folders(Path.Combine(home, parent)));
            return prefixes.Where(p => Directory.Exists(Path.Combine(p, "drive_c"))).ToList();
        }

        /// <summary>Every game found, each once.</summary>
        public List<FoundGame> Find()
        {
            var found = new List<FoundGame>();
            var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            void Look(string folder, string where, bool anyOrigin = false)
            {
                if (Recognise(folder, where, anyOrigin) is { } game && seen.Add(RealPath(folder))) found.Add(game);
            }
            foreach (var said in registry?.GogFolders() ?? Array.Empty<string>())
                try { if (said.Length > 0) Look(Path.GetFullPath(said), "through GOG's installer", anyOrigin: true); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { }       // no path at all
            int left = MostFolders;
            foreach (var place in places) Down(place.Folder, place.Depth, place.Where);
            return found;

            void Down(string folder, int depth, string where)
            {
                if (left-- <= 0) return;
                Look(folder, where);
                if (depth == 0) return;
                foreach (var d in Folders(folder))
                {
                    // Windows' own folders, and the user's, which in a Wine prefix are links into the home folder
                    if (Path.GetFileName(d).ToLowerInvariant() is "windows" or "users" or "programdata" or "dosdevices" or "static" or "runtime") continue;
                    bool link;
                    try { link = File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                    if (link) Look(d, where); else Down(d, depth - 1, where);
                }
            }
        }

        /// <summary>
        /// The game in a folder, or null when it is none that is known here: GOG's paper about the product beside u9.exe, static/, runtime/
        /// and Options.ini, in any case. A folder of any origin, one the registry names, needs only u9.exe, static/ and runtime/.
        /// </summary>
        public static FoundGame Recognise(string folder, string where, bool anyOrigin = false)
        {
            try
            {
                if (!Directory.Exists(folder)) return null;
                var names = Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e).ToLowerInvariant()).ToHashSet();
                if (!anyOrigin && !(names.Contains(GogInfo) && names.Contains("options.ini"))) return null;
                var folders = Directory.EnumerateDirectories(folder).Select(e => Path.GetFileName(e).ToLowerInvariant()).ToHashSet();
                if (!folders.Contains("static") || !folders.Contains("runtime") || GamePaths.FindExe(folder) is not string exe) return null;
                return new FoundGame(folder, where, ProgramOf(exe), GameCopy.SourceOf(folder) != null, names.Contains(GogInfo));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>Which program a u9.exe is, by its SHA-256.</summary>
        public static GameProgram ProgramOf(string exe)
        {
            if (new FileInfo(exe).Length > 64 << 20) return GameProgram.Unknown;
            return FileId.Hash(File.ReadAllBytes(exe)) switch
            {
                "83915175abaf8a65dab96fc42f1feed24a78f55dc8b28a736b61ffa83314b545" => GameProgram.Gog,
                "9437b0b0e705ce885e3be1a99a2919fffda39b62fbb305b3cd264a934da55805" => GameProgram.Unofficial,
                _ => GameProgram.Unknown,
            };
        }

        public static string NameOf(GameProgram p) => p switch
        {
            GameProgram.Gog => "GOG's u9.exe", GameProgram.Unofficial => "the unofficial u9.exe 1.19f", _ => "a u9.exe this version of the editor does not know",
        };

        static IEnumerable<string> Folders(string folder)
        {
            try { return Directory.Exists(folder) ? Directory.GetDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase) : Array.Empty<string>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        /// <summary>A folder's own path, with every link on the way followed.</summary>
        internal static string RealPath(string path) => RealPath(Path.GetFullPath(path), 40);

        static string RealPath(string path, int links)
        {
            string at = Path.GetPathRoot(path);
            foreach (var part in path[at.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                at = Path.Combine(at, part);
                // LinkTarget is null for what is no link, and for what is not there (yet)
                if (links > 0 && new DirectoryInfo(at).LinkTarget is { } to) at = RealPath(Path.GetFullPath(to, Path.GetDirectoryName(at)), --links);
            }
            return at;
        }
    }
}
