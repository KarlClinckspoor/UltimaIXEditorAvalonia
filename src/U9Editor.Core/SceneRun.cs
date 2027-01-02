using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;

namespace U9Editor.Core
{
    /// <summary>What working out a scene needs to know beside the map and its scripts. All but the maps may be missing.</summary>
    public sealed class SceneWorld
    {
        public ObjectMap Objects { get; init; }
        public int Map { get; init; }
        /// <summary>runtime/nonfixed.0: the object records of the characters the game itself puts on the maps.</summary>
        public ObjectMap Characters { get; init; }
        public TriggerScripts Scripts { get; init; }
        public MapSpace Space { get; init; }
        /// <summary>The usecode class of a type (<see cref="TriggerNames.ClassOf"/>).</summary>
        public Func<int, int> ClassOf { get; init; } = t => t;
        public Func<MapObject, int> ModelOf { get; init; } = o => o.Model;
        /// <summary>The model of a type (for the Avatar and changed types).</summary>
        public Func<int, int> DefaultModel { get; init; } = _ => 0;
        public NpcTable Npcs { get; init; }
        public Func<int, ModelAnimation> Animation { get; init; } = _ => null;
        /// <summary>The schedules of an NPC (static/activity.flx).</summary>
        public Func<int, IReadOnlyList<NpcSchedule>> Schedules { get; init; } = _ => Array.Empty<NpcSchedule>();
        /// <summary>How long a line's voice lasts in seconds; null without one.</summary>
        public Func<int, double?> LineSeconds { get; init; } = _ => null;
        /// <summary>How long a sound of an object lasts, in seconds: the object, its type and the category's name.</summary>
        public Func<MapObject, int, string, double?> SoundSeconds { get; init; } = (_, _, _) => null;
        /// <summary>The ground's height in object units at a place in object units.</summary>
        public Func<int, int, int> Ground { get; init; }
        /// <summary>The same of the water, under the ground too.</summary>
        public Func<int, int, int> Water { get; init; }
        /// <summary>The height and radius of the cylinder a model takes up, in object units.</summary>
        public Func<int, (float Height, float Radius)> ModelBody { get; init; } = _ => (96, 24);

        /// <summary>What is solid along a way, for a body of this radius and height; null when it is not known.</summary>
        public Func<Vector2, Vector2, float, float, StandingGround> Solid { get; init; }

        /// <summary>Where a limb is in its model: model, limb, animation (0: none), its time in ms and whether it repeats.</summary>
        public Func<int, int, int, double, bool, Vector3?> LimbPlace { get; init; } = (_, _, _, _, _) => null;

        /// <summary>What a scene starts from: each object as the map file has it, read once for all scenes of the map.</summary>
        internal sealed record Start(MapObject Object, int Variable, int Translucency, int HitPoints, bool Shown, Vector3 Position, Quaternion Rotation, Vector3 Scale, int Model, int[] Slots);
        Start[] starts;
        CameraPoint[] points;
        internal Start[] Starts { get { lock (this) return starts ??= Objects.Objects.Where(o => !o.Removed).Select(ReadStart).Concat(CharactersHere()).ToArray(); } }

        /// <summary>The characters a new game has on this map; they are not in its own file (<see cref="NpcTable.PlaceOf"/>).</summary>
        IEnumerable<Start> CharactersHere()
        {
            if (Npcs == null || Characters == null) yield break;
            var records = new Dictionary<int, MapObject>();
            foreach (var o in Characters.Objects) records.TryAdd(o.FileOffset - Characters.DataStart, o);
            for (int i = 1; i < Npcs.Count; i++)
                if (Npcs.PlaceOf(i) is { } p && p.Map == Map && records.TryGetValue(p.RecordOffset, out var o) && o.Type == i)
                    yield return ReadStart(o) with { Position = new Vector3(p.MapX, p.MapY, p.Z) };
        }
        internal IReadOnlyList<CameraPoint> Points
        { get { lock (this) return points ??= Objects.Objects.Where(o => !o.Removed && o.Type == CameraPoint.Type).Select(o => new CameraPoint(o, Space)).ToArray(); } }

        Start ReadStart(MapObject o)
        {
            var props = o.Map.PropertiesOf(o);
            int Prop(int id) => props.Find(p => p.Id == id)?.Offset32 is int v ? v : 0;
            var s = o.Map.ScaleOf(o);
            var turn = o.Rotation.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(o.Rotation);
            return new Start(o, Prop(0x3C), o.Type == SceneRun.ForceFieldType ? SceneRun.FieldTranslucency(o.Flags) : (o.Flags & 0x1000) != 0 ? Prop(0x20) : 0, Prop(0x10), (o.Flags & SceneActor.Dormant) != SceneActor.Dormant && !o.Map.IsUnseen(o),
                             SceneRun.GatePlace(o, ClassOf(o.Type), new Vector3(o.MapX, o.MapY, o.Z), turn), turn,
                             new Vector3(s.X, s.Y, s.Z) / 100 * NpcScale(o.Type), ModelOf(o), Cutscenes.ScriptSlots(o));
        }

        internal Vector3 NpcScale(int type)
        {
            if (type >= 0x200 || Npcs == null) return Vector3.One;
            var (x, y, z) = Npcs.ScaleOf(type);
            return new Vector3(x, y, z) / 100;
        }
    }

    /// <summary>
    /// A scene with everything its scripts do, worked out from start to end as u9.exe runs them (docs/trigger-scripts.md):
    /// a script's commands happen at one moment, and what takes time (camera moves, slides, turns, walks, timers) runs
    /// scripts when it is done. The result is a timeline for each object and a list of what is heard.
    /// <para>What depends on the state of a game (story globals, what the Avatar carries, the clock) cannot be known here:
    /// such a test goes the way that leads to the camera moves, else as at the start of a new game. Obstacles are not
    /// looked at: what moves always arrives.</para>
    /// </summary>
    public sealed partial class SceneRun
    {
        const int MarkerClass = 1134, TimerClass = 1094, NearMarker = 0x500, MaxScripts = 3000, Frame = 33, MaxJumps = 50, TimerProperty = 0x3F;
        const double ArrivedWithin = 64, TurnPerSecond = 180;
        /// <summary>How long after its last camera move a scene is followed.</summary>
        public const int Tail = 1000;
        const int LongestMs = 20 * 60 * 1000, MostShots = 400;

        readonly SceneWorld world;
        readonly bool followCamera;
        readonly IReadOnlyList<CameraPoint> points;
        readonly PriorityQueue<Action, (double Ms, int Seq)> queue = new();
        readonly List<SceneActor> asked = new();
        double horizon;
        double now;
        int seq, runs;
        CameraShot current;

        public List<SceneActor> Actors { get; } = new();
        public List<SceneEvent> Events { get; } = new();
        /// <summary>The effects scripts start on objects: fire, sparks, lightning.</summary>
        public List<SceneEffect> Effects { get; } = new();
        /// <summary>How black the screen is, 0 to 1.</summary>
        public SceneTrack<float> Darkness { get; } = new(0);
        public List<CameraShot> Shots { get; } = new();
        /// <summary>What scripts tell characters to do and say, in order; what a schedule makes them do is not among it.</summary>
        public List<SceneAction> Actions { get; } = new();
        /// <summary>Tests whose outcome depends on the game's state, as the scene took them.</summary>
        public int Guesses { get; private set; }
        public SceneActor Avatar { get; private set; }
        /// <summary>The model an object of a type has unless it is given another.</summary>
        public int ModelOfType(int type) => world.DefaultModel(type);
        /// <summary>When the last camera move and the last line are over.</summary>
        public int EndMs => Math.Max(Shots.Count == 0 ? 0 : Shots[^1].EndMs, Lines.Count == 0 ? 0 : Lines.Max(l => l.EndMs));

