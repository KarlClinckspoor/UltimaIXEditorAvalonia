using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>What "Play from here" starts.</summary>
    public enum PlayWith
    {
        /// <summary>The game's own u9.exe in the Linux loader (u9linux), without Wine.</summary>
        LinuxPort,
        /// <summary>The rebuilt program (u9_clang.exe) in the same loader.</summary>
        LinuxPortRebuilt,
        /// <summary>u9.exe under Wine with a U9GL build that knows start_at.</summary>
        U9gl,
        /// <summary>u9.exe under Wine as it comes, with a start point in the run's copy of it (<see cref="PlayStart"/>).</summary>
        Wine,
    }

    /// <summary>Where the Avatar starts: map, and position in object units (128 a terrain point; Z is the surface stood on).</summary>
    /// <param name="Facing">Which way the Avatar looks, in degrees clockwise from north, as <see cref="OrbitCamera.Yaw"/>.</param>
    public readonly record struct PlaySpot(int Map, int X, int Y, int Z, float Facing = 0)
    {
        /// <summary>The turn about the vertical as the game takes it: w and z of a quaternion, counter-clockwise, 0 to the north.</summary>
        public (float W, float Z) Turn => (MathF.Cos(Facing * MathF.PI / 360), 0 - MathF.Sin(Facing * MathF.PI / 360));      // 0 - 0, not -0
    }

    public sealed class PlayOptions
    {
        public PlayWith With;
        public bool Invulnerable, Fly;
        /// <summary>The u9linux program (Linux port), or the folder of the U9GL build (dsound.dll, u9log.dll, u9gl.ini).</summary>
        public string Loader, U9glFolder;
        /// <summary>The rebuilt program or the patch that makes it, when it is not beside the loader (<see cref="PlayTest.RebuiltProgram"/>).</summary>
        public string Rebuilt;
        /// <summary>A folder of text mods for the Linux port (as the game's own mods/); null: none.</summary>
        public string Mods;
        /// <summary>The Wine prefix for U9GL and the original program.</summary>
        public string WinePrefix = DefaultWinePrefix;

        public static string DefaultWinePrefix =>
            Environment.GetEnvironmentVariable("U9_WINEPREFIX") is { Length: > 0 } p ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wineprefixes", "u9");
    }

    /// <summary>
    /// A test run of the game from a point of a map. It runs in a folder of its own, made of links to the game folder, with
    /// its own runtime files, settings and an empty savegame folder: so it is a new game (saves keep their own copy of the
    /// nonfixed objects), and nothing the game writes reaches the game folder. Linux only.
    /// </summary>
    public static class PlayTest
    {
        const string Marker = "u9editor-play.txt", LogName = "play.log";
        internal const string CallsName = "play.calls";
        /// <summary>The rebuilt program; until December 2026 it was called u9_hybrid.exe.</summary>
        const string RebuiltName = ClangPatch.ResultName, OldRebuiltName = "u9_hybrid.exe";
        /// <summary>The text mod a run of the rebuilt program gets with the combat changes; it loads last.</summary>
        public const string CombatMod = "zz_editor_combat";
        /// <summary>Seconds after the game's first message loop (the world is up well before) to the teleport.</summary>
        const int TeleportAt = 2;
        /// <summary>
        /// Ends the screen's fade (0x5BEC10; the weather object is at 0x13206D8). A zone in the Avatar's house makes the screen
        /// black and then fades it in; an Avatar who is taken away in between would leave it black for good.
        /// </summary>
        static readonly string EndFade = string.Create(CultureInfo.InvariantCulture, $"{TeleportAt + 0.5:0.0} 5BEC10 ecx=0x13206D8\n");
        /// <summary>Added to the surface's height, so the feet do not start inside it.</summary>
        const int Above = 8;

        /// <summary>
        /// u9.exe makes the paths of its files in buffers of 80 bytes (0x5DFEC0) and crashes past them: what is left for the
        /// folder, as Linux writes it, beside Wine's "Z:", the \ behind it, the longest name (runtime\, 20 or so) and the end.
        /// </summary>
        const int LongestFolder = 80 - 2 - 1 - 23 - 1;

        public static string DefaultPlayRoot =>
            Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } c ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"), "U9Editor", "play");

        public static string LogIn(string folder) => Path.Combine(folder, LogName);

        /// <summary>The rebuilt program belonging to a loader: beside it, or where the port's build puts it (out/, the loader in out/bin/linux/).</summary>
        public static string RebuiltProgram(string loader)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(loader));
            return new[] { RebuiltName, ClangPatch.Name, OldRebuiltName }.SelectMany(n => new[] { Path.Combine(dir, n), Path.GetFullPath(Path.Combine(dir, "..", "..", n)) }).FirstOrDefault(File.Exists);
        }

        static bool IsPatch(string path)
        {
            var head = new byte[8];
            using var f = File.OpenRead(path);
            f.ReadAtLeast(head, head.Length, false);
            return ClangPatch.IsPatch(head);
        }

        static string RebuiltOf(PlayOptions o) => (string.IsNullOrEmpty(o.Loader) ? null : RebuiltProgram(o.Loader)) ?? (File.Exists(o.Rebuilt) ? Path.GetFullPath(o.Rebuilt) : null);

        /// <summary>
        /// Why a file cannot serve as the Linux port, or null. A start script that goes to a folder of its own plays the game
        /// there, whatever the editor prepared: another map, other files and the player's own saved games.
        /// </summary>
        public static string LoaderProblem(string path)
        {
            if (!File.Exists(path)) return $"{path} is not there.";
            var head = new byte[4];
            using (var f = File.OpenRead(path)) f.ReadAtLeast(head, 4, false);
            if (head.AsSpan().SequenceEqual("\u007FELF"u8)) return null;
            if (head[0] != '#' || head[1] != '!') return $"{path} is not a program for Linux.";
            return Regex.IsMatch(File.ReadAllText(path, Encoding.Latin1), @"(?m)^[^#\n]*(?<![\w./-])cd\s+[^\s;&|]")
                ? $"{path} is a script that goes to a game folder of its own and plays the game there, not what is open in the editor. The program itself is needed: u9linux." : null;
        }

        /// <summary>The u9linux that belongs to a start script: beside it, or where the port's build puts it.</summary>
        public static string LoaderNear(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            return new[] { "", "bin/linux", "out/bin/linux", "port/out/bin/linux" }.Select(d => Path.Combine(dir, d, "u9linux")).FirstOrDefault(f => File.Exists(f) && LoaderProblem(f) == null);
        }

        /// <summary>Why a folder cannot serve as the U9GL build, or null.</summary>
        public static string U9glProblem(string folder)
        {
            var missing = new[] { "dsound.dll", "u9log.dll", "u9gl.ini" }.Where(f => !File.Exists(Path.Combine(folder, f))).ToList();
            if (missing.Count > 0) return $"{folder} is not a U9GL build: it has no {string.Join(", no ", missing)}.";
            return Regex.IsMatch(File.ReadAllText(Path.Combine(folder, "u9gl.ini"), Encoding.Latin1), @"(?m)^start_at\s*=") ? null
                : "This U9GL build cannot start at a point: its u9gl.ini has no start_at.";
        }

        /// <summary>The folder the started program went to, when that is not the one prepared for it; else null.</summary>
        public static string PlaysElsewhere(int pid, string folder)
        {
            try
            {
                string there = new FileInfo($"/proc/{pid}/cwd").LinkTarget;
                string here = Directory.ResolveLinkTarget(folder, true)?.FullName ?? Path.GetFullPath(folder);
                return there == null || !Directory.Exists(there) || there == here || Path.GetFileName(there) == Path.GetFileName(here) && File.Exists(Path.Combine(there, Marker)) ? null : there;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Why this cannot be started, or null.</summary>
        public static string Problem(PlayOptions o)
        {
            if (!OperatingSystem.IsLinux()) return "Play from here works only on Linux so far.";
            if (o.With == PlayWith.Wine) return FindProgram(WineProgram) == null ? $"There is no {WineProgram}: install Wine, or name its program in U9_WINE." : null;
            if (o.With == PlayWith.U9gl)
            {
                if (string.IsNullOrEmpty(o.U9glFolder)) return "The U9GL build's folder is not set.";
                if (FindProgram(WineProgram) == null) return $"There is no {WineProgram}: install Wine, or name its program in U9_WINE.";
                return U9glProblem(o.U9glFolder);
            }
            if (string.IsNullOrEmpty(o.Loader)) return "The u9linux program is not set.";
            if (LoaderProblem(o.Loader) is string wrong) return wrong;
            if (o.With == PlayWith.LinuxPortRebuilt && RebuiltOf(o) == null) return $"There is no {RebuiltName} and no {ClangPatch.Name} beside {o.Loader} or in its build folder.";
            return null;
        }

        static string WineProgram => Environment.GetEnvironmentVariable("U9_WINE") is { Length: > 0 } w ? w : "wine";

        static string FindProgram(string name) => name.Contains('/') ? (File.Exists(name) ? name : null)
            : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

        /// <summary>Makes the folder for a run, a new one under <paramref name="playRoot"/>, and removes those of runs that have ended. Without a spot the game begins as any new game does.</summary>
        public static string Prepare(string gameRoot, string playRoot, PlaySpot? spot, PlayOptions o)
        {
            gameRoot = Path.GetFullPath(gameRoot);
            RemoveEnded(playRoot);
            // short names: the game keeps paths in small buffers
            string folder = Enumerable.Range(1, 1000).Select(n => Path.Combine(playRoot, $"play-{n}")).First(d => !Directory.Exists(d));
            if (o.With is PlayWith.U9gl or PlayWith.Wine && folder.Length > LongestFolder)
                throw new InvalidOperationException($"The path of the run's folder is too long for the game ({folder.Length} characters, {LongestFolder} at most): {folder}. Set XDG_CACHE_HOME to a shorter one.");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, Marker), Environment.ProcessId.ToString(CultureInfo.InvariantCulture));       // until the game has its own
            try
            {
                foreach (var e in Directory.EnumerateFileSystemEntries(gameRoot))
                {
                    string name = Path.GetFileName(e), to = Path.Combine(folder, name);
                    // with text mods the port saves in savegame_NAME: linked, the run would write over the player's games
                    if (name.StartsWith("savegame", StringComparison.OrdinalIgnoreCase)) continue;
                    switch (name.ToLowerInvariant())
                    {
                        case "u9gl": case "u9.exe": case "u9-mod.exe": case "options.ini": case "default.kmp": case RebuiltName:
                        case "dsound.dll" when o.With is PlayWith.U9gl or PlayWith.Wine:        // U9GL, when it is installed there
                        case Marker: case LogName: case CallsName: case "mods": case "fixes_log.txt":
                            break;
                        case "fixes.txt": case "custom.kmp":       // the port's menu in the game writes them
                            File.Copy(e, to);
                            break;
                        case "runtime":         // the game makes and removes files here
                            Directory.CreateDirectory(to);
                            foreach (var f in Directory.EnumerateFiles(e)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
                            break;
                        case "movies":          // without the logo and the opening movie a new game starts at once
                            Directory.CreateDirectory(to);
                            foreach (var f in Directory.EnumerateFiles(e))
                                if (Path.GetFileName(f).ToLowerInvariant() is not ("column.dat" or "intro.dat")) File.CreateSymbolicLink(Path.Combine(to, Path.GetFileName(f)), f);
                            break;
                        default:
                            if (Directory.Exists(e)) Directory.CreateSymbolicLink(to, e); else File.CreateSymbolicLink(to, e);
                            break;
                    }
                }
                Directory.CreateDirectory(Path.Combine(folder, "savegame"));
                var program = Program(gameRoot, out var original);
                File.WriteAllBytes(Path.Combine(folder, "u9.exe"), o.With == PlayWith.Wine && spot is { } at ? PlayStart.Add(program, at with { Z = at.Z + Above }, o.Invulnerable, o.Fly) : program);
                // the patch takes only an unchanged u9.exe, and the run's own may have changes in it
                if (o.With == PlayWith.LinuxPortRebuilt && RebuiltOf(o) is string patch && IsPatch(patch))
                    File.WriteAllBytes(Path.Combine(folder, RebuiltName), ClangPatch.Apply(original, File.ReadAllBytes(patch)));
                if (o.With is PlayWith.LinuxPort or PlayWith.LinuxPortRebuilt) WriteMods(folder, o, original, program);
                if (o.With == PlayWith.LinuxPortRebuilt && NewGameStart.In(original) is { } own) AddMap(gameRoot, folder, own.Map);
                WriteSettings(gameRoot, folder, o);
                if (o.With == PlayWith.U9gl) WriteU9gl(folder, spot, o);
                else if (o.With != PlayWith.Wine) File.WriteAllText(Path.Combine(folder, CallsName), spot is { } to ? Calls(to, o) : o.With == PlayWith.LinuxPortRebuilt && MovedStart(original, program) is { } start ? StartCalls(start) + ItemCalls(program) : o.With == PlayWith.LinuxPortRebuilt ? ItemCalls(program) : "");
            }
            catch { Directory.Delete(folder, true); throw; }
            return folder;
        }

        /// <summary>u9.exe as the game would run now: the mod manager's patched copy if there is one, and the editor's saved changes to its tables.</summary>
        static byte[] Program(string gameRoot, out byte[] original)
        {
            string exe = GamePaths.FindExe(gameRoot) ?? throw new FileNotFoundException($"{gameRoot} has no u9.exe.");
            original = File.ReadAllBytes(exe);
            var image = GamePaths.Find(gameRoot, GamePaths.ModdedExe) is string modded ? File.ReadAllBytes(modded) : (byte[])original.Clone();
            if (ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), original) is { } patches) ExePatches.Apply(image, patches);
            return image;
        }

        /// <summary>
        /// The text mods, in a mods/ of the run's own (the loader writes its log there): links to the mods, a copy of
        /// load.txt, and for the rebuilt program the changes to u9.exe's tables, which it would not have otherwise.
        /// </summary>
        static void WriteMods(string folder, PlayOptions o, byte[] original, byte[] program)
        {
            string mods = Path.Combine(folder, "mods");
            var combat = o.With == PlayWith.LinuxPortRebuilt && original.Length == program.Length && CombatTablesFit(original) ? TextMod.CombatFiles(original, program) : null;
            if (o.Mods == null && !(combat?.Count > 0)) return;
            Directory.CreateDirectory(mods);
            string load = null;
            if (o.Mods != null)
            {
                foreach (var d in Directory.EnumerateDirectories(Path.GetFullPath(o.Mods)))
                    if (!Path.GetFileName(d).Equals("extracted", StringComparison.OrdinalIgnoreCase)) Directory.CreateSymbolicLink(Path.Combine(mods, Path.GetFileName(d)), d);
                if (File.Exists(Path.Combine(o.Mods, "load.txt"))) load = File.ReadAllText(Path.Combine(o.Mods, "load.txt"));
            }
            if (combat?.Count > 0)
            {
                string tables = Path.Combine(mods, CombatMod, "tables");
                Directory.CreateDirectory(tables);
                foreach (var (name, content) in combat) File.WriteAllText(Path.Combine(tables, name), content);
                if (load != null) load = load.TrimEnd() + $"\n{CombatMod}\n";
            }
            if (load != null) File.WriteAllText(Path.Combine(mods, "load.txt"), load);
        }

        /// <summary>
        /// The rebuilt program always begins on the map the game itself begins on, before the loader sends the Avatar elsewhere,
        /// and ends without a word when that map is not there. The example adventure has only its own maps, so its run borrows
        /// this one from the game the example was made from.
        /// </summary>
        static void AddMap(string gameRoot, string folder, int map)
        {
            var missing = new[] { $"static/terrain.{map}", $"static/fixed.{map}", $"runtime/nonfixed.{map}" }.Where(f => GamePaths.Find(gameRoot, f) == null).ToList();
            if (missing.Count == 0) return;
            string source = SampleGame.SourceOf(gameRoot);
            var found = missing.Select(f => source == null ? null : GamePaths.Find(source, f)).ToList();
            if (found.Contains(null))
                throw new InvalidOperationException($"The rebuilt program always begins on map {map}, and this game folder does not have it ({string.Join(", ", missing)})." +
                    (source == null ? "" : $" It is not in {source} either, the game this example was made from.") + " Choose Play > In the Linux port instead.");
            string shared = Directory.EnumerateDirectories(folder).First(d => Path.GetFileName(d).Equals("static", StringComparison.OrdinalIgnoreCase));
            if (new DirectoryInfo(shared).LinkTarget is string to)      // a folder of links instead of one link, so nothing is added to the game's own
            {
                Directory.Delete(shared);
                Directory.CreateDirectory(shared);
                foreach (var f in Directory.EnumerateFiles(to)) File.CreateSymbolicLink(Path.Combine(shared, Path.GetFileName(f)), f);
            }
            string runtime = Directory.EnumerateDirectories(folder).First(d => Path.GetFileName(d).Equals("runtime", StringComparison.OrdinalIgnoreCase));
            foreach (var (name, from) in missing.Zip(found))
                if (name.StartsWith("static", StringComparison.Ordinal)) File.CreateSymbolicLink(Path.Combine(shared, Path.GetFileName(name)), from);
                else File.Copy(from, Path.Combine(runtime, Path.GetFileName(name)));
        }

        static bool CombatTablesFit(byte[] exe) => U9.Formats.Combat.CombatTables.Check(exe) == null;

        /// <summary>What the loader said about the text mods of a run ("2 mods, no problems", or the first problem); null when it said nothing (yet).</summary>
        public static string ModReport(string folder)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(folder, "mods", "log.txt")).Where(l => l.Trim().Length > 0).ToList();
                if (lines.Count == 0) return null;
                if (lines.Count == 1 && lines[0].EndsWith("no problems", StringComparison.Ordinal)) return lines[0];
                return $"{lines.Count} problem{(lines.Count == 1 ? "" : "s")} in the text mods, first: {lines[0]}";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        static void WriteSettings(string gameRoot, string folder, PlayOptions o)
        {
            if (GamePaths.Find(gameRoot, "Options.ini") is string ini)
            {
                string text = File.ReadAllText(ini, Encoding.Latin1);
                if (o.With == PlayWith.U9gl)
                {
                    text = Regex.Replace(text, @"(?m)^Game Rasterizer=[^\r\n]*", "Game Rasterizer=3");
                    text = Regex.Replace(text, @"(?m)^GameScreenDepth=[^\r\n]*", "GameScreenDepth=16");
                }
                if (o.With == PlayWith.Wine)        // the size of Wine's desktop, so nothing of the picture is outside it
                {
                    text = Regex.Replace(text, @"(?m)^GameScreenWidth=[^\r\n]*", "GameScreenWidth=1280");
                    text = Regex.Replace(text, @"(?m)^GameScreenHeight=[^\r\n]*", "GameScreenHeight=960");
                }
                File.WriteAllText(Path.Combine(folder, Path.GetFileName(ini)), text, Encoding.Latin1);
            }
            if (GamePaths.Find(gameRoot, "Default.kmp") is string kmp)
                File.WriteAllText(Path.Combine(folder, Path.GetFileName(kmp)), WithCheatKeys(File.ReadAllText(kmp, Encoding.Latin1)), Encoding.Latin1);
        }

        /// <summary>The keys a test run adds to the key map: the game's own cheat commands.</summary>
        public const string CheatKeysHelp = "Ctrl+H passes an hour, Ctrl+Y switches flying";

        public static string WithCheatKeys(string kmp)
        {
            var section = Regex.Match(kmp, @"\[CHEAT COMMANDS\][^\r\n]*\r?\n");
            if (!section.Success) return kmp;
            var add = new StringBuilder();
            foreach (var (key, command) in new[] { ("ctrl+h", "pass_one_hour"), ("ctrl+y", "toggle_avatar_fly") })
                if (!Regex.IsMatch(kmp, $@"(?mi)^\s*({Regex.Escape(key)}\s*=|[^;\r\n]*=\s*{command}\b)")) add.Append($"{key} = {command}\r\n");
            return kmp.Insert(section.Index + section.Length, add.ToString());
        }

        /// <summary>
        /// The loader's script (its U9_TEST): seconds, a function of the game, its arguments. World 4DF250 gives a map by its
        /// number, 49ED20 sends the Avatar there, 49B7C0 and 49B7F0 are the cheats toggle_avatar_invulnerable and toggle_avatar_fly.
        /// </summary>
        public static string Calls(PlaySpot s, PlayOptions o)
        {
            var c = new StringBuilder();
            c.Append(CultureInfo.InvariantCulture, $"{TeleportAt} 4DF250 ecx={s.Map}\n");
            c.Append(CultureInfo.InvariantCulture, $"{TeleportAt} 49ED20 ecx=*850228 $ 0 0 ({s.X}.0,{s.Y}.0,{s.Z + Above}.0) ({s.Turn.W:0.0####},0.0,0.0,{s.Turn.Z:0.0####}) 0\n");
            c.Append(EndFade);
            if (o.Invulnerable) c.Append(CultureInfo.InvariantCulture, $"{TeleportAt + 2} 49B7C0 0 0 0 0 0 0x20 0 0\n");
            if (o.Fly) c.Append(CultureInfo.InvariantCulture, $"{TeleportAt + 2} 49B7F0 0 0 0 0 0 0x20 0 0\n");
            return c.ToString();
        }

        static StartPlace? MovedStart(byte[] original, byte[] program) =>
            NewGameStart.In(original) is { } own && NewGameStart.In(program) is { } start && start != own ? start : null;

        /// <summary>
        /// The rebuilt program always begins in its own place, so the loader sends the Avatar to the start that is set. Then
        /// the clock (0x42F020): the opening puts it to 6:20 within its first second.
        /// </summary>
        public static string StartCalls(StartPlace s) => string.Create(CultureInfo.InvariantCulture,
            $"{TeleportAt} 4DF250 ecx={s.Map}\n{TeleportAt} 49ED20 ecx=*850228 $ 0 0 ({s.X:0.0##},{s.Y:0.0##},{s.Z + Above:0.0##}) (1.0,0.0,0.0,0.0) 0\n{EndFade}{TeleportAt + 0.6:0.0} 42F020 ecx=&{CreatureFights.WorldClock}+A8 0x10000700 {s.Minute * 9000} 0\n");

        /// <summary>The rebuilt program does not run the patch that gives the Avatar things (<see cref="NewGameItems"/>), so the loader does.</summary>
        static string ItemCalls(byte[] program) => string.Concat((NewGameItems.In(program) ?? new List<StartItem>()).Select(i =>
            string.Create(CultureInfo.InvariantCulture, $"{TeleportAt + 1} 4F37C0 ecx=*98F31C {i.Type}\n") +
            (i.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{TeleportAt + 1} poke 10000710 $\n{TeleportAt + 1} 4BF0D0 ecx=*10000710 17 {i.Count}\n"))));

        /// <summary>What tools/game_test.py sets too: U9GL's own window and renderer under Wine, then the start.</summary>
        static void WriteU9gl(string folder, PlaySpot? spot, PlayOptions o)
        {
            string dir = Path.Combine(folder, "u9gl"), from = o.U9glFolder;
            Directory.CreateDirectory(dir);
            foreach (var f in new[] { "u9log.dll", "dsound.dll" }) File.Copy(Path.Combine(from, f), Path.Combine(dir, f));
            File.Copy(Path.Combine(from, "dsound.dll"), Path.Combine(folder, "dsound.dll"));
            File.Copy(Path.Combine(from, "u9gl.ini"), Path.Combine(dir, "u9gl.defaults.ini"));
            File.WriteAllText(Path.Combine(dir, "u9gl.ini"), File.ReadAllText(Path.Combine(from, "u9gl.ini"), Encoding.Latin1) + string.Create(CultureInfo.InvariantCulture, $"""

                # ---- set by the U9 Editor ----
                rasterizer5 = 1
                own_renderer_life = 1
                glide_present = 0
                gl_detach = 1
                loader = 1
                loader_dll = u9log.dll
                depth_mode = 2
                gl_window_w = 1280
                gl_window_h = 960
                gl_window_x = 0
                gl_window_y = 0
                gl_background_play = 1
                start_at = {(spot is { } s ? $"{s.Map},{s.X},{s.Y},{s.Z + Above}" : "")}
                start_fly = {(o.Fly ? 1 : 0)}
                start_god = {(o.Invulnerable ? 1 : 0)}

                """), Encoding.Latin1);
        }

        /// <summary>How the game is started in a prepared folder; its messages go to play.log there.</summary>
        public static ProcessStartInfo StartInfo(string folder, PlayOptions o)
        {
            var command = o.With switch
            {
                PlayWith.U9gl or PlayWith.Wine => new[] { WineProgram, "explorer", "/desktop=u9play,1280x960", Path.Combine(folder, "u9.exe") },
                PlayWith.LinuxPortRebuilt => new[] { Path.GetFullPath(o.Loader), IsPatch(RebuiltOf(o)) ? RebuiltName : RebuiltOf(o) },
                _ => new[] { Path.GetFullPath(o.Loader), "u9.exe" },
            };
            // through sh, so the messages go straight into the file, also after the editor is closed
            var info = new ProcessStartInfo("/bin/sh") { WorkingDirectory = folder, UseShellExecute = false };
            foreach (var a in new[] { "-c", $"echo $$ > {Marker}; exec \"$@\" > {LogName} 2>&1", "sh" }.Concat(command)) info.ArgumentList.Add(a);
            if (o.With is PlayWith.U9gl or PlayWith.Wine)
            {
                info.Environment["WINEPREFIX"] = o.WinePrefix;
                info.Environment["WINEDLLOVERRIDES"] = o.With == PlayWith.U9gl ? "dsound=n,b;ddraw=n,b" : "ddraw=n,b";
                info.Environment.TryAdd("WINEDEBUG", "-all");
            }
            else
            {
                info.Environment["U9_TEST"] = Path.Combine(folder, CallsName);
                info.Environment["U9_WINDOW"] = "1";
            }
            return info;
        }

        /// <summary>The line of the log that says why the game stopped; null when nothing does.</summary>
        public static string Complaint(string folder)
        {
            try
            {
                var lines = File.ReadLines(LogIn(folder)).Where(l => l.Trim().Length > 0).ToList();
                return lines.FirstOrDefault(l => l.StartsWith("u9linux: ", StringComparison.Ordinal)) ?? lines.LastOrDefault(l => !l.StartsWith("test: ", StringComparison.Ordinal));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Deletes the folders of runs whose game has ended (only folders this class made; what their links lead to stays).</summary>
        public static void RemoveEnded(string playRoot)
        {
            if (!Directory.Exists(playRoot)) return;
            foreach (var d in Directory.EnumerateDirectories(playRoot, "play-*").ToList())
            {
                string marker = Path.Combine(d, Marker);
                try
                {
                    if (!File.Exists(marker)) continue;
                    if (int.TryParse(File.ReadAllText(marker).Trim(), out int pid) && Directory.Exists($"/proc/{pid}")) continue;
                    Directory.Delete(d, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // left for the next time
            }
        }
    }
}
