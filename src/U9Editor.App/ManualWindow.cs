using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace U9Editor.App
{
    /// <summary>
    /// Help > Manual (F1): docs/MANUAL.md, built into the program, with its sections on the left and a search field. It
    /// knows the Markdown the manual uses: headings, paragraphs, bulleted and numbered lists, tables, code blocks, `code`,
    /// **bold** and links.
    /// </summary>
    public sealed class ManualWindow : Window
    {
        public const string OnlineUrl = "https://github.com/KarlClinckspoor/UltimaIXEditorAvalonia/blob/main/docs/MANUAL.md";

        /// <summary>The manual's section about each section of the main window, by its title.</summary>
        public static readonly Dictionary<string, string> Sections = new()
        {
            { "Selected object", "Selecting and moving objects" },
            { "Map links", "Map links" },
            { "Place", "Placing objects" },
            { "Building kit", "Kit building" }, { "Scatter", "Scattering trees, rocks and grass" },
            { "Properties", "What objects carry" },
            { "Inside", "What objects carry" },
            { "Every object of this type", "What objects carry" },
            { "Characters here", "Characters and schedules" },
            { "Find", "Finding things" },
            { "Scenes", "Scenes" },
            { "Terrain", "Terrain" },
            { "Prefabs", "Prefabs" },
            { "Highways", "Highways" },
        };

        static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");
        static ManualWindow open;

        readonly StackPanel page = new() { Spacing = 8, Margin = new Thickness(4, 0, 18, 24) };
        readonly ScrollViewer scroller;
        readonly ListBox toc = new() { FontSize = 12 };
        readonly TextBox search = new() { PlaceholderText = "Search the manual (Enter: next match)", FontSize = 12 };
        readonly TextBlock status = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        readonly List<(string Title, Control Target, int Level)> headings = new();
        readonly List<(TextBlock[] Blocks, string Text)> searchable = new();
        TextBlock[] marked = Array.Empty<TextBlock>();
        int lastHit = -1;

        static string Text()
        {
            using var s = typeof(ManualWindow).Assembly.GetManifestResourceStream("MANUAL.md");
            if (s == null) return $"# U9 Editor manual\n\nThe manual was not built into this program. It is [on the web]({OnlineUrl}).";
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }

        /// <summary>Shows the manual (one window), at the section with this title; without one, where it was.</summary>
        public static void ShowAt(Window owner, string section = null)
        {
            if (open == null)
            {
                open = new ManualWindow();
                open.Closed += (s, e) => open = null;
                open.Show(owner);
            }
            else open.Activate();
            if (section != null) open.GoTo(section);
        }

        /// <summary>F1 in a window opens the manual at its section.</summary>
        public static void Attach(Window w, string section) =>
            w.AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key != Key.F1) return;
                ShowAt(w, section);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);

        ManualWindow()
        {
            Title = "U9 Editor manual";
            Width = 1000; Height = 760; MinWidth = 640; MinHeight = 400;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Build(Text());
            scroller = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            toc.ItemsSource = headings.Select(h => (h.Level > 2 ? "    " : "") + h.Title).ToList();
            toc.SelectionChanged += (s, e) => GoToSelected();
            toc.Tapped += (s, e) => GoToSelected();        // the chosen one again, after scrolling away
            search.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Find(); e.Handled = true; } };
            search.TextChanged += (s, e) => { lastHit = -1; Find(); };
            var online = new Button { Content = "Open online", FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
            ToolTip.SetTip(online, "This manual on the project's web page");
            online.Click += (s, e) => Follow("");

            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 8) };
            top.Children.Add(search);
            Grid.SetColumn(status, 1); top.Children.Add(status);
            Grid.SetColumn(online, 2); top.Children.Add(online);
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("230,14,*") };
            body.Children.Add(toc);
            Grid.SetColumn(scroller, 2); body.Children.Add(scroller);
            var dock = new DockPanel { Margin = new Thickness(10) };
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);
            dock.Children.Add(body);
            Content = dock;
            AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key == Key.F && (e.KeyModifiers & KeyModifiers.Control) != 0) { search.Focus(); search.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            }, RoutingStrategies.Tunnel);
            Opened += (s, e) => search.Focus();
        }

        void GoToSelected() { if (toc.SelectedIndex >= 0) BringToTop(headings[toc.SelectedIndex].Target); }

        void GoTo(string section)
        {
            int i = headings.FindIndex(h => string.Equals(h.Title, section, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            toc.SelectedIndex = i;
            toc.ScrollIntoView(i);
            GoToSelected();
        }

        void BringToTop(Control c) => Dispatcher.UIThread.Post(() =>
        {
            if (c.TranslatePoint(new Point(0, 0), page) is { } p) scroller.Offset = new Vector(0, Math.Max(0, p.Y - 4));
        }, DispatcherPriority.Background);

        /// <summary>Goes to the next place with the text searched for (after the last, the first again) and marks it.</summary>
        void Find()
        {
            foreach (var b in marked) b.Background = null;
            marked = Array.Empty<TextBlock>();
            string text = (search.Text ?? "").Trim();
            if (text.Length < 2) { status.Text = ""; return; }
            var hits = Enumerable.Range(0, searchable.Count).Where(i => searchable[i].Text.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0) { status.Text = "not found"; return; }
            int n = Math.Max(0, hits.FindIndex(i => i > lastHit));
            lastHit = hits[n];
            status.Text = $"{n + 1} of {hits.Count}";
            marked = searchable[lastHit].Blocks;
            foreach (var b in marked) b.Background = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xC0, 0x30));
            toc.SelectedIndex = -1;         // the page is no longer at the section chosen there
            BringToTop(marked[0]);
        }

        // ---- links

        /// <summary>GitHub's anchor for a heading.</summary>
        static string Anchor(string title) => Regex.Replace(title.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

        /// <summary>A link of the manual: #section here, anything else (relative to docs/) in the browser.</summary>
        async void Follow(string target)
        {
            if (target.StartsWith('#'))
            {
                if (headings.FirstOrDefault(h => Anchor(h.Title) == target[1..]).Title is string title) GoTo(title);
                return;
            }
            var url = new Uri(new Uri(OnlineUrl), target);
            bool done;
            try { done = await Launcher.LaunchUriAsync(url); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { done = false; }
            if (!done) status.Text = $"No browser opened: {url}";
        }

        // ---- the Markdown

        const string Bullet = @"^(\s*)([-*]|\d+\.)\s+(.*)$";

        static bool StartsBlock(string line) =>
            line.StartsWith('#') || line.StartsWith('|') || line.StartsWith("```") || Regex.IsMatch(line, Bullet);

        void Build(string md)
        {
            var lines = md.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length;)
            {
                string line = lines[i];
                if (line.Trim().Length == 0) { i++; continue; }
                if (line.StartsWith("```"))
                {
                    var code = new List<string>();
                    for (i++; i < lines.Length && !lines[i].StartsWith("```"); i++) code.Add(lines[i]);
                    i++;
                    AddCode(string.Join("\n", code));
                }
                else if (Regex.Match(line, @"^(#{1,4})\s+(.*)$") is { Success: true } h)
                {
                    AddHeading(h.Groups[1].Length, h.Groups[2].Value);
                    i++;
                }
                else if (line.StartsWith('|'))
                {
                    var rows = new List<string[]>();
                    for (; i < lines.Length && lines[i].StartsWith('|'); i++)
                    {
                        var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                        if (!cells.All(c => Regex.IsMatch(c, "^:?-+:?$"))) rows.Add(cells);
                    }
                    AddTable(rows);
                }
                else if (Regex.Match(line, Bullet) is { Success: true } b)
                {
                    string text = b.Groups[3].Value;
                    for (i++; i < lines.Length && lines[i].Trim().Length > 0 && !StartsBlock(lines[i]); i++) text += " " + lines[i].Trim();
                    AddItem(b.Groups[1].Length, b.Groups[2].Value, text);
                }
                else
                {
                    string text = line.Trim();
                    for (i++; i < lines.Length && lines[i].Trim().Length > 0 && !StartsBlock(lines[i]); i++) text += " " + lines[i].Trim();
                    var p = Para(text);
                    page.Children.Add(p);
                    searchable.Add((new[] { p }, Shown(p)));
                }
            }
        }

        void AddHeading(int level, string text)
        {
            var tb = new TextBlock
            {
                Text = text, FontWeight = FontWeight.SemiBold, FontSize = level == 1 ? 22 : level == 2 ? 17 : 14,
                Margin = new Thickness(0, level == 1 ? 0 : 12, 0, 2), TextWrapping = TextWrapping.Wrap,
            };
            if (level == 2) tb.Bind(TextBlock.ForegroundProperty, tb.GetResourceObservable("Accent"));
            page.Children.Add(tb);
            if (level >= 2) headings.Add((text, tb, level));
            searchable.Add((new[] { tb }, text));
        }

        void AddCode(string text)
        {
            var tb = new SelectableTextBlock { Text = text, FontFamily = Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var box = new Border { Child = tb, Padding = new Thickness(8, 6), CornerRadius = new CornerRadius(3) };
            box.Bind(Border.BackgroundProperty, box.GetResourceObservable("PanelAlt"));
            page.Children.Add(box);
            searchable.Add((new TextBlock[] { tb }, text));
        }

        void AddItem(int indent, string mark, string text)
        {
            bool number = char.IsDigit(mark[0]);
            var row = new DockPanel { Margin = new Thickness(8 + indent * 9, 0, 0, 0) };
            var dot = new TextBlock { Text = number ? mark : "•", Width = number ? 22 : 14, FontSize = 13, LineHeight = 20 };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var tb = Para(text);
            row.Children.Add(tb);
            page.Children.Add(row);
            searchable.Add((new[] { tb }, Shown(tb)));
        }

        void AddTable(List<string[]> rows)
        {
            int columns = rows.Max(r => r.Length);
            var g = new Grid { Margin = new Thickness(0, 2) };
            // short columns take what they need, but none more than its share, so that long ones wrap
            var longest = Enumerable.Range(0, columns).Select(c => rows.Max(r => c < r.Length ? r[c].Length : 0)).ToArray();
            for (int c = 0; c < columns; c++)
                g.ColumnDefinitions.Add(new ColumnDefinition(longest[c] > 34 || c == columns - 1 ? new GridLength(Math.Clamp(longest[c], 30, 70), GridUnitType.Star) : GridLength.Auto));
            for (int r = 0; r < rows.Count; r++)
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Opacity = r == 0 ? 1 : 0.4 };
                line.Bind(Border.BorderBrushProperty, line.GetResourceObservable("Frame"));
                Grid.SetRow(line, r); Grid.SetColumnSpan(line, columns);
                g.Children.Add(line);
                var cells = new List<TextBlock>();
                for (int c = 0; c < rows[r].Length; c++)
                {
                    var tb = Para(rows[r][c]);
                    tb.Margin = new Thickness(0, 3, 14, 3);
                    if (r == 0) tb.FontWeight = FontWeight.SemiBold;
                    Grid.SetRow(tb, r); Grid.SetColumn(tb, c);
                    g.Children.Add(tb);
                    cells.Add(tb);
                }
                searchable.Add((cells.ToArray(), string.Join(" ", cells.Select(Shown))));
            }
            page.Children.Add(g);
        }

        static string Shown(TextBlock tb) => string.Concat(tb.Inlines.OfType<Run>().Select(r => r.Text));

        /// <summary>A paragraph with its `code`, **bold** and links.</summary>
        TextBlock Para(string text)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
            var links = new List<(int From, int To, string Target)>();
            int at = 0;
            foreach (Match m in Regex.Matches(text, @"``\s?(?<code>.+?)\s?``|`(?<code>[^`]+)`|\*\*(?<bold>[^*]+)\*\*|\[(?<link>[^\]`]+)\]\((?<to>[^)]+)\)|(?<plain>[^*`\[]+|.)"))
            {
                Run run;
                if (m.Groups["code"].Success) run = new Run(m.Groups["code"].Value) { FontFamily = Mono, FontSize = 12 };
                else if (m.Groups["bold"].Success) run = new Run(m.Groups["bold"].Value) { FontWeight = FontWeight.SemiBold };
                else if (m.Groups["link"].Success)
                {
                    run = new Run(m.Groups["link"].Value) { TextDecorations = TextDecorations.Underline };
                    links.Add((at, at + run.Text.Length, m.Groups["to"].Value));
                }
                else run = new Run(m.Groups["plain"].Value);
                if (m.Groups["code"].Success || m.Groups["link"].Success) run.Bind(TextElement.ForegroundProperty, tb.GetResourceObservable("Accent"));
                tb.Inlines.Add(run);
                at += run.Text.Length;
            }
            if (links.Count > 0)
            {
                string Under(PointerEventArgs e)
                {
                    var hit = tb.TextLayout.HitTestPoint(e.GetPosition(tb));
                    return hit.IsInside ? links.FirstOrDefault(l => hit.TextPosition >= l.From && hit.TextPosition < l.To).Target : null;
                }
                var hand = new Cursor(StandardCursorType.Hand);
                tb.Background = Brushes.Transparent;
                tb.PointerMoved += (s, e) => tb.Cursor = Under(e) != null ? hand : null;
                tb.PointerPressed += (s, e) => { if (Under(e) is string target) { Follow(target); e.Handled = true; } };
            }
            return tb;
        }
    }
}
