using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>Something a scene's script tells a character to do or say: when, whom, and by which op.</summary>
    /// <param name="Who">The character (a type below 0x200; 0 the Avatar), or <see cref="SceneTalk.Hawkwind"/> for the voice of a trigger.</param>
    /// <param name="Actor">The character as they are in the scene; null when they are not on this map.</param>
    /// <param name="Owner">The object whose script it is.</param>
    /// <param name="StartedBy">When a timer's script says it: the op that started the timer, and when.</param>
    public sealed record SceneAction(int Ms, int Who, SceneActor Actor, MapObject Owner, int Slot, int OpIndex, TriggerOp Op, SceneTimerStart StartedBy)
    {
        public const int Activity = 0x40, Talk = 0x30, Schedule = 0x31;
        public const int ToSchedule = 0, Walk = 4, Pray = 20, Listen = 23, Gesture = 24, Turn = 28;
        public int Command => Op.Command;
        /// <summary>The activity's number (command 40).</summary>
        public int Doing => Op.B & 0x7F;
        public int Target => Op.B >> 7;

        /// <summary>What is done, in words. The names of gestures are those of their animations.</summary>
        public static string Describe(int command, int b, Func<int, ModelAnimation> animation = null, Func<int, int, string> firstLine = null, int who = 0)
        {
            int target = b >> 7;
            switch (command)
            {
                case Talk when b == 0: return "falls silent";
                case Talk: return firstLine?.Invoke(who, b) is string s ? $"says \"{s}\"" : $"starts talk {b}";
                case Schedule: return $"goes by schedule {b & 0xFF}";
            }
            return (b & 0x7F) switch
            {
                ToSchedule => "goes back to what the schedule says",
                1 => "stands", 2 => "loiters", 3 => "wanders", 5 => $"paces, heading {target} degrees",
                13 or 38 => "passes the time", 16 => "works as a blacksmith", 17 => "begs", 18 => "keeps a shop", 29 => "rests",
                33 => "makes gestures by chance", 37 => "dies",
                Walk or 35 or 36 => $"walks to marker {target}",
                Pray => "prays",
                Listen => $"listens to character {target}",
                Gesture => "makes a gesture: " + GestureName(target, animation),
                25 => $"touches the object with link {target}",
                26 => $"takes the object with link {target}",
                27 => $"puts something down at marker {target}",
                Turn => target == 0 ? "turns to the Avatar" : $"turns to the object with link {target}",
                30 => "sails", 31 => "sits down", 32 => "goes to bed", 34 => "drinks",
                int n => $"does activity {n}, target {target}",
            };
        }

        public static string GestureName(int n, Func<int, ModelAnimation> animation)
        {
            string name = NpcMotion.Gesture(n & 0xFFF) is int a and > 0 ? animation?.Invoke(a)?.Name : null;
            if (string.IsNullOrEmpty(name)) return "number " + n;
            name = name[(name.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
            int dot = name.LastIndexOf('.');
            var words = (dot > 0 ? name[..dot] : name).ToLowerInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("npc" or "avatar" or "none"));
            string all = string.Join(" ", words);
            return all.StartsWith("gesture") && all.Length > 7 ? all[7..].Trim() : all;
        }
    }

    public sealed record SceneTimerStart(MapObject By, int Slot, int OpIndex, int Ms);

    /// <summary>What a character is to do: the command and its B, and for a walk or a turn to a new place that place.</summary>
    public sealed record SceneAsk(int Who, int Command, int B)
    {
        /// <summary>Where to walk or turn to (object units), when a new marker is to be put there; B's target is then filled in.</summary>
        public (int X, int Y, int Z)? To { get; init; }
        /// <summary>Where the character is then.</summary>
        public Vector3 From { get; init; }

        public static SceneAsk Do(int who, int activity, int target = 0) => new(who, SceneAction.Activity, activity | target << 7);
        public static SceneAsk Say(int who, int talk) => new(who, SceneAction.Talk, talk);
        public TriggerOp ToOp() => new((ushort)Command, (ushort)Who, (ushort)B);
    }

    // Editing what characters do in a scene. A new action gets a script of its own, run by a new timer (type 1094) that the
    // scene's first script starts, so it can happen at any moment; the shipped scenes do it the same way.
    public sealed partial class MapEditor
    {
        const int TimerType = 1094, TimerProperty = 0x3F, WaitsForScript = 2, KeepAwake = 0x5C, MarkerType = 1134;
        /// <summary>The link of a marker has to fit in an activity's target.</summary>
        const int MaxTarget = 0x1FF;
        /// <summary>How far a character looks for the next marker (object units, along x and y), and how far apart ours are.</summary>
        const int MarkerReach = 0x500, MarkerStep = 9 * 128, Behind = 48;
        /// <summary>The longest time a timer can count.</summary>
        public const int MaxTimerMs = 0xFFFF * 10;

        /// <summary>Markers made for actions while the map is open: they go when the action that uses them goes.</summary>
        readonly HashSet<MapObject> actionMarkers = new();

        static TriggerOp[] ActionScript(TriggerOp op) => new[]
        {
            new TriggerOp(0x1000 | TriggerOp.Range, 0, SceneRange), op, new TriggerOp(0x1000 | TriggerOp.End, 0, 0),
        };
        /// <summary>Whether a script is one made here for a single action.</summary>
        static bool IsActionScript(TriggerOp[] ops) =>
            ops.Length == 3 && ops[0].Command == TriggerOp.Range && ops[0].B == SceneRange && !ops[1].UsesLink && ops[2].Command == TriggerOp.End;

        /// <summary>A character does something at a moment of the scene. One undo step.</summary>
        public void AddSceneAction(CameraPath scene, SceneAsk ask, int ms)
        {
            RequireScenes();
            CheckAsk(ask);
            Apply(Nonfixed, "add scene action: " + SceneAction.Describe(ask.Command, ask.B), () => { AddAction(scene, WithMarkers(ask).ToOp(), ms); return 0; });
        }

        /// <summary>Changes what an action is, who does it and when. One undo step.</summary>
        public void ChangeSceneAction(CameraPath scene, SceneRun run, SceneAction a, SceneAsk ask, int ms)
        {
            RequireScenes();
            CheckCurrent(a);
            bool same = ask.To == null && ask.Command == a.Command && ask.B == a.Op.B && ask.Who == a.Who;
            if (same && ms == a.Ms) return;
            if (!same) CheckAsk(ask);
            if (ms != a.Ms) CheckTime(run, a);
            Apply(Nonfixed, "change scene action: " + SceneAction.Describe(ask.Command, ask.B), () =>
            {
                var op = a.Op;
                if (!same)
                {
                    var full = WithMarkers(ask);
                    // whoever the op reaches by link stays reached that way
                    op = ask.Who == a.Who ? new TriggerOp((ushort)(a.Op.Op & 0xFF00 | full.Command), a.Op.A, (ushort)full.B) : full.ToOp();
                }
                if (ms == a.Ms) Put(op);
                else if (OwnTimer(a) is { } t && a.StartedBy != null && ms - a.StartedBy.Ms is >= 10 and <= MaxTimerMs)
                {
                    Nonfixed.SetProperty(a.Owner, t, t.A, (ms - a.StartedBy.Ms) / 10);
                    if (!same) Put(op);
                }
                else
                {
                    if (op.UsesLink) throw new InvalidOperationException("The script reaches this character by a link number: change the time in the script.");
                    TakeOut(a);
                    AddAction(scene, op, ms);
                }
                if (!same) DropMarkers(run, a);
                return 0;
            });
            void Put(TriggerOp op)
            {
                var ops = (TriggerOp[])Scripts[a.Slot].Clone();
                ops[a.OpIndex] = op;
                SetScript(a.Slot, ops);
            }
        }

        /// <summary>Takes an action out of its script. One undo step.</summary>
        public void RemoveSceneAction(SceneRun run, SceneAction a)
        {
            RequireScenes();
            CheckCurrent(a);
            Apply(Nonfixed, "remove scene action: " + SceneAction.Describe(a.Command, a.Op.B), () => { TakeOut(a); DropMarkers(run, a); return 0; });
        }

        /// <summary>Asks for a walk or a turn to a place: on the ground there, unless the character is on a floor well above or below it.</summary>
        public SceneAsk AskToPlace(SceneRun run, int who, int activity, int mapX, int mapY, int ms)
        {
            var from = run.Actors.FirstOrDefault(x => x.Type == who && x.IsNpc && !x.IsCopy)?.At(ms).Position ?? throw new ArgumentException($"Character {who} is not on this map.");
            int ground = GroundZ(mapX, mapY);
            return SceneAsk.Do(who, activity) with { From = from, To = (mapX, mapY, Math.Abs(ground - from.Z) < 384 ? ground : (int)from.Z) };
        }

        void CheckCurrent(SceneAction a)
        {
            var ops = Scripts[a.Slot];
            if (a.OpIndex >= ops.Length || !ops[a.OpIndex].Equals(a.Op)) throw new InvalidOperationException("The script has changed since the scene was read.");
        }

        static void CheckAsk(SceneAsk ask)
        {
            if (ask.Who is < 0 or >= 0x200) throw new ArgumentException("Not a character.");
            if (ask.Command is not (SceneAction.Activity or SceneAction.Talk)) throw new ArgumentException("Only activities and talk can be asked for here.");
        }

        static void CheckTime(SceneRun run, SceneAction a)
        {
            if (run.Actions.Count(x => x.Slot == a.Slot && x.OpIndex == a.OpIndex && x.Ms != a.Ms) > 0)
                throw new InvalidOperationException("This script runs several times in the scene: change the times in the scripts.");
        }

        /// <summary>The time property of the timer that runs this action, when that is all the timer's script does.</summary>
        ObjectProperty OwnTimer(SceneAction a)
        {
            if (a.Owner.Type != TimerType || Cutscenes.ScriptSlots(a.Owner)[0] != a.Slot) return null;
            if (Scripts[a.Slot].Count(o => o.Command is not (TriggerOp.Range or TriggerOp.SetLink or TriggerOp.End)) != 1) return null;
            if (Nonfixed.Objects.Count(o => !o.Removed && Cutscenes.ScriptSlots(o).Contains(a.Slot)) != 1) return null;
            var p = Nonfixed.PropertiesOf(a.Owner).Find(x => x.Id == TimerProperty);
            return p != null && p.A == WaitsForScript ? p : null;
        }

        /// <summary>Inside an edit.</summary>
        void TakeOut(SceneAction a)
        {
            if (OwnTimer(a) != null && IsActionScript(Scripts[a.Slot]))
            {
                // one made here: the timer and what starts it go too
                if (a.StartedBy is { } s) SetScript(s.Slot, WithoutStart(Scripts[s.Slot], s.OpIndex));
                Nonfixed.Remove(a.Owner);
                SetScript(a.Slot, Array.Empty<TriggerOp>());
                return;
            }
            var ops = Scripts[a.Slot].ToList();
            ops.RemoveAt(a.OpIndex);
            SetScript(a.Slot, ops.ToArray());
        }

        static TriggerOp[] WithoutStart(TriggerOp[] ops, int at)
        {
            var l = ops.ToList();
            bool around = at > 0 && at + 1 < l.Count && l[at - 1].Command == 0x12 && l[at + 1].Command == 0x12 && (l[at - 1].B ^ l[at + 1].B) == 0x8000;
            // the link set for it, unless something after it still goes by that
            bool before = at > 0 && at + 1 < l.Count && l[at - 1].Command == TriggerOp.SetLink && l[at + 1].Command is TriggerOp.SetLink or TriggerOp.End;
            if (around) l.RemoveAt(at + 1);
            l.RemoveAt(at);
            if (around || before) l.RemoveAt(at - 1);
            return l.ToArray();
        }

        /// <summary>Inside an edit: a timer with a script for the op, started by the scene's first script.</summary>
        void AddAction(CameraPath scene, TriggerOp op, int ms)
        {
            if (ms > MaxTimerMs) throw new ArgumentException($"A timer counts at most {MaxTimerMs / 1000} s.");
            var starter = scene.Starter;
            int link = TimerLink(starter.Link), slot = AddScript(ActionScript(op));
            var seg = new byte[16];
            seg[0] = 2; seg[1] = TimerProperty; seg[2] = PropertySegment.OoTrigger;
            BitConverter.TryWriteBytes(seg.AsSpan(4), (ushort)WaitsForScript);
            BitConverter.TryWriteBytes(seg.AsSpan(6), (ushort)Math.Max(1, ms / 10));
            BitConverter.TryWriteBytes(seg.AsSpan(8), (ushort)slot);
            // beside the starter and the timers there, or they could not be told apart in the view
            int side = starter.MapX > Space.Width * 64 ? -64 : 64, x = starter.MapX;
            while (Math.Abs(x - starter.MapX) < MarkerReach / 2 && Nonfixed.Objects.Any(o => !o.Removed && o.Type == TimerType && Math.Abs(o.MapX - x) < 64 && Math.Abs(o.MapY - starter.MapY) < 64)) x += side;
            var timer = Nonfixed.Add(PlainRecord(TimerType), seg, x, starter.MapY, starter.Z);
            Nonfixed.SetLink(timer, link);
            SetScript(scene.StarterSlot, WithStart(Scripts[scene.StarterSlot], starter.Link, link));
        }

        // commands after which a script may go on elsewhere, or not at all
        static readonly HashSet<int> branches = new()
        { 0x0E, 0x15, 0x16, 0x17, 0x1A, TriggerOp.ChangeMap, 0x29, 0x2D, 0x2F, 0x3A, 0x3B, 0x3D, 0x45, 0x46, 0x47, 0x48, 0x4B, 0x4F, 0x53, 0x58, 0x5A, 0x5B, 0x61, 0x64 };

        /// <summary>A script that also starts the timer with a link: at its end, or first of all when the end may not be reached.</summary>
        static TriggerOp[] WithStart(TriggerOp[] ops, int own, int link)
        {
            var l = ops.ToList();
            var start = new TriggerOp(0x1000 | TriggerOp.Activate, TimerType, 0x8000);
            int end = l.FindIndex(o => o.Command == TriggerOp.End);
            if (end < 0) end = l.Count;
            if (!l.Take(end).Any(o => branches.Contains(o.Command)))
                l.InsertRange(end, new[] { new TriggerOp(0x1000 | TriggerOp.SetLink, 0, (ushort)link), start });
            else
            {
                // what follows goes on from the object's own link, so the link is put back
                int by = link - own, far = Math.Abs(by);
                if (far > 0x7FFF) throw new InvalidOperationException("No link number near enough to the scene's start is free.");
                TriggerOp Add(bool back) => new(0x1012, 0, (ushort)(far | (back != by < 0 ? 0x8000 : 0)));
                l.InsertRange(0, new[] { Add(false), start, Add(true) });
            }
            // without this, characters far from the Avatar stand still while a camera scene runs
            if (!l.Exists(o => o.Command == KeepAwake)) l.Insert(0, new TriggerOp(0x1000 | KeepAwake, 0, 1));
            return l.ToArray();
        }

        /// <summary>A free link for a timer, within reach of the starter's by command 12.</summary>
        int TimerLink(int near)
        {
            int above = FreeLinks(1)[0];
            if (Math.Abs(above - near) <= 0x7FFF) return above;
            var used = Nonfixed.Objects.Where(o => !o.Removed).Select(o => o.Link).ToHashSet();
            for (int l = Math.Max(MaxTarget + 1, near - 0x7000); l < Math.Min(0xF000, near + 0x7000); l++) if (!used.Contains(l)) return l;
            throw new InvalidOperationException("No link number is free.");
        }

        /// <summary>A nonfixed record of a type with the flags markers and timers have, whatever those of the one it is copied from are.</summary>
        byte[] PlainRecord(int type)
        {
            var r = (byte[])TemplateFor(ObjectFileKind.Nonfixed, type).Clone();
            BitConverter.TryWriteBytes(r.AsSpan(0x14), BitConverter.ToUInt32(r, 0x14) & 0xFFC00000u | 0x40000u);
            return r;
        }

        /// <summary>Inside an edit: puts the markers an ask needs, and fills in their link.</summary>
        SceneAsk WithMarkers(SceneAsk ask)
        {
            if (ask.To is not { } to) return ask;
            var way = ask.Command == SceneAction.Activity && (ask.B & 0x7F) == SceneAction.Walk ? MarkersTo(ask.From, to) : new List<(int X, int Y, int Z)> { to };
            int link = FreeTargets(way.Count);
            for (int i = 0; i < way.Count; i++)
            {
                var m = Nonfixed.Add(PlainRecord(MarkerType), null, Math.Clamp(way[i].X, 0, Space.Width * 128 - 1), Math.Clamp(way[i].Y, 0, Space.Height * 128 - 1), Math.Clamp(way[i].Z, MapObject.MinZ, MapObject.MaxZ));
                Nonfixed.SetLink(m, link + i);
                actionMarkers.Add(m);
            }
            return ask with { B = ask.B & 0x7F | link << 7, To = null };
        }

        /// <summary>
        /// The markers for a walk. A character sees 10 points far, and goes round from the last marker to the first when it is
        /// that near: so a longer way starts at a marker where the character stands. They stop 64 units before a marker.
        /// </summary>
        public static List<(int X, int Y, int Z)> MarkersTo(Vector3 from, (int X, int Y, int Z) to)
        {
            var way = new List<(int X, int Y, int Z)>();
            var goal = new Vector3(to.X, to.Y, to.Z);
            float far = Math.Max(MathF.Abs(to.X - from.X), MathF.Abs(to.Y - from.Y));
            if (far > MarkerReach && far <= MarkerReach + 24)
            {
                // a hair too far for one: that one nearer, which nobody sees, since they stop half a point before it anyway
                var p = Vector3.Lerp(from, goal, (MarkerReach - 2) / far);
                return new() { ((int)p.X, (int)p.Y, (int)p.Z) };
            }
            if (far > MarkerReach)
            {
                int n = (int)MathF.Ceiling((far + Behind) / MarkerStep);
                for (int i = 0; i < n; i++)
                {
                    // the first a little behind them (they are there already), so that it is out of sight from the last
                    var p = Vector3.Lerp(from, goal, (i * (far + Behind) / n - Behind) / far);
                    way.Add(((int)p.X, (int)p.Y, (int)p.Z));
                }
            }
            way.Add(to);
            return way;
        }

        /// <summary>The first of so many links in a row that fit in an activity's target, with none in use beside them.</summary>
        int FreeTargets(int count)
        {
            var used = Nonfixed.Objects.Where(o => !o.Removed).Select(o => o.Link).ToHashSet();
            for (int l = MaxTarget - count; l > 1; l--)
                if (Enumerable.Range(l - 1, count + 2).All(x => !used.Contains(x))) return l;
            throw new InvalidOperationException("No link numbers up to 511 are free on this map.");
        }

        /// <summary>Inside an edit: removes the markers made for an action, unless another action of the scene goes to them.</summary>
        void DropMarkers(SceneRun run, SceneAction a)
        {
            if (a.Command != SceneAction.Activity || a.Doing is not (SceneAction.Walk or SceneAction.Turn) || a.Target == 0) return;
            if (run.Actions.Any(x => (x.Slot, x.OpIndex) != (a.Slot, a.OpIndex) && x.Command == SceneAction.Activity && x.Target == a.Target)) return;
            for (int link = a.Target; actionMarkers.FirstOrDefault(m => !m.Removed && m.Map == Nonfixed && m.Link == link) is { } m; link++) Nonfixed.Remove(m);
        }
    }
}
