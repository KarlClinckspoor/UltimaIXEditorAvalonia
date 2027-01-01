using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Highways;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > Check for problems: one list for all maps. A double-click goes there.</summary>
    public sealed class ProblemsWindow : Window
    {
        readonly MainWindow main;
        readonly ListBox list = new() { FontSize = 12 };
        readonly ComboBox kinds = new() { FontSize = 12, MinWidth = 190 };
        readonly TextBlock said = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        readonly Button again = new() { Content = "Check again" }, go = new() { Content = "Go there", IsEnabled = false };
        List<GameProblem> all = new();
        bool filling;

        sealed record KindItem(ProblemKind? Kind, string Text) { public override string ToString() => Text; }

        public ProblemsWindow(MainWindow main)
        {
            this.main = main;
            Title = "Problems";
            Width = 860; Height = 480; MinWidth = 520; MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Checking for problems");
            list.ItemTemplate = new FuncDataTemplate<GameProblem>((p, _) => p == null ? new TextBlock() : new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = $"{GameProblem.NameOf(p.Kind)}, {p.Where}", FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = p.Text, TextWrapping = TextWrapping.Wrap },
                },
            });
            ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            list.SelectionChanged += (_, _) => go.IsEnabled = list.SelectedItem != null;
            list.DoubleTapped += (_, _) => Go();
            go.Click += (_, _) => Go();
            again.Click += async (_, _) => await Check();
            kinds.SelectionChanged += (_, _) => { if (!filling) Show(); };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(kinds, Dock.Right);
            head.Children.Add(kinds);
            head.Children.Add(said);
            var foot = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children =
                {
                    new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = "What the original game has too is left out. Only these faults are looked for: an empty list is no proof that all works." },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { go, again } },
                },
            };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { head, foot, list } };
            Fill();
        }

        void Go() { if (list.SelectedItem is GameProblem p) main.GoToProblem(p); }

        public async Task Check()
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            said.Text = "Checking all maps…";
            try { Put(await main.FindProblems()); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "Not checked: " + ex.Message; }
            finally { again.IsEnabled = true; }
        }

        public void Put(List<GameProblem> found) { all = found; Fill(); }

        void Fill()
        {
            filling = true;
            var was = (kinds.SelectedItem as KindItem)?.Kind;
            var items = new List<KindItem> { new(null, $"All kinds ({all.Count})") };
            items.AddRange(all.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => new KindItem(g.Key, $"{GameProblem.NameOf(g.Key)} ({g.Count()})")));
            kinds.ItemsSource = items;
            kinds.SelectedItem = items.FirstOrDefault(i => i.Kind == was) ?? items[0];
            filling = false;
            Show();
        }

        void Show()
        {
            var kind = (kinds.SelectedItem as KindItem)?.Kind;
            list.ItemsSource = all.Where(p => kind == null || p.Kind == kind).ToList();
            said.Text = all.Count == 0 ? "No problems found." : $"{all.Count} found, with what is not saved yet. Double-click one to go there.";
        }
    }

    public partial class MainWindow
    {
        ProblemsWindow problemsWindow;

        async void OnCheckProblems(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            await ShowProblems().Check();
        }

        ProblemsWindow ShowProblems()
        {
            if (problemsWindow != null) { problemsWindow.Activate(); return problemsWindow; }
            problemsWindow = new ProblemsWindow(this);
            problemsWindow.Closed += (_, _) => problemsWindow = null;
            problemsWindow.Show(this);
            return problemsWindow;
        }

        /// <summary>Checks the game as it is in the editor. It reads copies, so that work can go on meanwhile.</summary>
        internal Task<List<GameProblem>> FindProblems()
        {
            var live = new Dictionary<(int, ObjectFileKind), byte[]>();
            foreach (var ed in editors.Values.Append(editor).Where(x => x is { HasChanges: true }).Distinct())
                foreach (var m in new[] { ed.Fixed, ed.Nonfixed })
                    if (m != null) live[(ed.MapNumber, m.Kind)] = m.ToBytes();
            var (g, names, table) = (game, typeNames, typeTable);
            var scripts = triggerScripts?.Copy();
            var ways = highways == null ? null : HighwayFile.Read(highways.ToBytes());
            var days = npcSchedules == null ? null : NpcScheduleFile.Read(npcSchedules.ToBytes());
            return Task.Run(() =>
            {
                var maps = live.ToDictionary(l => l.Key, l => ObjectMap.Read(l.Value, l.Key.Item2));
                var (now, original) = ProblemCheck.Read(g, (n, k) => maps.GetValueOrDefault((n, k)), scripts, ways, days);
                using var sap = GamePaths.Find(g.Root, "static/sappear.flx") is { } path ? FlxArchive.Open(path) : null;
                var library = sap == null || table == null ? null : new PieceLibrary(table, m => m < sap.Count ? sap.Read(m) : null);
                return ProblemCheck.New(now, original, library, names);
            });
        }

        internal void GoToProblem(GameProblem p)
        {
            if (p.Npc >= 0) { OpenSchedules(); scheduleWindow?.Open(p.Npc); return; }
            GoTo(p.Map, p.X, p.Row, null);
            if (current?.Number == p.Map && p.Type >= 0 && editor?.Objects.All.FirstOrDefault(o => !o.Source.Removed && o.Kind == p.File && o.Source.Type == p.Type && o.Source.Z == p.Z
                && (float)o.Source.PointX == p.X && (float)o.Source.PointRow == p.Row) is { } there) View.SelectObject(there);
            StatusText.Text = p.Text;
            Activate();
        }
    }
}
