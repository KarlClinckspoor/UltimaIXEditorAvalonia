using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > Ready-made set-ups: things that take several objects, link numbers and scripts, made from what is selected.</summary>
    public sealed class SetUpsWindow : Window
    {
        readonly TextBlock said = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 48, Margin = new Thickness(0, 8, 0, 0) };
        readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(300) };
        readonly List<Action> refresh = new();

        static TextBlock Words(string text, bool strong = false) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal };

        public SetUpsWindow(MainWindow main)
        {
            Title = "Ready-made set-ups";
            Width = 560; Height = 440; MinWidth = 480; MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Ready-made set-ups");
            var tabs = new TabControl { Padding = new Thickness(0) };
            void Tab(string name, string about, Action<StackPanel> fill)
            {
                var p = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { Words(about) } };
                fill(p);
                tabs.Items.Add(new TabItem { Header = new TextBlock { Text = name, FontSize = 13 }, Padding = new Thickness(0, 0, 14, 0), Content = new ScrollViewer { Content = p } });
            }
            Button Make(StackPanel p, Func<(string Says, bool Ready)> state, Func<string> make)
            {
                var now = Words("", strong: true);
                var b = new Button { Content = "Make it" };
                b.Click += (_, _) => said.Text = make();
                void Look() { var (says, ready) = state(); now.Text = says; b.IsEnabled = ready; }
                refresh.Add(Look);
                p.Children.Add(now);
                p.Children.Add(b);
                Look();
                return b;
            }

            Tab("Lever and door", "A lever, button or switch opens a door or a gate, and shuts it again. Select the lever and the door together in the view: click one, then Ctrl+click the other. Two wings of one door can go together.", p =>
            {
                var locked = new CheckBox { Content = "Lock the door: only the lever opens it", FontSize = 12, IsChecked = true };
                p.Children.Add(locked);
                Make(p, main.LeverAndDoors, () => main.MakeLever(locked.IsChecked == true));
            });
            Tab("Text on pick-up", "A text opens when the Avatar picks a thing up. The game stands still until it is closed. Select the thing.", p =>
            {
                var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, FontSize = 12, PlaceholderText = "What it says" };
                p.Children.Add(text);
                Make(p, () => main.ThingForText(text.Text), () => main.MakeText(text.Text));
            });
            Tab("There and back", "Two places joined both ways, on one map or on two. Whoever walks into one comes out beside the other. Press a button, then click the place in the view. Go to the other map in between, if it is there.", p =>
            {
                for (int i = 0; i < 2; i++)
                {
                    int which = i;
                    var b = new Button { Content = i == 0 ? "First place…" : "Second place…", Width = 120 };
                    var where = Words("");
                    where.VerticalAlignment = VerticalAlignment.Center;
                    b.Click += (_, _) => main.PickPlace(which);
                    refresh.Add(() => where.Text = main.PlaceInWords(which));
                    p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { b, where } });
                }
                Make(p, main.PlacesReady, main.MakeWay);
            });
            Tab("Only indoors", "Furniture that shows only while the Avatar is inside, as in the game's own houses. It keeps a town quick. Select the furniture and the house or room round it: the zone takes the size of all that is selected. The house itself always shows.", p =>
                Make(p, main.ThingsForIndoors, main.MakeIndoors));

            tabs.SelectionChanged += (_, _) => said.Text = "";
            DockPanel.SetDock(said, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { said, tabs } };
            watch.Tick += (_, _) => { foreach (var r in refresh) r(); };
            watch.Start();
            Closed += (_, _) => watch.Stop();
        }
    }

    public partial class MainWindow
    {
        SetUpsWindow setUpsWindow;
        readonly (int Map, MapEditor Editor, Vector3 At)?[] places = new (int, MapEditor, Vector3)?[2];
        int placePicked = -1;

        void OnSetUps(object sender, RoutedEventArgs e)
        {
            if (editor == null) { StatusText.Text = "Open a map first."; return; }
            if (setUpsWindow != null) { setUpsWindow.Activate(); return; }
            places[0] = places[1] = null;
            setUpsWindow = new SetUpsWindow(this);
            setUpsWindow.Closed += (_, _) => { setUpsWindow = null; placePicked = -1; };
            setUpsWindow.Show(this);
        }

        /// <summary>Runs one and says what came of it.</summary>
        string MakeSetUp(Func<string> make)
        {
            string answer = null;
            if (!Edit(() => answer = make())) return StatusText.Text;
            editors[editor.MapNumber] = editor;
            UpdateTitle();
            if (selected != null) ShowContents(selected, sameObject: true);
            return StatusText.Text = answer + " Ctrl+Z undoes it, Ctrl+S saves it.";
        }

        IReadOnlyList<SceneObject> Chosen => editor == null ? Array.Empty<SceneObject>() : SelectionForCopy().Where(o => !o.Source.Removed).ToList();

        internal (string, bool) LeverAndDoors()
        {
            var levers = Chosen.Where(o => SetUps.IsLever(o.Source, typeTable, typeNames)).ToList();
            var doors = Chosen.Where(o => SetUps.IsDoor(o.Source, typeTable)).ToList();
            string lever = levers.Count switch { 0 => "no lever yet", 1 => Called(levers[0].Source.Type), _ => "more than one lever" };
            string door = doors.Count switch { 0 => "no door yet", 1 => Called(doors[0].Source.Type), _ => $"{doors.Count} doors" };
            return ($"Selected: {lever}, {door}.", levers.Count == 1 && doors.Count > 0);
        }

        internal string MakeLever(bool locked) => MakeSetUp(() => SetUps.LeverOpensDoor(editor, Chosen.First(o => SetUps.IsLever(o.Source, typeTable, typeNames)), Chosen.Where(o => SetUps.IsDoor(o.Source, typeTable)).ToList(), locked));

        internal (string, bool) ThingForText(string text)
        {
            if (Chosen.Count != 1) return (Chosen.Count == 0 ? "Nothing is selected." : "Select one thing only.", false);
            var why = SetUps.WhyNoText(editor, Chosen[0]);
            return ($"Selected: {Called(Chosen[0].Source.Type)}. {why}", why == null && !string.IsNullOrWhiteSpace(text));
        }

        internal string MakeText(string text) => MakeSetUp(() => SetUps.TextOnPickUp(editor, Chosen[0], Chosen[0].Called ?? "A thing", text.Trim()));

        internal (string, bool) ThingsForIndoors()
        {
            int can = Chosen.Count(SetUps.CanHide), rest = Chosen.Count - can;
            return (Chosen.Count == 0 ? "Nothing is selected." : $"Selected: {can} {(can == 1 ? "thing" : "things")} to hide" + (rest > 0 ? $", {rest} that always {(rest == 1 ? "shows" : "show")} (scenery, people, or what has a link number already)." : "."), can > 0);
        }

        internal string MakeIndoors() => MakeSetUp(() => { var (low, high) = View.BoxOf(Chosen); return SetUps.OnlyIndoors(editor, Chosen, low, high); });

        internal void PickPlace(int which)
        {
            placePicked = which;
            StatusText.Text = "Click the place in the view: the ground or a floor. Esc leaves it.";
            Activate();
            View.Focus();
        }

        /// <summary>The next click in the view is the place asked for.</summary>
        bool OnPlaceClick(Point at)
        {
            if (placePicked < 0 || editor == null) return false;
            if (View.StandingPointAt(at) is not { } p) { StatusText.Text = "There is no ground there."; return true; }
            places[placePicked] = (editor.MapNumber, editor, new Vector3(p.MapX, p.MapY, p.Z));
            StatusText.Text = $"{(placePicked == 0 ? "First" : "Second")} place: {PlaceInWords(placePicked)}.";
            placePicked = -1;
            setUpsWindow?.Activate();
            return true;
        }

        internal string PlaceInWords(int which) => placePicked == which ? "click it in the view…"
            : places[which] is { } p ? FormattableString.Invariant($"{MapInWords(p.Map)}, at ({p.At.X / 128:0.#}, {p.At.Y / 128:0.#})") : "not picked yet";

        internal (string, bool) PlacesReady() => places[0] != null && places[1] != null ? ("Both places are picked.", true) : ("Pick two places.", false);

        internal string MakeWay()
        {
            if (!ZoneTemplate(out var record, out var segment)) return StatusText.Text;
            // the map may have been opened anew since the place was picked
            SetUps.End End(int i) { var (map, ed, at) = places[i].Value; return new(editor.MapNumber == map ? editor : editors.GetValueOrDefault(map) ?? ed, at); }
            var (one, other) = (End(0), End(1));
            string answer = MakeSetUp(() =>
            {
                string done = SetUps.ThereAndBack(one, other, record, segment);
                foreach (var e in new[] { one, other }) editors[e.Editor.MapNumber] = e.Editor;
                places[0] = places[1] = null;
                return done + (one.Editor != other.Editor ? " Each map has its own undo." : "");
            });
            if (current != null) ShowLinks(current, View.Objects);
            return answer;
        }
    }
}