        /// <summary>How many scripts ran.</summary>
        public int Scripts => runs;

        /// <summary>
        /// Works out a scene. Its camera moves may differ from those <see cref="Cutscenes"/> lists, which follows every way
        /// a script can go and no timers: these are the ones of one real run (<see cref="CameraAgrees"/>: they are the same).
        /// </summary>
        public static SceneRun Of(CameraPath path, SceneWorld world)
        {
            var run = new SceneRun(path, world, followCamera: false);
            if (run.CameraAgrees(path)) return run;
            if (run.Shots.Count > 0) return run;
            // a test this map answers may be answered otherwise when the scene really starts: follow the camera instead
            var other = new SceneRun(path, world, followCamera: true);
            return other.Shots.Count > 0 ? other : run;
        }

        public bool CameraAgrees(CameraPath path) => Shots.Count == path.Shots.Count && Agreement(path) == Shots.Count;
        int Agreement(CameraPath path)
        {
            int n = 0;
            while (n < Shots.Count && n < path.Shots.Count && Shots[n].Point.Object == path.Shots[n].Point.Object && Shots[n].StartMs == path.Shots[n].StartMs) n++;
            return n;
        }

        /// <summary>
        /// Runs one script of an object, whether it moves the camera or not, and follows what it starts for a while: to see how things are
        /// after it (<see cref="AfterScripts"/>).
        /// </summary>
        /// <param name="which">0 and 1: its OO Trigger scripts; 2 and 3: its SF Trigger scripts.</param>
        public static SceneRun Of(MapObject starter, int which, SceneWorld world, int ms) =>
            new(new CameraPath { Starter = starter, StarterScript = which, StarterSlot = Cutscenes.ScriptSlots(starter)[which] }, world, followCamera: false, ms);

        /// <summary>Whether something was still to come when the time was up.</summary>
        public bool GoesOn { get; private set; }

        SceneRun(CameraPath path, SceneWorld world, bool followCamera, int? until = null)
        {
            this.world = world;
            this.followCamera = followCamera;
            horizon = until ?? Math.Min(path.TotalMs, LongestMs) + Tail;
            points = world.Points;
            SceneActor starter = null;
            foreach (var o in world.Starts)
            {
                var a = ActorOf(o);
                Actors.Add(a);
                if (o.Object == path.Starter) starter = a;
                List<SceneActor> cell = byCell.TryGetValue(CellOf(o.Position), out var l) ? l : byCell[CellOf(o.Position)] = new();
                cell.Add(a);
            }
            Avatar = MakeAvatar(path.Starter);
            Actors.Add(Avatar);
            foreach (var a in Actors) if (a.IsNpc) Idle(a);
            foreach (var a in Actors) if (IsShip(a)) Float(a);
            if (starter != null) RunScript(starter, path.StarterScript);
            StartAsked();
            while (runs < MaxScripts && Shots.Count < MostShots && queue.TryDequeue(out var what, out var when) && when.Ms <= horizon)
            {
                now = when.Ms;
                what();
                // a pending activity starts after all that happens in the same moment
                if (!queue.TryPeek(out _, out var next) || next.Ms > now) StartAsked();
            }
            GoesOn = queue.Count > 0;
        }

        // ---- the objects at the start

        static SceneActor ActorOf(SceneWorld.Start o) => new()
        {
            Source = o.Object, Type = o.Object.Type, Link = o.Object.Link, Flags = o.Object.Flags, Variable = o.Variable, Translucency = o.Translucency, Opacity = new(1 - o.Translucency / 255f), HitPoints = o.HitPoints,
            Shown = new(o.Shown), Position = new(o.Position), Rotation = new(o.Rotation), Scale = new(o.Scale), Model = new(o.Model), Slots = o.Slots,
        };

        /// <summary>The Avatar is in no map file: he stands where the scene starts, and is drawn once the scene does something with him.</summary>
        SceneActor MakeAvatar(MapObject starter) => new()
        {
            IsAvatar = true, Shown = new(false), Position = new(new Vector3(starter.MapX, starter.MapY, GroundAt(starter.MapX, starter.MapY) ?? starter.Z)),
            Rotation = new(Quaternion.Identity), Scale = new(world.NpcScale(0)), Model = new(world.DefaultModel(0)),
        };

        int? GroundAt(double x, double y) => world.Ground?.Invoke((int)x, (int)y);

        void At(double ms, Action what) => queue.Enqueue(what, (ms, ++seq));

        // ---- scripts

        void RunScript(SceneActor owner, int which)
        {
            if (owner.Source == null || owner.Gone) return;
            // an object without a link does not run its scripts, unless it is a character (0x54F8AB); a scene that starts so is shown all the same
            if (owner.Link == 0 && !owner.IsNpc && runs > 0) return;
            int slot = owner.Slots[which & 3];
            if (slot <= 0 || !world.Scripts.IsUsed(slot) || deep >= MaxDeep || ++runs > MaxScripts) return;
            deep++;
            try { RunOps(owner, which, slot); } finally { deep--; }
        }

        // scripts can run each other in a ring (run_script), which the game follows without end as well
        const int MaxDeep = 50;
        int deep;

