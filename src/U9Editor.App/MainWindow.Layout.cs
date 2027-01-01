using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace U9Editor.App
{
    /// <summary>Where a section is, as the settings keep it.</summary>
    public sealed class SectionPlace
    {
        public string Name { get; set; }
        /// <summary>Left, Right, Bottom, Loose or Closed.</summary>
        public string At { get; set; }
        public bool Folded { get; set; }
        public double Height { get; set; }
        /// <summary>A loose window's place on the screen and its size.</summary>
        public int X { get; set; }
        public int Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    /// <summary>The arrangement of the main window: its sections in their order, and the docks' sizes.</summary>
    public sealed class WindowLayout
    {
        public List<SectionPlace> Sections { get; set; } = new();
        public double Left { get; set; } = 300;
        public double Right { get; set; } = 380;
        public double Bottom { get; set; } = 260;
    }

    // The sections at the window's edges: moving them by their headers, windows of their own, the Window menu, and the settings.
    public partial class MainWindow
    {
        /// <summary>All sections in the order they come in; the open ones at first.</summary>
        Section[] sections;
        Section[] openAtFirst;
        SectionDock leftDock, rightDock, bottomDock;
        readonly Dictionary<Section, Window> looseWindows = new();
        readonly Dictionary<Section, MenuItem> sectionItems = new();
        /// <summary>Where a closed or loose section was docked, to put it back there.</summary>
        readonly Dictionary<Section, SectionDock> homes = new();
        bool arranging, leaving;

        /// <summary>The names the tabs had, for --tab.</summary>
        static readonly Dictionary<string, string> TabNames = new(StringComparer.OrdinalIgnoreCase) { ["Links"] = "Map links", ["Kit"] = "Building kit", ["Contents"] = "Properties", ["Characters"] = "Characters here" };

        void InitLayout()
        {
            sections = new[] { ObjectSection, PropertiesSection, InsideSection, TypeSection, PlaceSection, KitSection, PrefabSection, TerrainSection, ScatterSection, HighwaySection,
                ScenesSection, FindSection, LinksSection, PeopleSection };
            openAtFirst = new[] { ObjectSection, PropertiesSection, InsideSection };
            leftDock = new SectionDock(Dock.Left, 300);
            rightDock = new SectionDock(Dock.Right, 380);
            bottomDock = new SectionDock(Dock.Bottom, 260);
            LeftEdge.Child = leftDock;
            RightEdge.Child = rightDock;
            BottomEdge.Child = bottomDock;
            foreach (var d in new[] { leftDock, rightDock, bottomDock }) d.Resized += KeepLayout;
            int place = 0;
            foreach (var s in sections)
            {
                SectionStore.Children.Remove(s);
                homes[s] = rightDock;
                s.Changed += x =>
                {
                    if (arranging) return;
                    TickSections();
                    KeepLayout();
                };
                s.LooseAsked += x => { if (x.Host is Window) PutBack(x); else { x.SetFolded(false); Loosen(x, null); } };
                s.CloseAsked += CloseSection;
                s.DragStarted += OnSectionDragStart;
                s.Dragged += OnSectionDragged;
                s.DragCancelled += x => ShowDrop(null);
                var item = new MenuItem { Header = s.Title.Replace("_", "__"), ToggleType = MenuItemToggleType.CheckBox };
                // after the menu has closed and given the focus back: a change of focus before that and it misses the next Alt
                item.Click += (o, e) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (s.Host != null && item.IsChecked != true) CloseSection(s); else ShowSection(s); });
                sectionItems[s] = item;
                WindowMenu.Items.Insert(place++, item);
            }
            Arrange(settings.Layout);
            // the keys belong to the view from the start, not to the first field of a section
            Opened += (o, e) => View.Focus();
        }

        /// <summary>Puts every section where the layout says; null for the layout the editor comes with. Loose ones wait for the window.</summary>
        void Arrange(WindowLayout layout)
        {
            arranging = true;
            foreach (var s in sections) Detach(s);
            layout ??= new WindowLayout();
            leftDock.Extent = layout.Left;
            rightDock.Extent = layout.Right;
            bottomDock.Extent = layout.Bottom;
            var places = layout.Sections ?? new List<SectionPlace>();
            // a section the settings do not know, from a newer editor, goes to the end
            foreach (var s in places.Select(p => sections.FirstOrDefault(s => s.Title == p.Name)).Where(s => s != null).Concat(sections).Distinct().ToList())
            {
                var p = places.FirstOrDefault(p => p.Name == s.Title);
                s.Wanted = p != null && p.Height is > 0 and < 3000 ? p.Height : 0;
                s.SetFolded(p?.Folded ?? !openAtFirst.Contains(s));
                switch (p?.At)
                {
                    case "Closed": break;
                    case "Loose": if (IsVisible) Loosen(s, p); else Opened += (o, e) => { if (s.Host == null) { arranging = true; Loosen(s, p); arranging = false; TickSections(); } }; break;
                    case "Left": Put(s, leftDock); break;
                    case "Bottom": Put(s, bottomDock); break;
                    default: Put(s, rightDock); break;
                }
            }
            arranging = false;
            TickSections();
            foreach (var s in sections) s.Tell();
        }

        void Put(Section s, SectionDock dock, int at = int.MaxValue)
        {
            Detach(s);
            homes[s] = dock;
            dock.Insert(at, s);
        }

        void Detach(Section s)
        {
            if (s.Host is SectionDock d) d.Take(s);
            else if (looseWindows.Remove(s, out var w)) { Empty(w); s.Host = null; w.Close(); }
        }

        /// <summary>Lets go of the section in a window of its own, so it can go elsewhere.</summary>
        static void Empty(Window w) { if (w.Content is Panel { Children: [Border b, ..] }) b.Child = null; }

        void PutBack(Section s) { Put(s, homes[s]); s.Tell(); homes[s].Reveal(s); }

        void CloseSection(Section s)
        {
            Detach(s);
            s.Tell();
            View.Focus();
        }

        /// <summary>A window of its own: where the settings say, or beside the mouse, or over the view.</summary>
        void Loosen(Section s, SectionPlace p, PixelPoint? at = null)
        {
            double width = p is { W: > 0 } ? p.W : Math.Max(300, Math.Min(480, s.Bounds.Width > 0 && s.Host is SectionDock { Sideways: false } ? s.Bounds.Width : 380));
            double height = p is { H: > 0 } ? p.H : s.Fill ? Math.Max(s.Least + 60, 420) : double.NaN;
            Detach(s);
            var pos = p != null ? new PixelPoint(p.X, p.Y) : at ?? View.PointToScreen(new Point(40, 40));
            // on a screen that is not there any more it could never be reached
            if (Screens.All.Count > 0 && !Screens.All.Any(z => z.WorkingArea.Contains(pos + new PixelVector(40, 10)))) pos = View.PointToScreen(new Point(40, 40));
            var w = new Window
            {
                Title = s.Title, Width = width, MinWidth = 260, MinHeight = 60, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Position = pos,
                WindowDecorations = WindowDecorations.None, RequestedThemeVariant = RequestedThemeVariant,
            };
            // its own header moves it, so it needs no title bar: a frame, and a corner to change the size
            var corner = new Border
            {
                Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.BottomRightCorner),
                Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M12,3 L3,12 M12,7 L7,12"), Stroke = Brushes.Gray, StrokeThickness = 1.2 },
            };
            corner.PointerPressed += (o, e) => { w.SizeToContent = SizeToContent.Manual; w.BeginResizeDrag(WindowEdge.SouthEast, e); };
            var frame = new Border { Child = s, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
            frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Frame"));
            w.Content = new Panel { Children = { frame, corner } };
            if (double.IsNaN(height)) { w.SizeToContent = SizeToContent.Height; w.MaxHeight = 900; } else w.Height = height;
            s.Host = w;
            s.ShowBody();
            looseWindows[s] = w;
            w.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            w.AddHandler(KeyUpEvent, (o, e) => View.CameraKeyUp(e), RoutingStrategies.Tunnel);
            w.PositionChanged += (o, e) => KeepLayout();
            w.SizeChanged += (o, e) => KeepLayout();
            w.Closing += (o, e) =>
            {
                // closed from outside, by the desktop: as its own cross would
                if (leaving || e.CloseReason is WindowCloseReason.OwnerWindowClosing or WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown || !looseWindows.Remove(s)) return;
                Empty(w);
                s.Host = null;
                s.Tell();
            };
            w.Show(this);
            s.Tell();
        }

        /// <summary>Opens a section where it was last, folding other long ones in its dock when there is no room for all.</summary>
        void ShowSection(Section s)
        {
            if (s.Host == null) Put(s, homes[s]);
            s.SetFolded(false);
            if (s.Host is Window w) w.Activate();
            if (s.Host is SectionDock { Sideways: false } d)
            {
                bool Long(Section x) => x.Fill || x == TerrainSection || x == PrefabSection;
                double Need(Section x) => x.Folded ? 26 : x.Fill ? Math.Max(x.Least, x.Wanted) : Math.Max(26, x.DesiredSize.Height);
                if (d.Room > 0 && Long(s))
                    foreach (var x in d.Sections.Where(x => x != s && !x.Folded && Long(x)).OrderBy(x => x.Opened).ToList())
                    {
                        if (d.Sections.Sum(Need) <= d.Room) break;
                        x.SetFolded(true);
                    }
                d.Reveal(s);
            }
            else if (s.Host is SectionDock b) b.Reveal(s);
            s.Tell();
        }

        bool ShowSection(string name)
        {
            if (TabNames.TryGetValue(name, out var now)) name = now;
            if (sections.FirstOrDefault(s => s.Title.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } found) return false;
            ShowSection(found);
            return true;
        }

        void TickSections() { foreach (var (s, item) in sectionItems) item.IsChecked = s.Host != null; }

        // ---- dragging a header ----

        PixelPoint grabbed, windowWas;

        void OnSectionDragStart(Section s)
        {
            if (s.Host is not Window w) return;
            windowWas = w.Position;
            grabbed = default;
        }

        void OnSectionDragged(Section s, PixelPoint at, bool done)
        {
            if (s.Host is Window w)
            {
                if (grabbed == default) grabbed = at;
                w.Position = windowWas + (at - grabbed);
            }
            var drop = DropAt(this.PointToClient(at));
            ShowDrop(done ? null : drop);
            if (!done) return;
            if (drop is { } d)
            {
                int index = d.Index;
                if (s.Host == d.Dock)
                {
                    int now = d.Dock.Sections.ToList().IndexOf(s);
                    if (index == now || index == now + 1) return;
                    if (index > now) index--;
                }
                bool other = s.Host != d.Dock;
                Put(s, d.Dock, index);
                if (other) s.SetFolded(false);
                s.Tell();
            }
            else if (s.Host is SectionDock) { s.SetFolded(false); Loosen(s, null, at - new PixelVector(60, 12)); }
            else KeepLayout();
        }

        /// <summary>The dock and place under a point of the window, with the mark to draw there; null over the view and outside.</summary>
        (SectionDock Dock, int Index, Rect Mark)? DropAt(Point p)
        {
            const double Near = 56;
            if (!new Rect(Bounds.Size).Contains(p) || ViewArea.TranslatePoint(default, this) is not { } v) return null;
            var view = new Rect(v, ViewArea.Bounds.Size);
            foreach (var d in new[] { rightDock, leftDock, bottomDock })
            {
                if (d.IsVisible && d.TranslatePoint(default, this) is { } o && new Rect(o, d.Bounds.Size).Contains(p))
                {
                    var (index, line) = d.PlaceAt(p - o);
                    return (d, index, line.Translate(o));
                }
                if (d.IsVisible || !view.Contains(p)) continue;
                var strip = d.Side switch
                {
                    Dock.Left => new Rect(view.X, view.Y, Near, view.Height),
                    Dock.Right => new Rect(view.Right - Near, view.Y, Near, view.Height),
                    _ => new Rect(view.X, view.Bottom - Near, view.Width, Near),
                };
                if (strip.Contains(p)) return (d, 0, strip);
            }
            return null;
        }

        void ShowDrop((SectionDock Dock, int Index, Rect Mark)? drop)
        {
            DropMark.IsVisible = drop != null;
            if (drop is not { } d) return;
            Canvas.SetLeft(DropMark, d.Mark.X);
            Canvas.SetTop(DropMark, d.Mark.Y);
            DropMark.Width = d.Mark.Width;
            DropMark.Height = d.Mark.Height;
        }

        // ---- the Window menu and the settings ----

        void OnDockAll(object sender, RoutedEventArgs e) { foreach (var s in looseWindows.Keys.ToList()) PutBack(s); }

        void OnLayoutReset(object sender, RoutedEventArgs e)
        {
            Arrange(null);
            foreach (var s in sections) homes[s] = rightDock;
            KeepLayout();
            StatusText.Text = "The sections are where they were at first.";
        }

        /// <summary>Notes the arrangement in the settings; they are written when the editor closes, and with every other setting.</summary>
        void KeepLayout()
        {
            if (arranging || leaving || Program.TabAtStart != null) return;
            var l = new WindowLayout { Left = leftDock.Extent, Right = rightDock.Extent, Bottom = bottomDock.Extent };
            SectionPlace Of(Section s, string at) => new() { Name = s.Title, At = at, Folded = s.Folded, Height = s.Wanted };
            foreach (var (d, name) in new[] { (leftDock, "Left"), (rightDock, "Right"), (bottomDock, "Bottom") }) l.Sections.AddRange(d.Sections.Select(s => Of(s, name)));
            foreach (var (s, w) in looseWindows)
            {
                var p = Of(s, "Loose");
                (p.X, p.Y, p.W, p.H) = (w.Position.X, w.Position.Y, w.Bounds.Width, s.Folded ? 0 : w.Bounds.Height);
                l.Sections.Add(p);
            }
            l.Sections.AddRange(sections.Where(s => s.Host == null).Select(s => Of(s, "Closed")));
            settings.Layout = l;
        }

        /// <summary>The section a control is in; null elsewhere.</summary>
        static Section SectionOf(object source) => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Section>().FirstOrDefault();
    }
}
