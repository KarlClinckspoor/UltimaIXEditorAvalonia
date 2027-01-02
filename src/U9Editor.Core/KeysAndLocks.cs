using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>A key or something locked, and where it is. <paramref name="Owner"/> is what stands on the map: itself, or the chest or person it is in.</summary>
    public sealed record LockOrKey(int Map, MapObject Object, MapObject Owner, bool IsKey)
    {
        public int Link => Object.Link;
        public bool Inside => Owner != Object;
    }

    /// <summary>
    /// The keys and the locked doors and containers of all maps. A key fits what has its link number, on whatever map, and one without a number (0)
    /// what has none; its colour does not matter. The Avatar has only to carry it, and it is used up (mechanics notes of the decompiled game, and docs/exe-research.md).
    /// </summary>
    public sealed class KeysAndLocks
    {
        public const int KeyClass = 0x23D;
        public const uint LockFlag = 0x8000;

        public List<LockOrKey> Locks { get; } = new();
        public List<LockOrKey> Keys { get; } = new();
        readonly HashSet<(int Map, int Link)> opened = new();
        readonly ILookup<int, LockOrKey> keys, locks;

        public static bool IsKey(int type, TypeTable types) => types != null && type > 0 && type < types.Count && types[type].Usecode == KeyClass;

        /// <summary>Whether it can be locked. On lamps and zones the same flag means something else.</summary>
        public static bool CanLock(MapObject o, TypeTable types) =>
            o.Map.Kind == ObjectFileKind.Nonfixed && HasLock(o.Type, types);

        /// <summary>Whether loose things of a type have a lock.</summary>
        public static bool HasLock(int type, TypeTable types) =>
            types != null && type > 0 && type < types.Count && types[type].Usecode is 1096 or 1097 or 1098 or 590 or 1221 or 1887 or 1888 or 3321 or Containers.Bag;

        public KeysAndLocks(IEnumerable<(int Map, ObjectMap Nonfixed)> maps, TypeTable types, TriggerScripts scripts = null)
        {
            foreach (var (n, map) in maps)
            {
                if (map == null) continue;
                foreach (var o in map.Objects)
                {
                    if (o.Removed) continue;
                    foreach (var x in ObjectQuery.AllInside(o).Prepend(o))
                        if (IsKey(x.Type, types)) Keys.Add(new LockOrKey(n, x, o, true));
                        else if ((x.Flags & LockFlag) != 0 && CanLock(x, types)) Locks.Add(new LockOrKey(n, x, o, false));
                    // a lever that orders a class of doors about: it opens what is locked as well
                    if (o.Link == 0 || scripts == null || o.Properties is not { } p) continue;
                    foreach (int s in p.TriggerSlots().Where(s => s > 0 && s < scripts.Count && scripts.IsUsed(s)))
                    {
                        int link = o.Link;          // its own, until the script names another
                        foreach (var op in scripts[s])
                            if (op.Command == TriggerOp.SetLink) link = op.B;
                            else if (op.Command == TriggerOp.Activate && op.A is 1096 or 1097 or 1098 && link > 0) opened.Add((n, link));
                    }
                }
            }
            keys = Keys.ToLookup(k => k.Link);
            locks = Locks.ToLookup(k => k.Link);
        }

        /// <summary>What fits: the keys of something locked, or what a key opens. Those of the same map come first.</summary>
        public IReadOnlyList<LockOrKey> Fitting(LockOrKey x) => (x.IsKey ? locks : keys)[x.Link].OrderBy(k => k.Map != x.Map).ToList();

        /// <summary>Whether a script with its link number on its map gives doors orders, so that it may open without a key.</summary>
        public bool ByScript(LockOrKey x) => !x.IsKey && x.Link != 0 && opened.Contains((x.Map, x.Link));

        public bool Uses(int link) => keys.Contains(link) || locks.Contains(link);

        /// <summary>
        /// Locks things and makes a key for them, on the map or inside <paramref name="into"/>; one undo step. They keep the link number they
        /// have, as scripts may use it; without one they get a number that no key and no lock of any map has.
        /// </summary>
        public string MakeKey(MapEditor ed, IReadOnlyList<SceneObject> things, int keyType, Vector3? at, SceneObject into)
        {
            if (things.Count == 0) throw new InvalidOperationException("Select the door or chest to lock.");
            if (things.Any(t => !CanLock(t.Source, ed.Types))) throw new InvalidOperationException("Only doors, chests and bags have a lock, and only loose ones, no scenery.");
            if (!IsKey(keyType, ed.Types)) throw new InvalidOperationException("That is no key.");
            if (at == null && into == null) throw new InvalidOperationException("Say where the key is.");
            if (into != null && things.Contains(into)) throw new InvalidOperationException("The key would be locked in with what it opens.");
            var numbers = things.Select(t => (int)t.Source.Link).Where(l => l != 0).Distinct().ToList();
            if (numbers.Count > 1) throw new InvalidOperationException($"These have different link numbers ({string.Join(", ", numbers)}), so no one key fits them all. Make a key for each.");
            int link = numbers.Count == 1 ? numbers[0] : ed.FreeLinks(Keys.Count + Locks.Count + 1).First(l => !Uses(l));
            return ed.AsOne("a key and its lock", () =>
            {
                ed.SetObjectLinks(things, link);
                ed.SetFlags(things, LockFlag, true);
                if (into != null) ed.SetLinkInside(into, ed.PutInside(into, into.Source, keyType), link);
                else ed.SetObjectLink(ed.Place(ObjectFileKind.Nonfixed, keyType, (int)MathF.Round(at.Value.X), (int)MathF.Round(at.Value.Y), (int)MathF.Round(at.Value.Z)), link);
                int others = numbers.Count == 0 ? 0 : locks[link].Count(l => l.Map != ed.MapNumber || !things.Any(t => t.Source.FileOffset == l.Object.FileOffset));
                return $"Done: locked, with a key; both have link number {link}." + (others > 0 ? $" {others} more locked {(others == 1 ? "thing has" : "things have")} that number, here or on other maps: the key opens one of them, whichever the Avatar tries first." : "");
            });
        }
    }

    public sealed partial class MapEditor
    {
        /// <summary>Sets the link number of a thing inside another; one undo step.</summary>
        public void SetLinkInside(SceneObject owner, MapObject item, int link) =>
            Apply(owner.Source.Map, "change link number", () => { owner.Source.Map.SetLink(item, link); return 0; });
    }
}