        void RunOps(SceneActor owner, int which, int slot)
        {
            var ops = world.Scripts[slot];
            int link = owner.Link, range = TriggerOp.DefaultRange, options = 1, jumps = 0, place = 0;
            bool once = false;
            List<SceneActor> picked = null;
            for (int i = 0; i < ops.Length; i++)
            {
                var op = ops[place = i];
                int b = op.B, count = 0;
                bool? jump = null;
                int label = b >> 13;
                if (op.Command == TriggerOp.End) break;
                switch (op.Command)
                {
                    case TriggerOp.SetLink: link = b; continue;
                    case 0x12: link += b < 0x8000 ? b : -(b & 0x7FFF); continue;
                    case TriggerOp.Range: range = op.RangeUnits; continue;
                    case 0x13: once = true; continue;
                    case 0x14: options = b; continue;
                    case 0x17: if (!Jump(ops, b, ref i, ref jumps)) goto done; continue;
                    case 0x21:
                        picked = b is >= 1 and <= 1023 ? Targets(owner, op, link, range, options).Take(b).ToList() : null;
                        continue;
                    case 0x2F: jump = Compare(link + op.LinkOffset, b >> 8, b & 7); label = (b >> 5) & 7; break;
                    case 0x33: Hear(SceneEventKind.Sound, null, b & 0x1FFF, extra: b >> 13); continue;
                    case 0x4C: Hear(SceneEventKind.LoopSound, null, b & 0x1FFF, extra: b >> 13); continue;
                    case 0x4D: Hear(SceneEventKind.StopSound, null, b >> 13); continue;
                    case 0x35: Hear(SceneEventKind.Music, null, b & 0xFF, extra: (b >> 8) * 100, link: link); continue;
                    case 0x36: Hear(SceneEventKind.StopMusic, null, 0, extra: b * 100, link: link); continue;
                    case 0x37:
                        Hear(SceneEventKind.Movie, null, b, b < TriggerNames.Movies.Length ? TriggerNames.Movies[b] : null);
                        At(now, () => RunScript(owner, 2));      // its length is not known: it is over at once
                        continue;
                    case 0x3E: Hear(SceneEventKind.Armor, null, b); continue;
                    case 0x31:
                        Note(op.A & 0x1FFF, OfClass(op.A & 0x1FFF).Find(x => x.Type == (op.A & 0x1FFF) && !x.Gone));
                        FollowSchedule(op.A & 0x1FFF, b & 0xFF); continue;
                    case 0x30 when op.TargetType == SceneTalk.Hawkwind:
                        Note(SceneTalk.Hawkwind, owner);
                        if (b != 0) StartTalk(owner, SceneTalk.Hawkwind, b);
                        continue;
                    case 0x63: Fade(b); continue;
                    case TriggerOp.ChangeMap: once = false; goto done;
                    // what only a running game knows
                    case 0x0E: case 0x5B:
                        int value = ((b >> 9) & 7) + (op.Command == 0x5B ? 8 : 0);
                        jump = Guess(ops, i, label, (b & 0x1000) != 0 ? 0 < value : 0 > value);
                        break;
                    case 0x3A: jump = Guess(ops, i, label, (b & 0x1000) != 0 ? 720 < (b & 0xFFF) : 720 > (b & 0xFFF)); break;
                    case 0x4B: case 0x53: case 0x61: jump = Guess(ops, i, label, (b & 0x1000) != 0 && (b & 0xFFF) > 0); break;
                    case 0x58: case 0x64: jump = Guess(ops, i, label, false); break;
                    // done by the interpreter, nothing to show
                    case 0x16: picked = null; continue;
                    case 0x00: case 0x0D: case 0x34: case 0x3F: case 0x52: case 0x5C: case 0x5E: case 0x5F: case 0x60: case 0x62: continue;
                }
                if (jump == null)
                {
                    var targets = picked ?? Targets(owner, op, link, range, options).ToList();
                    bool wasPicked = picked != null;
                    picked = null;
                    SceneActor turned = null;
                    bool any = false;
                    switch (op.Command)
                    {
                        case TriggerOp.Activate when op.TargetType == CameraPoint.Type:
                            var p = Cutscenes.Target(points, owner.Source, op.UsesLink ? link + op.LinkOffset : null, range);
                            if (p != null) MoveCamera(p, new CameraMove(b), owner.Source, slot, i, ops);
                            continue;
                        case 0x15:
                            label = (b >> 5) & 7;
                            jump = Guess(ops, i, label, Compare(targets.Count, b >> 8, b & 7), known: true);
                            break;
                        case 0x2D:
                            label = (b >> 5) & 7;
                            jump = Guess(ops, i, label, Compare(targets.Count(t => (t.Flags & 0x4000) != 0), b >> 8, b & 7), known: true);
                            break;
                        case 0x29: case 0x3B:
                            uint wanted = ObjectFlags(b & 0x1FFF);
                            any = targets.Any(t => op.Command == 0x29 ? (t.Flags & wanted) != 0 : (t.Flags & wanted) == wanted);
                            // the flags a running game sets (seen before, switched on) are not in the map
                            jump = Guess(ops, i, label, any, known: true);
                            break;
                        case 0x1A:
                            foreach (var t in targets) any |= (b & 1) != 0 ? t.Variable < ((b >> 4) & 0xFF) : t.Variable > ((b >> 4) & 0xFF);
                            jump = any; label = (b >> 1) & 7;
                            break;
                        case 0x45: any = targets.Any(t => Limit(t.Translucency, b & 0xFF, b)); jump = any; break;
                        case 0x46: any = targets.Any(t => Limit(t.Scale.At(now).X * 100, b & 0xFFF, b)); jump = any; break;
                        case 0x47: any = targets.Any(t => Limit(t.Scale.At(now).Y * 100, b & 0xFFF, b)); jump = any; break;
                        case 0x48: any = targets.Any(t => Limit(t.Scale.At(now).Z * 100, b & 0xFFF, b)); jump = any; break;
                        case 0x5A: jump = Guess(ops, i, label, targets.Any(t => Limit(t.HitPoints, b & 0xFFF, b))); break;
                        case 0x4F: jump = Guess(ops, i, (b & 0x8000) != 0 ? 1 : 0, true); label = (b & 0x8000) != 0 ? 1 : 0; break;
                        case 0x1D: if (targets.Count > 0) FaceNearest(owner, targets, b); continue;
                        case 0x30 when targets.Count == 0 && b != 0 && op.TargetType < 0x200 && IsElsewhere(op.TargetType):
                            Note(op.TargetType, null);
                            StartTalk(null, op.TargetType, b);
                            continue;
                        default:
                            foreach (var t in targets)
                            {
                                if (op.Command == SceneAction.Activity ? t.IsNpc : op.Command == SceneAction.Talk) Note(t.Type, t);
                                if (op.Command == TriggerOp.Activate) t.StartedBy = new SceneTimerStart(owner.Source, slot, i, (int)now);
                                Do(op.Command, b, t, owner);
                                if (t == owner && op.Command is 0x02 or 0x57) link = owner.Link;     // the script goes on with the new number
                                count++;
                                // a turn at once runs the object's SF script in the place of this one, which goes on as that object's
                                if (op.Command is 0x22 or 0x24 or 0x25 && b >> 11 == 0 && t.Source != null) { turned = t; if (wasPicked) break; }
                            }
                            if (turned != null) { owner = turned; link = turned.Link; }
                            continue;
                    }
                }
                if (jump == true && !Jump(ops, label, ref i, ref jumps)) break;
            }
            done:
            if (once) owner.Link = 0;

            void Note(int who, SceneActor actor)
            {
                int at = Math.Min(place, ops.Length - 1);
                Actions.Add(new SceneAction((int)now, who, actor, owner.Source, slot, at, ops[at], world.ClassOf(owner.Type) == TimerClass ? owner.StartedBy : null));
            }
        }

        static bool Limit(double value, int limit, int b) => (b & 0x1000) != 0 ? value < limit : value > limit;
        static bool Compare(int value, int with, int how) => how switch
        { 0 => value == with, 1 => value != with, 2 => value > with, 3 => value < with, 4 => value >= with, 5 => value <= with, _ => false };

        static int LabelAt(TriggerOp[] ops, int label)
        {
            if (label != 0)
                for (int i = 0; i < ops.Length && ops[i].Command != TriggerOp.End; i++)
                    if (ops[i].Command == 0x16 && ops[i].B == label) return i;
            return -1;
        }
        static bool Jump(TriggerOp[] ops, int label, ref int i, ref int jumps)
        {
            int to = LabelAt(ops, label);
            if (to < 0 || ++jumps > MaxJumps) return false;
            i = to;
            return true;
        }

        /// <summary>Which way a test goes that the state of a game decides: to the camera moves, when only one way leads there.</summary>
        bool Guess(TriggerOp[] ops, int at, int label, bool otherwise, bool known = false)
        {
            if (known && !followCamera) return otherwise;
            Guesses++;
            int to = LabelAt(ops, label);
            bool jumping = to >= 0 && LeadsToCamera(ops, to, new HashSet<int>()), staying = LeadsToCamera(ops, at + 1, new HashSet<int>());
            return jumping != staying ? jumping : otherwise;
        }

        static bool LeadsToCamera(TriggerOp[] ops, int from, HashSet<int> seen)
        {
            for (int i = from; i < ops.Length && seen.Add(i); i++)
            {
                var op = ops[i];
                if (op.Command == TriggerOp.End) return false;
                if (op.Command == TriggerOp.Activate && op.TargetType is CameraPoint.Type or TimerClass || op.Command == 0x28) return true;
                int label = op.Command switch
                {
                    0x17 => op.B,
                    0x1A => (op.B >> 1) & 7,
                    0x15 or 0x2D or 0x2F => (op.B >> 5) & 7,
                    0x0E or 0x3A or 0x45 or 0x46 or 0x47 or 0x48 or 0x4B or 0x53 or 0x58 or 0x5A or 0x5B or 0x61 or 0x64 or 0x29 or 0x3B => op.B >> 13,
                    _ => 0,
                };
                if (label != 0 && LabelAt(ops, label) is int to && to >= 0 && LeadsToCamera(ops, to, seen)) return true;
                if (op.Command == 0x17) return false;
            }
            return false;
        }

