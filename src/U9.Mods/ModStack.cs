using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;
using U9.Formats.Flx;

namespace U9.Mods
{
    /// <summary>What a set of mods gives: each changed file's new content, the executable patches, and any clashes.</summary>
    public sealed class StackResult
    {
        public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        /// <summary>Those of the files that the game does not have.</summary>
        public HashSet<string> Added = new HashSet<string>(StringComparer.Ordinal);
        public List<ExePatch> ExePatches = new List<ExePatch>();
        /// <summary>Why the set cannot be applied (empty when it can).</summary>
        public List<string> Clashes = new List<string>();
        /// <summary>Files holding changes that are not the manager's, which applying would overwrite (the last clash says so).</summary>
        public List<string> Drifted = new List<string>();
        /// <summary>What the user should know that does not stop the set.</summary>
        public List<string> Notes = new List<string>();
        /// <summary>How each file came about, for showing: "mod", "merged changes", "merged records".</summary>
        public Dictionary<string, string> How = new Dictionary<string, string>(StringComparer.Ordinal);
        public bool Ok => Clashes.Count == 0;
    }

    /// <summary>
    /// Several mods over one game (docs/mod-format.md, rule 6): each mod's delta is applied to the original, and where two
    /// change the same file their results are merged record by record (FLX archives) or, when its length stays, by the
    /// parts that mean something on their own (<see cref="MergeUnits"/>).
    /// A clash anywhere fails the whole set.
    /// </summary>
    public static class ModStack
    {
        /// <param name="readOriginal">The original of a mod path (null when the game has no such file).</param>
        /// <param name="originalExe">The original u9.exe (null when the game has none).</param>
        public static StackResult Compose(IReadOnlyList<ModPackage> mods, Func<string, byte[]> readOriginal, byte[] originalExe)
        {
            var r = new StackResult();
            var ids = mods.GroupBy(m => m.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            foreach (var id in ids) r.Clashes.Add($"{id} is in the list twice.");
            foreach (var path in mods.SelectMany(m => m.Files).Select(f => f.Path).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal))
            {
                var original = readOriginal(path);
                var adding = mods.Where(m => m.Files.Any(f => f.Path == path && f.Added)).ToList();
                if (adding.Count > 0)
                {
                    if (original != null) { r.Clashes.Add($"{string.Join(" and ", adding.Select(m => m.Name))} would add {path}, but the game folder already has a file of that name that no mod put there. Move it away first."); continue; }
                    if (mods.Any(m => m.Files.Any(f => f.Path == path && !f.Added))) { r.Clashes.Add($"The mods do not agree whether the game has {path}."); continue; }
                    var given = new List<byte[]>();
                    foreach (var m in adding)
                        try
                        {
                            var f = m.Files.First(x => x.Path == path);
                            given.Add(f.ApplyTo(f.FromExe ? originalExe : null));
                        }
                        catch (InvalidDataException ex) { r.Clashes.Add($"{m.Name}: {ex.Message}"); }
                    if (given.Count < adding.Count) continue;
                    if (given.Any(b => !b.AsSpan().SequenceEqual(given[0]))) { r.Clashes.Add($"{string.Join(" and ", adding.Select(m => m.Name))} each add their own {path}. One of them needs {(GamePaths.IsConversation(path) ? "another name for its text mod" : "another map number")}."); continue; }
                    r.Files[path] = given[0];
                    r.Added.Add(path);
                    r.How[path] = "added by " + string.Join(", ", adding.Select(m => m.Name));
                    continue;
                }
                if (original == null) { r.Clashes.Add($"The game has no {path}, which these mods change: {string.Join(", ", mods.Where(m => m.Files.Any(f => f.Path == path)).Select(m => m.Name))}."); continue; }
                var results = new List<(ModPackage Mod, byte[] Bytes)>();
                foreach (var m in mods)
                {
                    var f = m.Files.FirstOrDefault(x => x.Path == path);
                    if (f == null) continue;
                    try { results.Add((m, f.ApplyTo(original))); }
                    catch (InvalidDataException ex) { r.Clashes.Add($"{m.Name}: {ex.Message}"); }
                }
                if (results.Count == 0) continue;
                if (results.Count == 1) { r.Files[path] = results[0].Bytes; r.How[path] = results[0].Mod.Name; continue; }
                var merged = path.EndsWith(".flx", StringComparison.Ordinal) ? MergeRecords(path, original, results, r)
                           : results.All(x => x.Bytes.Length == original.Length) ? MergeUnitsOf(path, original, results, r)
                           : Clash(path, results, r);
                if (merged != null) r.Files[path] = merged;
            }
            SameConversations(mods, r);
            ComposeExe(mods, originalExe, r);
            return r;
        }

