using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Formats.Bitmaps;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// The object viewer: every object type in a list, its model by itself at every level of detail and texture frame, its values,
    /// and where the game uses it.
    /// </summary>
    public sealed class ObjectViewerWindow : Window
    {
        readonly MainWindow main;
        readonly TextBox filter = new() { PlaceholderText = "Name or number", FontSize = 12 };
        readonly ComboBox kind = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly ListBox list = new() { FontSize = 12 };
        readonly Image picture = new() { Stretch = Stretch.None };
        readonly Border stage = new() { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x56, 0x5C, 0x66)) };
        readonly TextBlock nothing = new() { Text = "Pick a type on the left.", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock title = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock about = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock usesText = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        readonly ComboBox lod = new() { FontSize = 12, MinWidth = 180, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBox modelBox = new() { FontSize = 12, Width = 70, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock frameText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MinWidth = 74 };
        readonly Slider frames = new() { Minimum = 0, Maximum = 0, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 130 };
        readonly CheckBox play = new() { Content = "Play", FontSize = 12 };
        readonly StackPanel frameRow = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        readonly ListBox uses = new() { FontSize = 12 };
        readonly StackPanel typeButtons = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
        readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(180) };

        int type, model = -1;
        byte[] record;
        readonly Dictionary<(int, int), BitmapFrame> textures = new();
        float azimuth = 30, elevation = 20, zoom = 1;
        Vector2 pan;
        Point? grab;
        bool panning, filling;

        sealed record Use(string Text, int Map, int Script) { public override string ToString() => Text; }

        public ObjectViewerWindow(MainWindow main)
        {
            this.main = main;
            Title = "Object viewer";
            Width = 1120; Height = 760; MinWidth = 760; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "The object viewer");

            kind.ItemsSource = ModelPictures.KindNames();
            kind.SelectedIndex = 0;
            list.ItemTemplate = ModelPictures.Rows(() => main.Pictures);
            filter.TextChanged += (s, e) => Fill();
            kind.SelectionChanged += (s, e) => Fill();
            list.SelectionChanged += (s, e) => { if (!filling && list.SelectedItem is TypeItem t && t.Type != type) ShowType(t.Type); };

            var left = new DockPanel { Margin = new Thickness(6) };
            var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 4) };
            top.Children.Add(filter);
            top.Children.Add(kind);
            DockPanel.SetDock(top, Dock.Top);
            left.Children.Add(top);
            left.Children.Add(list);

            var view = new Panel();
            view.Children.Add(picture);
            view.Children.Add(nothing);
            stage.Child = view;
            stage.PointerPressed += (s, e) =>
            {
                var p = e.GetCurrentPoint(stage);
                grab = p.Position;
                panning = p.Properties.IsRightButtonPressed || p.Properties.IsMiddleButtonPressed || (e.KeyModifiers & KeyModifiers.Shift) != 0;
                e.Pointer.Capture(stage);
            };
            stage.PointerMoved += (s, e) =>
            {
                if (grab is not { } from) return;
                var at = e.GetPosition(stage);
                var d = at - from;
                grab = at;
                if (panning) pan += new Vector2((float)(d.X / Side), (float)(d.Y / Side));
                else
                {
                    azimuth -= (float)d.X * 0.5f;
                    elevation = Math.Clamp(elevation + (float)d.Y * 0.5f, -89, 89);
                }
                Draw(quick: true);
            };
            stage.PointerReleased += (s, e) => { grab = null; e.Pointer.Capture(null); Draw(); };
            stage.PointerWheelChanged += (s, e) =>
            {
                zoom = Math.Clamp(zoom * MathF.Pow(1.15f, (float)e.Delta.Y), 0.2f, 30f);
                Draw(quick: true);
                e.Handled = true;
            };
            stage.DoubleTapped += (s, e) => { azimuth = 30; elevation = 20; zoom = 1; pan = default; Draw(); };
            stage.SizeChanged += (s, e) => Draw();

            var bar = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            StackPanel Group(params Control[] c)
            {
                var g = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 14, 4) };
                g.Children.AddRange(c);
                return g;
            }
            TextBlock Label(string t) => new() { Text = t, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(lod, "The game draws coarser models farther away");
            lod.SelectionChanged += (s, e) => { if (!filling) { About(); Draw(); } };
            bar.Children.Add(Group(Label("Detail"), lod));
            frameRow.Children.Add(Label("Texture frame"));
            frameRow.Children.Add(frames);
            frameRow.Children.Add(frameText);
            frameRow.Children.Add(play);
            frameRow.Margin = new Thickness(0, 0, 14, 4);
            frames.PropertyChanged += (s, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty && !filling) { FrameLabel(); Draw(); } };
            play.IsCheckedChanged += (s, e) => { if (play.IsChecked == true) clock.Start(); else clock.Stop(); };
            clock.Tick += (s, e) => frames.Value = frames.Value >= frames.Maximum ? 0 : frames.Value + 1;
            settle.Tick += (s, e) => { settle.Stop(); if (grab == null) Draw(); };
            bar.Children.Add(frameRow);
            modelBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) { ShowModelTyped(); e.Handled = true; } };
            var show = new Button { Content = "Show", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            show.Click += (s, e) => ShowModelTyped();
            ToolTip.SetTip(modelBox, "A model's number in static/sappear.flx, whether a type uses it or not");
            bar.Children.Add(Group(Label("Model"), modelBox, show));

            var middle = new DockPanel { Margin = new Thickness(0, 6) };
            DockPanel.SetDock(bar, Dock.Bottom);
            middle.Children.Add(bar);
            middle.Children.Add(stage);

            var right = new DockPanel { Margin = new Thickness(8, 6) };
            var facts = new StackPanel { Spacing = 6 };
            facts.Children.Add(title);
            facts.Children.Add(about);
            Button Do(string text, string tip, Action a)
            {
                var b = new Button { Content = text, FontSize = 12 };
                ToolTip.SetTip(b, tip);
                b.Click += (s, e) => a();
                return b;
            }
            typeButtons.Children.Add(Do("Place", "Place an object of this type: click the ground in the main window", () => main.PlaceType(type)));
            typeButtons.Children.Add(Do("Find all", "List every object of this type on every map", () => main.FindType(type)));
            typeButtons.Children.Add(Do("Change values…", "The type's values, in the main window's section Every object of this type", () => main.EditType(type)));
            typeButtons.IsVisible = false;
            facts.Children.Add(typeButtons);
            facts.Children.Add(new TextBlock { Text = "Where it is used", FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });
            facts.Children.Add(usesText);
            DockPanel.SetDock(facts, Dock.Top);
            right.Children.Add(facts);
            uses.DoubleTapped += (s, e) =>
            {
                if (uses.SelectedItem is not Use u) return;
                if (u.Script > 0) main.OpenScript(u.Script);
                else if (u.Map >= 0) main.FindType(type);
            };
            right.Children.Add(uses);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("270,*,300") };
            Grid.SetColumn(middle, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(middle);
            grid.Children.Add(right);
            Content = grid;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
            Closed += (s, e) => { clock.Stop(); settle.Stop(); };
            Fill();
            Opened += (s, e) =>
            {
                filter.Focus();
                if (type == 0 && list.ItemsSource is List<TypeItem> { Count: > 0 } items) ShowType(items[0].Type);
            };
        }

        void Fill()
        {
            filling = true;
            var items = TypeItem.Filter(main.AllTypes, filter.Text, ModelPictures.KindAt(kind.SelectedIndex));
            list.ItemsSource = items;
            list.SelectedItem = items.FirstOrDefault(t => t.Type == type);
            filling = false;
        }

        /// <summary>Shows a type, with its own model or (for an object that has another) the one given.</summary>
        public void ShowType(int number, int shownModel = -1)
        {
            var item = main.AllTypes.FirstOrDefault(t => t.Type == number);
            if (item == null) return;
            type = number;
            if (list.ItemsSource is List<TypeItem> items && !items.Contains(item)) { filter.Text = ""; kind.SelectedIndex = 0; Fill(); }
            filling = true;
            list.SelectedItem = item;
            list.ScrollIntoView(item);
            filling = false;
            ShowModel(shownModel > 0 ? shownModel : item.Model);
            typeButtons.IsVisible = true;
            ShowUses();
        }

        void ShowModelTyped()
        {
            if (!int.TryParse(modelBox.Text?.Trim(), out int m) || !main.ModelFile.Has(m)) { usesText.Text = "There is no model with that number."; return; }
            type = 0;
            filling = true; list.SelectedItem = null; filling = false;
            typeButtons.IsVisible = false;
            ShowModel(m);
            var users = main.AllTypes.Where(t => t.Model == m).ToList();
            usesText.Text = users.Count == 0 ? "No type has this model. Single objects may." : "The model of these types:";
            uses.ItemsSource = users.Select(t => new Use($"{t.Type}  {t.Called ?? "(no name)"}", -1, 0)).ToList();
        }

        void ShowModel(int number)
        {
            model = number;
            try { record = number > 0 ? main.ModelFile.Read(number) : null; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { record = null; }
            if (!SappearModel.IsModel(record)) record = null;
            textures.Clear();
            zoom = 1; pan = default;
            filling = true;
            modelBox.Text = number > 0 ? number.ToString() : "";
            int levels = SappearModel.LodCount(record);
            var limits = SappearModel.LodThresholds(record);
            lod.ItemsSource = Enumerable.Range(0, levels).Select(i =>
            {
                int count = Triangles(i).Count;
                bool limited = i < limits.Length && i < levels - 1 && limits[i] < 0x80000000, never = i < limits.Length && i < levels - 1 && !limited;
                return $"{i + 1}: {(count == 0 ? "not drawn" : count + " triangles")}{(limited ? $", to {Math.Sqrt(limits[i]) / MapSpace.ObjectUnitsPerPoint:0.#} points" : never ? ", never used" : "")}";
            }).ToList();
            lod.SelectedIndex = levels > 0 ? 0 : -1;
            int most = 1;
            foreach (int t in Triangles(0).Select(t => t.Texture).Where(t => t >= 0).Distinct())
                try { most = Math.Max(most, main.ReadBitmap(t) is { } r ? Bitmap16.FrameCount(r) : 1); }
                catch (InvalidDataException) { }
            // -1 at the left end would be hard to name: frame 0 is what the model shows at first in nearly every case
            frames.Maximum = most - 1;
            frames.Value = 0;
            frameRow.IsVisible = most > 1;
            if (most == 1) play.IsChecked = false;
            FrameLabel();
            filling = false;
            nothing.IsVisible = record == null;
            nothing.Text = "It has no model.";
            About();
            Draw();
        }

        List<ModelTriangle> Triangles(int level)
        {
            if (record == null) return new();
            try { return SappearModel.Triangles(record, level).Where(t => !t.Invisible).ToList(); }
            catch (InvalidDataException) { return new(); }
        }

        void FrameLabel() => frameText.Text = $"{(int)frames.Value + 1} of {(int)frames.Maximum + 1}";

        void About()
        {
            var item = main.AllTypes.FirstOrDefault(t => t.Type == type);
            title.Text = type > 0 ? $"{item?.Called ?? "(no name)"}, type {type}" : $"Model {model}";
            var lines = new List<string>();
            if (type > 0)
            {
                var v = main.TypeValues[type];
                lines.Add($"{TypeCatalog.NameOf(item.Category)}.");
                lines.Add($"Hit points {v.HitPoints}, volume {v.Volume}, weight {v.Weight}{(v.Weight >= 254 ? " (cannot be picked up)" : "")}, usecode {v.Usecode}" + (v.Book > 0 ? $", book {v.Book}" : "") + ".");
            }
            var tris = Triangles(Math.Max(0, lod.SelectedIndex));
            if (record != null)
            {
                string size = "";
                if (tris.Count > 0)
                {
                    var low = new Vector3(float.MaxValue); var high = new Vector3(float.MinValue);
                    foreach (var t in tris) { low = Vector3.Min(low, Vector3.Min(t.P0, Vector3.Min(t.P1, t.P2))); high = Vector3.Max(high, Vector3.Max(t.P0, Vector3.Max(t.P1, t.P2))); }
                    var s = (high - low) / MapSpace.ObjectUnitsPerPoint;
                    size = $", {s.X:0.##} by {s.Y:0.##} points and {s.Z:0.##} high";
                }
                int parts = SappearModel.LimbIds(record).Length;
                lines.Add($"Model {model}{size}, {(parts == 1 ? "one part" : parts + " parts")}." +
                          (SappearModel.FacingOf(record) == SappearModel.Facing.None ? "" : " It turns to face the camera."));
                var tex = tris.Select(t => t.Texture).Where(t => t >= 0).Distinct().OrderBy(t => t).ToList();
                if (tex.Count > 0) lines.Add($"Texture{(tex.Count > 1 ? "s" : "")} {string.Join(", ", tex.Take(12))}{(tex.Count > 12 ? "…" : "")}.");
            }
            about.Text = string.Join("\n", lines);
        }

        void ShowUses()
        {
            var u = main.UsesOf(type);
            if (u == null) return;
            var rows = new List<Use>();
            foreach (var m in u.Maps)
            {
                var parts = new List<string>();
                if (m.Fixed > 0) parts.Add($"{m.Fixed} fixed");
                if (m.Nonfixed > 0) parts.Add($"{m.Nonfixed} nonfixed");
                if (m.Inside > 0) parts.Add($"{m.Inside} inside others");
                rows.Add(new Use($"Map {m.Map}{(m.Name != null ? " " + m.Name : "")}: {string.Join(", ", parts)}", m.Map, 0));
            }
            foreach (int s in u.Scripts) rows.Add(new Use($"Script {s}", -1, s));
            foreach (var p in u.Properties) rows.Add(new Use($"{PropertyNames.NameOf(p.Id)} on {p.Count}, most often {p.A}, {p.B}", -1, 0));
            uses.ItemsSource = rows;
            usesText.Text = rows.Count == 0 ? "No map has one and no script names it."
                : $"{u.Placed} on the maps, {u.Inside} inside others; {u.Scripts.Count} script{(u.Scripts.Count == 1 ? "" : "s")} name{(u.Scripts.Count == 1 ? "s" : "")} it. Double-click a map to list them, a script to open it.";
        }

        float Side => (float)Math.Max(16, Math.Min(stage.Bounds.Width, stage.Bounds.Height));

        /// <summary>Draws the model; quick (without smoothing) while it is being turned, then once more properly.</summary>
        void Draw(bool quick = false)
        {
            if (stage.Bounds.Width < 16) return;
            if (record == null) { picture.Source = null; return; }
            int side = (int)Side;
            var px = ModelThumbnail.Render(record, main.ReadBitmap, side, textures, azimuth, elevation, Math.Max(0, lod.SelectedIndex),
                                           frames.Maximum > 0 && (frames.Value > 0 || play.IsChecked == true) ? (int)frames.Value : null, zoom, pan, quick ? 1 : 2);
            picture.Source = px != null ? MainWindow.ToBitmap(px, side) : null;
            settle.Stop();
            if (quick) settle.Start();
        }
    }
}
