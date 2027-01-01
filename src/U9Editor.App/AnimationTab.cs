using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using U9.Formats.Models;
using U9Editor.Core;

namespace U9Editor.App
{
    // The object viewer's tab Change: speed, cutting and events of the animation shown, and its way through Blender.
    public sealed partial class ObjectViewerWindow
    {
        readonly TextBlock changeTitle = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock changeSaid = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        readonly StackPanel changes = new() { Spacing = 5 };
        readonly ListBox eventList = new() { FontSize = 12, Height = 150 };
        readonly TextBox percent = new() { FontSize = 12, Width = 54, Text = "100" }, likeBox = new() { FontSize = 12, Width = 60 };
        readonly TextBlock fromText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Width = 36 }, toText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Width = 36 };
        double cutFrom, cutTo;

        sealed record EventRow(int Index, string Text) { public override string ToString() => Text; }

        static readonly (string Name, int Kind, int Value)[] NewEvents =
        {
            ("Footstep, first foot", 4, 1), ("Footstep, second foot", 4, 2), ("Blow", 2, 1), ("Sound of the swing", 2, 994), ("Weapon trail on", 2, 997), ("Weapon trail off", 2, 996),
            ("Arrow taken", 2, 254), ("Arrow shot", 2, 253), ("Weapon to the hand or away", 2, 255), ("The end", 2, 999),
        };

        Control ChangeTab()
        {
            static Button B(string text, string tip, Action a)
            {
                var b = new Button { Content = text, FontSize = 12 };
                ToolTip.SetTip(b, tip);
                b.Click += (s, e) => a();
                return b;
            }
            static StackPanel Row(params Control[] c)
            {
                var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                r.Children.AddRange(c);
                return r;
            }
            static TextBlock Head(string t) => new() { Text = t, FontSize = 12, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 5, 0, 0) };
            static TextBlock Word(string t) => new() { Text = t, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

            percent.KeyDown += (s, e) => { if (e.Key == Key.Enter) { ChangeSpeed(); e.Handled = true; } };
            likeBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) { TakeOther(); e.Handled = true; } };
            likeBox.PlaceholderText = "number";
            changes.Children.Add(Head("Speed"));
            changes.Children.Add(Row(percent, Word("percent"), B("Set", "200 is twice as fast, 50 half as fast. Everything in it moves along.", ChangeSpeed)));
            changes.Children.Add(Head("Keep only a part"));
            changes.Children.Add(Row(B("From here", "The part begins where the slider stands", () => { cutFrom = time.Value; CutLabels(); }), fromText,
                                     B("To here", "The part ends where the slider stands", () => { cutTo = time.Value; CutLabels(); }), toText,
                                     B("Cut", "Takes away what is before and after", Cut)));
            changes.Children.Add(Head("Events"));
            eventList.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<EventRow>((r, _) => new TextBlock { Text = r?.Text });
            eventList.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x)) { Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(6, 2)) } });
            eventList.SelectionChanged += (s, e) =>
            {
                if (filling || animation == null || eventList.SelectedItem is not EventRow r) return;
                Run(false);
                time.Value = animation.Events[r.Index].Ms;
            };
            changes.Children.Add(eventList);
            var add = new Button { Content = "Add here ▾", FontSize = 12 };
            ToolTip.SetTip(add, "A new event where the slider stands");
            var menu = new MenuFlyout();
            foreach (var (name, kindOf, value) in NewEvents)
            {
                var item = new MenuItem { Header = name };
                item.Click += (s, e) => Change("add an event to", a => AnimationEditing.Add(a, new((int)Math.Round(time.Value), kindOf, value)), name + " added.");
                menu.Items.Add(item);
            }
            add.Flyout = menu;
            changes.Children.Add(Row(add, B("Move here", "Moves the event picked to where the slider stands", () =>
                                         { if (Picked() is { } r) Change("move an event of", a => AnimationEditing.Put(a, r.Index, a.Events[r.Index] with { Ms = (int)Math.Round(time.Value) }), "Moved."); }),
                                     B("Remove", "Takes the event picked away", () => { if (Picked() is { } r) Change("remove an event of", a => AnimationEditing.Remove(a, r.Index), "Removed."); })));
            changes.Children.Add(Row(B("Repeat from here", "At its end it goes back to where the slider stands, and repeats", () =>
                                         Change("repeat", a => AnimationEditing.Repeat(a, a.Loop?.AtMs ?? a.Milliseconds, time.Value), "It repeats from here."))));
            changes.Children.Add(Head("Another movement in its place"));
            changes.Children.Add(Row(Word("That of"), likeBox, B("Take it", "Everyone who uses this animation moves like the other one then", TakeOther)));
            changes.Children.Add(Row(B("To Blender…", "Writes the model with this animation to a .glb file", () => ToBlender()), B("From Blender…", "Puts the movement of a .glb file in its place", () => FromBlender())));
            changes.Children.Add(Row(B("As the game has it", "Takes back every change to this animation, also those saved", () =>
                Change("put back", _ => ModelAnimation.Read(main.Animations.Original(animation.Number)), "It is the game's own again."))));
            return new ScrollViewer { Content = new StackPanel { Margin = new Thickness(0, 6, 8, 0), Children = { changeTitle, changes, changeSaid } } };
        }

        EventRow Picked()
        {
            if (eventList.SelectedItem is EventRow r) return r;
            changeSaid.Text = "Pick an event in the list first.";
            return null;
        }

        static string Seconds(double ms) => string.Create(CultureInfo.InvariantCulture, $"{ms / 1000:0.00} s");
        void CutLabels() { fromText.Text = Seconds(cutFrom); toText.Text = Seconds(cutTo); }

        /// <summary>Fills the tab for the animation shown.</summary>
        void ShowChanges(bool another)
        {
            changes.IsVisible = animation != null;
            changeTitle.Text = animation == null ? "Pick an animation in the tab Animations first." : $"{animation.Number}  {animation.Name}";
            if (another) { changeSaid.Text = animation == null ? "" : "Everyone who uses this animation gets the change."; percent.Text = "100"; }
            if (animation == null) return;
            cutFrom = 0; cutTo = time.Maximum;
            CutLabels();
            int was = (eventList.SelectedItem as EventRow)?.Index ?? -1;
            var rows = animation.Events.Select((e, i) => new EventRow(i, $"{Seconds(e.Ms)}  {AnimationList.Say(e) ?? "does nothing"}")).ToList();
            filling = true;
            eventList.ItemsSource = rows;
            eventList.SelectedItem = another ? null : rows.ElementAtOrDefault(was);
            filling = false;
        }

        void Change(string what, Func<ModelAnimation, ModelAnimation> make, string said)
        {
            if (animation == null) return;
            try { changeSaid.Text = main.ChangeAnimation(animation.Number, make(animation), what) ? said + " Ctrl+Z undoes it, Ctrl+S saves it." : "Nothing to change."; }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException) { changeSaid.Text = "Not done: " + ex.Message; }
        }

        void ChangeSpeed()
        {
            if (!double.TryParse(percent.Text?.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) { changeSaid.Text = "A number, such as 150."; return; }
            Change("change the speed of", a => AnimationEditing.Speed(a, p / 100), $"Now at {p.ToString("0.#", CultureInfo.InvariantCulture)} percent.");
            percent.Text = "100";       // the next one counts from here
        }

        void Cut()
        {
            int lost = 0;
            Change("cut", a => AnimationEditing.Cut(a, cutFrom, cutTo, out lost), "Cut.");
            if (lost > 0) changeSaid.Text += $" {lost} event{(lost == 1 ? " was" : "s were")} outside and {(lost == 1 ? "is" : "are")} gone.";
        }

        void TakeOther()
        {
            if (animation == null) return;
            if (!int.TryParse(likeBox.Text?.Trim(), out int n) || main.AnimationOf(n) is not { } other || n == animation.Number) { changeSaid.Text = "The number of another animation."; return; }
            bool fits = animations?.FirstOrDefault(a => a.Number == n)?.Suits(limbs) != false;
            int number = animation.Number;
            Change("change", _ => other.As(number), $"It moves like {n} now." + (fits ? "" : " That one is made for another body."));
        }

        async void ToBlender()
        {
            if (animation == null || record == null) return;
            var (body, clip, number) = (record, animation, model);
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"Animation {clip.Number} for Blender", DefaultExtension = "glb", SuggestedFileName = $"model{number}-anim{clip.Number}.glb",
                FileTypeChoices = new[] { new FilePickerFileType("Binary glTF") { Patterns = new[] { "*.glb" } } },
            });
            if (f?.TryGetLocalPath() is not string path) return;
            try
            {
                File.WriteAllBytes(path, GltfModel.ExportAnimated(body, number, clip, main.ReadBitmap));
                changeSaid.Text = $"Written to {path}. Set the scene to 30 frames a second in Blender before you import it.";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { changeSaid.Text = "Not written: " + ex.Message; }
        }

        async void FromBlender()
        {
            if (animation == null) return;
            var clip = animation;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"A movement for animation {clip.Number}", FileTypeFilter = new[] { new FilePickerFileType("Binary glTF") { Patterns = new[] { "*.glb" } } },
            });
            if ((files.Count > 0 ? files[0].TryGetLocalPath() : null) is not string path || animation?.Number != clip.Number) return;
            var notes = new List<string>();
            Change("import", a =>
            {
                var glb = File.ReadAllBytes(path);
                int of = GltfModel.ModelOf(glb) ?? throw new InvalidDataException("The file does not tell which model it is of: its mesh or armature must keep the name u9_model_ with the number.");
                return GltfModel.ImportAnimation(glb, main.ModelFile.Read(of) ?? throw new InvalidDataException($"There is no model {of}."), a, null, notes).As(a.Number);
            }, $"Taken from {Path.GetFileName(path)}.");
            if (notes.Count > 0) changeSaid.Text += " " + string.Join(". ", notes) + ".";
        }

        /// <summary>An animation changed, here or by undo: its line in the list, and the picture when it is the one shown.</summary>
        internal void AnimationChanged(int number)
        {
            if (animations == null) return;
            int i = animations.FindIndex(a => a.Number == number);
            if (i >= 0 && main.AnimationOf(number) is { } now) animations[i] = AnimationList.EntryOf(number, now);
            if (animation?.Number != number) { ListAnimations(); return; }
            double at = time.Value;
            bool running = motion.IsEnabled;
            Run(false);
            animation = main.AnimationOf(number);
            filling = true;
            time.Maximum = Math.Max(1, Math.Max(animation.EndMs, animation.Loop?.AtMs ?? 0));
            time.Value = playedMs = Math.Min(at, time.Maximum);
            filling = false;
            ListAnimations();       // frames it, too
            Marks();
            AnimationFacts(animations[i]);
            ShowChanges(another: false);
            Draw();
            if (running) Run(true);
        }
    }

    public partial class MainWindow
    {
        AnimationStore animationStore;
        internal AnimationStore Animations => animationStore;

        internal bool ChangeAnimation(int number, ModelAnimation made, string what)
        {
            if (editor == null) throw new InvalidOperationException("Open a map first.");
            bool done = editor.ChangeAnimation(number, made.Write(), what);
            if (done) { editors[editor.MapNumber] = editor; StatusText.Text = $"Animation {number} changed. Ctrl+Z undoes it, Ctrl+S saves it."; }
            UpdateTitle();
            return done;
        }

        void OnAnimationEdited(int number)
        {
            editors[editor.MapNumber] = editor;
            sceneFiles?.Forget(number);
            viewerWindow?.AnimationChanged(number);
            UpdateTitle();
        }

        internal string SaveFromWindow() { OnSave(null, null); return StatusText.Text; }

        /// <summary>Ctrl+Z or Ctrl+Y in a window beside the map; what the status line says of it.</summary>
        internal string UndoFromWindow(bool again) { if (again) OnRedo(null, null); else OnUndo(null, null); return StatusText.Text; }
    }
}
