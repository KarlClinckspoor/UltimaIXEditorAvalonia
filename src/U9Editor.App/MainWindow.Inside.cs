using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using U9.Formats.Bitmaps;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // What is inside an object: the bag's window as the game shows it, a list for the rest, and putting things in and taking them out.
    public partial class MainWindow
    {
        /// <summary>The container whose contents are shown: the object itself, or one inside it.</summary>
        MapObject insideOf;
        /// <summary>The square picked for the next thing put in.</summary>
        (int Column, int Row)? squarePicked;
        readonly Dictionary<int, Bitmap> itemPictures = new();
        MapObject draggedItem;

        /// <summary>A picture of bitmap16.flx; null when there is none.</summary>
        Bitmap ItemPicture(int record)
        {
            if (record <= 0 || bitmaps == null) return null;
            if (itemPictures.TryGetValue(record, out var known)) return known;
            Bitmap made = null;
            try
            {
                if (record < bitmaps.Count && bitmaps.Read(record) is { } r)
                {
                    var f = Bitmap16.ReadFrame(r, 0);
                    var bmp = new WriteableBitmap(new PixelSize(f.Width, f.Height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Unpremul);
                    using (var fb = bmp.Lock())
                        for (int y = 0; y < f.Height; y++) System.Runtime.InteropServices.Marshal.Copy(f.Rgba, y * f.Width * 4, fb.Address + y * fb.RowBytes, f.Width * 4);
                    made = bmp;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is ArgumentException) { }
            return itemPictures[record] = made;
        }

        void InitInside()
        {
            PutList.ItemTemplate = new FuncDataTemplate<TypeItem>((t, _) =>
            {
                if (t == null) return new TextBlock();
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                row.Children.Add(new Image { Width = 32, Height = 32, Source = ItemPicture(Containers.PictureOf(typeNames, t.Type)) });
                row.Children.Add(new TextBlock { Text = $"{t.Called ?? "(no name)"}  ({t.Type})", VerticalAlignment = VerticalAlignment.Center });
                return row;
            });
            PutSearch.TextChanged += (s, e) => ListPuttable();
        }

        void ListPuttable()
        {
            if (allTypes == null || typeTable == null || !PutPanel.IsVisible) return;
            PutList.ItemsSource = TypeItem.Filter(allTypes.Where(t => Containers.WhyNot(typeTable, typeNames, t.Type, insideOf?.Type ?? 0) == null), PutSearch.Text, null)
                .OrderBy(t => t.Called ?? "~", StringComparer.OrdinalIgnoreCase).ToList();
        }

        string ItemText(MapObject i) => $"{typeNames?[i.Type] ?? "type " + i.Type} ({i.Type})" +
            string.Concat(editor.PropertiesOf(i).Where(p => p.Id == PropertyNames.Quantity).Select(p => $", {p.A} of them")) +
            (editor.ContentsOf(i).Count is int n && n > 0 ? $", holds {n}" : "");

        static bool Same(MapObject a, MapObject b) => a != null && b != null && a.FileOffset == b.FileOffset;

        /// <summary>Whether a thing is still inside an object, at any depth (an undo may have taken it away).</summary>
        bool StillInside(MapObject owner, MapObject item, int depth = 0) =>
            depth < 8 && editor.ContentsOf(owner).Any(i => Same(i, item) && i.Type == item.Type || StillInside(i, item, depth + 1));

        void HideInside()
        {
            InsidePanel.IsVisible = false;
            InsideNone.IsVisible = true;
            ContentsList.ItemsSource = null;
            insideOf = null;
        }

        void ShowInside(SceneObject owner)
        {
            if (insideOf == null || insideOf.Map != owner.Source.Map || !Same(insideOf, owner.Source) && !StillInside(owner.Source, insideOf)) insideOf = owner.Source;
            if (!Same(propTarget, insideOf) && Containers.CanHold(propTarget, typeTable, typeNames)) insideOf = propTarget;
            InsidePanel.IsVisible = Containers.CanHold(insideOf, typeTable, typeNames);
            InsideNone.IsVisible = !InsidePanel.IsVisible;
            if (!InsidePanel.IsVisible) { ContentsList.ItemsSource = null; return; }
            var items = editor.ContentsOf(insideOf);
            var window = ContainerWindow.Of(insideOf.Type);
            BagWindow.IsVisible = window != null;
            ContentsList.IsVisible = window == null && items.Count > 0;
            ContentsList.ItemsSource = window == null ? items.Select(i => new ContentItem { Item = i, Text = ItemText(i) }).ToList() : null;
            bool picked = !Same(propTarget, insideOf) && !Same(propTarget, owner.Source);
            TakeOutButton.IsEnabled = picked;
            string called = typeNames?[insideOf.Type] ?? "type " + insideOf.Type;
            InsideHeader.Text = items.Count == 0 ? $"Inside {called}: nothing" : Containers.Room(insideOf.Type) is int room ? $"Inside {called}: {items.Count} of {room}" : $"Inside {called}: {items.Count}";
            InsideHelp.Text = window != null
                ? "As the game shows it. Drag a thing to another square. Click a free square to choose where the next one goes."
                : insideOf.Type <= TypeCatalog.LastCreature ? "What they carry, and leave behind when they die."
                : "The game never shows what is inside this one. Opening it only lifts the lid, and breaking it deletes what it holds. Use a bag, or place things beside or inside it as objects of their own.";
            if (window != null) DrawBag(window, items);
            if (PutList.ItemsSource == null) ListPuttable();
        }

        void DrawBag(ContainerWindow w, List<MapObject> items)
        {
            BagWindow.Children.Clear();
            var back = ItemPicture(w.Picture);
            BagWindow.Width = back?.Size.Width ?? 280;
            BagWindow.Height = back?.Size.Height ?? 220;
            if (back != null) BagWindow.Children.Add(new Image { Source = back, Width = back.Size.Width, Height = back.Size.Height });
            var shown = w.Arrange(items);
            if (squarePicked is { } sq && (!w.Has(sq.Column, sq.Row) || shown.Any(s => s.Square == sq))) squarePicked = null;
            for (int r = 1; r <= w.Rows; r++)
                for (int c = 1; c <= w.Columns; c++)
                {
                    var at = (Column: c, Row: r);
                    var it = shown.Find(s => s.Square == at).Item;
                    bool on = it != null ? Same(it, propTarget) : squarePicked == at;
                    var cell = new Border
                    {
                        Width = ContainerWindow.Square, Height = ContainerWindow.Square, Tag = at, Background = Brushes.Transparent,
                        BorderThickness = new Thickness(on ? 2 : 1), BorderBrush = on ? Brushes.Gold : new SolidColorBrush(Colors.White, 0.35),
                        Cursor = new Cursor(StandardCursorType.Hand),
                    };
                    if (it != null)
                    {
                        var picture = ItemPicture(Containers.PictureOf(typeNames, it.Type));
                        cell.Child = picture != null ? new Image { Source = picture, Stretch = Stretch.None }
                            : new TextBlock { Text = it.Type.ToString(), FontSize = 10, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                        ToolTip.SetTip(cell, ItemText(it));
                    }
                    else ToolTip.SetTip(cell, $"Free: row {r}, column {c}");
                    cell.PointerPressed += (s, e) => { draggedItem = it; e.Handled = true; };
                    cell.PointerReleased += (s, e) =>
                    {
                        var from = draggedItem;
                        draggedItem = null;
                        e.Handled = true;
                        // the pointer stays with the square it was pressed on: which one is it over now?
                        var p = e.GetPosition(BagWindow);
                        var over = BagWindow.Children.OfType<Border>().FirstOrDefault(b => new Rect(Canvas.GetLeft(b), Canvas.GetTop(b), b.Width, b.Height).Contains(p))?.Tag as (int Column, int Row)?;
                        if (over == null || propOwner == null) return;
                        if (over == at) PickSquare(at, it);
                        else if (from != null) MoveInBag(from, over.Value);
                    };
                    var (x, y) = w.At(c, r);
                    Canvas.SetLeft(cell, x);
                    Canvas.SetTop(cell, y);
                    BagWindow.Children.Add(cell);
                }
            int lost = shown.Count(s => s.Square == null);
            if (lost > 0) InsideHelp.Text = $"{lost} more than fit: the game puts them on the ground when the bag is opened.";
        }

        void PickSquare((int Column, int Row) at, MapObject item)
        {
            squarePicked = item == null ? at : null;
            propTarget = item ?? insideOf;
            ShowContents(propOwner, sameObject: true);
        }

        void MoveInBag(MapObject item, (int Column, int Row) to)
        {
            var (owner, box) = (propOwner, insideOf);
            if (!Edit(() => editor.MoveInside(owner, box, item, to))) return;
            StatusText.Text = $"Moved {typeNames?[item.Type] ?? "it"} to row {to.Row}, column {to.Column}. Ctrl+Z undoes it.";
            propTarget = item;
            ShowContents(owner, sameObject: true);
        }

        void OnPutKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            if (PutList.SelectedItem == null && PutList.ItemsSource is List<TypeItem> { Count: > 0 } l) PutList.SelectedItem = l[0];
            OnPutIn(null, null);
            e.Handled = true;
        }

        void OnPutIn(object sender, RoutedEventArgs e)
        {
            if (propOwner == null || insideOf == null || editor == null) return;
            if (PutList.SelectedItem is not TypeItem t) { StatusText.Text = "Pick what to put in from the list first."; return; }
            if (!ParseValue(PutCount.Text, out int n)) { StatusText.Text = "How many is a whole number up to 65535."; return; }
            var (owner, box, at) = (propOwner, insideOf, squarePicked);
            MapObject made = null;
            // only gold and arrows are heaps: of anything else the first use takes the whole object
            bool heap = n < 2 || typeTable != null && NewGameItems.HeapLimit(typeTable[t.Type].Usecode) != null;
            if (!heap && n > 60) { StatusText.Text = "Only gold and arrows come in heaps. Of other things put in 60 at most at once."; return; }
            if (!Edit(() => made = heap ? editor.PutInside(owner, box, t.Type, at, n > 1 ? n : 0) : editor.PutInside(owner, box, t.Type, at, count: n))) return;
            squarePicked = null;
            propTarget = made;
            ShowContents(owner, sameObject: true);
            StatusText.Text = $"Put {t.Called ?? "type " + t.Type} in. Its properties are above. Ctrl+Z takes it out again.";
        }

        void OnTakeOut(object sender, RoutedEventArgs e)
        {
            if (propOwner == null || insideOf == null || propTarget == null) return;
            var owner = propOwner;
            var item = propTarget;
            // a container inside the object is shown open itself: it comes out of what holds it
            var from = Same(item, insideOf) ? HolderOf(owner.Source, item) : insideOf;
            if (from == null) return;
            string name = typeNames?[item.Type] ?? "type " + item.Type;
            if (!Edit(() => editor.TakeOut(owner, from, item))) return;
            propTarget = insideOf = from;
            ShowContents(owner, sameObject: true);
            StatusText.Text = $"Took {name} out: it is gone from the map. Ctrl+Z puts it back.";
        }

        MapObject HolderOf(MapObject from, MapObject item, int depth = 0)
        {
            foreach (var i in depth < 8 ? editor.ContentsOf(from) : new List<MapObject>())
                if (Same(i, item)) return from;
                else if (HolderOf(i, item, depth + 1) is { } h) return h;
            return null;
        }
    }
}
