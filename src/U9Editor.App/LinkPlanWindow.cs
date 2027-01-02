using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>The maps as boxes and the ways between them as lines. A click picks a box, a double-click opens its map.</summary>
    sealed class LinkPicture : Control
    {
        const double Wide = 148, High = 24, StepX = 196, StepY = 31, Edge = 16;
        LinkPlan plan;
        Func<int, string> name = n => n.ToString(CultureInfo.InvariantCulture);
        int open = -1, left;

        public int Picked { get; private set; } = -1;
        public event Action<int> Chosen, Opened;

        public void Show(LinkPlan p, Func<int, string> names, int openMap, int picked)
        {
            (plan, name, open, Picked) = (p, names, openMap, picked);
            left = p.Boxes.Count == 0 ? 0 : p.Boxes.Min(b => b.Column);
            Width = p.Boxes.Count == 0 ? 0 : (p.Boxes.Max(b => b.Column) - left) * StepX + Wide + 2 * Edge;
            Height = p.Boxes.Count == 0 ? 0 : p.Boxes.Max(b => b.Row) * StepY + High + 2 * Edge;
            InvalidateMeasure();
            InvalidateVisual();
        }

        public Rect At(PlanBox b) => new(Edge + (b.Column - left) * StepX, Edge + b.Row * StepY, Wide, High);

        PlanBox Under(Point p) => plan?.Boxes.FirstOrDefault(b => At(b).Contains(p));

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            int map = Under(e.GetPosition(this))?.Map ?? -1;
            if (e.ClickCount == 2 && map >= 0) { Opened?.Invoke(map); return; }
            Picked = map;
            InvalidateVisual();
            Chosen?.Invoke(map);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Cursor = Under(e.GetPosition(this)) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        }

        IBrush Of(string key, IBrush otherwise) => this.TryFindResource(key, ActualThemeVariant, out object o) && o is IBrush b ? b : otherwise;

        public override void Render(DrawingContext d)
        {
            d.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));          // takes clicks beside the boxes
            if (plan == null) return;
            IBrush text = Of("Text", Brushes.Gray), panel = Of("Panel", Brushes.White), frame = Of("Frame", Brushes.Gray);
            IBrush there = new SolidColorBrush(Color.FromRgb(0x2b, 0x7c, 0xd3)), bad = new SolidColorBrush(Color.FromRgb(0xd0, 0x4a, 0x3a));
            var boxes = plan.Boxes.ToDictionary(b => b.Map);
            bool Mine(PlanLine l) => l.A == Picked || l.B == Picked;
            foreach (var l in plan.Lines.OrderBy(Mine))
            {
                Rect a = At(boxes[l.A]), b = At(boxes[l.B]);
                int side = boxes[l.B].Column > boxes[l.A].Column ? 1 : boxes[l.B].Column < boxes[l.A].Column ? -1 : 0;
                // within a column the line goes out to the side away from the middle and back
                int outTo = side != 0 ? side : boxes[l.A].Column < 0 ? -1 : 1, inFrom = side != 0 ? -side : outTo;
                Point p = new(outTo > 0 ? a.Right : a.Left, a.Center.Y), q = new(inFrom > 0 ? b.Right : b.Left, b.Center.Y);
                double bend = side != 0 ? Math.Abs(q.X - p.X) / 2 : 34;
                var shape = new StreamGeometry();
                using (var g = shape.Open())
                {
                    g.BeginFigure(p, false);
                    g.CubicBezierTo(new(p.X + outTo * bend, p.Y), new(q.X + inFrom * bend, q.Y), q);
                    g.EndFigure(false);
                }
                var ink = l.Broken ? bad : Mine(l) ? there : text;
                using (d.PushOpacity(Mine(l) ? 1 : Picked >= 0 ? 0.15 : 0.45))
                {
                    d.DrawGeometry(null, new Pen(ink, Mine(l) ? 2 : 1.2, l.Broken ? DashStyle.Dash : null), shape);
                    if (l.There) Arrow(d, ink, q, -inFrom);
                    if (l.Back) Arrow(d, ink, p, -outTo);
                }
            }
            foreach (var b in plan.Boxes)
            {
                var r = At(b);
                bool near = Picked < 0 || b.Map == Picked || plan.Lines.Any(l => Mine(l) && (l.A == b.Map || l.B == b.Map));
                using (d.PushOpacity(near ? 1 : 0.5))
                {
                    d.DrawRectangle(panel, new Pen(b.Map == Picked ? there : frame, b.Map == Picked ? 2 : 1), r, 4, 4);
                    var t = new FormattedText(name(b.Map), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, b.Map == open ? FontWeight.Bold : FontWeight.Normal), 12, text)
                    { MaxTextWidth = Wide - 12, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                    d.DrawText(t, new Point(r.X + 7, r.Center.Y - t.Height / 2));
                }
            }
        }

        static void Arrow(DrawingContext d, IBrush ink, Point tip, int way)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(tip, true);
                c.LineTo(new(tip.X - way * 8, tip.Y - 4));
                c.LineTo(new(tip.X - way * 8, tip.Y + 4));
                c.EndFigure(true);
            }
            d.DrawGeometry(ink, null, g);
        }
    }

    /// <summary>Map > All map links: which map leads where, and every single way of the map picked.</summary>
    public sealed class LinkPlanWindow : Window
    {
        /// <summary>A way in the list, seen from the map picked.</summary>
        sealed record Row(MapLink Link, string Head, string Text);

        readonly MainWindow main;
        readonly LinkPicture picture = new();
        readonly ScrollViewer scroll;
        readonly ListBox ways = new() { FontSize = 12 };
        readonly CheckBox all = new() { FontSize = 12 };
        readonly TextBlock head = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, said = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        readonly Button from = new() { Content = "Go to its start", IsEnabled = false }, to = new() { Content = "Go to its end", IsEnabled = false }, again = new() { Content = "Read again" };
        List<MapLink> links = new();
        IReadOnlyList<int> leftOut = Array.Empty<int>();
        bool shown;
        int drawnFor = -1;

        public LinkPlanWindow(MainWindow main)
        {
            this.main = main;
            Title = "All map links";
            Width = 1240; Height = 740; MinWidth = 640; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "All map links in one picture");
            ways.ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? new TextBlock() : new StackPanel
            {
                Children = { new TextBlock { Text = r.Head, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap } },
            });
            ScrollViewer.SetHorizontalScrollBarVisibility(ways, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            ways.SelectionChanged += (_, _) => { from.IsEnabled = ways.SelectedItem is Row; to.IsEnabled = ways.SelectedItem is Row { Link.Resolved: true }; };
            ways.DoubleTapped += (_, _) => Go(false);
            from.Click += (_, _) => Go(false);
            to.Click += (_, _) => Go(true);
            again.Click += async (_, _) => await Look();
            all.IsCheckedChanged += (_, _) => Draw();
            picture.Chosen += _ => ShowWays();
            picture.Opened += m => main.OpenMap(m);
            scroll = new ScrollViewer { Content = picture, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { again, all, said } };
            DockPanel.SetDock(again, Dock.Right);
            DockPanel.SetDock(all, Dock.Right);
            all.Margin = new Thickness(0, 0, 12, 0);
            var foot = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), ItemSpacing = 8, LineSpacing = 6, Children = { from, to } };
            var side = new DockPanel { Width = 300, Margin = new Thickness(12, 0, 0, 0), Children = { head, foot, ways } };
            head.Margin = new Thickness(0, 0, 0, 6);
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(side, Dock.Right);
            Content = new DockPanel { Margin = new Thickness(14), Children = { top, side, scroll } };
            ShowWays();
            Activated += (_, _) => { if (links.Count > 0 && drawnFor != main.OpenMapNumber) Draw(); };
        }

        public async Task Look()
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            said.Text = "Reading all maps…";
            try { links = await main.FindAllLinks(); Draw(); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "Not read: " + ex.Message; }
            finally { again.IsEnabled = true; }
        }

        void Draw()
        {
            int open = drawnFor = main.OpenMapNumber;
            var plan = LinkPlan.Of(links, new[] { open, main.StartMapNumber }, all.IsChecked == true);
            leftOut = plan.LeftOut;
            if (plan.LeftOut.Count > 0 || all.IsChecked != true) all.Content = $"Also maps no way leads to ({plan.LeftOut.Count})";
            all.IsVisible = plan.LeftOut.Count > 0 || all.IsChecked == true;
            picture.Show(plan, main.MapInWords, open, plan.Boxes.Any(b => b.Map == picture.Picked) ? picture.Picked : -1);
            said.Text = plan.Boxes.Count == 0 ? "No map leads to another." : $"{plan.Boxes.Count} maps, {plan.Lines.Sum(l => l.Links.Count)} ways between them. Arrows show the direction, red a way that arrives nowhere.";
            ShowWays();
            if (!shown && plan.Boxes.FirstOrDefault(b => b.Map == open) is { } here)
            {
                shown = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => picture.BringIntoView(picture.At(here).Inflate(new Thickness(220, 60))), Avalonia.Threading.DispatcherPriority.Background);
            }
        }

        void ShowWays()
        {
            int map = picture.Picked;
            static string Spot(MapObject o) => FormattableString.Invariant($"({o.PointX:0.#}, {o.PointRow:0.#})");
            static string Lands(MapLink l) => l.Resolved ? "arrives at " + Spot(l.Arrival.Object) : $"arrives nowhere: no arrival has link number {l.DestinationLink}";
            head.Text = map < 0 ? "Click a map to see its ways in and out. Double-click opens it." : main.MapInWords(map);
            ways.ItemsSource = map < 0 ? null
                : links.Where(l => l.SourceMap == map && l.DestinationMap != map).OrderBy(l => l.DestinationMap).Select(l => new Row(l, $"Out to {main.MapInWords(l.DestinationMap)}", $"from {Spot(l.Zone)}, {Lands(l)}"))
                .Concat(links.Where(l => l.DestinationMap == map && l.SourceMap != map && !leftOut.Contains(l.SourceMap)).OrderBy(l => l.SourceMap).Select(l => new Row(l, $"In from {main.MapInWords(l.SourceMap)}", $"from {Spot(l.Zone)}, {Lands(l)}")))
                .Concat(links.Where(l => l.SourceMap == map && l.DestinationMap == map).Select(l => new Row(l, "Within the map", $"from {Spot(l.Zone)}, {Lands(l)}"))).ToList();
        }

        void Go(bool arrival)
        {
            if (ways.SelectedItem is Row r && (!arrival || r.Link.Resolved)) main.GoToWay(r.Link, arrival);
        }
    }

    public partial class MainWindow
    {
        LinkPlanWindow linkPlanWindow;

        async void OnAllLinks(object sender, RoutedEventArgs e)
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            if (linkPlanWindow == null)
            {
                linkPlanWindow = new LinkPlanWindow(this);
                linkPlanWindow.Closed += (_, _) => linkPlanWindow = null;
                PassKeys(linkPlanWindow);
                linkPlanWindow.Show(this);
            }
            else linkPlanWindow.Activate();
            await linkPlanWindow.Look();
        }

        internal int OpenMapNumber => current?.Number ?? -1;
        internal int StartMapNumber => NewGameStart.Of(game.Root)?.Place.Map ?? -1;

        /// <summary>The links of all maps as the editor has them now. It reads copies, so that work can go on meanwhile.</summary>
        internal Task<List<MapLink>> FindAllLinks()
        {
            var live = OpenEditors.Where(x => x is { HasChanges: true, Nonfixed: not null }).ToDictionary(x => x.MapNumber, x => x.Nonfixed.ToBytes());
            var (g, scripts) = (game, triggerScripts?.Copy());
            return Task.Run(() =>
            {
                if (scripts == null) return new List<MapLink>();
                var objects = live.ToDictionary(l => l.Key, l => ObjectMap.Read(l.Value, ObjectFileKind.Nonfixed));
                var (now, _) = ProblemCheck.Read(g, (n, k) => k == ObjectFileKind.Nonfixed ? objects.GetValueOrDefault(n) : null, scripts);
                var links = new MapLinks(scripts, n => now.Objects(n, ObjectFileKind.Nonfixed));
                return now.Maps.SelectMany(m => links.From(m.Number)).ToList();
            });
        }

        internal void OpenMap(int map)
        {
            if (maps?.FirstOrDefault(m => m.Number == map) is { } m) { MapBox.SelectedItem = m; Activate(); }
            else StatusText.Text = $"Map {map} has no terrain to show.";
        }

        internal void GoToWay(MapLink l, bool arrival)
        {
            var (map, o) = arrival ? (l.DestinationMap, l.Arrival.Object) : (l.SourceMap, l.Zone);
            GoTo(map, (float)o.PointX, (float)o.PointRow, null);
            if (current?.Number == map && editor?.Objects.All.FirstOrDefault(x => !x.Source.Removed && x.Kind == ObjectFileKind.Nonfixed && x.Source.Type == o.Type && x.Source.MapX == o.MapX && x.Source.MapY == o.MapY && x.Source.Z == o.Z) is { } there)
                View.SelectObject(there);
            Activate();
        }
    }
}
