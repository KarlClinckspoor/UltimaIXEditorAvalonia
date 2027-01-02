using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Small helpers: things that hang on walls, cut, paste in place, repeat, and the shelves of favourite and recent types.</summary>
    public partial class MainWindow
    {
        // ---- against the wall

        void OnPlacePicked(object sender, SelectionChangedEventArgs e)
        {
            if (PlaceList.SelectedItem is not TypeItem t) { ShowStar(PlaceStar, null); return; }
            PlaceWall.IsChecked = WallSide.Hangs(t.Called);
            PlaceWallTurn.SelectedIndex = 0;
            ShowPlaceWall();
            ShowStar(PlaceStar, t.Type);
        }

        void OnPlaceWall(object sender, RoutedEventArgs e) => ShowPlaceWall();
        void ShowPlaceWall()
        {
            PlaceWallRow.IsVisible = PlaceHeight.SelectedIndex == 0;
            PlaceWallTurn.IsVisible = PlaceWall.IsChecked == true;
        }

        /// <summary>Places the type with its back to the wall under the mouse; false where there is none.</summary>
        bool PlaceOnWall(Point where, TypeItem t, ObjectFileKind kind, out SceneObject placed)
        {
            placed = null;
            if (PlaceHeight.SelectedIndex != 0 || PlaceWall.IsChecked != true || View.WallAt(where) is not { } wall || View.ModelBox(t.Model) is not { } box) return false;
            var back = WallSide.BackOf(t.Type, t.Called);
            for (int i = PlaceWallTurn.SelectedIndex; i > 0; i--) back = new Vector2(-back.Y, back.X);
            var (at, yaw) = WallSide.Stand(wall.At, wall.Outward, box.Min, box.Max, back);
            SceneObject made = null;
            Edit(() => made = editor.Place(kind, t.Type, at, yaw));
            placed = made;
            return true;
        }

        // ---- cut, paste in place, repeat

        List<SceneObject> cutObjects;
        Prefab clipCut;         // what was cut and not pasted yet: it goes back with its own links and scripts

        void OnCut(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            var cut = SelectionForCopy().ToList();
            int n = cut.Count;
            var before = prefabClip;
            OnPrefabCopy(null, null);
            if (n == 0 || prefabClip == before) return;
            OnDelete(null, null);
            if (!cut.All(o => o.Source.Removed)) return;         // refused: the status line says why
            (clipCut, cutObjects) = (prefabClip, cut);
            StatusText.Text = $"Cut {(n == 1 ? "1 object" : n + " objects")}. Ctrl+V pastes, Ctrl+Shift+V puts them where they were, here or on another map.";
        }

        void OnPasteInPlace(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            if (prefabClip is not { FromX: >= 0 } p) { StatusText.Text = prefabClip == null ? "Nothing to paste: copy or cut objects first." : "A prefab from the library has no place of its own. Ctrl+V pastes it where you click."; return; }
            bool same = p.SourceMap == editor.MapNumber, back = same && clipCut == p && cutObjects.All(o => o.Source.Removed);        // not when Ctrl+Z has brought it back
            var opt = PasteOptionsFromPanel();
            opt.Exact = (new Vector3(p.FromX * 128, p.FromRow * 128, 0), 0);
            opt.Description = "paste in place";
            if (same) { opt.Ground = PrefabGround.None; opt.KeepAbsent = true; }
            if (back) { opt.NewLinks = false; opt.CopyScripts = false; }
            PasteResult r = null;
            Edit(() => r = editor.PastePrefab(p, p.FromX, p.FromRow, opt));
            if (r == null) return;
            if (back) clipCut = null;
            AfterPaste(r);
            StatusText.Text = $"Pasted {r.Objects.Count} {(r.Objects.Count == 1 ? "object" : "objects")} in the same place" + (same && !back ? ", on top of what was copied if that is still there" : "") +
                (r.LinkShift != 0 ? $"; links moved up by {r.LinkShift}" : "") + (r.Slots.Count > 0 ? $"; {r.Slots.Count} scripts copied" : "") + (r.People > 0 ? $"; {r.People} left out, as each is one person" : "") + ". Ctrl+Z undoes it.";
            UpdateTitle();
        }

        RepeatWindow repeatWindow;
        List<SceneObject> repeated;

        void OnRepeat(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            var list = SelectionForCopy().ToList();
            if (list.Count == 0) { StatusText.Text = "Select what to repeat first."; return; }
            repeatWindow?.Close();
            repeated = list;
            repeatEditor = editor;
            repeatWindow = new RepeatWindow(this, list.Count == 1 ? Called(list[0].Source.Type) : $"{list.Count} objects", View.SizeOf(list), list.All(editor.StandsOnGround));
            repeatWindow.Closed += (_, _) => repeatWindow = null;
            repeatWindow.Show(this);
        }

        MapEditor repeatEditor;
        long repeatStep;

        internal string Repeat(int times, Vector3 step, float turn, bool ground, out bool made)
        {
            made = false;
            if (editor != repeatEditor || editor == null) return "Another map is open now: select there and choose Repeat again.";
            List<SceneObject> copies = null;
            if (!Edit(() => copies = editor.Repeat(repeated, times, step, turn, ground))) return StatusText.Text;
            made = true;
            repeatStep = editor.NewestStep;
            View.SetSelection(copies, copies[^1]);
            UpdateTitle();
            return StatusText.Text = $"{copies.Count} {(copies.Count == 1 ? "copy" : "copies")} made and selected. Ctrl+Z undoes them all.";
        }

        /// <summary>Takes the last repeat back, unless something else was done since.</summary>
        /// <summary>Takes the copies back; false when something else was done since.</summary>
        internal bool UndoRepeat()
        {
            if (editor != repeatEditor || editor == null || editor.NewestStep != repeatStep) return false;
            OnUndo(null, null);
            return true;
        }

        // ---- the shelves: favourite and recent types above the lists of Place and the Building kit

        const int MostRecent = 8;
        int? starred;           // the type the kit's star is about

        void ShowStar(Avalonia.Controls.Primitives.ToggleButton star, int? type)
        {
            star.IsEnabled = type != null;
            star.IsChecked = type is { } t && settings.FavouriteTypes?.Contains(t) == true;
        }

        void OnPlaceStar(object sender, RoutedEventArgs e) { if (PlaceList.SelectedItem is TypeItem t) Favour(t.Type, PlaceStar.IsChecked == true); }
        void OnKitStar(object sender, RoutedEventArgs e) { if (KitPicked is { } p) Favour(p.Type, KitStar.IsChecked == true); }

        void Favour(int type, bool on)
        {
            settings.FavouriteTypes ??= new();
            settings.FavouriteTypes.Remove(type);
            if (on) settings.FavouriteTypes.Add(type);
            settings.Save();
            ShowShelves();
            StatusText.Text = on ? $"{Called(type)} stays above the list." : $"{Called(type)} is no favourite any more.";
        }

        void UsedType(int type)
        {
            settings.RecentTypes ??= new();
            if (settings.RecentTypes.FirstOrDefault(-1) == type) return;
            settings.RecentTypes.Remove(type);
            settings.RecentTypes.Insert(0, type);
            if (settings.RecentTypes.Count > MostRecent) settings.RecentTypes.RemoveRange(MostRecent, settings.RecentTypes.Count - MostRecent);
            settings.Save();
            ShowShelves();
        }

        void ShowShelves()
        {
            Fill(PlaceShelf, _ => true, t => { PlaceSearch.Text = ""; PlaceCategory.SelectedIndex = 0; PlaceList.SelectedItem = allTypes.FirstOrDefault(a => a.Type == t); if (PlaceList.SelectedItem is { } row) PlaceList.ScrollIntoView(row); });
            Fill(KitShelf, t => kit?.Pieces.ContainsKey(t) == true, t =>
            {
                KitSearch.Text = "";
                var row = (KitList.ItemsSource as IEnumerable<Control>)?.FirstOrDefault(c => (c.Tag as KitItem)?.Piece.Type == t);
                if (row == null) return;
                KitList.SelectedItem = row;
                KitList.ScrollIntoView(row);
            });
            if (PlaceList.SelectedItem is TypeItem p) ShowStar(PlaceStar, p.Type);
            ShowStar(KitStar, KitPicked?.Type);

            void Fill(WrapPanel shelf, Func<int, bool> there, Action<int> pick)
            {
                shelf.Children.Clear();
                var liked = settings.FavouriteTypes ?? new();
                foreach (int type in liked.Concat((settings.RecentTypes ?? new()).Where(t => !liked.Contains(t))))
                {
                    if (!there(type) || allTypes.FirstOrDefault(t => t.Type == type) is not { } item) continue;
                    bool star = liked.Contains(type);
                    var picture = new Image { Width = 32, Height = 32 };
                    pictures?.Show(item.Model, picture);
                    var chip = new Border
                    {
                        Child = picture, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.5), Cursor = new Cursor(StandardCursorType.Hand),
                        BorderBrush = star ? Brushes.Goldenrod : Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)),
                    };
                    ToolTip.SetTip(chip, $"{Called(type)} ({type}){(star ? ", a favourite" : ", used recently")}");
                    chip.PointerPressed += (_, e) => { pick(type); e.Handled = true; };
                    shelf.Children.Add(chip);
                }
                shelf.IsVisible = shelf.Children.Count > 0;
            }
        }
    }
}
