using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace U9Editor.Core
{
    /// <summary>A recovery copy on disk: when it was made, why, what was unsaved then, and its parts without their content.</summary>
    public sealed class RecoveryCopy
    {
        public DateTime Time { get; set; }
        public string Game { get; set; }
        /// <summary>Why it was made ("by itself", "by hand").</summary>
        public string Why { get; set; }
        /// <summary>What was not saved, in words.</summary>
        public List<string> Unsaved { get; set; } = new();
        /// <summary>The map that was open.</summary>
        public int Map { get; set; } = -1;
        public List<Part> Parts { get; set; } = new();
        [JsonIgnore] public string Folder { get; set; }
        [JsonIgnore] public long Bytes { get; set; }

        /// <param name="File">The file it would be saved to, and how long it was and when it was written at the time of the copy.</param>
        public sealed record Part(string Name, string File, long Length, DateTime Written);

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}   {string.Join(", ", Unsaved)}   ({Why}, {Math.Max(1, Bytes / 1024):N0} KB)");
    }

    /// <summary>
    /// Copies of the unsaved work of one game folder, made every few minutes, in the editor's own folder: one folder for each game and
    /// in it one for each copy. Nothing is written into the game. Only the newest so many are kept. From the Underworld editor's checkpoints.
    /// </summary>
    public sealed class RecoveryCopies
    {
        public const int DefaultMinutes = 5, DefaultKeep = 20, MostKept = 1000;
        const string About = "copy.json", Unfinished = ".part";

        public string Root { get; }
        public string Game { get; }
        string lastPrint;
        /// <summary>The newest copy made by this run, while it is still there and holds what was unsaved then.</summary>
        public RecoveryCopy Last { get; private set; }

        public RecoveryCopies(string editorFolder, string gameRoot)
        {
            Game = Path.GetFullPath(gameRoot);
            Root = Path.Combine(FolderIn(editorFolder), NameFor(Game));
        }

        /// <summary>A name for what the editor keeps of one game folder.</summary>
        public static string NameFor(string gameRoot)
        {
            string game = Path.GetFullPath(gameRoot), key = OperatingSystem.IsWindows() ? game.ToUpperInvariant() : game;
            string name = new(Path.GetFileName(Path.TrimEndingDirectorySeparator(game)).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
            return $"{name}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..10].ToLowerInvariant()}";
        }

        /// <summary>Where the copies of all games are.</summary>
        public static string FolderIn(string editorFolder) => Path.Combine(editorFolder, "recovery");

        static (long Length, DateTime Written) Stamp(string file)
        {
            var f = file == null ? null : new FileInfo(file);
            return f?.Exists == true ? (f.Length, f.LastWriteTimeUtc) : (-1, default);
        }

        /// <summary>Whether the file a part belongs to has been written since the copy was made, such as by Save.</summary>
        public static bool SavedSince(RecoveryCopy.Part p) => p.File != null && Stamp(p.File) != (p.Length, p.Written);

        static string Print(IEnumerable<RecoveryPart> parts)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var p in parts) { sha.AppendData(Encoding.UTF8.GetBytes($"{p.Name}\n{p.Data.Length}\n")); sha.AppendData(p.Data); }
            return Convert.ToHexString(sha.GetHashAndReset());
        }

        /// <summary>
        /// Writes a copy; null when there is nothing unsaved, or nothing has changed since the last one and <paramref name="always"/>
        /// is not asked. It appears under its name only when it is whole. Copies in <paramref name="inUse"/> are not thrown away.
        /// </summary>
        public RecoveryCopy Write(IReadOnlyList<RecoveryPart> parts, IEnumerable<string> unsaved, int map, string why, int keep, bool always = false, IReadOnlyCollection<string> inUse = null)
        {
            if (parts.Count == 0) { (lastPrint, Last) = (null, null); return null; }
            string print = Print(parts);
            if (print == lastPrint && !always && Last != null && Directory.Exists(Last.Folder)) return null;
            var c = new RecoveryCopy { Time = DateTime.UtcNow, Game = Game, Why = why, Unsaved = unsaved.ToList(), Map = map };
            string folder = Path.Combine(Root, c.Time.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
            string part = folder + Unfinished;
            try
            {
                Directory.CreateDirectory(part);
                foreach (var p in parts)
                {
                    var (length, written) = Stamp(p.File);
                    c.Parts.Add(new(p.Name, p.File, length, written));
                    using var f = File.Create(Path.Combine(part, FileOf(c.Parts.Count - 1)));
                    using var z = new GZipStream(f, CompressionLevel.Fastest);
                    z.Write(p.Data);
                }
                File.WriteAllText(Path.Combine(part, About), JsonSerializer.Serialize(c, new JsonSerializerOptions { WriteIndented = true }));
                Directory.Move(part, folder);
            }
            catch { try { Directory.Delete(part, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } throw; }
            c.Folder = folder;
            c.Bytes = SizeOf(folder);
            (lastPrint, Last) = (print, c);
            Prune(keep, inUse);
            return c;
        }

        static string FileOf(int part) => $"{part:000}.gz";
        static long SizeOf(string folder) => new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length);

        /// <summary>The copies of this game, the newest first. Unfinished and unreadable ones are left out.</summary>
        public List<RecoveryCopy> List() =>
            !Directory.Exists(Root) ? new() : Directory.EnumerateDirectories(Root).Select(Read).Where(c => c != null).OrderByDescending(c => c.Time).ToList();

        public static RecoveryCopy Read(string folder)
        {
            try
            {
                string about = Path.Combine(folder, About);
                if (folder.EndsWith(Unfinished, StringComparison.Ordinal) || !File.Exists(about)) return null;
                var c = JsonSerializer.Deserialize<RecoveryCopy>(File.ReadAllText(about));
                if (c == null) return null;
                c.Folder = folder;
                c.Bytes = SizeOf(folder);
                return c;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>A copy's parts with their content, of all or those asked for.</summary>
        public static List<RecoveryPart> PartsOf(RecoveryCopy c, Func<RecoveryCopy.Part, bool> which = null)
        {
            var list = new List<RecoveryPart>();
            for (int i = 0; i < c.Parts.Count; i++)
            {
                var p = c.Parts[i];
                if (which != null && !which(p)) continue;
                using var z = new GZipStream(File.OpenRead(Path.Combine(c.Folder, FileOf(i))), CompressionMode.Decompress);
                var m = new MemoryStream();
                z.CopyTo(m);
                list.Add(new(p.Name, p.File, m.ToArray()));
            }
            return list;
        }

        /// <summary>Throws away all but the newest so many copies, and what was left of unfinished ones. Returns how many copies went.</summary>
        public int Prune(int keep, IReadOnlyCollection<string> inUse = null)
        {
            int n = 0;
            foreach (var c in List().Skip(Math.Clamp(keep, 1, MostKept)).Where(c => inUse?.Contains(c.Folder) != true)) if (Delete(c)) n++;
            foreach (var d in Directory.Exists(Root) ? Directory.EnumerateDirectories(Root, "*" + Unfinished).ToList() : new())
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromHours(1)) try { Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return n;
        }

        public bool Delete(RecoveryCopy c)
        {
            try { Directory.Delete(c.Folder, true); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>
    /// What a running editor leaves in its own folder (running-PID.json): the game it has open, what is not saved and which copy
    /// holds it. A run that ends as it should takes it away; one whose program is gone means a crash, a kill or a power cut.
    /// </summary>
    public sealed class RunMarker
    {
        public int Pid { get; set; }
        /// <summary>When the program started: tells this run from a later program with the same number.</summary>
        public DateTime Started { get; set; }
        public DateTime Updated { get; set; }
        public string Game { get; set; }
        public List<string> Unsaved { get; set; } = new();
        /// <summary>The folder of the newest copy of what is not saved; null for none.</summary>
        public string Copy { get; set; }
        [JsonIgnore] public string Path { get; set; }

        static string PathOf(string folder, int pid) => System.IO.Path.Combine(folder, $"running-{pid}.json");

        public static RunMarker OfThisRun()
        {
            using var p = Process.GetCurrentProcess();
            return new RunMarker { Pid = p.Id, Started = p.StartTime.ToUniversalTime() };
        }

        public void Write(string folder)
        {
            Directory.CreateDirectory(folder);
            Updated = DateTime.UtcNow;
            SafeFiles.WriteText(Path = PathOf(folder, Pid), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        public void Forget()
        {
            try { if (Path != null) File.Delete(Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static DateTime? StartOf(int pid)
        {
            try { using var p = Process.GetProcessById(pid); return p.HasExited ? null : p.StartTime.ToUniversalTime(); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        }

        public static List<RunMarker> All(string folder)
        {
            var list = new List<RunMarker>();
            if (!Directory.Exists(folder)) return list;
            foreach (var f in Directory.EnumerateFiles(folder, "running-*.json"))
                try { if (JsonSerializer.Deserialize<RunMarker>(File.ReadAllText(f)) is { } m) { m.Path = f; list.Add(m); } }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return list;
        }

        /// <summary>The runs that did not end as they should, the newest first.</summary>
        public static List<RunMarker> LeftBehind(string folder, Func<int, DateTime?> startOf = null) =>
            All(folder).Where(m => (startOf ?? StartOf)(m.Pid) is not { } s || Math.Abs((s - m.Started).TotalSeconds) > 5).OrderByDescending(m => m.Updated).ToList();
    }
}
