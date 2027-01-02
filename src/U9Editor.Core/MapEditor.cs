using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;

namespace U9Editor.Core
{
    /// <summary>
    /// Object editing on one map: moves, turns, copies and deletes go to the map's fixed and nonfixed files as
    /// undoable edits, and the scene (marker positions, model instances) follows. Saving writes the changed files.
    /// </summary>
    public sealed partial class MapEditor
    {
        public int MapNumber { get; }
        public ObjectMap Fixed { get; }
        public ObjectMap Nonfixed { get; }
        public SceneObjects Objects { get; }
        public MapSpace Space { get; private set; }
        public TerrainRaster Raster { get; private set; }
        /// <summary>Null when models are not shown (no sappear.flx).</summary>
        public ModelScene Models { get; set; }

        /// <summary>TRIGGERS.FLX, shared by every map's editor; null when the game has none.</summary>
        public TriggerScripts Scripts { get; set; }
        /// <summary>TYPES.DAT, for new objects' default models.</summary>
        public TypeTable Types { get; set; }
        /// <summary>Objects on the game's other maps, for new objects of a type this map has none of; may be null.</summary>
        public ObjectTemplates Templates { get; set; }

        sealed class Step
        {
            static long next;
            /// <summary>Unique for the session, so "the step on top when saved" tells changes apart.</summary>
            public readonly long Id = ++next;
            public string Description;
            /// <summary>The object edit; null for a terrain stroke.</summary>
            public ObjectMap Map;
            public ObjectEdit Edit;
            /// <summary>A terrain stroke, and the objects that went up or down with the ground.</summary>
            public TerrainChange Terrain;
            public List<(ObjectMap Map, ObjectEdit Edit)> Follow;
            /// <summary>The terrain header's water level, as stored (quarter point heights): before and after.</summary>
            public (int Before, int After)? Water;
            /// <summary>A book's title and text before and after (null: no record).</summary>
            public (int Number, (string Title, string Text)? Before, (string Title, string Text)? After)? Book;
            /// <summary>Script slots the step changed: ops before and after (empty = unused).</summary>
            public List<(int Slot, TriggerOp[] Before, TriggerOp[] After)> Scripts;
            /// <summary>TYPES.DAT fields the step changed: before and after.</summary>
            public List<(int Type, TypeField Field, int Before, int After)> Types;
            /// <summary>A model's sappear.flx record before and after.</summary>
            public (int Number, byte[] Before, byte[] After)? Model;
            /// <summary>An animation's record of anim.flx before and after.</summary>
            public (int Number, byte[] Before, byte[] After)? Animation;
            /// <summary>Textures before and after.</summary>
            public List<(int Number, U9.Formats.Bitmaps.TextureRecords Before, U9.Formats.Bitmaps.TextureRecords After)> Textures;
            /// <summary>The list of the user's own pieces before and after.</summary>
            public (ImmutableList<OwnPiece> Before, ImmutableList<OwnPiece> After)? Pieces;
            /// <summary>All of highway.dat before and after.</summary>
            public (byte[] Before, byte[] After)? Highways;
            /// <summary>A character's record of NPC.FLX.</summary>
            public (int Npc, byte[] Before, byte[] After)? Character;
            /// <summary>A type's record of TYPENAME.FLX.</summary>
            public (int Type, byte[] Before, byte[] After)? TypeName;
            /// <summary>An NPC's record of activity.flx.</summary>
            public (int Npc, byte[] Before, byte[] After)? Schedules;
            /// <summary>Changes of several kinds that are one step (a recovery copy taken back), in order.</summary>
            public List<Step> Parts;
            /// <summary>The rooms before and after.</summary>
            public (ImmutableList<Room> Before, ImmutableList<Room> After)? Rooms;
            public bool Any(Func<Step, bool> which) => which(this) || Parts != null && Parts.Any(p => p.Any(which));
        }

        readonly List<Step> undo = new List<Step>(), redo = new List<Step>();
        int fixedVersion, nonfixedVersion, scriptVersion;
        List<(int Slot, TriggerOp[] Before, TriggerOp[] After)> pendingScripts;

        /// <summary>
        /// Objects changed. The flag is true when objects appeared or went (the model instances were regrouped and
        /// every marker must go up again); otherwise only the listed objects moved or turned.
        /// </summary>
        public event Action<IReadOnlyList<SceneObject>, bool> Changed;

        public MapEditor(int mapNumber, ObjectMap fixedObjects, ObjectMap nonfixedObjects, SceneObjects objects, MapSpace space, TerrainRaster raster)
        {
            MapNumber = mapNumber;
            Fixed = fixedObjects;
            Nonfixed = nonfixedObjects;
            Objects = objects;
            Space = space;
            Raster = raster;
        }

        /// <summary>The map was opened again: new terrain, maybe a different orientation.</summary>
        public void Rebind(MapSpace space, TerrainRaster raster)
        {
            Space = space;
            Raster = raster;
            foreach (var o in Objects.All) if (!o.Source.Removed) Objects.Refresh(o, space);
        }

