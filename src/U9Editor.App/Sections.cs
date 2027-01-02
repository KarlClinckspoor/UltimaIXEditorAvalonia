using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace U9Editor.App
{
    /// <summary>
    /// A part of the main window with a header: it folds, moves between the docks at the window's edges and can stand in a
    /// window of its own. Its one child in the markup is what it holds. <see cref="MainWindow"/>'s layout part moves it about.
    /// </summary>
    public sealed class Section : DockPanel
    {
        readonly Border header;
        readonly TextBlock arrow = new() { Width = 14, VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
        readonly TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, FontSize = 13 };
        readonly Button loose;
        readonly Border grip = new() { Height = 5, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth), IsVisible = false };
        bool folded;
        Point? pressedAt;
        bool dragging;
        double gripStart, heightStart;

        /// <summary>The name in the header; the layout is kept by it.</summary>
        public string Title { get => title.Text; set => title.Text = value; }
        /// <summary>Whether it takes the height that is left, as lists do; otherwise it is as high as what it holds.</summary>
        public bool Fill { get; set; }
        /// <summary>The least height of what a filling section holds.</summary>
        public double Least
        {
            get => least;
            set
            {
                if (least == value) return;
                least = value;
                (Parent as Layoutable)?.InvalidateMeasure();
            }
        }
        double least = 220;
        /// <summary>The height the user gave a filling section; 0 for what is left.</summary>
        public double Wanted { get; set; }
        /// <summary>When it was last opened, for which ones to fold when there is no room.</summary>
        public long Opened { get; private set; }

        /// <summary>The dock it is in, a window of its own, or null while it is closed.</summary>
        public object Host { get; set; }
        /// <summary>In sight: neither closed nor folded.</summary>
        public bool IsOpen => Host != null && !folded;

        static long clock;

        /// <summary>It was opened, folded, closed or given another height.</summary>
        public event Action<Section> Changed;
        public event Action<Section> LooseAsked, CloseAsked;
        /// <summary>The header is dragged: where the mouse is on the screen, and whether it was let go.</summary>
        public event Action<Section, PixelPoint, bool> Dragged;
        public event Action<Section> DragStarted, DragCancelled;

        public Section()
        {
            Button Small(string path, string tip, Action act)
            {
                var b = new Button
                {
                    Padding = new Thickness(4, 3), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Focusable = false,
                    Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), StrokeThickness = 1.2, Width = 11, Height = 11, [!Avalonia.Controls.Shapes.Shape.StrokeProperty] = title[!TextBlock.ForegroundProperty] },
                };
                ToolTip.SetTip(b, tip);
                b.Click += (s, e) => act();
                return b;
            }
            loose = Small("M1,4 L7,4 L7,10 L1,10 Z M4,4 L4,1 L10,1 L10,7 L7,7", "Takes it out into a window of its own, or puts it back", () => LooseAsked?.Invoke(this));
            var close = Small("M1.5,1.5 L9.5,9.5 M9.5,1.5 L1.5,9.5", "Closes it. The Window menu brings it back.", () => CloseAsked?.Invoke(this));
            var row = new DockPanel();
            SetDock(close, Dock.Right);
            SetDock(loose, Dock.Right);
            row.Children.Add(close);
            row.Children.Add(loose);
            row.Children.Add(arrow);
            row.Children.Add(title);
            header = new Border { Child = row, Classes = { "section" }, Padding = new Thickness(6, 1, 2, 1), MinHeight = 23, Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(header, "Click to fold or unfold; drag to move it to another place or edge");
            ToolTip.SetShowDelay(header, 1200);
            SetDock(header, Dock.Top);
            SetDock(grip, Dock.Bottom);
            Children.Add(header);
            Children.Add(grip);
            ShowArrow();

            header.PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
                pressedAt = e.GetPosition(header);
                e.Pointer.Capture(header);
                e.Handled = true;
            };
            header.PointerMoved += (s, e) =>
            {
                if (pressedAt is not { } from) return;
                var at = e.GetPosition(header);
                if (!dragging && Math.Abs(at.X - from.X) + Math.Abs(at.Y - from.Y) < 8) return;
                if (!dragging) { dragging = true; DragStarted?.Invoke(this); }
                Dragged?.Invoke(this, header.PointToScreen(at), false);
            };
            header.PointerReleased += (s, e) =>
            {
                if (pressedAt == null) return;
                bool moved = dragging;
                pressedAt = null;
                dragging = false;
                var at = header.PointToScreen(e.GetPosition(header));
                e.Pointer.Capture(null);
                if (moved) Dragged?.Invoke(this, at, true); else SetFolded(!folded);
                e.Handled = true;
            };
            header.PointerCaptureLost += (s, e) => { if (dragging) DragCancelled?.Invoke(this); pressedAt = null; dragging = false; };

            ToolTip.SetTip(grip, "Drag to change the height; double-click for what is left over");
            grip.PointerPressed += (s, e) =>
            {
                if (e.ClickCount == 2) { Wanted = 0; Refit(); Changed?.Invoke(this); return; }
                gripStart = e.GetPosition(TopLevel.GetTopLevel(this)).Y;
                heightStart = Bounds.Height;
                e.Pointer.Capture(grip);
            };
            grip.PointerMoved += (s, e) =>
            {
                if (e.Pointer.Captured != grip) return;
                Wanted = Math.Max(120, heightStart + e.GetPosition(TopLevel.GetTopLevel(this)).Y - gripStart);
                Refit();
            };
            grip.PointerReleased += (s, e) => { if (e.Pointer.Captured == grip) { e.Pointer.Capture(null); Changed?.Invoke(this); } };
        }

        /// <summary>What it holds: the child from the markup.</summary>
        Control Body => Children.Count > 2 ? Children[^1] : null;

        public bool Folded => folded;

        public void SetFolded(bool on)
        {
            if (!on) Opened = ++clock;
            if (folded == on) return;
            folded = on;
            ShowArrow();
            ShowBody();
            Changed?.Invoke(this);
        }

        void ShowArrow() => arrow.Text = folded ? "▸" : "▾";

        /// <summary>Sets what is in sight for the place it is in now.</summary>
        public void ShowBody()
        {
            if (Body is { } b) b.IsVisible = !folded;
            grip.IsVisible = !folded && Fill && Host is SectionDock { Sideways: false };
            Refit();
        }

        void Refit() { InvalidateMeasure(); (Parent as Control)?.InvalidateMeasure(); }

        /// <summary>After it moved between places.</summary>
        public void Tell() => Changed?.Invoke(this);
    }

    /// <summary>The sections of one dock: below each other, those that fill sharing what is left; or beside each other at the bottom.</summary>
    sealed class SectionStack : Panel
    {
        public bool Sideways;
        /// <summary>The height (sideways: the size) there is before the dock scrolls.</summary>
        public Size Room;
        const double Gap = 3;

        double[] sizes = Array.Empty<double>();

        protected override Size MeasureOverride(Size available)
        {
            var all = Children.OfType<Section>().ToList();
            sizes = new double[all.Count];
            if (all.Count == 0) return default;
            if (Sideways)
            {
                // a section higher than the dock scrolls with it
                double high = Math.Max(Room.Height, all.Where(s => s.Fill && !s.Folded).Select(s => s.Least).DefaultIfEmpty().Max());
                const double Narrow = 190;
                double left = Room.Width - (high > Room.Height ? 18 : 0) - Gap * (all.Count - 1) - Narrow * all.Count(s => s.Folded);
                int open = all.Count(s => !s.Folded);
                for (int i = 0; i < all.Count; i++)
                {
                    sizes[i] = all[i].Folded ? Narrow : Math.Max(280, left / open);
                    all[i].Measure(new Size(sizes[i], high));
                }
                return new Size(sizes.Sum() + Gap * (all.Count - 1), high);
            }
            double width = double.IsInfinity(available.Width) ? Room.Width : available.Width, used = Gap * (all.Count - 1);
            var filling = new List<int>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Fill && !all[i].Folded && all[i].Wanted <= 0) { filling.Add(i); continue; }
                all[i].Measure(new Size(width, all[i].Fill && !all[i].Folded ? all[i].Wanted : double.PositiveInfinity));
                sizes[i] = all[i].Fill && !all[i].Folded ? all[i].Wanted : all[i].DesiredSize.Height;
                used += sizes[i];
            }
            // the greatest needs first: what is left after them is shared by the others
            double rest = Room.Height - used;
            int n = filling.Count;
            foreach (int i in filling.OrderByDescending(i => all[i].Least))
            {
                sizes[i] = Math.Max(all[i].Least, Math.Floor(rest / n));
                rest -= sizes[i];
                n--;
                all[i].Measure(new Size(width, sizes[i]));
            }
            return new Size(width, sizes.Sum() + Gap * (all.Count - 1));
        }

        protected override Size ArrangeOverride(Size final)
        {
            double at = 0;
            int i = 0;
            foreach (var s in Children.OfType<Section>())
            {
                if (i >= sizes.Length) break;
                s.Arrange(Sideways ? new Rect(at, 0, sizes[i], final.Height) : new Rect(0, at, final.Width, sizes[i]));
                at += sizes[i++] + Gap;
            }
            return final;
        }
    }

    /// <summary>One edge of the main window with its sections; gone while it has none. Its inner border is dragged to change its size.</summary>
    public sealed class SectionDock : Border
    {
        readonly SectionStack stack = new();
        readonly ScrollViewer scroller;
        readonly Border edge = new() { Background = Brushes.Transparent };
        double start, sizeStart;

        public Dock Side { get; }
        public bool Sideways => Side == Dock.Bottom;
        public event Action Resized;

        public SectionDock(Dock side, double size)
        {
            Side = side;
            Classes.Add("side");
            stack.Sideways = Sideways;
            scroller = new ScrollViewer
            {
                Content = stack, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = Sideways ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                AllowAutoHide = false,
            };
            if (Sideways) edge.Height = 5; else edge.Width = 5;
            edge.Cursor = new Cursor(Sideways ? StandardCursorType.SizeNorthSouth : StandardCursorType.SizeWestEast);
            DockPanel.SetDock(edge, side switch { Dock.Left => Dock.Right, Dock.Right => Dock.Left, _ => Dock.Top });
            ClipToBounds = true;
            Child = new DockPanel { Children = { edge, scroller } };
            Padding = Sideways ? new Thickness(4, 0, 4, 4) : side == Dock.Left ? new Thickness(4, 4, 0, 4) : new Thickness(0, 4, 4, 4);
            BorderThickness = side switch { Dock.Left => new Thickness(0, 0, 1, 0), Dock.Right => new Thickness(1, 0, 0, 0), _ => new Thickness(0, 1, 0, 0) };
            Extent = size;
            IsVisible = false;
            scroller.SizeChanged += (s, e) => { stack.Room = e.NewSize; stack.InvalidateMeasure(); };
            double Along(PointerEventArgs e) { var p = e.GetPosition(TopLevel.GetTopLevel(this)); return Sideways ? p.Y : p.X; }
            edge.PointerPressed += (s, e) => { start = Along(e); sizeStart = Extent; e.Pointer.Capture(edge); };
            edge.PointerMoved += (s, e) => { if (e.Pointer.Captured == edge) Extent = sizeStart + (side == Dock.Left ? 1 : -1) * (Along(e) - start); };
            edge.PointerReleased += (s, e) => { if (e.Pointer.Captured == edge) { e.Pointer.Capture(null); Resized?.Invoke(); } };
        }

        /// <summary>Its width, or its height at the bottom.</summary>
        public double Extent
        {
            get => Sideways ? Height : Width;
            set
            {
                double v = double.IsFinite(value) ? Math.Clamp(value, Sideways ? 120 : 250, 900) : 300;
                if (Sideways) Height = v; else Width = v;
            }
        }

        public IEnumerable<Section> Sections => stack.Children.OfType<Section>();
        /// <summary>The height there is for the sections, 0 before it was ever shown.</summary>
        public double Room => scroller.Bounds.Height;

        public void Insert(int at, Section s)
        {
            stack.Children.Insert(Math.Clamp(at, 0, stack.Children.Count), s);
            s.Host = this;
            IsVisible = true;
            s.ShowBody();
        }

        public void Take(Section s)
        {
            stack.Children.Remove(s);
            s.Host = null;
            IsVisible = stack.Children.Count > 0;
        }

        /// <summary>Which place a section dropped there gets, and the line that shows it, in the dock's own measures.</summary>
        public (int Index, Rect Line) PlaceAt(Point p)
        {
            int k = 0;
            double line = 2;
            foreach (var s in Sections)
            {
                if (s.TranslatePoint(default, this) is not { } at) continue;
                if (Sideways ? p.X < at.X + s.Bounds.Width / 2 : p.Y < at.Y + Math.Min(s.Bounds.Height / 2, 60)) return (k, Line(Sideways ? at.X - 2 : at.Y - 2));
                line = Sideways ? at.X + s.Bounds.Width : at.Y + s.Bounds.Height;
                k++;
            }
            return (k, Line(line));
            Rect Line(double v) => Sideways ? new Rect(Math.Max(0, v), 0, 3, Bounds.Height) : new Rect(0, Math.Clamp(v, 0, Math.Max(0, Bounds.Height - 3)), Bounds.Width, 3);
        }

        /// <summary>Scrolls so that the section's header is at the top, if it is not all in sight.</summary>
        public void Reveal(Section s) => Dispatcher.UIThread.Post(() =>
        {
            if (s.Host != this || s.TranslatePoint(default, stack) is not { } at) return;
            if (Sideways) { s.BringIntoView(); return; }
            double top = scroller.Offset.Y, end = at.Y + s.Bounds.Height;
            if (at.Y < top || end > top + Room) scroller.Offset = new Vector(0, Math.Max(0, Math.Min(at.Y, stack.Bounds.Height - Room)));
        }, DispatcherPriority.Background);
    }
}
