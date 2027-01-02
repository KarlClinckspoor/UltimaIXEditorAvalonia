using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// The sample adventure in a game folder of its own: a copy of the user's game, from its original files, with
    /// <see cref="SampleAdventure"/> built into it. The user's folder is only read.
    /// </summary>
    public static class SampleGame
    {
        /// <summary>Tells a folder made here from any other, and holds the path of the game it was copied from.</summary>
        const string Marker = "u9editor-sample.txt";

        // the films, the player's own games and mods, and what the editor and the mod manager keep beside the game's files
        static readonly string[] LeftOut = { "movies", "savegame", "mods", "u9gl", "dsound.dll", GamePaths.ModdedExe, "fixes_log.txt", Marker, GameCopy.Marker, ClangBuild.Folder };
        // and savegame_NAME, the games played with text mods; u9editor-*.json, the pieces, groups and rooms of the game's own maps
        static readonly string[] LeftOutEndings = { SafeFiles.Original, SafeFiles.BeforeRepair, ".part", ".new", ".u9mm-new", ".pdf", ".patches.json" };

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "U9Editor", "lantern-isle");

        /// <summary>Whether the island was made before 2026-12-30 (editor of 29 December or older): then most of what is in its house never shows in the game (see <see cref="Prefab.MadeVisible"/>).</summary>
        public static bool LacksFurniture(string folder)
        {
            try
            {
                return GamePaths.Find(folder, $"runtime/nonfixed.{SampleAdventure.Map}") is string f
                    && ObjectMap.Load(f, ObjectFileKind.Nonfixed).Objects.Count(o => !o.Removed && o.Type == 1886 && (o.Flags & StandingGround.AbsentFlags) == StandingGround.AbsentFlags) > 0;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { return false; }
        }

        /// <summary>Whether the island was made before the story had its cave and lighthouse.</summary>
        public static bool LacksCave(string folder) => SourceOf(folder) != null && GamePaths.Find(folder, $"static/terrain.{SampleAdventure.CaveMap}") == null;

        /// <summary>The game a sample's folder was copied from; null when the folder is not a sample's.</summary>
        public static string SourceOf(string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            string marker = Path.Combine(root, Marker);
            return File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;
        }

        /// <summary>Why the sample cannot be made from this game, or null.</summary>
        public static string Problem(string source) =>
            NewGameStart.Of(source) == null ? "The example adventure needs u9.exe of version 1.19f in the game folder." : null;

        /// <summary>How many bytes the copy takes.</summary>
        public static long Size(string source) => Files(source).Sum(f => Length(f.From));

        /// <summary>
        /// Makes the folder. It is built under another name first, so one that is there is replaced only by a finished one, and
        /// a cancelled or failed attempt leaves nothing behind.
        /// </summary>
        /// <param name="progress">Told the part that is done (0 to 1) while the files are copied, then 1 while the adventure is built.</param>
        public static void Make(string source, string folder, string shippedNames, Action<double> progress = null, CancellationToken cancel = default)
        {
            source = Path.GetFullPath(source);
            folder = Path.GetFullPath(folder);
            if (SourceOf(source) != null) throw new InvalidOperationException("This folder is the example adventure already.");
            if (Problem(source) is string problem) throw new InvalidOperationException(problem);
            if (Directory.Exists(folder) && SourceOf(folder) == null) throw new IOException($"{folder} is there already and was not made by the editor.");
            string part = folder + ".part";
            if (Directory.Exists(part))
            {
                if (SourceOf(part) == null) throw new IOException($"{part} is there already and was not made by the editor.");
                Directory.Delete(part, true);
            }
            var files = Files(source).ToList();
            long total = files.Sum(f => Length(f.From)), done = 0;
            Directory.CreateDirectory(part);
            try
            {
                File.WriteAllText(Path.Combine(part, Marker), source);
                long free = new DriveInfo(part).AvailableFreeSpace;
                if (free < total + 100_000_000) throw new IOException($"The copy needs {total / 1e9:0.0} GB, and {free / 1e9:0.0} GB are free where {folder} would be.");
                foreach (var name in new[] { "Movies", "savegame" }) Directory.CreateDirectory(Path.Combine(part, name));     // empty: the game looks for them
                foreach (var (from, to) in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    string path = Path.Combine(part, to);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.Copy(from, path);
                    var how = File.GetAttributes(path);
                    if (how.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, how & ~FileAttributes.ReadOnly);        // as from a CD
                    done += Length(from);
                    progress?.Invoke(total == 0 ? 1 : (double)done / total);
                }
                cancel.ThrowIfCancellationRequested();
                SampleAdventure.Build(part, shippedNames);
                foreach (var f in Files(part).Where(f => MapOf(f.To) is int m && SampleAdventure.Quarries.Contains(m)).ToList()) File.Delete(f.From);        // what the island needs has been taken from them
                cancel.ThrowIfCancellationRequested();
                // the old one only changes its name first: with a file of it open in another program, that fails while all of it is still there
                string old = null;
                if (Directory.Exists(folder))
                {
                    old = folder + ".old";
                    for (int n = 2; Directory.Exists(old); n++) old = $"{folder}.old-{n}";
                    Directory.Move(folder, old);
                }
                try { Directory.Move(part, folder); }
                catch { if (old != null) Directory.Move(old, folder); throw; }
                try { if (old != null) Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // the new one is there all the same
            }
            catch
            {
                if (Directory.Exists(part)) Directory.Delete(part, true);
                throw;
            }
        }

        /// <summary>The map a file holds the ground or the objects of; null for a file of no single map. Map 0's belongs to the characters.</summary>
        static int? MapOf(string path)
        {
            var m = System.Text.RegularExpressions.Regex.Match(path.Replace('\\', '/').ToLowerInvariant(), @"^(static/(terrain|fixed)|runtime/nonfixed)\.(\d+)$");
            return m.Success && int.Parse(m.Groups[3].Value) is int n && n != 0 ? n : null;
        }

        /// <summary>What is copied: each file with its place in the copy. A file the editor changed comes from its .orig. The game's maps stay behind, but for those the island is made from, which go when it is done.</summary>
        static IEnumerable<(string From, string To)> Files(string source)
        {
            IEnumerable<(string, string)> In(string dir)
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    string name = Path.GetFileName(f).ToLowerInvariant(), to = Path.GetRelativePath(source, f);
                    if (LeftOutEndings.Any(name.EndsWith) || dir == source && (LeftOut.Contains(name) || name.StartsWith("u9editor-"))) continue;
                    if (GamePaths.IsNewMapFile(to.Replace('\\', '/').ToLowerInvariant())) continue;
                    if (MapOf(to) is int map && !SampleAdventure.Quarries.Contains(map)) continue;
                    yield return (File.Exists(f + SafeFiles.Original) ? f + SafeFiles.Original : f, to);
                }
                foreach (var d in Directory.EnumerateDirectories(dir))
                    if (dir != source || Path.GetFileName(d).ToLowerInvariant() is var sub && !LeftOut.Contains(sub) && !sub.StartsWith("savegame"))
                        foreach (var f in In(d)) yield return f;
            }
            return In(Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar));
        }

        /// <summary>The size of a file, or of the one a link leads to.</summary>
        static long Length(string path) => new FileInfo(new FileInfo(path).ResolveLinkTarget(true)?.FullName ?? path).Length;
    }
}