        /// <summary>
        /// The port replaces a conversation whole, and of two files for one the last by name wins without a word: that is a clash.
        /// </summary>
        static void SameConversations(IReadOnlyList<ModPackage> mods, StackResult r)
        {
            var seen = new Dictionary<uint, string>();
            foreach (var path in r.Files.Keys.Where(GamePaths.IsConversation).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (ProgramOf(r.Files[path]) is not uint program) continue;
                if (seen.TryAdd(program, path)) continue;
                string Who(string p) => string.Join(", ", mods.Where(m => m.Files.Any(f => f.Path == p)).Select(m => m.Name));
                r.Clashes.Add($"{seen[program]} ({Who(seen[program])}) and {path} ({Who(path)}) replace the same conversation. Only one can be used.");
            }
        }

        /// <summary>The conversation of the game a file replaces: the address in its "program" line. Null for a file of names only.</summary>
        static uint? ProgramOf(byte[] text)
        {
            foreach (var l in System.Text.Encoding.UTF8.GetString(text).Split('\n'))
                if (l.StartsWith("program ", StringComparison.Ordinal) && uint.TryParse(l[8..].Split('#')[0].Trim(), System.Globalization.NumberStyles.HexNumber, null, out uint a)) return a;
            return null;
        }

        static byte[] Clash(string path, List<(ModPackage Mod, byte[] Bytes)> results, StackResult r)
        {
            r.Clashes.Add($"{string.Join(" and ", results.Select(x => x.Mod.Name))} change {path} in ways that cannot be combined (its length changes).");
            return null;
        }

        static byte[] MergeUnitsOf(string path, byte[] original, List<(ModPackage Mod, byte[] Bytes)> results, StackResult r)
        {
            MergeUnits units;
            try { units = MergeUnits.For(path, original); }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException)
            {
                r.Clashes.Add($"{Names(results)} change {path}, which cannot be read to combine their changes ({ex.Message}).");
                return null;
            }
            var output = MergeBytes(path, original, results, units, r);
            if (output != null) r.How[path] = "merged changes from " + string.Join(", ", results.Select(x => x.Mod.Name));
            if (output != null && path.StartsWith("runtime/nonfixed.", StringComparison.Ordinal)) NoteSharedLinks(path, original, results, r);
            return output;
        }

        /// <summary>Two mods that each use a link number the game does not: what goes by that number may then find the other mod's thing.</summary>
        static void NoteSharedLinks(string path, byte[] original, IReadOnlyList<(ModPackage Mod, byte[] Bytes)> results, StackResult r)
        {
            static HashSet<int> Links(byte[] file) => ObjectMap.Read((byte[])file.Clone(), ObjectFileKind.Nonfixed).Objects.Select(o => (int)o.Link).ToHashSet();
            try
            {
                var was = Links(original);
                var fresh = results.Select(x => (x.Mod.Name, Links: Links(x.Bytes).Where(l => l > 0 && !was.Contains(l)).ToHashSet())).ToList();
                for (int a = 0; a < fresh.Count; a++)
                    for (int b = a + 1; b < fresh.Count; b++)
                        if (fresh[a].Links.Intersect(fresh[b].Links).Order().ToList() is { Count: > 0 } both)
                            r.Notes.Add($"{fresh[a].Name} and {fresh[b].Name} both give new things on map {path[(path.LastIndexOf('.') + 1)..]} the link number{(both.Count == 1 ? "" : "s")} {string.Join(", ", both.Take(8))}{(both.Count > 8 ? " and more" : "")}: a door, lever or way of one may find the thing of the other.");
            }
            catch (InvalidDataException) { }
        }

        /// <summary>Files of one length put together: each unit from the mod that changes it. Null (and a clash) when two change one differently.</summary>
        static byte[] MergeBytes(string what, byte[] original, IReadOnlyList<(ModPackage Mod, byte[] Bytes)> results, MergeUnits units, StackResult r)
        {
            var output = (byte[])original.Clone();
            var owner = new Dictionary<long, (int Who, List<(int At, byte Value)> Changes)>();
            for (int k = 0; k < results.Count; k++)
            {
                var b = results[k].Bytes;
                var mine = new Dictionary<long, List<(int At, byte Value)>>();
                for (int i = 0; i < b.Length; i++)
                {
                    i += original.AsSpan(i).CommonPrefixLength(b.AsSpan(i));
                    if (i >= b.Length) break;
                    long u = units.Of(i);
                    if (!mine.TryGetValue(u, out var list)) mine[u] = list = new List<(int, byte)>();
                    list.Add((i, b[i]));
                }
                foreach (var kv in mine)
                {
                    if (!owner.TryGetValue(kv.Key, out var other)) { owner[kv.Key] = (k, kv.Value); continue; }
                    if (other.Changes.SequenceEqual(kv.Value)) continue;
                    r.Clashes.Add($"{results[other.Who].Mod.Name} and {results[k].Mod.Name} change {units.Describe(kv.Key, kv.Value[0].At)} of {what} differently.");
                    return null;
                }
            }
            foreach (var u in owner.Values)
                foreach (var (at, value) in u.Changes) output[at] = value;
            return output;
        }

        static string Names(IEnumerable<(ModPackage Mod, byte[] Bytes)> results) => string.Join(" and ", results.Select(x => x.Mod.Name));

