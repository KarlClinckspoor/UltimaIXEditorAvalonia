using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>A script of one object names another: it does something to it, or only looks at it.</summary>
    /// <param name="OnlyLooks">Every command that reaches it is a test.</param>
    public sealed record ScriptLink(MapObject From, MapObject To, bool OnlyLooks);

    /// <summary>
    /// Which objects of a map the scripts of which others reach. Every way through a script is followed, whatever its tests say; objects that
    /// are hidden at the start count too, as another script may show them. Things are where the map has them, and the Avatar is left out.
    /// </summary>
    public sealed class ScriptLinks
    {
        const int Marker = 1134, MarkerReach = 0x500, MissileReach = 0x800, MostSteps = 4000;
        static readonly HashSet<int> tests = new() { 0x15, 0x1A, 0x29, 0x2D, 0x3B, 0x45, 0x46, 0x47, 0x48, 0x4F, 0x5A };
        // what the interpreter does itself, without going to any object
        static readonly HashSet<int> alone = new() { 0x00, 0x0D, 0x0E, 0x13, 0x14, 0x16, 0x2F, 0x33, 0x34, 0x35, 0x36, 0x37, 0x3A, 0x3E, 0x3F, 0x4B, 0x4C, 0x4D, 0x52, 0x53, 0x58, 0x5B, 0x5C, 0x5E, 0x5F, 0x60, 0x61, 0x62, 0x63, 0x64 };

        readonly SceneWorld world;
        readonly Dictionary<MapObject, Vector3> places = new();
        readonly Dictionary<int, List<MapObject>> byClass = new(), byLink = new(), byPlace = new();
        readonly Dictionary<MapObject, SortedSet<int>> maps = new();
        readonly Dictionary<MapObject, List<ScriptLink>> from = new(), to = new();

        public ScriptLinks(SceneWorld world)
        {
            this.world = world;
            static void Put<K>(Dictionary<K, List<MapObject>> d, K key, MapObject o) { if (!d.TryGetValue(key, out var l)) d[key] = l = new(); l.Add(o); }
            foreach (var s in world.Starts)
            {
                places[s.Object] = s.Position;
                Put(byClass, world.ClassOf(s.Object.Type), s.Object);
                Put(byLink, s.Object.Link, s.Object);
            }
            foreach (var s in world.Starts)
            {
                var found = new Dictionary<MapObject, bool>();
                foreach (int slot in s.Slots.Where(n => n > 0 && world.Scripts.IsUsed(n)).Distinct()) Follow(s.Object, world.Scripts[slot], found);
                foreach (var (o, looks) in found)
                {
                    var l = new ScriptLink(s.Object, o, looks);
                    (from.TryGetValue(s.Object, out var a) ? a : from[s.Object] = new()).Add(l);
                    (to.TryGetValue(o, out var b) ? b : to[o] = new()).Add(l);
                }
            }
        }

        static readonly IReadOnlyList<ScriptLink> none = Array.Empty<ScriptLink>();
        /// <summary>What an object's own scripts reach.</summary>
        public IReadOnlyList<ScriptLink> Of(MapObject o) => from.TryGetValue(o, out var l) ? l : none;
        /// <summary>The other maps its scripts send the Avatar to.</summary>
        public IReadOnlyCollection<int> MapsOf(MapObject o) => maps.TryGetValue(o, out var m) ? m : Array.Empty<int>();
        /// <summary>Whose scripts reach an object.</summary>
        public IReadOnlyList<ScriptLink> To(MapObject o) => to.TryGetValue(o, out var l) ? l : none;
        /// <summary>Where an object is, in object units; characters where a new game puts them.</summary>
        public Vector3 PlaceOf(MapObject o) => places[o];
        /// <summary>The record of a character of this map, null when they are not here.</summary>
        public MapObject Character(int npc) => places.Keys.FirstOrDefault(o => o.Type == npc && o.Map != world.Objects);

        /// <summary>The game never runs the scripts of a thing with link number 0 (0x54F8AB).</summary>
        public static bool NeverRuns(MapObject o) => o.Link == 0 && o.Type >= 0x200;

        static IEnumerable<MapObject> At(Dictionary<int, List<MapObject>> d, int key) => d.TryGetValue(key, out var l) ? l : Enumerable.Empty<MapObject>();

        bool Near(MapObject a, MapObject b, int range) => Math.Abs(places[a].X - places[b].X) <= range && Math.Abs(places[a].Y - places[b].Y) <= range;

        List<MapObject> Targets(MapObject owner, TriggerOp op, int link, int range)
        {
            int? wanted = op.UsesLink ? link + op.LinkOffset : null;
            if (op.Command == TriggerOp.Activate && op.TargetType == CameraPoint.Type)
                return Cutscenes.Target(world.Points, owner, wanted, range) is { } p && places.ContainsKey(p.Object) ? new() { p.Object } : new();
            if (op.TargetType == TriggerOp.AnyType) return wanted is int l ? At(byLink, l).Where(o => Near(o, owner, range)).ToList() : new();
            return At(byClass, op.TargetType).Where(o => (wanted == null || o.Link == wanted) && Near(o, owner, range)).ToList();
        }

        MapObject MarkerAt(MapObject near, int link, int reach = MarkerReach) =>
            At(byLink, link).Where(m => world.ClassOf(m.Type) == Marker && Near(m, near, reach)).MinBy(m => (int)places[m].Y / 1024 * 1000 + (int)places[m].X / 1024);

        void Follow(MapObject owner, TriggerOp[] ops, Dictionary<MapObject, bool> found)
        {
            void Add(MapObject o, bool looks = false)
            {
                if (o == null || o == owner) return;
                found[o] = looks && (!found.TryGetValue(o, out bool before) || before);
            }
            int LabelAt(int label) => label == 0 ? -1 : Array.FindIndex(ops, o => o.Command == 0x16 && o.B == label);

            var ways = new Stack<(int At, int Link, int Range, List<MapObject> Picked)>();
            var seen = new HashSet<(int, int, int, bool)>();
            ways.Push((0, owner.Link, TriggerOp.DefaultRange, null));
            for (int steps = 0; ways.Count > 0 && steps < MostSteps; steps++)
            {
                var (i, link, range, picked) = ways.Pop();
                if (i >= ops.Length || ops[i].Command == TriggerOp.End || !seen.Add((i, link, range, picked != null))) continue;
                var op = ops[i];
                int b = op.B;
                void Go(int at, List<MapObject> with = null) => ways.Push((at, link, range, with));
                void Label(int label) { if (LabelAt(label) is >= 0 and var at) Go(at); }
                switch (op.Command)
                {
                    case TriggerOp.SetLink: link = b; Go(i + 1, picked); continue;
                    case TriggerOp.AddLink: link += b < 0x8000 ? b : -(b & 0x7FFF); Go(i + 1, picked); continue;
                    case TriggerOp.Range: range = op.RangeUnits; Go(i + 1, picked); continue;
                    case 0x17: Label(b); continue;
                    case 0x21:
                        var gathered = b is >= 1 and <= 1023 ? Targets(owner, op, link, range) : null;
                        foreach (var o in gathered ?? new()) Add(o, looks: true);       // what is done to them is the next command's
                        Go(i + 1, gathered);
                        continue;
                    case TriggerOp.ChangeMap:
                        if ((b & 0xFF) == 0 || (b & 0xFF) == world.Map) Add(At(byLink, link + op.LinkOffset).FirstOrDefault(m => world.ClassOf(m.Type) == Marker));
                        else (maps.TryGetValue(owner, out var to) ? to : maps[owner] = new()).Add(b & 0xFF);
                        Go(i + 1);              // it goes on when there is no such marker
                        continue;
                    case 0x31: Add(Character(op.A & 0x1FFF)); Go(i + 1, picked); continue;
                    case 0x2A:
                        if ((b & 0x600) == 0x200) Add(Targets(owner, op, link, MissileReach).MinBy(o => Vector3.DistanceSquared(places[o], places[owner])));
                        Go(i + 1);
                        continue;
                }
                if (!alone.Contains(op.Command))
                {
                    var targets = picked ?? Targets(owner, op, link, range);
                    foreach (var o in targets)
                    {
                        Add(o, tests.Contains(op.Command));
                        AddMarkers(o);
                    }
                    if (targets.Count == 0 && op.TargetType == 0) AddMarkers(owner);      // the Avatar, who is somewhere near

                    void AddMarkers(MapObject o)
                    {
                        switch (op.Command)
                        {
                            case 0x0F: if (SceneEffect.Aims((b & 0x3F) + 1)) Add(MarkerAt(o, o.Link + 1)); break;
                            case 0x1B: Add(MarkerAt(o, b >> 8)); break;
                            case 0x1C: Add(MarkerAt(o, (b >> 4) & 0xFFF)); break;
                            case 0x1E: if ((b & 0xFF) != 0) Add(MarkerAt(o, b & 0xFF)); break;
                            case 0x49: if ((b & 0x40) == 0) Add(MarkerAt(o, (b >> 7) & 0x1FF)); break;
                            case 0x39:
                                var at = o;
                                for (int n = b & 0x7FF; MarkerAt(at, n) is { } m && n < (b & 0x7FF) + 200; n++) { Add(m); at = m; }
                                break;
                        }
                    }
                }
                bool tested = op.Command is 0x0E or 0x3A or 0x4B or 0x53 or 0x58 or 0x5B or 0x61 or 0x64 or 0x2F || tests.Contains(op.Command);
                if (tested)
                    Label(op.Command switch { 0x1A => (b >> 1) & 7, 0x15 or 0x2D or 0x2F => (b >> 5) & 7, 0x4F => (b & 0x8000) != 0 ? 1 : 0, _ => b >> 13 });
                Go(i + 1, alone.Contains(op.Command) && op.Command != 0x16 ? picked : null);
            }
        }
    }
}