        /// <summary>The objects a command reaches, as the game picks them (docs/trigger-scripts.md, "Which objects an op reaches").</summary>
        IEnumerable<SceneActor> Targets(SceneActor owner, TriggerOp op, int link, int range, int options)
        {
            int cls = op.TargetType;
            int? wanted = op.UsesLink ? link + op.LinkOffset : null;
            if (cls == TriggerOp.AnyType && wanted == null) yield break;      // to nobody; link 0 does reach those without a link
            var at = owner.Position.At(now);
            var among = cls == TriggerOp.AnyType ? Near(at, range) : OfClass(cls);
            for (int i = 0, n = among.Count; i < n; i++)
            {
                var a = among[i];
                if (a.Gone) continue;
                if (a.IsAvatar) { if (cls != 0) continue; }      // reached by name only: where he stands is a guess
                else
                {
                    if (wanted is int l && a.Link != l) continue;
                    var p = a.Position.At(now);
                    if (Math.Abs(p.X - at.X) > range || Math.Abs(p.Y - at.Y) > range) continue;
                }
                if (a == owner && (options & 1) == 0) continue;
                // 0A and 0C are for the concealed ones; the others skip them unless told otherwise
                if (a.IsDormant && (options & 2) == 0 && op.Command is not (0x0A or 0x0C)) continue;
                yield return a;
            }
        }

        // where the untouched objects are, by squares of the map; what a script touched may be elsewhere by now
        const int Cell = 1024;
        readonly Dictionary<(int, int), List<SceneActor>> byCell = new();
        readonly List<SceneActor> touched = new();
        static (int, int) CellOf(Vector3 p) => ((int)p.X / Cell, (int)p.Y / Cell);

        List<SceneActor> Near(Vector3 at, int range)
        {
            var found = new List<SceneActor>(touched);
            for (int y = (int)(at.Y - range) / Cell - 1; y <= (int)(at.Y + range) / Cell; y++)
                for (int x = (int)(at.X - range) / Cell - 1; x <= (int)(at.X + range) / Cell; x++)
                    if (byCell.TryGetValue((x, y), out var l)) foreach (var a in l) if (!a.Touched) found.Add(a);
            return found;
        }

        Dictionary<int, List<SceneActor>> byClass;
        static readonly List<SceneActor> none = new();

        /// <summary>The objects of a usecode class; a type counts too.</summary>
        List<SceneActor> OfClass(int cls)
        {
            if (byClass == null)
            {
                byClass = new();
                foreach (var a in Actors)
                {
                    int own = world.ClassOf(a.Type);
                    List(own).Add(a);
                    if (own != a.Type) List(a.Type).Add(a);
                }
            }
            return byClass.TryGetValue(cls, out var list) ? list : none;
            List<SceneActor> List(int k) => byClass.TryGetValue(k, out var l) ? l : byClass[k] = new();
        }

        static uint ObjectFlags(int b)
        {
            uint r = 0;
            foreach (var (bit, flag) in TriggerNames.FlagMap) if ((b & bit) != 0) r |= (uint)flag;
            return r;
        }

        void Hear(SceneEventKind kind, SceneActor actor, int value, string text = null, int extra = 0, int link = 0) => Events.Add(new SceneEvent((int)now, kind, actor, value, text, extra) { Link = link });

        void Fade(int b)
        {
            int step = b & 0x7F;
            bool back = (b & 0x80) != 0;
            float from = Darkness.At(now), to = back ? 0 : 1;
            if (step == 0 || ((b >> 8) & 0x7F) == 0) Darkness.Set(now, to);
            else if (from != to) Darkness.Add(now, now + 255 * step * Math.Abs(to - from), f => from + (to - from) * (float)f);
        }

        // ---- the camera

        void MoveCamera(CameraPoint p, CameraMove move, MapObject from, int slot, int index, TriggerOp[] ops)
        {
            var shot = current = new CameraShot { Point = p, Move = move, From = from, Slot = slot, OpIndex = index, StartMs = (int)now,
                Also = string.Join(" ", ops.TakeWhile(o => o.Command != TriggerOp.End).Where((o, i) => i != index && o.Command is not (TriggerOp.SetLink or TriggerOp.Range)).Select(o => o.ToString())) };
            Shots.Add(shot);
            // it is followed as long as the camera moves; one that goes round and round is cut
            if (Shots.Count < MostShots) horizon = Math.Min(Math.Max(horizon, shot.EndMs + Tail), LongestMs);
            At(shot.EndMs, () =>
            {
                if (shot != current) return;      // replaced before its time was up
                current = null;
                var a = Actors.Find(x => x.Source == p.Object && !x.IsCopy);
                if (a == null) return;
                if (move.RunsFirst) RunScript(a, 0);
                if (move.RunsSecond) RunScript(a, 1);
            });
        }

        // ---- commands sent to an object

        void Do(int command, int b, SceneActor a, SceneActor trigger)
        {
            switch (command)
            {
                case TriggerOp.Activate:
                    if (world.ClassOf(a.Type) == TimerClass) Timer(a, (b & 0x8000) != 0);
                    else if (!Activate(a, b)) Hear(SceneEventKind.Other, a, b, "activate");
                    break;
                case 0x02: a.Link = b; break;
                case 0x04:
                    a.Type = b;
                    byClass = null;
                    break;
                case 0x05: a.Model.Set(now, b); Touch(a); break;
                case 0x06: a.Flags |= ObjectFlags(b); break;
                case 0x07: a.Flags &= ~ObjectFlags(b); break;
                case 0x08: a.Flags ^= ObjectFlags(b); break;
                case 0x09: case 0x0B: Conceal(a, b, destroy: command == 0x0B); break;
                case 0x0A: Reveal(a, b); break;
                case 0x0C: Copy(a, b); break;
                case 0x0F: StartEffect(a, b); break;
                case 0x10: foreach (var e in Effects) if (e.Actor == a && e.StopMs == null) e.StopMs = now; break;
                case 0x38:
                    var chance = new Random(Effects.Count * 31 + a.Link);
                    a.Floating.Set(now, new SceneFloat(now, (b & 0x7F) * 0.2f, ((b >> 8) & 0x7F) * 0.2f, (b & 0x80) != 0, chance.NextSingle(), chance.NextSingle()));
                    Touch(a);
                    break;
                case 0x18: a.Variable = b; break;
                case 0x19: a.Variable++; break;
                case 0x27: a.Variable = 0; break;
                case 0x57: if ((b & 0x8000) == 0 || a == trigger) a.Link = Math.Clamp(a.Link + ((b & 0x4000) != 0 ? -(b & 0xFFF) : b & 0xFFF), 0, 0xFFFF); break;
                case 0x1B: Glide(a, b); break;
                case 0x1C: PutAt(a, b); break;
                case 0x20: Hear(SceneEventKind.Sound, a, b); break;
                case 0x26: Hear(SceneEventKind.LoopSound, a, b); break;
                case 0x32: Hear(SceneEventKind.StopSound, a, b); break;
                case 0x22: Turn(a, b, Vector3.UnitZ, own: true); break;
                case 0x24: Turn(a, b, Vector3.UnitX, own: false); break;
                case 0x25: Turn(a, b, Vector3.UnitY, own: false); break;
                case 0x28: RunScript(a, b & 3); break;
                case 0x2B: Stop(a); a.TimerRun++; a.TimerOn = false; break;
                case 0x2E: Slide(a, b, 1); break;
                case 0x54: Slide(a, b, 4); break;
                case 0x30:
                    CutLine(a);
                    if (b != 0) StartTalk(a, a.Type, b);
                    break;
                case 0x39: FollowPath(a, b); break;
                case 0x40: Ask(a, b & 0x7F, (b >> 7) & 0x1FF); break;
                case 0x41: SeeThrough(a, b & 0xFF); break;
                case 0x43: SeeThrough(a, Math.Clamp(a.Translucency + ((b & 0x8000) != 0 ? -(b & 0xFF) : b & 0xFF), 0, 255)); break;
                case 0x42: case 0x44: Resize(a, b, add: command == 0x44); break;
                case 0x56: Face(a, b, TurnsFromSmall); break;
                case 0x49 when Cast(a, b): break;
                case 0x03: case 0x1E: case 0x2A: case 0x4E: case 0x5D:
                case 0x3C: case 0x3D: case 0x49: case 0x50: case 0x55: case 0x59:
                    Hear(SceneEventKind.Other, a, b, TriggerForm.All.FirstOrDefault(f => f.Command == command && f.FixedMask == 0)?.Name ?? $"command {command:X2}");
                    break;
            }
        }

