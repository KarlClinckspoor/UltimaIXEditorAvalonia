using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > What I changed: the game beside the original, one list for all maps. A double-click goes there.</summary>
    public sealed class ChangesWindow : Window
    {
        readonly MainWindow main;
        readonly ListBox list = new() { FontSize = 12 };
        readonly ComboBox maps = new() { FontSize = 12, MinWidth = 190 }, kinds = new() { FontSize = 12, MinWidth = 150 };
        readonly TextBlock said = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        readonly Button again = new() { Content = "Compare again" }, go = new() { Content = "Go there", IsEnabled = false };
        List<GameChange> all = new();
        bool filling;

        sealed record MapItem(int? Map, string Text) { public override string ToString() => Text; }
        sealed record KindItem(ChangeKind? Kind, string Text) { public override string ToString() => Text; }

        public ChangesWindow(MainWindow main)
        {
            this.main = main;
            Title = "What I changed";
            Width = 860; Height = 520; MinWidth = 560; MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "What you changed");
            list.ItemTemplate = new FuncDataTemplate<GameChange>((c, _) => c == null ? new TextBlock() : new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = GameChange.NameOf(c.Kind) + (c.Where.Length > 0 ? ", " + c.Where : ""), FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap },
                },
            });
            ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            list.SelectionChanged += (_, _) => go.IsEnabled = list.SelectedItem is GameChange { Kind: not ChangeKind.File };
            list.DoubleTapped += (_, _) => Go();
            go.Click += (_, _) => Go();
            again.Click += async (_, _) => await Compare();
            maps.SelectionChanged += (_, _) => { if (!filling) { FillKinds(); Show(); } };
            kinds.SelectionChanged += (_, _) => { if (!filling) Show(); };
            var boxes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { maps, kinds } };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { boxes, said } };
            DockPanel.SetDock(boxes, Dock.Right);
            var foot = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children =
                {
                    new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = "Compared with the files as the game came, which the editor keeps when it first saves. A new map is one line." },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { go, again } },
                },
            };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { head, foot, list } };
            Fill();
        }

        void Go() { if (list.SelectedItem is GameChange c) main.GoToChange(c); }

        public async Task Compare()
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            said.Text = "Comparing all maps…";
            try { all = await main.FindChanges(); Fill(); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "Not compared: " + ex.Message; }
            finally { again.IsEnabled = true; }
        }

        void Fill()
        {
            filling = true;
            var was = (maps.SelectedItem as MapItem)?.Map;
            var items = new List<MapItem> { new(null, $"Everywhere ({all.Count})") };
            items.AddRange(all.GroupBy(c => c.Map).OrderBy(g => g.Key < 0).ThenBy(g => g.Key).Select(g => new MapItem(g.Key, g.Key < 0 ? $"On no map ({g.Count()})" : $"{main.MapInWords(g.Key)} ({g.Count()})")));
            maps.ItemsSource = items;
            maps.SelectedItem = items.FirstOrDefault(i => i.Map == was) ?? items[0];
            filling = false;
            FillKinds();
            Show();
        }

        IEnumerable<GameChange> OfMap() => all.Where(c => (maps.SelectedItem as MapItem)?.Map is not { } m || c.Map == m);

        void FillKinds()
        {
            filling = true;
            var was = (kinds.SelectedItem as KindItem)?.Kind;
            var items = new List<KindItem> { new(null, "All kinds") };
            items.AddRange(OfMap().GroupBy(c => c.Kind).OrderBy(g => g.Key).Select(g => new KindItem(g.Key, $"{GameChange.NameOf(g.Key)} ({g.Count()})")));
            kinds.ItemsSource = items;
            kinds.SelectedItem = items.FirstOrDefault(i => i.Kind == was) ?? items[0];
            filling = false;
        }

        void Show()
        {
            var kind = (kinds.SelectedItem as KindItem)?.Kind;
            list.ItemsSource = OfMap().Where(c => kind == null || c.Kind == kind).ToList();
            said.Text = all.Count == 0 ? "Nothing is different from the original game." : $"{all.Count} {(all.Count == 1 ? "change" : "changes")}, with what is not saved yet.";
        }
    }

    public partial class MainWindow
    {
        ChangesWindow changesWindow;

        async void OnWhatChanged(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            if (changesWindow == null)
            {
                changesWindow = new ChangesWindow(this);
                changesWindow.Closed += (_, _) => changesWindow = null;
                PassKeys(changesWindow);
                changesWindow.Show(this);
            }
            else changesWindow.Activate();
            await changesWindow.Compare();
        }

        internal string MapInWords(int n) => maps.FirstOrDefault(m => m.Number == n) is { } m && !string.IsNullOrWhiteSpace(m.Name) ? $"{n} {m.Name}" : $"Map {n}";

        /// <summary>Compares the game as it is in the editor with the original. It reads copies, so that work can go on meanwhile.</summary>
        internal Task<List<GameChange>> FindChanges()
        {
            var (live, ground) = (new Dictionary<(int, ObjectFileKind), byte[]>(), new Dictionary<int, GroundState>());
            foreach (var ed in OpenEditors.Where(x => x is { HasChanges: true }))
            {
                foreach (var m in new[] { ed.Fixed, ed.Nonfixed })
                    if (m != null) live[(ed.MapNumber, m.Kind)] = m.ToBytes();
                if (ed.Terrain != null) ground[ed.MapNumber] = new GroundState(ed.Raster.Width, ed.Raster.Points.ToArray(), ed.Terrain.WaterHeight);
            }
            var (g, names, scripts) = (game, typeNames, triggerScripts?.Copy());
            return Task.Run(() =>
            {
                var objects = live.ToDictionary(l => l.Key, l => ObjectMap.Read(l.Value, l.Key.Item2));
                var (now, original) = ProblemCheck.Read(g, (n, k) => objects.GetValueOrDefault((n, k)), scripts, ground: n => ground.GetValueOrDefault(n));
                return ChangeList.Of(now, original, names);
            });
        }

        internal void GoToChange(GameChange c)
        {
            if (c.Kind == ChangeKind.File) return;
            if (c.Script >= 0) { OpenScript(c.Script); return; }
            GoTo(c.Map, c.X, c.Row, null);
            if (current?.Number == c.Map && c.Type >= 0 && c.Kind != ChangeKind.Gone && editor?.Objects.All.FirstOrDefault(o => !o.Source.Removed && o.Kind == c.File && o.Source.Type == c.Type && o.Source.Z == c.Z
                && (float)o.Source.PointX == c.X && (float)o.Source.PointRow == c.Row) is { } there) View.SelectObject(there);
            StatusText.Text = $"{GameChange.NameOf(c.Kind)}: {c.Text}";
            Activate();
        }
    }
}
