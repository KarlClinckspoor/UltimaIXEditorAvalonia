using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // The menu of a right click in the map: what is there, and what can be done with it.
    public partial class MainWindow
    {
        void OnMenuAsked(Point at, SceneObject o, MapCharacter who, TerrainHit hit)
        {
            if (editor == null || View.Stage != null) return;
            var menu = new ContextMenu { Placement = PlacementMode.Pointer };
            var items = menu.Items;
            MenuItem Add(ItemCollection to, string text, Action act, string tip = null, string key = null)
            {
                var m = new MenuItem { Header = text.Replace("_", "__"), IsEnabled = act != null };
                if (key != null) m.InputGesture = Avalonia.Input.KeyGesture.Parse(key);
                if (tip != null) ToolTip.SetTip(m, tip);
                if (act != null) m.Click += (s, e) => act();
                to.Add(m);
                return m;
            }
            void Line() => items.Add(new Separator());

            if (View.Selection.Count > 1 && o != null)
            {
                Add(items, $"{View.Selection.Count} objects selected", null);
                Line();
                bool one = editor.GroupOf(o)?.Count == View.Selection.Count;
                if (!one) Add(items, "Group", () => OnGroup(null, null), "They are then picked, moved and changed as one", "G");
                if (editor.GroupOf(o) != null) Add(items, "Take the group apart", () => OnUngroup(null, null), key: "Shift+G");
                Line();
                Add(items, "Copy with the ground", () => OnPrefabCopy(null, null), key: "Ctrl+C");
                Add(items, "Duplicate", () => OnDuplicate(null, null), key: "Ctrl+D");
                Add(items, "Repeat many times…", () => OnRepeat(null, null), "A row of copies, each a step on from the last", "Ctrl+Shift+D");
                Add(items, "Cut", () => OnCut(null, null), key: "Ctrl+X");
                Add(items, "Put on the ground", () => OnDropToGround(null, null), key: "End");
                Add(items, "Replace their type…", () => OnReplaceType(null, null), "Another type in the place of each", "Ctrl+R");
                Line();
                Add(items, "Hide", () => OnHide(null, null), "Out of sight in the editor; Ctrl+H shows everything again", "H");
                Add(items, "Hide all others", () => OnHideOthers(null, null), "To work on these alone", "Shift+H");
                Add(items, "Lock", () => OnLock(null, null), "Clicks no longer select them", "L");
                Line();
                Add(items, "Delete", () => OnDelete(null, null), key: "Delete");
            }
            else if (who != null)
            {
                Add(items, $"{who.Name}, character {who.Npc}", null);
                Line();
                Add(items, "Name, home and schedule…", () => OpenSchedules());
                Add(items, "Conversation…", async () => await OpenConversations(), "Whole conversations as text files, for the Linux port");
                Add(items, "Numbers for fights…", () => OpenCombat());
                Add(items, "Look at the model…", () => OpenViewer(who.Npc, who.Model));
                Line();
                Add(items, "Put on the ground", () => OnPersonToGround(null, null));
            }
            else if (o != null) ObjectMenu(o, items, Add, Line);
            else if (View.LockedAt(at) is { } locked)
            {
                Add(items, $"Locked: {locked.Called ?? "(no name)"}, type {locked.Source.Type}", null);
                Line();
                Add(items, "Unlock", () => Unlock(locked), "Clicks select it again");
                Add(items, "Unlock all", () => OnUnlockAll(null, null), key: "Shift+L");
            }

            if (who == null && hit.Hit)
            {
                if (items.Count > 0) Line();
                int mx = (int)Math.Round(hit.World.X * 128), my = (int)Math.Round(View.Space.Row(hit.World.Z) * 128);
                var ground = items;
                if (o != null)
                {
                    var sub = new MenuItem { Header = "Here" };
                    items.Add(sub);
                    ground = sub.Items;
                }
                else { Add(items, $"Ground at ({mx / 128.0:0.##}, {my / 128.0:0.##})", null); Line(); }
                Add(ground, "Play from here", () => _ = PlayFrom(at, "where you clicked"), "Starts a new game with the Avatar here", "F5");
                if (PlaceList.SelectedItem is TypeItem t) Add(ground, $"Place {t.Called ?? "type " + t.Type}", () => OnPlaceAt(at), "The type picked in the section Place");
                else Add(ground, "Place an object…", () => { ShowSection(PlaceSection); StatusText.Text = "Pick a type in the list, then right-click again or press Place."; });
                if (prefabClip != null) Add(ground, "Paste…", () => OnPrefabPaste(null, null), "The outline follows the mouse: click to paste", "Ctrl+V");
                if (characters != null) Add(ground, "Bring a character here…", () => { OpenSchedules(); StatusText.Text = "Pick the character, then Home here."; },
                    "Opens the characters: pick one, then Home here puts their home at the selected object or the middle of the view");
                Add(ground, "Take this ground's texture", () => TakeGroundAt(hit), "Picks it for the Paint tool, as the eyedropper does");
                Add(ground, "Look at this place", () => View.LookAt(mx / 128.0, my / 128.0, 20));
            }
            if (items.Count > 0) menu.Open(View);
        }

        void TakeGroundAt(TerrainHit hit)
        {
            ShowSection(TerrainSection);
            SetEyedropper(true);
            if (View.Eyedropper) OnBrushSample(hit);
            SetEyedropper(false);
        }

        void ObjectMenu(SceneObject o, ItemCollection items, Func<ItemCollection, string, Action, string, string, MenuItem> add, Action line)
        {
            var s = o.Source;
            void Contents(Action then = null) { ShowSection(PropertiesSection); if (InsidePanel.IsVisible) ShowSection(InsideSection); then?.Invoke(); }
            add(items, $"{o.Called ?? "(no name)"}, type {s.Type}", null, null, null);
            line();

            if (editor.RoomOf(s) is { } room)
            {
                add(items, "Select the whole room", () => SelectRoom(room.Room), "All its pieces: they move, turn, copy and delete as one, and it stays a room", null);
                line();
            }
            if (Containers.CanHold(s, typeTable, typeNames))
            {
                var inside = editor.ContentsOf(s);
                var box = add(items, inside.Count == 0 ? "Inside: nothing" : $"Inside: {inside.Count}", () => { }, null, null);
                foreach (var i in inside)
                {
                    var one = add(box.Items, ItemText(i), () => { }, null, null);
                    one.Icon = new Image { Width = 24, Height = 24, Source = ItemPicture(Containers.PictureOf(typeNames, i.Type)) };
                    add(one.Items, "Change…", () => Contents(() => { propTarget = i; ShowContents(o, sameObject: true); }), "Its properties, in the section Properties", null);
                    add(one.Items, "Take out", () => { Contents(); propTarget = i; insideOf = s; OnTakeOut(null, null); }, "Removes it from the map", null);
                }
                if (inside.Count > 0) box.Items.Add(new Separator());
                add(box.Items, "Put something in…", () => Contents(() => { PutPanel.BringIntoView(); PutSearch.Focus(); }), null, null);
            }
            if (o.Kind == ObjectFileKind.Nonfixed)
            {
                var props = editor.PropertiesOf(s).Where(p => p.Id != PropertyNames.Contents).ToList();
                var change = add(items, "Change", () => { }, null, null);
                foreach (var p in props)
                    add(change.Items, $"{p.Name}: {MeaningOf(p.Id, s.Type).Describe(p.Value(), NameInProperty)}", () => Contents(() =>
                        PropList.SelectedItem = (PropList.ItemsSource as List<PropItem>)?.FirstOrDefault(x => x.Property.Id == p.Id)), MeaningOf(p.Id, s.Type).Text, null);
                if (props.Count > 0) change.Items.Add(new Separator());
                add(change.Items, "Add a property…", () => Contents(() => PropAddId.Focus()), null, null);
                add(change.Items, $"What every {o.Name ?? "object of the type"} has…", () => Contents(() => TypePanel.BringIntoView()), "Name, weight, hit points: for all of the type, on every map", null);
                if (props.Any(p => p.Id == PropertyNames.BookNumber)) add(items, "Its text…", () => Contents(() => BookPanel.BringIntoView()), null, null);
            }
            add(items, "Look at the model…", () => OpenViewer(s.Type, o.Model), null, "F3");
            add(items, "Others like it on this map", () => { ShowSection(FindSection); FindWhere.SelectedIndex = 0; FindText.Text = s.Type.ToString(); OnFind(null, null); }, null, null);
            line();
            add(items, "Hide", () => OnHide(null, null), "Out of sight in the editor; Ctrl+H shows everything again", "H");
            add(items, "Hide all others", () => OnHideOthers(null, null), "To work on this alone", "Shift+H");
            add(items, "Lock", () => OnLock(null, null), "Clicks no longer select it", "L");
            if (o.Kind == ObjectFileKind.Nonfixed) add(items, "Jump to after its script", () => OnToggleAfter(null, null), "Shows where its script, or the script that moves it, leaves things", "J");
            line();
            add(items, "Replace its type…", () => OnReplaceType(null, null), "Another type in its place, here or everywhere", "Ctrl+R");
            add(items, "Move", () => View.Mode = ViewMode.Move, "Then drag it", "D2");
            add(items, "Turn", () => View.Mode = ViewMode.Rotate, "Then drag it", "D3");
            add(items, "Put on the ground", () => OnDropToGround(null, null), null, "End");
            add(items, "Duplicate", () => OnDuplicate(null, null), null, "Ctrl+D");
            add(items, "Repeat many times…", () => OnRepeat(null, null), "A row of copies, each a step on from the last", "Ctrl+Shift+D");
            add(items, "Cut", () => OnCut(null, null), null, "Ctrl+X");
            add(items, "Copy with the ground", () => OnPrefabCopy(null, null), "To paste here or on another map", "Ctrl+C");
            add(items, "Delete", () => OnDelete(null, null), null, "Delete");
        }
    }
}
