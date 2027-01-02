using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Game > Shops: what each merchant sells and buys, and for how much.</summary>
    public sealed class ShopWindow : Window
    {
        readonly MainWindow main;
        readonly ListBox lists = new() { FontSize = 12 }, goods = new() { FontSize = 12 }, types = new() { FontSize = 12 };
        readonly TextBox name = new() { FontSize = 12, Width = 200 }, search = new() { FontSize = 12, PlaceholderText = "Name or number" };
        readonly NumericUpDown price = new() { FontSize = 12, Width = 120, Minimum = 0, Maximum = ShopList.MostGold, Increment = 1, FormatString = "0" }, percent = new() { FontSize = 12, Width = 120, Minimum = 1, Maximum = 1000, Value = 100, Increment = 10, FormatString = "0" };
        readonly TextBlock about = Words(""), said = Words("");
        readonly Button apply = new() { Content = "Apply" }, remove = new() { Content = "Take out" }, up = new() { Content = "Up" }, down = new() { Content = "Down" },
            add = new() { Content = "Add to the list" }, scale = new() { Content = "Change all prices" }, fresh = new() { Content = "New list" };
        bool filling;

        sealed record Row(int Number, string Title, string Text);
        sealed record Good(int Index, ShopItem Item, string Text);

        static TextBlock Words(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        static StackPanel Line(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; p.Children.AddRange(c); return p; }

        internal void Say(string text) => said.Text = text;

        public ShopWindow(MainWindow main)
        {
            this.main = main;
            Title = "Shops";
            Width = 1000; Height = 620; MinWidth = 860; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Shops");
            lists.ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? new TextBlock() : new StackPanel
            {
                Children = { new TextBlock { Text = r.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap } },
            });
            goods.ItemTemplate = new FuncDataTemplate<Good>((g, _) =>
            {
                if (g == null) return new TextBlock();
                var gold = new TextBlock { Text = $"{g.Item.Price}", Width = 50, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
                DockPanel.SetDock(gold, Dock.Left);
                return new DockPanel { Children = { gold, new TextBlock { Text = g.Text, TextTrimming = TextTrimming.CharacterEllipsis } } };
            });
            foreach (var l in new[] { lists, goods, types }) ScrollViewer.SetHorizontalScrollBarVisibility(l, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            lists.SelectionChanged += (_, _) => { if (!filling) ShowGoods(0); };
            goods.SelectionChanged += (_, _) => ShowGood();
            types.SelectionChanged += (_, _) => Ready();
            types.DoubleTapped += (_, _) => Add();
            search.TextChanged += (_, _) => FillTypes();
            apply.Click += (_, _) => { if (Picked is { } g) Change(l => l.Set(g.Index, g.Item with { Name = name.Text, Price = (int)(price.Value ?? 0) }), g.Index); };
            remove.Click += (_, _) => { if (Picked is { } g) Change(l => l.Remove(g.Index), g.Index); };
            up.Click += (_, _) => { if (Picked is { } g) Change(l => l.Move(g.Index, -1), Math.Max(0, g.Index - 1)); };
            down.Click += (_, _) => { if (Picked is { } g) Change(l => l.Move(g.Index, 1), g.Index + 1); };
            add.Click += (_, _) => Add();
            scale.Click += (_, _) => Change(l => l.Scale((double)(percent.Value ?? 100)), goods.SelectedIndex);
            fresh.Click += (_, _) => { if (main.NewShopList() is int n) { Fill(n); said.Text = $"Done: list {n}, still empty. In a conversation, \"open buying list {n}\" sells from it and \"open selling list {n}\" buys by it."; } };
            ToolTip.SetTip(fresh, "A list with a number of its own. Only a conversation made for the Linux port can open it");
            ToolTip.SetTip(scale, "So many percent of what each costs now; 1 gold at least");
            ToolTip.SetTip(name, "As the list shows it in the game");

            var left = new DockPanel { Width = 270, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(fresh, Dock.Bottom);
            fresh.Margin = new Thickness(0, 8, 0, 0);
            left.Children.Add(fresh);
            left.Children.Add(lists);
            var right = new DockPanel { Width = 250, Margin = new Thickness(12, 0, 0, 0) };
            var addHead = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { new TextBlock { Text = "Something else for the list", FontSize = 12, FontWeight = FontWeight.SemiBold }, search } };
            DockPanel.SetDock(addHead, Dock.Top);
            DockPanel.SetDock(add, Dock.Bottom);
            add.Margin = new Thickness(0, 8, 0, 0);
            right.Children.Add(addHead);
            right.Children.Add(add);
            right.Children.Add(types);
            var foot = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 8, 0, 0),
                Children = { Line(Words("Name"), name, Words("Gold"), price), Line(apply, remove, up, down), Line(Words("All prices, in percent"), percent, scale), said },
            };
            var middle = new DockPanel();
            about.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(about, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            middle.Children.Add(about);
            middle.Children.Add(foot);
            middle.Children.Add(goods);
            DockPanel.SetDock(left, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            Content = new DockPanel { Margin = new Thickness(14), Children = { left, right, middle } };
            Fill(Merchant.All[0].List);
            FillTypes();
        }

        int Number => (lists.SelectedItem as Row)?.Number ?? 0;
        Good Picked => goods.SelectedItem as Good;

        /// <summary>The merchants' lists, then those nobody in the game opens.</summary>
        internal void Fill(int select)
        {
            filling = true;
            var there = ShopList.All(main.Books).ToDictionary(l => l.Number);
            var rows = Merchant.All.Where(m => there.ContainsKey(m.List)).GroupBy(m => m.List)
                .Select(g => new Row(g.Key, string.Join(" and ", g.Select(m => m.Name + ", " + m.Town)), $"List {g.Key}: {(g.First().Sells ? "sells" : "buys from the Avatar")}{(g.First().When is { } w ? ", " + w : "")}")).ToList();
            rows.AddRange(there.Values.Where(l => Merchant.All.All(m => m.List != l.Number)).OrderByDescending(l => l.Number).Select(l => new Row(l.Number, l.Shop.Replace("Shop list: ", "") is { Length: > 0 } s ? s : l.Title, $"List {l.Number}: no one in the original game opens it")));
            lists.ItemsSource = rows;
            lists.SelectedItem = rows.FirstOrDefault(r => r.Number == select) ?? rows.FirstOrDefault();
            filling = false;
            ShowGoods(0);
            if (lists.SelectedItem != null) lists.ScrollIntoView(lists.SelectedItem);
        }

        /// <summary>After an undo, or a book changed elsewhere.</summary>
        internal void BookChanged(int number)
        {
            if (changing) return;
            said.Text = "";
            if (ShopList.Of(main.Books, number) is null != (lists.ItemsSource?.Cast<Row>().All(r => r.Number != number) ?? true)) Fill(Number);
            else if (number == Number) ShowGoods(goods.SelectedIndex);
        }

        void ShowGoods(int select)
        {
            var l = ShopList.Of(main.Books, Number);
            var items = l?.Items.Select((i, n) => new Good(n, i, main.Called(i.Type) is var t && t.StartsWith(i.Name + " (", StringComparison.OrdinalIgnoreCase) ? $"{i.Name}  ({i.Type})" : $"{i.Name}  (is {t})")).ToList() ?? new List<Good>();
            goods.ItemsSource = items;
            goods.SelectedIndex = Math.Min(Math.Max(select, 0), items.Count - 1);
            bool sells = Merchant.All.FirstOrDefault(m => m.List == Number)?.Sells ?? true;
            about.Text = l == null ? "The game has no lists." : sells ? $"{items.Count} things, with the gold for one. The stock never runs out." : $"{items.Count} things, with the gold the Avatar gets for one. Only these can be sold here.";
            ShowGood();
        }

        void ShowGood()
        {
            name.Text = Picked?.Item.Name ?? "";
            price.Value = Picked?.Item.Price ?? 0;
            Ready();
        }

        void Ready()
        {
            bool one = Picked != null;
            apply.IsEnabled = remove.IsEnabled = name.IsEnabled = price.IsEnabled = one;
            up.IsEnabled = one && Picked.Index > 0;
            down.IsEnabled = one && Picked.Index < goods.ItemCount - 1;
            scale.IsEnabled = goods.ItemCount > 0;
            add.IsEnabled = types.SelectedItem != null && Number > 0;
        }

        void FillTypes() { types.ItemsSource = main.ThingsForShops(search.Text); Ready(); }

        void Add()
        {
            if (types.SelectedItem is not TypeItem t || Number == 0) return;
            string called = t.Name is { Length: > 0 } n ? n : t.Called ?? "Thing";
            // what the other merchants ask for it
            int usual = ShopList.All(main.Books).Where(l => Merchant.All.Any(m => m.List == l.Number && m.Sells == (Merchant.All.FirstOrDefault(x => x.List == Number)?.Sells ?? true)))
                .SelectMany(l => l.Items).Where(i => i.Type == t.Type).Select(i => i.Price).Order().ToList() is { Count: > 0 } p ? p[p.Count / 2] : 10;
            Change(l => l.Add(new ShopItem(t.Type, called.Replace('"', '\''), usual)), int.MaxValue);
        }

        bool changing;

        void Change(Action<ShopList> what, int select)
        {
            changing = true;
            try { said.Text = main.ChangeShop(Number, what); }
            finally { changing = false; }
            ShowGoods(select);
            if (goods.SelectedItem != null) goods.ScrollIntoView(goods.SelectedItem);
        }
    }

    public partial class MainWindow
    {
        ShopWindow shopWindow;

        internal U9.Formats.Books.BookTexts Books => books;

        void OnShops(object sender, RoutedEventArgs e)
        {
            if (editor == null || books == null) { StatusText.Text = books == null ? "This game folder has no books file, where the lists are." : "Open a map first."; return; }
            if (shopWindow != null) { shopWindow.Activate(); return; }
            shopWindow = new ShopWindow(this);
            shopWindow.Closed += (_, _) => shopWindow = null;
            PassKeys(shopWindow, t => shopWindow?.Say(t));
            shopWindow.Show(this);
        }

        /// <summary>What can lie in a backpack: nothing else could be bought.</summary>
        internal List<TypeItem> ThingsForShops(string text) => allTypes == null ? new() : TypeItem.Filter(allTypes.Where(t => Containers.WhyNot(typeTable, typeNames, t.Type) == null), text, null)
            .OrderBy(t => t.Called ?? "~", StringComparer.OrdinalIgnoreCase).ToList();

        internal string ChangeShop(int number, Action<ShopList> what) => MakeSetUp(() =>
        {
            var l = ShopList.Of(books, number) ?? throw new InvalidOperationException("The list is gone.");
            what(l);
            l.Save(editor);
            return "Done.";
        });

        internal int? NewShopList()
        {
            int? made = null;
            MakeSetUp(() => { made = ShopList.New(editor, "My shop"); return "Done."; });
            return made;
        }
    }
}