        void SeeThrough(SceneActor a, int by)
        {
            a.Translucency = by;
            if (a.Opacity.At(now) == 1 - by / 255f) return;
            a.Opacity.Set(now, 1 - by / 255f);
            Touch(a);
        }

        void StartEffect(SceneActor a, int b)
        {
            int number = (b & 0x3F) + 1;
            Hear(SceneEventKind.Effect, a, number);
            var at = a.Position.At(now);
            var target = SceneEffect.Aims(number) && Marker(at, a.Link + 1) is { } m ? m.Position.At(now) : Vector3.Zero;
            var e = new SceneEffect(a, b, target, now, Effects.Count + 1, world.Water ?? world.Ground ?? ((_, _) => 0), world.ModelBody);
            Effects.Add(e);
            if (e.ChangesObject || a.IsAvatar) Touch(a);
        }

        void Touch(SceneActor a) { if (!a.Touched) { a.Touched = true; touched.Add(a); } if (a.IsAvatar && !a.Shown.At(now)) a.Shown.Set(now, true); }

        /// <summary>How long bits 0-1 fade a thing; it goes at the end of that, even when it shrinks for longer.</summary>
        static int FadeMs(int b) => (b & 3) switch { 1 => 4000, 2 => 2000, _ => 0 };
        static int SizeMs(int b) => (b & 0xC) switch { 4 => 4000, 8 => 2000, _ => 0 };
        /// <summary>Fades and changes of size start and end slowly.</summary>
        static float Eased(double f) => (float)((1 - Math.Cos(Math.PI * f)) / 2);
        static float OpacityOf(SceneActor a) => 1 - a.Translucency / 255f;
        static readonly Vector3 Tiny = new(0.01f);
        /// <summary>The template with the sounds of appearing and vanishing, and its categories for the numbers 1 to 8 (0x792F64, 0x792FFC).</summary>
        public const string AppearTemplate = "Appear Disappear";
        static readonly string[] AppearSounds = { "Transition", "Use", "Shoot", "Reserved 0", "Reserved 1", "Reserved 2", "Reserved 3", "Notice" };
        internal static readonly string[] VanishSounds = { "Targeted", "Victory", "Attack 2", "Attack 3", "Attack 4", "Attack 5", "Threaten", "Movement" };
        /// <summary>How long the record of what vanishes with a sound waits for it at most, by the sound's number (0x54F350). It is not drawn meanwhile.</summary>
        static readonly int[] SoundWait = { 0, 2000, 2000, 3000, 3000, 3000, 3000, 5000, 5000 };

        void Conceal(SceneActor a, int b, bool destroy)
        {
            if (a.Type is 1111 or 5608) return;
            Touch(a);
            int sound = (b >> 4) & 0xF;
            if (sound is > 0 and < 9) Hear(SceneEventKind.Sound, a, 0, VanishSounds[sound - 1]);
            int fade = FadeMs(b) is > 0 and var f ? f : SizeMs(b), wait = Math.Max(fade, sound < SoundWait.Length ? SoundWait[sound] : 0);
            if (fade > 0)
            {
                Stop(a);
                if (SizeMs(b) > 0) Grow(a, a.Scale.At(now), Tiny, SizeMs(b));
                if (FadeMs(b) > 0) FadeTo(a, a.Opacity.At(now), 0, FadeMs(b));
            }
            void Hide()
            {
                a.Shown.Set(now, false);
                if (FadeMs(b) > 0) a.Opacity.Set(now, OpacityOf(a));
            }
            if (fade == 0) Hide(); else At(now + fade, Hide);
            void End()
            {
                if (destroy) a.Gone = true; else a.Flags |= SceneActor.Dormant;
                Stop(a);
            }
            if (wait == 0) End(); else At(now + wait, End);
        }

        void Grow(SceneActor a, Vector3 from, Vector3 to, int ms) => a.Scale.Add(now, now + ms, f => Vector3.Lerp(from, to, Eased(f)));
        void FadeTo(SceneActor a, float from, float to, int ms) => a.Opacity.Add(now, now + ms, f => from + (to - from) * Eased(f));

        void Reveal(SceneActor a, int b)
        {
            if (!a.IsDormant || a.Gone || a.Type is 1111 or 5608) return;
            a.Flags &= ~(uint)SceneActor.Dormant;
            Appear(a, b, a.Scale.Initial);
        }

        void Appear(SceneActor a, int b, Vector3 size)
        {
            Touch(a);
            a.Shown.Set(now, a.Source == null || !UnseenKind(a));
            int sound = (b >> 4) & 0xF;
            if (sound is > 0 and < 9) Hear(SceneEventKind.Sound, a, 0, AppearSounds[sound - 1]);
            if (FadeMs(b) > 0) FadeTo(a, 0, OpacityOf(a), FadeMs(b));
            if (SizeMs(b) > 0) Grow(a, Tiny, size, SizeMs(b));
            else a.Scale.Set(now, size);
        }

        /// <summary>Markers and what is drawn at no opacity stay unseen when revealed; the dormant flags must not count for this.</summary>
        static bool UnseenKind(SceneActor a) => (a.Source.Flags & SceneActor.Dormant) == 0x40000 || a.Source.Map.OpacityOf(a.Source) <= 1;

        void Copy(SceneActor a, int b)
        {
            if (!a.IsDormant || Actors.Count > 20000) return;
            var c = new SceneActor
            {
                Source = a.Source, Slots = a.Slots, IsCopy = true, Type = a.Type, Link = a.Link, Flags = a.Flags & ~(uint)SceneActor.Dormant,
                Variable = a.Variable, Translucency = a.Translucency, Opacity = new(1 - a.Translucency / 255f), HitPoints = a.HitPoints,
                Shown = new(false), Position = new(a.Position.At(now)), Rotation = new(a.Rotation.At(now)), Scale = new(a.Scale.At(now)), Model = new(a.Model.At(now)),
            };
            Actors.Add(c);
            byClass = null;
            Appear(c, b, c.Scale.Initial);
            if (c.IsNpc) Idle(c);
        }

