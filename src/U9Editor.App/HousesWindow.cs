using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > Houses of the game: complete houses to place, and the parts that belong to the one selected.</summary>
    public sealed class HousesWindow : Window
    {
        const int Side = 132;

        sealed class Card
        {
            public House House;
            public HousePart Part;
            public string Name, Text;
            public bool There;
            public Image Picture { get; } = new() { Width = Side, Height = Side };
        }

        readonly MainWindow main;
        readonly ListBox houses = Cards(SelectionMode.Single), parts = Cards(SelectionMode.Multiple | SelectionMode.Toggle);
        readonly ComboBox kind = new() { FontSize = 12, ItemsSource = new[] { "Houses, huts and towers", "Walls, floors and walkways" }, SelectedIndex = 0 };
        readonly TextBox filter = new() { FontSize = 12, Width = 180, PlaceholderText = "part of a name" };
        readonly CheckBox furnished = new() { Content = "With its furniture", FontSize = 12, IsChecked = true };
        readonly TextBlock about = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 34 }, partsOf = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        readonly Button place = new() { Content = "Place it…", IsEnabled = false }, see = new() { Content = "Show where it stands", IsEnabled = false }, put = new() { Content = "Put the picked ones there", IsEnabled = false }, made = new() { Content = "Those it nearly always has", IsEnabled = false };
        readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(400) };
        HouseCatalog catalog;
        readonly Dictionary<object, Bitmap> pictures = new();
        CancellationTokenSource drawing = new();
        (MapObject Object, int Version) shownFor = (null, -1);
        int seen;
        House seenOf;

        static ListBox Cards(SelectionMode mode)
        {
            var l = new ListBox { FontSize = 12, SelectionMode = mode, ItemsPanel = new FuncTemplate<Panel>(() => new WrapPanel()) };
            ScrollViewer.SetHorizontalScrollBarVisibility(l, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            l.ItemTemplate = new FuncDataTemplate<Card>((c, _) => c == null ? new TextBlock() : new StackPanel
            {
                Width = Side + 8, Opacity = c.There ? 0.45 : 1,
                Children =
                {
                    Loose(c.Picture),
                    new TextBlock { Text = c.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Height = 32 },
                    new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap, MaxLines = 2, Height = 32, Opacity = 0.8 },
                },
            });
            return l;
        }

        /// <summary>A list makes its rows anew, and a picture can hang in one place only.</summary>
        static Control Loose(Image i) { (i.Parent as Panel)?.Children.Remove(i); return i; }

        public HousesWindow(MainWindow main)
        {
            this.main = main;
            Title = "Houses of the game";
            Width = 960; Height = 700; MinWidth = 520; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ManualWindow.Attach(this, "Houses of the game");

            kind.SelectionChanged += (_, _) => Fill();
            filter.TextChanged += (_, _) => Fill();
            houses.SelectionChanged += (_, _) => Tell();
            houses.DoubleTapped += (_, _) => Place();
            place.Click += (_, _) => Place();
            see.Click += (_, _) => See();
            var top = new WrapPanel { ItemSpacing = 10, LineSpacing = 6, Margin = new Thickness(0, 8, 0, 8), Children = { kind, filter, furnished } };
            var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { about, Row(place, see) } };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);

            parts.SelectionChanged += (_, _) => put.IsEnabled = parts.SelectedItems?.OfType<Card>().Any(c => !c.There) == true;
            put.Click += (_, _) => Put(parts.SelectedItems.OfType<Card>());
            made.Click += (_, _) => Put((parts.ItemsSource as IEnumerable<Card>).Where(c => c.Part.Always));
            var foot2 = Row(put, made);
            foot2.Margin = new Thickness(0, 8, 0, 0);
            partsOf.Margin = new Thickness(0, 8, 0, 8);
            DockPanel.SetDock(partsOf, Dock.Top);
            DockPanel.SetDock(foot2, Dock.Bottom);

            static StackPanel Row(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; p.Children.AddRange(c); return p; }
            static TabItem Tab(string name, Control content) => new() { Header = new TextBlock { Text = name, FontSize = 13 }, Padding = new Thickness(0, 0, 14, 0), Content = content };
            Content = new TabControl
            {
                Margin = new Thickness(14), Padding = new Thickness(0),
                Items = { Tab("Complete houses", new DockPanel { Children = { top, foot, houses } }), Tab("Parts for the selected one", new DockPanel { Children = { partsOf, foot2, parts } }) },
            };
            watch.Tick += (_, _) => ShowParts();
            Closed += (_, _) => { watch.Stop(); drawing.Cancel(); };
            about.Text = "Collecting the houses of all maps…";
            partsOf.Text = about.Text;
        }

        public async Task Load()
        {
            try { catalog = await main.Houses(); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { about.Text = "Not collected: " + ex.Message; return; }
            Fill();
            watch.Start();
            ShowParts();
        }

        void Fill()
        {
            if (catalog == null) return;
            string word = filter.Text?.Trim() ?? "";
            var cards = catalog.Houses.Where(h => h.IsHouse == (kind.SelectedIndex == 0) && (word.Length == 0 || h.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || main.MapInWords(h.Map).Contains(word, StringComparison.OrdinalIgnoreCase)))
                .Select(h => new Card { House = h, Name = h.Name, Text = Size(h) + (h.Places.Count > 1 ? $", stands {h.Places.Count} times" : "") }).ToList();
            houses.ItemsSource = cards;
            Tell();
            Draw(cards);
        }

        static string Size(House h) => FormattableString.Invariant($"{(h.High.X - h.Low.X) / 128:0.#} × {(h.High.Y - h.Low.Y) / 128:0.#}");

        void Tell()
        {
            var c = houses.SelectedItem as Card;
            place.IsEnabled = see.IsEnabled = c != null;
            about.Text = c == null ? $"{(houses.ItemsSource as IReadOnlyCollection<Card>)?.Count ?? 0} found. Pick one and place it, or double-click it. Sizes are in points."
                : $"{c.House.Name}: {Count(c.House.Body.Count, "large part")}, {Count(c.House.Fittings.Count, "door, stair or other fitting", "doors, stairs and other fittings")}, {Count(c.House.Furniture.Count, "piece of furniture", "pieces of furniture")}. From {main.MapInWords(c.House.Map)}.";
            static string Count(int n, string one, string many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";
        }

        void Place()
        {
            if (houses.SelectedItem is Card c) main.PlaceHouse(c.House, furnished.IsChecked == true);
        }

        /// <summary>Each press goes to the next place.</summary>
        void See()
        {
            if (houses.SelectedItem is not Card c) return;
            if (seenOf != c.House) (seenOf, seen) = (c.House, 0);
            var (map, x, y) = c.House.Places[seen++ % c.House.Places.Count];
            main.ShowPlace(map, x / 128f, y / 128f);
        }

        void ShowParts()
        {
            var (o, version) = main.PartOfHouse();
            if (catalog == null || (o, version) == shownFor) return;
            bool same = shownFor.Object == o;
            shownFor = (o, version);
            var found = o == null ? new List<HousePart>() : catalog.PartsFor(o.Type);
            var cards = found.Select(p =>
            {
                bool there = main.StandsThere(o, p);
                return new Card { Part = p, Name = main.Called(p.Type), There = there, Text = there ? "is there" : (p.Exact ? "made for it, " : "near it, ") + $"{p.Seen} of {p.Of} times" };
            }).ToList();
            var had = same ? parts.SelectedItems.OfType<Card>().Select(c => c.Part.Type).ToHashSet() : new HashSet<int>();
            parts.ItemsSource = cards;
            foreach (var c in cards.Where(c => had.Contains(c.Part.Type) && !c.There)) parts.SelectedItems.Add(c);
            put.IsEnabled = parts.SelectedItems.Count > 0;
            made.IsEnabled = cards.Any(c => c.Part.Always && !c.There);
            partsOf.Text = o == null ? "Select one part of a house in the view: walls, a floor or a roof. Here you then see what stands with it on the game's maps, already at the right place and turn."
                : cards.Count == 0 ? $"{main.Called(o.Type)}: nothing goes with it on the game's maps."
                : $"What goes with {main.Called(o.Type)}. Click one or more.";
            Draw(cards);
        }

        void Put(IEnumerable<Card> cards)
        {
            var list = cards.Where(c => !c.There).Select(c => c.Part).ToList();
            if (list.Count > 0 && shownFor.Object is { } o) partsOf.Text = main.AddParts(o, list);
        }

        void Draw(IReadOnlyList<Card> cards)
        {
            static object Key(Card c) => (object)c.House ?? c.Part.Type;
            var todo = new List<Card>();
            foreach (var c in cards) if (pictures.TryGetValue(Key(c), out var b)) c.Picture.Source = b; else todo.Add(c);
            if (todo.Count == 0) return;
            var job = drawing.Token;
            var (root, types) = (main.GameRoot, main.Types);
            Task.Run(() =>
            {
                using var models = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
                using var skins = FlxArchive.Open(GamePaths.Find(root, "static/bitmap16.flx"));
                var textures = new Dictionary<(int, int), BitmapFrame>();
                (byte[], Matrix4x4) One(MapObject o, MapObject about)
                {
                    int model = o.Model >= 0 ? o.Model : types[o.Type].DefaultModel;
                    var (sx, sy, sz) = o.Map.ScaleOf(o);
                    var q = o.Rotation.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.Normalize(o.Rotation);
                    return (model > 0 && model < models.Count ? models.Read(model) : null, Matrix4x4.CreateScale(sx / 100f, sy / 100f, sz / 100f) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(o.MapX - about.MapX, o.MapY - about.MapY, o.Z - about.Z));
                }
                foreach (var c in todo)
                {
                    if (job.IsCancellationRequested) return;
                    byte[] px = null;
                    try
                    {
                        px = ModelThumbnail.Render(c.House != null ? c.House.Shown.Select(o => One(o, c.House.Main)) : new[] { One(c.Part.Example, c.Part.Example) }, b => b < skins.Count ? skins.Read(b) : null, Side, textures);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException) { }
                    if (px != null) Dispatcher.UIThread.Post(() => c.Picture.Source = pictures[Key(c)] = MainWindow.ToBitmap(px, Side));
                }
            }, job);
        }
    }

    public partial class MainWindow
    {
        HousesWindow housesWindow;
        (string Root, HouseCatalog Catalog) houseCatalog;

        async void OnHouses(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            if (housesWindow != null) { housesWindow.Activate(); return; }
            housesWindow = new HousesWindow(this);
            // not owned: an owned window stays in front of the map on which a house is to be placed
            void close(object o, EventArgs a) => housesWindow?.Close();
            Closed += close;
            housesWindow.Closed += (_, _) => { housesWindow = null; Closed -= close; };
            housesWindow.Show();
            await housesWindow.Load();
        }

        internal string GameRoot => game.Root;
        internal TypeTable Types => typeTable;

        /// <summary>The houses on the game's own maps, as their files are now; collected once.</summary>
        internal async Task<HouseCatalog> Houses()
        {
            if (houseCatalog.Root == game.Root) return houseCatalog.Catalog;
            var (root, types, names) = (game.Root, typeTable, typeNames);
            var numbers = maps.Select(m => m.Number).Where(n => n < HouseCatalog.FirstCopy && GamePaths.IsShippedMap(n)).ToList();
            var found = await Task.Run(() =>
            {
                using var models = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
                IReadOnlyList<MapObject> Of(int n) => new[] { (ObjectFileKind.Fixed, $"static/fixed.{n}"), (ObjectFileKind.Nonfixed, $"runtime/nonfixed.{n}") }
                    .Where(f => GamePaths.Find(root, f.Item2) is { } p && File.Exists(p)).SelectMany(f => ObjectMap.Load(GamePaths.Find(root, f.Item2), f.Item1).Objects).ToList();
                return HouseCatalog.Build(numbers.Select(n => (n, Of(n))), types, names, i => i >= 0 && i < models.Count ? models.Read(i) : null);
            });
            houseCatalog = (root, found);
            return found;
        }

        internal void PlaceHouse(House h, bool furniture)
        {
            if (editor == null) { StatusText.Text = "Open a map first."; return; }
            try
            {
                var ground = new TerrainRaster(U9.Formats.Terrain.TerrainMap.Load(GamePaths.Find(game.Root, $"static/terrain.{h.Map}")));
                prefabClip = HouseCatalog.ToPrefab(h, furniture, (x, y) => (int)MathF.Round(ground.HeightAt(x / 128f, y / 128f) * 4), triggerScripts);
            }
            catch (Exception ex) when (Expected(ex)) { StatusText.Text = "Not copied: " + ex.Message; return; }
            ShowPrefabInfo();
            OnPrefabPaste(null, null);
            Activate();
        }

        internal void ShowPlace(int map, float x, float row)
        {
            GoTo(map, x, row, null);
            Activate();
        }

        /// <summary>The selected object when it is one, and a number that changes with every edit.</summary>
        internal (MapObject, int) PartOfHouse() => editor == null ? (null, 0) : (Chosen.Count == 1 ? Chosen[0].Source : null, editor.NewestStep.GetHashCode());

        internal bool StandsThere(MapObject with, HousePart part) => HouseCatalog.Stands(editor, with, part);

        internal string AddParts(MapObject with, IReadOnlyList<HousePart> parts)
        {
            PasteResult r = null;
            string said = MakeSetUp(() => { r = HouseCatalog.Add(editor, with, parts); return $"Put {r.Objects.Count} {(r.Objects.Count == 1 ? "part" : "parts")} there."; });
            return said;
        }
    }
}
