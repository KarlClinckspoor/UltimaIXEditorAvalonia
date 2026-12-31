using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Game > What the Avatar starts with: the parts of the screen panel and other things of a new game (<see cref="NewGameItems"/>).</summary>
    public partial class MainWindow
    {
        async void OnStartItems(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            List<StartItem> now;
            try { now = NewGameItems.Of(game.Root); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { StatusText.Text = "The start cannot be read: " + ex.Message; return; }
            if (now == null) { StatusText.Text = "Only version 1.19f of u9.exe (GOG's) can give things at the start, and the game folder has none."; return; }

            const string Title = "What the Avatar starts with";
            var dlg = new Window { Title = Title, Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            ManualWindow.Attach(dlg, Title);
            TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            var parts = NewGameItems.Parts.Select(p => new CheckBox { Content = $"{p.Name}: {p.Shows}", FontSize = 12, MinHeight = 0, IsChecked = now.Any(i => i.Type == p.Type) }).ToArray();
            var things = new ObservableCollection<StartItem>(now.Where(i => NewGameItems.Parts.All(p => p.Type != i.Type)));
            string Called(StartItem i) => (typeNames?[i.Type] ?? "type " + i.Type) + (i.Count > 0 ? ", " + i.Count : "");
            var list = new ListBox
            {
                ItemsSource = things, Height = 110, FontSize = 12,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<StartItem>((i, _) => new TextBlock { Text = Called(i) }),
            };
            var search = new TextBox { Width = 210, FontSize = 12, PlaceholderText = "Add: part of a name, or a number" };
            var count = new TextBox { Width = 60, FontSize = 12, PlaceholderText = "1" };
            ToolTip.SetTip(count, "How many. Gold and arrows go in as one heap, other things one by one.");
            var found = new ListBox { Height = 130, FontSize = 12, ItemTemplate = PutList.ItemTemplate };
            var problem = Line("");
            problem.Foreground = Brushes.IndianRed;
            void Find() => found.ItemsSource = allTypes == null || typeTable == null ? null
                : TypeItem.Filter(allTypes.Where(t => NewGameItems.Parts.All(p => p.Type != t.Type) && Containers.WhyNot(typeTable, typeNames, t.Type) == null), search.Text, null)
                    .OrderBy(t => t.Called ?? "~", StringComparer.OrdinalIgnoreCase).ToList();
            search.TextChanged += (s, a) => Find();
            Find();
            void Add()
            {
                if ((found.SelectedItem ?? (found.ItemsSource as List<TypeItem>)?.FirstOrDefault()) is not TypeItem t) { problem.Text = "Nothing the Avatar can carry has that name."; return; }
                if (!ParseValue(string.IsNullOrWhiteSpace(count.Text) ? "1" : count.Text, out int n) || n is < 1 or > 65535) { problem.Text = "How many is a whole number from 1 to 65535."; return; }
                int kind = typeTable[t.Type].Usecode, at = things.ToList().FindIndex(i => typeTable[i.Type].Usecode == kind);
                if (NewGameItems.HeapLimit(kind) is int most)
                {
                    // the game puts a second heap onto the first, so one line holds them all
                    if (at >= 0) n += Math.Max(1, things[at].Count);
                    if (n > most) { problem.Text = kind == NewGameItems.GoldClass ? $"The Avatar can carry {most} gold." : $"The quiver holds {most} arrows."; return; }
                    if (at >= 0) things.RemoveAt(at);
                }
                else if (things.Count + n > NewGameItems.Most) { problem.Text = $"New games can start with {NewGameItems.Most} things at most."; return; }
                problem.Text = "";
                if (NewGameItems.HeapLimit(kind) != null) things.Add(new StartItem(t.Type, n > 1 ? n : 0));
                else for (int i = 0; i < n; i++) things.Add(new StartItem(t.Type, 0));
                count.Text = "";
            }
            Button B(string text, Action act) { var b = new Button { Content = text, FontSize = 12 }; b.Click += (s, a) => act(); return b; }
            found.DoubleTapped += (s, a) => Add();
            void Enter(object s, KeyEventArgs a) { if (a.Key == Key.Enter) { Add(); a.Handled = true; } }
            search.KeyDown += Enter;
            count.KeyDown += Enter;
            string done = null;
            void Save(IEnumerable<StartItem> items, string say)
            {
                try { NewGameItems.Set(game.Root, items); done = say; dlg.Close(); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is UnauthorizedAccessException) { problem.Text = ex.Message; }
            }
            var cancel = B("Cancel", dlg.Close);
            cancel.IsCancel = true;
            var own = B("As the game came", () => Save(Array.Empty<StartItem>(), "New games start with nothing, as the game came."));
            own.IsEnabled = now.Count > 0;
            StackPanel Row(params Control[] c) { var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; r.Children.AddRange(c); return r; }
            var all = new StackPanel { Margin = new Thickness(14), Spacing = 8 };
            all.Children.Add(Line("These also decide what the screen shows from the start. Without one, the player gets that part by finding it."));
            foreach (var p in parts) all.Children.Add(p);
            all.Children.Add(Line("Other things, into the backpack:"));
            all.Children.Add(list);
            all.Children.Add(B("Take the picked one off", () => { if (list.SelectedIndex >= 0) things.RemoveAt(list.SelectedIndex); }));
            all.Children.Add(Row(search, count, B("Add", Add)));
            all.Children.Add(found);
            all.Children.Add(problem);
            all.Children.Add(Row(B("Set", () =>
            {
                var chosen = NewGameItems.Parts.Where((p, i) => parts[i].IsChecked == true).Select(p => new StartItem(p.Type)).Concat(things).ToList();
                Save(chosen, chosen.Count == 0 ? "New games start with nothing, as the game came."
                    : $"New games start with {chosen.Count} thing{(chosen.Count == 1 ? "" : "s")}. Play > Play from the start tries it; Export changes as mod carries it.");
            }), own, cancel));
            dlg.Content = all;
            await dlg.ShowDialog(this);
            if (done != null) StatusText.Text = done;
        }
    }
}
