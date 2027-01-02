using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;

namespace U9Editor.Core
{
    // Machines: lifts, things that slide, stones that come and go, shooters, traps and fountains.
    public static partial class SetUps
    {
        const int Lift = 2032, Marker = 1134, Timer = 1094, PressurePlate = 0x6BB;
        const int TimerProperty = 0x3F;
        // a flag that means nothing to the game: its own scripts keep "it is at the other end" in it
        const string Gone = "FLAG_20000";

        static void NeedScripts(MapEditor ed)
        {
            if (ed.Scripts == null || ed.Nonfixed == null || ed.Types == null) throw new InvalidOperationException("This map has no nonfixed object file, or the game no TRIGGERS.FLX or TYPES.DAT.");
        }

        static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        static int Script(MapEditor ed, string text)
        {
            var r = TriggerCompiler.Compile(text, TriggerNames.Build(null, ed.Types));
            if (!r.Ok) throw new InvalidOperationException("The script was not accepted: " + r.Diagnostics.First(d => !d.Warning));
            return ed.NewScript(r.Ops);
        }

        static SceneObject Helper(MapEditor ed, int type, Vector3 at, int link)
        {
            var o = ed.Place(ObjectFileKind.Nonfixed, type, (int)at.X, (int)at.Y, (int)at.Z);
            ed.Rotate(o, Quaternion.Identity);
            ed.SetObjectLink(o, link);
            return o;
        }

        /// <summary>A zone that runs one script when the Avatar comes in and another when they leave.</summary>
        static SceneObject Zone(MapEditor ed, Vector3 floor, float width, float height, int link, int comes, int leaves)
        {
            var record = ed.TemplateFor(ObjectFileKind.Nonfixed, Spawns.DetectorType) ?? throw new InvalidOperationException("The game has no detector zone to copy.");
            if (width > 255 * 63) throw new InvalidOperationException("That is too large for one zone.");
            var zone = ed.AddNonfixed(MapEditor.Awake(record), "new detector zone", (int)floor.X, (int)floor.Y, (int)floor.Z - 32);
            ed.Rotate(zone, Quaternion.Identity);
            ed.SetObjectLink(zone, link);
            uint area = MapEditor.ZoneArea((int)width, (int)width, (int)height, 0);
            ed.PutProperty(zone, PropertySegment.TriggerArea, (int)(area & 0xFFFF), (int)(area >> 16));
            ed.PutProperty(zone, PropertySegment.OoTrigger, comes, leaves);
            return zone;
        }

        static bool HasScript(MapEditor ed, SceneObject o) => ed.Nonfixed.PropertiesOf(o.Source).Any(p => p.Id == PropertySegment.OoTrigger && (p.A > 0 || p.B > 0));

        /// <summary>Levers, buttons and plates run one script at every use, which keeps itself which way is next: so several can work the same thing.</summary>
        static void Work(MapEditor ed, IReadOnlyList<SceneObject> levers, int slot, int link)
        {
            foreach (var l in levers)
            {
                if (l.Source.Link == 0) ed.SetObjectLink(l, link);          // with link number 0 the game never runs its script
                ed.PutProperty(l, PropertySegment.OoTrigger, slot, ed.Types[l.Source.Type].Usecode is ButtonClass or PressurePlate ? 0 : slot);
            }
        }

        static Vector3 PlaceOf(SceneObject o) => new(o.Source.MapX, o.Source.MapY, o.Source.Z);

        static float Apart(IEnumerable<Vector3> from, IEnumerable<Vector3> places) =>
            from.SelectMany(l => places.Select(p => MathF.Max(MathF.Abs(p.X - l.X), MathF.Abs(p.Y - l.Y)))).DefaultIfEmpty(0).Max();

        /// <summary>
        /// The range a script needs, in object units. A script looks ten points each way of what runs it unless it says otherwise. So: every place
        /// one of its objects is at or goes to, from every object that runs it, and that one may move too.
        /// </summary>
        static int Reach(IEnumerable<Vector3> from, IEnumerable<Vector3> places) => Math.Clamp((int)Apart(from, places) + 256, TriggerOp.DefaultRange, 0x7FFF);

