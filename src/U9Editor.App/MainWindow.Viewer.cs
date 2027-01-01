using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // The object viewer's link to the main window, the type lists, and the Find tab's searches by what objects carry.
    public partial class MainWindow
    {
        ObjectViewerWindow viewerWindow;
        ModelPictures pictures;

        internal SearchData Lookup => new(typeNames, typeTable, triggerScripts);
        internal IReadOnlyList<TypeItem> AllTypes => allTypes;
        internal ModelPictures Pictures => pictures;
        internal ModelStore ModelFile => models;
        internal TypeTable TypeValues => typeTable;
        internal string AnimationFile => game == null ? null : U9.Mods.GamePaths.Find(game.Root, "static/anim.flx");
        SceneFiles SceneData => sceneFiles ??= game != null ? new SceneFiles(game.Root) { Edited = npcSchedules, EditedAnimations = animationStore } : null;
        internal ModelAnimation AnimationOf(int number) => SceneData?.Animation(number);
        /// <summary>What a character or creature stands and walks with; 0 for a type that has no such animation.</summary>
        internal (int Idle, int Walk) MotionOf(int type) =>
            type > 0 && SceneData?.Npcs is { } n && type < n.Count ? NpcMotion.Of(n.ControllerOf(type), n.IsFemale(type)) : (0, 0);
        internal byte[] ReadBitmap(int i) => textureFile?.Read(i);

        void InitTypeLists()
        {
            PlaceCategory.ItemsSource = ModelPictures.KindNames();
            PlaceCategory.SelectedIndex = 0;
            PlaceList.ItemTemplate = ModelPictures.Rows(() => pictures);
        }

        /// <summary>The types of the game just opened, with their kinds.</summary>
        void ListTypes()
        {
            pictures?.Dispose();
            pictures = new ModelPictures(game.StaticFolder, models?.Replaced, textureFile?.Changed);
            HashSet<int> weapons = null, armour = null;
            string exe = U9.Mods.GamePaths.Find(game.Root, "u9.exe");
            if (exe != null)
                try
                {
                    var tables = CombatTables.Load(exe);
                    weapons = tables.Weapons().Where(w => !w.IsLight && !w.IsShield).Select(w => w.Type).ToHashSet();
                    armour = tables.ArmourPieces().Select(a => a.Type).Concat(tables.Weapons().Where(w => w.IsShield).Select(w => w.Type)).ToHashSet();
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException) { }      // another version: names decide
            allTypes = new List<TypeItem>();
            if (typeTable == null) return;
            for (int t = 1; t < typeTable.Count; t++)
                if (t != TypeTable.PlaceholderType && (typeNames?[t] != null || typeTable[t].DefaultModel > 0))
                    allTypes.Add(new TypeItem
                    {
                        Type = t, Name = typeNames?[t], Model = typeTable[t].DefaultModel,
                        Category = TypeCatalog.Of(t, typeNames?[t], typeTable[t], weapons, armour) is var c && c == TypeCategory.Unnamed ? TypeCatalog.OfGroup(t) : c,
                        Groups = TypeCatalog.GroupsOf(t, typeNames?[t]),
                    });
            ShowShelves();
        }

        ObjectSearch Searcher => search ??= new ObjectSearch(game.Root, Lookup);
        (ObjectMap, ObjectMap)? OpenFiles(int map) => editors.TryGetValue(map, out var ed) ? (ed.Fixed, ed.Nonfixed) : editor?.MapNumber == map ? (editor.Fixed, editor.Nonfixed) : null;
        internal TypeUses UsesOf(int type) => game == null ? null : Searcher.UsesOf(type, maps, n => OpenFiles(n));

        // ---- the viewer

        void OnOpenViewer(object sender, RoutedEventArgs e)
        {
            var o = propTarget ?? selected?.Source;
            if (o != null && !o.Removed) OpenViewer(o.Type, ObjectQuery.ModelOf(o, typeTable));
            else OpenViewer(PlaceList.SelectedItem is TypeItem t ? t.Type : 0);
        }

        void OnViewPlaced(object sender, RoutedEventArgs e)
        {
            if (PlaceList.SelectedItem is TypeItem t) OpenViewer(t.Type); else StatusText.Text = "Pick a type in the list first.";
        }

        void OnViewType(object sender, RoutedEventArgs e) { if (typeShown >= 0) OpenViewer(typeShown); }

        /// <summary>Opens the object viewer (one window) at a type, showing its own model or another.</summary>
        void OpenViewer(int type, int model = -1)
        {
            if (models == null || typeTable == null) { StatusText.Text = "This game folder has no models (static/sappear.flx, types.dat)."; return; }
            if (viewerWindow == null)
            {
                viewerWindow = new ObjectViewerWindow(this);
                viewerWindow.Closed += (s, e) => viewerWindow = null;
                viewerWindow.Show(this);
            }
            else viewerWindow.Activate();
            if (type > 0) viewerWindow.ShowType(type, model);
        }

        /// <summary>From the viewer: the section Place with the type picked, ready to click the ground.</summary>
        internal void PlaceType(int type)
        {
            PlaceCategory.SelectedIndex = 0;
            PlaceSearch.Text = type.ToString();
            OnPlaceSearch(null, null);
            if (PlaceList.ItemsSource is not List<TypeItem> list || list.FirstOrDefault(t => t.Type == type) is not { } item) return;
            PlaceList.SelectedItem = item;
            ShowSection(PlaceSection);
            Activate();
            OnPlace(null, null);
        }

        /// <summary>From the viewer: the Find tab with every object of the type, on every map.</summary>
        internal void FindType(int type)
        {
            FindText.Text = type.ToString();
            FindWhere.SelectedIndex = AllMaps;
            ShowSection(FindSection);
            Activate();
            OnFind(null, null);
        }

        /// <summary>From the viewer: the type's values in the section Properties.</summary>
        internal void EditType(int type)
        {
            View.SelectObject(null);
            Select(null);
            ShowSection(TypeSection);
            ShowType(type);
            Activate();
        }

        internal void OpenScript(int slot) => OpenScriptEditor(slot);

        // ---- the Find tab

        const int ThisMap = 0, AllMaps = 1, Near = 2;
        bool selectingFound;

        void OnFindWhere(object sender, SelectionChangedEventArgs e)
        {
            if (FindRadiusRow == null) return;      // while the window is made
            FindRadiusRow.IsVisible = FindWhere.SelectedIndex == Near;
            if (FindWhere.SelectedIndex == Near || !string.IsNullOrWhiteSpace(FindText.Text)) OnFind(null, null);
        }

        /// <summary>A choice of the "By" menu: its term goes to the end of the query.</summary>
        void OnFindBy(object sender, RoutedEventArgs e)
        {
            if ((sender as MenuItem)?.Tag is not string term) return;
            string t = FindText.Text?.TrimEnd() ?? "";
            FindText.Text = t.Length > 0 ? t + " " + term : term;
            FindText.Focus();
            FindText.CaretIndex = FindText.Text.Length;
        }

        /// <summary>Lists what stands around the selected object, or around the middle of the view.</summary>
        void ListNear(ObjectQuery q)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (!float.TryParse(FindRadius.Text, System.Globalization.NumberStyles.Float, ci, out float radius) || radius <= 0)
            {
                FindHeader.Text = "Within takes a number of points, such as 10.";
                return;
            }
            bool bySelection = selected != null && !selected.Source.Removed;
            float x = bySelection ? selected.Source.MapX / MapSpace.ObjectUnitsPerPoint : View.Camera.Target.X;
            float row = bySelection ? selected.Source.MapY / MapSpace.ObjectUnitsPerPoint : View.Space.Row(View.Camera.Target.Z);
            var near = ObjectSearch.Near(editor.Objects, q, x, row, radius, Lookup).Where(n => n.Object != selected).ToList();
            FindResults.ItemsSource = near.Take(2000).Select(n => Found(n.Object, n.Distance)).ToList();
            FindHeader.Text = $"{(near.Count == 0 ? "Nothing" : near.Count.ToString())} within {radius:0.#} points of " +
                              (bySelection ? $"the selected {selected.Called ?? "type " + selected.Source.Type}" : "the middle of the view") +
                              (near.Count > 0 ? ", nearest first. Click one to select it." : ".");
        }

        /// <summary>The list of what is near follows the selection, unless it was made in the list itself.</summary>
        void NearFollows()
        {
            if (!selectingFound && FindWhere.SelectedIndex == Near && FindSection.IsOpen && editor != null && View.Space != null) OnFind(null, null);
        }

        void OnFindSelected(object sender, SelectionChangedEventArgs e)
        {
            if (FindResults.SelectedItem is not FoundObject { Object: { } o } f || f.Map != editor?.MapNumber || o.Source.Removed || editor.Objects.Of(o.Source) != o || o == selected) return;
            selectingFound = true;
            try { View.SelectObject(o); }
            finally { selectingFound = false; }
        }
    }
}
