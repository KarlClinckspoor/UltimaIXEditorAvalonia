using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// The conversations as text files for the Linux port. The originals are taken out of the player's own game by the port's program
    /// u9mods, into the editor's cache; changed ones are files of a text mod, mods/&lt;mod&gt;/dialogue/*.txt.
    /// </summary>
    public sealed class ConversationFiles
    {
        const string NamesFile = "names.txt";
        /// <summary>The folder of the original conversations.</summary>
        public string Originals { get; }
        /// <summary>The folder with one folder for each text mod.</summary>
        public string ModsFolder { get; }

        public ConversationFiles(string originals, string modsFolder) { Originals = originals; ModsFolder = modsFolder; }

        public sealed record Entry(string Name, string Original, string Changed)
        {
            /// <summary>The number of the character it is about, -1 for none.</summary>
            public int Person { get; init; } = -1;
        }

        // ---- the originals

        /// <summary>u9mods beside the port's loader, or in the game folder; null when there is none.</summary>
        public static string Tool(string loader, string gameRoot) => new[] { loader != null ? Path.GetDirectoryName(Path.GetFullPath(loader)) : null, gameRoot }
            .Where(d => d != null).SelectMany(d => new[] { "u9mods", "u9mods.exe" }.Select(n => Path.Combine(d, n))).FirstOrDefault(File.Exists);

        public static string DefaultCache => Path.Combine(Path.GetDirectoryName(PlayTest.DefaultPlayRoot), "conversations");

        /// <summary>
        /// The original conversations of a game folder: from the cache, else taken out by the tool, else those the user took out into
        /// mods/extracted; null when there are none and no tool.
        /// </summary>
        public static string FindOriginals(string gameRoot, string tool, string cache)
        {
            string own = GamePaths.Find(gameRoot, "mods/extracted/dialogue/" + NamesFile) is string f ? Path.GetDirectoryName(f) : null;
            if (tool == null) return own;
            string exe = GamePaths.FindExe(gameRoot) ?? throw new FileNotFoundException($"{gameRoot} has no u9.exe.");
            // another game or another version of the tool: another folder
            var t = new FileInfo(tool);
            string key = FileId.Of(Encoding.UTF8.GetBytes(FileId.Of(File.ReadAllBytes(exe)) + $"|{t.Length}|{t.LastWriteTimeUtc.Ticks}")).Sha256[..16].ToLowerInvariant();
            string folder = Path.Combine(cache, key);
            if (File.Exists(Path.Combine(folder, NamesFile))) return folder;
            string work = NewWork(cache);
            try
            {
                CopyGame(gameRoot, exe, work);
                string said = Run(tool, "extract", work);
                string made = Path.Combine(work, "mods", "extracted", "dialogue");
                if (!File.Exists(Path.Combine(made, NamesFile))) throw new IOException("u9mods made no conversations" + (said.Trim().Length > 0 ? ": " + said.Trim() : ".") );
                if (Directory.Exists(folder)) Directory.Delete(folder, true);      // half made by a run that was cut off
                Directory.Move(made, folder);
            }
            finally { Directory.Delete(work, true); }
            return folder;
        }

        static string NewWork(string cache)
        {
            string work = Path.Combine(cache, "work-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(work);
            return work;
        }

        /// <summary>What u9mods reads of a game: copies, so it writes nothing into the game folder.</summary>
        static void CopyGame(string gameRoot, string exe, string work)
        {
            File.Copy(exe, Path.Combine(work, "u9.exe"));
            Directory.CreateDirectory(Path.Combine(work, "static"));
            foreach (var (from, to) in new[] { ("typename.flx", "TYPENAME.FLX"), ("text.dat", "text.dat"), ("text.flx", "text.flx"), ("misctext.flx", "misctext.flx") })
                if (GamePaths.Find(gameRoot, "static/" + from) is string f) File.Copy(f, Path.Combine(work, "static", to));
        }

        static string Run(string tool, string command, string folder)
        {
            var info = new ProcessStartInfo(Path.GetFullPath(tool)) { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            info.ArgumentList.Add(command);
            using var p = Process.Start(info);
            var err = p.StandardError.ReadToEndAsync();
            var outs = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(30_000)) { p.Kill(true); throw new IOException("u9mods did not finish."); }
            p.WaitForExit();
            return err.Result + outs.Result;
        }

        /// <summary>What the port itself says about a conversation; empty: nothing wrong. Only the names of the other files are given to it.</summary>
        public static List<string> PortCheck(string gameRoot, string tool, string cache, string text, IEnumerable<string> namesFrom)
        {
            string work = NewWork(cache);
            try
            {
                CopyGame(gameRoot, GamePaths.FindExe(gameRoot) ?? throw new FileNotFoundException($"{gameRoot} has no u9.exe."), work);
                string d = Path.Combine(work, "mods", "mod", "dialogue");
                Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "it.txt"), text);
                File.WriteAllLines(Path.Combine(d, "names.txt"), namesFrom.SelectMany(File.ReadLines).Where(l => l.StartsWith("name ", StringComparison.Ordinal)));
                return Run(tool, "check", work).Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("mods/mod/", StringComparison.Ordinal))
                    .Select(l => l["mods/mod/dialogue/".Length..]).ToList();
            }
            finally { Directory.Delete(work, true); }
        }

        // ---- mods

        /// <summary>The mods there are, by the names of their folders.</summary>
        public List<string> Mods() => !Directory.Exists(ModsFolder) ? new() : Directory.EnumerateDirectories(ModsFolder).Select(Path.GetFileName)
            .Where(n => !n.Equals("extracted", StringComparison.OrdinalIgnoreCase) && !n.StartsWith('.')).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Why a mod cannot have this name, or null.</summary>
        public string NameProblem(string mod) =>
            string.IsNullOrWhiteSpace(mod) || mod.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')) ? "Use letters, digits, _ and - for the name."
            : mod.Equals("extracted", StringComparison.OrdinalIgnoreCase) ? "The port keeps the folder \"extracted\" for the originals."
            : mod.Length > 40 ? "The name is too long." : null;

        public string DialogueFolder(string mod) => Path.Combine(ModsFolder, mod, "dialogue");
        /// <summary>The file there is, whatever its case (the mod manager writes lower case), else the one to make.</summary>
        public string PathOf(string mod, string name) =>
            (Directory.Exists(DialogueFolder(mod)) ? Directory.EnumerateFiles(DialogueFolder(mod)).FirstOrDefault(f => Path.GetFileName(f).Equals(name + ".txt", StringComparison.OrdinalIgnoreCase)) : null)
            ?? Path.Combine(DialogueFolder(mod), name + ".txt");

        /// <summary>Does mods/load.txt keep the port from loading this mod?</summary>
        public bool LeftOut(string mod)
        {
            string load = Path.Combine(ModsFolder, "load.txt");
            return File.Exists(load) && !File.ReadLines(load).Any(l => l.Trim().Equals(mod, StringComparison.Ordinal));
        }

        /// <summary>The originals, and the files of the mod (null: no mod).</summary>
        public List<Entry> List(string mod)
        {
            static IEnumerable<string> Texts(string d) => Directory.Exists(d) ? Directory.EnumerateFiles(d, "*.txt") : Array.Empty<string>();
            var own = mod == null ? new() : Texts(DialogueFolder(mod)).ToDictionary(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase);
            var list = new List<Entry>();
            foreach (var f in Texts(Originals).Where(f => Path.GetFileName(f) != NamesFile))
            {
                string name = Path.GetFileNameWithoutExtension(f);
                own.Remove(name, out string changed);
                list.Add(new Entry(name, f, changed) { Person = PersonIn(f) });
            }
            foreach (var (name, f) in own) if (!TalkFile.Read(File.ReadAllText(f)).NamesOnly) list.Add(new Entry(name, null, f) { Person = PersonIn(f) });
            return list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        HashSet<uint> programs;
        /// <summary>Is this the address of a conversation of the program? True when that cannot be told.</summary>
        public bool IsConversation(uint program)
        {
            programs ??= !Directory.Exists(Originals) ? new() : Directory.EnumerateFiles(Originals, "*.txt")
                .Select(f => File.ReadLines(f).FirstOrDefault(l => l.StartsWith("program ", StringComparison.Ordinal))).Where(l => l != null)
                .Select(l => uint.TryParse(l[8..].Split('#')[0].Trim(), System.Globalization.NumberStyles.HexNumber, null, out uint a) ? a : 0).ToHashSet();
            return programs.Count == 0 || programs.Contains(program);
        }

        static int PersonIn(string file)
        {
            foreach (var l in File.ReadLines(file))
            {
                if (l.StartsWith("step", StringComparison.Ordinal)) break;
                if (l.StartsWith("person ", StringComparison.Ordinal) && l.IndexOf('=') is > 0 and var at && TalkReader.Number(l[(at + 1)..].Split('#')[0].Trim(), out int n)) return n;
            }
            return -1;
        }

        /// <summary>The files that may give names: every mod's dialogue folder.</summary>
        public List<string> NameFiles() => Mods().Select(DialogueFolder).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.txt")).ToList();

        public TalkNames Names()
        {
            var names = new TalkNames();
            foreach (var f in NameFiles()) names.AddFrom(File.ReadAllText(f));
            return names;
        }

        /// <summary>The names the program has for its flags, for showing.</summary>
        public TalkNames ShownNames()
        {
            var names = Names();
            if (File.Exists(Path.Combine(Originals, NamesFile))) names.AddFrom(File.ReadAllText(Path.Combine(Originals, NamesFile)));
            return names;
        }

        /// <summary>Writes a changed conversation into the mod. was: its text when it was opened, null for none; another text on disk is not overwritten.</summary>
        public string Save(string mod, string name, string text, string was)
        {
            string path = PathOf(mod, name);
            string there = File.Exists(path) ? File.ReadAllText(path) : null;
            if (there != was && there != text) throw new IOException($"{path} was changed by another program since it was opened. Nothing was written.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            SafeFiles.Write(path, new UTF8Encoding(false).GetBytes(text));
            return path;
        }
    }
}
