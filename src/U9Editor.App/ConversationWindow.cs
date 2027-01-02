using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>What the conversation window needs from the main window.</summary>
    public interface IConversationHost
    {
        ConversationFiles Talks { get; }
        string GameRoot { get; }
        /// <summary>The port's u9mods, or null.</summary>
        string TalkTool { get; }
        /// <summary>The mod that was open last; kept in the settings.</summary>
        string TalkMod { get; set; }
        /// <summary>The characters who can speak without crashing the game.</summary>
        IReadOnlyList<(int Number, string Name)> People { get; }
        /// <summary>The lines of people who cannot.</summary>
        IReadOnlyList<TalkProblem> PeopleProblems(TalkFile file, TalkFile original);
        /// <summary>The model of a character (0 the Avatar), its pictures and the game's animations, to show a gesture with; null where a file is missing.</summary>
        byte[] BodyOf(int person);
        byte[] ReadBitmap(int number);
        U9.Formats.Models.ModelAnimation AnimationOf(int number);
    }

    /// <summary>
    /// Game > Conversations: whole conversations as text files for the Linux port (<see cref="TalkFile"/>), with the mistakes marked
    /// as they are typed, the steps and what leads to them, and a trial run without the game.
    /// </summary>
    public sealed class ConversationWindow : Window
    {
        readonly IConversationHost host;
        readonly ComboBox modBox = new() { FontSize = 12, MinWidth = 150 };
        readonly TextBox filter = new() { PlaceholderText = "Filter: name or number", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        readonly CheckBox onlyChanged = new() { Content = "Only those the mod changes", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        readonly ListBox list = new() { FontSize = 12 };
        readonly TextBlock header = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 0, 4, 4), TextWrapping = TextWrapping.Wrap };
        readonly TextEditor ed;
        readonly ScriptProblemRenderer marks = new();
        readonly ListBox problemList = new() { FontSize = 12, Height = 84 };
        readonly TextBlock status = new() { FontSize = 12, Margin = new Thickness(4, 2), TextWrapping = TextWrapping.Wrap };
        readonly ListBox stepList = new() { FontSize = 12 };
        readonly TabControl side;
        readonly TextBox startAt = new() { Text = "1", FontSize = 12, Width = 54 };
        readonly StackPanel said = new() { Spacing = 4, Margin = new Thickness(2) }, choices = new() { Spacing = 3 }, facts = new() { Spacing = 2 };
        readonly ScrollViewer saidScroll;
        readonly DispatcherTimer checkTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
        /// <summary>Changed texts that are not saved: the text, and what was on disk when it was opened (null: no file).</summary>
        readonly Dictionary<string, (string Text, string Was)> unsaved = new();
        TalkNames names = new(), shownNames = new();
        ConversationFiles.Entry entry;
        TalkFile file = TalkFile.Read("");
        HashSet<string> originalKeys = new();
        TalkFile originalFile;  // the game's own conversation, null for none
        string was;             // the open conversation's text on disk in the mod, null for none
        string loaded = "";     // its text as opened
        ConversationRun run;
        readonly Dictionary<string, int> known = new() { ["hour"] = 12 };
        bool filling, closeAnyway;
        /// <summary>What was set by hand below the trial, as against what is only not known.</summary>
        readonly HashSet<string> setByHand = new();
        readonly ComboBox fade = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "Fade nothing", "Fade what cannot come up when it is as below", "Fade only what my own settings rule out" }, SelectedIndex = 0 };
        readonly TextBlock faded = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        readonly TalkFader fader = new();

        sealed record Item(ConversationFiles.Entry Entry, bool Unsaved)
        {
            public override string ToString() => $"{(Unsaved ? "● " : Entry.Changed != null ? "◆ " : "")}{Entry.Name}{(Entry.Person > 0 ? $"  ({Entry.Person})" : "")}{(Entry.Original == null ? "  yours" : "")}";
        }
        sealed record StepItem(int Line, string Text) { public override string ToString() => Text; }

        public ConversationWindow(IConversationHost host)
        {
            this.host = host;
            Title = "Conversations";
            Width = 1240; Height = 780;
            MinWidth = 760; MinHeight = 420;
            ManualWindow.Attach(this, "Conversations");
            ed = new TextEditor
            {
                ShowLineNumbers = true, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 13, Document = new TextDocument(), WordWrap = true,
            };
            ed.Options.ConvertTabsToSpaces = true;
            ed.Options.IndentationSize = 4;
            ed.TextArea.TextView.LineTransformers.Add(new TalkColorizer());
            ed.TextArea.TextView.LineTransformers.Add(fader);
            ed.TextArea.TextView.BackgroundRenderers.Add(marks);
            ed.TextChanged += (o, e) => { if (filling) return; Remember(); checkTimer.Stop(); checkTimer.Start(); };
            ActualThemeVariantChanged += (o, e) => ed.TextArea.TextView.Redraw();
            checkTimer.Tick += (o, e) => { checkTimer.Stop(); Check(); };

            Button B(string text, string tip, Action click)
            {
                var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 4, 0) };
                ToolTip.SetTip(b, tip);
                b.Click += (o, e) => click();
                return b;
            }
            MenuItem M(string text, Action click) { var m = new MenuItem { Header = text }; m.Click += (o, e) => click(); return m; }
            var insert = new Button
            {
                Content = "Insert ▾", FontSize = 12, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 4, 0),
                Flyout = new MenuFlyout
                {
                    Items =
                    {
                        M("Line", () => Insert($"{Speaker()}: \"New line.\"", "New line.")),
                        M("Line by the Avatar", () => Insert("Avatar: \"New line.\"", "New line.")),
                        M("Reply, and the step it leads to", InsertReply),
                        M("Step", () => InsertStep()),
                        new Separator(),
                        M("Only if a flag is set", () => Insert("if flag 700\n    nothing", "700")),
                        M("Set a flag", () => Insert("set flag 700", "700")),
                        M("Journal entry", () => Insert("journal: \"New entry.\"", "New entry.")),
                        M("One of several, by chance", () => Insert($"random\n    option\n        {Speaker()}: \"One.\"\n    option\n        {Speaker()}: \"Another.\"", "One.")),
                        new Separator(),
                        M("Give the Avatar an item", () => Insert("give Avatar item 908 quality 0", "908")),
                        M("Give the Avatar gold", () => Insert("give Avatar amount 10 of item 908", "10")),
                        M("Take gold from the Avatar", () => Insert("take from Avatar amount 10 of item 908", "10")),
                        new Separator(),
                        M("Person…", async () => await InsertPerson()),
                    },
                },
            };
            var bar = new WrapPanel
            {
                Margin = new Thickness(4), Children =
                {
                    new TextBlock { Text = "Mod", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, modBox,
                    B("New mod…", "A new folder for a text mod", async () => await NewMod()),
                    B("Save", "Writes the changed conversations into the mod (Ctrl+S)", async () => await Save()),
                    B("Original", "The conversation as the game has it: drops your text, and takes its file out of the mod", async () => await Restore()),
                    insert,
                    B("Emotes…", "All gestures a line can have: watch one, then put it on the line at the cursor (Ctrl+E)", OpenEmotes),
                    B("Reword", "Other words for the original line at the cursor, which keeps its voice (Ctrl+R)", Reword),
                    B("Find", "Find in the text (Ctrl+F; F3 next)", () => ed.SearchPanel?.Open()),
                    B("Try from here", "Plays the conversation from the step at the cursor (Ctrl+Enter)", TryHere),
                },
            };
            modBox.Margin = new Thickness(0, 0, 4, 0);
            modBox.SelectionChanged += async (o, e) => await ModPicked();

            filter.TextChanged += (o, e) => FillList();
            onlyChanged.IsCheckedChanged += (o, e) => FillList();
            list.SelectionChanged += (o, e) => { if (!filling && list.SelectedItem is Item i && i.Entry.Name != entry?.Name) Load(i.Entry); };
            var left = new DockPanel { Width = 210, Margin = new Thickness(4, 0, 4, 4) };
            foreach (var x in new Control[] { filter, onlyChanged }) { DockPanel.SetDock(x, Dock.Top); left.Children.Add(x); }
            left.Children.Add(list);

            problemList.SelectionChanged += (o, e) => { if (problemList.SelectedItem is ScriptProblem p) GoTo(p.StartOffset); };
            stepList.SelectionChanged += (o, e) => { if (stepList.SelectedItem is StepItem s) GoToLine(s.Line); };

            // ---- the trial
            saidScroll = new ScrollViewer { Content = said, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            var tryTop = new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6), Children =
                {
                    B("Start", "Plays the conversation from this step. What was set before stays, as when one speaks to somebody again.", () => Start(startAt.Text)),
                    new TextBlock { Text = "at step", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, startAt,
                    new Border { Width = 8 }, B("Forget", "Clears what the game knows, below", () => { known.Clear(); setByHand.Clear(); known["hour"] = 12; ShowFacts(); }),
                },
            };
            var factScroll = new ScrollViewer { Content = facts, Height = 190, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
            var factPart = new StackPanel { Children = { new TextBlock { Text = "What the game knows", FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 2) }, fade, faded, factScroll } };
            fade.SelectionChanged += (o, e) => ShowFacts();
            ToolTip.SetTip(fade, "Greys the lines nobody can hear, however the conversation begins. All replies and chances are followed, and what the conversation changes itself counts as open.");
            var trial = new DockPanel { Margin = new Thickness(4) };
            DockPanel.SetDock(tryTop, Dock.Top);
            DockPanel.SetDock(factPart, Dock.Bottom);
            DockPanel.SetDock(choices, Dock.Bottom);
            foreach (var x in new Control[] { tryTop, factPart, choices, saidScroll }) trial.Children.Add(x);
            side = new TabControl { Width = 370, Items = { new TabItem { Header = "Steps", FontSize = 14, Content = stepList }, new TabItem { Header = "Try it", FontSize = 14, Content = trial } } };

            var centre = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            var bottom = new StackPanel { Children = { problemList, status } };
            DockPanel.SetDock(bottom, Dock.Bottom);
            DockPanel.SetDock(side, Dock.Right);
            foreach (var x in new Control[] { header, bottom, side, ed }) centre.Children.Add(x);
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            DockPanel.SetDock(left, Dock.Left);
            foreach (var x in new Control[] { bar, left, centre }) root.Children.Add(x);
            Content = root;

            KeyDown += async (o, e) =>
            {
                if (e.KeyModifiers != KeyModifiers.Control) return;
                if (e.Key is not (Key.S or Key.R or Key.E or Key.Enter)) return;
                e.Handled = true;
                if (e.Key == Key.S) await Save(); else if (e.Key == Key.R) Reword(); else if (e.Key == Key.E) OpenEmotes(); else TryHere();
            };
            Closing += async (o, e) =>
            {
                if (closeAnyway || !HasChanges || e.CloseReason == WindowCloseReason.OwnerWindowClosing) return;     // the main window asks for all
                e.Cancel = true;
                string answer = await Ask($"Not saved: {string.Join(", ", unsaved.Keys)}.", "Save", "Discard", "Cancel");
                if (answer == "Discard" || answer == "Save" && await Save()) { closeAnyway = true; Close(); }
            };
            FillMods(host.TalkMod);
        }

        string Mod => modBox.SelectedItem as string is { } m && m != NoMod ? m : null;
        const string NoMod = "(none)";
        string mod;

        public bool HasChanges => unsaved.Count > 0;
        /// <summary>Saves for the main window; false when there is no mod yet, or it cannot be written.</summary>
        public bool SaveNow() => mod != null && Write();
        public void CloseNow() { closeAnyway = true; Close(); }

        /// <summary>The changed texts, each with what was in the mod when it was opened, and the mod.</summary>
        public List<RecoveryPart> UnsavedParts()
        {
            static byte[] B(string s) => s == null ? null : Encoding.UTF8.GetBytes(s);
            return unsaved.OrderBy(u => u.Key, StringComparer.Ordinal).Select(u => new RecoveryPart("conversation." + u.Key,
                mod == null ? null : Path.Combine(host.Talks.DialogueFolder(mod), u.Key + ".txt"), RecoveryEntries.Pack(new[] { (0, new[] { B(u.Value.Text), B(u.Value.Was), B(mod) }) }))).ToList();
        }

        /// <summary>Takes a recovery copy's texts, unsaved, with the mod they were written for.</summary>
        public void PutBack(IReadOnlyList<RecoveryPart> parts)
        {
            static string S(byte[] b) => b == null ? null : Encoding.UTF8.GetString(b);
            var texts = parts.Select(p => (Name: p.Name["conversation.".Length..], Pieces: RecoveryEntries.Unpack(p.Data)[0].Pieces)).ToList();
            unsaved.Clear();
            foreach (var (name, p) in texts) unsaved[name] = (S(p[0]), S(p[1]));
            FillMods(S(texts[0].Pieces[2]));
            Show(texts[0].Name);
            status.Text = "Restored from a recovery copy. Not saved yet.";
        }

        /// <summary>Opens the conversation of a character; false when they have none.</summary>
        public bool OpenPerson(int number)
        {
            var e = host.Talks.List(mod).FirstOrDefault(x => x.Person == number);
            if (e == null) { status.Text = $"Character {number} has no conversation of their own in the game."; return false; }
            Show(e.Name);
            return true;
        }

        /// <summary>Opens a conversation at a line.</summary>
        public void OpenAt(string name, int line)
        {
            Show(name);
            if (line > 0) Dispatcher.UIThread.Post(() => GoToLine(line), DispatcherPriority.Background);
            Activate();
        }

        void Show(string name)
        {
            filter.Text = "";
            onlyChanged.IsChecked = false;
            FillList();
            list.SelectedItem = (list.ItemsSource as List<Item>)?.FirstOrDefault(i => i.Entry.Name == name);
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
        }

        // ---- mods and the list

        void FillMods(string pick)
        {
            filling = true;
            var mods = host.Talks.Mods();
            modBox.ItemsSource = new[] { NoMod }.Concat(mods).ToList();
            mod = pick != null && mods.Contains(pick) ? pick : null;
            modBox.SelectedItem = mod ?? NoMod;
            filling = false;
            Reload();
        }

        void Reload()
        {
            names = host.Talks.Names();
            shownNames = host.Talks.ShownNames();
            FillList();
            var e = host.Talks.List(mod).FirstOrDefault(x => x.Name == entry?.Name);
            if (e != null) Load(e); else { entry = null; SetText(""); Check(); }
        }

        async Task ModPicked()
        {
            if (filling || Mod == mod) return;
            if (HasChanges)
            {
                string answer = await Ask($"Not saved: {string.Join(", ", unsaved.Keys)}.", "Save", "Discard", "Cancel");
                if (answer is null or "Cancel" || answer == "Save" && !await Save()) { filling = true; modBox.SelectedItem = mod ?? NoMod; filling = false; return; }
                unsaved.Clear();
            }
            mod = Mod;
            host.TalkMod = mod;
            Reload();
        }

        async Task<bool> NewMod()
        {
            var box = new TextBox { PlaceholderText = "my_mod", FontSize = 12 };
            var problem = new TextBlock { FontSize = 12, Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
            var make = new Button { Content = "Make the mod", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            var dlg = new Window
            {
                Title = "New mod", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(14), Spacing = 10, Children =
                    {
                        new TextBlock { Text = $"The name of the mod's folder in {host.Talks.ModsFolder}:", FontSize = 12, TextWrapping = TextWrapping.Wrap }, box, problem,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { make, cancel } },
                    },
                },
            };
            string made = null;
            make.Click += (o, e) =>
            {
                string n = box.Text?.Trim() ?? "";
                if (host.Talks.NameProblem(n) is string no) { problem.Text = no; return; }
                if (host.Talks.Mods().Contains(n, StringComparer.OrdinalIgnoreCase)) { problem.Text = "There is a mod of that name: pick it in the list."; return; }
                try { Directory.CreateDirectory(host.Talks.DialogueFolder(n)); made = n; dlg.Close(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { problem.Text = ex.Message; }
            };
            cancel.Click += (o, e) => dlg.Close();
            dlg.Opened += (o, e) => box.Focus();
            await dlg.ShowDialog(this);
            if (made == null) return false;
            bool take = mod == null;
            if (!take && HasChanges) { FillModsKeeping(); status.Text = $"The mod {made} is made. Save or drop the changes before you pick it."; return false; }
            host.TalkMod = made;
            if (take && HasChanges) { mod = made; FillModsKeeping(); return true; }        // what was written without a mod goes into it
            FillMods(made);
            status.Text = $"The mod {made} is made. Changed conversations are saved into it.";
            return true;
        }

        void FillModsKeeping()
        {
            filling = true;
            modBox.ItemsSource = new[] { NoMod }.Concat(host.Talks.Mods()).ToList();
            modBox.SelectedItem = mod ?? NoMod;
            filling = false;
        }

        void FillList()
        {
            string f = filter.Text?.Trim() ?? "";
            var items = host.Talks.List(mod).Select(e => new Item(e, unsaved.ContainsKey(e.Name)))
                .Where(i => (f.Length == 0 || i.Entry.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || i.Entry.Person.ToString(CultureInfo.InvariantCulture) == f)
                            && (onlyChanged.IsChecked != true || i.Unsaved || i.Entry.Changed != null)).ToList();
            bool before = filling;
            filling = true;
            list.ItemsSource = items;
            list.SelectedItem = items.FirstOrDefault(i => i.Entry.Name == entry?.Name);
            filling = before;
        }

        // ---- the text

        void SetText(string text)
        {
            filling = true;
            ed.Document.Text = text;
            ed.Document.UndoStack.ClearAll();
            filling = false;
        }

        void Load(ConversationFiles.Entry e)
        {
            checkTimer.Stop();
            entry = e;
            try
            {
                string original = e.Original != null ? File.ReadAllText(e.Original) : null;
                originalFile = original != null ? TalkFile.Read(original) : null;
                originalKeys = originalFile?.Keys().Select(k => k.Key).ToHashSet() ?? new();
                was = e.Changed != null ? File.ReadAllText(e.Changed) : null;
                loaded = was ?? original ?? "";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { status.Text = "It cannot be read: " + ex.Message; return; }
            if (unsaved.TryGetValue(e.Name, out var mine)) was = mine.Was;
            SetText(mine.Text ?? loaded);
            ed.TextArea.Caret.Offset = 0;
            ed.ScrollToHome();
            run = null;
            said.Children.Clear();
            choices.Children.Clear();
            startAt.Text = "1";
            Check();
        }

        void Remember()
        {
            if (entry == null) return;
            bool changed = ed.Document.Text != loaded;
            if (changed == unsaved.ContainsKey(entry.Name) && !changed) return;
            bool news = changed != unsaved.ContainsKey(entry.Name);
            if (changed) unsaved[entry.Name] = (ed.Document.Text, was); else unsaved.Remove(entry.Name);
            if (news) { FillList(); ShowHeader(); }
        }

        void ShowHeader()
        {
            if (entry == null) { header.Text = "Pick a conversation on the left."; return; }
            header.Text = $"{entry.Name}: " + (unsaved.ContainsKey(entry.Name) ? "changed, not saved" : entry.Changed != null ? $"changed in the mod {mod}" : "as in the game");
        }

        void Check()
        {
            ShowHeader();
            file = TalkFile.Read(ed.Document.Text, names.With(unsaved.Where(u => u.Key != entry?.Name).Select(u => u.Value.Text).Append(ed.Document.Text)));
            var found = new List<ScriptProblem>();
            if (entry != null && file.Program != 0 && !host.Talks.IsConversation(file.Program))
                file.Problems.Insert(0, new TalkProblem(Enumerable.Range(1, ed.Document.LineCount).First(n => LineText(n).StartsWith("program", StringComparison.Ordinal)), 0, "No conversation of the game has this address. Take it from an original one."));
            if (entry != null) file.Problems.AddRange(host.PeopleProblems(file, originalFile));
            foreach (var p in entry == null ? new List<TalkProblem>() : file.Problems)
            {
                var line = ed.Document.GetLineByNumber(Math.Clamp(p.Line, 1, ed.Document.LineCount));
                int start = Math.Min(line.Offset + p.Column, line.EndOffset);
                string rest = ed.Document.GetText(line)[(start - line.Offset)..];
                if (p.Column == 0) start += rest.Length - rest.TrimStart().Length;
                found.Add(new ScriptProblem { StartOffset = start, Length = Math.Max(0, line.EndOffset - start), Warning = p.Warning, Message = p.Message, Line = p.Line });
            }
            marks.Set(ed.Document, found);
            ed.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            problemList.ItemsSource = found;
            int errors = found.Count(p => !p.Warning);
            if (entry == null) status.Text = "";
            else if (errors > 0) status.Text = $"{errors} mistake{(errors == 1 ? "" : "s")}. With a mistake in it, the game keeps the original conversation.";
            else
            {
                int silent = file.Keys().Count(k => !originalKeys.Contains(k.Key));
                status.Text = $"No mistakes: {file.Steps.Count} steps." + (silent > 0 ? $" {silent} text{(silent == 1 ? "" : "s")} of yours without a voice." : "");
            }
            ShowSteps();
            ShowFacts();
        }

        void ShowSteps()
        {
            var from = new Dictionary<int, List<string>>();
            foreach (var s in file.Steps)
                foreach (int to in TalkFile.Leads(s.Body)) { if (!from.TryGetValue(to, out var l)) from[to] = l = new(); l.Add(s.Other ? "other" : s.Numbers.FirstOrDefault().ToString(CultureInfo.InvariantCulture)); }
            stepList.ItemsSource = file.Steps.Select(s =>
            {
                var leads = s.Numbers.SelectMany(n => from.TryGetValue(n, out var l) ? l : new()).Distinct().ToList();
                string by = s.Other ? "any other number" : s.Numbers.Contains(1) ? "spoken to" : s.Numbers.Contains(2) || s.Numbers.Contains(3) ? "comes near, goes away" : leads.Count == 0 ? "no step leads here" : null;
                if (leads.Count > 0) by = (by != null ? by + "; " : "") + "from " + string.Join(", ", leads.Take(6)) + (leads.Count > 6 ? "…" : "");
                string first = TalkFile.All(s.Body).Select(x => x switch { TalkSay y => (y.Shown ?? y.Key), TalkJournal j => "Journal: " + (j.Shown ?? j.Key), _ => null }).FirstOrDefault(x => x != null) ?? "";
                first = first.Replace('\n', ' ');
                return new StepItem(s.Line, $"{s}   ({by})\n    {(first.Length > 46 ? first[..46] + "…" : first)}");
            }).ToList();
        }

        void GoTo(int offset)
        {
            ed.TextArea.Caret.Offset = Math.Min(offset, ed.Document.TextLength);
            ed.ScrollTo(ed.TextArea.Caret.Line, 0);
            ed.TextArea.Focus();
        }
        void GoToLine(int line) { if (line >= 1 && line <= ed.Document.LineCount) GoTo(ed.Document.GetLineByNumber(line).Offset); }

        // ---- saving

        bool Write()
        {
            Remember();
            try
            {
                foreach (var (name, (text, old)) in unsaved.ToList())
                {
                    host.Talks.Save(mod, name, text, old);
                    unsaved.Remove(name);
                    if (entry?.Name == name) was = loaded = text;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { status.Text = "Not saved: " + ex.Message; FillList(); return false; }
            names = host.Talks.Names();
            FillList();
            entry = host.Talks.List(mod).FirstOrDefault(e => e.Name == entry?.Name) ?? entry;
            Check();
            return true;
        }

        async Task<bool> Save()
        {
            if (!HasChanges) { status.Text = "Nothing to save."; return true; }
            if (mod == null && !await NewMod()) { status.Text = "Not saved: Pick a mod, or make one with New mod…"; return false; }
            var texts = unsaved.Select(u => (u.Key, u.Value.Text)).ToList();
            string what = string.Join(", ", unsaved.Keys);
            if (!Write()) return false;
            var bad = texts.Where(u => !TalkFile.Read(u.Text, names).Usable).Select(u => u.Key).ToList();        // with the names as they are now
            status.Text = $"Saved in the mod {mod}: {what}." + (bad.Count > 0 ? $" With mistakes, so the game keeps the original: {string.Join(", ", bad)}." : "")
                          + (host.Talks.LeftOut(mod) ? $" The port does not load the mod: add a line \"{mod}\" to load.txt in the mods folder." : "");
            if (bad.Count == 0 && host.TalkTool is string tool && entry != null) _ = AskPort(tool, entry.Name, ed.Document.Text, status.Text);
            return true;
        }

        /// <summary>The port has the last word: its own check of the saved text follows the message.</summary>
        async Task AskPort(string tool, string name, string text, string before)
        {
            try
            {
                string root = host.GameRoot;
                var files = host.Talks.NameFiles().Where(f => Path.GetFileNameWithoutExtension(f) != name).ToList();
                var says = await Task.Run(() => ConversationFiles.PortCheck(root, tool, ConversationFiles.DefaultCache, text, files));
                if (status.Text == before) status.Text = before + (says.Count == 0 ? $" The port finds no mistake in {name}." : $" The port says about {name}: {says[0]}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception)
            {
                if (status.Text == before) status.Text = before + " The port could not be asked: " + ex.Message;
            }
        }

        async Task Restore()
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            if (entry.Original == null) { status.Text = "This conversation has no original in the game."; return; }
            if (entry.Changed == null && !unsaved.ContainsKey(entry.Name)) { status.Text = "It is as in the game already."; return; }
            if (await Ask(entry.Changed != null ? $"Take {entry.Name} out of the mod {mod}? Its file is deleted." : $"Drop your changes to {entry.Name}?", entry.Changed != null ? "Take it out" : "Drop them", "Cancel") is null or "Cancel") return;
            try { if (entry.Changed != null) File.Delete(entry.Changed); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { status.Text = "Not done: " + ex.Message; return; }
            unsaved.Remove(entry.Name);
            Reload();
            status.Text = $"{entry?.Name} is as in the game again.";
        }

        // ---- writing

        static readonly Regex Quoted = new("\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.CultureInvariant);

        TalkPart PartAt(int line) => file.Steps.LastOrDefault(s => s.Line <= line);
        string LineText(int n) => ed.Document.GetText(ed.Document.GetLineByNumber(n));
        static int IndentOf(string l) => l.Length - l.TrimStart(' ').Length;

        /// <summary>Who speaks near the cursor.</summary>
        string Speaker()
        {
            int line = ed.TextArea.Caret.Line;
            var near = TalkFile.All(PartAt(line)?.Body).OfType<TalkSay>().Where(s => s.Person != "Avatar").OrderBy(s => Math.Abs(s.Line - line)).FirstOrDefault();
            return near?.Person ?? (file.Persons.Count > 0 ? file.Persons[0].Name : "speaker");
        }

        /// <summary>Puts lines under the one at the cursor (above it when nothing may follow it), indented like it, and selects a part of them.</summary>
        void Insert(string text, string select)
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            var at = ed.Document.GetLineByNumber(ed.TextArea.Caret.Line);
            // an empty line belongs to what is above it
            while (at.PreviousLine != null && ed.Document.GetText(at).Trim().Length == 0) at = at.PreviousLine;
            string l = ed.Document.GetText(at), word = l.TrimStart().Split(' ', '#')[0];
            int indent = IndentOf(l);
            if (indent == 0 && word is not ("step" or "before")) { status.Text = "Put the cursor into a step first."; return; }
            bool opens = word is "step" or "before" or "if" or "else" or "option" or "case" or "other" or "random" or "select";
            bool last = word is "ask" or "end" or "go" or "wait" or "quit" or "same";
            if (word is "random" or "select") { status.Text = "Put the cursor into one of the options first."; return; }
            string pad = new(' ', opens ? indent + 4 : indent);
            string block = string.Join("\n", text.Split('\n').Select(x => pad + x));
            int offset = last ? at.Offset : at.EndOffset;
            ed.Document.Insert(offset, last ? block + "\n" : "\n" + block);
            int found = ed.Document.Text.IndexOf(select, offset, StringComparison.Ordinal);
            if (found >= 0) { GoTo(found + select.Length); ed.Select(found, select.Length); }
        }

        EmoteWindow emotes;

        /// <summary>The gestures, shown on the person who speaks at the cursor.</summary>
        void OpenEmotes()
        {
            string line = LineText(ed.TextArea.Caret.Line), who = line.TrimStart().StartsWith("reply", StringComparison.Ordinal) ? "Avatar" : line.Split(':', '[')[0].Trim();
            int person = who == "Avatar" ? 0 : file.Persons.Where(p => p.Name == who).Select(p => (int?)p.Number).FirstOrDefault() ?? entry?.Person ?? 0;
            string had = System.Text.RegularExpressions.Regex.Matches(line, @"\[(?:first )?(\w+)").Select(m => m.Groups[1].Value).LastOrDefault(TalkWords.Gestures.ContainsKey);
            if (emotes == null)
            {
                emotes = new EmoteWindow(host, PutEmote);
                emotes.Closed += (o, e) => emotes = null;
                emotes.Show(this);
            }
            emotes.Show(person, had);
            emotes.Activate();
        }

        void PutEmote(string word)
        {
            var at = ed.Document.GetLineByNumber(ed.TextArea.Caret.Line);
            string l = ed.Document.GetText(at);
            if (TalkWords.WithGesture(l, word) is not string changed) { status.Text = "Put the cursor on a line somebody says, or on a reply, first."; return; }
            ed.Document.Replace(at, changed);
            ed.TextArea.Caret.Offset = at.EndOffset;
            status.Text = $"[{word}] is on the line now.";
        }

        int FreeStep()
        {
            var used = file.Steps.SelectMany(s => s.Numbers).ToHashSet();
            // 1 to 3, 99 and those from 100 on mean something to the game
            int n = used.Where(x => x is > 3 and < 99).DefaultIfEmpty(3).Max() + 1;
            if (n >= 99) n = Enumerable.Range(4, 95).Where(x => !used.Contains(x)).DefaultIfEmpty(Math.Max(256, used.Max() + 1)).First();
            return n;
        }

        int InsertStep(bool select = true)
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return 0; }
            Check();
            int n = FreeStep();
            var part = PartAt(ed.TextArea.Caret.Line) ?? file.Steps.LastOrDefault();
            int end = part != null ? ed.Document.GetLineByNumber(part.LastLine).EndOffset : ed.Document.TextLength;
            string text = $"\n\nstep {n}\n    {Speaker()}: \"New line.\"\n    end";
            ed.Document.Insert(end, text);
            Check();
            if (select) { int at = ed.Document.Text.IndexOf("New line.", end, StringComparison.Ordinal); GoTo(at + 9); ed.Select(at, 9); }
            return n;
        }

        void InsertReply()
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            Check();
            if (PartAt(ed.TextArea.Caret.Line) == null) { status.Text = "Put the cursor into a step first."; return; }
            ed.Document.BeginUpdate();
            int n;
            try { n = InsertStep(false); }
            finally { ed.Document.EndUpdate(); }
            Insert($"reply \"New reply.\" -> {n}", "New reply.");
        }

        void Reword()
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            var at = ed.Document.GetLineByNumber(ed.TextArea.Caret.Line);
            string l = ed.Document.GetText(at);
            var q = Quoted.Match(l);
            if (!q.Success) { status.Text = "The line at the cursor has no text."; return; }
            if (l.TrimStart().StartsWith("journal", StringComparison.Ordinal))
            {
                GoTo(at.Offset + q.Index + 1);
                ed.Select(at.Offset + q.Index + 1, q.Length - 2);
                status.Text = "Write the new words over these. A journal entry has no voice, so its text needs no \"=>\".";
                return;
            }
            var after = Quoted.Match(l, q.Index + q.Length);
            if (l[(q.Index + q.Length)..].TrimStart().StartsWith("=>", StringComparison.Ordinal) && after.Success) { GoTo(at.Offset + after.Index + 1); ed.Select(at.Offset + after.Index + 1, after.Length - 2); return; }
            var key = file.Keys().FirstOrDefault(k => k.Line == at.LineNumber).Key;
            if (key != null && !originalKeys.Contains(key)) { status.Text = "This text is yours already: just change it."; GoTo(at.Offset + q.Index + 1); return; }
            int put = at.Offset + q.Index + q.Length;
            ed.Document.Insert(put, " => " + q.Value);
            GoTo(put + 5);
            ed.Select(put + 5, q.Length - 2);
            status.Text = "Write the new words. The character still speaks the original ones.";
        }

        async Task InsertPerson()
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            var box = new TextBox { PlaceholderText = "Filter: name or number", FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
            var people = new ListBox { FontSize = 12, Height = 300 };
            void Fill() => people.ItemsSource = host.People.Where(p => string.IsNullOrWhiteSpace(box.Text) || p.Name.Contains(box.Text.Trim(), StringComparison.OrdinalIgnoreCase) || p.Number.ToString(CultureInfo.InvariantCulture) == box.Text.Trim())
                .Select(p => $"{p.Number}  {p.Name}").ToList();
            box.TextChanged += (o, e) => Fill();
            Fill();
            var add = new Button { Content = "Add", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            string picked = null;
            var dlg = new Window
            {
                Title = "Person", Width = 340, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(12), Children = { box, people, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Children = { add, cancel } } } },
            };
            void Take() { picked = people.SelectedItem as string ?? (people.ItemCount == 1 ? (people.ItemsSource as List<string>)?[0] : null); if (picked != null) dlg.Close(); }
            add.Click += (o, e) => Take();
            people.DoubleTapped += (o, e) => Take();
            cancel.Click += (o, e) => { picked = null; dlg.Close(); };
            await dlg.ShowDialog(this);
            if (picked == null) return;
            int number = int.Parse(picked.Split(' ')[0], CultureInfo.InvariantCulture);
            if (number == 0) { status.Text = "The Avatar needs no line of their own: write Avatar."; return; }
            if (file.Persons.FirstOrDefault(p => p.Number == number).Name is string there) { status.Text = $"They are in the file already, as {there}."; return; }
            string word = Regex.Replace(picked[(picked.IndexOf(' ') + 2)..], "[^A-Za-z0-9_]", "");
            if (word.Length == 0 || char.IsDigit(word[0])) word = "Person" + word;
            while (word is "Avatar" or "speaker" || file.Persons.Any(p => p.Name == word)) word += number;
            int line = Enumerable.Range(1, ed.Document.LineCount).LastOrDefault(n => Regex.IsMatch(LineText(n), "^(conversation|program|person) "));
            if (line == 0) { status.Text = "The file has no line \"program\" to put them under."; return; }
            ed.Document.Insert(ed.Document.GetLineByNumber(line).EndOffset, $"\nperson {word} = {number}");
            Check();
            status.Text = $"{word} can speak now: {word}: \"…\"";
        }

        // ---- the trial

        void TryHere()
        {
            Check();
            var part = PartAt(ed.TextArea.Caret.Line);
            string n = part == null || part.Other ? "1" : part.Numbers.FirstOrDefault(1).ToString(CultureInfo.InvariantCulture);
            startAt.Text = n;
            Start(n);
        }

        void Start(string at)
        {
            if (entry == null) { status.Text = "Pick a conversation first."; return; }
            Check();
            side.SelectedIndex = 1;
            if (!file.Usable) { status.Text = "Correct the mistakes first: " + file.Problems.First(p => !p.Warning); return; }
            if (!int.TryParse(at?.Trim(), out int step) || file.Step(step) == null) { status.Text = $"There is no step {at}."; return; }
            run = new ConversationRun(file);
            foreach (var (k, v) in known) run.Facts[k] = v;
            run.Start(step);
            ShowRun();
        }

        void ShowRun()
        {
            said.Children.Clear();
            foreach (var s in run.Log)
            {
                var t = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Cursor = new Cursor(StandardCursorType.Hand) };
                if (s.Who != null) t.Inlines.Add(new Avalonia.Controls.Documents.Run(s.Who + ": ") { FontWeight = FontWeight.SemiBold });
                t.Inlines.Add(new Avalonia.Controls.Documents.Run(s.Text) { FontStyle = s.Who == null ? FontStyle.Italic : FontStyle.Normal });
                if (s.Who == null) t.Opacity = 0.75;
                int line = s.Line;
                t.PointerPressed += (o, e) => GoToLine(line);
                said.Children.Add(t);
            }
            if (run.Now == ConversationRun.State.Over) said.Children.Add(new TextBlock { Text = "The conversation is over.", FontSize = 12, FontWeight = FontWeight.SemiBold });
            choices.Children.Clear();
            for (int i = 0; i < run.Choices.Count && run.Now == ConversationRun.State.Asks; i++)
            {
                int n = i;
                var b = new Button { Content = new TextBlock { Text = $"{run.Choices[i].Text}  → {run.Choices[i].Step}", TextWrapping = TextWrapping.Wrap, FontSize = 12 }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3) };
                b.Click += (o, e) =>
                {
                    foreach (var (k, v) in known) run.Facts[k] = v;
                    run.Choose(n);
                    ShowRun();
                };
                choices.Children.Add(b);
            }
            foreach (var (k, v) in run.Facts) known[k] = v;
            ShowFacts();
            Dispatcher.UIThread.Post(saidScroll.ScrollToEnd, DispatcherPriority.Background);
        }

        bool OnlyMine => fade.SelectedIndex == 2;

        void Know(string key, int? value)
        {
            if (value is int v) { known[key] = v; setByHand.Add(key); }
            else { known.Remove(key); setByHand.Remove(key); if (key == "hour") known[key] = 12; }
            Fade();
        }

        /// <summary>Greys what cannot come up.</summary>
        void Fade()
        {
            fader.Lines = new HashSet<int>();
            faded.IsVisible = false;
            if (fade.SelectedIndex > 0 && file.Steps.Count > 0)
            {
                fader.Lines = ConversationReach.Never(file, ConversationReach.Starts(file), k => OnlyMine && !setByHand.Contains(k) ? null : known.GetValueOrDefault(k));
                int all = file.Steps.Sum(p => TalkFile.All(p.Body).Count(l => l is TalkSay or TalkReply)), gone = file.Steps.Sum(p => TalkFile.All(p.Body).Count(l => l is TalkSay or TalkReply && fader.Lines.Contains(l.Line)));
                faded.Text = $"{gone} of {all} lines and replies cannot come up." + (OnlyMine ? " What you have not set may be either way." : "");
                faded.IsVisible = true;
            }
            ed.TextArea.TextView.Redraw();
        }

        void ShowFacts()
        {
            facts.Children.Clear();
            foreach (var f in file.Facts().OrderBy(f => f.Flag < 0).ThenBy(f => f.Flag).ThenBy(f => f.Key, StringComparer.Ordinal))
            {
                if (f.Key.StartsWith("random ", StringComparison.Ordinal)) continue;
                known.TryGetValue(f.Key, out int now);
                string label = f.Flag >= 0 && shownNames.Of("flag", f.Flag) is string word ? $"{f.Key} ({word})" : f.Key;
                if (f.YesNo)
                {
                    var box = new CheckBox { Content = new TextBlock { Text = label, FontSize = 12, TextWrapping = TextWrapping.Wrap }, IsThreeState = OnlyMine, IsChecked = OnlyMine && !setByHand.Contains(f.Key) ? null : now != 0, MinHeight = 22 };
                    box.IsCheckedChanged += (o, e) => Know(f.Key, box.IsChecked is bool b ? b ? 1 : 0 : null);
                    facts.Children.Add(box);
                }
                else
                {
                    var box = new TextBox { Text = OnlyMine && !setByHand.Contains(f.Key) ? "" : now.ToString(CultureInfo.InvariantCulture), FontSize = 12, Width = 70, MinHeight = 22, Padding = new Thickness(4, 1) };
                    box.TextChanged += (o, e) => { if (int.TryParse(box.Text, out int v)) Know(f.Key, v); else if (OnlyMine && string.IsNullOrWhiteSpace(box.Text)) Know(f.Key, null); };
                    facts.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { box, new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center } } });
                }
            }
            if (facts.Children.Count == 0) facts.Children.Add(new TextBlock { Text = "This conversation asks nothing of the game.", FontSize = 12, Opacity = 0.75 });
            Fade();
        }

        async Task<string> Ask(string text, params string[] answers)
        {
            string answer = null;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            var dlg = new Window { Title = "Conversations", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            foreach (var a in answers)
            {
                var b = new Button { Content = a, IsDefault = a == answers[0], IsCancel = a == "Cancel" };
                b.Click += (o, e) => { answer = a; dlg.Close(); };
                buttons.Children.Add(b);
            }
            dlg.Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, FontSize = 13 }, buttons } };
            await dlg.ShowDialog(this);
            return answer;
        }
    }

    /// <summary>Greys lines, after the colours.</summary>
    sealed class TalkFader : DocumentColorizingTransformer
    {
        public HashSet<int> Lines = new();
        protected override void ColorizeLine(DocumentLine line)
        {
            if (!Lines.Contains(line.LineNumber) || line.Length == 0) return;
            var grey = Scheme.Pick("#5A5A5A", "#B9B9B9");
            ChangeLinePart(line.Offset, line.EndOffset, el => el.TextRunProperties.SetForegroundBrush(grey));
        }
    }

    /// <summary>Colours of a conversation file: words of the format, texts, numbers, gestures and remarks.</summary>
    sealed class TalkColorizer : DocumentColorizingTransformer
    {
        static readonly Regex Parts = new(
            "(?<text>\"(?:[^\"\\\\]|\\\\.)*\"?)|(?<remark>#.*$|\\([A-Za-z_][^()]*\\)|\\(\\))|(?<gesture>\\[[^\\]\"]*\\])|(?<number>(?<![\\w])(?:0x[0-9A-Fa-f]+|\\d+)(?!\\w))|" +
            "(?<word>^\\s*(?:conversation|program|person|name|step|before|if|else if|else|random|option|select|case|other|reply|more reply|ask|end|go|next|same as step|wait|quit|nothing|show replies|question|journal|input|let)\\b|(?<![\\w])(?:and|or|not|once|weight|chance)(?!\\w))",
            RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

        protected override void ColorizeLine(DocumentLine line)
        {
            foreach (Match m in Parts.Matches(CurrentContext.Document.GetText(line)))
            {
                var brush = m.Groups["text"].Success ? Scheme.Pick("#D9A97E", "#8A4B1C") : m.Groups["remark"].Success ? Scheme.Pick("#7C8A74", "#66705C")
                    : m.Groups["gesture"].Success ? Scheme.Pick("#C895F2", "#7A3DB8") : m.Groups["number"].Success ? Scheme.Pick("#A8C99A", "#2B7A31") : Scheme.Pick("#7FB6E0", "#2F6DA8");
                ChangeLinePart(line.Offset + m.Index, line.Offset + m.Index + m.Length, el => el.TextRunProperties.SetForegroundBrush(brush));
            }
        }
    }
}
