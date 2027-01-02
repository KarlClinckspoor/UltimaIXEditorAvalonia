using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using U9.Formats.Models;
using U9Editor.Core;

namespace U9Editor.App
{
    // The characters that live on the map. They are no objects of its files (see MapCharacter), so they are drawn, picked and
    // dragged apart from those.
    public sealed partial class MapView
    {
        /// <summary>Above every object's number; a character's own is added.</summary>
        const int PersonId = 1_000_000;         // the graphics card has it as a 32-bit float, which is exact to half a number only up to 8,388,608

        List<(MapCharacter Who, float[] Vertices, float Height, float Radius)> people = new();
        bool peopleShown = true;
        MapCharacter dragPerson;

        public MapCharacter SelectedPerson { get; private set; }
        public IEnumerable<MapCharacter> People => people.Select(p => p.Who);
        /// <summary>A character was clicked.</summary>
        public event Action<MapCharacter> PersonPicked;
        /// <summary>The character under the mouse, null for none.</summary>
        public event Action<MapCharacter> PersonHovered;
        /// <summary>A character's home was dragged to a place (object units).</summary>
        public event Action<MapCharacter, int, int, int> PersonDragged;
        /// <summary>A click with the right button: where, and what is there (null for neither).</summary>
        public event Action<Point, SceneObject, MapCharacter, TerrainHit> MenuAsked;

        public bool PeopleShown { get => peopleShown; set { peopleShown = value; DrawPeople(); } }

        /// <summary>Shows these characters, each standing as it breathes. After <see cref="SetModels"/>.</summary>
        public void SetPeople(IReadOnlyList<MapCharacter> list, Func<int, ModelAnimation> animation)
        {
            people = new();
            if (models != null)
                foreach (var c in list)
                {
                    float[] v = null;
                    try { v = models.Posed(c.Model, c.Idle > 0 ? animation?.Invoke(c.Idle) : null, c.Npc * 397 % 2000); }
                    catch (Exception e) when (e is System.IO.InvalidDataException || e is ArgumentException) { }
                    v ??= models.Posed(c.Model, null, 0);
                    if (v is not { Length: > 0 }) continue;
                    var (h, r) = models.Body(c.Model);
                    people.Add((c, v, h * c.Scale.Z / 100f, Math.Max(20, r * c.Scale.X / 100f)));
                }
            if (SelectedPerson is { } s) SelectedPerson = people.Select(p => p.Who).FirstOrDefault(p => p.Npc == s.Npc);
            if (models != null) renderer.SetInstances(models);      // their textures
            DrawPeople();
        }

        void DrawPeople((int X, int Y, int Z)? dragged = null)
        {
            if (stage != null) return;      // a scene has its own
            renderer.SetPosed((!peopleShown || !State.ShowModels ? Enumerable.Empty<ModelDraw>() : people.Select(p =>
                new ModelDraw(p.Vertices, (dragged is { } d && p.Who == (dragPerson ?? axisPerson) ? p.Who with { MapX = d.X, MapY = d.Y, Z = d.Z } : p.Who).Placement(space),
                              PersonId + p.Who.Npc, Vector4.One))).Concat(State.ShowModels ? afterDraws : Enumerable.Empty<ModelDraw>()).ToList());
            Redraw();
        }

        /// <summary>The character under a screen point, unless something nearer is in front.</summary>
        MapCharacter PickPersonAt(Point p, float before)
        {
            if (!peopleShown || people.Count == 0 || stage != null || !ModelsDrawn) return null;
            if (!SeenRay(p, out var origin, out var dir, out _)) return null;
            MapCharacter best = null;
            foreach (var (who, _, height, radius) in people)
            {
                // a cylinder on its feet: where the ray passes its axis
                var feet = who.World(space);
                if (feet.Y > State.Cut) continue;
                float r = radius / MapSpace.ObjectUnitsPerPoint, top = MapSpace.WorldYFromObject(who.Z + height) - feet.Y;
                float across = dir.X * dir.X + dir.Z * dir.Z;
                var to = feet - origin;
                float t = across > 1e-5f ? (to.X * dir.X + to.Z * dir.Z) / across : (to.Y + top) / dir.Y;
                if (t <= 0) continue;
                // seen from above, the ray goes through the top rather than past the axis
                var at = origin + dir * t;
                float y = Math.Clamp(at.Y - feet.Y, 0, top);
                if (Math.Abs(dir.Y) > 0.2f) { t += (feet.Y + y - at.Y) / dir.Y; at = origin + dir * t; }
                if (t <= 0 || Math.Abs(at.Y - feet.Y - y) > 0.3f || new Vector2(at.X - feet.X, at.Z - feet.Z).Length() > r) continue;
                if (t - r < before) { before = t - r; best = who; }
            }
            return best;
        }

        /// <summary>What is under a screen point: a character or an object, whichever is nearer.</summary>
        (SceneObject Object, MapCharacter Person) PickEither(Point p)
        {
            var ob = PickObjectAt(p, out float t);
            var who = PickPersonAt(p, t);
            return who != null ? (null, who) : (ob, null);
        }

        public void SelectPerson(MapCharacter who)
        {
            SelectObject(null);
            SelectedPerson = who;
            State.SelectedObject = who == null ? -1 : PersonId + who.Npc;
            Redraw();
            PersonPicked?.Invoke(who);
        }

        bool StartPersonDrag(Point p)
        {
            dragPerson = null;
            if (SelectedPerson == null || Editor == null || PickEither(p).Person != SelectedPerson) return false;
            var at = SelectedPerson.World(space);
            if (!RayToHeight(p, at.Y, out dragGrab)) return false;
            dragPerson = SelectedPerson;
            dragStartWorld = at;
            (dragX, dragY, dragZ) = (dragPerson.MapX, dragPerson.MapY, dragPerson.Z);
            dragGroundOffset = dragZ - Editor.GroundZ(dragX, dragY);
            return true;
        }

        void DragPersonTo(Point p)
        {
            if (!RayToHeight(p, dragStartWorld.Y, out var at)) return;
            var w = dragStartWorld + new Vector3(at.X - dragGrab.X, 0, at.Z - dragGrab.Z);
            int unit = (int)MapSpace.ObjectUnitsPerPoint;
            dragX = Math.Clamp((int)MathF.Round(w.X * unit), 0, space.Width * unit - 1);
            dragY = Math.Clamp((int)MathF.Round(space.Row(w.Z) * unit), 0, space.Height * unit - 1);
            dragZ = FollowTerrain && Math.Abs(dragGroundOffset) <= 16 ? Math.Clamp(Editor.GroundZ(dragX, dragY) + dragGroundOffset, 0, 0xFFFF) : dragPerson.Z;
            DrawPeople((dragX, dragY, dragZ));
        }

        /// <summary>Ends the drag of a character, putting it back or telling where it goes.</summary>
        bool EndPersonDrag(bool keep)
        {
            if (dragPerson is not { } who) return false;
            var (x, y, z) = (dragX, dragY, dragZ);
            dragPerson = null;
            if (keep) PersonDragged?.Invoke(who, x, y, z); else DrawPeople();
            return true;
        }

        void AskMenu(Point at)
        {
            var hit = PickAt(at);
            var (ob, who) = PickEither(at);
            if (who != null) SelectPerson(who);
            else if (ob == null || !selection.Contains(ob)) PickWithGroup(ob);
            State.SelectedX = hit.Hit ? hit.X : -1;
            State.SelectedRow = hit.Hit ? hit.Row : -1;
            Redraw();
            MenuAsked?.Invoke(at, ob, who, hit);
        }
    }
}
