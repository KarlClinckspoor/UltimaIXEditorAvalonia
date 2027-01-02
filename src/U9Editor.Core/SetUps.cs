using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>
    /// Ready-made set-ups: things that take several objects, link numbers, properties and scripts, made at once and undone as one.
    /// They are wired as the game wires its own.
    /// </summary>
    public static partial class SetUps
    {
        const int LeverClass = 1022, ButtonClass = 2394, PortcullisClass = 0x409, SlidingPortcullis = 0xCD4;

        /// <summary>A thing that runs its script when it is used: a lever, a button, a switch, a plate to step on.</summary>
        public static bool IsLever(MapObject o, TypeTable types, TypeNames names) =>
            o.Map.Kind == ObjectFileKind.Nonfixed && (types?[o.Type].Usecode is LeverClass or ButtonClass or PressurePlate || names?[o.Type] is { } n && n.Split(' ').Any(w => w.ToLowerInvariant() is "lever" or "button" or "switch"));

        /// <summary>A door or a gate that a script can open.</summary>
        public static bool IsDoor(MapObject o, TypeTable types) =>
            o.Map.Kind == ObjectFileKind.Nonfixed && (o.Type == SlidingPortcullis || types?[o.Type].Usecode is 1096 or 1097 or 1098 or PortcullisClass);

        /// <summary>
        /// A lever, button or switch opens and shuts doors. They share a link number, and the lever's script sends each kind of door
        /// the order to go the other way than it is. With <paramref name="locked"/> the Avatar cannot open them by hand.
        /// </summary>
        public static string LeverOpensDoor(MapEditor ed, SceneObject lever, IReadOnlyList<SceneObject> doors, bool locked)
        {
            if (ed.Scripts == null || ed.Types == null) throw new InvalidOperationException("The game has no TRIGGERS.FLX or TYPES.DAT.");
            if (doors.Select(d => d.Source.Type == SlidingPortcullis).Distinct().Count() > 1) throw new InvalidOperationException("Sliding gates and others take different orders. Take them one at a time.");
            if (doors.Count == 0) throw new InvalidOperationException("Select a door or a gate too.");
            if (ed.Nonfixed.PropertiesOf(lever.Source).Any(p => p.Id == PropertySegment.OoTrigger && (p.A > 0 || p.B > 0))) throw new InvalidOperationException("This lever runs a script already.");
            int link = doors.Select(d => d.Source.Link).FirstOrDefault(l => l > 0);
            if (link == 0) link = ed.FreeLink();
            else if (doors.Any(d => d.Source.Link > 0 && d.Source.Link != link)) throw new InvalidOperationException("These doors have different link numbers, so something else may use them. Take them one at a time.");
            int look = Look(new[] { lever }, doors.Select(PlaceOf));
            return ed.AsOne("a lever opens a door", () =>
            {
                var ops = new List<TriggerOp>();
                if (look > TriggerOp.DefaultRange) ops.Add(RangeOp(look));
                ops.Add(new(0x1000 | TriggerOp.SetLink, 0, (ushort)link));
                // a script finds things by their class, not their type
                foreach (var kind in doors.GroupBy(d => ed.Types[d.Source.Type].Usecode))
                    ops.Add(new TriggerOp(0x1000 | TriggerOp.Activate, (ushort)kind.Key, (ushort)(kind.Key != PortcullisClass ? 2 : kind.All(d => d.Source.Type == SlidingPortcullis) ? 2 : 0x10)));
                int slot = ed.NewScript(ops);
                foreach (var d in doors) ed.SetObjectLink(d, link);
                if (lever.Source.Link == 0) ed.SetObjectLink(lever, link);          // with link number 0 the game never runs its script
                // a lever runs its two scripts in turn, a button the first
                ed.PutProperty(lever, PropertySegment.OoTrigger, slot, ed.Types?[lever.Source.Type].Usecode == ButtonClass ? 0 : slot);
                var hinged = doors.Where(d => ed.Types?[d.Source.Type].Usecode is 1096 or 1097 or 1098).ToList();
                if (locked && hinged.Count > 0) ed.SetFlags(hinged, 0x8000, true);
                return $"Done: script {slot}, link number {link}.";
            });
        }

        /// <summary>A text that opens on the screen when a thing is picked up, as the property Ribbon Text Override has it.</summary>
        public static string TextOnPickUp(MapEditor ed, SceneObject thing, string name, string text)
        {
            if (WhyNoText(ed, thing) is { } why) throw new InvalidOperationException(why);
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Write the text first.");
            return ed.AsOne("a text on picking up", () =>
            {
                int number = ed.Books.FreeNumber();
                ed.SetBook(number, $"{number}: {name}", text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                ed.PutProperty(thing, 0x5A, number, 0);
                return $"Done: book {number}.";
            });
        }

        /// <summary>Why a thing cannot say a text when it is picked up; null when it can.</summary>
        public static string WhyNoText(MapEditor ed, SceneObject thing) =>
            ed.Books == null ? "The game has no book texts."
            : thing.Kind != ObjectFileKind.Nonfixed ? "This is scenery: nobody can pick it up."
            : thing.Source.Type < 0x200 ? "Characters cannot be picked up."
            : ed.Types?[thing.Source.Type].Weight >= 254 ? "This is too heavy to be picked up." : null;

        /// <summary>One end of a way: a map and a place on it, in object units.</summary>
        public sealed record End(MapEditor Editor, Vector3 At);

        /// <summary>
        /// Two places joined both ways: at each a zone that sends the Avatar to an arrival beside the other's zone, far enough off that
        /// they do not go straight back. One undo step on each map.
        /// </summary>
        public static string ThereAndBack(End one, End other, byte[] zoneRecord, byte[] zoneSegment)
        {
            foreach (var e in new[] { one, other })
                if (e.Editor.Scripts == null || e.Editor.Nonfixed == null) throw new InvalidOperationException($"Map {e.Editor.MapNumber} has no nonfixed object file, or the game no TRIGGERS.FLX.");
            bool same = one.Editor == other.Editor;
            if (same && Vector2.Distance(new(one.At.X, one.At.Y), new(other.At.X, other.At.Y)) < 2 * Beside + Wide) throw new InvalidOperationException("The two places are too close together: leave eight points between them.");
            var segment = MapEditor.WithUsualZone(zoneSegment);
            var (landOne, landOther) = (Landing(one), Landing(other));
            int linkOne = one.Editor.FreeLink(), linkOther = same ? one.Editor.FreeLinks(2)[1] : other.Editor.FreeLink();
            void Make(End e, Vector3 land, int link, int toMap, int toLink)
            {
                // the arrival first: its number was free, and the zone takes the next one
                e.Editor.NewArrival(link, (int)land.X, (int)land.Y, (int)land.Z);
                var zone = e.Editor.NewLink(zoneRecord, segment, (int)e.At.X, (int)e.At.Y, (int)e.At.Z, toMap, toLink);
                e.Editor.SetZoneSize(zone, Wide, Wide, 256);
            }
            if (same) one.Editor.AsOne("a way there and back", () =>
            {
                one.Editor.NewArrival(linkOther, (int)landOther.X, (int)landOther.Y, (int)landOther.Z);
                Make(one, landOne, linkOne, one.Editor.MapNumber, linkOther);
                var back = one.Editor.NewLink(zoneRecord, segment, (int)other.At.X, (int)other.At.Y, (int)other.At.Z, one.Editor.MapNumber, linkOne);
                one.Editor.SetZoneSize(back, Wide, Wide, 256);
                return "";
            });
            else
            {
                one.Editor.AsOne("a way there and back", () => { Make(one, landOne, linkOne, other.Editor.MapNumber, linkOther); return ""; });
                other.Editor.AsOne("a way there and back", () => { Make(other, landOther, linkOther, one.Editor.MapNumber, linkOne); return ""; });
            }
            return same ? "Done: two zones and two arrivals." : $"Done: a zone and an arrival on map {one.Editor.MapNumber} and on map {other.Editor.MapNumber}.";
        }

        const int Beside = 400, Wide = 256;

        /// <summary>Beside a zone, where the ground is most level with it: that is where one comes out.</summary>
        static Vector3 Landing(End e)
        {
            var ground = e.Editor.GroundZ((int)e.At.X, (int)e.At.Y);
            bool onGround = MathF.Abs(e.At.Z - ground) <= 32;
            Vector3 best = default;
            float least = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                var way = new Vector2(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4));
                var p = new Vector2(e.At.X, e.At.Y) + way * Beside;
                if (p.X < 128 || p.Y < 128 || p.X > (e.Editor.Raster.Width - 2) * 128 || p.Y > (e.Editor.Raster.Height - 2) * 128) continue;
                float z = onGround ? e.Editor.GroundZ((int)p.X, (int)p.Y) : e.At.Z, steep = 0;
                if (onGround)
                    for (int k = 1; k <= 4; k++) steep = MathF.Max(steep, MathF.Abs(e.Editor.GroundZ((int)(e.At.X + way.X * Beside * k / 4), (int)(e.At.Y + way.Y * Beside * k / 4)) - e.At.Z));
                // something solid at that place counts as a slope would
                float crowd = e.Editor.Objects.All.Count(o => !o.Source.Removed && (o.Source.Flags & 2) != 0 && MathF.Abs(o.Source.MapX - p.X) < 100 && MathF.Abs(o.Source.MapY - p.Y) < 100 && o.Source.Z > z - 64 && o.Source.Z < z + 200);
                if (onGround && e.Editor.Terrain != null && z < e.Editor.Terrain.WaterHeight * 4) crowd += 10;
                if (steep + 200 * crowd < least) (best, least) = (new Vector3(p, z), steep + 200 * crowd);
            }
            if (least == float.MaxValue) throw new InvalidOperationException("There is no room beside that place.");
            return best;
        }

        /// <summary>
        /// Things that show only while the Avatar is inside: a detector zone round <paramref name="low"/> to <paramref name="high"/>, and the same
        /// link number for the zone and the things, from those that the game clears when a thing is taken, so that it stays with its taker.
        /// </summary>
        public static string OnlyIndoors(MapEditor ed, IReadOnlyList<SceneObject> things, Vector3 low, Vector3 high)
        {
            if (ed.Scripts == null || ed.Nonfixed == null) throw new InvalidOperationException("This map has no nonfixed object file, or the game no TRIGGERS.FLX.");
            var inside = things.Where(t => CanHide(t, ed.Types)).ToList();
            if (inside.Count == 0) throw new InvalidOperationException("None of these can be hidden: scenery cannot, nor doors, what is locked, and things that have a link number already.");
            var used = ed.Nonfixed.Objects.Where(o => !o.Removed).Select(o => o.Link).ToHashSet();
            int link = Enumerable.Range(MapEditor.FirstWipedLink, MapEditor.LastWipedLink - MapEditor.FirstWipedLink + 1).Where(l => !used.Contains(l)).DefaultIfEmpty(-1).First();
            if (link < 0) throw new InvalidOperationException("No link number is free.");
            var record = ed.TemplateFor(ObjectFileKind.Nonfixed, Spawns.DetectorType) ?? throw new InvalidOperationException("The game has no detector zone to copy.");
            var (size, middle) = (high - low, (low + high) / 2);
            if (MathF.Max(size.X, size.Y) + 128 > 255 * 63) throw new InvalidOperationException("That is too large for one zone.");
            int look = Reach(new[] { middle }, inside.Select(PlaceOf));
            return ed.AsOne("show only indoors", () =>
            {
                var zone = ed.AddNonfixed(MapEditor.Awake(record), "new detector zone", (int)middle.X, (int)middle.Y, (int)low.Z - 32);
                ed.Rotate(zone, Quaternion.Identity);
                ed.SetObjectLink(zone, link);
                uint area = MapEditor.ZoneArea((int)size.X + 128, (int)size.Y + 128, (int)size.Z + 128, 0);      // 0: it runs its scripts, for the Avatar only
                ed.PutProperty(zone, PropertySegment.TriggerArea, (int)(area & 0xFFFF), (int)(area >> 16));
                int Made(TriggerOp op) => ed.NewScript(look > TriggerOp.DefaultRange ? new[] { RangeOp(look), op } : new[] { op });
                int show = Made(new TriggerOp(0x100A, TriggerOp.AnyType, 0x4000)), hide = Made(new TriggerOp(0x1009, TriggerOp.AnyType, 0));
                ed.PutProperty(zone, PropertySegment.OoTrigger, show, hide);
                ed.SetObjectLinks(inside, link);
                ed.SetFlags(inside, StandingGround.AbsentFlags, true);
                int left = things.Count - inside.Count;
                return $"Done: {inside.Count} {(inside.Count == 1 ? "thing shows" : "things show")} only while the Avatar is there{(left > 0 ? $"; {left} always show, as they are scenery, people, doors, locked or have a link number already" : "")}.";
            });
        }

        /// <summary>Whether a detector zone could show and hide it, without taking a link number from it that something else uses.</summary>
        /// <remarks>Not a door, which belongs to the house, nor what is locked: its key would no longer fit with another link number.</remarks>
        public static bool CanHide(SceneObject o, TypeTable types) => !IsDoor(o.Source, types) && !(KeysAndLocks.HasLock(o.Source.Type, types) && (o.Source.Flags & KeysAndLocks.LockFlag) != 0) && o.Kind == ObjectFileKind.Nonfixed && o.Source.Type >= 0x200 && o.Source.Link == 0 && TypeCatalog.HelperName(o.Source.Type) == null;
    }

    public sealed partial class MapEditor
    {
        /// <summary>Does several edits as one undo step; when one is refused, those before it are taken back.</summary>
        public T AsOne<T>(string description, Func<T> action)
        {
            if (InStroke) EndStroke();
            int from = undo.Count;
            try
            {
                var r = action();
                OneStep(undo.Skip(from).Select(s => s.Id).ToList(), description);
                return r;
            }
            catch
            {
                while (undo.Count > from) Undo();
                redo.Clear();
                throw;
            }
        }

        /// <summary>Puts ops into a free script slot, with an end.</summary>
        internal int NewScript(IEnumerable<TriggerOp> ops)
        {
            int slot = Scripts.FreeSlot();
            SetScriptOps(slot, ops.ToArray());
            return slot;
        }

        /// <summary>Sets an object's property, or adds it.</summary>
        internal void PutProperty(SceneObject o, int id, int a, int b)
        {
            if (Nonfixed.PropertiesOf(o.Source).FirstOrDefault(p => p.Id == id) is { } there) Apply(Nonfixed, $"change {PropertyNames.NameOf(id)}", () => { Nonfixed.SetProperty(o.Source, there, a, b); return 0; });
            else AddProperty(o, o.Source, id, a, b);
        }

        internal SceneObject AddNonfixed(byte[] record, string what, int x, int y, int z) =>
            Objects.Of(Apply(Nonfixed, what, () => Nonfixed.Add(record, null, x, y, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ))));
    }
}
