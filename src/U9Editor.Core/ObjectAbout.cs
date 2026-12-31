using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using U9.Formats.Highways;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;

namespace U9Editor.Core
{
    /// <summary>
    /// Says in plain words what a selected object is and does, above all the invisible ones that only the editor shows: trigger
    /// zones, timers, markers, camera points, generators. It tells what is known and nothing else (docs/exe-research.md).
    /// </summary>
    public sealed class ObjectAbout
    {
        public ObjectMap Nonfixed { get; init; }
        public TypeNames Names { get; init; }
        public TypeTable Types { get; init; }
        public TriggerScripts Scripts { get; init; }
        public TriggerNames Words { get; init; }
        public HighwayFile Highways { get; init; }
        public IReadOnlyList<MapLink> Links { get; init; } = Array.Empty<MapLink>();
        public IReadOnlyList<SceneEntry> Scenes { get; init; } = Array.Empty<SceneEntry>();
        public Func<int, string> MapName { get; init; } = n => null;
        /// <summary>The kind of a character or creature (NPC.FLX), -1 when not known.</summary>
        public Func<int, int> KindOf { get; init; } = n => -1;

        const int Timer = 1094, Marker = 1134, Sound = 1255, FogArea = 5269, SunRemover = 5609;
        const int Reveal = 0x0A, Conceal = 0x09;
        const int ScriptLines = 3;

        static string Points(double units) => (units / MapSpace.ObjectUnitsPerPoint).ToString("0.#", CultureInfo.InvariantCulture);
        static string Count(int n, string one, string many = null) => n == 1 ? "1 " + one : $"{n} {many ?? one + "s"}";
        string TypeName(int type) => TypeCatalog.HelperName(type) ?? TypeCatalog.Called(type, Names?[type]) ?? "type " + type;