        static TriggerOp RangeOp(int units) => new(0x1000 | TriggerOp.Range, 0, (ushort)(0x8000 | units));

        /// <summary><see cref="Reach"/> for levers, which may not be too far away.</summary>
        static int Look(IEnumerable<SceneObject> levers, IEnumerable<Vector3> places)
        {
            var at = levers.Select(PlaceOf).ToList();
            var all = places.ToList();
            if (Apart(at, all) > FarthestLever) throw new InvalidOperationException("The lever is too far away: leave at most 40 points between them.");
            return Reach(at, all);
        }

        /// <summary>Things further from the Avatar than this may be asleep and not hear a script.</summary>
        const int FarthestLever = 40 * 128;

        /// <summary>So many free link numbers in a row that a command can name as the place to go to: it has room for eight bits.</summary>
        static int[] PlaceLinks(MapEditor ed, int n, IEnumerable<int> taken)
        {
            var used = ed.Nonfixed.Objects.Where(o => !o.Removed).Select(o => o.Link).Concat(taken).ToHashSet();
            for (int l = 255 - n; l > 1; l--)
                if (Enumerable.Range(l - 1, n + 2).All(x => !used.Contains(x))) return Enumerable.Range(l, n).ToArray();
            throw new InvalidOperationException("No link numbers up to 255 are free on this map, and a place to slide to needs one.");
        }

        static void Free(MapEditor ed, IReadOnlyList<SceneObject> levers)
        {
            if (levers.Any(l => HasScript(ed, l))) throw new InvalidOperationException(levers.Count == 1 ? "This lever runs a script already." : "One of these levers runs a script already.");
        }

        public enum LiftStarts { SteppedOn, ByLever, ByItself }

        /// <summary>A lift between two places. It goes to the other end when someone steps on it, as the game's own do, or at each use of a lever; or it never rests.</summary>
        /// <param name="speed">In object units a second; the game's own go 70.</param>
        public static string LiftBetween(MapEditor ed, Vector3 from, Vector3 to, LiftStarts starts, IReadOnlyList<SceneObject> levers, int speed)
        {
            NeedScripts(ed);
            if (starts != LiftStarts.ByLever) levers = Array.Empty<SceneObject>();
            else if (levers.Count == 0) throw new InvalidOperationException("Select a lever, a button or a pressure plate too.");
            Free(ed, levers);
            float way = Vector3.Distance(from, to);
            if (way < 64) throw new InvalidOperationException("The two places are too close together.");
            if (way > 3800) throw new InvalidOperationException("The two places are too far apart: the game looks for the other end within 30 points.");
            int tens = Math.Clamp((int)Math.Round(speed / 10.0), 1, 15);
            // as the game's own: the lift has the number of its first marker. The track goes on to every marker whose link is the next
            // number, so something that is no marker takes the one after the last
            var l = ed.FreeLinks(3);
            if (l[1] != l[0] + 1 || l[2] != l[0] + 2) throw new InvalidOperationException("This map has no three free link numbers in a row, which a lift needs.");
            // the lift runs its script itself, and from either end; its marks stay where they are
            int look = Math.Max(Look(levers, new[] { from, to }), Reach(new[] { from, to }, new[] { from, to }));
            return ed.AsOne("a lift", () =>
            {
                var up = new Vector3(0, 0, 2);          // clear of the ground, which would hold it
                Helper(ed, Marker, from + up, l[0]);
                Helper(ed, Marker, to + up, l[1]);
                var lift = Helper(ed, Lift, from + up, l[0]);
                Helper(ed, Timer, to + up, l[2]);
                ed.SetFlags(new[] { lift }, 0x34000, false);
                if (starts == LiftStarts.ByItself)
                {
                    ed.SetFlags(new[] { lift }, 0x4000, true);
                    return "Done: the lift goes back and forth by itself.";
                }
                int slot = Script(ed, $"""
                    range = {look}u
                    link = {l[0]}
                    if (any(class == {Marker}, link).has_any_flags({Gone})) goto back
                    each(class == {Lift}, link).activate({0x107 | tens << 4})
                    each(class == {Marker}, link).set_flags({Gone})
                    end
                    back:
                    each(class == {Lift}, link).activate({0x207 | tens << 4})
                    each(class == {Marker}, link).clear_flags({Gone})
                    """);
                if (starts == LiftStarts.SteppedOn) ed.PutProperty(lift, PropertySegment.OoTrigger, slot, 0);
                else Work(ed, levers, slot, l[2]);
                return starts == LiftStarts.SteppedOn ? "Done: the lift goes to the other end when someone steps on it." : $"Done: each use of the {(levers.Count == 1 ? "lever" : "levers")} sends the lift to the other end.";
            });
        }

