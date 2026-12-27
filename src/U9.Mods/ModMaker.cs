using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9.Mods
{
    /// <summary>
    /// Makes a mod from a changed game folder: each changed file against its original, which is the editor's
    /// "name.orig" copy beside it (the first version it overwrote) or a file in a folder of originals.
    /// </summary>
    public static class ModMaker
    {
        /// <summary>
        /// The changed files of a folder the editor saved into: (mod path, original, edited) for every file with a .orig copy.
        /// Where the mod manager has applied mods, a .orig may be a modded file; the original is then the manager's copy,
        /// as a mod made against anything else applies nowhere. Files that are just as a mod left them are not listed.
        /// </summary>
        public static List<(string Path, string Original, string Edited)> ChangedByEditor(string gameRoot, string home = null)
        {
            var list = new List<(string, string, string)>();
            var install = File.Exists(Path.Combine(gameRoot, GameInstall.MarkerName)) ? new GameInstall(gameRoot, home) : null;
            var state = install?.Read();
            foreach (var folder in new[] { "static", "runtime" })
            {
                var dir = Directory.EnumerateDirectories(gameRoot).FirstOrDefault(d => string.Equals(Path.GetFileName(d), folder, StringComparison.OrdinalIgnoreCase));
                if (dir == null) continue;
                foreach (var orig in Directory.EnumerateFiles(dir, "*.orig", SearchOption.AllDirectories))
                {
                    string edited = orig[..^5];
                    string rel = GamePaths.Relative(gameRoot, edited);
                    if (rel == null || !File.Exists(edited) || GamePaths.IsNewMapFile(rel)) continue;
                    if (state != null && state.Written.TryGetValue(rel, out var written))
                    {
                        if (FileId.Hash(File.ReadAllBytes(edited)) == written) continue;
                        string kept = install.KeptOriginal(rel) ?? throw new InvalidOperationException($"The original of {rel} is missing from the mod manager's folder, so no mod can be made from it.");
                        list.Add((rel, kept, edited));
                    }
                    else list.Add((rel, orig, edited));
                }
            }
            return list.OrderBy(t => t.Item1, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// The files of new maps in a game folder (mod path, file), which a mod made from it adds. Those just as an applied
        /// mod left them are not listed.
        /// </summary>
        public static List<(string Path, string File)> NewMapFiles(string gameRoot, string home = null)
        {
            var state = File.Exists(Path.Combine(gameRoot, GameInstall.MarkerName)) ? new GameInstall(gameRoot, home).Read() : null;
            return Directory.EnumerateDirectories(gameRoot).Where(d => Path.GetFileName(d).ToLowerInvariant() is "static" or "runtime").SelectMany(d => Directory.EnumerateFiles(d))
                .Select(f => (Path: GamePaths.Relative(gameRoot, f), File: f)).Where(f => GamePaths.IsNewMapFile(f.Path))
                .Where(f => state == null || !state.Written.TryGetValue(f.Path, out var written) || FileId.Hash(File.ReadAllBytes(f.File)) != written)
                .OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// The mods applied to a folder whose changes a mod made from it would carry too, because they are in files edited
        /// since (names; empty for none).
        /// </summary>
        public static List<string> CarriedMods(string gameRoot, string home = null)
        {
            if (!File.Exists(Path.Combine(gameRoot, GameInstall.MarkerName))) return new List<string>();
            var state = new GameInstall(gameRoot, home).Read();
            return ChangedByEditor(gameRoot, home).Select(c => c.Path).Concat(NewMapFiles(gameRoot, home).Select(f => f.Path)).Any(state.Written.ContainsKey) ? state.Active.Select(a => a.Name).ToList() : new List<string>();
        }

        /// <summary>
        /// A mod from the folder's changes against its .orig copies (and u9.exe's patches: the editor's u9.exe.patches.json, or u9.exe against u9.exe.orig). Files
        /// that came back to their original are left out. Every delta is checked to rebuild its file exactly.
        /// </summary>
        public static ModPackage FromEditorCopies(string gameRoot, ModPackage meta, string home = null)
        {
            var files = ChangedByEditor(gameRoot, home).Select(t => (t.Path, (Func<byte[]>)(() => File.ReadAllBytes(t.Original)), (Func<byte[]>)(() => File.ReadAllBytes(t.Edited))));
            string exe = GamePaths.FindExe(gameRoot);
            (byte[], byte[])? exePair = exe != null && File.Exists(exe + ".orig") ? (File.ReadAllBytes(exe + ".orig"), File.ReadAllBytes(exe)) : null;
            List<ExePatch> pending = null;
            if (exe != null && File.Exists(ExePatchFile.PathIn(gameRoot)))
            {
                var original = exePair?.Item1 ?? File.ReadAllBytes(exe);
                pending = ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), original);
                if (exePair == null) exePair = (original, original);
            }
            return Make(meta, files, exePair, pending, NewMapFiles(gameRoot, home).Select(f => (f.Path, (Func<byte[]>)(() => File.ReadAllBytes(f.File)))));
        }

        /// <summary>A mod from (path, original, edited) triples and an optional (original, edited) executable.</summary>
        public static ModPackage Make(ModPackage meta, IEnumerable<(string Path, Func<byte[]> Original, Func<byte[]> Edited)> files, (byte[] Original, byte[] Edited)? exe,
            IReadOnlyList<ExePatch> exePatches = null, IEnumerable<(string Path, Func<byte[]> Content)> added = null)
        {
            var m = new ModPackage
            {
                Id = meta.Id, Name = meta.Name, Version = meta.Version, Description = meta.Description,
                Authors = meta.Authors.ToList(), MadeWith = meta.MadeWith,
            };
            foreach (var (path, readOriginal, readEdited) in files)
            {
                string rel = GamePaths.Normalise(path) ?? throw new InvalidOperationException($"A mod may not change {path}.");
                var original = readOriginal();
                var edited = readEdited();
                if (original.AsSpan().SequenceEqual(edited)) continue;
                m.Files.Add(new ModFile
                {
                    Path = rel, Base = FileId.Of(original), Target = FileId.Of(edited),
                    DeltaPath = "deltas/" + rel + ".u9d", Delta = Delta.Make(original, edited),
                });
            }
            foreach (var (path, read) in added ?? Array.Empty<(string, Func<byte[]>)>())
            {
                var content = read();
                m.Files.Add(new ModFile
                {
                    Path = path, Added = true, Base = FileId.Of(Array.Empty<byte>()), Target = FileId.Of(content),
                    DeltaPath = "deltas/" + path + ".u9d", Delta = Delta.Make(Array.Empty<byte>(), content),
                });
            }
            if (exe is { } e && (!e.Original.AsSpan().SequenceEqual(e.Edited) || exePatches?.Count > 0))
            {
                m.ExeBase = FileId.Of(e.Original);
                if (exePatches?.Count > 0)
                {
                    // The editor's notes are kept; an edited u9.exe as well is folded in first.
                    var diff = ExePatches.Diff(e.Original, e.Edited);
                    foreach (var p in exePatches)
                    {
                        if (diff.Any(d => d.Offset < p.End && p.Offset < d.End)) throw new InvalidOperationException($"u9.exe and {ExePatchFile.Name} both change 0x{p.Offset:X}.");
                    }
                    m.ExePatches = diff.Concat(exePatches.Select(p => new ExePatch { Offset = p.Offset, Old = p.Old, New = p.New, Note = p.Note })).OrderBy(p => p.Offset).ToList();
                }
                else m.ExePatches = ExePatches.Diff(e.Original, e.Edited);
                var clashes = ExePatches.U9glClashes(e.Original, m.ExePatches);
                if (clashes.Count > 0) throw new InvalidOperationException("The executable changes touch the code U9GL checks: " + string.Join("; ", clashes) + ".");
            }
            m.Validate();
            return m;
        }
    }
}
