using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace U9.Mods
{
    /// <summary>A copy of an installed game to work on. The game copied is only read.</summary>
    public static class GameCopy
    {
        /// <summary>Tells a copy made here from an install, and holds the path of the game it was copied from.</summary>
        public const string Marker = "u9editor-copy.txt";
        const string Unfinished = ".part";
        const long Spare = 100_000_000;

        /// <summary>The game a copy was made from; null when the folder is not a copy made here.</summary>
        public static string SourceOf(string root)
        {
            string marker = Path.Combine(root, Marker);
            return File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;
        }

        /// <summary>A folder for the copy inside one the user picked, with a name that is free.</summary>
        public static string PlaceIn(string parent)
        {
            const string name = "Ultima IX (copy for the editor)";
            return Enumerable.Range(1, 1000).Select(n => Path.Combine(parent, n == 1 ? name : $"{name} {n}")).First(p => !Directory.Exists(p) && !File.Exists(p) && !Directory.Exists(p + Unfinished));
        }

        public static long Size(string source) => Files(Path.GetFullPath(source)).Sum(f => Length(f.From));

        /// <summary>How much room there is where a folder is or would be.</summary>
        public static long Free(string folder)
        {
            var d = new DirectoryInfo(Path.GetFullPath(folder));
            while (!d.Exists && d.Parent != null) d = d.Parent;
            try { return new DriveInfo(OperatingSystem.IsWindows() ? d.Root.FullName : d.FullName).AvailableFreeSpace; }
            catch (ArgumentException) { return long.MaxValue; }        // a network folder has no drive to ask: the copy itself says when it is full
        }

        /// <summary>Why a copy of this size cannot be made there, or null.</summary>
        public static string Problem(string source, string folder, long size)
        {
            string from = Path.TrimEndingDirectorySeparator(GameFinder.RealPath(source)) + Path.DirectorySeparatorChar, to = GameFinder.RealPath(folder) + Path.DirectorySeparatorChar;
            if (to.StartsWith(from, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return "The copy cannot lie inside the game it is made from.";
            if (Directory.Exists(folder) || File.Exists(folder)) return $"{folder} is there already.";
            long free = Free(folder);
            return free < size + Spare ? $"The copy needs {size / 1e9:0.0} GB, and {Math.Max(0, free) / 1e9:0.0} GB are free there." : null;
        }

        /// <summary>Makes the copy. It is built under another name and gets its own at the end; a cancelled or failed one leaves nothing behind.</summary>
        /// <param name="progress">Told the part that is done, 0 to 1.</param>
        public static void Make(string source, string folder, Action<double> progress = null, CancellationToken cancel = default)
        {
            source = Path.GetFullPath(source);
            folder = Path.GetFullPath(folder);
            var files = Files(source).ToList();
            long total = files.Sum(f => Length(f.From)), done = 0;
            if (Problem(source, folder, total) is string problem) throw new IOException(problem);
            string part = folder + Unfinished;
            if (Directory.Exists(part) || File.Exists(part)) throw new IOException($"{part} is there already.");
            Directory.CreateDirectory(part);
            try
            {
                foreach (var name in new[] { "savegame" }) Directory.CreateDirectory(Path.Combine(part, name));       // the game looks for it, also when it is empty
                var buf = new byte[1 << 20];
                foreach (var (from, to) in files)
                {
                    string path = Path.Combine(part, to);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var r = File.OpenRead(from))
                    using (var w = new FileStream(path, FileMode.CreateNew))
                        for (int n; (n = r.Read(buf)) > 0;)
                        {
                            cancel.ThrowIfCancellationRequested();
                            w.Write(buf, 0, n);
                            done += n;
                            progress?.Invoke(total == 0 ? 1 : Math.Min(1, (double)done / total));
                        }
                    File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(from));
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, File.GetUnixFileMode(from) | UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                File.WriteAllText(Path.Combine(part, Marker), source);
                cancel.ThrowIfCancellationRequested();
                Directory.Move(part, folder);
            }
            catch
            {
                Directory.Delete(part, true);
                throw;
            }
        }

        /// <summary>Each file with its place in the copy. The two folders the editor looks for get their names in small letters, as on Linux it finds them only so.</summary>
        static IEnumerable<(string From, string To)> Files(string source)
        {
            IEnumerable<(string, string)> In(string dir, string to, HashSet<string> above)
            {
                string real = GameFinder.RealPath(dir);
                if (above.Contains(real)) yield break;      // a link back up
                var here = new HashSet<string>(above) { real };
                foreach (var f in Directory.EnumerateFiles(dir))
                    if (to != "" || Path.GetFileName(f) != Marker) yield return (f, Path.Combine(to, Path.GetFileName(f)));
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    string name = Path.GetFileName(d);
                    if (to == "" && name.ToLowerInvariant() is "static" or "runtime" or "savegame") name = name.ToLowerInvariant();
                    foreach (var f in In(d, Path.Combine(to, name), here)) yield return f;
                }
            }
            return In(source, "", new());
        }

        /// <summary>The size of a file, or of the one a link leads to.</summary>
        static long Length(string path) => new FileInfo(new FileInfo(path).ResolveLinkTarget(true)?.FullName ?? path).Length;
    }
}
