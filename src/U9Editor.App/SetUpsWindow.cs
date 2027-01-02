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

        internal void Say(string text) => said.Text = text;

        public SetUpsWindow(MainWindow main)
        {
            Title = "Ready-made set-ups";
            Width = 660; Height = 460; MinWidth = 560; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Ready-made set-ups");
            var list = new ListBox { Width = 150, FontSize = 13, Margin = new Thickness(0, 0, 14, 0) };
            var page = new ScrollViewer();
            var pages = new List<Control>();
            void Tab(string name, string about, Action<StackPanel> fill)
            {
                var p = new StackPanel { Spacing = 8, Children = { Words(name, strong: true), Words(about) } };
                fill(p);
                pages.Add(p);
                list.Items.Add(new ListBoxItem { Content = name, Padding = new Thickness(8, 4) });
            }
            void Place(StackPanel p, int which, string name)
            {
                var b = new Button { Content = name + "…", Width = 150 };
                var where = Words("");
                where.VerticalAlignment = VerticalAlignment.Center;
                b.Click += (_, _) => main.PickPlace(which, name);
                refresh.Add(() => where.Text = main.PlaceInWords(which));
                p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { b, where } });
            }
            NumericUpDown Number(StackPanel p, string name, double value, double least, double most, double step, string tip)
            {
                var n = new NumericUpDown { Value = (decimal)value, Minimum = (decimal)least, Maximum = (decimal)most, Increment = (decimal)step, Width = 120, FontSize = 12, FormatString = "0.##" };
                ToolTip.SetTip(n, tip);
                var l = Words(name);
                l.Width = 150;
                l.VerticalAlignment = VerticalAlignment.Center;
                p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { l, n } });
                return n;
            }
            static double Of(NumericUpDown n) => (double)(n.Value ?? n.Minimum);
            ComboBox Choice(StackPanel p, string name, params string[] of)
            {
                var c = new ComboBox { ItemsSource = of, SelectedIndex = 0, FontSize = 12, MinWidth = 220 };
                var l = Words(name);
                l.Width = 150;
                l.VerticalAlignment = VerticalAlignment.Center;
                p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { l, c } });
                return c;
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
            Tab("Lift", "A platform that carries the Avatar between two places, up or along. Press a button, then click the place in the view. For a place in the air, pick the floor the lift is to reach, or give the height.", p =>
            {
                Place(p, 0, "From");
                Place(p, 1, "To");
                var up = Number(p, "Higher by, in points", 0, -120, 120, 0.25, "Added to the height of the second place. With only this, the lift goes straight up from the first");
                var starts = Choice(p, "It goes", "when someone steps on it", "at each use of the selected lever", "all the time, back and forth");
                var speed = Number(p, "Points a second", 0.55, 0.1, 1.15, 0.1, "The game's own lifts go 0.55");
                refresh.Add(() => speed.IsEnabled = starts.SelectedIndex != 2);
                Make(p, () => main.LiftReady((SetUps.LiftStarts)starts.SelectedIndex, Of(up)), () => main.MakeLift((SetUps.LiftStarts)starts.SelectedIndex, Of(up), Of(speed)));
            });
            Tab("Sliding things", "A lever moves things of any size to another place, a boulder or a part of a wall, and back at the next use. Select the things and the lever together, press the button and click where the first of them is to go.", p =>
            {
                Place(p, 0, "Where it goes");
                var up = Number(p, "Higher by, in points", 0, -60, 60, 0.25, "Added to the height of the place. With only this, it goes straight up or down");
                var time = Number(p, "Seconds", 4, 0.5, 15.5, 0.5, "How long it takes on its way");
                Make(p, () => main.SlideReady(Of(up)), () => main.MakeSlide(Of(up), Of(time)));
            });
            Tab("Coming and going", "Stones, platforms or bridges that fade away and come back by themselves, as at the lighthouse of Lantern Isle. Select them.", p =>
            {
                var how = Choice(p, "They show", "in turn: every second one", "all together");
                var time = Number(p, "Seconds for each turn", 6, 3, 300, 1, "Fading takes two of them");
                Make(p, () => main.ComeAndGoReady(how.SelectedIndex == 0), () => main.MakeComeAndGo(how.SelectedIndex == 0, Of(time)));
            });
            Tab("Shooter", "Something that shoots while the Avatar is in a place. It is not seen itself: put a statue or a hole in the wall where it stands.", p =>
            {
                Place(p, 0, "Shoots from");
                var up = Number(p, "Higher by, in points", 1, 0, 30, 0.25, "Added to the height of the place it shoots from");
                Place(p, 1, "Shoots into");
                var size = Number(p, "Its size, in points", 4, 1, 30, 1, "Each way, round the place clicked");
                var what = Choice(p, "It shoots", "arrows: 5 to 19 health", "fireballs: 10 to 49 health");
                var aim = Choice(p, "It aims", "at the Avatar", "at the middle of the place: one can dodge");
                var time = Number(p, "Every so many seconds", 3, 0.5, 60, 0.5, "While the Avatar is in the place");
                Make(p, main.PlacesHere, () => main.MakeShooter(Of(up), Of(size), what.SelectedIndex == 0, aim.SelectedIndex == 0, Of(time)));
            });
            Tab("Trap", "A place that hurts: on coming in, and again as long as the Avatar stays. It is not seen itself: put spikes, a fire or an odd floor there. The Avatar has 30 to 120 health.", p =>
            {
                Place(p, 0, "The place");
                var size = Number(p, "Its size, in points", 2, 0.5, 30, 0.5, "Each way, round the place clicked");
                var kind = Choice(p, "It hurts by", SetUps.Hurts.Select(h => h.Name.ToLowerInvariant()).ToArray());
                var much = Number(p, "Health it takes", 10, 1, 255, 1, "Each time");
                var time = Number(p, "Again after seconds", 2, 0.5, 60, 0.5, "While the Avatar stays");
                Make(p, main.PlaceHere, () => main.MakeTrap(Of(size), kind.SelectedIndex, (int)Of(much), Of(time)));
            });
            Tab("Fountain", "A fountain the Avatar drinks from by using it.", p =>
            {
                Place(p, 0, "The place");
                var type = Choice(p, "It looks", SetUps.Fountains.Select(f => f.Name.ToLowerInvariant()).ToArray());
                var water = Choice(p, "The water gives", SetUps.Waters.Select(w => w.Name.ToLowerInvariant()).ToArray());
                Make(p, main.PlaceHere, () => main.MakeFountain(type.SelectedIndex, water.SelectedIndex));
            });
            Tab("Text on pick-up", "A text opens when the Avatar picks a thing up. The game stands still until it is closed. Select the thing.", p =>
            {
                var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, FontSize = 12, PlaceholderText = "What it says" };
                p.Children.Add(text);
                Make(p, () => main.ThingForText(text.Text), () => main.MakeText(text.Text));
            });
            Tab("There and back", "Two places joined both ways, on one map or on two. Whoever walks into one comes out beside the other. Press a button, then click the place in the view. Go to the other map in between, if it is there.", p =>
            {
                Place(p, 0, "First place");
                Place(p, 1, "Second place");
                Make(p, main.PlacesReady, main.MakeWay);
            });
            Tab("Only indoors", "Furniture that shows only while the Avatar is inside, as in the game's own houses. It keeps a town quick. Select the furniture and the house or room round it: the zone takes the size of all that is selected. The house itself always shows.", p =>
                Make(p, main.ThingsForIndoors, main.MakeIndoors));

            list.SelectionChanged += (_, _) => { page.Content = pages[Math.Max(0, list.SelectedIndex)]; page.Offset = default; said.Text = ""; main.ForgetPlaces(); };
            list.SelectedIndex = 0;
            DockPanel.SetDock(said, Dock.Bottom);
            DockPanel.SetDock(list, Dock.Left);
            Content = new DockPanel { Margin = new Thickness(14), Children = { list, said, page } };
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
        string placeName;

        void OnSetUps(object sender, RoutedEventArgs e)
        {
            if (editor == null) { StatusText.Text = "Open a map first."; return; }
            if (setUpsWindow != null) { setUpsWindow.Activate(); return; }
            places[0] = places[1] = null;
            setUpsWindow = new SetUpsWindow(this);
            setUpsWindow.Closed += (_, _) => { setUpsWindow = null; placePicked = -1; };
            PassKeys(setUpsWindow, t => setUpsWindow?.Say(t));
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
            int can = Chosen.Count(o => SetUps.CanHide(o, typeTable)), rest = Chosen.Count - can;
            return (Chosen.Count == 0 ? "Nothing is selected." : $"Selected: {can} {(can == 1 ? "thing" : "things")} to hide" + (rest > 0 ? $", {rest} that always {(rest == 1 ? "shows" : "show")} (scenery, people, doors, what is locked or has a link number already)." : "."), can > 0);
        }

        internal string MakeIndoors() => MakeSetUp(() => { var (low, high) = View.BoxOf(Chosen); return SetUps.OnlyIndoors(editor, Chosen, low, high); });

        internal void ForgetPlaces() { places[0] = places[1] = null; placePicked = -1; }

        internal void PickPlace(int which, string name)
        {
            placePicked = which;
            placeName = name;
            StatusText.Text = name + ": click it in the view, on the ground or a floor. Esc leaves it.";
            Activate();
            View.Focus();
        }

        /// <summary>The next click in the view is the place asked for.</summary>
        bool OnPlaceClick(Point at)
        {
            if (placePicked < 0 || editor == null) return false;
            if (View.StandingPointAt(at) is not { } p) { StatusText.Text = "There is no ground there."; return true; }
            places[placePicked] = (editor.MapNumber, editor, new Vector3(p.MapX, p.MapY, p.Z));
            int which = placePicked;
            placePicked = -1;
            StatusText.Text = $"{placeName}: {PlaceInWords(which)}.";
            setUpsWindow?.Activate();
            return true;
        }

        internal string PlaceInWords(int which) => placePicked == which ? "click it in the view…"
            : places[which] is { } p ? FormattableString.Invariant($"{MapInWords(p.Map)}, at ({p.At.X / 128:0.#}, {p.At.Y / 128:0.#})") : "not picked yet";

        /// <summary>A picked place, when it is on the open map.</summary>
        Vector3? Here(int which) => editor != null && places[which] is { } p && p.Map == editor.MapNumber ? p.At : null;
        static Vector3 Up(double points) => new(0, 0, (float)(points * 128));
        IReadOnlyList<SceneObject> Levers => Chosen.Where(o => SetUps.IsLever(o.Source, typeTable, typeNames)).ToList();
        IReadOnlyList<SceneObject> NotLevers => Chosen.Where(o => !SetUps.IsLever(o.Source, typeTable, typeNames)).ToList();
        string SelectedLevers() => Levers.Count switch { 0 => "No lever is selected", 1 => $"Selected: {Called(Levers[0].Source.Type)}", _ => $"Selected: {Levers.Count} levers" };

        internal (string, bool) PlaceHere() => Here(0) != null ? ("The place is picked.", true) : (places[0] != null ? "The place is on another map." : "Pick the place.", false);
        internal (string, bool) PlacesHere() => Here(0) != null && Here(1) != null ? ("Both places are picked.", true) : ("Pick two places on this map.", false);

        internal (string, bool) LiftReady(SetUps.LiftStarts starts, double up)
        {
            bool places = Here(0) != null && (Here(1) != null || up != 0), lever = starts != SetUps.LiftStarts.ByLever || Levers.Count > 0;
            return ((places ? Here(1) != null ? "Both places are picked." : "The lift goes straight up or down." : "Pick two places on this map, or one and a height.") + (starts == SetUps.LiftStarts.ByLever ? $" {SelectedLevers()}." : ""), places && lever);
        }

        internal string MakeLift(SetUps.LiftStarts starts, double up, double speed) => MakePlaced(() => SetUps.LiftBetween(editor, Here(0).Value, (Here(1) ?? Here(0).Value) + Up(up), starts, Levers, (int)Math.Round(speed * 128)));

        internal (string, bool) SlideReady(double up)
        {
            var things = NotLevers;
            return ($"{SelectedLevers()}, and {(things.Count == 1 ? Called(things[0].Source.Type) ?? "one thing" : $"{things.Count} things")} to move." + (Here(0) == null && up == 0 ? " Pick where to, or give a height." : ""), Levers.Count > 0 && things.Count > 0 && (Here(0) != null || up != 0));
        }

        internal string MakeSlide(double up, double seconds) => MakePlaced(() =>
        {
            var things = NotLevers;
            var first = things[0].Source;
            var by = Here(0) is { } to ? to - new Vector3(first.MapX, first.MapY, first.Z) : Vector3.Zero;
            return SetUps.Slide(editor, things, Levers, by + Up(up), seconds);
        });

        internal (string, bool) ComeAndGoReady(bool inTurn)
        {
            int can = Chosen.Count(SetUps.CanWork);
            return (Chosen.Count == 0 ? "Nothing is selected." : can < Chosen.Count ? $"{Chosen.Count - can} of the {Chosen.Count} selected cannot come and go: people, or what has a link number already." : $"Selected: {can} {(can == 1 ? "thing" : "things")}.", can == Chosen.Count && can >= (inTurn ? 2 : 1));
        }

        internal string MakeComeAndGo(bool inTurn, double seconds) => MakeSetUp(() => SetUps.ComeAndGo(editor, Chosen, inTurn, seconds));
        internal string MakeShooter(double up, double size, bool arrows, bool aims, double seconds) => MakePlaced(() => SetUps.Shooter(editor, Here(0).Value + Up(up), Here(1).Value, (float)size * 128, arrows, aims, seconds));
        internal string MakeTrap(double size, int kind, int much, double seconds) => MakePlaced(() => SetUps.Trap(editor, Here(0).Value, (float)size * 128, SetUps.Hurts[kind].Kind, much, seconds));
        internal string MakeFountain(int type, int water) => MakePlaced(() => SetUps.Fountain(editor, Here(0).Value, SetUps.Fountains[type].Type, SetUps.Waters[water].Bits));

        string MakePlaced(Func<string> make) => MakeSetUp(() => { var done = make(); ForgetPlaces(); return done; });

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
