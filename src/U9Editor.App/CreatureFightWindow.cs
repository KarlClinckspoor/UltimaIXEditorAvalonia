using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// Sets up creatures to fight each other, one fight or a tournament, starts them in the game one after another and shows
    /// how they go. The game itself is watched in its own window.
    /// </summary>
    public sealed class CreatureFightWindow : Window
    {
        readonly Func<Task<string>> ready;
        readonly Func<CreatureFight, Task<(Process Game, string Folder, (string, string) Names)>> start;

        readonly RadioButton one = new() { Content = "A single fight", GroupName = "what", IsChecked = true }, many = new() { Content = "A tournament", GroupName = "what" };
        readonly ComboBox a = Creatures(33), b = Creatures(203);
        readonly ComboBox countA = Counts(), countB = Counts();
        readonly ComboBox time = new() { ItemsSource = new[] { "30 seconds", "1 minute", "90 seconds", "2 minutes", "5 minutes" }, SelectedIndex = 2, FontSize = 12, MinWidth = 120 };
        static readonly int[] Times = { 30, 60, 90, 120, 300 };
        readonly RadioButton knockout = new() { Content = "Knockout: the loser is out", GroupName = "how", IsChecked = true, FontSize = 12 },
            everybody = new() { Content = "Everybody against everybody", GroupName = "how", FontSize = 12 };
        readonly List<(CheckBox Box, Fighter Who)> entrants = new();
        readonly StackPanel onePanel = new() { Spacing = 8 };
        readonly DockPanel manyPanel = new() { IsVisible = false };
        readonly Panel setup = new();
        readonly TextBlock plan = Text(12), now = Text(15, true), status = Text(12), nameA = Text(12), nameB = Text(12);
        readonly ProgressBar healthA = new() { Maximum = 1, Height = 12, MinWidth = 60 }, healthB = new() { Maximum = 1, Height = 12, MinWidth = 60 };
        readonly Grid bars = new() { ColumnDefinitions = new ColumnDefinitions("*,16,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), IsVisible = false };
        readonly StackPanel table = new() { Spacing = 2 }, results = new() { Spacing = 2 };
        readonly Button go = new() { Content = "Start", IsDefault = true }, stop = new() { Content = "Stop", IsEnabled = false };
        bool running, stopping;
        Process game;

        static TextBlock Text(double size, bool bold = false) => new() { FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        static string Label(Fighter f) => f.Name + (f.Strength > 0 ? $"  ({f.Strength})" : "") + (f.Note != null ? $", {f.Note}" : "");
        static ComboBox Creatures(int first) => new()
        {
            ItemsSource = CreatureFights.All.Select(Label).ToList(), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = CreatureFights.All.ToList().FindIndex(f => f.Type == first),
        };
        static ComboBox Counts() => new() { ItemsSource = Enumerable.Range(1, CreatureFights.Most).Select(n => $"{n} ×").ToList(), SelectedIndex = 0, FontSize = 12 };

        public CreatureFightWindow(Func<Task<string>> ready, Func<CreatureFight, Task<(Process, string, (string, string))>> start)
        {
            this.ready = ready;
            this.start = start;
            Title = "Creature fights";
            Width = 860; Height = 640; MinWidth = 700; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Examples");

            Grid Side(ComboBox n, ComboBox who)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,8,*") };
                Grid.SetColumn(who, 2);
                g.Children.Add(n); g.Children.Add(who);
                return g;
            }
            onePanel.Children.Add(Side(countA, a));
            onePanel.Children.Add(new TextBlock { Text = "against", FontSize = 12 });
            onePanel.Children.Add(Side(countB, b));

            var list = new StackPanel { Spacing = 0 };
            var usual = new HashSet<int> { 33, 34, 142, 195, 203, 47, 198, 206 };
            foreach (var f in CreatureFights.All)
            {
                var c = new CheckBox { Content = Label(f), IsChecked = usual.Contains(f.Type), FontSize = 12, MinHeight = 24 };
                c.IsCheckedChanged += (s, e) => ShowPlan();
                entrants.Add((c, f));
                list.Children.Add(c);
            }
            var all = new Button { Content = "All", FontSize = 12 };
            var none = new Button { Content = "None", FontSize = 12 };
            all.Click += (s, e) => { foreach (var (c, _) in entrants) c.IsChecked = true; };
            none.Click += (s, e) => { foreach (var (c, _) in entrants) c.IsChecked = false; };
            var top = new StackPanel { Spacing = 4, Children = { knockout, everybody, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4), Children = { new TextBlock { Text = "Who takes part", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, all, none } } } };
            DockPanel.SetDock(top, Dock.Top);
            manyPanel.Children.Add(top);
            manyPanel.Children.Add(new ScrollViewer { Content = list });

            setup.Children.Add(onePanel);
            setup.Children.Add(manyPanel);
            var limit = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { new TextBlock { Text = "A fight lasts at most", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, time } };
            var hint = Text(11);
            hint.Opacity = 0.7;
            hint.Text = "The number behind a name is its strength, measured in 20,000 fights: 1000 is average.";
            var left = new DockPanel { Width = 330 };
            var choice = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 0, 0, 10), Children = { one, many } };
            var foot = new StackPanel { Spacing = 8, Children = { limit, plan, hint, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { go, stop } } } };
            DockPanel.SetDock(choice, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            left.Children.Add(choice); left.Children.Add(foot); left.Children.Add(setup);

            foreach (var (c, row, column) in new (Control, int, int)[] { (nameA, 0, 0), (nameB, 0, 2), (healthA, 1, 0), (healthB, 1, 2) }) { Grid.SetRow(c, row); Grid.SetColumn(c, column); bars.Children.Add(c); }
            now.Text = "No fight yet";
            status.Text = "Choose who fights and press Start. The game opens in a window of its own; the Avatar lies in front of the fight. Press a movement key there to get up and walk round.";
            var right = new DockPanel { Margin = new Thickness(20, 0, 0, 0) };
            var head = new StackPanel { Spacing = 8, Children = { now, bars, status } };
            DockPanel.SetDock(head, Dock.Top);
            right.Children.Add(head);
            right.Children.Add(new ScrollViewer { Margin = new Thickness(0, 12, 0, 0), Content = new StackPanel { Spacing = 14, Children = { table, results } } });

            var whole = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(left, Dock.Left);
            whole.Children.Add(left); whole.Children.Add(right);
            Content = whole;

            one.IsCheckedChanged += (s, e) => { onePanel.IsVisible = one.IsChecked == true; manyPanel.IsVisible = one.IsChecked != true; ShowPlan(); };
            foreach (var c in new[] { a, b, countA, countB, time }) c.SelectionChanged += (s, e) => ShowPlan();
            knockout.IsCheckedChanged += (s, e) => ShowPlan();
            go.Click += async (s, e) => await Run();
            stop.Click += (s, e) => Stop();
            Closing += (s, e) => { if (running) Stop(); };
            ShowPlan();
        }

        int Seconds => Times[Math.Max(0, time.SelectedIndex)];
        CreatureFight Single => new(CreatureFights.All[a.SelectedIndex], countA.SelectedIndex + 1, CreatureFights.All[b.SelectedIndex], countB.SelectedIndex + 1, Seconds);
        List<Fighter> Entrants => entrants.Where(x => x.Box.IsChecked == true).Select(x => x.Who).ToList();

        void ShowPlan()
        {
            if (running) return;
            string problem = null, text;
            if (one.IsChecked == true) { problem = CreatureFights.Problem(Single); text = Single.ToString(); }
            else
            {
                int n = Entrants.Count, count = CreatureTournament.CountOf(n, knockout.IsChecked == true);
                if (n < 2) problem = "Choose at least two creatures.";
                // starting the game and the pause after a fight take their time too
                int minutes = (int)Math.Ceiling(count * (Seconds + 20) / 60.0);
                text = $"{n} creatures, {count} fight{(count == 1 ? "" : "s")}, at most about {(minutes < 100 ? $"{minutes} minutes" : $"{minutes / 60.0:0} hours")}";
            }
            plan.Text = problem ?? text;
            go.IsEnabled = problem == null;
        }

        void Stop()
        {
            stopping = true;
            stop.IsEnabled = false;
            End(game);
        }

        /// <summary>Ends the game of a fight this window started.</summary>
        static void End(Process p)
        {
            try { if (p is { HasExited: false }) p.Kill(); }
            catch (InvalidOperationException) { }       // it ended by itself just now
        }

        async Task Run()
        {
            if (running) return;
            bool single = one.IsChecked == true;
            var fight = single ? Single : null;
            var who = Entrants;
            int seconds = Seconds;
            bool lose = knockout.IsChecked == true;
            running = true;
            stopping = false;
            go.IsEnabled = setup.IsEnabled = one.IsEnabled = many.IsEnabled = time.IsEnabled = false;
            try
            {
                string problem = await ready();
                if (problem != null) { if (problem != "") status.Text = "Not started: " + problem; return; }
                stop.IsEnabled = true;
                table.Children.Clear();
                if (single)
                {
                    if (await Fight(fight, "", false) is { } s) AddResult(Outcome(fight, s));
                    return;
                }
                results.Children.Clear();
                var t = new CreatureTournament(who, lose);
                ShowTable(t);
                while (t.Next is { } next && !stopping)
                {
                    int number = t.Results.Count + 1;
                    var f = new CreatureFight(next.A, 1, next.B, 1, seconds);
                    if (await Fight(f, (lose ? $"Round {t.Round}, " : "") + $"fight {number} of {t.Total}: ", true) is not { } s) break;
                    var r = t.Report(s);
                    AddResult($"{number}. {Outcome(f, s)}" + (r.Why != null ? $" {r.GoesOn.Name} goes on ({r.Why})." : ""));
                    ShowTable(t);
                }
                if (t.Next != null) { now.Text = "Tournament stopped"; return; }
                now.Text = t.Champion is { } best ? $"{best.Name} wins the tournament" : "The tournament ends without a single winner";
                status.Text = $"{t.Results.Count} fights.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                status.Text = "Not started: " + ex.Message;
            }
            finally
            {
                running = false;
                setup.IsEnabled = one.IsEnabled = many.IsEnabled = time.IsEnabled = true;
                stop.IsEnabled = false;
                ShowPlan();
            }
        }

        static string Outcome(CreatureFight f, FightState s) =>
            s.Winner == 0 ? $"{f}: undecided after {s.Seconds:0} seconds."
            : $"{f}: {(s.Winner == 1 ? f.A : f.B).Name} won after {Math.Max(1, s.Seconds):0} seconds, with {(s.Winner == 1 ? s.HealthA : s.HealthB):0%} of {(s.Winner == 1 ? f.CountA : f.CountB) switch { 1 => "its", _ => "their" }} health left.";

        /// <summary>Starts a fight and follows it. Null when it was stopped or could not be followed to its end (the status says why).</summary>
        async Task<FightState?> Fight(CreatureFight f, string before, bool closeAfter)
        {
            now.Text = before + f;
            status.Text = "Starting the game…";
            nameA.Text = f.A.Name; nameB.Text = f.B.Name;
            healthA.Value = healthB.Value = 1;
            bars.IsVisible = true;
            var (p, folder, names) = await start(f);
            game = p;
            if (stopping) End(p);
            FightState s = default;
            bool over = false;
            while (!p.HasExited)
            {
                await Task.Delay(700);
                s = await Task.Run(() => CreatureFights.StateOf(folder, f, names));
                over = s.Over;
                if (s.Begun)
                {
                    healthA.Value = s.HealthA; healthB.Value = s.HealthB;
                    nameA.Text = $"{(f.CountA > 1 ? $"{s.LeftA} of {f.CountA} " : "")}{f.A.Name}  {s.HealthA:0%}";
                    nameB.Text = $"{(f.CountB > 1 ? $"{s.LeftB} of {f.CountB} " : "")}{f.B.Name}  {s.HealthB:0%}";
                    status.Text = $"{s.Seconds:0} of {f.Seconds} seconds";
                }
                if (over) break;
            }
            if (stopping) { now.Text = "Stopped"; status.Text = ""; return null; }
            if (!over)
            {
                now.Text = "The game was closed before the fight was decided";
                status.Text = p.ExitCode != 0 && PlayTest.Complaint(folder) is { } c ? $"{c}   Log: {PlayTest.LogIn(folder)}" : "";
                return null;
            }
            if (!s.Begun)
            {
                now.Text = "The fight did not begin";
                status.Text = "One side did not appear in the game.";
                End(p);
                return null;
            }
            if (!closeAfter)
            {
                now.Text = s.Winner == 0 ? "Undecided" : $"{(s.Winner == 1 ? f.A : f.B).Name} wins";
                status.Text = "The game stays open. Close it before the next fight.";
                return s;
            }
            // time to see the end of it
            status.Text = s.Winner == 0 ? "Undecided" : $"{(s.Winner == 1 ? f.A : f.B).Name} wins";
            for (int i = 0; i < 8 && !stopping && !p.HasExited; i++) await Task.Delay(500);
            End(p);
            await p.WaitForExitAsync();
            return s;
        }

        void AddResult(string text)
        {
            if (results.Children.Count == 0) results.Children.Add(Text(13, true));
            ((TextBlock)results.Children[0]).Text = "Fights so far";
            var line = Text(12);
            line.Text = text;
            results.Children.Insert(1, line);       // the latest first
        }

        void ShowTable(CreatureTournament t)
        {
            table.Children.Clear();
            var head = Text(13, true);
            head.Text = t.Knockout ? "Who is still in" : "Standings";
            table.Children.Add(head);
            int place = 0;
            foreach (var s in t.Table())
            {
                place++;
                var line = Text(12);
                line.Text = t.Knockout ? $"{s.Fighter.Name}{(s.OutIn > 0 ? $": out in round {s.OutIn}" : t.Next == null ? ": winner" : "")}"
                    : $"{place}. {s.Fighter.Name}: {s.Points:0.#} points ({s.Won} won, {s.Lost} lost, {s.Undecided} undecided)";
                if (t.Knockout && s.OutIn > 0) line.Opacity = 0.6;
                table.Children.Add(line);
            }
        }
    }
}