        void Resize(SceneActor a, int b, bool add)
        {
            var s = a.Scale.At(now);
            if (!add && (b & 0xFFF) == 0) return;
            float v = (b & 0xFFF) * 0.01f;
            float One(float old, int leave) => (b & leave) != 0 ? old : Math.Max(0.01f, add ? old + ((b & 0x8000) != 0 ? -v : v) : v);
            a.Scale.Set(now, new Vector3(One(s.X, 0x1000), One(s.Y, 0x2000), One(s.Z, 0x4000)));
            Touch(a);
        }

        // ---- talk

        public List<SceneLine> Lines { get; } = new();
        readonly Dictionary<SceneLine, Action> goesOn = new();

        /// <summary>Characters who speak or are spoken to but stand on another map when a game starts: the story brings them here.</summary>
        public SortedSet<int> Elsewhere { get; } = new();

        /// <summary>Whether a character has a place in a new game, but not on this map.</summary>
        bool IsElsewhere(int npc)
        {
            if (npc is 0 or SceneTalk.Hawkwind || world.Npcs?.PlaceOf(npc) is not { } p || p.Map == world.Map || OfClass(npc).Exists(a => a.Type == npc)) return false;
            Elsewhere.Add(npc);
            return true;
        }

        void StartTalk(SceneActor used, int npc, int number)
        {
            var talk = SceneTalk.Of(npc, number);
            Hear(SceneEventKind.Talk, used, number, talk == null ? "no lines known" : talk.AsksPlayer ? "ends with replies to choose from" : null);
            if (talk != null) Say(talk, 0, used);
        }

        void AfterCamera(Action then)
        {
            var shot = current;
            if (shot == null) { then(); return; }
            At(shot.EndMs, () => { if (current == null || current == shot) then(); else AfterCamera(then); });
        }

        /// <summary>The steps of a talk one after another, from one of them on.</summary>
        void Say(SceneTalk talk, int from, SceneActor used)
        {
            for (int i = from; i < talk.Steps.Count; i++)
            {
                var step = talk.Steps[i];
                var who = step.Speaker == SceneTalk.Hawkwind && talk.Npc == SceneTalk.Hawkwind ? used
                    : step.Speaker == 0 ? Avatar : OfClass(step.Speaker).Find(a => a.Type == step.Speaker && !a.Gone);
                if (step.Line == 0)
                {
                    var had = current;
                    if (who != null) RunScript(who, step.Script);
                    // a talk (not remarks) stands still while a camera move its script began goes on
                    int then = i + 1;
                    if (current != null && current != had && talk.Steps.Take(i).Any(s => s.Line != 0 && !s.Remark)) { AfterCamera(() => Say(talk, then, used)); return; }
                    continue;
                }
                // who is not there says nothing; but whom the story brings here is heard, though not seen
                if (who == null ? !IsElsewhere(step.Speaker) : who.IsDormant) continue;
                if (who != null && Lines.Exists(l => l.Actor == who && l.EndMs > now))
                {
                    if (step.Remark) continue;
                    CutLine(who);
                }
                // a talk that is not made of remarks brings its own camera: the scene's move ends without its scripts (0x546FD0)
                if (!step.Remark) current = null;
                double ms = (world.LineSeconds(step.Line) ?? step.Seconds) * 1000;
                var line = new SceneLine { Line = step.Line, Speaker = step.Speaker, Actor = who, StartMs = (int)now, EndMs = (int)(now + ms), Varies = talk.Varies };
                Lines.Add(line);
                horizon = Math.Min(Math.Max(horizon, line.EndMs), LongestMs);
                int next = i + 1;
                goesOn[line] = () => Say(talk, next, used);
                At(line.EndMs, () => GoOn(line));
                return;
            }
        }

        void GoOn(SceneLine line) { if (goesOn.Remove(line, out var next)) next(); }

        /// <summary>Closes what someone is saying; what comes after it in the talk follows at once.</summary>
        void CutLine(SceneActor a)
        {
            foreach (var l in Lines.FindAll(l => l.Actor == a && l.EndMs > now))
            {
                l.EndMs = (int)now;
                At(now, () => GoOn(l));
            }
        }

        // ---- schedules (0x4043D0)

        void FollowSchedule(int npc, int number)
        {
            var a = OfClass(npc).Find(x => x.Type == npc && !x.Gone);
            Hear(SceneEventKind.Schedule, a, number);
            if (a == null) return;
            int run = ++a.ScheduleRun;
            var below = new Stack<int>();
            void Go(int number, int from, int depth)
            {
                var s = world.Schedules(npc).FirstOrDefault(x => x.Number == number);
                if (s == null || depth > 8) return;
                int jumps = 0;
                for (int i = from; i < s.Entries.Count; i++)
                {
                    var e = s.Entries[i];
                    if (e.Minute != 0) return;          // waits for a time of day
                    switch (e.Tag)
                    {
                        case 4 when e.A != 0:
                            Ask(a, e.A, e.B);
                            if (e.Seconds == 0) return;
                            int next = i + 1;
                            At(now + e.Seconds * 1000, () => { if (run == a.ScheduleRun && !a.Gone) Go(number, next, 0); });
                            return;
                        case 5: CutLine(a); StartTalk(a, npc, e.A); break;
                        case 9: RunScript(a, e.A & 3); if (run != a.ScheduleRun || a.Gone) return; break;
                        case 7: below.Push(number); Go(e.A, 0, depth + 1); return;
                        case 10: Go(e.A, 0, depth + 1); return;
                        case 8 when below.Count > 0: Go(below.Pop(), 0, depth + 1); return;         // from its first entry
                        case 12:
                            int to = s.Entries.ToList().FindIndex(x => x.Tag == 11 && x.A == e.A);
                            if (to < 0) break;
                            if (++jumps > 32) return;       // nothing in the round takes time: the game would freeze
                            i = to;
                            break;
                        case 3: Hear(SceneEventKind.Other, a, e.A, "is at once at the highway point"); break;
                        case 6: Hear(SceneEventKind.Other, a, e.A, "uses the nearest object of the class"); break;
                        case 1: case 2: Hear(SceneEventKind.Other, a, e.A, "goes along the highway"); return;
                    }
                }
            }
            Go(number, 0, 0);
        }

        // ---- timers (class 1094, u9.exe 0x654010)

        void Timer(SceneActor a, bool start)
        {
            var p = a.Source?.Map.PropertiesOf(a.Source).Find(x => x.Id == TimerProperty);
            if (p == null) return;
            if (!start) { a.TimerRun++; a.TimerOn = false; return; }
            if (a.TimerOn || p.B == 0) return;
            int options = p.A, pause = ((options >> 4) & 0xF) * p.B * 10 / 100, time = (p.B - pause) * 10;
            pause *= 10;
            time = Math.Max(Frame, time);       // it is looked at once a frame
            int run = ++a.TimerRun;
            a.TimerOn = true;
            void Round()
            {
                if (pause > 0) At(now + pause, () => { if (run == a.TimerRun) RunScript(a, 0); });
                At(now + pause + time, () =>
                {
                    if (run != a.TimerRun) return;
                    RunScript(a, pause > 0 ? 1 : 0);
                    if (run != a.TimerRun) return;
                    if ((options & 1) != 0 ) Round(); else a.TimerOn = false;
                });
            }
            Round();
        }

        // ---- what moves

        /// <summary>Ends everything that moves or changes the object, where it is now.</summary>
        void Stop(SceneActor a)
        {
            a.MoveRun++;
            a.TurnRun++;
            a.PlayRun++;
            Hold(a);
            if (a.IsNpc) Idle(a);
        }

        void Hold(SceneActor a)
        {
            if (a.Position.Changes) a.Position.Set(now, a.Position.At(now));
            if (a.Rotation.Changes) a.Rotation.Set(now, a.Rotation.At(now));
        }

