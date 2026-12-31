using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>What the schedule window needs from the main window.</summary>
    public interface IScheduleHost
    {
        MapEditor Editor { get; }
        /// <summary>An NPC's name; empty when it has none.</summary>
        string NpcName(int npc);
        string TypeName(int type);
        /// <summary>The highway picked in the section Highways, or null.</summary>
        Highway PickedHighway { get; }
        /// <summary>The highway point whose marker is selected, or 0.</summary>
        int SelectedPoint { get; }
        /// <summary>Runs an edit as one undo step of the open map; the reason it failed, or null.</summary>
        string RunEdit(Action a);
        void ShowPlace(ScheduleEntry e);
        /// <summary>A place for a home: the map, the position, and what it is.</summary>
        (int Map, int X, int Y, int Z, string What)? PlaceForHome();
        void ShowHome(int npc);
    }

    /// <summary>
    /// The characters: name and home (runtime/NPC.FLX), and what each does through the day (static/activity.flx): its schedules, their entries in words, and a form to add and
    /// change them. Every change is an undo step of the open map, saved with Ctrl+S there.
    /// </summary>
    public sealed class ScheduleWindow : Window
    {
        readonly IScheduleHost host;
        readonly TextBox filter = new() { PlaceholderText = "Filter by name or number", FontSize = 12 };
        readonly CheckBox onlyWith = new() { Content = "Only those with schedules", FontSize = 12 };
        readonly ListBox npcs = new() { FontSize = 12 }, schedules = new() { FontSize = 12, Height = 120 }, entries = new() { FontSize = 12 };
        readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 0, 0, 4) };
        readonly TextBox who = new() { FontSize = 12, Width = 170, MaxLength = NpcTable.MaxName, PlaceholderText = "name" };
        readonly TextBlock home = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        readonly Button homeHere, homeShow, rename;
        readonly TextBox name = new() { FontSize = 12, Width = 150, MaxLength = NpcSchedules.MaxName, PlaceholderText = "name" };
        readonly ComboBox kind = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch }, choice = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        readonly TextBlock help = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, MinHeight = 66 };
        readonly TextBlock labelA = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, labelB = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBox a = new() { FontSize = 12 }, b = new() { FontSize = 12 }, time = new() { FontSize = 12, PlaceholderText = "any time, or 6:30" }, seconds = new() { FontSize = 12, PlaceholderText = "none" };
        readonly TextBlock problems = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed };
        readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4) };
        readonly Button fromView, change;
        int npc = -1;
        bool filling;

        sealed record NpcItem(int Npc, string Text) { public override string ToString() => Text; }
        sealed record Choice(int A, int B, string Text) { public override string ToString() => Text; }

        public ScheduleWindow(IScheduleHost host)
        {
            this.host = host;
            Title = "Characters and schedules";
            Width = 1120; Height = 720; MinWidth = 900; MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Characters and schedules");

            Button B(string text, string tip, Action act)
            {
                var x = new Button { Content = text, FontSize = 12, Margin = new Thickness(0, 0, 4, 4) };
                ToolTip.SetTip(x, tip);
                x.Click += (s, e) => act();
                return x;
            }
            WrapPanel Row(params Control[] c) { var w = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; foreach (var x in c) w.Children.Add(x); return w; }

            // the characters
            var left = new DockPanel { Width = 250, Margin = new Thickness(8) };
            var over = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 4), Children = { filter, onlyWith } };
            DockPanel.SetDock(over, Dock.Top);
            left.Children.Add(over);
            left.Children.Add(npcs);

            // the entry's form
            foreach (var k in ScheduleGuide.Kinds) kind.Items.Add(k.Name);
            var form = new Grid { ColumnDefinitions = new("90,*"), RowDefinitions = new("Auto,Auto,Auto,Auto,Auto,Auto") };
            void Put(Control c, int row, int column, int span = 1) { c.Margin = new Thickness(0, 0, 0, 4); Grid.SetRow(c, row); Grid.SetColumn(c, column); Grid.SetColumnSpan(c, span); form.Children.Add(c); }
            Put(kind, 0, 0, 2);
            Put(choice, 1, 0, 2);
            Put(labelA, 2, 0); Put(a, 2, 1);
            Put(labelB, 3, 0); Put(b, 3, 1);
            Put(new TextBlock { Text = "Starts at", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 4, 0); Put(time, 4, 1);
            Put(new TextBlock { Text = "Seconds", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 5, 0); Put(seconds, 5, 1);
            ToolTip.SetTip(time, "The time of day in the game. When it comes, the character breaks off what they are doing and goes on here. Before it, they wait here. A schedule starts at its first entry and waits there until its time.");
            ToolTip.SetTip(choice, "Fills in the numbers below");
            fromView = B("From main window", "Fills in the highway picked in the section Highways, or the highway point selected in the view", FromView);
            change = B("Change", "Changes the entry picked in the list to this", () => EditEntries("change an entry", (l, i) => { l[i] = Form() with { Unused = l[i].Unused }; return i; }, needsPick: true));
            var right = new StackPanel
            {
                Width = 320, Margin = new Thickness(8), Children =
                {
                    new TextBlock { Text = "Entry", FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) },
                    form, fromView,
                    Row(B("Add", "Puts this in after the entry picked in the list, or at the end", () => EditEntries("add an entry", (l, i) => { l.Insert(i < 0 ? l.Count : i + 1, Form()); return i < 0 ? l.Count - 1 : i + 1; })), change),
                    help,
                },
            };

            rename = B("Rename", "Gives the character this name. The game finds their spoken lines by name and text: the shipped ones lose their voices and changed wording.", RenameCharacter);
            homeHere = B("Home here", "A new game puts the character where the selected object is, or in the middle of the view", HomeHere);
            homeShow = B("Show home", "Goes to where a new game puts the character", () => host.ShowHome(npc));

            // the schedules and their entries
            var middle = new DockPanel { Margin = new Thickness(0, 8) };
            var top = new StackPanel
            {
                Children =
                {
                    title, Row(who, rename, homeHere, homeShow), home, new TextBlock { Text = "Schedules", FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 4) }, schedules,
                    Row(B("New schedule", "Adds a schedule with the first free number", NewSchedule), B("Delete schedule", "Deletes the schedule picked in the list", DeleteSchedule), name, B("Rename", "Gives the schedule this name, which only the editor shows", Rename)),
                    new TextBlock { Text = "Its entries, in order; after the last, the first again", FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 4) },
                },
            };
            DockPanel.SetDock(top, Dock.Top);
            var under = new StackPanel
            {
                Children =
                {
                    Row(B("Up", "Moves the entry up", () => Shift(-1)), B("Down", "Moves the entry down", () => Shift(1)),
                        B("Remove", "Removes the entry", () => EditEntries("remove an entry", (l, i) => { l.RemoveAt(i); return Math.Min(i, l.Count - 1); }, needsPick: true)),
                        B("Show on map", "Goes to the entry's highway or point in the main window", () => { if (Entry is { } e) host.ShowPlace(e); })),
                    new ScrollViewer { MaxHeight = 90, Content = problems },
                },
            };
            DockPanel.SetDock(under, Dock.Bottom);
            middle.Children.Add(top);
            middle.Children.Add(under);
            middle.Children.Add(entries);

            var root = new DockPanel();
            DockPanel.SetDock(status, Dock.Bottom);
            DockPanel.SetDock(left, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            root.Children.Add(status);
            root.Children.Add(left);
            root.Children.Add(right);
            root.Children.Add(middle);
            Content = root;

            filter.TextChanged += (s, e) => ListNpcs();
            onlyWith.IsCheckedChanged += (s, e) => ListNpcs();
            npcs.SelectionChanged += (s, e) => { if (!filling && npcs.SelectedItem is NpcItem i) { npc = i.Npc; ShowNpc(0, -1); } };
            schedules.SelectionChanged += (s, e) => { if (!filling) ShowEntries(-1); };
            entries.SelectionChanged += (s, e) => { if (!filling && Entry is { } x) Fill(x); };
            kind.SelectionChanged += (s, e) => ShowKind();
            choice.SelectionChanged += (s, e) =>
            {
                if (filling || choice.SelectedItem is not Choice c) return;
                a.Text = c.A.ToString();
                if (Kind.Tag is 1 or 2 or 3) b.Text = c.B.ToString();
            };
            kind.SelectedIndex = 0;
            status.Text = "Changes are undo steps of the open map: Ctrl+Z here or there undoes them, Ctrl+S saves. Try them in a new game.";
            ListNpcs();
            ShowNpc(0, -1);
        }

        IReadOnlyList<NpcSchedule> List => npc >= 0 ? host.Editor?.Schedules?.Of(npc) ?? Array.Empty<NpcSchedule>() : Array.Empty<NpcSchedule>();
        NpcSchedule Schedule => schedules.SelectedIndex is >= 0 and int i && i < List.Count ? List[i] : null;
        ScheduleEntry? Entry => Schedule is { } s && entries.SelectedIndex is >= 0 and int i && i < s.Entries.Count ? s.Entries[i] : null;
        EntryKind Kind => ScheduleGuide.Kinds[Math.Max(0, kind.SelectedIndex)];
        string NameOf(int n) => host.NpcName(n) is { Length: > 0 } s ? s : "NPC " + n;

        void ListNpcs()
        {
            string f = filter.Text?.Trim() ?? "";
            var all = host.Editor?.Schedules;
            filling = true;
            npcs.ItemsSource = Enumerable.Range(1, NpcSchedules.Npcs - 1)
                .Where(n => onlyWith.IsChecked != true || all?.Of(n).Count > 0)
                .Where(n => f.Length == 0 || (int.TryParse(f, out int number) ? n == number : NameOf(n).Contains(f, StringComparison.OrdinalIgnoreCase)))
                .Select(n => new NpcItem(n, $"{n}  {NameOf(n)}" + (all?.Of(n).Count is > 0 and int c ? $"   ({c})" : ""))).ToList();
            npcs.SelectedItem = (npcs.ItemsSource as List<NpcItem>).FirstOrDefault(i => i.Npc == npc);
            filling = false;
        }

        public void Say(string text) => status.Text = text;

        /// <summary>Goes to an NPC.</summary>
        public void Open(int number)
        {
            if (number is < 1 or >= NpcSchedules.Npcs) return;
            if (number != npc) { filter.Text = ""; onlyWith.IsChecked = false; npc = number; ListNpcs(); ShowNpc(0, -1); }
            if (npcs.SelectedItem != null) npcs.ScrollIntoView(npcs.SelectedItem);
            Activate();
        }

        /// <summary>The schedules changed (an edit, undo or redo), or another map is open.</summary>
        public void Changed(int number)
        {
            ListNpcs();
            if (number == npc || number < 0) ShowNpc(schedules.SelectedIndex, entries.SelectedIndex);
        }

        void ShowNpc(int schedule, int entry)
        {
            title.Text = npc < 0 ? "Pick a character" : $"{NameOf(npc)} (NPC {npc})" + (List.Count == 0 ? ": no schedules. They keep to their Default Activity." : "");
            var c = host.Editor?.Characters;
            var at = npc > 0 && npc < c?.Count ? c.PlaceOf(npc) : null;
            who.Text = npc > 0 ? host.NpcName(npc) : "";
            who.IsEnabled = rename.IsEnabled = npc > 0 && npc < c?.Count;
            homeHere.IsEnabled = homeShow.IsEnabled = at != null;
            home.Text = npc < 0 ? "" : at is { } p ? $"A new game puts them on map {p.Map} at {p.MapX / 128.0:0.0}, {p.MapY / 128.0:0.0}."
                : "The world has no single one of them: place objects of this type on the maps.";
            filling = true;
            schedules.ItemsSource = List.Select((s, i) => $"{s.Number}  {s.Name}   {s.Entries.Count} {(s.Entries.Count == 1 ? "entry" : "entries")}" + (i == 0 && s.Number == 1 ? "   the one they start with" : "")).ToList();
            schedules.SelectedIndex = Math.Min(Math.Max(0, schedule), List.Count - 1);
            filling = false;
            var wrong = ScheduleGuide.Problems(List, host.Editor?.Highways, host.Editor?.HighwayPlaces);
            if (List.Count > 0 && npc > 0 && npc < c?.Count && c[npc].IsTemplate)
                wrong.Insert(0, "This is a creature template: its copies do not follow schedules. Use the Default Activity field of the placed object.");
            problems.Text = string.Join("\n", wrong);
            ShowEntries(entry);
        }

        void ShowEntries(int pick)
        {
            var s = Schedule;
            name.Text = s?.Name ?? "";
            filling = true;
            entries.ItemsSource = s?.Entries.Select((e, i) => $"{i + 1,2}.  {ScheduleGuide.Describe(e, host.TypeName, n => List.FirstOrDefault(x => x.Number == n)?.Name)}").ToList();
            entries.SelectedIndex = s == null ? -1 : Math.Min(pick, s.Entries.Count - 1);
            filling = false;
            ShowKind();
        }

        void Fill(ScheduleEntry e)
        {
            int k = ScheduleGuide.Kinds.ToList().FindIndex(x => x.Tag == e.Tag);
            if (k < 0) { status.Text = $"The game does not know entries of kind {e.Tag}."; return; }
            kind.SelectedIndex = k;
            a.Text = e.A.ToString();
            b.Text = e.B.ToString();
            time.Text = e.Minute > 0 ? ScheduleGuide.Clock(e.Minute) : "";
            seconds.Text = e.Seconds > 0 ? e.Seconds.ToString() : "";
            PickChoice();
        }

        /// <summary>The fields that this kind of entry has, and what can be picked for them.</summary>
        void ShowKind()
        {
            var k = Kind;
            help.Text = k.Help;
            labelA.Text = k.A ?? "";
            labelB.Text = k.B ?? "";
            labelA.IsVisible = a.IsVisible = k.A != null;
            labelB.IsVisible = b.IsVisible = k.B != null;
            seconds.IsEnabled = k.Lasts;
            fromView.IsVisible = k.Tag is 1 or 2 or 3;
            var ed = host.Editor;
            int here = ed?.MapNumber ?? -1;
            int On(int point) => ed?.HighwayPlaces?.MapOf(point) ?? -1;
            string Map(int m) => m < 0 ? "map unknown" : "map " + m;
            List<Choice> l = k.Tag switch
            {
                1 or 2 => ed?.Highways?.Highways.OrderBy(h => On(h.From) == here ? 0 : 1).ThenBy(h => h.From).ThenBy(h => h.To).Select(h => new Choice(h.From, h.To, $"{h.From} → {h.To}   {Map(On(h.From))}")).ToList(),
                3 => ed?.Highways?.Points.OrderBy(p => On(p.Id) == here ? 0 : 1).ThenBy(p => p.Id).Select(p => new Choice(p.Id, Math.Max(0, On(p.Id)), $"{p.Id}   {Map(On(p.Id))}, {p.X / 128}, {p.Y / 128}")).ToList(),
                4 => ScheduleGuide.Activities.Select(x => new Choice(x.Number, 0, x.Name + (x.Target != null ? $"   (target: {x.Target})" : ""))).ToList(),
                7 or 10 => List.Select(s => new Choice(s.Number, 0, $"{s.Number}  {s.Name}")).ToList(),
                12 => Schedule?.Entries.Where(e => e.Tag == 11).Select(e => new Choice(e.A, 0, "label " + e.A)).ToList(),
                9 => new() { new(0, 0, "OO Trigger A"), new(1, 0, "OO Trigger B"), new(2, 0, "SF Trigger A"), new(3, 0, "SF Trigger B") },
                _ => null,
            };
            filling = true;
            choice.ItemsSource = l;
            choice.IsVisible = l != null;
            choice.PlaceholderText = l is { Count: 0 } ? "none there" : "Pick…";
            filling = false;
            PickChoice();
        }

        void PickChoice()
        {
            if (choice.ItemsSource is not List<Choice> l) return;
            int.TryParse(a.Text, out int x);
            int.TryParse(b.Text, out int y);
            filling = true;
            choice.SelectedItem = string.IsNullOrWhiteSpace(a.Text) ? null : l.FirstOrDefault(c => c.A == x && (Kind.Tag is not (1 or 2) || c.B == y));
            filling = false;
        }

        void FromView()
        {
            if (Kind.Tag == 3)
            {
                if (host.SelectedPoint is not (> 0 and int p)) { status.Text = "Select a highway point in the main window first."; return; }
                (a.Text, b.Text) = (p.ToString(), host.Editor.MapNumber.ToString());
            }
            else
            {
                if (host.PickedHighway is not { } h) { status.Text = "Pick a highway in the section Highways first."; return; }
                (a.Text, b.Text) = (h.From.ToString(), h.To.ToString());
            }
            PickChoice();
        }

        /// <summary>The entry as the form has it; throws when a field is no number.</summary>
        ScheduleEntry Form()
        {
            var k = Kind;
            int Number(TextBox t, string what, bool may)
            {
                if (string.IsNullOrWhiteSpace(t.Text)) return may ? 0 : throw new InvalidOperationException($"{what} is missing.");
                return int.TryParse(t.Text.Trim(), out int n) ? n : throw new InvalidOperationException($"{what} must be a whole number.");
            }
            if (!ScheduleGuide.TryClock(time.Text, out int minute)) throw new InvalidOperationException("Starts at must be a time such as 6:30, or empty.");
            return new ScheduleEntry(k.Tag, k.A == null ? 0 : Number(a, k.A, false), k.B == null ? 0 : Number(b, k.B, k.Tag is 3 or 4), minute, k.Lasts ? Number(seconds, "Seconds", true) : 0);
        }

        // ---- edits

        void EditCharacter(Func<bool> act, string done)
        {
            bool changed = false;
            string no = host.RunEdit(() => changed = act());
            if (no != null) { status.Text = "Not done: " + no; return; }
            status.Text = changed ? done + " Ctrl+Z undoes it, Ctrl+S saves." : "Nothing changed.";
        }

        void RenameCharacter()
        {
            string was = NameOf(npc), to = who.Text;
            EditCharacter(() => host.Editor.RenameCharacter(npc, to), $"{was} is now called {to?.Trim()}.");
        }

        void HomeHere()
        {
            if (host.PlaceForHome() is not { } p) { status.Text = "Not done: There is no ground in the middle of the view."; return; }
            EditCharacter(() => host.Editor.MoveCharacter(npc, p.Map, p.X, p.Y, p.Z), $"A new game puts {NameOf(npc)} on map {p.Map} at {p.X / 128.0:0.0}, {p.Y / 128.0:0.0}, {p.What}.");
        }

        void Run(string what, Func<IReadOnlyList<NpcSchedule>> make, int schedule, Func<int> entry = null)
        {
            if (npc < 0) { status.Text = "Pick a character first."; return; }
            bool changed = false;
            string who = NameOf(npc);
            string no = host.RunEdit(() => changed = host.Editor.SetSchedules(npc, make(), $"{what} for {who}"));
            if (no != null) { status.Text = "Not done: " + no; return; }
            ShowNpc(schedule, entry?.Invoke() ?? -1);
            status.Text = changed ? $"Done: {what} for {who}. Ctrl+Z undoes it, Ctrl+S saves." : "Nothing changed.";
        }

        void EditEntries(string what, Func<List<ScheduleEntry>, int, int> act, bool needsPick = false)
        {
            if (npc < 0) { status.Text = "Pick a character first."; return; }
            if (needsPick && Entry == null) { status.Text = "Pick an entry in the list first."; return; }
            int at = Math.Max(0, schedules.SelectedIndex), i = entries.SelectedIndex, to = i;
            Run(what, () =>
            {
                // the first entry of a character without schedules makes the first schedule
                var l = List.Count == 0 ? new List<NpcSchedule> { new(1, "Schedule 1", Array.Empty<ScheduleEntry>()) } : List.ToList();
                var e = l[at].Entries.ToList();
                to = act(e, i);
                l[at] = l[at] with { Entries = e };
                return l;
            }, at, () => to);
        }

        void Shift(int by)
        {
            if (Schedule is { } s && entries.SelectedIndex + by is int to && (to < 0 || to >= s.Entries.Count)) return;
            EditEntries("move an entry", (l, i) => { (l[i], l[i + by]) = (l[i + by], l[i]); return i + by; }, needsPick: true);
        }

        void NewSchedule()
        {
            int n = Enumerable.Range(1, 255).FirstOrDefault(x => List.All(s => s.Number != x));
            // number 1 has to be the first
            Run("add a schedule", () => { var l = List.ToList(); l.Insert(n == 1 ? 0 : l.Count, new NpcSchedule(n, "Schedule " + n, Array.Empty<ScheduleEntry>())); return l; }, n == 1 ? 0 : List.Count);
        }

        void DeleteSchedule()
        {
            if (Schedule is not { } s) { status.Text = "Pick a schedule first."; return; }
            Run($"delete schedule {s.Number}", () => List.Where(x => x != s).ToList(), schedules.SelectedIndex);
        }

        void Rename()
        {
            if (Schedule is not { } s) { status.Text = "Pick a schedule first."; return; }
            string to = name.Text?.Trim() ?? "";
            if (to.Any(c => c is < ' ' or > '\xFF')) { status.Text = "Not done: A name takes Latin-1 characters only."; return; }
            Run("rename a schedule", () => List.Select(x => x == s ? x with { Name = to } : x).ToList(), schedules.SelectedIndex, () => entries.SelectedIndex);
        }
    }
}
