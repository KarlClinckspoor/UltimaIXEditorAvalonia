using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using U9.Formats.Bitmaps;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > Add a piece from Blender: a .glb as a new type of the game's, and the pieces added so far.</summary>
    public sealed class PieceWindow : Window
    {
        const int Side = 260;
        /// <summary>The walls of a house of the game: solid, not to be moved, known to no script.</summary>
        const int Scenery = 3931;

        readonly MainWindow main;
        readonly TextBox path = new() { FontSize = 12, PlaceholderText = "A glTF Binary file (.glb)" }, name = new() { FontSize = 12, PlaceholderText = "What it is to be called", MaxLength = TypeNames.MaxName },
            like = new() { FontSize = 12, Width = 70, Text = Scenery.ToString() };
        readonly TextBlock likeName = Text(), about = Text(), said = Text(), ownAbout = Text();
        readonly StackPanel warnings = new() { Spacing = 4 };
        readonly Image picture = new() { Width = Side, Height = Side };
        readonly Button add = new() { Content = "Add it", IsEnabled = false }, place = new() { Content = "Place it…", IsEnabled = false }, again = new() { Content = "Read its file again", IsEnabled = false },
            other = new() { Content = "Another file…", IsEnabled = false }, remove = new() { Content = "Take it out", IsEnabled = false };
        readonly ListBox own = new() { FontSize = 12 };
        PieceFile file;
        float turned = 30;

        static TextBlock Text() => new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        public PieceWindow(MainWindow main)
        {
            this.main = main;
            Title = "Add a piece from Blender";
            Width = 900; Height = 640; MinWidth = 640; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ManualWindow.Attach(this, "Adding a piece from Blender");

            var choose = new Button { Content = "Choose…" };
            choose.Click += async (_, _) => { if (await Ask() is { } p) { path.Text = p; Open(); } };
            path.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Open(); e.Handled = true; } };
            name.TextChanged += (_, _) => Ready();
            like.TextChanged += (_, _) => Ready();
            var asSelected = new Button { Content = "As the selected object", FontSize = 12 };
            asSelected.Click += (_, _) => { if (main.SelectedType is > 0 and int t) like.Text = t.ToString(); else said.Text = "Select an object in the view first."; };
            add.Click += (_, _) => Add();
            var turn = new Button { Content = "Turn", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            turn.Click += (_, _) => { turned += 90; Draw(); };

            own.ItemTemplate = new FuncDataTemplate<OwnPiece>((p, _) =>
            {
                if (p == null) return new TextBlock();
                var small = new Image { Width = 40, Height = 40 };
                main.Pictures?.Show(p.Model, small);
                return Row(small, new TextBlock { Text = $"{p.Name}\ntype {p.Type}", VerticalAlignment = VerticalAlignment.Center });
            });
            own.SelectionChanged += (_, _) => Picked();
            own.DoubleTapped += (_, _) => Place();
            place.Click += (_, _) => Place();
            again.Click += (_, _) => Again((own.SelectedItem as OwnPiece)?.Source);
            other.Click += async (_, _) => { if (await Ask() is { } p) Again(p); };
            remove.Click += (_, _) => { if (own.SelectedItem is OwnPiece p) { ownAbout.Text = main.RemovePiece(p); Ready(); } };

            static TextBlock Head(string t) => new() { Text = t, FontSize = 14, FontWeight = FontWeight.SemiBold };
            var pathRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(choose, Dock.Right);
            choose.Margin = new Thickness(8, 0, 0, 0);
            pathRow.Children.Add(choose); pathRow.Children.Add(path);
            var left = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 0, 16, 0),
                Children =
                {
                    Head("A new piece"), pathRow,
                    new Border { Background = new SolidColorBrush(Color.FromRgb(0x56, 0x60, 0x6C)), HorizontalAlignment = HorizontalAlignment.Left, Child = new Panel { Children = { picture, turn } } },
                    about, warnings,
                    Labelled("Name", name), Labelled("Behaves like type", Row(like, asSelected)), likeName, Row(add), said,
                },
            };
            var right = new DockPanel();
            var head = Head("Your pieces in this game");
            head.Margin = new Thickness(0, 0, 0, 8);
            var foot = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { ownAbout, new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { place, again, other, remove } } } };
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            right.Children.Add(head); right.Children.Add(foot); right.Children.Add(own);
            var grid = new Grid { Margin = new Thickness(14), ColumnDefinitions = new ColumnDefinitions("3*,2*") };
            Grid.SetColumn(right, 1);
            grid.Children.Add(new ScrollViewer { Content = left }); grid.Children.Add(right);
            Content = grid;
            about.Text = "One metre in Blender is one point of the ground, and people are 1 high: scale what is built to real measures to 0.55. 0 is the height it stands on. In Blender: File > Export > glTF 2.0, Format glTF Binary (.glb).";
            Ready();
            ShowOwn();
        }

        static StackPanel Row(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; p.Children.AddRange(c); return p; }
        static DockPanel Labelled(string text, Control c)
        {
            var l = new TextBlock { Text = text, FontSize = 12, Width = 120, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(l, Dock.Left);
            return new DockPanel { Children = { l, c } };
        }

        async System.Threading.Tasks.Task<string> Ask()
        {
            var f = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "A piece from Blender", FileTypeFilter = new[] { new FilePickerFileType("glTF Binary") { Patterns = new[] { "*.glb" } } } });
            return f.Count > 0 ? f[0].TryGetLocalPath() : null;
        }

        static string Points(float units) => FormattableString.Invariant($"{units / 128:0.##}");

        void Open()
        {
            file = null;
            picture.Source = null;
            warnings.Children.Clear();
            said.Text = "";
            string p = path.Text?.Trim() ?? "";
            try { file = PieceFile.Read(File.ReadAllBytes(p), MainWindow.OtherPicture, main.HasTexture); filePath = Path.GetFullPath(p); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { about.Text = "Not read: " + ex.Message; Ready(); return; }
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text == offered) name.Text = offered = Path.GetFileNameWithoutExtension(p);
            Show(file);
            Ready();
        }

        /// <summary>The name that came with the last file, which another file's may replace.</summary>
        string offered;
        /// <summary>The file shown: the box may say another by the time it is added.</summary>
        string filePath;

        void Show(PieceFile f)
        {
            file = f;
            warnings.Children.Clear();
            about.Text = Describe(file);
            foreach (string w in file.Warnings) warnings.Children.Add(new TextBlock { Text = "⚠ " + w + ".", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkGoldenrod });
            Draw();
        }

        static string Describe(PieceFile f)
        {
            string s = $"{Points(f.Size.X)} × {Points(f.Size.Y)} points, {Points(f.Size.Z)} high; {f.Triangles.Count:N0} triangle{(f.Triangles.Count == 1 ? "" : "s")}.";
            if (f.New.Count > 0) s += $"\n{(f.New.Count == 1 ? "1 new picture" : $"{f.New.Count} new pictures")}: " + string.Join(", ", f.New.Select(t => t.Name + (t.Size == (t.Picture.Width, t.Picture.Height) ? $" ({t.Size.Width} × {t.Size.Height})" : $" ({t.Size.Width} × {t.Size.Height}, becomes {t.Picture.Width} × {t.Picture.Height})"))) + ".";
            if (f.OfGame.Count > 0) s += $"\nTextures of the game: {string.Join(", ", f.OfGame)}.";
            if (f.Ends.Count > 0) s += $"\n{(f.Ends.Count == 1 ? "1 open end" : $"{f.Ends.Count} open ends")} to join others to: " + string.Join(", ", f.Ends.Select(e => FormattableString.Invariant($"{e.Width:0} × {e.Height:0}"))) + ".";
            return s;
        }

        void Draw()
        {
            if (file == null) return;
            try
            {
                // numbers for the picture only, which the piece does not use otherwise
                var numbers = Enumerable.Range(1, 7999).Except(file.OfGame).Take(file.New.Count).ToList();
                var made = numbers.Select((n, i) => (n, TextureWriter.Build(file.New[i].Picture.Rgba, file.New[i].Picture.Width, file.New[i].Picture.Height, main.PictureColours).Bitmap16)).ToDictionary(x => x.n, x => x.Bitmap16);
                picture.Source = MainWindow.ToBitmap(ModelThumbnail.Render(file.Model(numbers), i => made.TryGetValue(i, out var t) ? t : main.ReadBitmap(i), Side, azimuth: turned), Side);
            }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "No picture of it: " + ex.Message; }
        }

        int Like => int.TryParse(like.Text?.Trim(), out int t) ? t : 0;

        void Ready()
        {
            string no = main.WhyNotLike(Like);
            likeName.Text = no ?? (Like == Scenery ? "Scenery, such as walls, floors and houses: solid, and nobody can move it." : $"As {main.Called(Like)}: what one can do with that, one can do with this.");
            add.IsEnabled = file != null && no == null && !string.IsNullOrWhiteSpace(name.Text);
        }

        void Add()
        {
            var (piece, answer) = main.AddPiece(file, name.Text, Like, filePath);
            said.Text = answer;
            if (piece == null) return;
            ShowOwn();
            own.SelectedItem = piece;
            add.IsEnabled = false;
        }

        internal void ShowOwn()
        {
            int had = (own.SelectedItem as OwnPiece)?.Type ?? 0;
            var all = main.OwnPieceList;
            own.ItemsSource = all;
            own.SelectedItem = all.FirstOrDefault(p => p.Type == had);
            Picked();
        }

        void Picked()
        {
            var p = own.SelectedItem as OwnPiece;
            place.IsEnabled = other.IsEnabled = remove.IsEnabled = p != null;
            again.IsEnabled = p?.Source != null && File.Exists(p.Source);
            ownAbout.Text = p == null ? (own.ItemCount == 0 ? "None yet." : "Pick one.") : p.Source == null ? "" : File.Exists(p.Source) ? $"From {Path.GetFileName(p.Source)}. After a change in Blender, export it again and read it again here." : $"Its file {Path.GetFileName(p.Source)} is not where it was.";
        }

        void Place() { if (own.SelectedItem is OwnPiece p) main.PlaceType(p.Type); }

        void Again(string from)
        {
            if (own.SelectedItem is not OwnPiece p || from == null) return;
            PieceFile f;
            try { f = PieceFile.Read(File.ReadAllBytes(from), MainWindow.OtherPicture, main.HasTexture); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { ownAbout.Text = "Not read: " + ex.Message; return; }
            string answer = main.UpdatePiece(p, f, from);
            path.Text = filePath = from;
            name.Text = p.Name;
            said.Text = "";
            Show(f);
            add.IsEnabled = false;
            ownAbout.Text = answer;
        }
    }

    public partial class MainWindow
    {
        PieceWindow pieceWindow;

        void OnOwnPieces(object sender, RoutedEventArgs e)
        {
            if (game == null || editor == null) { StatusText.Text = "Open a game folder first."; return; }
            if (pieceWindow != null) { pieceWindow.Activate(); return; }
            pieceWindow = new PieceWindow(this);
            // not owned: an owned window stays in front of the map on which a piece is to be placed
            void close(object o, EventArgs a) => pieceWindow?.Close();
            Closed += close;
            pieceWindow.Closed += (_, _) => { pieceWindow = null; Closed -= close; };
            pieceWindow.Show();
        }

        internal IReadOnlyList<OwnPiece> OwnPieceList => ownPieces?.All.ToList() ?? new List<OwnPiece>();
        internal int SelectedType => selected?.Source is { Removed: false } o ? o.Type : 0;
        internal byte[] PictureColours => textureFile?.Palette ?? throw new InvalidDataException("This game folder has no textures.");

        internal string WhyNotLike(int type) => typeTable == null ? "This game folder has no TYPES.DAT." : type < 512 || type >= typeTable.Loaded ? $"A type from 512 to {typeTable.Loaded - 1}." : typeTable[type].DefaultModel <= 0 ? $"Type {type} has no model." : null;

        /// <summary>Every type that is on a map, in the files or in what is not saved yet.</summary>
        /// <summary>The maps with objects that run a script, and how many, with what is not saved yet.</summary>
        public List<(int Map, int Objects)> UsersOnAllMaps(int slot)
        {
            var found = new List<(int, int)>();
            foreach (var m in maps)
            {
                var (_, nf) = OpenFiles(m.Number) ?? (null, LoadObjectFile("runtime", "nonfixed", m.Number, ObjectFileKind.Nonfixed));
                int n = nf?.Objects.Count(o => !o.Removed && Cutscenes.ScriptSlots(o).Contains(slot)) ?? 0;
                if (n > 0) found.Add((m.Number, n));
            }
            return found;
        }

        internal bool HasTexture(int number) => textureFile == null || !textureFile.Records(number).Same(TextureRecords.None);

        HashSet<int> TypesOnMaps()
        {
            var on = new HashSet<int>();
            foreach (var m in maps)
            {
                var (fx, nf) = OpenFiles(m.Number) ?? (LoadObjectFile("static", "fixed", m.Number, ObjectFileKind.Fixed), LoadObjectFile("runtime", "nonfixed", m.Number, ObjectFileKind.Nonfixed));
                foreach (var f in new[] { fx, nf }) if (f != null) foreach (var o in f.Objects) if (!o.Removed) on.Add(o.Type);
            }
            return on;
        }

        internal (OwnPiece, string) AddPiece(PieceFile file, string name, int like, string source)
        {
            OwnPiece made = null;
            bool first = file.New.Count > 0 && textureFile != null && !File.Exists(textureFile.Path + SafeFiles.Original);
            string said = MakeSetUp(() =>
            {
                made = editor.AddPiece(file, name, like, source, TypesOnMaps());
                return $"{made.Name} is type {made.Type} now, model {made.Model}{(made.Textures.Length > 0 ? $", texture{(made.Textures.Length == 1 ? "" : "s")} {string.Join(", ", made.Textures)}" : "")}.{(first ? " The first save keeps copies of the texture files, about 630 MB, and needs as much again while it writes." : "")}";
            });
            return (made, said);
        }

        internal string UpdatePiece(OwnPiece piece, PieceFile file, string source) => MakeSetUp(() => { editor.UpdatePiece(piece, file, source); return $"{piece.Name} changed, on every map."; });
        internal string RemovePiece(OwnPiece piece) => MakeSetUp(() => { editor.RemovePiece(piece, TypesOnMaps()); return $"{piece.Name} is taken out."; });

        /// <summary>The user's pieces changed: the lists of types and the ends to join have them too.</summary>
        void OnPiecesEdited()
        {
            editors[editor.MapNumber] = editor;
            ListTypes();
            RefreshTypeList();
            EndsGameOpened();
            RefreshEnds();
            pieceWindow?.ShowOwn();
            UpdateTitle();
        }

        /// <summary>A picture that is not PNG, or an interlaced one, read by what the window system has; null when it cannot.</summary>
        internal static Picture OtherPicture(byte[] bytes)
        {
            try
            {
                using var b = WriteableBitmap.Decode(new MemoryStream(bytes));
                using var f = b.Lock();
                bool blueFirst = f.Format == PixelFormat.Bgra8888;
                if (!blueFirst && f.Format != PixelFormat.Rgba8888) return null;
                int w = f.Size.Width, h = f.Size.Height;
                var px = new byte[4 * w * h];
                for (int y = 0; y < h; y++) Marshal.Copy(f.Address + y * f.RowBytes, px, 4 * w * y, 4 * w);
                bool times = b.AlphaFormat == AlphaFormat.Premul;
                for (int i = 0; i < px.Length; i += 4)
                {
                    if (blueFirst) (px[i], px[i + 2]) = (px[i + 2], px[i]);
                    if (times && px[i + 3] is > 0 and < 255) for (int k = 0; k < 3; k++) px[i + k] = (byte)Math.Min(255, px[i + k] * 255 / px[i + 3]);
                }
                return new Picture(w, h, px);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }
    }
}