        /// <summary>The title (what it is) and the lines below it; never null.</summary>
        public (string Title, IReadOnlyList<string> Lines) Of(MapObject o, ObjectFileKind kind)
        {
            var lines = new List<string>();
            if (kind == ObjectFileKind.Fixed)
            {
                lines.Add("Scenery: scripts cannot find, move or change it, and it cannot be picked up.");
                return (Title(o), lines);
            }
            var props = o.Map.PropertiesOf(o);
            var slots = Cutscenes.ScriptSlots(o);
            string first = "Its first script", second = "Its second script";
            bool mute = false;
            switch (o.Type)
            {
                case Spawns.ZoneType or Spawns.DetectorType:
                {
                    var z = Spawns.ZoneOf(o);
                    bool area = props.Any(p => p.Id == PropertySegment.TriggerArea && p.Offset32 != 0);
                    string who = o.Type == Spawns.DetectorType ? "the Avatar" : z.Who switch { 0 => "anything", 3 => $"an object with link {o.Link}", _ => "the Avatar" };
                    bool flagsOnly = o.Type == Spawns.DetectorType && z.Who == 1;       // 0x632EF0
                    lines.Add(flagsOnly ? "An invisible box that sets a story flag while something is inside: 751 for a wizard eye, 752 for the Avatar, 753 for a teleport marker."
                                        : $"An invisible box that runs a script when {who} comes in or goes out.");
                    if (o.Type == Spawns.DetectorType && z.Who > 1) lines[^1] = "An invisible box that does nothing: detector zones know only the first two settings of who sets them off.";
                    mute = o.Type == Spawns.DetectorType && z.Who != 0;
                    lines.Add(area ? $"Size: {Points(z.Width)} × {Points(z.Depth)} points, {Points(z.Height)} high." : "It has no size (Trigger Area), so it never does anything.");
                    (first, second) = ("On coming in", "On going out");
                    if ((o.Flags & 0x4000) != 0) first += " (switched off now)";
                    if ((o.Flags & 0x8000) != 0) second += " (switched off now)";
                    foreach (var l in Links.Where(l => l.Zone == o))
                        lines.Add($"Leads to map {l.DestinationMap}{(MapName(l.DestinationMap) is string m ? " " + m : "")}, link {l.DestinationLink}{(l.Resolved ? "" : ", where nothing is to arrive at")}.");
                    if (o.Type == Spawns.DetectorType && !mute && Shows(slots) && Linked(o).Count is int n and > 0)
                        lines.Add($"It shows {Count(n, "object")} with link {o.Link} while the Avatar is inside, and hides them again.");
                    break;
                }
                case Spawns.SensorType:
                {
                    var (near, far) = Spawns.SensorOf(o);
                    lines.Add("Invisible. It runs a script when the Avatar comes near, and another when the Avatar goes away.");
                    if (((props.Find(p => p.Id == PropertySegment.MiscUsecode1)?.A ?? 0) & 0x1000) == 0) lines.Add("It is off until a script starts it.");
                    (first, second) = ($"Nearer than {Points(near)} points", far > 0 ? $"Farther than {Points(far)} points" : "Never by distance (no outer circle)");
                    break;
                }
                case Timer:
                {
                    var t = props.Find(p => p.Id == 0x3F);
                    lines.Add("Invisible. It waits, then runs a script.");
                    if (t == null) { lines.Add("It has no time (property Timer)."); break; }
                    double all = t.B / 100.0, pause = all * (t.A >> 4 & 15) / 10;
                    string S(double s) => s.ToString("0.##", CultureInfo.InvariantCulture) + " s";
                    lines.Add(((t.A & 2) != 0 ? "Starts when a script starts it" : "Starts by itself each time this part of the map is loaded, if it is not running already") + ((t.A & 1) != 0 ? ", and begins again each time it ends." : ", and runs through once."));
                    (first, second) = pause > 0 ? ($"After {S(pause)}", $"After {S(all)}") : ($"After {S(all)}", "Its second script");
                    break;
                }
                case Marker:
                    lines.Add($"An invisible place that scripts, map links and characters find by its link number, {o.Link}. Map links to this map with that number arrive here.");
                    if (Highways?.Points.Any(p => p.Id == o.Link && HighwayPlaces.StandsOn(o, p)) == true)
                        lines.Add($"It is point {o.Link} of the highways that characters walk along.");
                    break;
                case Sound:
                {
                    lines.Add("Invisible. A sound comes from here.");
                    int? P(int id) => props.Find(p => p.Id == id)?.A;
                    if (P(0x92) is int sample) lines.Add(sample == 0 ? "It has no sound." : $"Sound {sample - 1}{(P(0x90) is int a && P(0x91) is int b ? $", range {a} to {b}" : "")}.");
                    break;
                }
                case CameraPoint.Type:
                {
                    lines.Add("Invisible. Scripts send the camera to look at this place.");
                    if (props.Find(p => p.Id == PropertySegment.MiscUsecode1)?.A is int d) lines.Add($"The camera stands {Points(d)} points away.");
                    var used = Scenes.Where(s => s.Path.Shots.Any(x => x.Point.Object == o)).ToList();
                    lines.Add(used.Count == 0 ? "No scene uses it." : $"Used by {(used.Count == 1 ? "scene" : "scenes")} {string.Join(", ", used.Take(3).Select(s => $"#{s.Number} ({s.Label ?? s.About})"))}{(used.Count > 3 ? $" and {used.Count - 3} more" : "")}.");
                    break;
                }
                case Spawns.GeneratorType:
                {
                    var g = Spawns.GeneratorOf(o);
                    if (g.Creature == 0) { lines.Add("Invisible. It has no creature type, so it makes nothing."); break; }
                    lines.Add($"Invisible. It makes a creature: {TypeName(g.Creature)} (type {g.Creature}).");
                    lines.Add($"Chance {g.Chance} % each time this part of the map is loaded, while {(g.Most == 1 ? "none of its kind is near" : $"fewer than {g.Most} of its kind are near")}."
                              + (g.Link != 0 ? $" The creature gets link {g.Link}." : ""));
                    if ((o.Flags & 0x4000) != 0) lines.Add("It is switched off now (flag 0x4000).");
                    break;
                }
                case FogArea:
                {
                    var fog = props.Find(p => p.Id == 0x62);
                    lines.Add(fog == null ? "Invisible. It colours and thickens the fog around it."
                        : $"Invisible. It colours and thickens the fog while the camera is within {((fog.A & 0x7FFF) / 2.0).ToString("0.#", CultureInfo.InvariantCulture)} points, most in the middle ({fog.B & 0xFF} %).");
                    if ((o.Flags & 0x4000) != 0) lines.Add("It is switched off now (flag 0x4000).");
                    break;
                }
                case SunRemover:
                    int dark = props.Find(p => p.Id == 0x52)?.A ?? 1000;
                    lines.Add($"Invisible. It keeps daylight out: none within {Points(dark / 2)} points of it, all again from {Points(dark)} points on. Only the nearest one counts.");
                    break;
                default:
                    if (o.Type <= TypeCatalog.LastCreature) {
                        lines.Add("A character or creature.");
                        if ((o.Flags & 0x4000) != 0 && Held(KindOf(o.Type)) is string held) lines.Add(held + " (flag 0x4000).");
                    }
                    else if (Types != null) lines.Add(Kind(o));
                    break;
            }

            var starts = Scenes.Where(s => s.Path.Starter == o).ToList();
            if (starts.Count > 0) lines.Add($"Starts {(starts.Count == 1 ? "scene" : "scenes")} {string.Join(", ", starts.Select(s => $"#{s.Number} ({s.Label ?? s.About})"))}, in the section Scenes.");

            if ((o.Flags & StandingGround.AbsentFlags) == StandingGround.AbsentFlags)
            {
                bool detector = Nonfixed?.Objects.Any(z => !z.Removed && z.Type == Spawns.DetectorType && o.Link != 0 && z.Link == o.Link) == true;
                lines.Add(detector ? $"Hidden in the game until the Avatar enters the building (detector zone with link {o.Link})." : "Hidden in the game until a script shows it.");
            }
            else if ((o.Flags & 0x40000) != 0 && TypeCatalog.HelperName(o.Type) == null)
                lines.Add("It is not drawn, and scripts cannot show it: flag 0x100 is missing (tick Hidden until shown).");
            var inside = o.Map.ContentsOf(o);
            if (inside.Count > 0)
                lines.Add($"Holds {string.Join(", ", inside.Take(4).Select(i => TypeName(i.Type)))}{(inside.Count > 4 ? $" and {inside.Count - 4} more" : "")}.");
            if (o.Type >= 0x200 && o.Link == 0 && slots.Any(s => s > 0))
            {
                lines.Add("Its scripts never run: its link number is 0.");
                mute = true;
            }
            if (!mute)
                for (int k = 0; k < 4; k++)
                    if (slots[k] > 0) lines.Add($"{(k == 0 ? first : k == 1 ? second : k == 2 ? "Script SF1" : "Script SF2")}, script {slots[k]}: {Says(slots[k])}");
            if (o.Link != 0 && o.Type != Marker && Linked(o) is { Count: > 0 } same)
                {
                var kinds = same.GroupBy(x => TypeName(x.Type)).OrderByDescending(g => g.Count()).ToList();
                lines.Add($"With the same link number, {o.Link}, within {Points(TriggerOp.DefaultRange)} points: "
                          + string.Join(", ", kinds.Take(4).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} × {g.Key}")) + (kinds.Count > 4 ? " and others." : "."));
            }
            return (Title(o), lines);
        }

        /// <summary>What flag 0x4000 does to a creature of a kind (docs/mechanics/enemy-ai.md).</summary>
        static string Held(int kind) => kind switch
        {
            38 or 39 or 56 => "It holds its place",
            6 or 7 => "It stays quiet until it has an enemy",
            10 => "It sits on the ground",
            62 => "It can be shut down, for the seconds in its property 0x75",
            _ => null,
        };

        string Title(MapObject o)
        {
            string n = TypeName(o.Type);
            return char.ToUpperInvariant(n[0]) + n[1..];
        }

        string Kind(MapObject o) => TypeCatalog.Of(o.Type, Names?[o.Type], Types[o.Type]) switch
        {
            TypeCategory.Containers => "Something that can hold things.",
            TypeCategory.Doors => "A door or gate.",
            TypeCategory.Switches => "A switch or machine.",
            TypeCategory.Reading => "Something to read.",
            TypeCategory.Food => "Food or drink.",
            TypeCategory.Lights => "A light or fire.",
            TypeCategory.Unnamed => "The game has no name for its type.",
            TypeCategory.Items => "Something to pick up.",
            TypeCategory.Named => "Part of the scenery.",
            var c => TypeCatalog.NameOf(c) + ".",
        };

        /// <summary>What has its link number as far away as a script reaches unless it says otherwise; the numbers are used again elsewhere on a map.</summary>
        List<MapObject> Linked(MapObject o) => Nonfixed?.Objects.Where(x => !x.Removed && x != o && x.Link == o.Link
            && Math.Abs(x.MapX - o.MapX) <= TriggerOp.DefaultRange && Math.Abs(x.MapY - o.MapY) <= TriggerOp.DefaultRange).ToList() ?? new();

        bool Shows(int[] slots) => Scripts != null && Scripts[slots[0]].Any(p => p.Command == Reveal) && Scripts[slots[1]].Any(p => p.Command == Conceal);

        /// <summary>The first statements of a script in the trigger language, on one line.</summary>
        string Says(int slot)
        {
            if (Scripts == null || !Scripts.IsUsed(slot)) return "empty";
            var all = TriggerPrinter.Print(Scripts[slot], Words, slot).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (all.Length == 0) return "empty";
            // without the notes in brackets on fields that do nothing
            string said = string.Join("; ", all.Take(ScriptLines).Select(l => Regex.Replace(l, @"\s*\[[^\]]*\]$", "")));
            return (said.Length > 150 ? said[..150] + "…" : said) + (all.Length > ScriptLines ? $" … ({all.Length} lines)" : "");
        }
    }
}