        /// <summary>Whether scripts could move, show and hide it, as it is or made again as a loose thing: not people, helpers, or what has a link number already.</summary>
        public static bool CanWork(SceneObject o) => o.Source.Type >= 0x200 && TypeCatalog.HelperName(o.Source.Type) == null && (o.Kind == ObjectFileKind.Fixed || o.Source.Link == 0);

        /// <summary>Scripts reach no scenery: inside an edit, puts the same thing in its place as one they can reach.</summary>
        static List<SceneObject> Loose(MapEditor ed, IReadOnlyList<SceneObject> things) => things.Select(t =>
        {
            if (t.Kind == ObjectFileKind.Nonfixed) return t;
            var o = t.Source;
            var scale = o.Map.ScaleOf(o);
            var (turn, solid) = (o.Rotation, (o.Flags & 2) != 0);
            var n = ed.Place(ObjectFileKind.Nonfixed, o.Type, o.MapX, o.MapY, o.Z);
            ed.Rotate(n, turn);
            ed.SetFlags(new[] { n }, 2, solid);
            foreach (var (id, percent) in new[] { (0x49, scale.X), (0x4A, scale.Y), (0x4B, scale.Z) }) if (percent != 100) ed.PutProperty(n, id, percent, 0);
            ed.Remove(t);
            return n;
        }).ToList();

        /// <summary>The most things one set-up moves: each needs its own line in the script.</summary>
        public const int MostSliding = 12;

        /// <summary>Things of any size slide to another place at one use of a lever, and back at the next.</summary>
        public static string Slide(MapEditor ed, IReadOnlyList<SceneObject> things, IReadOnlyList<SceneObject> levers, Vector3 by, double seconds)
        {
            NeedScripts(ed);
            Free(ed, levers);
            if (levers.Count == 0) throw new InvalidOperationException("Select a lever, a button or a pressure plate too.");
            if (things.Count == 0) throw new InvalidOperationException("Select what is to move.");
            if (things.Count > MostSliding) throw new InvalidOperationException($"At most {MostSliding} things at once.");
            if (things.Any(t => !CanWork(t))) throw new InvalidOperationException("One of these is a person, or has a link number already, so something else may use it.");
            if (by.Length() < 16) throw new InvalidOperationException("Pick a place further off.");
            if (MathF.Max(MathF.Abs(by.X), MathF.Abs(by.Y)) > 1270) throw new InvalidOperationException("That is too far: the game looks for the place within ten points.");
            int n = things.Count, look = Look(levers, things.Select(PlaceOf).Concat(things.Select(t => PlaceOf(t) + by)));
            string time = (Math.Clamp(Math.Round(seconds * 2), 1, 31) / 2).ToString(CultureInfo.InvariantCulture);
            var l = ed.FreeLinks(n + 1);
            var place = PlaceLinks(ed, 2 * n, l);          // where each starts, then where each goes
            return ed.AsOne("a thing that slides", () =>
            {
                things = Loose(ed, things);
                for (int i = 0; i < n; i++)
                {
                    var o = things[i].Source;
                    var at = new Vector3(o.MapX, o.MapY, o.Z);
                    Helper(ed, Marker, at, place[i]);
                    Helper(ed, Marker, at + by, place[n + i]);
                    ed.SetObjectLink(things[i], l[i]);
                }
                // remembers which way is next
                Helper(ed, Marker, new Vector3(things[0].Source.MapX, things[0].Source.MapY, things[0].Source.Z), l[n]);
                string Way(int to) => string.Concat(things.Select((t, i) => $"link = {l[i]}\neach(class == {ed.Types[t.Source.Type].Usecode}, link).glide_to({place[to * n + i]}, {time}s, THROUGH)\n"));
                int slot = Script(ed, $"""
                    range = {look}u
                    link = {l[n]}
                    if (any(class == {Marker}, link).has_any_flags({Gone})) goto back
                    each(class == {Marker}, link).set_flags({Gone})
                    {Way(1)}end
                    back:
                    each(class == {Marker}, link).clear_flags({Gone})
                    {Way(0)}
                    """);
                Work(ed, levers, slot, l[n]);
                return $"Done: {(n == 1 ? "it moves" : $"{n} things move")} there at the first use, and back at the next.";
            });
        }

