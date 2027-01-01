using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Edit > Replace its type: what gets another type, and which.</summary>
    public sealed class ReplaceWindow : Window
    {
        /// <summary>A choice of objects: what it says, the types among them, and doing it; the answer says what was done.</summary>
        public sealed record Scope(string Text, IReadOnlyList<int> Types, Func<int, string> Replace);

        readonly ListBox list = new() { FontSize = 12 };
        readonly TextBox filter = new() { PlaceholderText = "Name or number of the new type", FontSize = 12 };
        readonly TextBlock said = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 50, Margin = new Thickness(0, 8, 0, 8) };
        readonly List<(RadioButton Button, Scope Scope)> choices = new();

        public ReplaceWindow(MainWindow main, string what, IReadOnlyList<Scope> scopes)
        {
            Title = "Replace type";
            Width = 520; Height = 620; MinWidth = 400; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Replacing a type");
            var head = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new TextBlock { Text = what, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            foreach (var s in scopes)
            {
                var b = new RadioButton { Content = new TextBlock { Text = s.Text, FontSize = 12, TextWrapping = TextWrapping.Wrap }, GroupName = "scope", IsChecked = choices.Count == 0 };
                b.IsCheckedChanged += (_, _) => Say();
                choices.Add((b, s));
                head.Children.Add(b);
            }
            head.Children.Add(new TextBlock { Text = "By:", FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });
            head.Children.Add(filter);
            var go = new Button { Content = "Replace", IsEnabled = false };
            var close = new Button { Content = "Close", IsCancel = true };
            close.Click += (_, _) => Close();
            go.Click += (_, _) =>
            {
                if (list.SelectedItem is not TypeItem t) return;
                string answer = Chosen.Replace(t.Type);
                if (answer == null) { Close(); return; }
                said.Text = answer;
            };
            filter.TextChanged += (_, _) => Fill();
            list.ItemTemplate = ModelPictures.Rows(() => main.Pictures);
            list.SelectionChanged += (_, _) => { go.IsEnabled = list.SelectedItem != null; Say(); };
            var foot = new StackPanel { Children = { said, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { go, close } } } };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { head, foot, list } };
            Opened += (_, _) => filter.Focus();
            Fill();
            Say();

            void Fill()
            {
                var keep = list.SelectedItem;
                list.ItemsSource = TypeItem.Filter(main.PlaceableTypes, filter.Text, null);
                list.SelectedItem = keep;
            }
            void Say() => said.Text = list.SelectedItem is not TypeItem t ? "Each keeps its place, turn, size, link number, properties and what is inside."
                : string.Join("\n", Chosen.Types.Where(f => f != t.Type).Select(f => main.WarnReplace(f, t.Type)).Where(w => w != null).Distinct().Take(3)
                    .DefaultIfEmpty($"{Chosen.Text}: each becomes {t.Called ?? "type " + t.Type}."));
        }

        Scope Chosen => choices.First(c => c.Button.IsChecked == true).Scope;
    }

    public partial class MainWindow
    {
        internal IEnumerable<TypeItem> PlaceableTypes => allTypes.Where(t => MapEditor.WhyOneBody(characters, t.Type) == null);
        PieceLibrary endsForReplace;
        internal string WarnReplace(int from, int to)
        {
            if (models == null || typeTable == null) return MapEditor.ReplaceWarning(null, from, to);
            endsForReplace ??= new PieceLibrary(typeTable, m => models.Read(m));
            return MapEditor.ReplaceWarning(endsForReplace, from, to);
        }

        void OnReplaceType(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            var these = View.Selection.Select(o => o.Source).ToList();
            if (these.Count == 0) { StatusText.Text = "Select an object of the type first."; return; }
            var types = these.Select(o => o.Type).Distinct().ToList();
            string what = types.Count == 1 ? $"Instead of {Called(types[0])}" : $"Instead of {these.Count} objects of {types.Count} types";
            var scopes = new List<ReplaceWindow.Scope> { new(these.Count == 1 ? "The selected object" : $"The {these.Count} selected objects", types, t => ReplaceOn(new[] { (editor.MapNumber, (Func<MapObject, bool>)these.Contains) }, t)) };
            if (types.Count == 1)
            {
                int from = types[0];
                var uses = UsesOf(from);
                int here = uses.Maps.Where(m => m.Map == editor.MapNumber).Sum(m => m.Fixed + m.Nonfixed);
                var on = uses.Maps.Where(m => m.Fixed + m.Nonfixed > 0).Select(m => m.Map).ToList();
                if (here > these.Count) scopes.Add(new($"All {here} on this map", types, t => ReplaceOn(new[] { (editor.MapNumber, (Func<MapObject, bool>)(o => o.Type == from)) }, t)));
                if (on.Count > 1) scopes.Add(new($"All {uses.Placed} on {on.Count} maps", types, t => ReplaceOn(on.Select(m => (m, (Func<MapObject, bool>)(o => o.Type == from))).ToList(), t)));
            }
            _ = new ReplaceWindow(this, what, scopes).ShowDialog(this);
        }

        void OnReplaceFound(object sender, RoutedEventArgs e)
        {
            if (editor == null || FindResults.ItemsSource is not List<FoundObject> { Count: > 0 } found) { StatusText.Text = "Search first: the results are what gets another type."; return; }
            static (ObjectFileKind, int, float, float, int) Key(ObjectFileKind kind, int type, float x, float row, int z) => (kind, type, x, row, z);
            var by = found.GroupBy(f => f.Map).Select(g =>
            {
                var keys = g.Select(f => Key(f.Kind, f.Type, f.X, f.Row, f.Z)).ToHashSet();
                return (Map: g.Key, Which: (Func<MapObject, bool>)(o => keys.Contains(Key(o.Map.Kind, o.Type, o.MapX / MapSpace.ObjectUnitsPerPoint, o.MapY / MapSpace.ObjectUnitsPerPoint, o.Z))), Count: g.Count(), Types: g.Select(f => f.Type).Distinct().ToList());
            }).ToList();
            var types = found.Select(f => f.Type).Distinct().ToList();
            var scopes = new List<ReplaceWindow.Scope> { new($"All {found.Count} found{(by.Count > 1 ? $", on {by.Count} maps" : by[0].Map == editor.MapNumber ? ", on this map" : $", on map {by[0].Map}")}", types, t => ReplaceOn(by.Select(b => (b.Map, b.Which)).ToList(), t)) };
            if (by.Count > 1 && by.FirstOrDefault(b => b.Map == editor.MapNumber) is { Which: not null } here) scopes.Add(new($"Only the {here.Count} on this map", here.Types, t => ReplaceOn(new[] { (here.Map, here.Which) }, t)));
            _ = new ReplaceWindow(this, types.Count == 1 ? $"Instead of {Called(types[0])}" : $"Instead of {types.Count} types", scopes).ShowDialog(this);
        }

        /// <summary>Another type for objects on some maps, which need not be open: one undo step on each. Null when all went well, else what to say.</summary>
        string ReplaceOn(IReadOnlyList<(int Map, Func<MapObject, bool> Which)> where, int type)
        {
            int changed = 0, left = 0;
            var on = new List<int>();
            var wrong = new List<string>();
            foreach (var (number, which) in where)
            {
                if (maps.FirstOrDefault(m => m.Number == number) is not { } m) continue;
                try
                {
                    var ed = EditorOf(m);
                    var these = new[] { ed.Fixed, ed.Nonfixed }.Where(f => f != null).SelectMany(f => f.Objects).Where(which).Where(o => o.Type != type).ToList();
                    int n = ed.ReplaceType(these, type);
                    left += these.Count - n;
                    if (n == 0) continue;
                    editors[number] = ed;
                    changed += n;
                    on.Add(number);
                }
                catch (Exception ex) when (Expected(ex)) { wrong.Add($"map {number}: {ex.Message}"); }
            }
            UpdateTitle();
            RefreshTypeList();
            if (View.Selection.Count > 0) View.SetSelection(View.Selection.ToList(), View.Selection[^1]);
            string said = $"{Some(changed)} became {Called(type)}{(on.Count > 1 ? $" on {on.Count} maps. Each map has its own step for Ctrl+Z" : ". Ctrl+Z takes it back")}. Nothing is saved yet.";
            if (left > 0) said += $" {left} stayed as they are: the game keeps them itself.";
            StatusText.Text = said;
            return wrong.Count == 0 && left == 0 ? null : said + (wrong.Count > 0 ? " Not done: " + string.Join("; ", wrong) : "");
        }
    }
}
