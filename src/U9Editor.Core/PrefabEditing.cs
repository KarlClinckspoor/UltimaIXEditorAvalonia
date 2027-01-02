using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    public enum PrefabGround { None, Heights, HeightsAndTextures }

    /// <summary>How a prefab lands.</summary>
    public sealed class PasteOptions
    {
        public PrefabGround Ground = PrefabGround.HeightsAndTextures;
        /// <summary>Raise or lower the pasted ground as a whole so its edge meets the ground here (off: the heights as copied).</summary>
        public bool FitHeights = true;
        /// <summary>Over the prefab's margin the pasted heights fade into the ground here, and textures stop halfway across it.</summary>
        public bool BlendEdge = true;
        /// <summary>Move the objects' links, all by one amount, to numbers this map does not use (see <see cref="MapEditor.LinkShiftFor"/>).</summary>
        public bool NewLinks = true;
        /// <summary>Give each script the objects run a new slot (a copy), so editing one leaves the original alone.</summary>
        public bool CopyScripts = true;
        /// <summary>Delete the objects already standing inside the prefab's area (within its margin).</summary>
        public bool ClearArea;
        /// <summary>Without pasted ground: each object keeps its own height above the ground (off: all move by one height, as a building's parts must).</summary>
        public bool ObjectsFollowGround = true;
        /// <summary>
        /// Exactly where the prefab's corner goes (at its height 0) and its turn in degrees, for a part that joins another by an open
        /// end: x and row then do not count, no object of the map moves, and the ground comes along only at quarter turns.
        /// </summary>
        public (Vector3 Position, float Yaw)? Exact;
        /// <summary>What the game shows only while the Avatar is in the building stays so: for a paste where its detector zone still is.</summary>
        public bool KeepAbsent;
        /// <summary>The name of the undo step; null for the usual one.</summary>
        public string Description;
    }

    public sealed class PasteResult
    {
        public List<SceneObject> Objects = new List<SceneObject>();
        /// <summary>Objects left out: outside the map, or of a file this map has not.</summary>
        public int Skipped;
        /// <summary>Unique characters left out: a second body of one would break saved games.</summary>
        public int People;
        public int Cleared;
        public int LinkShift;
        public Dictionary<int, int> Slots = new Dictionary<int, int>();
        /// <summary>The ground's height change (point heights) when fitted.</summary>
        public int HeightOffset;
        public bool GroundPasted;
        /// <summary>Textures the pasted ground uses (texture, frame), so a view can load any it lacks.</summary>
        public HashSet<(int Texture, int Frame)> Textures = new HashSet<(int, int)>();
        public List<string> Notes = new List<string>();
    }

    public sealed partial class MapEditor
    {
        /// <summary>
        /// Pastes a prefab with its first point at (x, row): ground, objects (each a whole tree: properties, chains and
        /// contents) and copies of their scripts, as one undo step. Objects of the map already on the pasted ground go
        /// up and down with it, as with a terrain stroke.
        /// </summary>
        public PasteResult PastePrefab(Prefab p, int x, int row, PasteOptions opt)
        {
            if (InStroke) EndStroke();
            opt ??= new PasteOptions();
            var res = new PasteResult();
            var exact = opt.Exact;
            var objects = p.Objects;
            bool square = true;
            if (exact is { } to)
            {
                int quarters = (int)MathF.Round(to.Yaw / 90);
                square = MathF.Abs(to.Yaw - quarters * 90) < 0.01f;
                foreach (var o in objects)
                    if ((o.Kind == ObjectFileKind.Nonfixed ? Nonfixed : Fixed) is { } file && !OnMap(file, ExactPlace(o))) throw new InvalidOperationException("A part of it would be outside the map.");
                // the ground's corner after the turn, at the nearest point
                var corner = new Vector2(to.Position.X, to.Position.Y) - (((quarters % 4) + 4) % 4) switch { 1 => new Vector2((p.Height - 1) * 128, 0), 2 => new Vector2((p.Width - 1) * 128, (p.Height - 1) * 128), 3 => new Vector2(0, (p.Width - 1) * 128), _ => default };
                (x, row) = ((int)MathF.Round(corner.X / 128), (int)MathF.Round(corner.Y / 128));
                if (square) p = p.Turned(quarters);
                else if (p.HasGround && opt.Ground != PrefabGround.None) res.Notes.Add("its ground was left out, as ground turns by quarter turns only");
            }
            Vector3 ExactPlace(PrefabObject o) => exact.Value.Position + KitCatalog.ToMap(new Vector3(o.X, o.Y, o.Z), exact.Value.Yaw);
            int W = p.Width, H = p.Height, rw = Raster.Width, rh = Raster.Height;
            if (exact == null) if (x + W <= 0 || row + H <= 0 || x >= rw || row >= rh) throw new InvalidOperationException("The prefab would land outside the map.");

            bool ground = p.HasGround && square && opt.Ground != PrefabGround.None && Terrain != null;
            if (p.HasGround && opt.Ground != PrefabGround.None && Terrain == null) res.Notes.Add("this map's terrain cannot be edited, so the ground was left out");
            var change = new TerrainChange();
            if (ground) PasteGround(p, x, row, opt, change, res);

            bool In(int i, int j) => x + i >= 0 && row + j >= 0 && x + i < rw && row + j < rh;
            pendingScripts = new List<(int, TriggerOp[], TriggerOp[])>();
            var maps = new[] { Fixed, Nonfixed }.Where(m => m != null).ToList();
            foreach (var m in maps) m.BeginEdit("paste prefab");
            var added = new List<MapObject>();
            var made = new Dictionary<int, MapObject>();
            try
            {
                int ux0 = (x + p.Margin) * 128, uy0 = (row + p.Margin) * 128, ux1 = (x + W - 1 - p.Margin) * 128, uy1 = (row + H - 1 - p.Margin) * 128;
                if (opt.ClearArea && exact == null)
                    foreach (var m in maps)
                        foreach (var o in m.Objects.Where(o => !o.Removed && o.MapX >= ux0 && o.MapX <= ux1 && o.MapY >= uy0 && o.MapY <= uy1).ToList())
                        { m.Remove(o); res.Cleared++; }
                if (!change.IsEmpty && exact == null)
                    foreach (var m in maps)
                        foreach (var (o, z) in FollowMoves(change, new TerrainBrush(), m)) o.MoveTo(o.MapX, o.MapY, z);

                // links: the prefab's ordinary links move up together above the map's highest
                var links = p.Objects.Where(o => o.Kind == ObjectFileKind.Nonfixed).SelectMany(o => o.Tree.Inside.Prepend(o.Tree)).Select(t => t.Link)
                             .Concat(p.Objects.Where(o => o.Kind == ObjectFileKind.Nonfixed).SelectMany(o => o.Tree.Inside.Prepend(o.Tree)).SelectMany(t => t.Properties()).Where(q => q.Id == PropertyNames.CreatureLink).Select(q => q.A))     // a generator gives it to what it makes later
                             .Where(l => l > 0 && l < 0xF000).ToHashSet();
                int shift = 0;
                if (opt.NewLinks && links.Count > 0 && Nonfixed != null) shift = LinkShiftFor(links);
                res.LinkShift = shift;

                // scripts: a copy each (or the slot shared when it still holds what was copied)
                var slotMap = new Dictionary<int, int>();
                if (Scripts != null)
                    foreach (var kv in p.Scripts.OrderBy(k => k.Key))
                    {
                        if (!p.Objects.Any(o => Prefab.SlotsOf(o.Tree).Any(s => s.Slot == kv.Key))) continue;
                        bool same = Scripts.IsUsed(kv.Key) && Scripts[kv.Key].SequenceEqual(kv.Value);
                        var starts = p.Objects.SelectMany(o => Prefab.SlotsOf(o.Tree).Any(s => s.Slot == kv.Key) ? o.Tree.Inside.Prepend(o.Tree).Select(t => t.Link).Take(1) : []).ToList();
                        var safe = WithoutLostOffset(kv.Value, starts, p, links, shift);
                        bool lost = !safe.SequenceEqual(kv.Value);
                        if (lost) res.Notes.Add($"script {kv.Key}: the map change no longer keeps the Avatar's offset (KEEP_OFFSET), because its marker is not with the copy");
                        if (!opt.CopyScripts && same && !lost) continue;
                        var ops = RelinkScript(safe, links, shift, starts.Count > 0 && starts.All(links.Contains), n => res.Notes.Add($"script {kv.Key}: {n}"));
                        int slot = Scripts.FreeSlot();
                        SetScript(slot, ops);
                        slotMap[kv.Key] = slot;
                        if (!opt.CopyScripts && !same) res.Notes.Add($"script {kv.Key} has changed since the prefab was copied: the paste uses a copy of the old one in slot {slot}");
                    }
                res.Slots = slotMap;
                if (Scripts == null && p.Scripts.Count > 0) res.Notes.Add("there is no TRIGGERS.FLX, so the objects' scripts were not copied");

                int dz = 0;
                if (!ground && !opt.ObjectsFollowGround && p.Objects.Count > 0)
                {
                    // one height change for all: the ground's mean change under them
                    var inside = p.Objects.Where(o => In(o.X / 128, o.Y / 128)).ToList();
                    if (inside.Count > 0) dz = (int)Math.Round(inside.Average(o => GroundZ(x * 128 + o.X, row * 128 + o.Y) - o.GroundZ));
                }
                for (int at = 0; at < objects.Count; at++)
                {
                    var po = objects[at];
                    var map = po.Kind == ObjectFileKind.Fixed ? Fixed : Nonfixed;
                    if (po.Kind == ObjectFileKind.Nonfixed && (po.Tree.Type == 0 || WhyOneBody(Characters, po.Tree.Type) != null)) { res.People++; continue; }
                    int mx = x * 128 + po.X, my = row * 128 + po.Y;
                    if (exact != null) (mx, my) = ((int)MathF.Round(ExactPlace(po).X), (int)MathF.Round(ExactPlace(po).Y));
                    if (map == null || mx < 0 || my < 0 || mx >= map.Width * ObjectMap.ChunkUnits || my >= map.Height * ObjectMap.ChunkUnits ||
                        mx >= rw * 128 || my >= rh * 128) { res.Skipped++; continue; }
                    var t = po.Tree.Clone();
                    if (opt.KeepAbsent && po.Absent) BinaryPrimitives.WriteUInt32LittleEndian(t.Record.AsSpan(0x14), BinaryPrimitives.ReadUInt32LittleEndian(t.Record.AsSpan(0x14)) | StandingGround.AbsentFlags);
                    if (po.Kind == ObjectFileKind.Nonfixed && shift != 0) ShiftLinks(t, links, shift);
                    foreach (var s in Prefab.SlotsOf(t).ToList())
                        if (slotMap.TryGetValue(s.Slot, out int ns)) t.SetParam(s.Segment, s.Place, s.Which, ns);
                    if (exact is { Yaw: not 0 }) Prefab.SetRotation(t.Record, Turned(Prefab.RotationOf(t.Record), exact.Value.Yaw));
                    int z = exact != null ? (int)MathF.Round(ExactPlace(po).Z) : ground || opt.ObjectsFollowGround ? po.Z - po.GroundZ + GroundZ(mx, my) : po.Z + dz;
                    added.Add(made[at] = map.AddTree(t, mx, my, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ)));
                }
            }
            catch
            {
                foreach (var m in maps) { var partial = m.EndEdit(); if (partial != null) m.Undo(partial); }
                foreach (var sc in Enumerable.Reverse(pendingScripts)) Scripts.Set(sc.Slot, sc.Before);
                pendingScripts = null;
                if (!change.IsEmpty) ApplyTerrain(change, after: false);
                throw;
            }
            var edits = new List<(ObjectMap, ObjectEdit)>();
            foreach (var m in maps) { var e = m.EndEdit(); if (e != null) edits.Add((m, e)); }
            var scripts = pendingScripts;
            pendingScripts = null;
            if (edits.Count == 0 && change.IsEmpty && scripts.Count == 0) return res;
            undo.Add(new Step
            {
                Description = opt.Description ?? $"paste {Count(added.Count)}", Terrain = change.IsEmpty ? null : change,
                Follow = edits.Count > 0 ? edits : null, Scripts = scripts.Count > 0 ? scripts : null,
            });
            redo.Clear();
            if (!change.IsEmpty) terrainVersion++;
            if (scripts.Count > 0) { scriptVersion++; RaiseScriptsEdited(); }
            foreach (var (m, e) in edits) { Bump(m, +1); Publish(e); }
            foreach (var g in p.Groups.Select(g => g.Where(made.ContainsKey).Select(i => made[i]).ToList()).Where(g => g.Count > 1)) { groups.Add(g); GroupsChanged = true; }
            res.Objects = added.Select(o => Objects.Of(o)).Where(o => o != null).ToList();
            return res;
        }

        /// <summary>
        /// Moves an object's links that are among <paramref name="links"/>, also those of what is inside it and those kept in
        /// properties: Creature Link Num (A: the link the generator gives each creature it makes), Path Egg Follow Link (A)
        /// and Highway Links (A and B: the markers either way).
        /// </summary>
        static void ShiftLinks(ObjectTree tree, ICollection<int> links, int shift)
        {
            foreach (var t in tree.Inside.Prepend(tree))
            {
                if (links.Contains(t.Link)) t.Link += shift;
                foreach (var q in t.Properties().ToList())
                {
                    if (q.Id is not (PropertyNames.CreatureLink or PropertyNames.PathFollowLink or PropertyNames.HighwayLinks)) continue;
                    if (links.Contains(q.A)) t.SetParam(q.Segment, q.Place, 0, q.A + shift);
                    if (q.Id == PropertyNames.HighwayLinks && links.Contains(q.B)) t.SetParam(q.Segment, q.Place, 1, q.B + shift);
                }
            }
        }

        /// <summary>
        /// How far to move a prefab's links so that none of them, nor 15 either side (the reach of a script's link
        /// offset), meets a link this map's nonfixed objects use: 0 when they are free as they are (a paste onto
        /// another map often is), else the smallest shift up that finds them room.
        /// </summary>
        public int LinkShiftFor(ICollection<int> links)
        {
            if (links.Count == 0 || Nonfixed == null) return 0;
            const int reach = 15, top = 0xF000;
            var blocked = new bool[top + reach + 1];
            var used = Nonfixed.Objects.Select(o => o.Link)
                .Concat(Nonfixed.Objects.SelectMany(o => Nonfixed.PropertiesOf(o)).Where(q => q.Id == PropertyNames.CreatureLink).Select(q => q.A))
                .Concat(Nonfixed.Objects.SelectMany(o => Nonfixed.ContentsOf(o)).Select(o => o.Link));
            foreach (int l in used.Distinct())
            {
                if (l <= 0 || l >= top) continue;
                for (int k = Math.Max(0, l - reach); k <= l + reach; k++) blocked[k] = true;
            }
            int lo = links.Min(), hi = links.Max();
            for (int s = 0; hi + s < top; s++)
                if (links.All(l => !blocked[l + s])) return s;
            return FreeLink() - lo;
        }

        void PasteGround(Prefab p, int x, int row, PasteOptions opt, TerrainChange change, PasteResult res)
        {
            int W = p.Width, H = p.Height, rw = Raster.Width, rh = Raster.Height;
            bool In(int i, int j) => x + i >= 0 && row + j >= 0 && x + i < rw && row + j < rh;
            int offset = 0;
            if (opt.Exact is { } to) offset = (int)MathF.Round(to.Position.Z / 4);          // 4 object units are one of the ground's
            else if (opt.FitHeights)
            {
                // the patch's outer ring against the ground it lands on
                double here = 0, there = 0; int n = 0;
                for (int j = 0; j < H; j++)
                    for (int i = 0; i < W; i++)
                    {
                        if (i != 0 && j != 0 && i != W - 1 && j != H - 1) continue;
                        if (!In(i, j)) continue;
                        here += Raster.Points[x + i + (row + j) * rw] & 0xFFF;
                        there += p.Heights[i + j * W];
                        n++;
                    }
                if (n > 0) offset = (int)Math.Round((here - there) / n);
            }
            res.HeightOffset = offset;
            float Weight(int i, int j)
            {
                if (!opt.BlendEdge || p.Margin <= 0) return 1;
                int d = Math.Min(Math.Min(i, j), Math.Min(W - 1 - i, H - 1 - j));
                float t = Math.Clamp(d / (float)p.Margin, 0, 1);
                return t * t * (3 - 2 * t);
            }
            bool textures = opt.Ground == PrefabGround.HeightsAndTextures;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    if (!In(i, j)) continue;
                    int at = x + i + (row + j) * rw;
                    uint before = Raster.Points[at];
                    float w = Weight(i, j);
                    int here = (int)(before & 0xFFF), pasted = Math.Clamp(p.Heights[i + j * W] + offset, 0, TerrainPoint.MaxHeight);
                    int hgt = Math.Clamp((int)MathF.Round(here + (pasted - here) * w), 0, TerrainPoint.MaxHeight);
                    uint after = (before & ~0xFFFu) | (uint)hgt;
                    // a quad takes the prefab's texture where all four corners are at least halfway into the prefab
                    if (textures && i < W - 1 && j < H - 1 &&
                        (!opt.BlendEdge || Math.Min(Math.Min(Weight(i, j), Weight(i + 1, j)), Math.Min(Weight(i, j + 1), Weight(i + 1, j + 1))) >= 0.5f))
                    {
                        uint q = p.Quads[i + j * (W - 1)];
                        after = q | (uint)hgt;
                        res.Textures.Add(((int)(q >> 22), (int)((q >> 16) & 0xF)));
                    }
                    if (after == before) continue;
                    change.Points[at] = (before, after);
                    change.Grow(x + i, row + j);
                    Terrain.SetPoint(x + i, row + j, new TerrainPoint(after));
                }
            if (change.IsEmpty) return;
            res.GroundPasted = true;
            Raster.Refresh(Terrain, change.X0, change.Y0, change.X1 - change.X0 + 1, change.Y1 - change.Y0 + 1);
            TerrainEdited?.Invoke(change.X0, change.Y0, change.X1 - change.X0 + 1, change.Y1 - change.Y0 + 1);
        }

        /// <summary>
        /// Map changes that keep the Avatar's offset (<see cref="MapLink.KeepOffset"/>) need a marker with the arrival's link
        /// less one on this map, near the door: without one the game crashes, with a far one the Avatar arrives far off. The
        /// flag stays only when the prefab brings that marker, under that number, and the map has no other.
        /// </summary>
        TriggerOp[] WithoutLostOffset(TriggerOp[] ops, List<int> starts, Prefab p, ICollection<int> links, int shift)
        {
            const int keep = MapLink.KeepOffset << 8;
            if (!ops.Any(o => o.Command == TriggerOp.ChangeMap && (o.B & keep) != 0)) return ops;
            bool Marked(int link) =>
                p.Objects.Count(o => o.Kind == ObjectFileKind.Nonfixed && o.Tree.Type == MapLink.ArrivalType && o.Tree.Link + (links.Contains(o.Tree.Link) ? shift : 0) == link) == 1 &&
                Nonfixed?.Objects.Any(o => !o.Removed && o.Type == MapLink.ArrivalType && o.Link == link) != true;
            var r = (TriggerOp[])ops.Clone();
            var current = starts.ToList();
            for (int i = 0; i < r.Length; i++)
            {
                for (int k = 0; k < current.Count; k++) current[k] = MapLinks.After(r[i], current[k]);
                if (r[i].Command != TriggerOp.ChangeMap || (r[i].B & keep) == 0) continue;
                if (current.Count == 0 || !current.All(l => Marked(l + r[i].LinkOffset - 1))) r[i] = r[i].WithB(r[i].B & ~keep);
            }
            return r;
        }

        /// <summary>
        /// The link number an op carries in its B besides op 0x11: its place, its largest value, and what it is for. Null when
        /// it has none (also: 0, which means none for all of these).
        /// </summary>
        static (int Shift, int Max, string Name)? LinkIn(TriggerOp op)
        {
            (int Shift, int Max, string Name)? f = op.Command switch
            {
                0x02 => (0, 0xFFFF, "link ="),
                0x1B => (8, 0xFF, "glide_to"),
                0x1C => (4, 0xFFF, "put_at"),
                0x1E => (0, 0xFF, "push_to"),
                0x2F => (8, 0xFF, "if (link ...)"),
                0x39 => (0, 0x7FF, "follow_path"),
                0x49 when (op.B & 0x40) == 0 => (7, 0x1FF, "cast"),
                0x55 when (op.B & 0x8000) == 0 => (0, 0x7FFF, "fight_link"),
                0x56 => (0, 0xFFFF, "face_link"),
                _ => null,
            };
            return f is { } g && ((op.B >> g.Shift) & g.Max) != 0 ? f : null;
        }

        /// <summary>
        /// A copy of a script with the links into the prefab that it names by number moved by the links' shift. A link set just
        /// before a change to another map names the arrival there and stays; a script that changes the map with its zone's
        /// link (<paramref name="ownLinkMoves"/>: that link moves too) takes the shift off again first.
        /// </summary>
        /// <param name="note">Told about each number that has no room for the new link.</param>
        public static TriggerOp[] RelinkScript(TriggerOp[] ops, ICollection<int> links, int shift, bool ownLinkMoves = false, Action<string> note = null)
        {
            var r = (TriggerOp[])ops.Clone();
            if (shift == 0) return r;
            for (int i = 0; i < r.Length; i++)
            {
                if (LinkIn(r[i]) is not { } f) continue;
                int link = (r[i].B >> f.Shift) & f.Max;
                if (!links.Contains(link)) continue;
                if (link + shift > f.Max) note?.Invoke($"{f.Name} {link} still names the old link, for {link + shift} does not fit there (at most {f.Max})");
                else r[i] = r[i].WithB(r[i].B + (shift << f.Shift));
            }
            for (int i = 0; i < r.Length; i++)
            {
                if (r[i].Command != TriggerOp.SetLink || !links.Contains(r[i].B)) continue;
                bool toArrival = false;
                for (int k = i + 1; k < r.Length; k++)
                {
                    int c = r[k].Command;
                    if (c == TriggerOp.ChangeMap) { toArrival = (r[k].B & 0xFF) != 0; break; }
                    if (c == TriggerOp.SetLink || c == 0x12 || c == 0x57 || c == TriggerOp.End) break;
                }
                if (!toArrival) r[i] = r[i].WithB(r[i].B + shift);
            }
            if (!ownLinkMoves) return r;
            var l = new List<TriggerOp>();
            bool own = true;
            foreach (var op in r)
            {
                if (op.Command == TriggerOp.SetLink) own = false;
                if (own && op.Command == TriggerOp.ChangeMap && (op.B & 0xFF) != 0) l.Add(new TriggerOp(0x1000 | TriggerOp.AddLink, 0, (ushort)(0x8000 | shift)));
                l.Add(op);
            }
            return l.ToArray();
        }
    }
}
