using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace U9.Mods
{
    /// <summary>
    /// Which files a mod may change (docs/mod-format.md, rule 1) and how its paths are written: lower case,
    /// '/'-separated, relative to the game folder, under static/ or runtime/. On disk a path is found whatever its case.
    /// </summary>
    public static class GamePaths
    {
        public const string Exe = "u9.exe", ModdedExe = "u9-mod.exe";
        static readonly string[] Folders = { "static/", "runtime/" };

        /// <summary>A path as a mod writes it, or null when it is not one a mod may change.</summary>
        public static string Normalise(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Replace('\\', '/').Trim().ToLowerInvariant();
            if (p.StartsWith("/") || p.Contains(':')) return null;
            var parts = p.Split('/');
            if (parts.Any(s => s.Length == 0 || s == "." || s == "..")) return null;
            if (!Folders.Any(f => p.StartsWith(f)) || parts.Length < 2) return null;
            if (p.EndsWith(".orig") || p.EndsWith(".u9mm-new") || p.EndsWith(".new")) return null;
            return p;
        }

        public static bool IsAllowed(string path) => Normalise(path) == path;

        /// <summary>The maps the game came with (by static/terrain.N; the same in every release).</summary>
        static readonly HashSet<int> ShippedMaps = Numbers("0,2-58,60-68,70,77,80-87,89-90,98-105,107,118-131,140-176,179-180,184,186-187,189,192-193,195-196,198-202,205,207,211,213-216,227,230,233,235,237-239");
        static readonly Regex MapFile = new(@"^(?:static/(?:terrain|fixed|texture8|texture16)|runtime/nonfixed)\.(0|[1-9][0-9]{0,2})\z");

        static HashSet<int> Numbers(string runs) => runs.Split(',').Select(r => r.Split('-').Select(int.Parse).ToArray()).SelectMany(r => Enumerable.Range(r[0], r[^1] - r[0] + 1)).ToHashSet();

        /// <summary>The game takes map numbers up to this.</summary>
        public const int LastMap = 255;
        public static bool IsShippedMap(int map) => ShippedMaps.Contains(map);

        /// <summary>A file a mod may add: one of a map whose number the game's own maps do not use.</summary>
        public static bool IsNewMapFile(string path) =>
            path != null && MapFile.Match(path) is { Success: true } m && int.Parse(m.Groups[1].Value) is <= LastMap and int n && !IsShippedMap(n);

        /// <summary>Where a file that is not there yet goes, in the game's own folder whatever its case.</summary>
        public static string PlaceFor(string gameRoot, string modPath)
        {
            string at = gameRoot;
            var parts = modPath.Split('/');
            foreach (var part in parts[..^1])
                at = (Directory.Exists(at) ? Directory.EnumerateDirectories(at).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase)) : null) ?? Path.Combine(at, part);
            return Path.Combine(at, parts[^1]);
        }

        /// <summary>The file on disk for a mod path (any case), or null when the game has no such file.</summary>
        public static string Find(string gameRoot, string modPath)
        {
            string at = gameRoot;
            foreach (var part in modPath.Split('/'))
            {
                if (!Directory.Exists(at)) return null;
                var hit = Directory.EnumerateFileSystemEntries(at).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase));
                if (hit == null) return null;
                at = hit;
            }
            return File.Exists(at) ? at : null;
        }

        /// <summary>The executable on disk (any case), or null.</summary>
        public static string FindExe(string gameRoot) =>
            Directory.Exists(gameRoot) ? Directory.EnumerateFiles(gameRoot).FirstOrDefault(f => string.Equals(Path.GetFileName(f), Exe, StringComparison.OrdinalIgnoreCase)) : null;

        /// <summary>The mod path of a file inside the game folder, or null when a mod may not change it.</summary>
        public static string Relative(string gameRoot, string file)
        {
            var rel = Path.GetRelativePath(gameRoot, file);
            return Normalise(rel);
        }
    }
}
