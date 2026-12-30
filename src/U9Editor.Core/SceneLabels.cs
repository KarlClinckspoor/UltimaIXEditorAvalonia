using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>
    /// The user's names for scenes, in a file of the editor's own: the game has no place for them. Link numbers repeat on a
    /// map, so a name is kept with what starts the scene and where that stands.
    /// </summary>
    public sealed class SceneLabels
    {
        public sealed class Label
        {
            public int Map { get; set; }
            /// <summary>What starts the scene: its type, link number and which of its scripts (<see cref="CameraPath.StarterScript"/>).</summary>
            public int Type { get; set; }
            public int Link { get; set; }
            public int Script { get; set; }
            public double X { get; set; }
            public double Row { get; set; }
            public string Name { get; set; }

            internal bool Fits(int map, CameraPath p) => Map == map && Type == p.Starter.Type && Link == p.Starter.Link && Script == p.StarterScript;
            internal double From(CameraPath p) => Math.Sqrt(Math.Pow(X - p.Starter.PointX, 2) + Math.Pow(Row - p.Starter.PointRow, 2));
        }

        /// <summary>How far (points) what starts a scene may have been moved for the name still to be its own, where others are like it.</summary>
        const double Moved = 4;

        readonly string path;
        List<Label> all = new();
        public IReadOnlyList<Label> All => all;

        SceneLabels(string path) { this.path = path; }

        /// <summary>Reads the file; one that is missing gives no names. Throws when it is there and cannot be read, so that it is not written over.</summary>
        public static SceneLabels Load(string path)
        {
            var l = new SceneLabels(path);
            if (!File.Exists(path)) return l;
            try { l.all = JsonSerializer.Deserialize<List<Label>>(File.ReadAllText(path)) ?? new(); }
            catch (JsonException e) { throw new InvalidDataException($"{path} is damaged: {e.Message}"); }
            l.all.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Name));
            return l;
        }

        /// <summary>The names of a map's scenes, for those that have one.</summary>
        public Dictionary<CameraPath, string> Of(int map, IReadOnlyList<CameraPath> scenes) => Matches(map, scenes).ToDictionary(m => m.Key, m => m.Value.Name);

        Dictionary<CameraPath, Label> Matches(int map, IReadOnlyList<CameraPath> scenes)
        {
            var found = new Dictionary<CameraPath, Label>();
            var pairs = from l in all
                        from p in scenes
                        where l.Fits(map, p)
                        let d = l.From(p)
                        where d <= Moved || scenes.Count(q => l.Fits(map, q)) == 1
                        orderby d
                        select (l, p);
            var used = new HashSet<Label>();
            foreach (var (l, p) in pairs)
                if (!found.ContainsKey(p) && used.Add(l)) found[p] = l;
            return found;
        }

        /// <summary>Names a scene, or takes its name away (null or empty), and writes the file.</summary>
        public void Set(int map, IReadOnlyList<CameraPath> scenes, CameraPath scene, string name)
        {
            var old = Matches(map, scenes).GetValueOrDefault(scene);
            var next = all.Where(l => l != old).ToList();
            name = name?.Trim();
            if (!string.IsNullOrEmpty(name))
                next.Add(new Label
                {
                    Map = map, Type = scene.Starter.Type, Link = scene.Starter.Link, Script = scene.StarterScript,
                    X = Math.Round(scene.Starter.PointX, 2), Row = Math.Round(scene.Starter.PointRow, 2), Name = name,
                });
            next = next.OrderBy(l => l.Map).ThenBy(l => l.Link).ThenBy(l => l.X).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            SafeFiles.WriteText(path, JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }));
            all = next;
        }
    }

    /// <summary>A scene as the list shows it, and what it is found by.</summary>
    public sealed class SceneEntry
    {
        public CameraPath Path { get; private init; }
        /// <summary>Its number in the map's list, from 0, as --scene and the u9 tool count.</summary>
        public int Number { get; private init; }
        /// <summary>The user's name for it, or null.</summary>
        public string Label { get; private init; }
        /// <summary>Who takes part, else what starts it.</summary>
        public string About { get; private init; }
        string starter;

        /// <summary>
        /// The characters are those its camera scripts give orders to. Working the whole scene out would find a few more, but
        /// takes ten seconds for Britannia's 131.
        /// </summary>
        public static List<SceneEntry> Of(IReadOnlyList<CameraPath> scenes, TriggerScripts scripts, IReadOnlyDictionary<CameraPath, string> labels,
                                          Func<int, string> characterName, Func<int, string> typeName)
        {
            return scenes.Select((p, i) =>
            {
                var who = p.Shots.Select(s => s.Slot).Prepend(p.StarterSlot).Distinct().SelectMany(s => scripts[s])
                    .Where(o => o.Command is SceneAction.Talk or SceneAction.Schedule or SceneAction.Activity && o.A != 0)
                    .Select(o => characterName(o.A)).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
                string starter = TypeCatalog.HelperName(p.Starter.Type) ?? typeName(p.Starter.Type) ?? "type " + p.Starter.Type;
                return new SceneEntry
                {
                    Path = p, Number = i, Label = labels.GetValueOrDefault(p), starter = starter,
                    About = who.Count > 0 ? string.Join(", ", who) : "from a " + starter,
                };
            }).ToList();
        }

        /// <summary>
        /// Whether every word fits: part of its name, of who takes part or of what starts it; or a number: the scene's own
        /// (#12 only that), a link number or a script of it.
        /// </summary>
        public bool Matches(string text)
        {
            string said = $"{Label} {About} {starter}";
            return (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
                w[0] == '#' && int.TryParse(w.AsSpan(1), out int only) ? only == Number
                : said.Contains(w, StringComparison.OrdinalIgnoreCase)
                  || int.TryParse(w, out int n) && (n == Number || n == Path.Starter.Link || n == Path.StarterSlot || Path.Shots.Any(s => s.Point.Link == n || s.Slot == n)));
        }

        /// <summary>How far a place is from the scene, in points: from what starts it, or from what its camera looks at, whichever is nearer.</summary>
        public double DistanceFrom(double x, double row, MapSpace space) =>
            Path.Shots.Select(s => (X: (double)s.Point.Pose.Target.X, Row: (double)space.Row(s.Point.Pose.Target.Z)))
                .Append((X: Path.Starter.PointX, Row: Path.Starter.PointRow))
                .Min(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Row - row) * (p.Row - row)));

        public override string ToString() =>
            FormattableString.Invariant($"#{Number}  {Label ?? About}  (link {Path.Starter.Link}, {Path.TotalMs / 1000.0:0.#} s)");
    }
}
