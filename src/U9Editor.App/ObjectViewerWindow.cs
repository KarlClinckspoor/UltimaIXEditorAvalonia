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
    public sealed partial class ObjectViewerWindow : Window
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

        // the animations
        readonly TabControl tabs = new() { Padding = new Thickness(0) };
        readonly TextBox animationFilter = new() { PlaceholderText = "Name, number or body", FontSize = 12 };
        readonly CheckBox fitting = new() { Content = "Only those made for such a body", IsChecked = true, FontSize = 12 };
        readonly TextBlock animationText = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock animationFacts = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 84, Margin = new Thickness(0, 6, 0, 0) };
        readonly ListBox animationList = new() { FontSize = 12 };
        readonly StackPanel player = new() { Spacing = 2, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        readonly Button run = new() { FontSize = 12, Width = 86, HorizontalContentAlignment = HorizontalAlignment.Center };
        readonly Slider time = new() { Minimum = 0, SmallChange = 33, LargeChange = 330 };
        readonly Canvas marks = new() { Height = 9, Margin = new Thickness(10, 0) };
        readonly TextBlock timeText = new() { FontSize = 12, Width = 96, VerticalAlignment = VerticalAlignment.Center };
        readonly ComboBox speed = new() { FontSize = 12, ItemsSource = new[] { "¼ speed", "½ speed", "Full speed", "2 × speed" }, SelectedIndex = 2 };
        readonly CheckBox again = new() { Content = "Over and over", IsChecked = true, FontSize = 12 }, travel = new() { Content = "Moves from its place", FontSize = 12 };
        readonly DispatcherTimer motion = new() { Interval = TimeSpan.FromMilliseconds(33) };
        readonly System.Diagnostics.Stopwatch sinceTick = new();
        List<AnimationEntry> animations;
        ModelAnimation animation;
        (Vector3, Vector3)? box;
        Dictionary<int, Vector3> limbs = new();
        double playedMs;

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
            lod.SelectionChanged += (s, e) => { if (!filling) { About(); Frame(); Draw(); } };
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
            MakePlayer();
            DockPanel.SetDock(player, Dock.Bottom);
            middle.Children.Add(player);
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
            DockPanel.SetDock(facts, Dock.Top);
            right.Children.Add(facts);
            uses.DoubleTapped += (s, e) =>
            {
                if (uses.SelectedItem is not Use u) return;
                if (u.Script > 0) main.OpenScript(u.Script);
                else if (u.Map >= 0) main.FindType(type);
            };
            usesText.Margin = new Thickness(0, 6);
            var where = new DockPanel();
            DockPanel.SetDock(usesText, Dock.Top);
            where.Children.Add(usesText);
            where.Children.Add(uses);
            tabs.Margin = new Thickness(0, 8, 0, 0);
            tabs.Items.Add(new TabItem { Header = "Where it is used", Content = where, FontSize = 13 });
            tabs.Items.Add(new TabItem { Header = "Animations", Content = AnimationsTab(), FontSize = 13 });
            tabs.Items.Add(new TabItem { Header = "Change", Content = ChangeTab(), FontSize = 13 });
            ShowChanges(another: true);
            right.Children.Add(tabs);

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("270,*,300") };
            Grid.SetColumn(middle, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(middle);
            grid.Children.Add(right);
            Content = grid;
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) { changeSaid.Text = main.SaveFromWindow(); e.Handled = true; }
                else if (e.KeyModifiers == KeyModifiers.Control && (e.Key is Key.Z or Key.Y) && e.Source is not TextBox) { changeSaid.Text = main.UndoFromWindow(e.Key == Key.Y); e.Handled = true; }
            };
            Closed += (s, e) => { clock.Stop(); settle.Stop(); motion.Stop(); };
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

        Control AnimationsTab()
        {
            animationFilter.TextChanged += (s, e) => ListAnimations();
            fitting.IsCheckedChanged += (s, e) => ListAnimations();
            ToolTip.SetTip(fitting, "Other animations bend this model out of shape");
            animationList.SelectionChanged += (s, e) => { if (!filling) ShowAnimation(animationList.SelectedItem as AnimationEntry); };
            var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 4), Children = { animationFilter, fitting, animationText } };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(animationFacts, Dock.Bottom);
            var page = new DockPanel { Children = { top, animationFacts, animationList } };
            tabs.SelectionChanged += (s, e) => { if (tabs.SelectedIndex >= 1) ReadAnimations(); };
            return page;
        }

        void MakePlayer()
        {
            run.Click += (s, e) => Run(!motion.IsEnabled);
            time.PropertyChanged += (s, e) =>
            {
                if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty) return;
                TimeLabel();
                if (filling) return;
                playedMs = time.Value;           // moved by hand
                Draw(quick: true);
            };
            motion.Tick += (s, e) =>
            {
                if (animation == null) { Run(false); return; }
                double factor = speed.SelectedIndex switch { 0 => 0.25, 1 => 0.5, 3 => 2, _ => 1 };
                playedMs += sinceTick.Elapsed.TotalMilliseconds * factor;
                sinceTick.Restart();
                double at = animation.Loop != null ? again.IsChecked == true ? animation.Wrap(playedMs) : Math.Min(playedMs, animation.Loop.Value.AtMs)
                          : again.IsChecked == true ? playedMs % (animation.EndMs + 400.0) : playedMs;      // a rest at the end, to see how it ends
                double last = animation.Loop is { } l ? l.AtMs : animation.EndMs;
                filling = true; time.Value = Math.Min(at, time.Maximum); filling = false;
                if (again.IsChecked != true && playedMs >= last) { Run(false); Draw(); return; }
                Draw(quick: true, still: false);
            };
            travel.IsCheckedChanged += (s, e) => { if (!filling) { Frame(); Draw(); } };
            ToolTip.SetTip(travel, "Carries the model along the way of its root, as in a jump, a fall or a walk");
            marks.SizeChanged += (s, e) => Marks();
            var row = new DockPanel();
            DockPanel.SetDock(run, Dock.Left);
            DockPanel.SetDock(timeText, Dock.Right);
            run.VerticalAlignment = VerticalAlignment.Center;
            run.Margin = new Thickness(0, 9, 0, 0);
            timeText.Margin = new Thickness(8, 9, 0, 0);
            row.Children.Add(run);
            row.Children.Add(timeText);
            row.Children.Add(new StackPanel { Margin = new Thickness(6, 0, 0, 0), Children = { marks, time } });
            var none = new Button { Content = "Stand still", FontSize = 12 };
            ToolTip.SetTip(none, "Shows the model without an animation");
            none.Click += (s, e) => animationList.SelectedItem = null;
            player.Children.Add(row);
            player.Children.Add(new WrapPanel { Children = { speed, Space(again), Space(travel), Space(none) } });
            static Control Space(Control c) { c.Margin = new Thickness(12, 0, 0, 0); return c; }
        }

        async void ReadAnimations()
        {
            if (animations != null) return;
            string file = main.AnimationFile;
            if (file == null) { animationText.Text = "This game folder has no static/anim.flx."; return; }
            animationText.Text = "Reading the animations…";
            try { animations = await System.Threading.Tasks.Task.Run(() => AnimationList.Read(file)); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { animationText.Text = "The animations cannot be read: " + ex.Message; return; }
            foreach (int n in main.Animations?.Changed.Keys.ToList() ?? new())       // not saved yet
                if (animations.FindIndex(a => a.Number == n) is >= 0 and var i && main.AnimationOf(n) is { } now) animations[i] = AnimationList.EntryOf(n, now);
            ListAnimations();
        }

        /// <summary>Lists the animations; the one shown stays while the model has such a body.</summary>
        void ListAnimations()
        {
            if (animations == null) return;
            string q = animationFilter.Text?.Trim() ?? "";
            var made = animations.Where(a => a.Suits(limbs)).ToHashSet();
            var shown = animations.Where(a => (fitting.IsChecked != true || made.Contains(a)) &&
                (q.Length == 0 || a.Number.ToString() == q || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || a.Kind.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
            var keep = shown.FirstOrDefault(a => a.Number == animation?.Number);
            filling = true;
            animationList.ItemsSource = shown;
            animationList.SelectedItem = keep;
            filling = false;
            var own = main.MotionOf(type);
            animationText.Text = made.Count == 0 ? "No animation is made for a body like this one."
                : $"{made.Count} for a body like this one." + (own.Idle > 0 ? $" It stands with {own.Idle}" + (own.Walk != own.Idle ? $" and walks with {own.Walk}." : ".") : "");
            if (keep == null) ShowAnimation(null); else Frame();
        }

        void ShowAnimation(AnimationEntry entry)
        {
            Run(false);
            animation = entry != null ? main.AnimationOf(entry.Number) : null;
            player.IsVisible = animation != null;
            playedMs = 0;
            if (animation != null)
            {
                filling = true;
                time.Maximum = Math.Max(1, Math.Max(animation.EndMs, animation.Loop?.AtMs ?? 0));
                time.Value = 0;
                travel.IsChecked = animation.Loop == null;
                filling = false;
                Frame();
                Marks();
                Run(true);
            }
            else box = null;
            AnimationFacts(entry);
            ShowChanges(another: true);
            Draw();
        }

        void AnimationFacts(AnimationEntry entry)
        {
            if (animation == null) { animationFacts.Text = ""; return; }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            double pace = animation.ForwardSpeed;
            var lines = new List<string>
            {
                (entry.Kind.Length > 0 ? $"Made for: {entry.Kind}. " : "") + $"It moves {entry.Bones.Count} limbs" + (animation.Loop != null && pace >= 1 ? string.Create(inv, $" and carries the body {pace:0} units a second.") : "."),
            };
            var events = animation.Events.Where(e => AnimationList.Say(e) != null).OrderBy(e => e.Ms).Select(e => string.Create(inv, $"{e.Ms / 1000.0:0.00} {AnimationList.Say(e)}")).ToList();
            if (events.Count > 0) lines.Add("At second " + string.Join("; ", events.Take(6)) + (events.Count > 6 ? "; more above the slider." : "."));
            animationFacts.Text = string.Join("\n", lines);
        }

        void Run(bool on)
        {
            if (on && animation == null) return;
            if (on && again.IsChecked != true && time.Value >= time.Maximum - 1) playedMs = 0;
            if (on) { sinceTick.Restart(); motion.Start(); } else motion.Stop();
            run.Content = on ? "❚❚ Pause" : "▶ Play";
        }

        void Frame()
        {
            try { box = record != null && animation != null ? AnimationList.Box(record, Math.Max(0, lod.SelectedIndex), animation, travel.IsChecked == true) : null; }
            catch (InvalidDataException) { box = null; }
        }

        void TimeLabel() => timeText.Text = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{time.Value / 1000:0.00} of {time.Maximum / 1000:0.00} s");

        /// <summary>The events above the slider: footsteps, sounds, blows, where it goes back.</summary>
        void Marks()
        {
            marks.Children.Clear();
            TimeLabel();
            if (animation == null || marks.Bounds.Width < 20) return;
            foreach (var g in animation.Events.Where(e => AnimationList.Say(e) != null).GroupBy(e => e.Ms))
            {
                var first = g.First();
                var tick = new Border
                {
                    Width = 6, Height = 9, CornerRadius = new CornerRadius(2),
                    Background = first.Kind switch { 1 => Brushes.SteelBlue, 3 => Brushes.MediumPurple, 4 => Brushes.Peru, _ => first.Value == 999 ? Brushes.Gray : Brushes.Crimson },
                };
                ToolTip.SetTip(tick, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{g.Key / 1000.0:0.00} s: ") + string.Join(", ", g.Select(AnimationList.Say)));
                Canvas.SetLeft(tick, Math.Clamp(g.Key / time.Maximum, 0, 1) * marks.Bounds.Width - 3);
                marks.Children.Add(tick);
            }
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
            try { limbs = SappearModel.LimbPlaces(record); } catch (InvalidDataException) { limbs = new(); }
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
            ListAnimations();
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
        /// <param name="still">Whether to draw it properly when no other picture follows; not while an animation plays.</param>
        void Draw(bool quick = false, bool still = true)
        {
            if (stage.Bounds.Width < 16) return;
            if (record == null) { picture.Source = null; return; }
            int side = (int)Side;
            var px = ModelThumbnail.Render(record, main.ReadBitmap, side, textures, azimuth, elevation, Math.Max(0, lod.SelectedIndex),
                                           frames.Maximum > 0 && (frames.Value > 0 || play.IsChecked == true) ? (int)frames.Value : null, zoom, pan, quick ? 1 : 2,
                                           animation, time.Value, box, travel.IsChecked == true ? AnimationList.Way(animation, record, time.Value) : default);
            picture.Source = px != null ? MainWindow.ToBitmap(px, side) : null;
            settle.Stop();
            if (quick && still && !motion.IsEnabled) settle.Start();
        }
    }
}
