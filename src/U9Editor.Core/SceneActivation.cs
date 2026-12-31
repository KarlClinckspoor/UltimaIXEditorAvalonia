using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>A light with flames that a script puts on or out: braziers, torches, candles.</summary>
    /// <param name="Flame">The type whose model is its flame; 0 for none (the light itself looks different).</param>
    /// <param name="Count">How many flames it has at the most, one for each flame mark of its model.</param>
    /// <param name="Up">How far above the object its light is, in object units like <paramref name="Radius"/>.</param>
    public sealed record SceneFlame(SceneActor Actor, int Flame, int Count, float Up, Vector3 Colour, float Radius, SceneTrack<bool> Lit);

    /// <summary>
    /// What script command 01 ("activate") does to objects: gates, doors, lifts, force fields and lights, as the game's
    /// handlers of usecode event 2 do it (docs/exe-research.md, "Activated objects").
    /// </summary>
    public sealed partial class SceneRun
    {
        const int Portcullis = 0x409, SlidingPortcullis = 0xCD4, ForceField = ForceFieldType, LightArea = 0x1495, LiftClass = 0x7F0, HomeProperty = 0x3D;
        internal const int ForceFieldType = 0x8EB;
        // the object's flags: on, open or raised; under way (gates, lifts); open (doors) or under way (sliding gates)
        const uint On = 0x4000, UnderWay = 0x8000, Open = 0x20000, Fixed = 1;
        const float RaisedBy = 124, GateStep = 3.2f, SlidesPerMs = 0.05f;
        const int GateSteps = 39, DoorStaysOpenMs = 30000;

        /// <summary>Lights that scripts put on or out.</summary>
        public List<SceneFlame> Flames { get; } = new();

        static int PropertyOf(MapObject o, int id) => o?.Map.PropertiesOf(o).Find(p => p.Id == id)?.Offset32 ?? 0;

        /// <summary>Whether what an activated object does is worked out here.</summary>
        bool Activate(SceneActor a, int order)
        {
            int cls = world.ClassOf(a.Type);
            if (a.Type == SlidingPortcullis) SlideGate(a, order & 3);
            else if (cls == Portcullis) RaiseGate(a, order);
            else if (cls is 0x448 or 0x449 or 0x44A) SwingDoor(a, order);
            else if (cls == LiftClass) return OrderLift(a, order);
            else if (a.Type == ForceField) SetField(a, order);
            else if (a.Type == LightArea) return order != 0;    // put out: as the view shows it anyway
            else return SetLight(a, order);
            return true;
        }

        /// <summary>A sound of the object's own, by the name of its category.</summary>
        void Sounds(SceneActor a, string name, bool loop = false) => Hear(loop ? SceneEventKind.LoopSound : SceneEventKind.Sound, a, OwnSound, name);
        /// <summary>The value of a sound event that names a category of the object's own template.</summary>
        internal const int OwnSound = -1;
        /// <summary>The value of one that names a category of the template all lights use, "Torch".</summary>
        internal const int LightSound = -2;
        void Silence(SceneActor a) => Hear(SceneEventKind.StopSound, a, 0);

        // ---- gates

        /// <summary>Where the game puts a gate when it comes into the world: as its flags say, from its place when shut.</summary>
        internal static Vector3 GatePlace(MapObject o, int cls, Vector3 at, Quaternion rotation)
        {
            if (o.Type == SlidingPortcullis)
                return (o.Flags & On) != 0 ? GateHome(o, at) + GateWay(o.Flags, rotation) : GateHome(o, at);
            if (cls != Portcullis) return at;
            int shut = PropertyOf(o, HomeProperty);
            return at with { Z = (shut == 0 ? at.Z : shut) + ((o.Flags & On) != 0 ? RaisedBy : 0) };
        }

        static Vector3 GateHome(MapObject o, Vector3 at) => PropertyOf(o, HomeProperty) is var x && x == 0 ? at
            : new Vector3(BitConverter.Int32BitsToSingle(x), BitConverter.Int32BitsToSingle(PropertyOf(o, 0x41)), BitConverter.Int32BitsToSingle(PropertyOf(o, 0x40)));

        /// <summary>Which way a sliding gate opens, and how far, by its options.</summary>
        static Vector3 GateWay(uint flags, Quaternion rotation) => Vector3.Transform((flags & 0x18000) switch
        {
            0x8000 => new Vector3(0, 0, -240), 0x10000 => new Vector3(180, 0, 0), 0x18000 => new Vector3(-180, 0, 0), _ => new Vector3(0, 0, 180),
        }, rotation);

        /// <summary>Order: 1 down (else up), 0x10 the other way than it is; bits 1 and 2 how fast.</summary>
        void RaiseGate(SceneActor a, int order)
        {
            if ((a.Flags & UnderWay) != 0) return;
            bool raised = (a.Flags & On) != 0, down = (order & 0x10) != 0 ? raised : (order & 1) != 0;
            if (down != raised) return;
            int step = 100 / (((order >> 1) & 3) + 1);
            float from = a.Position.At(now).Z;
            // it always counts from its place when shut, although going down ends a little above it
            float low = a.ShutAt ??= PropertyOf(a.Source, HomeProperty) is var shut and not 0 ? shut : raised ? from - RaisedBy : from;
            float z = Math.Clamp(from, low, low + 125);
            int steps = (int)((down ? z - low : low - z + 125) * 0.3125f);
            float start = down ? z : low, by = down ? -GateStep : GateStep;
            double wait = 0;
            a.Flags |= UnderWay;
            int run = ++a.MoveRun;
            if (!down && steps == GateSteps)
            {
                // it starts to rise when the sound of its opening is over
                Sounds(a, "Open");
                wait = 1000 * (world.SoundSeconds(a.Source, a.Type, "Open") ?? 0);
                At(now + wait, () => { if (run == a.MoveRun) Sounds(a, "Transition", loop: true); });
            }
            else Sounds(a, "Transition", loop: true);
            var home = a.Position.At(now);
            Touch(a);
            double begin = now + wait, end = begin + Math.Max(1, steps) * step;
            a.Position.Add(begin, end, f => home with { Z = start + (int)(by * MathF.Floor((float)f * steps + 0.001f)) });
            At(end, () =>
            {
                if (run != a.MoveRun) return;
                a.Flags &= ~UnderWay;
                if (down) { Sounds(a, "Close"); a.Flags &= ~On; }
                else { Silence(a); a.Flags |= On; }
            });
        }

        /// <summary>Order: 0 open, 1 shut, 2 the other way than it is.</summary>
        void SlideGate(SceneActor a, int order)
        {
            if ((a.Flags & Open) != 0 || order == 3) return;
            bool open = (a.Flags & On) != 0;
            if (order == (open ? 0 : 1)) return;
            var from = a.Position.At(now);
            var way = GateWay(a.Flags, a.Rotation.At(now));
            var to = open ? PropertyOf(a.Source, HomeProperty) != 0 ? GateHome(a.Source, from) : from - way : from + way;
            a.Flags |= Open;
            a.Flags ^= On;
            Sounds(a, open ? "Close" : "Open", loop: true);
            MoveTo(a, to, Math.Max(1, Vector3.Distance(from, to) / SlidesPerMs), () => { Silence(a); a.Flags &= ~Open; });
        }

        // ---- doors

        /// <summary>Doors with a speed of their own: type, which way they turn (about the upright), radians a ms.</summary>
        static readonly (int Type, Vector3 Axis, float Speed)[] slowDoors =
        {
            (0x13F0, -Vector3.UnitZ, 0.000524f), (0x13F1, Vector3.UnitZ, 0.000524f), (0x125C, -Vector3.UnitZ, 0.000393f), (0x125D, Vector3.UnitZ, 0.000393f),
        };
        /// <summary>The two halves of double doors.</summary>
        static readonly (int, int)[] doorPairs =
        {
            (0x448, 0x449), (0x1407, 0x1408), (0x13F0, 0x13F1), (0x1372, 0x1373), (0xDF4, 0xDF6), (0x125C, 0x125D), (0x1066, 0x1065),
            (0xFC7, 0xFC8), (0xBC4, 0xBC5), (0x8D4, 0x8D5), (0x8CE, 0x8CF), (0x86C, 0x86B), (0x7C6, 0x1002),
        };

        /// <summary>Order: 0 open, 1 shut, 2 the other way than it is; 0x8000 the other half of a double door as well.</summary>
        void SwingDoor(SceneActor a, int order)
        {
            bool both = (order & 0x8000) != 0;
            order &= 0x7FFF;
            // the game says that a fixed door does not work, and leaves it
            if ((a.Flags & Fixed) != 0 && PropertyOf(a.Source, HomeProperty) == 0) return;
            bool open = (a.Flags & Open) != 0;
            if (order == 1) { a.DoorTimer++; a.DoorTimed = false; }
            if (order == (open ? 1 : 0) || order == 2) Swing(a, !open);
            if (order == 0 && !open && !a.DoorTimed)
            {
                a.DoorTimed = true;
                int timer = ++a.DoorTimer;
                At(now + DoorStaysOpenMs, () => { if (timer == a.DoorTimer && !a.Gone) SwingDoor(a, 1); });
            }
            if (!both) return;
            int other = doorPairs.Where(p => p.Item1 == a.Type || p.Item2 == a.Type).Select(p => p.Item1 == a.Type ? p.Item2 : p.Item1).FirstOrDefault();
            var at = a.Position.At(now);
            var half = other == 0 ? null : OfClass(world.ClassOf(other)).Where(x => x.Type == other && !x.Gone && Vector3.Distance(x.Position.At(now), at) < 300)
                .MinBy(x => Vector3.Distance(x.Position.At(now), at));
            if (half != null) SwingDoor(half, order);
        }

        void Swing(SceneActor a, bool open)
        {
            var axis = world.ClassOf(a.Type) switch { 0x448 => -Vector3.UnitZ, 0x449 => Vector3.UnitZ, _ => -Vector3.UnitY };
            float speed = 0.001571f;
            foreach (var d in slowDoors) if (d.Type == a.Type) (axis, speed) = (d.Axis, d.Speed);
            if ((a.Flags & On) != 0) axis = -axis;          // it opens to the other side
            const float quarter = MathF.PI / 2;
            var from = a.Rotation.At(now);
            Quaternion By(Quaternion q, float angle) => Quaternion.Normalize(q * Quaternion.CreateFromAxisAngle(axis, angle));
            int run = ++a.MoveRun;
            Touch(a);
            Sounds(a, "Transition");
            if (open)
            {
                a.Shut = from;
                a.Flags |= Open;
                double opened = now + quarter / speed;
                a.Rotation.Add(now, opened, f => By(from, quarter * (float)f));
                At(opened, () => { if (run == a.MoveRun) Silence(a); });
                return;
            }
            var shut = a.Shut ?? By(from, -quarter);
            double angle = 2 * Math.Acos(Math.Clamp(Math.Abs(Quaternion.Dot(from, shut)), 0, 1));
            double end = now + Math.Max(1, angle / speed);
            a.Rotation.Add(now, end, f => Quaternion.Slerp(from, shut, (float)f));
            At(end, () =>
            {
                if (run != a.MoveRun) return;
                Sounds(a, "Close");
                a.Flags &= ~Open;
            });
        }

        // ---- force fields and lights

        /// <summary>How see-through a force field is, by its state.</summary>
        internal static int FieldTranslucency(uint flags) => (flags & 0x10000) != 0 ? 255 : (flags & On) != 0 ? 0x80 : 0xE6;

        /// <summary>Order: 0 waiting (hardly seen), 1 lit up, 2 gone.</summary>
        void SetField(SceneActor a, int order)
        {
            if (order > 2) return;
            a.Flags = a.Flags & ~(On | UnderWay) | order switch { 1 => On, 2 => UnderWay, _ => 0 };
            SeeThrough(a, order switch { 1 => 0x80, 2 => 255, _ => 0xE6 });
        }

        /// <summary>Lights: types when lit and out, flame, flames, light above it, colour, radius.</summary>
        static readonly (int[] Types, int Lit, int Out, int Flame, int Count, float Up, Vector3 Colour, float Radius)[] lights =
        {
            (new[] { 0x23E, 0x23F }, 0x23F, 0x23E, 0, 0, 0, new(255, 180, 90), 400),
            (new[] { 0x35F, 0x360 }, 0x360, 0x35F, 0, 0, 0, new(255, 180, 90), 400),
            (new[] { 0x2ED }, 0x2ED, 0x2ED, 0xE14, 1, 100, new(255, 210, 50), 500),
            (new[] { 0x2EE }, 0x2EE, 0x2EE, 0xECE, 1, 100, new(255, 210, 50), 500),
            (new[] { 0x84F }, 0x84F, 0x84F, 0xECE, 1, 100, new(255, 210, 50), 500),
            (new[] { 0x5F5, 0x691, 0x693, 0x6A5 }, 0x691, 0x5F5, 0xEAD, 1, 100, new(255, 200, 90), 650),
            (new[] { 0x66D }, 0x66D, 0x66D, 0, 0, 150, new(255, 180, 90), 700),
            (new[] { 0x240 }, 0x240, 0x240, 0x130B, 1, 40, new(255, 240, 90), 400),
            (new[] { 0x35D }, 0x35D, 0x35D, 0x130B, 1, 30, new(255, 240, 90), 400),        // its light is also 50 to the side
            (new[] { 0x3B7 }, 0x3B7, 0x3B7, 0x130B, 1, 60, new(255, 240, 90), 400),
            (new[] { 0x362 }, 0x362, 0x362, 0x130C, 1, 70, new(255, 160, 40), 300),
            (new[] { 0x364 }, 0x364, 0x364, 0x130C, 1, 30, new(255, 190, 70), 300),
            (new[] { 0xAFB }, 0xAFB, 0xAFB, 0x130C, 1, 200, new(255, 190, 70), 300),
            (new[] { 0xB01 }, 0xB01, 0xB01, 0x130C, 3, 200, new(255, 225, 85), 350),
            (new[] { 0xB60, 0x1566 }, 0xB60, 0xB60, 0x130C, 1, 50, new(255, 190, 70), 300),
            (new[] { 0xB61 }, 0xB61, 0xB61, 0x130C, 3, 50, new(255, 225, 85), 350),
            (new[] { 0xBF6 }, 0xBF6, 0xBF6, 0x130C, 8, 0, new(255, 250, 140), 800),
            (new[] { 0xBFA }, 0xBFA, 0xBFA, 0x130C, 8, 0, new(255, 250, 140), 800),
            (new[] { 0xBFB }, 0xBFB, 0xBFB, 0x130C, 12, 0, new(255, 250, 140), 800),
            (new[] { 0xC38 }, 0xC38, 0xC38, 0x130C, 1, 30, new(200, 250, 255), 400),
            (new[] { 0xC47 }, 0xC47, 0xC47, 0xE14, 1, 190, new(255, 210, 50), 500),
            (new[] { 0xE36, 0xE37 }, 0xE37, 0xE36, 0, 0, 300, new(255, 180, 90), 800),
        };

        /// <summary>Order: 0 the other way than it is, 1 and 8 out, 2 lit. (4 flickers, 16 gives new fuel: not shown.)</summary>
        /// <summary>How far a light reaches: its property Radius (0x22) when it has one, else as its type (0x626780).</summary>
        static float Reach(SceneActor a, float usual) => a.Source?.Map.PropertiesOf(a.Source).Find(p => p.Id == 0x22) is { A: > 0 } p ? p.A : usual;

        bool SetLight(SceneActor a, int order)
        {
            var l = lights.FirstOrDefault(x => x.Types.Contains(a.Type));
            if (l.Types == null || order is not (0 or 1 or 2 or 8)) return false;
            bool lit = (a.Flags & On) != 0, to = order == 0 ? !lit : order == 2;
            var flame = Flames.Find(f => f.Actor == a);
            if (flame == null) Flames.Add(flame = new SceneFlame(a, l.Flame, l.Count, l.Up, l.Colour / 255, Reach(a, l.Radius), new SceneTrack<bool>(lit)));
            Touch(a);
            if (to == lit && order != 8) return true;           // one burnt out sounds and runs its script again
            flame.Lit.Set(now, to);
            a.Flags = to ? a.Flags | On : a.Flags & ~On;
            Hear(SceneEventKind.Sound, a, LightSound, to ? "Reserved 0" : "Reserved 1");
            if (l.Lit != l.Out)
            {
                a.Type = to ? l.Lit : l.Out;
                a.Model.Set(now, world.DefaultModel(a.Type));
            }
            RunScript(a, to ? 0 : 1);
            return true;
        }

        // ---- lifts

        /// <summary>
        /// Order: bits 0-1 stop, start, the other way than it is, start on another track; 2-3 how it goes on at the end
        /// (1 stops, 2 back and forth, 3 round and round); 4-7 speed in tens; 8-9 forward, back, turned round; 10-15 added
        /// to the link of the track's first marker.
        /// </summary>
        bool OrderLift(SceneActor a, int order)
        {
            if (a.Lift == null)
            {
                a.Lift = new SceneLift();
                // one with flag 0x4000 has been running since the map was loaded, where on its track is not known
                if ((a.Flags & 0x4000) != 0) a.Lift.Runs = a.Lift.Take(a.Variable != 0 ? a.Variable : a.Link, a.Position.At(now), LiftMarkers(a.Position.At(now)));
            }
            var l = a.Lift;
            l.Stand(now);
            int how = order & 3;
            bool runs = l.Runs;
            if ((order & 0xC) != 0) l.Mode = ((order >> 2) & 3) - 1;
            if (((order >> 4) & 0xF) is > 0 and var tens) l.Speed = tens * 10;
            l.Way = (order & 0x300) switch { 0x100 => 1, 0x200 => -1, 0x300 => -l.Way, _ => l.Way };
            if (how == 2) how = runs ? 0 : 1;
            bool found = true;
            if (how == 0) l.Runs = false;
            else
            {
                if (how == 3 || !l.HasTrack)
                {
                    int link = (a.Variable != 0 ? a.Variable : a.Link) + (order >> 10);
                    found = l.Take(link, a.Position.At(now), LiftMarkers(a.Position.At(now)));
                }
                if (found) l.Runs = true;
            }
            int run = ++a.MoveRun;
            Touch(a);
            if (!l.Runs)
            {
                Hold(a);
                if (runs) Silence(a);
                return found;
            }
            if (how is 1 or 3)
            {
                Sounds(a, "Reserved 0");
                At(now + 1000 * (world.SoundSeconds(a.Source, a.Type, "Reserved 0") ?? 0), () => { if (run == a.MoveRun && !(now >= l.StopsAt)) Sounds(a, "Spell FX 1", loop: true); });
            }
            double start = now, end = Math.Max(now + 1, horizon);
            var place = l.Go(start, end, a.Position.At(now), a.Rotation.At(now));
            a.Position.Add(start, end, f => place(f).Position);
            a.Rotation.Add(start, end, f => place(f).Rotation);
            foreach (var (ms, marker) in l.Ends.ToList())
                At(ms, () => { if (run == a.MoveRun && !a.Gone && !marker.Gone) RunScript(marker, 2); });
            if (l.StopsAt is { } stop) At(stop, () => { if (run == a.MoveRun) { l.Stand(now); Silence(a); } });
            return true;
        }

        List<(SceneActor Marker, Vector3 At, Quaternion Rotation)> LiftMarkers(Vector3 at) => OfClass(MarkerClass)
            .Where(m => !m.Gone && Math.Abs(m.Position.At(now).X - at.X) <= SceneLift.Reach && Math.Abs(m.Position.At(now).Y - at.Y) <= SceneLift.Reach)
            .Select(m => (m, m.Position.At(now), m.Rotation.At(now))).ToList();
    }
}
