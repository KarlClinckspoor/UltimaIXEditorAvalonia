using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Mods
{
    /// <summary>Which u9.exe a game folder has.</summary>
    public enum GameProgram { Unknown, Gog, Unofficial }

    /// <summary>A game that was found: its folder, how it was found, which u9.exe it has, and whether the editor made it as a copy.</summary>
    public sealed record FoundGame(string Folder, string Where, GameProgram Program, bool IsCopy)
    {
        public string ProgramName => GameFinder.NameOf(Program);
    }

    /// <summary>What the registry says. Behind an interface, so that what is done with it can be tested anywhere.</summary>
    public interface IInstallRegistry
    {
        /// <summary>The folder GOG's installer wrote down for a product, or null.</summary>
        string GogFolder(string product);
    }

    /// <summary>Windows' registry. The key is from general knowledge and was never tried on real Windows.</summary>
    public sealed class WindowsRegistry : IInstallRegistry
    {
        public string GogFolder(string product)
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games\" + product);
                return key?.GetValue("path") as string;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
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
        const string GogInfo = "goggame-" + GogProduct + ".info";
        const int MostFolders = 20_000;     // of all places together

        /// <summary>A folder to look in, and how many folders below it a game may lie.</summary>
        public readonly record struct Place(string Folder, int Depth, string Where);

        readonly IInstallRegistry registry;
        readonly IReadOnlyList<Place> places;

        public GameFinder(IInstallRegistry registry, IEnumerable<Place> places) { this.registry = registry; this.places = places.ToList(); }

        /// <summary>For this computer.</summary>
        public static GameFinder Here() => new(new WindowsRegistry(),
            OperatingSystem.IsWindows() ? WindowsPlaces() : LinuxPlaces(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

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
            var prefixes = new List<string> { Path.Combine(home, ".wine") };
            foreach (var parent in new[] { ".local/share/wineprefixes", "Games", "Games/Heroic/Prefixes", "Games/Heroic/Prefixes/default", ".local/share/bottles/bottles", ".var/app/com.usebottles.bottles/data/bottles/bottles" })
                prefixes.AddRange(Folders(Path.Combine(home, parent)));
            foreach (var p in prefixes)
                if (Directory.Exists(Path.Combine(p, "drive_c"))) yield return new(Path.Combine(p, "drive_c"), 4, "in a Wine prefix");
        }

        /// <summary>Every game found, each once.</summary>
        public List<FoundGame> Find()
        {
            var found = new List<FoundGame>();
            var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            void Look(string folder, string where)
            {
                if (Recognise(folder, where) is { } game && seen.Add(RealPath(folder))) found.Add(game);
            }
            if (registry?.GogFolder(GogProduct) is { Length: > 0 } said)
                try { Look(Path.GetFullPath(said), "through GOG's installer"); }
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

        /// <summary>The game in a folder, or null when it is none that is known here: GOG's paper about the product beside u9.exe, static/, runtime/ and Options.ini, in any case.</summary>
        public static FoundGame Recognise(string folder, string where)
        {
            try
            {
                if (!Directory.Exists(folder)) return null;
                var names = Directory.EnumerateFileSystemEntries(folder).Select(e => Path.GetFileName(e).ToLowerInvariant()).ToHashSet();
                if (!names.IsSupersetOf(new[] { GogInfo, GamePaths.Exe, "static", "runtime", "options.ini" })) return null;
                var folders = Directory.EnumerateDirectories(folder).Select(e => Path.GetFileName(e).ToLowerInvariant()).ToHashSet();
                if (!folders.Contains("static") || !folders.Contains("runtime") || GamePaths.FindExe(folder) is not string exe) return null;
                return new FoundGame(folder, where, ProgramOf(exe), GameCopy.SourceOf(folder) != null);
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