        // A file has unsaved changes when the newest step on the undo stack that touches it is not the one that was
        // newest when it was saved (0: none). Unlike counting steps up and down, an undo followed by a new edit is
        // still a change.
        long fixedSavedAt, nonfixedSavedAt, scriptsSavedAt, terrainSavedAt;
        long TopTouching(Func<Step, bool> touches)
        {
            for (int i = undo.Count - 1; i >= 0; i--) if (undo[i].Any(touches)) return undo[i].Id;
            return 0;
        }
        bool Touches(Step s, ObjectMap m) => m != null && (s.Map == m || (s.Follow?.Any(f => f.Map == m) ?? false));
        long FixedTop => TopTouching(s => Touches(s, Fixed));
        long NonfixedTop => TopTouching(s => Touches(s, Nonfixed));
        long ScriptsTop => TopTouching(s => s.Scripts != null);
        long TerrainTop => TopTouching(s => s.Terrain != null || s.Water != null);
        public bool FixedChanged => FixedTop != fixedSavedAt;
        public bool NonfixedChanged => NonfixedTop != nonfixedSavedAt;
        public bool ScriptsChanged => ScriptsTop != scriptsSavedAt;
        public bool HasChanges => FixedChanged || NonfixedChanged || ScriptsChanged || TerrainChanged || BooksChanged || TypesChanged || ModelsChanged || AnimationsChanged || HighwaysChanged || SchedulesChanged || CharactersChanged || TypeNamesChanged || GroupsChanged || RoomsChanged;
        public string UndoDescription => undo.Count > 0 ? undo[^1].Description : null;
        public string RedoDescription => redo.Count > 0 ? redo[^1].Description : null;

        // ---- positions

        /// <summary>Object height (object units) of the terrain at a map position in object units.</summary>
        public int GroundZ(float mapX, float mapY) =>
            (int)MathF.Round(Raster.HeightAt(mapX / MapSpace.ObjectUnitsPerPoint, mapY / MapSpace.ObjectUnitsPerPoint) * 4f);

        /// <summary>Turn about the vertical, in degrees counter-clockwise seen from above (0 = model's x axis to the east).</summary>
        public static float Yaw(Quaternion q)
        {
            var x = Vector3.Transform(Vector3.UnitX, q);
            return MathF.Atan2(x.Y, x.X) * 180f / MathF.PI;
        }

        /// <summary>The rotation turned by <paramref name="degrees"/> about the vertical (counter-clockwise seen from above).</summary>
        public static Quaternion Turned(Quaternion q, float degrees) =>
            Quaternion.Normalize(Quaternion.Concatenate(q, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180f)));

        // ---- edits

        /// <summary>An object of another map, or of an earlier reading of this one, is not edited: the change would go into a copy that nobody saves.</summary>
        void CheckMine(ObjectMap map)
        {
            if (map == null || map != Fixed && map != Nonfixed) throw new InvalidOperationException("That object is not on the map as it is open now. Select it again.");
        }

        T Apply<T>(ObjectMap map, string description, Func<T> action)
        {
            CheckMine(map);
            var ways = Highways?.ToBytes();
            var markers = map == Nonfixed ? MarkersOnPoints() : null;
            var roomsWere = rooms;
            map.BeginEdit(description);
            pendingScripts = new List<(int, TriggerOp[], TriggerOp[])>();
            T result;
            try { result = action(); if (markers != null) FollowMarkers(markers); }
            catch
            {
                if (ways != null) Highways.Put(ways);
                rooms = roomsWere;
                var partial = map.EndEdit();
                if (partial != null) map.Undo(partial);
                foreach (var sc in Enumerable.Reverse(pendingScripts)) Scripts.Set(sc.Slot, sc.Before);
                pendingScripts = null;
                throw;
            }
            var e = map.EndEdit();
            var scripts = pendingScripts;
            pendingScripts = null;
            var waysNow = Highways?.ToBytes();
            (byte[], byte[])? waysChanged = ways == null || SameBytes(ways, waysNow) ? null : (ways, waysNow);
            if (e != null)
            {
                undo.Add(new Step { Description = description, Map = map, Edit = e, Scripts = scripts.Count > 0 ? scripts : null, Highways = waysChanged, Rooms = rooms == roomsWere ? null : (roomsWere, rooms) });
                redo.Clear();
                Bump(map, +1);
                if (scripts.Count > 0) scriptVersion++;
                Publish(e);
            }
            else if (scripts.Count > 0 || waysChanged != null)
            {
                // no object changed
                undo.Add(new Step { Description = description, Scripts = scripts.Count > 0 ? scripts : null, Highways = waysChanged });
                redo.Clear();
                if (scripts.Count > 0) scriptVersion++;
            }
            if (waysChanged != null) HighwaysEdited?.Invoke();
            return result;
        }

        void Bump(ObjectMap map, int d)
        {
            if (map == Fixed) fixedVersion += d; else nonfixedVersion += d;
        }

        void Publish(ObjectEdit e)
        {
            var touched = new List<SceneObject>();
            bool structural = false;
            foreach (var mo in e.Objects)
            {
                var so = Objects.Of(mo);
                if (so == null && mo.Removed) continue;          // made and taken back before it was ever shown
                if (so == null) { so = Objects.Add(mo, Space); structural = true; }
                // a removed object's record may lie past the end of the file now (an undone copy that added a page)
                if (!mo.Removed) Objects.Refresh(so, Space);
                if (so.Hidden != mo.Removed) { so.Hidden = mo.Removed; structural = true; }
                if (!mo.Removed && Objects.Retype(so)) structural = true;
                touched.Add(so);
            }
            if (Models != null)
            {
                if (structural) Models.RebuildInstances(Objects, Space);
                else foreach (var so in touched) if (!so.Source.Removed) Models.SetInstance(so, ModelScene.Placement(so.Source, Space));
            }
            Changed?.Invoke(touched, structural);
        }

