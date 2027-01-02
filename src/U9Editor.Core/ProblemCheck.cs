using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Highways;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    public enum ProblemKind { Link, Script, Crowding, Schedule, Outside, Seam, File }

    /// <summary>Something that will not work in the game, and where.</summary>
    public sealed class GameProblem
    {
        public ProblemKind Kind { get; init; }
        /// <summary>The map, or -1 for what is on none.</summary>
        public int Map { get; init; } = -1;
        public string Text { get; init; }
        public float X { get; init; }
        public float Row { get; init; }
        public int Z { get; init; }
        /// <summary>The object it is about, or null: its type and file (to find it again in an editor).</summary>
        public int Type { get; init; } = -1;
        public ObjectFileKind File { get; init; }
        /// <summary>The character it is about, or -1.</summary>
        public int Npc { get; init; } = -1;
        /// <summary>The same for the same fault, wherever its object stands.</summary>
        internal string Key { get; init; }
        /// <summary>A moved object keeps its old fault; an open end elsewhere is another one.</summary>
        internal bool StaysWhenMoved { get; init; } = true;
        internal (string, float, float, int) Exact => (Key, X, Row, Z);

        public static string NameOf(ProblemKind k) => k switch
        {
            ProblemKind.File => "File", ProblemKind.Link => "Map change", ProblemKind.Script => "Script", ProblemKind.Crowding => "Crowding",
            ProblemKind.Schedule => "Schedule", ProblemKind.Outside => "Outside the map", _ => "Open end",
        };
        public string Where => Npc >= 0 ? $"character {Npc}" : $"map {Map} at ({X:0.#}, {Row:0.#})";
        public override string ToString() => $"{NameOf(Kind)}, {Where}: {Text}";
    }

    /// <summary>One state of a game's files, for <see cref="ProblemCheck"/>.</summary>
    public sealed class CheckedGame
    {
        public IReadOnlyList<MapEntry> Maps { get; init; } = Array.Empty<MapEntry>();
        /// <summary>A map's objects, null when it has no such file. Asked for more than once.</summary>
        public Func<int, ObjectFileKind, ObjectMap> Objects { get; init; }
        /// <summary>A map's ground; null for none, and for an original that the game still has as it was.</summary>
        public Func<int, GroundState> Ground { get; init; }
        /// <summary>Files of the game that are neither maps nor scripts and differ from the originals kept of them.</summary>
        public IReadOnlyList<string> OtherFiles { get; init; } = Array.Empty<string>();
        /// <summary>Map files that cannot be read, found when they were asked for; the rest goes on without them.</summary>
        public Dictionary<(int Map, string File), string> Damaged { get; } = new();
        public TriggerScripts Scripts { get; init; }
        public HighwayFile Highways { get; init; }
        public NpcScheduleFile Schedules { get; init; }
        public NpcTable Characters { get; init; }
    }

    /// <summary>
    /// Looks through all maps for what will not work: map changes that lead nowhere, scripts that never run, too much in one place, faults in
    /// schedules, objects outside the map, and open ends of tunnels and corridors. What the original game has too is left out. It finds
    /// only these: an empty list proves nothing.
    /// </summary>
    public static class ProblemCheck
    {
        /// <summary>What is wrong now and was not in the original game.</summary>
        /// <param name="library">For the open ends; null leaves them out.</param>
        public static List<GameProblem> New(CheckedGame now, CheckedGame original, PieceLibrary library, TypeNames names = null)
        {
            var found = All(now, names);
            var old = All(original, names);
            old.RemoveAll(p => p.Kind == ProblemKind.File);
            if (library != null)
                foreach (var m in now.Maps)
                {
                    var (a, b) = (now.Objects(m.Number, ObjectFileKind.Fixed), original.Objects(m.Number, ObjectFileKind.Fixed));
                    if (a == null || a == b) continue;
                    found.AddRange(Seams(m.Number, a, library, names));
                    if (b != null) old.AddRange(Seams(m.Number, b, library, names));
                }
            return Without(found, old).OrderBy(p => p.Kind).ThenBy(p => p.Map).ThenBy(p => p.Npc).ToList();
        }

        internal static List<GameProblem> Without(List<GameProblem> found, List<GameProblem> old)
        {
            var exact = old.GroupBy(p => p.Exact).ToDictionary(g => g.Key, g => g.Count());
            var left = new List<GameProblem>();
            foreach (var p in found)
                if (exact.GetValueOrDefault(p.Exact) is > 0 and int n) exact[p.Exact] = n - 1;
                else left.Add(p);
            // those of the original that are not where they were: moved, perhaps
            var gone = exact.GroupBy(e => e.Key.Item1).ToDictionary(g => g.Key, g => g.Sum(e => e.Value));
            return left.Where(p =>
            {
                if (!p.StaysWhenMoved || gone.GetValueOrDefault(p.Key) is not (> 0 and int n)) return true;
                gone[p.Key] = n - 1;
                return false;
            }).ToList();
        }

        static List<GameProblem> All(CheckedGame g, TypeNames names)
        {
            var found = new List<GameProblem>();
            var links = g.Scripts == null ? null : new MapLinks(g.Scripts, n => g.Objects(n, ObjectFileKind.Nonfixed));
            var there = g.Maps.Select(m => m.Number).ToHashSet();
            foreach (var m in g.Maps)
            {
                var (fx, nf) = (g.Objects(m.Number, ObjectFileKind.Fixed), g.Objects(m.Number, ObjectFileKind.Nonfixed));
                if (links != null && nf != null)
                {
                    var markers = nf.Objects.Where(o => !o.Removed && o.Type == MapLink.ArrivalType).Select(o => (int)o.Link).ToHashSet();
                    foreach (var l in links.From(m.Number))
                    {
                        if (l.Zone.Removed) continue;
                        string wrong = !there.Contains(l.DestinationMap) ? $"it leads to map {l.DestinationMap}, which does not exist."
                            : !l.Resolved ? $"it leads nowhere: map {l.DestinationMap} has no arrival marker with link number {l.DestinationLink}."
                            : (l.Flags & MapLink.KeepOffset) != 0 && !markers.Contains(l.DestinationLink - 1) ? $"the game crashes here: this map has no marker with link number {l.DestinationLink - 1}, from which the place of arrival is measured."
                            : null;
                        if (wrong != null) found.Add(At(ProblemKind.Link, m.Number, l.Zone, wrong, $"{l.DestinationMap}|{l.DestinationLink}", names));
                    }
                    foreach (var o in nf.Objects)
                        if (!o.Removed && o.Link == 0 && o.Type >= 0x200 && o.Properties is { } p && p.TriggerSlots().Any(s => g.Scripts.IsUsed(s)))
                            found.Add(At(ProblemKind.Script, m.Number, o, "its script never runs, because its link number is 0. Give it another.", "", names));
                }
                var all = new[] { fx, nf }.Where(f => f != null).SelectMany(f => f.Objects).Where(o => !o.Removed).ToList();
                foreach (var o in all)
                    if (o.PointX < 0 || o.PointRow < 0 || o.PointX >= m.Width || o.PointRow >= m.Height)
                        found.Add(At(ProblemKind.Outside, m.Number, o, $"it is outside the map, which is {m.Width} × {m.Height} points.", "", names));
                foreach (var c in Crowding.Places(all, g.Characters))
                    found.Add(new GameProblem { Kind = ProblemKind.Crowding, Map = m.Number, X = c.X, Row = c.Row, Text = c.Text + ".", Key = $"Crowding|{m.Number}|{c.X}|{c.Row}" });
            }
            if (g.Schedules != null)
            {
                var places = g.Highways == null ? null : HighwayPlaces.Find(g.Highways, g.Maps.Select(m => (m.Number, g.Objects(m.Number, ObjectFileKind.Nonfixed))).Where(m => m.Item2 != null), g.Schedules.All);
                foreach (var (npc, list) in g.Schedules.All)
                    foreach (string text in ScheduleGuide.Problems(list, g.Highways, places))
                        found.Add(new GameProblem
                        {
                            Kind = ProblemKind.Schedule, Npc = npc, Text = $"{(g.Characters != null && npc < g.Characters.Count && g.Characters[npc].Name is { Length: > 0 } n ? n + ". " : "")}{text}",
                            Key = $"Schedule|{npc}|{Regex.Replace(text, @", entry \d+", "")}",       // an entry put in before it moves it on
                        });
            }
            foreach (var ((map, file), why) in g.Damaged) found.Add(new GameProblem { Kind = ProblemKind.File, Map = map, Text = $"{file} cannot be read, so nothing in it was looked at. {why}", Key = $"File|{file}" });
            return found;
        }

        static GameProblem At(ProblemKind kind, int map, MapObject o, string text, string what, TypeNames names, bool stays = true) => new()
        {
            Kind = kind, Map = map, X = (float)o.PointX, Row = (float)o.PointRow, Z = o.Z, Type = o.Type, File = o.Map.Kind, StaysWhenMoved = stays,
            Text = $"{Called(o.Type, names)}: {text}", Key = $"{kind}|{map}|{o.Map.Kind}|{o.Type}|{o.Link}|{what}",
        };

        static string Called(int type, TypeNames names) => TypeCatalog.Called(type, names?[type]) is { } n ? $"{n} ({type})" : $"type {type}";

        static IEnumerable<GameProblem> Seams(int map, ObjectMap objects, PieceLibrary library, TypeNames names)
        {
            var ends = new EndMap(library, objects.Objects.Where(o => !o.Removed));
            var told = new HashSet<PlacedEnd>();
            foreach (var e in ends.Ends)
            {
                if (!e.Open || told.Contains(e) || !PieceLibrary.IsPassageEnd(e.End)) continue;
                if (ends.AlmostMet(e) is { } near)
                {
                    told.Add(near.End);
                    yield return At(ProblemKind.Seam, map, e.Object, $"its open end misses that of {Called(near.End.Object.Type, names)} by {near.Miss.Length():0} units. 128 are one point.", $"{e.Number}|near", names, false);
                }
                else if (!e.Blocked) yield return At(ProblemKind.Seam, map, e.Object, $"an open end ({e.End.Width:0} × {e.End.Height:0}) leads to nothing. Right for a way in from outside.", $"{e.Number}|open", names, false);
            }
        }

        /// <summary>
        /// A game folder as it is, and as it was shipped: files the editor or the mod manager changed from the copies they kept, new maps left out.
        /// Files that are the same in both are read once.
        /// </summary>
        /// <param name="live">What an editor holds in place of a file, null for none.</param>
        public static (CheckedGame Now, CheckedGame Original) Read(GameFolder game, Func<int, ObjectFileKind, ObjectMap> live = null,
            TriggerScripts scripts = null, HighwayFile highways = null, NpcScheduleFile schedules = null, Func<int, GroundState> ground = null)
        {
            var install = GameInstall.Look(game.Root);
            string First(string rel)
            {
                if (GamePaths.Find(game.Root, rel) is not { } path) return null;
                if (install?.KeptOriginal(rel) is { } kept) return kept;
                return File.Exists(path + SafeFiles.Original) ? path + SafeFiles.Original : path;
            }
            static string Rel(int n, ObjectFileKind k) => k == ObjectFileKind.Fixed ? $"static/fixed.{n}" : $"runtime/nonfixed.{n}";
            var read = new Dictionary<(string, ObjectFileKind), ObjectMap>();
            CheckedGame now = null, original = null;
            ObjectMap Load(string path, ObjectFileKind k)
            {
                if (path == null) return null;
                if (read.TryGetValue((path, k), out var m)) return m;
                try { m = ObjectMap.Load(path, k); }
                catch (InvalidDataException e) { Unread(path, e); }
                return read[(path, k)] = m;
            }
            void Unread(string path, Exception e)
            {
                string name = Path.GetFileName(path), number = name.Split('.').ElementAtOrDefault(1);
                if (now != null && int.TryParse(number, out int map)) now.Damaged[(map, name)] = e.Message;
            }
            GroundState LoadGround(string path)
            {
                if (path == null) return null;
                try
                {
                    var t = TerrainMap.Load(path);
                    return new GroundState(t.Width, new TerrainRaster(t).Points, t.WaterHeight);
                }
                catch (InvalidDataException e) { Unread(path, e); return null; }
            }
            T Or<T>(T given, string rel, Func<string, T> load) where T : class => given ?? (GamePaths.Find(game.Root, rel) is { } p ? load(p) : null);
            T Was<T>(string rel, Func<string, T> load) where T : class => First(rel) is { } p ? load(p) : null;
            var maps = game.Maps();
            now = new CheckedGame
            {
                Maps = maps, Ground = n => ground?.Invoke(n) ?? LoadGround(GamePaths.Find(game.Root, $"static/terrain.{n}")), OtherFiles = Others(), Objects = (n, k) => live?.Invoke(n, k) ?? Load(GamePaths.Find(game.Root, Rel(n, k)), k),
                Scripts = Or(scripts, "static/triggers.flx", TriggerScripts.Load), Highways = Or(highways, "static/highway.dat", HighwayFile.Load),
                Schedules = Or(schedules, "static/activity.flx", NpcScheduleFile.Load), Characters = Or<NpcTable>(null, "runtime/npc.flx", NpcTable.Load),
            };
            original = new CheckedGame
            {
                Maps = maps.Where(m => GamePaths.IsShippedMap(m.Number)).ToList(), Objects = (n, k) => GamePaths.IsShippedMap(n) ? Load(First(Rel(n, k)), k) : null,
                // null where nothing can differ
                Ground = n => GamePaths.IsShippedMap(n) && First($"static/terrain.{n}") is { } p && (p != GamePaths.Find(game.Root, $"static/terrain.{n}") || ground?.Invoke(n) != null) ? LoadGround(p) : null,
                Scripts = Was("static/triggers.flx", TriggerScripts.Load), Highways = Was("static/highway.dat", HighwayFile.Load),
                Schedules = Was("static/activity.flx", NpcScheduleFile.Load), Characters = Was("runtime/npc.flx", NpcTable.Load),
            };
            return (now, original);

            List<string> Others()
            {
                // only files with a kept original can differ from it
                var kept = Directory.EnumerateDirectories(game.Root).Where(d => Path.GetFileName(d).ToLowerInvariant() is "static" or "runtime" or "sound")
                    .SelectMany(d => Directory.EnumerateFiles(d, "*" + SafeFiles.Original).Select(f => $"{Path.GetFileName(d)}/{Path.GetFileName(f)[..^SafeFiles.Original.Length]}".ToLowerInvariant()));
                return kept.Concat(install?.Read().Written.Keys.Select(k => k.ToLowerInvariant()) ?? Enumerable.Empty<string>()).Distinct()
                    .Where(rel => rel.Split('/')[^1] is var name && !name.StartsWith("fixed.") && !name.StartsWith("nonfixed.") && !name.StartsWith("terrain.") && name != "triggers.flx")
                    .Where(rel => GamePaths.Find(game.Root, rel) is { } path && First(rel) is { } was && was != path && !Same(path, was)).Order(StringComparer.Ordinal).ToList();
            }
            static bool Same(string a, string b) => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
    }
}
