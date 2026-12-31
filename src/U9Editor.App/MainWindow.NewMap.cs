using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > New map: a flat, empty map with a number of its own.</summary>
    public partial class MainWindow
    {
        async void OnNewMap(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            var free = NewMap.FreeNumbers(game.Root);
            if (free.Count == 0) { StatusText.Text = "Every map number up to 255 is taken."; return; }
            var dlg = new Window { Title = "New map", Width = 440, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            ManualWindow.Attach(dlg, "New maps");
            TextBox Box(string text, string tip = null) { var b = new TextBox { Text = text, FontSize = 12 }; if (tip != null) ToolTip.SetTip(b, tip); return b; }
            var name = Box("");
            name.PlaceholderText = "shown in the editor's map list";
            var number = new ComboBox { ItemsSource = free, SelectedItem = free.Contains(91) ? 91 : free[0], FontSize = 12, MaxDropDownHeight = 300 };
            ToolTip.SetTip(number, "Those the game and this folder do not use yet. Scripts name a map by its number.");
            var size = new ComboBox { ItemsSource = NewMap.Sizes.Select(s => $"{s} × {s} points").ToList(), SelectedIndex = 2, FontSize = 12 };
            ToolTip.SetTip(size, "Britannia is 1024 × 1024. The size cannot be changed later.");
            var ground = Box("256", "0 to 4095, on the scale of the section Terrain");
            var texture = Box(NewMapOptions.Grass.ToString(), "The number of a ground texture, as in the section Terrain; 8 is grass, 24 the sea floor");
            var water = Box("0", "Ground lower than this is under water");
            var under = new CheckBox { Content = "Underground: no sky", FontSize = 12 };
            var echo = new CheckBox { Content = "Sounds echo as in a dungeon", FontSize = 12 };
            ToolTip.SetTip(echo, "As in most of the game's own dungeons. Heard only where the game's 3D sound has effects (EAX).");
            under.IsCheckedChanged += (s, a) => echo.IsChecked = under.IsChecked;
            var problem = new TextBlock { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            var grid = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto") };
            int row = 0;
            foreach (var (label, c) in new (string, Control)[] { ("Name", name), ("Number", number), ("Size", size), ("Ground height", ground), ("Ground texture", texture), ("Water height", water), ("", under), ("", echo) })
            {
                var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), FontSize = 12 };
                Grid.SetRow(t, row); Grid.SetRow(c, row++); Grid.SetColumn(c, 1);
                c.Margin = new Thickness(0, 3);
                grid.Children.Add(t); grid.Children.Add(c);
            }
            var ok = new Button { Content = "Make the map", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            int made = -1;
            ok.Click += (s, a) =>
            {
                if (!int.TryParse(ground.Text, out int g) || !int.TryParse(texture.Text, out int t) || !int.TryParse(water.Text, out int w)) { problem.Text = "Heights and the texture are whole numbers."; return; }
                var o = new NewMapOptions((int)number.SelectedItem, name.Text ?? "", NewMap.Sizes[size.SelectedIndex]) { Ground = g, Texture = t, Water = w, Underground = under.IsChecked == true, Echo = echo.IsChecked == true ? NewMapOptions.DungeonEcho : 0 };
                try { NewMap.Create(game.Root, o); made = o.Number; dlg.Close(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { problem.Text = ex.Message; }
            };
            cancel.Click += (s, a) => dlg.Close();
            dlg.Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 8, Children =
                {
                    grid, problem,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
                },
            };
            dlg.Opened += (s, a) => name.Focus();
            await dlg.ShowDialog(this);
            if (made < 0) return;
            maps = game.Maps();
            MapBox.ItemsSource = maps;
            MapBox.SelectedItem = maps.First(m => m.Number == made);
            StatusText.Text = $"Map {made} is made, and its files are in the game folder. Export changes as mod carries it.";
        }
    }
}
