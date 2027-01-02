using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// Objects grouped by the user, which are picked, moved and changed as one. The game knows no groups: they are kept in a file of
    /// the editor's own in the game's folder, by map, each object as its kind, type and place. An object changed by another program is
    /// no longer found there and leaves its group.
    /// </summary>
    public sealed partial class MapEditor
    {
        public const string GroupsFile = "u9editor-groups.json";
        readonly List<List<MapObject>> groups = new();
        string groupsPath;
        /// <summary>Groups were made or taken apart since the last save.</summary>
        public bool GroupsChanged { get; private set; }

        static string Mark(MapObject o) => string.Create(CultureInfo.InvariantCulture, $"{(o.Map.Kind == ObjectFileKind.Fixed ? "fixed" : "nonfixed")} {o.Type} {o.MapX} {o.MapY} {o.Z}");

        static Dictionary<string, string[][]> ReadGroups(string path)
        {
            return ReadKept<Dictionary<string, string[][]>>(path, out _);
        }

        /// <summary>Reads a file of this editor's own. A damaged one is put aside under another name and counts as empty: written over, all maps' would be gone.</summary>
        static T ReadKept<T>(string path, out string aside) where T : new()
        {
            aside = null;
            if (!File.Exists(path)) return new T();
            string text = File.ReadAllText(path);
            try { return JsonSerializer.Deserialize<T>(text) ?? new T(); }
            catch (JsonException)
            {
                for (int n = 1; File.Exists(aside = $"{path}.damaged-{n}"); n++) { }
                File.Move(path, aside);
                return new T();
            }
        }

        /// <summary>What was wrong with the files of groups and rooms when this map was opened; null for nothing.</summary>
        public string MarksProblem { get; private set; }
        bool groupsUnread, roomsUnread;
        static string Damaged(string path, string aside) => $"{Path.GetFileName(path)} was damaged and is now {Path.GetFileName(aside)}.";

        /// <summary>Reads this map's groups from the game's folder, and saves them there from now on.</summary>
        public void LoadGroups(string gameRoot)
        {
            groupsPath = Path.Combine(gameRoot, GroupsFile);
            groups.Clear();
            GroupsChanged = false;
            MarksProblem = null;
            LoadRooms(gameRoot);
            groupsUnread = true;
            try
            {
                var all = ReadKept<Dictionary<string, string[][]>>(groupsPath, out var aside);
                groupsUnread = false;
                if (aside != null) MarksProblem = $"{MarksProblem} {Damaged(groupsPath, aside)}".Trim();
                if (all.TryGetValue(MapNumber.ToString(CultureInfo.InvariantCulture), out var saved) && saved != null) TakeGroups(saved);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MarksProblem = $"{MarksProblem} The groups could not be read: {e.Message}".Trim(); }
        }

        /// <summary>This map's groups as they are kept: for each, the marks of what is in it.</summary>
        string[][] GroupMarks() => groups.Select(g => g.Where(o => !o.Removed).Select(Mark).ToArray()).Where(g => g.Length > 1).ToArray();

        Dictionary<string, Queue<MapObject>> ByMark()
        {
            var here = new Dictionary<string, Queue<MapObject>>();
            foreach (var o in Objects.All)
            {
                if (o.Source.Removed) continue;
                string m = Mark(o.Source);
                if (!here.TryGetValue(m, out var q)) here[m] = q = new();
                q.Enqueue(o.Source);
            }
            return here;
        }

        void TakeGroups(string[][] saved)
        {
            groups.Clear();
            var here = ByMark();
            foreach (var g in saved)
            {
                var found = (g ?? Array.Empty<string>()).Select(m => m != null && here.TryGetValue(m, out var q) && q.Count > 0 ? q.Dequeue() : null).Where(o => o != null).ToList();
                if (found.Count > 1) groups.Add(found);
            }
        }

        /// <summary>Writes the groups when they, or the places of what is in them, are not what the file says; the path, or null.</summary>
        string SaveGroups()
        {
            if (groupsPath == null) { GroupsChanged = false; return null; }
            try { string wrote = WriteGroups(); GroupsChanged = false; return wrote; }
            catch { GroupsChanged = true; throw; }          // also when only what is in them had moved
        }

        string WriteGroups()
        {
            var all = ReadGroups(groupsPath);
            string key = MapNumber.ToString(CultureInfo.InvariantCulture);
            if (groupsUnread)
            {
                // the file was held when the map was opened: what it says of this map is taken in now
                var made = groups.ToList();
                if (all.TryGetValue(key, out var kept) && kept != null) TakeGroups(kept);
                groups.RemoveAll(g => g.Any(o => made.Any(m => m.Contains(o))));
                groups.AddRange(made);
                groupsUnread = false;
            }
            var now = GroupMarks();
            string Text() => JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true });
            string before = Text();
            if (now.Length > 0) all[key] = now; else all.Remove(key);
            string after = Text();
            if (after == before) return null;
            SafeFiles.WriteText(groupsPath, after);
            return groupsPath;
        }

        /// <summary>What is grouped with an object, itself included; null when it is in no group.</summary>
        public IReadOnlyList<SceneObject> GroupOf(SceneObject o)
        {
            var g = o == null ? null : groups.Find(x => x.Contains(o.Source));
            var live = g?.Where(m => !m.Removed).Select(m => Objects.Of(m)).Where(m => m != null).ToList();
            return live?.Count > 1 ? live : null;
        }

        /// <summary>The objects, and all that is grouped with any of them.</summary>
        public List<SceneObject> WithGroups(IEnumerable<SceneObject> objects)
        {
            var groupOf = new Dictionary<MapObject, List<MapObject>>();
            foreach (var g in groups) foreach (var m in g) groupOf.TryAdd(m, g);
            var (all, taken, has) = (new List<SceneObject>(), new HashSet<List<MapObject>>(), new HashSet<SceneObject>());
            foreach (var o in objects)
            {
                if (groupOf.TryGetValue(o.Source, out var g) && taken.Add(g))
                    foreach (var m in g)
                        if (!m.Removed && Objects.Of(m) is { } s && has.Add(s)) all.Add(s);
                if (has.Add(o)) all.Add(o);
            }
            return all;
        }

        /// <summary>The groups that are in a list of objects as a whole, as places in it.</summary>
        internal List<int[]> WholeGroups(IReadOnlyList<SceneObject> list)
        {
            var at = list.Select((o, i) => (o.Source, i)).ToDictionary(x => x.Source, x => x.i);
            return groups.Select(g => g.Where(m => !m.Removed).ToList()).Where(g => g.Count > 1 && g.All(at.ContainsKey)).Select(g => g.Select(m => at[m]).ToArray()).ToList();
        }

        /// <summary>Makes one group of the objects; the groups they were in become part of it. Returns what is in it.</summary>
        public List<SceneObject> MakeGroup(IEnumerable<SceneObject> objects)
        {
            var all = WithGroups(Live(objects));
            if (all.Count < 2) throw new InvalidOperationException("A group needs at least two objects. Pick more with Ctrl+click, or with Ctrl+drag round them.");
            TakeApart(all);
            groups.Add(all.Select(o => o.Source).ToList());
            GroupsChanged = true;
            return all;
        }

        /// <summary>Takes the groups of these objects apart; returns how many there were.</summary>
        public int TakeApart(IEnumerable<SceneObject> objects)
        {
            var set = objects.Select(o => o.Source).ToHashSet();
            int n = groups.RemoveAll(g => g.Any(set.Contains));
            if (n > 0) GroupsChanged = true;
            return n;
        }

        /// <summary>Copies of whole groups are groups of their own.</summary>
        void GroupCopies(IReadOnlyList<MapObject> from, IReadOnlyList<MapObject> copies)
        {
            foreach (var g in groups.ToList())
            {
                var its = Enumerable.Range(0, from.Count).Where(i => g.Contains(from[i])).ToList();
                if (its.Count < 2 || its.Count < g.Count(o => !o.Removed)) continue;
                groups.Add(its.Select(i => copies[i]).ToList());
                GroupsChanged = true;
            }
        }
    }
}