        static byte[] MergeRecords(string path, byte[] original, List<(ModPackage Mod, byte[] Bytes)> results, StackResult r)
        {
            FlxArchive baseArchive;
            var archives = new List<FlxArchive>();
            try
            {
                baseArchive = FlxArchive.Open(new MemoryStream(original, false));
                foreach (var x in results) archives.Add(FlxArchive.Open(new MemoryStream(x.Bytes, false)));
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is EndOfStreamException || ex is ArgumentException)
            {
                return Clash(path, results, r);
            }
            using (baseArchive)
            {
                var changes = new Dictionary<int, (int Who, byte[] Bytes)>();
                bool npcs = path == "runtime/npc.flx";
                int count = baseArchive.Count;
                for (int k = 0; k < archives.Count; k++)
                {
                    var a = archives[k];
                    count = Math.Max(count, a.Count);
                    for (int i = 0; i < Math.Max(a.Count, baseArchive.Count); i++)
                    {
                        var mine = i < a.Count ? a.Read(i) : null;
                        var was = i < baseArchive.Count ? baseArchive.Read(i) : null;
                        if (Same(mine, was)) continue;
                        if (changes.TryGetValue(i, out var other) && !Same(other.Bytes, mine))
                        {
                            // one record holds every NPC: put together field by field
                            if (npcs && was != null && mine?.Length == was.Length && other.Bytes?.Length == was.Length)
                            {
                                var all = Enumerable.Range(0, k + 1).Select(q => (results[q].Mod, Bytes: archives[q].Read(i))).ToList();
                                if (all.All(x => x.Bytes?.Length == was.Length))
                                {
                                    var put = MergeBytes(path, was, all, MergeUnits.NpcRecords(), r);
                                    if (put != null) { changes[i] = (k, put); continue; }
                                    foreach (var x in archives) x.Dispose();
                                    return null;
                                }
                            }
                            r.Clashes.Add(path == "static/triggers.flx" && was is null or { Length: 0 }
                                ? $"{results[other.Who].Mod.Name} and {results[k].Mod.Name} each add a script of their own, and both took number {i}: editors give new scripts the next free number. They work together only when one of them is made again in a game that has the other installed."
                                : $"{results[other.Who].Mod.Name} and {results[k].Mod.Name} change the same record ({i}) of {path}.");
                            foreach (var x in archives) x.Dispose();
                            return null;
                        }
                        changes[i] = (k, mine);
                    }
                }
                foreach (var x in archives) x.Dispose();
                if (count > baseArchive.Count) baseArchive.Resize(count);
                foreach (var kv in changes) baseArchive.Write(kv.Key, kv.Value.Bytes);
                using var ms = new MemoryStream();
                baseArchive.Save(ms, FlxLayout.Preserve);
                r.How[path] = $"merged records from {string.Join(", ", results.Select(x => x.Mod.Name))} ({changes.Count} records)";
                return ms.ToArray();
            }
        }

        static bool Same(byte[] a, byte[] b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

        static void ComposeExe(IReadOnlyList<ModPackage> mods, byte[] originalExe, StackResult r)
        {
            var withPatches = mods.Where(m => m.ChangesExe).ToList();
            if (withPatches.Count == 0) return;
            if (originalExe == null) { r.Clashes.Add("The game has no u9.exe to patch."); return; }
            var exeId = FileId.Of(originalExe);
            var all = new List<(ModPackage Mod, ExePatch Patch)>();
            foreach (var m in withPatches)
            {
                if (m.ExeBase != exeId) { r.Clashes.Add($"{m.Name} patches another u9.exe (made for {m.ExeBase.Value.Size} bytes, SHA-256 {m.ExeBase.Value.Sha256[..12]}...)."); continue; }
                foreach (var p in m.ExePatches)
                {
                    if (p.End > originalExe.Length || !originalExe.AsSpan(p.Offset, p.Old.Length).SequenceEqual(p.Old))
                        r.Clashes.Add($"{m.Name}: u9.exe does not have the bytes its patch at 0x{p.Offset:X} expects.");
                    else all.Add((m, p));
                }
                foreach (var c in ExePatches.U9glClashes(originalExe, m.ExePatches)) r.Clashes.Add($"{m.Name}: {c}.");
            }
            all.Sort((a, b) => a.Patch.Offset.CompareTo(b.Patch.Offset));
            for (int k = 0; k < all.Count; k++)
            {
                var (m, p) = all[k];
                var prev = r.ExePatches.LastOrDefault();
                if (prev != null && prev.End > p.Offset)
                {
                    if (prev.Offset == p.Offset && prev.New.AsSpan().SequenceEqual(p.New)) continue;      // the same patch twice
                    var owner = all.Take(k).Last(x => x.Patch == prev).Mod;
                    r.Clashes.Add($"{owner.Name} and {m.Name} patch the same bytes of u9.exe (at 0x{p.Offset:X}).");
                    continue;
                }
                r.ExePatches.Add(p);
            }
        }
    }
}
