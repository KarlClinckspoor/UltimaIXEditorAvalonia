using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>What a search looks things up in; every part may be null (terms that need it then match nothing).</summary>
    public sealed record SearchData(TypeNames Names, TypeTable Types, TriggerScripts Scripts);

    /// <summary>
    /// Finds objects by name, number or what they carry, on the open map or on every map of the game.
    /// <para>A query is words, all of which must match: plain words are looked for in the type's name (any case), a
    /// whole number matches the type number or a word of the name, <c>#n</c> an object's id on the open map,
    /// <c>link:n</c> a nonfixed object's link, <c>fixed</c> / <c>nonfixed</c> the file.</para>
    /// <para><c>model:n</c> is the model shown. <c>prop:name</c> has a property (part of its name, or 0x and its number), and
    /// <c>prop:name=5</c>, <c>&gt;5</c> or <c>&lt;5</c> one with such a value (= looks at A and B, the others at A).
    /// <c>holds:x</c> has something inside with that name or type number, at any depth. <c>script:n</c> runs that trigger
    /// script; <c>command:39</c> runs a script with that command (hexadecimal). Quotes keep spaces: <c>prop:"book number"=12</c>.</para>
    /// </summary>
    public sealed class ObjectQuery
    {
        readonly List<string> words = new List<string>();
        readonly List<int> numbers = new List<int>();
        readonly List<Func<MapObject, SearchData, bool>> deep = new List<Func<MapObject, SearchData, bool>>();
        int? id, link;
        ObjectFileKind? kind;

        /// <summary>What is wrong with the query, or null. Such a query matches nothing.</summary>
        public string Error { get; private set; }

        public bool IsEmpty => Error != null || (words.Count == 0 && numbers.Count == 0 && deep.Count == 0 && id == null && link == null && kind == null);

        /// <summary>The query's words: split at spaces outside quotes, the quotes taken out.</summary>
        static IEnumerable<string> Split(string text)
        {
            var w = new System.Text.StringBuilder();
            bool quoted = false;
            foreach (char c in text ?? "")
            {
                if (c == '"') { quoted = !quoted; continue; }
                if (char.IsWhiteSpace(c) && !quoted) { if (w.Length > 0) yield return w.ToString(); w.Clear(); }
                else w.Append(c);
            }
            if (w.Length > 0) yield return w.ToString();
        }

        public static ObjectQuery Parse(string text)
        {
            var q = new ObjectQuery();
            foreach (var raw in Split(text))
            {
                string w = raw.ToLowerInvariant();
                int colon = w.IndexOf(':');
                if (w.Length > 1 && w[0] == '#' && int.TryParse(w.AsSpan(1), out int i)) q.id = i;
                else if (colon > 0 && w[..colon] is "link" or "model" or "prop" or "holds" or "script" or "command") q.Term(w[..colon], w[(colon + 1)..]);
                else if (w == "fixed") q.kind = ObjectFileKind.Fixed;
                else if (w == "nonfixed") q.kind = ObjectFileKind.Nonfixed;
                else if (int.TryParse(w, out int n)) q.numbers.Add(n);
                else q.words.Add(w);
            }
            return q;
        }

        void Term(string what, string value)
        {
            bool isNumber = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n);
            switch (what)
            {
                case "link" when isNumber: link = n; return;
                case "model" when isNumber: deep.Add((o, d) => ModelOf(o, d?.Types) == n); return;
                case "script" when isNumber && n > 0: deep.Add((o, d) => o.PropertyOffset != 0 && Cutscenes.ScriptSlots(o).Contains(n)); return;
                case "command":
                    if (!int.TryParse(value.StartsWith("0x") ? value[2..] : value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int op) || op >= TriggerOp.End) break;
                    deep.Add((o, d) => d?.Scripts != null && o.PropertyOffset != 0 &&
                                       Cutscenes.ScriptSlots(o).Any(s => s > 0 && d.Scripts[s].Any(x => x.Op != TriggerOp.End && x.Command == op)));
                    return;
                case "holds" when value.Length > 0:
                    deep.Add((o, d) => AllInside(o).Any(c => isNumber ? c.Type == n : (d?.Names?[c.Type] ?? "").Contains(value, StringComparison.OrdinalIgnoreCase)));
                    return;
                case "prop":
                    int at = value.IndexOfAny(new[] { '=', '<', '>' });
                    string name = (at < 0 ? value : value[..at]).Trim();
                    int limit = 0;
                    if (name.Length == 0 || (at >= 0 && !int.TryParse(value[(at + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out limit))) break;
                    var ids = PropertiesNamed(name);
                    if (ids.Count == 0) { Error = $"No property is called \"{name}\"."; return; }
                    char sign = at < 0 ? '\0' : value[at];
                    deep.Add((o, d) => o.PropertyOffset != 0 && o.Map.PropertiesOf(o).Any(p => ids.Contains(p.Id) &&
                                       sign switch { '=' => p.A == limit || p.B == limit, '<' => p.A < limit, '>' => p.A > limit, _ => true }));
                    return;
            }
            Error = what switch
            {
                "prop" => "After prop: comes a property's name, then =, < or > and a number if you like: prop:quantity>5.",
                "holds" => "After holds: comes a name or a type number.",
                "command" => "After command: comes a command's number in hex, such as 39.",
                _ => $"After {what}: comes a number.",
            };
        }

        /// <summary>The properties whose names hold a text, or the one with that number (0x..).</summary>
        static HashSet<int> PropertiesNamed(string name)
        {
            if (name.StartsWith("0x") && int.TryParse(name.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int id)) return new HashSet<int> { id };
            var exact = PropertyNames.All.Where(p => string.Equals(p.Value, name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToHashSet();
            return exact.Count > 0 ? exact : PropertyNames.All.Where(p => p.Value.Contains(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToHashSet();
        }

        /// <summary>The model an object shows: its own, else its type's; -1 for none.</summary>
        public static int ModelOf(MapObject o, TypeTable types)
        {
            if (o.Type == TypeTable.PlaceholderType) return -1;
            int m = o.Model >= 0 ? o.Model : types != null && o.Type < types.Count ? types[o.Type].DefaultModel : -1;
            return m > 0 ? m : -1;
        }

        /// <summary>Everything inside an object, and inside what is inside it.</summary>
        public static IEnumerable<MapObject> AllInside(MapObject o, int depth = 0)
        {
            if (o.Map.Kind != ObjectFileKind.Nonfixed || o.PropertyOffset == 0 || depth > 8) yield break;
            foreach (var c in o.Map.ContentsOf(o))
            {
                yield return c;
                foreach (var further in AllInside(c, depth + 1)) yield return further;
            }
        }

        /// <summary>Whether the words, numbers, id, link and file match; what the object carries is not looked at.</summary>
        public bool Matches(int objectId, ObjectFileKind objectKind, int type, int objectLink, string name)
        {
            if (IsEmpty) return false;
            if (id is int i && objectId != i) return false;
            if (kind is ObjectFileKind k && objectKind != k) return false;
            if (link is int l && (objectKind != ObjectFileKind.Nonfixed || objectLink != l)) return false;
            string n = (name ?? "").ToLowerInvariant();
            foreach (int num in numbers)
                if (type != num && !n.Split(' ', '-', '(', ')').Contains(num.ToString())) return false;
            foreach (var w in words) if (!n.Contains(w)) return false;
            return true;
        }

        /// <summary>Whether an object matches, with what it carries.</summary>
        public bool Matches(MapObject o, int objectId, string name, SearchData data)
        {
            if (o.Removed || !Matches(objectId, o.Map.Kind, o.Type, o.Map.Kind == ObjectFileKind.Nonfixed ? o.Link : -1, name)) return false;
            foreach (var f in deep) if (!f(o, data)) return false;
            return true;
        }

        public bool Matches(SceneObject o, SearchData data = null) => Matches(o.Source, o.Id, o.Name ?? TypeCatalog.HelperName(o.Source.Type), data);
    }

    /// <summary>An object found on some map.</summary>
    public sealed class FoundObject
    {
        public int Map { get; init; }
        public string MapName { get; init; }
        public ObjectFileKind Kind { get; init; }
        public int Type { get; init; }
        public string Name { get; init; }
        /// <summary>Position in points (x east, row north) and height in object units.</summary>
        public float X { get; init; }
        public float Row { get; init; }
        public int Z { get; init; }
        /// <summary>The scene object when it is on the open map, else null.</summary>
        public SceneObject Object { get; init; }
        /// <summary>How far it is, in points, in a list of what is near; else null.</summary>
        public float? Distance { get; init; }

        public override string ToString() =>
            $"{(Distance is float d ? d.ToString("0.0", CultureInfo.InvariantCulture) + "  " : Object == null ? $"map {Map} " : "")}" +
            $"{Name ?? TypeCatalog.HelperName(Type) ?? "type " + Type} ({Type}{(Kind == ObjectFileKind.Nonfixed ? ", nonfixed" : "")})" +
            (Distance == null ? $" at {X:0.#}, {Row:0.#}" : "");
    }

    /// <summary>Where a type is used: how often it stands on each map or lies inside something, and the scripts that name it.</summary>
    public sealed class TypeUses
    {
        public int Type { get; init; }
        public List<(int Map, string Name, int Fixed, int Nonfixed, int Inside)> Maps { get; } = new();
        public List<int> Scripts { get; } = new();
        /// <summary>The properties objects of the type carry, most frequent first, with their commonest values.</summary>
        public List<(int Id, int Count, int A, int B)> Properties { get; } = new();
        public int Placed => Maps.Sum(m => m.Fixed + m.Nonfixed);
        public int Inside => Maps.Sum(m => m.Inside);
    }

    /// <summary>Searches; the other maps' object files are read once, the first time every map is searched.</summary>
    public sealed class ObjectSearch
    {
        readonly string root;
        readonly SearchData data;
        readonly Dictionary<(int Map, ObjectFileKind Kind), ObjectMap> files = new Dictionary<(int, ObjectFileKind), ObjectMap>();
        bool read;

        public ObjectSearch(string gameRoot, TypeNames names) : this(gameRoot, new SearchData(names, null, null)) { }
        public ObjectSearch(string gameRoot, SearchData data) { root = gameRoot; this.data = data; }

        /// <summary>The objects of the open map that match, in id order.</summary>
        public static List<SceneObject> InMap(SceneObjects objects, ObjectQuery q, SearchData data = null) =>
            objects == null || q.IsEmpty ? new List<SceneObject>() : objects.All.Where(o => q.Matches(o, data)).ToList();

        /// <summary>
        /// What stands within <paramref name="radius"/> points of a place (points), nearest first; an empty query takes everything.
        /// Heights do not count.
        /// </summary>
        public static List<(SceneObject Object, float Distance)> Near(SceneObjects objects, ObjectQuery q, float x, float row, float radius, SearchData data = null)
        {
            var near = new List<(SceneObject, float)>();
            if (objects == null || q?.Error != null) return near;
            foreach (var o in objects.All)
            {
                if (o.Source.Removed) continue;
                float dx = o.Source.MapX / MapSpace.ObjectUnitsPerPoint - x, dr = o.Source.MapY / MapSpace.ObjectUnitsPerPoint - row;
                float d = MathF.Sqrt(dx * dx + dr * dr);
                if (d <= radius && (q == null || q.IsEmpty || q.Matches(o, data))) near.Add((o, d));
            }
            near.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            return near;
        }

        /// <summary>
        /// Matches on every map, at most <paramref name="limit"/>. <paramref name="openFiles"/> gives the files of maps
        /// open in the editor (with their unsaved edits), or nulls to read them from the game folder.
        /// </summary>
        public List<FoundObject> AllMaps(ObjectQuery q, IReadOnlyList<MapEntry> maps, Func<int, (ObjectMap Fixed, ObjectMap Nonfixed)?> openFiles, int limit = 2000)
        {
            var found = new List<FoundObject>();
            if (q.IsEmpty) return found;
            foreach (var (map, mapName, m) in Files(maps, openFiles))
                foreach (var ob in m.Objects)
                {
                    string name = data.Names?[ob.Type];
                    if (!q.Matches(ob, -1, name ?? TypeCatalog.HelperName(ob.Type), data)) continue;
                    found.Add(new FoundObject
                    {
                        Map = map, MapName = mapName, Kind = m.Kind, Type = ob.Type, Name = name,
                        X = ob.MapX / MapSpace.ObjectUnitsPerPoint, Row = ob.MapY / MapSpace.ObjectUnitsPerPoint, Z = ob.Z,
                    });
                    if (found.Count >= limit) return found;
                }
            return found;
        }

        /// <summary>Where a type is used, on every map and in the trigger scripts.</summary>
        public TypeUses UsesOf(int type, IReadOnlyList<MapEntry> maps, Func<int, (ObjectMap Fixed, ObjectMap Nonfixed)?> openFiles)
        {
            var uses = new TypeUses { Type = type };
            var all = new List<MapObject>();
            foreach (var of in Files(maps, openFiles).GroupBy(f => f.Map))
            {
                int fixedCount = 0, nonfixedCount = 0, inside = 0;
                foreach (var (_, _, m) in of)
                    foreach (var o in m.Objects)
                    {
                        if (o.Removed) continue;
                        if (o.Type == type) { if (m.Kind == ObjectFileKind.Fixed) fixedCount++; else nonfixedCount++; all.Add(o); }
                        foreach (var c in ObjectQuery.AllInside(o)) if (c.Type == type) { inside++; all.Add(c); }
                    }
                if (fixedCount + nonfixedCount + inside > 0) uses.Maps.Add((of.Key, of.First().Name, fixedCount, nonfixedCount, inside));
            }
            uses.Properties.AddRange(UsualProperties(all));
            if (data.Scripts != null)
                for (int s = 1; s < data.Scripts.Count; s++)
                    if (data.Scripts.IsUsed(s) && data.Scripts[s].Any(x => x.Op != TriggerOp.End && x.TargetType == type)) uses.Scripts.Add(s);
            return uses;
        }

        /// <summary>The properties some objects carry, most frequent first, with the values they have most often.</summary>
        public static List<(int Id, int Count, int A, int B)> UsualProperties(IEnumerable<MapObject> objects)
        {
            var props = new Dictionary<int, Dictionary<(int A, int B), int>>();
            foreach (var o in objects)
            {
                if (o.Removed || o.Map.Kind != ObjectFileKind.Nonfixed || o.PropertyOffset == 0) continue;
                foreach (var p in o.Map.PropertiesOf(o))
                {
                    if (p.Id is PropertyNames.Contents or PropertyNames.NextPropertyPointer or PropertyNames.Handle) continue;
                    if (!props.TryGetValue(p.Id, out var values)) props[p.Id] = values = new();
                    values[(p.A, p.B)] = values.GetValueOrDefault((p.A, p.B)) + 1;
                }
            }
            return props.Select(p => (Id: p.Key, Count: p.Value.Values.Sum(), Most: p.Value.OrderByDescending(v => v.Value).First().Key))
                        .OrderByDescending(p => p.Count).Select(p => (p.Id, p.Count, p.Most.A, p.Most.B)).ToList();
        }

        IEnumerable<(int Map, string Name, ObjectMap File)> Files(IReadOnlyList<MapEntry> maps, Func<int, (ObjectMap Fixed, ObjectMap Nonfixed)?> openFiles)
        {
            ReadAll();
            var mapNames = maps?.ToDictionary(m => m.Number, m => m.Name) ?? new Dictionary<int, string>();
            foreach (int map in files.Keys.Select(k => k.Map).Concat(mapNames.Keys).Distinct().OrderBy(n => n))
            {
                var open = openFiles?.Invoke(map);
                foreach (var kind in new[] { ObjectFileKind.Fixed, ObjectFileKind.Nonfixed })
                {
                    var m = open is { } o ? (kind == ObjectFileKind.Fixed ? o.Fixed : o.Nonfixed) : files.GetValueOrDefault((map, kind));
                    if (m != null) yield return (map, mapNames.GetValueOrDefault(map), m);
                }
            }
        }

        void ReadAll()
        {
            if (read) return;
            read = true;
            foreach (var (folder, name, kind) in new[] { ("static", "fixed", ObjectFileKind.Fixed), ("runtime", "nonfixed", ObjectFileKind.Nonfixed) })
            {
                string dir = Path.Combine(root, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, name + ".*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }))
                {
                    if (!int.TryParse(Path.GetExtension(f).TrimStart('.'), out int n)) continue;
                    try { files[(n, kind)] = ObjectMap.Load(f, kind); }
                    catch (Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException) { }
                }
            }
        }
    }
}