        /// <summary>How far activities 23, 25 to 28 and command 56 look for something, and how far up and down.</summary>
        const int LooksFor = 0x580, LooksUp = 1000;

        /// <summary>
        /// A marker with a link (class 1134) within reach of a place: the first the game comes to in its walk over the cells of
        /// the map, by y and then x, or the nearest.
        /// </summary>
        SceneActor Marker(Vector3 at, int link, int reach = NearMarker, bool nearest = false)
        {
            SceneActor best = null;
            float bestD = float.MaxValue;
            foreach (var m in OfClass(MarkerClass))
            {
                if (m.Gone || m.Link != link) continue;
                var p = m.Position.At(now);
                if (Math.Abs(p.X - at.X) > reach || Math.Abs(p.Y - at.Y) > reach) continue;
                if (nearest && Math.Abs(p.Z - at.Z) > LooksUp) continue;
                float d = nearest ? Vector3.DistanceSquared(p, at) : CellOf(p).Item2 * 1000 + CellOf(p).Item1;
                if (d < bestD) { bestD = d; best = m; }
            }
            return best;
        }

        void MoveTo(SceneActor a, Vector3 to, double ms, Action then)
        {
            var from = a.Position.At(now);
            int run = ++a.MoveRun;
            a.Position.Add(now, now + ms, f => Vector3.Lerp(from, to, (float)f));
            Touch(a);
            At(now + ms, () => { if (run == a.MoveRun && !a.Gone) then?.Invoke(); });
        }

        void Glide(SceneActor a, int b)
        {
            var from = a.Position.At(now);
            var m = Marker(from, b >> 8);
            if (m == null) return;
            var to = m.Position.At(now);
            if ((b & 0x40) != 0) to.Z = from.Z;
            MoveTo(a, to, Math.Max(1, b & 0x1F) * 500, () => { RunScript(a, 2); RunScript(m, 2); });
        }

        void Slide(SceneActor a, int b, int times)
        {
            static int Sign(int two) => two switch { 1 => 1, 2 => -1, _ => 0 };
            // the game's mover stops when one step is left, but always does one
            int k = times * ((b & 0x100) != 0 ? 2 : 1), steps = Math.Max(1, ((b >> 9) & 0x7F) * 4 / k - 1);
            float way = steps * 4 * k;
            var to = a.Position.At(now) + way * new Vector3(Sign(b & 3), Sign((b >> 2) & 3), Sign((b >> 4) & 3));
            MoveTo(a, to, steps * 100, () => RunScript(a, 2));
        }

        void PutAt(SceneActor a, int b)
        {
            var m = Marker(a.Position.At(now), (b >> 4) & 0xFFF) ?? (a.IsAvatar ? Actors.Find(x => !x.Gone && x.Link == b >> 4 && world.ClassOf(x.Type) == MarkerClass) : null);
            if (m == null) return;
            var to = m.Position.At(now);
            if ((b & 8) != 0) to.Z = a.Position.At(now).Z;
            a.MoveRun++;
            a.Position.Set(now, to);
            if ((b & 4) != 0) a.Rotation.Set(now, m.Rotation.At(now));
            Touch(a);
        }

        void FollowPath(SceneActor a, int b)
        {
            int first = b & 0x7FF, slow = Math.Max(1, b >> 11);
            void Leg(int link)
            {
                var from = a.Position.At(now);
                var m = Marker(from, link);
                if (m == null && link != first) m = Marker(from, link = first);
                if (m == null) return;
                var to = m.Position.At(now);
                MoveTo(a, to, Math.Max(1, slow * Vector3.Distance(from, to)), () =>
                {
                    int run = a.MoveRun;
                    RunScript(m, 2);
                    RunScript(a, 2);
                    if (!a.Gone && run == a.MoveRun) Leg(link + 1);
                });
            }
            Leg(first);
        }

        void Turn(SceneActor a, int b, Vector3 axis, bool own)
        {
            float angle = (b & 0x1FF) * MathF.PI / 180 * ((b & 0x200) != 0 ? -1 : 1);
            int ms = (b >> 11) * 500;
            var from = a.Rotation.At(now);
            Quaternion By(float part)
            {
                var r = Quaternion.CreateFromAxisAngle(axis, angle * part);
                return Quaternion.Normalize(own ? from * r : r * from);
            }
            Touch(a);
            if (ms == 0)
            {
                a.Rotation.Set(now, (b & 0x400) != 0 ? Quaternion.CreateFromAxisAngle(axis, angle) : By(1));
                RunScript(a, 2);
                return;
            }
            if ((b & 0x400) != 0) return;       // the game ends such a turn before it starts
            int run = ++a.TurnRun;
            a.Rotation.Add(now, now + ms, f => By((float)f));
            At(now + ms, () => { if (run == a.TurnRun && !a.Gone) RunScript(a, 2); });
        }

        void FaceNearest(SceneActor owner, List<SceneActor> targets, int b)
        {
            var at = owner.Position.At(now);
            var t = targets.OrderBy(x => Vector3.DistanceSquared(x.Position.At(now), at)).First().Position.At(now) - at;
            int run = ++owner.TurnRun, ms = (b >> 11) * 500;
            TurnTo(owner, MathF.Atan2(-t.X, t.Y) + (b & 0x1FF) * MathF.PI / 180, ms);
            At(now + ms, () => { if (run == owner.TurnRun && !owner.Gone) RunScript(owner, 2); });
        }

        void TurnTo(SceneActor a, float yaw, double ms)
        {
            var from = a.Rotation.At(now);
            var to = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw);
            a.Rotation.Add(now, now + ms, f => Quaternion.Slerp(from, to, (float)f));
            Touch(a);
        }

        // ---- what characters do

        (int Idle, int Walk) Motion(SceneActor a) =>
            a.IsAvatar ? NpcMotion.Of(NpcMotion.Avatar, false) : world.Npcs == null ? (0, 0) : NpcMotion.Of(world.Npcs.ControllerOf(a.Type), world.Npcs.IsFemale(a.Type));

        void Idle(SceneActor a)
        {
            // not all in step: each breathes in its own time
            int idle = Motion(a).Idle;
            a.Animation.Set(now, new ScenePlayed(idle, now - a.Type * 397 % 3000, true));
        }

        void Ask(SceneActor a, int activity, int target)
        {
            if (!a.IsNpc) return;
            a.Asked = (activity, target);
            asked.Add(a);
        }

        void StartAsked()
        {
            if (asked.Count == 0) return;
            var list = asked.Distinct().ToList();
            asked.Clear();
            foreach (var a in list)
                if (a.Asked is { } what && !a.Gone) { a.Asked = null; Start(a, what.Activity, what.Target); }
        }

        void Start(SceneActor a, int activity, int target)
        {
            Touch(a);
            Stop(a);
            Moor(a);
            switch (activity)
            {
                case 4: case 35: case 36: Patrol(a, target, NearMarker); break;
                case 24: Play(a, NpcMotion.Gesture(target & 0xFFF), speed: 1 - 0.1 * (target >> 12 & 7), repeat: (target & 0x8000) != 0); break;
                case 25: case 26: case 27: ReachFor(a, activity, target); break;
                case 28: Face(a, target, TurnsFrom); break;
                case 20: Pray(a, target); break;
                case 23: ListenTo(a, target); break;
                case 30: Sail(a, target); break;
                case 3: case 31: case 32: case 33: case 34: Hear(SceneEventKind.Other, a, target, activity switch { 3 => "wanders", 31 => "sits down", 32 => "goes to bed", 34 => "drinks", _ => "gestures" }); break;
            }
        }

