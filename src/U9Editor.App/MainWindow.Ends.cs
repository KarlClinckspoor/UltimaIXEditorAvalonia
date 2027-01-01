using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using U9.Formats.Flx;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// Joining by open ends: while the Building kit is open, each open end of a tunnel or corridor has an arrow. A click on one
    /// opens a panel with the pieces that fit; a click there puts the piece down and goes on at its next end.
    /// </summary>
    public partial class MainWindow
    {
        const string JoinStep = "join piece";
        const int CardSize = 84;

        /// <summary>The kit's pieces may also come from a named group of types.</summary>
        sealed record KitGroup(string Name) { public override string ToString() => Name; }

        PieceLibrary library;
        JoinUse joinUse;
        List<int> allPassages;
        CancellationTokenSource endsJob, cardsJob;
        EndMap endMap;
        readonly Dictionary<(int Model, int Turn, float Up), WriteableBitmap> cardPictures = new();
        /// <summary>A type seen from a side: how far round, and from how high up.</summary>
        sealed record CardPicture(int Type, int Azimuth, float Elevation) { public Image Image; }
        /// <summary>The ends joined at, the last one last: where to go on when a piece is undone.</summary>
        readonly List<(Vector3 Place, float Direction)> joinedAt = new();
        PlacedEnd endPicked;
        /// <summary>A card of the panel: what pointing at it shows and a click does.</summary>
        sealed record PanelCard(int Type, Border Card, Action Try, Action Put);
        List<PanelCard> cards = new();
        int cardShown = -1;

        bool EndsOn => KitSection.IsOpen && KitEnds.IsChecked == true && editor?.Fixed != null && View.Stage == null;

        void InitEnds()
        {
            EndArrows.View = View;
            View.Drawing += () => EndArrows.InvalidateVisual();
            KitSection.Changed += s => RefreshEnds();
            View.PointerMoved += (s, e) =>
            {
                var at = EndsOn && kitTool is KitTool.None or KitTool.Room ? EndArrows.At(e.GetPosition(View)) : null;
                if (at == EndArrows.Lit) return;
                EndArrows.Lit = at;
                EndArrows.InvalidateVisual();
                if (at != null) HoverText.Text = $"open end, {InWords(at)}{(at.Blocked ? ", something stands there" : "")}: click for the pieces that fit";
            };
            View.PointerExited += (s, e) => { EndArrows.Lit = null; if (roomStroke == null) EndArrows.Floor = null; EndArrows.InvalidateVisual(); };
            EndPanel.PointerExited += (s, e) => ShowCard(-1);
            EndPanelClose.Click += (s, e) => LeaveEnds();
        }

        internal string Called(int type) => TypeCatalog.Called(type, typeNames?[type]) is { } n ? $"{n} ({type})" : $"type {type}";
        string InWords(PlacedEnd e) => $"{e.End.Width:0} × {e.End.Height:0}, of {Called(e.Object.Type)}";

        void EndsGameOpened()
        {
            endsJob?.Cancel();
            cardsJob?.Cancel();
            CloseEndPanel();
            endsForReplace = null;
            ScatterGameOpened();
            (library, joinUse, allPassages, endMap) = (null, null, null, null);
            cardPictures.Clear();
            joinedAt.Clear();
            EndArrows.Ends = Array.Empty<PlacedEnd>();
        }

        /// <summary>
        /// Reads the pieces' ends in the background, with its own hold on the files: those of this map first, then how often the
        /// original maps make each join, then all types.
        /// </summary>
        void StartLibrary()
        {
            if (endsJob != null && !endsJob.IsCancellationRequested || game == null || typeTable == null) return;
            var job = endsJob = new CancellationTokenSource();
            var any = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string path = Directory.EnumerateFiles(game.StaticFolder, "sappear.flx", any).FirstOrDefault(), root = GroundTextures.OwnMaps(game.Root);
            if (path == null) return;
            var mine = (editor?.Fixed?.Objects.Select(o => o.Type).Distinct() ?? Enumerable.Empty<int>()).ToList();
            var table = typeTable;
            var unsaved = models?.Replaced.ToDictionary(m => m.Key, m => m.Value) ?? new();
            KitEndsText.Text = "Reading the pieces' open ends…";
            Task.Run(() =>
            {
                try
                {
                    var file = FlxArchive.Open(path);       // held for as long as the library: models are read when first asked for
                    var lib = new PieceLibrary(table, m => unsaved.TryGetValue(m, out var own) ? own : m < file.Count ? file.Read(m) : null);
                    foreach (int t in mine) { if (job.IsCancellationRequested) return; lib.EndsOf(t); }
                    Post(() => { library = lib; RefreshEnds(); });
                    var use = JoinUse.OfGame(root, lib, job.Token);
                    Post(() => { joinUse = use; if (endPicked != null) OpenEndPanel(endPicked); });
                    var passages = lib.Passages();
                    Post(() => { allPassages = passages; if (endPicked != null && KitAnyPiece.IsChecked == true) OpenEndPanel(endPicked); });
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { Post(() => KitEndsText.Text = "The pieces' ends could not be read: " + e.Message); }
            });
            void Post(Action a) => Dispatcher.UIThread.Post(() => { if (!job.IsCancellationRequested) a(); });
        }

        /// <summary>The ends of the map as it is now, and their arrows.</summary>
        void RefreshEnds()
        {
            if (!EndsOn)
            {
                CloseEndPanel();
                endMap = null;
                EndArrows.Ends = Array.Empty<PlacedEnd>();
                EndArrows.InvalidateVisual();
                return;
            }
            if (library == null) { StartLibrary(); return; }
            endMap = new EndMap(library, editor.Fixed.Objects.Concat(editor.Nonfixed?.Objects ?? Enumerable.Empty<MapObject>()), kitGhost?.Source);
            // levels lie over each other: with a build height, only the ends near it
            EndArrows.Ends = endMap.Ends.Where(e => e.Open && (KitFixedHeight is not { } h || Math.Abs(e.Place.Z - h) <= 200)).ToList();
            EndArrows.Lit = null;
            int joined = endMap.Ends.Count(e => !e.Open), blocked = endMap.Ends.Count(e => e.Blocked), open = endMap.Ends.Count(e => e.Open && !e.Blocked);
            KitEndsText.Text = endMap.Ends.Count == 0 ? "No tunnels or corridors on this map yet: place a first piece from the list." : $"{open} open (red), {blocked} at something else (grey), {joined} joined. Click an arrow for the pieces that fit.";
            EndArrows.InvalidateVisual();
        }

        /// <summary>An edit, an undo or a redo: a ghost changes nothing here.</summary>
        void EndsEdited()
        {
            if (!EndsOn || library == null || ghosting) return;
            var at = endPicked;
            if (wallPicked?.Source.Removed == true) CloseEndPanel();
            RefreshEnds();
            if (at == null && (joinedAt.Count == 0 || Find(joinedAt[^1].Place, joinedAt[^1].Direction) == null)) return;
            // the same end when it is still open; else, after an undo, the one before, also when the last piece had closed the panel
            var again = at == null ? null : Find(at.Place, at.Direction);
            while (again == null && joinedAt.Count > 0) { again = Find(joinedAt[^1].Place, joinedAt[^1].Direction); joinedAt.RemoveAt(joinedAt.Count - 1); }
            if (again != null) OpenEndPanel(again); else CloseEndPanel();
        }

        PlacedEnd Find(Vector3 place, float direction) =>
            endMap?.Ends.FirstOrDefault(e => e.Open && Vector3.Distance(e.Place, place) <= 2 && Math.Abs(KitBuilding.Wrap(e.Direction - direction)) < 1);

        bool OnEndClick(Point at)
        {
            if (!EndsOn || kitTool is not (KitTool.None or KitTool.Room) || library == null) return false;
            if (EndArrows.At(at) is not { } end)
            {
                LeaveEnds();
                if (kitTool == KitTool.None && View.Mode is ViewMode.Select or ViewMode.Move) Dispatcher.UIThread.Post(WallClicked);       // once the click has selected what it hit
                return false;
            }
            joinedAt.Clear();
            OpenEndPanel(end);
            return true;
        }

        IEnumerable<int> PieceSet() => KitAnyPiece.IsChecked == true ? allPassages ?? Enumerable.Empty<int>() : kit?.Pieces.Keys.Where(library.IsPassage) ?? Enumerable.Empty<int>();

        void OnKitEnds(object sender, RoutedEventArgs e) => RefreshEnds();
        void OnKitAnyPiece(object sender, RoutedEventArgs e) { if (endPicked != null) OpenEndPanel(endPicked); }

        /// <summary>The user is done here: an undo does not open the panel again.</summary>
        void LeaveEnds() { joinedAt.Clear(); CloseEndPanel(); }

        void CloseEndPanel()
        {
            cardsJob?.Cancel();
            ShowCard(-1);
            endPicked = null;
            wallPicked = null;
            EndArrows.Picked = null;
            cards = new();
            EndPanel.IsVisible = false;
            EndArrows.InvalidateVisual();
        }

        void OpenEndPanel(PlacedEnd end)
        {
            ShowCard(-1);
            wallPicked = null;
            endPicked = EndArrows.Picked = end;
            // what closes a loop comes first, and of that what opens nothing new
            var choices = EndMap.Choices(library, end, PieceSet(), joinUse).Select(c => (Choice: c, Closes: endMap.Closes(end, c))).OrderByDescending(c => c.Closes).ThenBy(c => c.Closes ? library.EndsOf(c.Choice.Type).Count(PieceLibrary.IsPassageEnd) : 0).ThenByDescending(c => c.Closes && c.Choice.Type == end.Object.Type).ToList();
            string from = KitAnyPiece.IsChecked == true ? "the game" : (KitSource.SelectedItem as KitGroup)?.Name ?? (KitSource.SelectedItem is MapEntry m ? $"map {m.Number}" : "the kit");
            EndPanelTitle.Text = $"{end.End.Width:0} × {end.End.Height:0}: {choices.Count} fit{(choices.Count == 1 ? "s" : "")}, from {from}";
            EndPanelNote.Text = KitAnyPiece.IsChecked == true && allPassages == null ? "All pieces are still being read…"
                : choices.Count == 0 ? "No piece of this set has an end of this size. Pick another map or group under Pieces of, or tick Any piece that fits."
                : "Point to try, click to place. Tab: another end, Esc closes.";
            EndCards.Children.Clear();
            cards = new();
            // as the map is seen: what is up on the screen is up in the picture
            float up = View.UpOnMap();
            var todo = new List<CardPicture>();
            ShowMiss(end);
            EndScroll.Offset = default;
            AddOwnParts(end);
            foreach (var (c, closes) in choices.Take(120))
            {
                int azimuth = ((int)MathF.Round(up - c.Placement.Yaw - 90) % 360 + 360) % 360;
                var picture = CardImage(new CardPicture(c.Type, azimuth, FromAbove), todo);
                var face = new Grid { Width = CardSize, Height = CardSize };
                face.Children.Add(picture);
                face.Children.Add(Marks(c, azimuth));
                bool stands = endMap.Overlap(c.Placement) > EndMap.MostOverlap;
                AddCard(c.Type, face, c.Type + (closes ? "  loop" : c.Joins > 0 ? $"  ×{c.Joins}" : ""),
                        $"{Called(c.Type)}{(c.DeadEnd ? ", a dead end" : closes ? ", closes the loop" : "")}\n{(c.Joins > 0 ? $"The original maps put it here {(c.Joins == 1 ? "once" : c.Joins + " times")}." : "The original maps do not put it here.")}",
                        stands, () => TryPiece(c), () => PutPiece(c));
            }
            AddRoomCards(end, todo);
            AddSavedParts(end);
            DrawCards(todo);
            EndPanel.IsVisible = true;
            PlaceEndPanel();
            EndArrows.InvalidateVisual();
        }

        void AddCard(int type, Control face, string text, string tip, bool stands, Action attempt, Action put)
        {
            var card = new Border
            {
                Margin = new Thickness(2), Padding = new Thickness(2), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2),
                BorderBrush = stands ? Brushes.DarkOrange : Brushes.Transparent, Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel { Children = { face, new TextBlock { Text = text, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center } } },
            };
            ToolTip.SetTip(card, tip + (stands ? "\nIt would stand in another piece." : ""));
            int number = cards.Count;
            card.PointerEntered += (s, e) => ShowCard(number);
            card.PointerPressed += (s, e) => { if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) { e.Handled = true; PlaceCard(number); } };
            cards.Add(new PanelCard(type, card, attempt, put));
            EndCards.Children.Add(card);
        }

        const float FromAbove = 89.9f;

        /// <summary>A card's picture, drawn with the others of <paramref name="todo"/> when it is not known yet.</summary>
        Image CardImage(CardPicture p, List<CardPicture> todo)
        {
            p.Image = new Image { Width = CardSize, Height = CardSize, Source = cardPictures.GetValueOrDefault((library.ModelOf(p.Type), p.Azimuth, p.Elevation)) };
            if (p.Image.Source == null) todo.Add(p);
            return p.Image;
        }

        /// <summary>The panel at the side of the view away from its arrow, all of it in sight.</summary>
        void PlaceEndPanel()
        {
            if (endPicked == null && wallPicked == null) return;
            if (endPicked == null) { DockPanelAt(View.ScreenNow() is { } g && g.Screen(MapView.OnMap(new Vector3(wallPicked.Source.MapX, wallPicked.Source.MapY, wallPicked.Source.Z + 100))) is { } w0 ? new Point(w0.X, w0.Y) : new Point(0, 0)); return; }
            if (EndArrows.PlaceOf(endPicked) is not { } at || at.X < 30 || at.Y < 30 || at.X > ViewArea.Bounds.Width - 30 || at.Y > ViewArea.Bounds.Height - 30)
            {
                // the next end is out of sight: the view goes after it
                View.LookAt(endPicked.Place.X / 128.0, endPicked.Place.Y / 128.0, View.Camera.Distance);
                View.Camera.Target.Y = MapSpace.WorldYFromObject(endPicked.Place.Z);
                View.Redraw();
                at = EndArrows.PlaceOf(endPicked) ?? new Point(ViewArea.Bounds.Width / 2, ViewArea.Bounds.Height / 2);
            }
            DockPanelAt(at);
        }

        void DockPanelAt(Point at)
        {
            EndPanel.MaxHeight = Math.Max(200, Math.Min(430, ViewArea.Bounds.Height - 20));
            EndPanel.Measure(new Size(EndPanel.Width, EndPanel.MaxHeight));
            double w = EndPanel.Width, h = EndPanel.DesiredSize.Height;
            // at the side of the view, where it covers neither the arrow nor what was just built; it stays there from piece to piece
            bool right = at.X + 120 < ViewArea.Bounds.Width - w;
            EndPanel.Margin = new Thickness(right ? Math.Max(6, ViewArea.Bounds.Width - w - 6) : 6, Math.Clamp(right ? 76 : 6, 6, Math.Max(6, ViewArea.Bounds.Height - h - 6)), 0, 0);
        }

        // ---- the pictures: from above, without the faces seen from behind, so that one looks into a tunnel

        static (Vector2 Right, Vector2 Up, float Scale, Vector3 Middle) CardView(FloorPlan plan, int azimuth)
        {
            float a = azimuth * MathF.PI / 180;
            var size = plan.Max - plan.Min;
            return (new Vector2(MathF.Cos(a), MathF.Sin(a)), new Vector2(-MathF.Sin(a), MathF.Cos(a)), CardSize * 0.80f / Math.Max(1, new Vector2(size.X, size.Y).Length()), (plan.Min + plan.Max) / 2);
        }

        /// <summary>The end that meets, as a line, and arrows at the others.</summary>
        Control Marks(EndChoice c, int azimuth)
        {
            var (right, up, scale, middle) = CardView(library.PlanOf(library.ModelOf(c.Type)), azimuth);
            return Marks(library.EndsOf(c.Type), c.Number, p =>
            {
                var v = new Vector2(p.X - middle.X, p.Y - middle.Y);
                return new Vector2(CardSize / 2f + Vector2.Dot(v, right) * scale, CardSize / 2f - Vector2.Dot(v, up) * scale);
            }, scale);
        }

        /// <param name="on">Where a place of the piece is in the picture.</param>
        static Control Marks(IReadOnlyList<PieceEnd> ends, int number, Func<Vector3, Vector2> on, float scale)
        {
            var canvas = new Canvas { Width = CardSize, Height = CardSize, IsHitTestVisible = false };
            for (int i = 0; i < ends.Count; i++)
            {
                var e = ends[i];
                var at = on(e.Place);
                float r = e.Direction * MathF.PI / 180;
                var way = Vector2.Normalize(on(e.Place + 100 * new Vector3(MathF.Cos(r), MathF.Sin(r), 0)) - at);
                var n = new Vector2(-way.Y, way.X);
                static Point P(Vector2 v) => new(v.X, v.Y);
                if (i == number)
                    canvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = P(at - n * e.Width * scale / 2), EndPoint = P(at + n * e.Width * scale / 2), Stroke = Brushes.LimeGreen, StrokeThickness = 3 });
                else
                    canvas.Children.Add(new Avalonia.Controls.Shapes.Polygon
                    {
                        Points = new[] { at + n * 2.5f - way * 3, at + n * 2.5f + way * 3, at + n * 6 + way * 3, at + way * 10, at - n * 6 + way * 3, at - n * 2.5f + way * 3, at - n * 2.5f - way * 3 }.Select(P).ToList(),
                        Fill = Brushes.Red, Stroke = Brushes.White, StrokeThickness = 0.7,
                    });
            }
            return canvas;
        }

        void DrawCards(List<CardPicture> todo)
        {
            cardsJob?.Cancel();
            if (todo.Count == 0 || game == null) return;
            var job = cardsJob = new CancellationTokenSource();
            var any = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string models = Directory.EnumerateFiles(game.StaticFolder, "sappear.flx", any).FirstOrDefault(), pictures = Directory.EnumerateFiles(game.StaticFolder, "bitmap16.flx", any).FirstOrDefault();
            if (models == null) return;
            var lib = library;
            Task.Run(() =>
            {
                try
                {
                    using var sap = FlxArchive.Open(models);
                    using var bmp = pictures != null ? FlxArchive.Open(pictures) : null;
                    var textures = new Dictionary<(int, int), U9.Formats.Bitmaps.BitmapFrame>();
                    foreach (var c in todo)
                    {
                        if (job.IsCancellationRequested) return;
                        int model = lib.ModelOf(c.Type);
                        var plan = lib.PlanOf(model);
                        float zoom = c.Elevation < FromAbove ? 0 : CardView(plan, c.Azimuth).Scale * Vector3.Distance(plan.Min, plan.Max) / (CardSize * 0.95f);
                        var px = ModelThumbnail.Render(model < sap.Count ? sap.Read(model) : null, b => bmp != null && b < bmp.Count ? bmp.Read(b) : null, CardSize, textures,
                                                       c.Azimuth, c.Elevation, zoom: zoom, box: zoom > 0 ? (plan.Min, plan.Max) : null, fronts: true);
                        if (px == null) continue;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (!cardPictures.TryGetValue((model, c.Azimuth, c.Elevation), out var b)) cardPictures[(model, c.Azimuth, c.Elevation)] = b = ToBitmap(px, CardSize);
                            c.Image.Source = b;
                        });
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException) { }
            });
        }

        // ---- trying and placing

        bool ghosting;

        /// <summary>Puts the piece of a card into the map to look at, or takes it out (-1).</summary>
        void ShowCard(int number)
        {
            if (number == cardShown) return;
            if (cardShown >= 0 && cardShown < cards.Count) cards[cardShown].Card.Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128));
            cardShown = number;
            ghosting = true;
            try
            {
                DropKitGhost();
                DropRoomGhost();
                EndArrows.Box = null;
                if (number >= 0 && number < cards.Count)
                {
                    cards[number].Card.Background = new SolidColorBrush(Color.FromArgb(120, 255, 226, 70));
                    cards[number].Try();
                }
            }
            finally { ghosting = false; }
            EndArrows.InvalidateVisual();
        }

        void TryPiece(EndChoice c)
        {
            Edit(() => View.KitIgnore = kitGhost = editor.PlacePiece(c.Placement, GhostStep));
            var plan = library.PlanOf(library.ModelOf(c.Type));
            Vector3 Corner(float x, float y, float z) => c.Placement.Position + KitCatalog.ToMap(new Vector3(x, y, z), c.Placement.Yaw);
            EndArrows.Box = new[] { plan.Min.Z, plan.Max.Z }.SelectMany(z => new[] { Corner(plan.Min.X, plan.Min.Y, z), Corner(plan.Max.X, plan.Min.Y, z), Corner(plan.Max.X, plan.Max.Y, z), Corner(plan.Min.X, plan.Max.Y, z) }).ToArray();
            EndArrows.BoxStands = endMap != null && endMap.Overlap(c.Placement) > EndMap.MostOverlap;
            HoverText.Text = $"{Called(c.Type)}{(EndArrows.BoxStands ? " stands in another piece" : "")}";
        }

        void PlaceCard(int number)
        {
            if (number < 0 || number >= cards.Count) return;
            var put = cards[number].Put;
            ShowCard(-1);
            put();
        }

        void PutPiece(EndChoice c)
        {
            if (endPicked is not { } at) return;
            CloseEndPanel();
            SceneObject made = null;
            ghosting = true;            // the ends are read once, below
            try { Edit(() => made = editor.PlacePiece(c.Placement, JoinStep)); }
            finally { ghosting = false; }
            if (made == null) return;
            joinedAt.Add((at.Place, at.Direction));
            View.SelectObject(made);
            UsedType(c.Type);
            string opened = FitDoorways();
            RefreshEnds();
            UpdateTitle();
            string said = $"Placed {Called(c.Type)}";
            var mine = endMap.Ends.Where(e => e.Object == made.Source).ToList();
            if (opened != null) said += ". " + opened;
            else if (mine.Count(e => !e.Open) > 1) said += ": the loop is closed.";
            else if (mine.Select(e => endMap.AlmostMet(e)).FirstOrDefault(m => m != null) is { } miss)
            {
                said += FormattableString.Invariant($": an end misses another by {Math.Abs(miss.Miss.X):0} across, {Math.Abs(miss.Miss.Y):0} along the map and {Math.Abs(miss.Miss.Z):0} in height.");
            }
            if (endMap.NextOf(made.Source, at.Direction) is { Blocked: false } next) OpenEndPanel(next);
            else said += said.EndsWith('.') ? "" : mine.Count == 1 ? ", a dead end." : ". It has no other open end.";
            if (!said.EndsWith('.')) said += ".";
            said += " Ctrl+Z takes it back.";
            StatusText.Text = said;
        }

        /// <summary>Keys while the panel is open; true when handled.</summary>
        bool EndKey(Key key)
        {
            if (!EndPanel.IsVisible) return false;
            switch (key)
            {
                case Key.Escape: LeaveEnds(); return true;
                case Key.Enter when cardShown >= 0: PlaceCard(cardShown); return true;
                case Key.Tab when cards.Count > 0:
                    // the same piece by its next end; a piece with one way only: the next card
                    int from = Math.Max(cardShown, 0), type = cards[from].Type;
                    var same = Enumerable.Range(0, cards.Count).Where(i => cards[i].Type == type).ToList();
                    int to = cardShown < 0 ? 0 : same.Count > 1 ? same[(same.IndexOf(from) + 1) % same.Count] : (from + 1) % cards.Count;
                    ShowCard(to);
                    cards[to].Card.BringIntoView();
                    return true;
            }
            return false;
        }
    }
}