        /// <summary>Moves (and optionally turns) an object; positions in object units across the map.</summary>
        public void Move(SceneObject o, int mapX, int mapY, int z, Quaternion? rotation = null)
        {
            mapX = Math.Clamp(mapX, 0, o.Source.Map.Width * ObjectMap.ChunkUnits - 1);
            mapY = Math.Clamp(mapY, 0, o.Source.Map.Height * ObjectMap.ChunkUnits - 1);
            z = Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ);
            if (!o.Source.Map.CanLeaveChunk(o.Source) &&
                (mapX / ObjectMap.ChunkUnits != o.Source.ChunkX / ObjectMap.ChunkUnits || mapY / ObjectMap.ChunkUnits != o.Source.ChunkY / ObjectMap.ChunkUnits))
                throw new InvalidOperationException("NPC.FLX points at this object's record, so it can only move inside its 32-point chunk.");
            Apply(o.Source.Map, rotation != null ? "move and turn" : "move", () =>
            {
                if (mapX != o.Source.MapX || mapY != o.Source.MapY || z != o.Source.Z)
                {
                    o.Source.MoveTo(mapX, mapY, z);
                    // the game fills in the new place when it is not stored
                    Forget(o.Source, p => p.Id is PropertyNames.Home or PropertyNames.Home2);
                }
                if (rotation is { } q) Turn(o.Source, q);
                return 0;
            });
        }

        public void Rotate(SceneObject o, Quaternion q) => Apply(o.Source.Map, "turn", () => { Turn(o.Source, q); return 0; });

        /// <summary>
        /// Turns an object. A few doors keep the angle they are shut at (a float, radians + 10) and would swing back to it; the
        /// game takes the new one when a shut door has none.
        /// </summary>
        void Turn(MapObject o, Quaternion q)
        {
            const uint open = 0x20000;
            o.SetRotation(q);
            if ((o.Flags & open) == 0 && Types?[o.Type].Usecode is 1096 or 1097)
                Forget(o, p => p.Id == PropertyNames.ClosedAngle && BitConverter.Int32BitsToSingle(p.A & 0xFFFF | p.B << 16) is > 3 and < 17);
        }

        /// <summary>The place a creature goes back to: the game fills in the new one.</summary>
        static void ForgetHome(MapObject o) => Forget(o, p => p.Id is PropertyNames.Home or PropertyNames.Home2);

        static void Forget(MapObject o, Func<ObjectProperty, bool> which)
        {
            if (o.Map.Kind != ObjectFileKind.Nonfixed) return;
            // one at a time: taking one off moves those behind it
            while (o.Map.PropertiesOf(o).FirstOrDefault(which) is { } p) o.Map.RemoveProperty(o, p);
        }

        public SceneObject Duplicate(SceneObject o, int mapX, int mapY, int z)
        {
            mapX = Math.Clamp(mapX, 0, o.Source.Map.Width * ObjectMap.ChunkUnits - 1);
            mapY = Math.Clamp(mapY, 0, o.Source.Map.Height * ObjectMap.ChunkUnits - 1);
            if (o.Kind == ObjectFileKind.Nonfixed) CheckOneBody(o.Source.Type);
            var copy = Apply(o.Source.Map, "copy", () => o.Source.Map.Duplicate(o.Source, mapX, mapY, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ)));
            return Objects.Of(copy);
        }

        /// <summary>Gives an object another link number, by which scripts reach it; false when it has it already.</summary>
        public bool SetObjectLink(SceneObject o, int link)
        {
            if (o.Kind != ObjectFileKind.Nonfixed) throw new InvalidOperationException("Only objects that are not fixed have a link number.");
            if (link is < 0 or > 0xFFFF) throw new InvalidOperationException("A link number is 0 to 65535.");
            if (o.Source.Link == link) return false;
            Apply(o.Source.Map, "change link number", () => { o.Source.Map.SetLink(o.Source, link); return 0; });
            return true;
        }

        /// <summary>The flags of an object that can be set by hand. What 0x4000 and 0x8000 do depends on the type.</summary>
        public static readonly IReadOnlyList<(uint Bits, string Name, string Tip)> ObjectFlags = new (uint, string, string)[]
        {
            (0x2, "Solid", "Flag 0x2: people and things collide with it"),
            (0x40, "Not pointed at", "Flag 0x40: the crosshair passes through it. A lamp with this gives no light"),
            (0x1000, "Translucent", "Flag 0x1000: its See-through property works"),
            (0x4000, "On or open", "Flag 0x4000: a thing is on, open or in use. A generator, fog area or trigger zone (when entered) is switched off by it"),
            (0x8000, "Locked", "Flag 0x8000: a chest or door is locked. A trigger zone does nothing when left"),
            (0x40000, "Not drawn", "Flag 0x40000: it is there but not seen"),
            (0x40100, "Hidden until shown", "Flags 0x100 and 0x40000: not there until a script shows it"),
        };

        /// <summary>Sets or clears flags of objects, as one step; false when nothing changes.</summary>
        public bool SetFlags(IReadOnlyList<SceneObject> objects, uint bits, bool on)
        {
            var list = objects.Where(o => !o.Source.Removed && (on ? (o.Source.Flags & bits) != bits : (o.Source.Flags & bits) != 0)).ToList();
            if (list.Count == 0) return false;
            ApplyGroup("change flags", () => { foreach (var o in list) if (on) o.Source.Map.AddFlags(o.Source, bits); else o.Source.Map.ClearFlags(o.Source, bits); return 0; });
            return true;
        }

        public void Remove(SceneObject o) => Apply(o.Source.Map, "delete", () => { o.Source.Map.Remove(o.Source); return 0; });

        /// <summary>
        /// Scripts, books, types and models belong to every map, each with its own undo steps: a step may only be taken
        /// back (or done again) while what it changed is as it left it. Throws before anything is changed.
        /// </summary>
        void CheckCurrent(Step s, bool undoing)
        {
            string stale = null;
            foreach (var p in s.Parts ?? new List<Step>()) CheckCurrent(p, undoing);
            if (s.Scripts != null)
                foreach (var g in s.Scripts.GroupBy(x => x.Slot))
                    if (!(undoing ? g.Last().After : g.First().Before ?? Array.Empty<TriggerOp>()).AsSpan().SequenceEqual(Scripts[g.Key])) stale = $"Script {g.Key}";
            if (s.Book is { } b && Books != null && Books.Get(b.Number) != (undoing ? b.After : b.Before)) stale = $"Book {b.Number}";
            if (s.Types != null)
                foreach (var g in s.Types.GroupBy(x => (x.Type, x.Field)))
                    if (Types.Get(g.Key.Type, g.Key.Field) != (undoing ? g.Last().After : g.First().Before)) stale = $"{g.Key.Field} of type {g.Key.Type}";
            if (s.Model is { } m && !SameBytes(ModelFile.Read(m.Number), undoing ? m.After : m.Before)) stale = $"Model {m.Number}";
            if (s.Animation is { } an && !SameBytes(Animations.Read(an.Number), undoing ? an.After : an.Before)) stale = $"Animation {an.Number}";
            if (s.Textures != null) foreach (var t in s.Textures) if (!TextureFile.Records(t.Number).Same(undoing ? t.After : t.Before)) stale = $"Texture {t.Number}";
            if (s.Pieces is { } pc)
            {
                if (Pieces.All != (undoing ? pc.After : pc.Before)) stale = "The list of your own pieces";
                else if ((undoing ? pc.After : pc.Before).FirstOrDefault(p => (undoing ? pc.Before : pc.After).All(q => q.Type != p.Type)) is { } gone && TypesInUse?.Invoke().Contains(gone.Type) == true)
                    throw new InvalidOperationException($"There are still objects of {gone.Name} on a map. Delete them first: Find lists type {gone.Type}.");
            }
            if (s.Highways is { } w && !SameBytes(Highways.ToBytes(), undoing ? w.After : w.Before)) stale = "The highways";
            if (s.Schedules is { } n && !SameBytes(Schedules.Record(n.Npc), undoing ? n.After : n.Before)) stale = $"What NPC {n.Npc} does";
            if (s.TypeName is { } tn && !SameBytes(TypeNames.Record(tn.Type), undoing ? tn.After : tn.Before)) stale = $"The name of type {tn.Type}";
            if (s.Character is { } ch && !Characters.Has(ch.Npc, undoing ? ch.Before : ch.After, undoing ? ch.After : ch.Before)) stale = $"NPC {ch.Npc}";
            if (stale != null)
                throw new InvalidOperationException($"{stale} {(s.Highways != null && stale == "The highways" ? "were" : "was")} changed on another map since \"{s.Description}\". Undo that change on its map first.");
        }

        /// <summary>
        /// Takes back the last edit; returns its description, or null if there was none. Throws InvalidOperationException
        /// (changing nothing) when another map's edits have since changed the same script, book, type or model.
        /// </summary>
        public string Undo()
        {
            if (InStroke) EndStroke();      // a stroke under way is the last edit
            if (undo.Count == 0) return null;
            var s = undo[^1];
            CheckCurrent(s, undoing: true);
            undo.RemoveAt(undo.Count - 1);
            redo.Add(s);        // before anyone hears of it: an error in a listener must not lose the step
            TakeBack(s);
            if (Highways != null && s.Any(x => x.Highways != null)) HighwayPlaces?.Again(Highways, MapNumber, Nonfixed);
            if (s.Any(x => x.Highways != null)) HighwaysEdited?.Invoke();
            return s.Description;
        }

        void TakeBack(Step s)
        {
            if (s.Rooms is { } ru) rooms = ru.Before;       // before the objects: what listens to them asks for the rooms
            if (s.Parts != null) foreach (var p in Enumerable.Reverse(s.Parts)) TakeBack(p);
            if (s.Follow != null)
            {
                // all of it first, then the news
                foreach (var f in Enumerable.Reverse(s.Follow)) { f.Map.Undo(f.Edit); Bump(f.Map, -1); }
                foreach (var f in Enumerable.Reverse(s.Follow)) Publish(f.Edit);
            }
            if (s.Terrain != null) { ApplyTerrain(s.Terrain, after: false); terrainVersion--; }
            if (s.Water is { } wu) { SetWater(wu.Before); terrainVersion--; }
            if (s.Book is { } bu) PutBook(bu.Number, bu.Before);
            // textures first: a model that changes is drawn with them
            if (s.Textures != null) foreach (var t in s.Textures) TextureFile.Set(t.Number, t.Before);
            if (s.Model is { } mu) PutModel(mu.Number, mu.Before);
            if (s.Animation is { } au) PutAnimation(au.Number, au.Before);
            if (s.Highways is { } hu) Highways.Put(hu.Before);
            if (s.Schedules is { } nu) PutSchedules(nu.Npc, nu.Before);
            if (s.Character is { } cu) PutCharacter(cu.Npc, cu.After, cu.Before);
            if (s.TypeName is { } tu) PutTypeName(tu.Type, tu.Before);
            if (s.Types != null) for (int i = s.Types.Count - 1; i >= 0; i--) PutType(s.Types[i].Type, s.Types[i].Field, s.Types[i].Before);
            if (s.Pieces is { } pu) { Pieces.All = pu.Before; PiecesEdited?.Invoke(); }
            // scripts first: listeners of Changed rebuild the link list from them
            if (s.Scripts != null) { foreach (var sc in Enumerable.Reverse(s.Scripts)) Scripts.Set(sc.Slot, sc.Before); scriptVersion--; RaiseScriptsEdited(); }
            if (s.Map != null)
            {
                s.Map.Undo(s.Edit);
                Bump(s.Map, -1);
                Publish(s.Edit);
            }
        }

        public string Redo()
        {
            if (InStroke) EndStroke();
            if (redo.Count == 0) return null;
            var s = redo[^1];
            CheckCurrent(s, undoing: false);
            redo.RemoveAt(redo.Count - 1);
            undo.Add(s);
            DoAgain(s);
            if (Highways != null && s.Any(x => x.Highways != null)) HighwayPlaces?.Again(Highways, MapNumber, Nonfixed);
            if (s.Any(x => x.Highways != null)) HighwaysEdited?.Invoke();
            return s.Description;
        }

        void DoAgain(Step s)
        {
            if (s.Rooms is { } rr) rooms = rr.After;
            if (s.Parts != null) foreach (var p in s.Parts) DoAgain(p);
            if (s.Highways is { } hr) Highways.Put(hr.After);
            if (s.Schedules is { } nr) PutSchedules(nr.Npc, nr.After);
            if (s.Character is { } cr) PutCharacter(cr.Npc, cr.Before, cr.After);
            if (s.TypeName is { } tr) PutTypeName(tr.Type, tr.After);
            if (s.Scripts != null) { foreach (var sc in s.Scripts) Scripts.Set(sc.Slot, sc.After); scriptVersion++; RaiseScriptsEdited(); }
            if (s.Map != null)
            {
                s.Map.Redo(s.Edit);
                Bump(s.Map, +1);
                Publish(s.Edit);
            }
            if (s.Terrain != null) { ApplyTerrain(s.Terrain, after: true); terrainVersion++; }
            if (s.Water is { } wr) { SetWater(wr.After); terrainVersion++; }
            if (s.Book is { } br) PutBook(br.Number, br.After);
            if (s.Textures != null) foreach (var t in s.Textures) TextureFile.Set(t.Number, t.After);
            if (s.Model is { } mr) PutModel(mr.Number, mr.After);
            if (s.Animation is { } ar) PutAnimation(ar.Number, ar.After);
            if (s.Types != null) foreach (var t in s.Types) PutType(t.Type, t.Field, t.After);
            if (s.Pieces is { } pr) { Pieces.All = pr.After; PiecesEdited?.Invoke(); }
            if (s.Follow != null)
            {
                foreach (var f in s.Follow) { f.Map.Redo(f.Edit); Bump(f.Map, +1); }
                foreach (var f in s.Follow) Publish(f.Edit);
            }
        }

        // ---- new objects and map links

        /// <summary>
        /// A record for a new object of a type: a copy of one already in the map's file of that kind (flags, model and
        /// such as the game set them; position, link and properties are cleared or replaced), else a copy of one on another
        /// map (<see cref="Templates"/>), else a fresh one with no
        /// rotation and, nonfixed, the type's default model.
        /// </summary>
        public byte[] TemplateFor(ObjectFileKind kind, int type)
        {
            var map = kind == ObjectFileKind.Fixed ? Fixed : Nonfixed;
            if (map == null) return null;
            bool Shown(MapObject o) => (o.Flags & StandingGround.Hidden) == 0;
            var like = map.Objects.FirstOrDefault(o => o.Type == type && Shown(o)) ?? map.Objects.FirstOrDefault(o => o.Type == type);
            var r = like?.Raw ?? Templates?.Find(kind, type);
            // a thing a link zone brings in later is a poor model: the copy would never show
            if (r != null && kind == ObjectFileKind.Nonfixed && TypeCatalog.HelperName(type) == null && (BitConverter.ToUInt32(r, 0x14) & StandingGround.Hidden) != 0)
                BitConverter.TryWriteBytes(r.AsSpan(0x14), BitConverter.ToUInt32(r, 0x14) & ~StandingGround.AbsentFlags);
            if (r != null && r.Length != map.RecordSize) r = null;
            // some of a type wear another model, such as a door of map 9's 44 that is a round stone elsewhere: a new one has the type's own, as its picture shows
            if (r != null && kind == ObjectFileKind.Nonfixed && Types != null && type < Types.Count && Types[type].DefaultModel is > 0 and int usual) BitConverter.TryWriteBytes(r.AsSpan(0x18), (ushort)usual);
            if (r == null)
            {
                r = new byte[map.RecordSize];
                BitConverter.TryWriteBytes(r.AsSpan(0x0A), (ushort)type);
                BitConverter.TryWriteBytes(r.AsSpan(0x12), (short)32767);
                // no instance slot yet, the bit every fixed record has, and solid (0x2) as nearly everything is, or as the type is in the game's
                // other kind of file: the two agree for 1,336 of the 1,399 types that both have
                var other = Templates?.Find(kind == ObjectFileKind.Fixed ? ObjectFileKind.Nonfixed : ObjectFileKind.Fixed, type);
                bool solid = other != null ? (other[0x14] & 2) != 0 : TypeCatalog.HelperName(type) == null;
                BitConverter.TryWriteBytes(r.AsSpan(0x14), 0xFFC00000u | (kind == ObjectFileKind.Fixed ? 1u : 0u) | (solid ? 2u : 0u) | (kind == ObjectFileKind.Nonfixed && TypeCatalog.HelperName(type) != null ? HelperFlag : 0u));
                if (kind == ObjectFileKind.Nonfixed && Types != null) BitConverter.TryWriteBytes(r.AsSpan(0x18), (ushort)Math.Max(0, Types[type].DefaultModel));
            }
            if (kind == ObjectFileKind.Nonfixed) BitConverter.TryWriteBytes(r.AsSpan(0x1A), (ushort)0);
            // without its link number the key made for it does not fit
            if (kind == ObjectFileKind.Nonfixed && KeysAndLocks.HasLock(type, Types)) BitConverter.TryWriteBytes(r.AsSpan(0x14), BitConverter.ToUInt32(r, 0x14) & ~KeysAndLocks.LockFlag);
            return r;
        }

        /// <summary>
        /// Which file a new object of a type goes in: the one that already holds objects of that type in this map,
        /// else nonfixed for things that can be picked up (weight under 254), fixed for the rest.
        /// </summary>
        public ObjectFileKind KindFor(int type)
        {
            int f = Fixed?.Objects.Count(o => o.Type == type) ?? 0, n = Nonfixed?.Objects.Count(o => o.Type == type) ?? 0;
            if (f == 0 && n == 0 && Templates != null) (f, n) = Templates.Count(type);
            if (f != n) return f > n ? ObjectFileKind.Fixed : ObjectFileKind.Nonfixed;
            if (Nonfixed == null) return ObjectFileKind.Fixed;
            if (Fixed == null) return ObjectFileKind.Nonfixed;
            return Types != null && Types[type].Weight >= 254 ? ObjectFileKind.Fixed : ObjectFileKind.Nonfixed;
        }

        /// <summary>Places a new object of a type; position across the map and height in object units.</summary>
        public SceneObject Place(ObjectFileKind kind, int type, int mapX, int mapY, int z)
        {
            CheckPlaceable(kind, type);
            var map = kind == ObjectFileKind.Fixed ? Fixed : Nonfixed;
            if (map == null) throw new InvalidOperationException($"This map has no {(kind == ObjectFileKind.Fixed ? "fixed" : "nonfixed")} object file.");
            var record = TemplateFor(kind, type);
            mapX = Math.Clamp(mapX, 0, map.Width * ObjectMap.ChunkUnits - 1);
            mapY = Math.Clamp(mapY, 0, map.Height * ObjectMap.ChunkUnits - 1);
            var o = Apply(map, "place", () => map.Add(record, null, mapX, mapY, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ)));
            return Objects.Of(o);
        }

        /// <summary>Refuses the types that break the game: a second Avatar takes the first one's place, and it has no more types than TYPES.DAT says.</summary>
        void CheckPlaceable(ObjectFileKind kind, int type)
        {
            if (kind == ObjectFileKind.Nonfixed && type == 0) throw new InvalidOperationException("Type 0 is the Avatar. A map must not hold a second one.");
            if (Types != null && (type < 0 || type >= Types.Loaded)) throw new InvalidOperationException($"The game has no type {type}: the last one is {Types.Loaded - 1}.");
            if (kind == ObjectFileKind.Nonfixed) CheckOneBody(type);
        }

        /// <summary>
        /// Why a type cannot be placed or copied, or null. Below 512 only the kinds of creature marked as such in NPC.FLX may
        /// stand on maps many times. Any other is one person, whose object the game makes itself; the numbers from 352
        /// up are what it gives living creatures while it runs.
        /// </summary>
        public static string WhyOneBody(U9.Formats.Combat.NpcTable characters, int type) =>
            type is < 1 or >= 0x200 ? null
            : type >= RunTimeCreatures ? $"Type {type} is one of the numbers the game gives to living creatures while it runs."
            : characters == null || type >= characters.Count || characters[type].IsTemplate ? null
            : $"{(string.IsNullOrEmpty(characters[type].Name) ? "NPC " + type : characters[type].Name)} is one person, whom the game puts on the map itself. Move their home in the section Characters here instead.";

        const int RunTimeCreatures = 0x160;

        void CheckOneBody(int type)
        {
            if (WhyOneBody(Characters, type) is string why) throw new InvalidOperationException(why);
        }

        /// <summary>The flag of invisible helpers: zones, timers, markers. They are not drawn, and scripts find them wherever they are.</summary>
        internal const uint HelperFlag = 0x40000;

        /// <summary>
        /// A link number no object in this map's nonfixed file uses: one above the highest below
        /// <see cref="FirstWipedLink"/>, or the lowest free one when that is reached. The higher ones have meanings of their
        /// own: the game sets some to 0, ponds count from 32768, and 59999 and those above 65000 are marks.
        /// </summary>
        public int FreeLink() => FreeLinkIn(Nonfixed);

        /// <summary><see cref="FreeLink"/> for any nonfixed file (null: 1).</summary>
        public static int FreeLinkIn(ObjectMap nonfixed)
        {
            var used = new HashSet<int>(nonfixed?.Objects.Select(o => o.Link) ?? Enumerable.Empty<int>());
            return FreeLinkAbove(used, used.Where(l => l < FirstWipedLink).DefaultIfEmpty(0).Max());
        }

        /// <summary>The game sets the link number of a thing to 0 when it is picked up or dragged and has one of these.</summary>
        public const int FirstWipedLink = 30000, LastWipedLink = 39999;

        internal static int FreeLinkAbove(HashSet<int> used, int last)
        {
            for (int n = last + 1; n < FirstWipedLink; n++) if (!used.Contains(n)) return n;
            for (int n = 1; n < FirstWipedLink; n++) if (!used.Contains(n)) return n;
            throw new InvalidOperationException("This map has no free link number left.");
        }

        /// <summary>What is wrong with a link number for an ordinary thing, or null.</summary>
        public static string LinkWarning(int link) => link switch
        {
            >= FirstWipedLink and <= LastWipedLink => "The game sets this number to 0 when the thing is picked up or dragged.",
            59999 or > 65000 => "The game uses this number as a mark of its own.",
            _ => null,
        };

        /// <summary>
        /// A script the game can run: it has room for 85 ops, the end included, and runs on into other memory when it
        /// meets no end there. An end is added where none is; a longer script is refused.
        /// </summary>
        static TriggerOp[] Runnable(TriggerOp[] ops)
        {
            if (ops == null || ops.Length == 0) return ops;
            int end = Array.FindIndex(ops, o => o.Command == TriggerOp.End);
            if ((end < 0 ? ops.Length : end) > TriggerScripts.MostOps)
                throw new InvalidOperationException($"This script is full: a script holds at most {TriggerScripts.MostOps} commands and the end.");
            return end >= 0 ? ops : ops.Append(new TriggerOp(0x1000 | TriggerOp.End, 0, 0)).ToArray();
        }

        void SetScript(int slot, TriggerOp[] ops)
        {
            ops = Runnable(ops);
            var before = Scripts.IsUsed(slot) ? Scripts[slot] : Array.Empty<TriggerOp>();
            Scripts.Set(slot, ops);
            pendingScripts.Add((slot, before, ops));
        }

        /// <summary>The parameter index of the zone's property that names a trigger slot, or -1.</summary>
        static int TriggerParam(MapObject zone, int slot)
        {
            var p = zone.Properties;
            if (p == null) return -1;
            for (int k = 0; k < 3; k++)
                if (p.Ids[k] == PropertySegment.OoTrigger || p.Ids[k] == PropertySegment.SfTrigger)
                    for (int j = 0; j < 2; j++)
                        if (p.Params[2 * k + j] == slot) return 2 * k + j;
            return -1;
        }

        /// <summary>
        /// Points a map change somewhere else. The zone gets a new script slot (68 of the shipped change-map scripts
        /// serve several zones, which must not move with it): its old script with only this map change led elsewhere.
        /// </summary>
        public void RetargetLink(MapLink link, int destinationMap, int destinationLink, int markerType = MapLink.ArrivalType)
        {
            if (Scripts == null) throw new InvalidOperationException("The game has no TRIGGERS.FLX.");
            var zone = link.Zone;
            int param = TriggerParam(zone, link.TriggerSlot);
            if (param < 0) throw new InvalidOperationException("The zone's properties no longer name that script.");
            var ops = Retargeted(Scripts[link.TriggerSlot], link, destinationMap, destinationLink);
            Apply(zone.Map, "retarget link", () =>
            {
                int slot = Scripts.FreeSlot();
                SetScript(slot, ops);
                zone.Map.SetPropertyParam(zone, param, slot);
                return 0;
            });
        }

        static TriggerOp[] Retargeted(TriggerOp[] old, MapLink link, int destinationMap, int destinationLink)
        {
            int at = link.OpIndex;
            if (at < 0 || at >= old.Length || old[at].Command != TriggerOp.ChangeMap) throw new InvalidOperationException("The zone's script changed since the list was made.");
            var ops = old.ToList();
            // not "keep the offset" (0x80): for that the game reads a second marker, whose link is one below the arrival's, on
            // the map it leaves, and crashes when there is none
            ops[at] = new TriggerOp((ushort)(old[at].Op & 0xE0FF | 0x1000), old[at].A, (ushort)(destinationMap & 0xFF | (old[at].B >> 8 & ~MapLink.KeepOffset) << 8));
            var arrival = new TriggerOp(0x1000 | TriggerOp.SetLink, MapLink.ArrivalType, (ushort)destinationLink);
            // what comes after runs when the arrival is missing, or when a jump passes the map change by: it keeps its link
            var after = old.Skip(at + 1).TakeWhile(o => o.Command != TriggerOp.End).ToList();
            if (at > 0 && old[at - 1].Command == TriggerOp.SetLink && after.Count == 0) { ops[at - 1] = arrival; return ops.ToArray(); }
            if (after.Count > 0) ops.Insert(at + 1, new TriggerOp(0x1000 | TriggerOp.SetLink, 0, (ushort)link.LinkBefore));
            ops.Insert(at, arrival);
            return ops.ToArray();
        }

        /// <summary>
        /// A new map change at a position: a copy of a zone (record and property segment, which hold the zone's size
        /// and type; from any map) with its own new script to the destination.
        /// </summary>
        public SceneObject NewLink(byte[] zoneRecord, byte[] zoneSegment, int mapX, int mapY, int z, int destinationMap, int destinationLink, int markerType = MapLink.ArrivalType)
        {
            if (Scripts == null) throw new InvalidOperationException("The game has no TRIGGERS.FLX.");
            if (Nonfixed == null) throw new InvalidOperationException("This map has no nonfixed object file.");
            var seg = new PropertySegment(zoneSegment);
            int k = Array.FindIndex(seg.Ids, id => id == PropertySegment.OoTrigger || id == PropertySegment.SfTrigger);
            if (k < 0) throw new ArgumentException("The template zone has no trigger property.");
            int own = FreeLinks(1)[0];          // with link number 0 the game would never run its script
            var o = Apply(Nonfixed, "new link", () =>
            {
                var zone = Nonfixed.Add(Awake(zoneRecord), zoneSegment, mapX, mapY, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ));
                Nonfixed.SetLink(zone, own);
                int slot = Scripts.FreeSlot();
                SetScript(slot, TriggerScripts.ChangeMapScript(destinationLink, markerType, destinationMap));
                Nonfixed.SetPropertyParam(zone, 2 * k, slot);
                Nonfixed.SetPropertyParam(zone, 2 * k + 1, 0);
                return zone;
            });
            return Objects.Of(o);
        }

        /// <summary>A new arrival marker with a link, where map changes can land: always type 1134, the only one the game looks for.</summary>
        public SceneObject NewArrival(int link, int mapX, int mapY, int z)
        {
            if (Nonfixed == null) throw new InvalidOperationException("This map has no nonfixed object file.");
            var record = TemplateFor(ObjectFileKind.Nonfixed, MapLink.ArrivalType);
            var o = Apply(Nonfixed, "new arrival", () =>
            {
                var m = Nonfixed.Add(record, null, mapX, mapY, Math.Clamp(z, MapObject.MinZ, MapObject.MaxZ));
                Nonfixed.SetLink(m, link);
                return m;
            });
            return Objects.Of(o);
        }

        /// <summary>
        /// Writes the changed files. The first time a file is overwritten, the original is kept beside it as
        /// name.orig. Returns the paths written.
        /// </summary>
        public List<string> Save(string fixedPath, string nonfixedPath)
        {
            if (InStroke) EndStroke();
            var written = new Written(this);
            string held = null;
            // the large shared files: when one is held by another program the maps are written all the same
            void Large(Action write)
            {
                try { write(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { held = held == null ? e.Message : held + " " + e.Message; }
            }
            if (ScriptsChanged && Scripts != null)
            {
                SafeFiles.KeepCopy(Scripts.Path);
                Scripts.Save();
                written.Add(Scripts.Path);
                scriptsSavedAt = ScriptsTop;
            }
            if (BooksChanged && Books != null)
            {
                SafeFiles.KeepCopy(Books.Path);
                Books.Save();
                written.Add(Books.Path);
                booksSavedAt = BooksTop;
            }
            if (TypesChanged && Types?.Path != null)
            {
                SafeFiles.KeepCopy(Types.Path);
                Types.Save();
                written.Add(Types.Path);
                typesSavedAt = TypesTop;
            }
            if (CharactersChanged && Characters?.Path != null)
            {
                SafeFiles.KeepCopy(Characters.Path);
                Characters.Save();
                written.Add(Characters.Path);
                charactersSavedAt = CharactersTop;
            }
            if (TypeNamesChanged && TypeNames?.Path != null)
            {
                Write(TypeNames.ToBytes(), TypeNames.Path);
                written.Add(TypeNames.Path);
                typeNamesSavedAt = TypeNamesTop;
            }
            if (SchedulesChanged && Schedules?.Path != null)
            {
                Write(Schedules.ToBytes(), Schedules.Path);
                written.Add(Schedules.Path);
                schedulesSavedAt = SchedulesTop;
            }
            if (HighwaysChanged && Highways?.Path != null)
            {
                Write(Highways.ToBytes(), Highways.Path);
                written.Add(Highways.Path);
                highwaysSavedAt = HighwaysTop;
            }
            if (TexturesChanged && TextureFile != null) Large(() =>
            {
                written.AddRange(TextureFile.Save());
                texturesSavedAt = TexturesTop;
            });
            if (PiecesChanged && Pieces != null) Large(() =>
            {
                written.Add(Pieces.Save());
                piecesSavedAt = PiecesTop;
            });
            if (AnimationsChanged && Animations != null) Large(() =>
            {
                Animations.Save();
                written.Add(Animations.Path);
                animationsSavedAt = AnimationsTop;
            });
            if (ModelsChanged && ModelFile != null) Large(() =>
            {
                written.AddRange(ModelFile.Save());
                modelsSavedAt = ModelsTop;
            });
            if ((FixedChanged || fixedRepair != null) && Fixed != null && fixedPath != null)
            {
                KeepBeforeRepair(fixedRepair, fixedPath);
                Write(Fixed.Data, fixedPath);
                written.Add(fixedPath);
                fixedSavedAt = FixedTop;
                fixedRepair = null;
            }
            if ((NonfixedChanged || nonfixedRepair != null) && Nonfixed != null && nonfixedPath != null)
            {
                KeepBeforeRepair(nonfixedRepair, nonfixedPath);
                Write(Nonfixed.Data, nonfixedPath);
                written.Add(nonfixedPath);
                nonfixedSavedAt = NonfixedTop;
                nonfixedRepair = null;
            }
            if (TerrainChanged && Terrain != null && TerrainPath != null)
            {
                Terrain.ShareCopiedChunks();
                written.AddRange(FarPictures.Match(Terrain, TerrainPath));
                Write(Terrain.ToBytes(), TerrainPath);
                written.Add(TerrainPath);
                terrainSavedAt = TerrainTop;
            }
            if (SaveGroups() is string g) written.Add(g);
            if (SaveRooms() is string r) written.Add(r);
            if (held != null) throw new NotAllSavedException(held, written.Paths);
            return written.Paths;
        }

        /// <summary>The paths written so far, each noted as this editor's own writing.</summary>
        sealed class Written
        {
            readonly MapEditor ed;
            public readonly List<string> Paths = new();
            public Written(MapEditor e) { ed = e; }
            public void Add(string path) { Paths.Add(path); ed.Stamps?.Note(path); }
            public void AddRange(IEnumerable<string> paths) { foreach (var p in paths) Add(p); }
        }

        static void Write(byte[] data, string path)
        {
            SafeFiles.KeepCopy(path);
            SafeFiles.Write(path, data);
        }
    }

    /// <summary>A save that wrote the maps, but not a file that another program holds.</summary>
    public sealed class NotAllSavedException : IOException
    {
        public IReadOnlyList<string> Written { get; }
        public NotAllSavedException(string why, IReadOnlyList<string> written) : base(why) { Written = written; }
    }
}
