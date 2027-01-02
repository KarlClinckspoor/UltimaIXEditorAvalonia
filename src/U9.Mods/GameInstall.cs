using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace U9.Mods
{
    /// <summary>
    /// One game folder under the mod manager (docs/mod-format.md, "The manager"): applies a set of mods all or nothing,
    /// keeps the originals in a vault, puts the original game back, and writes the patched executable as u9-mod.exe.
    /// </summary>
    public sealed class GameInstall
    {
        public const string MarkerName = ".u9mm-target.json", NewSuffix = ".u9mm-new";
        public string Root { get; }
        public string Home { get; }
        public string ExePath { get; }
        /// <summary>The original u9.exe's identity.</summary>
        public FileId ExeId { get; }
        /// <summary>
        /// The vault and the journal are per game folder and executable: two folders with one u9.exe may hold different
        /// files. Up to version 0.0.6 the executable alone named them (<see cref="OldKey"/>).
        /// </summary>
        string Key { get; }
        string OldKey => ExeId.Sha256[..16];
        string Vault => VaultOf(Key);
        string VaultOf(string key) => Path.Combine(Home, "vault", key);
        string Journal => JournalOf(Key);
        string JournalOf(string key) => Path.Combine(Home, "journal-" + key + ".json");
        string Marker => Path.Combine(Root, MarkerName);
        /// <summary>Called before each rename of an apply, for tests of changes cut off half way.</summary>
        internal Action<string> BeforeRename;

        /// <summary>The manager's own folder: U9MM_HOME, else %APPDATA%\U9ModManager.</summary>
        public static string DefaultHome =>
            Environment.GetEnvironmentVariable("U9MM_HOME") is { Length: > 0 } h ? h
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "U9ModManager");

        public GameInstall(string gameRoot, string home = null) : this(gameRoot, home, false) { }

        GameInstall(string gameRoot, string home, bool onlyLook)
        {
            Root = Path.GetFullPath(gameRoot);
            Home = home ?? DefaultHome;
            ExePath = GamePaths.FindExe(Root) ?? throw new FileNotFoundException("No u9.exe in " + Root);
            ExeId = FileId.Of(File.ReadAllBytes(ExePath));
            string folder = Path.TrimEndingDirectorySeparator(Root);
            if (OperatingSystem.IsWindows()) folder = folder.ToLowerInvariant();
            Key = OldKey + "-" + FileId.Hash(System.Text.Encoding.UTF8.GetBytes(folder))[..16];
            if (onlyLook) return;
            Recover(false);
            TakeOverVault();
        }

        /// <summary>
        /// What the manager did in a folder, for programs that only want to know: nothing is written and no change that stopped half way is
        /// finished. Null when the manager never was here.
        /// </summary>
        public static GameInstall Look(string root, string home = null) =>
            GamePaths.FindExe(root) != null && (File.Exists(Path.Combine(root, MarkerName)) || Directory.Exists(Path.Combine(home ?? DefaultHome, "vault"))) ? new GameInstall(root, home, true) : null;

        /// <summary>A change stopped half way and is not finished yet.</summary>
        public bool Unfinished => File.Exists(Journal) || OldJournal != null;

        /// <summary>Files that were changed after a change stopped half way, which it would write over. It waits for a word on them (<see cref="Apply"/> with overwriteChanged).</summary>
        public IReadOnlyList<string> Waiting { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// Brings along the originals of a folder that was moved, copied, or written by an older manager: the marker names
        /// the vault its files' originals are in. They are copied, as another folder may still need them there.
        /// </summary>
        void TakeOverVault()
        {
            var s = Read();
            if (s.Written.Count == 0 || s.Vault == Key) return;
            CopyOriginals(s.Vault ?? OldKey, s.Written.Keys);
            WriteState(s);
        }

        void CopyOriginals(string fromKey, IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                string from = InVault(fromKey, path);
                if (File.Exists(from)) SafeCopy(from, InVault(Key, path));
            }
        }

        string InVault(string key, string path) => Path.Combine(VaultOf(key), path.Replace('/', Path.DirectorySeparatorChar));

        // ---- state

        public sealed class State
        {
            public List<(string Id, string Version, string Name)> Active = new List<(string, string, string)>();
            /// <summary>Every file the manager wrote, with the hash it wrote.</summary>
            public Dictionary<string, string> Written = new Dictionary<string, string>(StringComparer.Ordinal);
            /// <summary>Those of them that the game did not have: taken away again instead of put back.</summary>
            public HashSet<string> Added = new HashSet<string>(StringComparer.Ordinal);
            public bool ExeCopy;
            /// <summary>The vault the originals of the written files are in (null in a marker of version 0.0.6 or older).</summary>
            internal string Vault;
        }

        /// <summary>What the manager did here. Throws InvalidDataException when the marker cannot be read.</summary>
        public State Read() => File.Exists(Marker) ? Parsed(Marker, StateFrom) : new State();

        static T Parsed<T>(string path, Func<JsonNode, T> read)
        {
            try { return read(JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("it is empty")); }
            catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is FormatException || ex is InvalidDataException)
            {
                throw new InvalidDataException($"{path} is damaged and cannot be read ({ex.Message}).", ex);
            }
        }

        static State StateFrom(JsonNode j)
        {
            var s = new State();
            foreach (var a in j["active"]?.AsArray() ?? new JsonArray()) s.Active.Add(((string)a["id"], (string)a["version"], (string)a["name"]));
            foreach (var kv in j["written"]?.AsObject() ?? new JsonObject()) s.Written[kv.Key] = (string)kv.Value;
            foreach (var a in j["added"]?.AsArray() ?? new JsonArray()) s.Added.Add((string)a);
            s.ExeCopy = (bool?)j["exe_copy"] ?? false;
            s.Vault = (string)j["vault"];
            return s;
        }

        JsonObject ToJson(State s) => new JsonObject
        {
            ["format"] = 1, ["exe"] = ExeId.Sha256, ["vault"] = Key,
            ["active"] = new JsonArray(s.Active.Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["version"] = a.Version, ["name"] = a.Name }).ToArray()),
            ["written"] = new JsonObject(s.Written.OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode)kv.Value))),
            ["added"] = new JsonArray(s.Added.Where(s.Written.ContainsKey).OrderBy(p => p, StringComparer.Ordinal).Select(p => (JsonNode)p).ToArray()),
            ["exe_copy"] = s.ExeCopy,
        };

        void WriteState(State s)
        {
            if (s.Active.Count == 0 && s.Written.Count == 0 && !s.ExeCopy) { File.Delete(Marker); return; }
            WriteJson(Marker, ToJson(s));
        }

        /// <summary>
        /// The original of a mod path: the vault's copy when the manager changed it, else the game's file (null if none, and
        /// for a file that a mod added).
        /// </summary>
        public byte[] ReadOriginal(string path)
        {
            if (GamePaths.MayBeAdded(path) && Read().Added.Contains(path)) return null;
            string v = InVault(Key, path);
            if (File.Exists(v)) return File.ReadAllBytes(v);
            var f = GamePaths.Find(Root, path);
            return f != null ? File.ReadAllBytes(f) : null;
        }

        /// <summary>The path of the original the manager keeps of a file, null for none.</summary>
        public string KeptOriginal(string path)
        {
            string v = InVault(Key, path);
            if (File.Exists(v)) return v;
            // a folder that was moved or copied: the marker names the vault
            return File.Exists(Marker) && Read() is var s && s.Written.ContainsKey(path) && InVault(s.Vault ?? OldKey, path) is var o && File.Exists(o) ? o : null;
        }

        /// <summary>Files the manager wrote that have changed since (by the editor, by hand): they would be lost.</summary>
        public List<string> ChangedSince()
        {
            var s = Read();
            var list = new List<string>();
            foreach (var kv in s.Written)
            {
                var f = GamePaths.Find(Root, kv.Key);
                if (f == null && s.Added.Contains(kv.Key)) continue;       // deleted by hand: nothing to lose
                if (f == null || FileId.Hash(File.ReadAllBytes(f)) != kv.Value) list.Add(kv.Key);
            }
            return list;
        }

        /// <summary>
        /// Files a set of mods would overwrite that are neither what the manager wrote nor the original it keeps: work done
        /// after the original game was put back.
        /// </summary>
        List<string> ChangedOriginals(IEnumerable<string> paths, State s)
        {
            var list = new List<string>();
            foreach (var path in paths.Distinct(StringComparer.Ordinal).Where(p => !s.Written.ContainsKey(p)))
            {
                string v = InVault(Key, path);
                var f = GamePaths.Find(Root, path);
                if (f != null && File.Exists(v) && !SameBytes(f, File.ReadAllBytes(v))) list.Add(path);
            }
            return list;
        }

        static bool SameBytes(string file, byte[] data) =>
            new FileInfo(file).Length == data.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(data);

        // ---- applying

        /// <summary>What a set of mods would give here (nothing written).</summary>
        public StackResult Plan(IReadOnlyList<ModPackage> mods)
        {
            var r = ModStack.Compose(mods, ReadOriginal, File.ReadAllBytes(ExePath));
            var texts = r.Files.Keys.Where(GamePaths.IsConversation).Select(GamePaths.TextModOf).Distinct().ToList();
            // with a list of its own the port reads only the text mods named there
            if (texts.Count > 0 && GamePaths.Find(Root, "mods/load.txt") is string load)
            {
                var named = File.ReadLines(load).Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
                foreach (var t in texts.Where(t => !named.Contains(t))) r.Notes.Add($"mods/load.txt does not name {t}, so the Linux port will not read its conversations. Add a line with that name.");
            }
            return r;
        }

        /// <summary>
        /// Makes the game folder what the mods (in order) give: every file a mod changes gets its new content, every file
        /// changed before and no longer gets its original back, and u9-mod.exe is written (or removed). All or nothing;
        /// refuses when the set clashes or a file it would write holds someone's changes (unless <paramref name="overwriteChanged"/>).
        /// An earlier change cut off half way is finished first.
        /// </summary>
        public StackResult Apply(IReadOnlyList<ModPackage> mods, bool overwriteChanged = false, bool largeAddressAware = true)
        {
            Recover(overwriteChanged);
            if (Waiting.Count > 0)
            {
                var stopped = new StackResult();
                stopped.Drifted.AddRange(Waiting);
                stopped.Clashes.Add("An earlier change stopped half way, and since then these files were changed by the editor or by hand: " + string.Join(", ", Waiting) +
                                    ". Finishing it writes over them. When it does, each is kept beside the new one as .before-mod.");
                return stopped;
            }
            var state = Read();
            var plan = Plan(mods);
            // without its original a file still as the manager wrote it cannot go back; one put back by hand counts as changed
            var changed = ChangedSince();
            var lost = state.Written.Keys.Where(p => !state.Added.Contains(p) && !File.Exists(InVault(Key, p)) && !changed.Contains(p)).ToList();
            if (lost.Count > 0)
                plan.Clashes.Add($"The originals of {string.Join(", ", lost)} are missing from {Vault}: copy those files from a clean copy of the game, then try again.");
            else if (!overwriteChanged)
            {
                plan.Drifted.AddRange(changed.Concat(ChangedOriginals(mods.SelectMany(m => m.Files).Select(f => f.Path), state)));
                if (plan.Drifted.Count > 0)
                    plan.Clashes.Add("These files were changed by the editor or by hand, and those changes would be lost: " + string.Join(", ", plan.Drifted) +
                                     ". Make a mod of them first, or apply anyway to overwrite them.");
            }
            if (!plan.Ok) return plan;
            // what every touched file must become
            var want = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var drop = new List<string>();
            foreach (var path in state.Written.Keys.Union(plan.Files.Keys))
            {
                if (plan.Added.Contains(path)) { want[path] = plan.Files[path]; continue; }
                if (state.Added.Contains(path)) { if (GamePaths.Find(Root, path) is string gone) drop.Add(gone); continue; }
                if (GamePaths.Find(Root, path) == null && KeptOriginal(path) == null) throw new FileNotFoundException($"The game has no {path}.");
                want[path] = plan.Files.TryGetValue(path, out var b) ? b : ReadOriginal(path);
            }
            // originals into the vault before anything changes
            foreach (var path in plan.Files.Keys.Where(p => !plan.Added.Contains(p)))
            {
                string v = InVault(Key, path);
                if (!File.Exists(v)) SafeCopy(GamePaths.Find(Root, path) ?? throw new FileNotFoundException($"The game has no {path}."), v);
            }
            // the new contents beside their targets, then the journal, then the renames
            var steps = new List<(string Temp, string Target)>();
            void Beside(string temp, byte[] content)
            {
                try { WriteThrough(temp, content); }
                catch
                {
                    // nothing has changed yet, and a full disk must not stay full of what nobody will use
                    foreach (var s in steps) try { File.Delete(s.Temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    throw;
                }
            }
            foreach (var kv in want)
            {
                string target = GamePaths.Find(Root, kv.Key) ?? GamePaths.PlaceFor(Root, kv.Key);
                if (File.Exists(target) && SameBytes(target, kv.Value)) continue;
                string temp = target + NewSuffix;
                Directory.CreateDirectory(Path.GetDirectoryName(temp));      // a text mod's folder is new
                steps.Add((temp, target));
                Beside(temp, kv.Value);
            }
            byte[] modExe = null;
            if (plan.ExePatches.Count > 0)
            {
                modExe = File.ReadAllBytes(ExePath);
                ExePatches.Apply(modExe, plan.ExePatches);
                if (largeAddressAware) ExePatches.SetLargeAddressAware(modExe);
                string exeTemp = Path.Combine(Root, GamePaths.ModdedExe + NewSuffix);
                steps.Add((exeTemp, Path.Combine(Root, GamePaths.ModdedExe)));
                Beside(exeTemp, modExe);
            }
            var next = new State { ExeCopy = modExe != null };
            next.Active.AddRange(mods.Select(m => (m.Id, m.Version, m.Name)));
            foreach (var kv in plan.Files) next.Written[kv.Key] = FileId.Hash(kv.Value);
            next.Added.UnionWith(plan.Added);
            Directory.CreateDirectory(Home);
            WriteJson(Journal, new JsonObject
            {
                ["root"] = Root,
                ["steps"] = new JsonArray(steps.Select(s => (JsonNode)new JsonObject { ["temp"] = s.Temp, ["target"] = s.Target, ["old"] = HashOf(s.Target), ["new"] = HashOf(s.Temp) }).ToArray()),
                ["drop"] = new JsonArray(drop.Select(p => (JsonNode)p).ToArray()),
                ["drop_exe"] = modExe == null && state.ExeCopy,
                ["next"] = ToJson(next),
            });
            Recover(false);
            return plan;
        }

        /// <summary>Puts the original game back (applies no mods).</summary>
        public StackResult Original(bool overwriteChanged = false) => Apply(Array.Empty<ModPackage>(), overwriteChanged);

        /// <summary>
        /// Carries out the journal, if there is one: the renames not done yet, then the marker, then the journal goes. An apply
        /// ends with this, and one cut off half way (a crash, a locked file) is finished by the next call: the new files were
        /// all written before the journal. When a file is still locked it throws, and the journal stays. When one was changed meanwhile nothing
        /// is done, unless <paramref name="overwrite"/>, which keeps it beside the new one: see <see cref="Waiting"/>.
        /// </summary>
        public void Recover(bool overwrite = false)
        {
            Waiting = Array.Empty<string>();
            if (File.Exists(Journal)) Finish(Journal, overwrite);
            else if (OldJournal is string old) Finish(old, overwrite);
        }

        string OldJournal => JournalOf(OldKey) is var old && File.Exists(old) && Parsed(old, j => (string)j["root"]) == Root ? old : null;

        static string HashOf(string path) => File.Exists(path) ? FileId.Hash(File.ReadAllBytes(path)) : "";

        /// <summary>Whether a file is neither what it was when the change began nor what the change makes it. A journal of an older manager has no hashes: then by its time.</summary>
        static bool ChangedMeanwhile(JsonNode step, string journal)
        {
            string target = (string)step["target"], was = (string)step["old"];
            if (!File.Exists((string)step["temp"]) || !File.Exists(target)) return false;
            return was == null ? File.GetLastWriteTimeUtc(target) > File.GetLastWriteTimeUtc(journal) : HashOf(target) is var now && now != was && now != (string)step["new"];
        }

        void Finish(string journal, bool overwrite)
        {
            var changed = Parsed(journal, j => (j["steps"]?.AsArray() ?? new JsonArray()).Where(s => ChangedMeanwhile(s, journal)).Select(s => (string)s["target"]).ToList());
            if (changed.Count > 0 && !overwrite) { Waiting = changed.Select(c => GamePaths.Relative(Root, c) ?? Path.GetFileName(c)).ToList(); return; }
            foreach (var c in changed)
            {
                string aside = c + ".before-mod";
                for (int n = 2; File.Exists(aside); n++) aside = $"{c}.before-mod-{n}";
                SafeCopy(c, aside);
            }
            var (steps, next, dropExe, drop) = Parsed(journal, j => (
                (j["steps"]?.AsArray() ?? new JsonArray()).Select(s => (Temp: (string)s["temp"], Target: (string)s["target"])).ToList(),
                j["next"] is JsonNode n ? StateFrom(n) : null, (bool?)j["drop_exe"] ?? false,
                (j["drop"]?.AsArray() ?? new JsonArray()).Select(p => (string)p).ToList()));
            foreach (var (temp, target) in steps)
            {
                if (!File.Exists(temp)) continue;
                BeforeRename?.Invoke(target);
                File.Move(temp, target, true);
            }
            foreach (var path in drop)
            {
                string rel = GamePaths.Relative(Root, path);
                if (!GamePaths.MayBeAdded(rel)) continue;
                if (File.Exists(path)) File.Delete(path);
                if (!GamePaths.IsConversation(rel)) continue;
                // the folders of a text mod go with its last file
                for (string d = Path.GetDirectoryName(path), end = Path.GetDirectoryName(Path.GetDirectoryName(d)); d != end && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)) Directory.Delete(d);
            }
            string modExe = Path.Combine(Root, GamePaths.ModdedExe);
            if (dropExe && File.Exists(modExe)) File.Delete(modExe);
            if (next == null)
            {
                // An old journal does not say which mods it was for: at least the files are known as the manager's.
                next = Read();
                var paths = steps.Select(s => GamePaths.Relative(Root, s.Target)).Where(p => p != null).ToList();
                CopyOriginals(next.Vault ?? OldKey, paths.Concat(next.Written.Keys));
                foreach (var path in paths)
                {
                    var now = File.ReadAllBytes(GamePaths.Find(Root, path) ?? throw new FileNotFoundException($"The game has no {path}."));
                    if (ReadOriginal(path).AsSpan().SequenceEqual(now)) next.Written.Remove(path); else next.Written[path] = FileId.Hash(now);
                }
                next.ExeCopy = File.Exists(modExe);
            }
            WriteState(next);
            File.Delete(journal);
        }

        /// <summary>Starts the game: u9-mod.exe when the active mods patch the executable, else u9.exe.</summary>
        public Process Launch()
        {
            string modExe = Path.Combine(Root, GamePaths.ModdedExe);
            string exe = Read().ExeCopy && File.Exists(modExe) ? modExe : ExePath;
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("The manager starts the game on Windows only. On Linux start it with Wine or the Linux port, or with Play from here in the editor.");
            return Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = Root, UseShellExecute = false });
        }

        static void WriteJson(string path, JsonObject j)
        {
            WriteThrough(path + ".part", System.Text.Encoding.UTF8.GetBytes(j.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
            File.Move(path + ".part", path, true);
        }

        /// <summary>Writes a file and waits until it is on the disk: what the journal says is there must be.</summary>
        static void WriteThrough(string path, byte[] data)
        {
            using var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            f.Write(data);
            f.Flush(true);
        }

        static void SafeCopy(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to + ".part", true);
            File.Move(to + ".part", to, true);
        }
    }
}