        /// <summary>Plays an animation once, with what follows it by itself, then stands again.</summary>
        /// <param name="repeat">Again and again, until something else is asked for.</param>
        void Play(SceneActor a, int animation, Action then = null, double speed = 1, bool repeat = false)
        {
            var clip = animation > 0 ? world.Animation(animation) : null;
            if (clip == null) { then?.Invoke(); return; }
            int run = ++a.PlayRun;
            // without an end event it starts again until something else is asked for
            bool ends = !repeat && clip.Events.Any(e => e.Kind == 2 && e.Value == 999);
            a.Animation.Set(now, new ScenePlayed(animation, now, !ends, speed));
            if (repeat || !ends && NpcMotion.After(animation) == 0) return;
            At(now + Math.Max(1, clip.EndMs / speed), () =>
            {
                if (run != a.PlayRun || a.Gone) return;
                if (NpcMotion.After(animation) is int next && next > 0) { Play(a, next, then); return; }
                Idle(a);
                then?.Invoke();
            });
        }

        /// <summary>From how many radians off a character turns: activity 28, and what else makes one turn.</summary>
        const float TurnsFrom = MathF.PI / 6, TurnsFromSmall = 0.05f;

        static bool Within(Vector3 a, Vector3 b) => Math.Abs(a.X - b.X) <= LooksFor && Math.Abs(a.Y - b.Y) <= LooksFor && Math.Abs(a.Z - b.Z) <= LooksUp;

        void Face(SceneActor a, int link, float from)
        {
            var at = a.Position.At(now);
            var t = link == 0 ? Avatar
                : Actors.Where(x => !x.Gone && !x.IsAvatar && x != a && x.Link == link && Within(x.Position.At(now), at)).OrderBy(x => Vector3.DistanceSquared(x.Position.At(now), at)).FirstOrDefault();
            if (t != null) FaceTo(a, t.Position.At(now), from);
        }

        /// <summary>Turns a character to a place: models face -y. Half a turn a second. Returns how long it takes.</summary>
        double FaceTo(SceneActor a, Vector3 to, float unlessWithin)
        {
            var d = to - a.Position.At(now);
            if (d.X * d.X + d.Y * d.Y < 1) return 0;
            float yaw = MathF.Atan2(d.X, -d.Y), off = MathF.Abs(MathF.IEEERemainder(yaw - Yaw(a.Rotation.At(now)), 2 * MathF.PI));
            if (off <= unlessWithin) return 0;
            double ms = off * 180 / MathF.PI / TurnPerSecond * 1000;
            TurnTo(a, yaw, ms);
            return ms;
        }

        static float Yaw(Quaternion q) => MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z));

        /// <summary>A prayer goes on until something else is asked. The game takes one of three by chance; this shows the first.</summary>
        void Pray(SceneActor a, int link)
        {
            if (link != 0) Face(a, link, TurnsFromSmall);
            if (world.Animation(582) is not { } kneels) return;
            int run = ++a.PlayRun;
            a.Animation.Set(now, new ScenePlayed(582, now, false));
            At(now + Math.Max(1, kneels.EndMs), () => { if (run == a.PlayRun && !a.Gone) a.Animation.Set(now, new ScenePlayed(583, now, true)); });
        }

        void ListenTo(SceneActor a, int type)
        {
            var at = a.Position.At(now);
            var t = Actors.Where(x => !x.Gone && x != a && x.Type == type && Within(x.Position.At(now), at)).OrderBy(x => Vector3.DistanceSquared(x.Position.At(now), at)).FirstOrDefault();
            if (t != null) FaceTo(a, t.Position.At(now), TurnsFromSmall);
        }

        void ReachFor(SceneActor a, int activity, int link)
        {
            var at = a.Position.At(now);
            var t = activity == 27 ? Marker(at, link, LooksFor, nearest: true)
                : Actors.Where(x => !x.Gone && !x.IsAvatar && !x.IsDormant && x != a && x.Link == link && Within(x.Position.At(now), at)).OrderBy(x => Vector3.DistanceSquared(x.Position.At(now), at)).FirstOrDefault();
            if (t == null) return;
            var to = t.Position.At(now);
            double turning = FaceTo(a, to, 0.1f);
            int run = a.PlayRun;
            At(now + turning, () =>
            {
                if (run != a.PlayRun || a.Gone) return;
                const float body = 230;       // about a grown person's height in the models, object units
                int animation = NpcMotion.ReachFor((NpcMotion.Reach)(activity - 25), (to.Z - at.Z) / (body * a.Scale.At(now).Z));
                Play(a, animation);
                if (activity == 26) At(now + 633, () => { if (!t.Gone) { t.Shown.Set(now, false); Touch(t); a.Holds = t; } });
                if (activity == 27) At(now + 633, () =>
                {
                    if (a.Holds is not { Gone: false } held) return;
                    a.Holds = null;
                    held.Position.Set(now, to);
                    held.Shown.Set(now, true);
                });
            });
        }

        void Patrol(SceneActor a, int first, int reach)
        {
            int walk = Motion(a).Walk;
            var clip = walk > 0 ? world.Animation(walk) : null;
            double speed = (clip?.ForwardSpeed ?? 0) * a.Scale.At(now).Y;
            if (speed < 5) speed = 60;
            int run = a.MoveRun;
            void Leg(int link, SceneActor before)
            {
                var from = a.Position.At(now);
                var m = Marker(from, link, reach);
                if (m == null && link != first) m = Marker(from, link = first, reach);
                if (m == null && a.IsAvatar && before == null) m = Actors.Find(x => !x.Gone && x.Link == first && world.ClassOf(x.Type) == MarkerClass);
                if (m == null) { Idle(a); return; }
                // the only marker is walked to once more, now all the way
                bool last = m == before;
                double within = last ? 12 : ArrivedWithin;
                var to = m.Position.At(now);
                float way = new Vector2(to.X - from.X, to.Y - from.Y).Length();
                double ms = Math.Max(0, way - within) / speed * 1000;
                float part = way < 1 ? 0 : (float)Math.Max(0, (way - within) / way);
                if (ms > 0)
                {
                    FaceTo(a, to, 0.02f);
                    if (a.Animation.At(now).Animation != walk) a.Animation.Set(now, new ScenePlayed(walk, now, true));
                    a.Position.Add(now, now + ms, WalkedPath(from, to, part));
                }
                At(now + ms, () =>
                {
                    if (run != a.MoveRun || a.Gone) return;
                    if (last) { Idle(a); return; }
                    RunScript(m, 2);
                    if (run == a.MoveRun && a.Asked == null && !a.Gone) Leg(link + 1, m);
                });
            }
            Leg(first, null);
        }

        /// <summary>A walk's way: on the ground when it starts and ends there, else straight (floors are not looked at).</summary>
        Func<double, Vector3> WalkedPath(Vector3 from, Vector3 to, float part)
        {
            float? g0 = GroundAt(from.X, from.Y), g1 = GroundAt(to.X, to.Y);
            bool onGround = g0 is float a && g1 is float b && MathF.Abs(from.Z - a) < 24 && MathF.Abs(to.Z - b) < 64;
            // markers often hang above the floor: a small difference is not a slope
            float endZ = MathF.Abs(to.Z - from.Z) < 64 ? from.Z : to.Z;
            return f =>
            {
                float k = (float)f * part;
                var p = Vector3.Lerp(from, to, k);
                p.Z = onGround ? (GroundAt(p.X, p.Y) ?? from.Z) + (from.Z - g0.Value) * (1 - k) : from.Z + (endZ - from.Z) * k;
                return p;
            };
        }
    }
}