        /// <summary>Things that come and go by themselves: one half shows while the other is away, or all together.</summary>
        /// <param name="seconds">How long each turn lasts, the fading included.</param>
        public static string ComeAndGo(MapEditor ed, IReadOnlyList<SceneObject> things, bool inTurn, double seconds)
        {
            NeedScripts(ed);
            if (things.Count == 0) throw new InvalidOperationException("Select what is to come and go.");
            if (things.Any(t => !CanWork(t))) throw new InvalidOperationException("One of these is a person, or has a link number already: it cannot come and go.");
            if (inTurn && things.Count < 2) throw new InvalidOperationException("It takes two things at least to take turns.");
            // along the longer way, so that every second one is away
            float wide = things.Max(t => t.Source.MapX) - things.Min(t => t.Source.MapX), deep = things.Max(t => t.Source.MapY) - things.Min(t => t.Source.MapY);
            var row = things.OrderBy(t => wide >= deep ? t.Source.MapX : t.Source.MapY).ToList();
            var middle = new Vector3((float)row.Average(t => t.Source.MapX), (float)row.Average(t => t.Source.MapY), row.Max(t => t.Source.Z) + 128);
            int look = Math.Max(TriggerOp.DefaultRange, (int)MathF.Max(wide, deep) + 256);
            if (look > FarthestLever) throw new InvalidOperationException("These are too far apart: at most 38 points.");
            int ticks = (int)Math.Clamp(Math.Round(seconds * 200), 600, 60000);       // a round is two turns
            var l = ed.FreeLinks(2);
            return ed.AsOne("things that come and go", () =>
            {
                row = Loose(ed, row);
                for (int i = 0; i < row.Count; i++) ed.SetObjectLink(row[i], l[inTurn ? i % 2 : 0]);
                string Turn(int shown) => $"range = {look}u\n" + string.Concat(Enumerable.Range(0, inTurn ? 2 : 1).Select(i => $"link = {l[i]}\neach(class == any, link).{(i == shown ? "reveal(FADE_2S | ANYWAY)" : "conceal(FADE_2S)")}\n"));
                // the timer shares no number with them, or it would hide itself
                Ticking(ed, middle, ed.FreeLinks(1)[0], 0x51, ticks, Script(ed, Turn(inTurn ? 0 : 1)), Script(ed, Turn(inTurn ? 1 : 0)));
                return inTurn ? $"Done: {(row.Count + 1) / 2} and {row.Count / 2} of them in turn." : $"Done: {(row.Count == 1 ? "it comes and goes" : $"{row.Count} come and go together")}.";
            });
        }

        // options: 1 again and again, 2 waits for a script to start it, 0x50 its first script runs halfway and its second at the end
        static SceneObject Ticking(MapEditor ed, Vector3 at, int link, int options, int ticks, int first, int second)
        {
            var t = Helper(ed, Timer, at, link);
            ed.PutProperty(t, TimerProperty, options, ticks);
            ed.PutProperty(t, PropertySegment.OoTrigger, first, second);
            return t;
        }

        /// <summary>Runs a script again and again while the Avatar is in a zone; the first time at once when <paramref name="now"/>.</summary>
        static void WhileInside(MapEditor ed, Vector3 floor, float width, float height, Vector3 from, double seconds, string script, bool now)
        {
            // from the zone and from the timer to each other, and to the Avatar at the zone's edges
            var edge = new Vector3(width / 2, width / 2, 0);
            int look = Reach(new[] { from, floor }, new[] { from, floor - edge, floor + edge });
            var l = ed.FreeLinks(2);
            int does = Script(ed, $"range = {look}u\n" + script);
            Ticking(ed, from, l[0], 3, (int)Math.Clamp(Math.Round(seconds * 100), 20, 60000), does, 0);
            Zone(ed, floor, width, height, l[1], Script(ed, $"range = {look}u\nlink = {l[0]}\neach(class == {Timer}, link).activate(0x8000)\n" + (now ? script : "")),
                 Script(ed, $"range = {look}u\nlink = {l[0]}\neach(class == {Timer}, link).activate(0)"));
        }

        /// <summary>Shoots at the Avatar, or straight at the middle of the place, as long as they are in it.</summary>
        public static string Shooter(MapEditor ed, Vector3 from, Vector3 at, float width, bool arrows, bool aims, double seconds)
        {
            NeedScripts(ed);
            var way = at + new Vector3(0, 0, 100) - from;
            if (MathF.Max(MathF.Abs(way.X), MathF.Abs(way.Y)) + width / 2 > 16 * 128) throw new InvalidOperationException("That is too far to shoot: at most 16 points to the far side of the place.");
            if (way.Length() < 128) throw new InvalidOperationException("The two places are too close together.");
            return ed.AsOne("something that shoots", () =>
            {
                // straight ahead is toward a marker in the middle of the place
                int mark = aims ? 0 : ed.FreeLinks(3)[2];
                if (!aims) Helper(ed, Marker, at + new Vector3(0, 0, 70), mark);
                string aim = aims ? "aim: AVATAR, class == 0" : $"aim: NEAREST, class == {Marker}, link";
                WhileInside(ed, at, width, 384, from, seconds, (aims ? "" : $"link = {mark}\n") + $"fire_missile({(arrows ? "ARROW" : "FIREBALL")}, {aim})\n", now: false);
                return $"Done: {(arrows ? "arrows" : "fireballs")} while the Avatar is in the place.";
            });
        }

        public static readonly (string Name, string Kind)[] Hurts = { ("Blades", "SLASH"), ("Fire", "FIRE"), ("Cold", "COLD"), ("Lightning", "LIGHTNING"), ("Magic", "MAGIC") };

        /// <summary>A place that hurts: at once, and again as long as the Avatar stays.</summary>
        public static string Trap(MapEditor ed, Vector3 at, float width, string kind, int damage, double seconds)
        {
            NeedScripts(ed);
            return ed.AsOne("a place that hurts", () =>
            {
                WhileInside(ed, at, width, 192, at + new Vector3(0, 0, 64), seconds, $"each(class == 0).damage({Math.Clamp(damage, 1, 255)}, {kind}, NO_ATTACKER)\n", now: true);
                return "Done: it hurts on coming in, and again as long as the Avatar stays.";
            });
        }

        public static readonly (string Name, uint Bits)[] Waters = { ("Health: a fifth of the whole", 0x4000), ("Mana: a fifth of the whole", 0x14000), ("Poison", 0xC000) };
        public static readonly (string Name, int Type)[] Fountains = { ("Round", 0x745), ("Round, the other kind", 0xC78), ("Against a wall", 0x755) };

        /// <summary>A fountain to drink from.</summary>
        public static string Fountain(MapEditor ed, Vector3 at, int type, uint water)
        {
            NeedScripts(ed);
            return ed.AsOne("a fountain", () =>
            {
                var o = ed.Place(ObjectFileKind.Nonfixed, type, (int)at.X, (int)at.Y, (int)at.Z);
                ed.SetFlags(new[] { o }, 0x1C000 & ~water, false);
                ed.SetFlags(new[] { o }, water, true);
                return "Done: the Avatar drinks from it by using it.";
            });
        }
    }
}
