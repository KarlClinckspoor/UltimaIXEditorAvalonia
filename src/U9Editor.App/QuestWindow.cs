using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Game > Quests and story flags: where each flag is set and asked, and everything of a quest together: people, things, items.</summary>
    public sealed class QuestWindow : Window
    {
        readonly MainWindow main;
        readonly ComboBox questBox = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch }, kind = new() { FontSize = 12, MinWidth = 190 };
        readonly TextBox filter = new() { FontSize = 12, PlaceholderText = "Flag: name or number" }, name = new() { FontSize = 12, PlaceholderText = "Name of the quest" }, notes = new() { FontSize = 12, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 74, PlaceholderText = "Notes" },
            flagName = new() { FontSize = 12, Width = 210, PlaceholderText = "NAME_IN_CAPITALS" };
        readonly CheckBox onlyIts = new() { Content = "Only the flags of this quest", FontSize = 12 };
        readonly ListBox flags = new() { FontSize = 12 }, uses = new() { FontSize = 12 };
        readonly TextBlock head = Words(""), beside = Words(""), said = Words("Reading all maps, scripts and conversations…");
        readonly Button fresh = new() { Content = "New quest" }, delete = new() { Content = "Delete" }, put = new() { Content = "Put into the quest" }, putBeside = new() { Content = "Put these in too" }, whole = new() { Content = "Whole quest" },
            newFlag = new() { Content = "New flag" }, nameIt = new() { Content = "Name it" }, go = new() { Content = "Go there" }, addThing = new() { Content = "Add the selected object" }, takeOut = new() { Content = "Take out of the quest" }, again = new() { Content = "Read again" };
        readonly StackPanel questPart;
        FlagUses found;
        List<Quest> quests = new();
        bool filling, sure;

        sealed record FlagRow(int Flag, string Title, string Text, bool In);
        sealed record UseRow(string Title, string Text, FlagUse Use, QuestThing Thing = null);

        static TextBlock Words(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        static StackPanel Line(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; p.Children.AddRange(c); return p; }

        public QuestWindow(MainWindow main)
        {
            this.main = main;
            Title = "Quests and story flags";
            Width = 1040; Height = 700; MinWidth = 860; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Quests and story flags");
            static StackPanel Two(string title, string text, bool strong = false) => new()
            {
                Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } },
            };
            flags.ItemTemplate = new FuncDataTemplate<FlagRow>((r, _) => r == null ? new TextBlock() : Two((r.In ? "◆ " : "") + r.Title, r.Text));
            uses.ItemTemplate = new FuncDataTemplate<UseRow>((r, _) => r == null ? new TextBlock() : Two(r.Title, r.Text));
            foreach (var l in new[] { flags, uses }) ScrollViewer.SetHorizontalScrollBarVisibility(l, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            kind.ItemsSource = new[] { "Everything", "People", "Things and places", "Items" };
            kind.SelectedIndex = 0;
            kind.SelectionChanged += (_, _) => FillUses();
            filter.TextChanged += (_, _) => FillFlags();
            onlyIts.IsCheckedChanged += (_, _) => { if (!filling) FillFlags(); };
            questBox.SelectionChanged += (_, _) => { if (!filling) { onlyIts.IsChecked = Open?.Flags.Count > 0; ShowQuest(); } };
            flags.SelectionChanged += (_, _) => { if (!filling) { ShowFlag(); FillUses(); } };
            uses.SelectionChanged += (_, _) => Ready();
            uses.DoubleTapped += async (_, _) => await Go();
            go.Click += async (_, _) => await Go();
            whole.Click += (_, _) => flags.SelectedItem = null;
            fresh.Click += (_, _) => { var q = new Quest { Name = Enumerable.Range(1, 999).Select(n => $"Quest {n}").First(n => quests.All(q => q.Name != n)) }; quests.Add(q); Save(); FillQuests(q); name.Focus(); name.SelectAll(); };
            delete.Click += (_, _) =>
            {
                if (Open is not { } q) return;
                if (!sure) { sure = true; said.Text = $"Press Delete again to delete \"{q.Name}\". Its flags, people and things stay in the game."; return; }
                quests.Remove(q);
                Save();
                FillQuests(null);
                said.Text = "Deleted.";
            };
            name.LostFocus += (_, _) => Rename();
            name.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Rename(); };
            notes.LostFocus += (_, _) => { if (Open is { } q && q.Notes != (notes.Text ?? "")) { q.Notes = notes.Text ?? ""; Save(); } };
            put.Click += (_, _) => { if (Open is { } q && Flag is int f) { if (!q.Flags.Remove(f)) { q.Flags.Add(f); q.Flags.Sort(); } Save(); FillFlags(); } };
            putBeside.Click += (_, _) => { if (Open is { } q && Flag is int f) { q.Flags = q.Flags.Union(found.Beside(f)).Append(f).Distinct().Order().ToList(); Save(); FillFlags(); } };
            addThing.Click += (_, _) =>
            {
                if (Open is not { } q) return;
                if (main.ThingForQuest() is not { } t) { said.Text = "Select one object or person in the view first."; return; }
                if (!q.Things.Contains(t)) q.Things.Add(t);
                Save();
                flags.SelectedItem = null;
                FillUses();
            };
            takeOut.Click += (_, _) => { if (Open is { } q && uses.SelectedItem is UseRow { Thing: { } t }) { q.Things.Remove(t); Save(); FillUses(); } };
            newFlag.Click += (_, _) =>
            {
                int f = found.Free(n => main.FlagName(n) != null || quests.Any(q => q.Flags.Contains(n)));
                if (f < 0) { said.Text = "All flags a script can reach are taken."; return; }
                if (Open is { } q) { q.Flags.Add(f); q.Flags.Sort(); Save(); }
                filter.Text = "";
                FillFlags(f);
                flagName.Focus();
                said.Text = $"Flag {f} is free: nothing here uses it. Give it a name; scripts then say global[THAT_NAME] = 1.";
            };
            nameIt.Click += (_, _) => { if (Flag is int f) { said.Text = main.NameFlag(f, flagName.Text?.Trim() ?? ""); FillFlags(f); } };
            again.Click += async (_, _) => await ReadAll();
            ToolTip.SetTip(putBeside, "The flags that stand most often in the same script, or the same step of a conversation");
            ToolTip.SetTip(newFlag, "A flag that scripts can reach (481 to 511), without a name and not used in any script or conversation");
            ToolTip.SetTip(addThing, "What belongs to the quest without using its flags");

            questPart = new StackPanel { Spacing = 6, Children = { name, notes, onlyIts } };
            var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { questBox, Line(fresh, delete), questPart, filter } };
            var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { Line(put, newFlag), Line(flagName, nameIt), beside, putBeside } };
            var left = new DockPanel { Width = 330, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            left.Children.Add(top);
            left.Children.Add(bottom);
            left.Children.Add(flags);
            var rightTop = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { Line(kind, whole, again), head } };
            var rightBottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { Line(go, addThing, takeOut), said } };
            DockPanel.SetDock(rightTop, Dock.Top);
            DockPanel.SetDock(rightBottom, Dock.Bottom);
            var right = new DockPanel { Children = { rightTop, rightBottom, uses } };
            DockPanel.SetDock(left, Dock.Left);
            Content = new DockPanel { Margin = new Thickness(14), Children = { left, right } };
            questPath = main.QuestPath;
            onDisk.Note(questPath);
            try { quests = QuestFile.Load(questPath); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { said.Text = ex.Message; fresh.IsEnabled = false; }
            FillQuests(null);
        }

        readonly string questPath;
        readonly FileStamps onDisk = new();

        Quest Open => questBox.SelectedItem as Quest;
        int? Flag => (flags.SelectedItem as FlagRow)?.Flag;

        void Save()
        {
            sure = false;
            if (onDisk.Changed(new[] { questPath }).Count > 0) { said.Text = "Not kept: another editor has changed the quests since. Close this window and open it again to see them."; return; }
            try { QuestFile.Save(questPath, quests); onDisk.Note(questPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { said.Text = "The quests cannot be saved: " + ex.Message; }
        }

        void Rename()
        {
            if (filling || Open is not { } q || name.Text?.Trim() is not { Length: > 0 } n || n == q.Name) return;
            q.Name = n;
            Save();
            FillQuests(q);
        }

        void FillQuests(Quest select)
        {
            filling = true;
            questBox.ItemsSource = new object[] { "All story flags" }.Concat(quests.OrderBy(q => q.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();
            questBox.SelectedItem = (object)select ?? "All story flags";
            onlyIts.IsChecked = select?.Flags.Count > 0;
            filling = false;
            ShowQuest();
        }

        void ShowQuest()
        {
            sure = false;
            questPart.IsVisible = Open != null;
            name.Text = Open?.Name;
            notes.Text = Open?.Notes;
            FillFlags(null, keep: false);
        }

        internal async Task ReadAll()
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            string what = said.Text;
            said.Text = "Reading all maps, scripts and conversations…";
            try
            {
                (found, string left) = await main.ReadFlagUses();
                said.Text = left ?? "";
                FillFlags();
            }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "Not read: " + ex.Message; }
            finally { again.IsEnabled = true; Ready(); }
        }

        void FillFlags(int? select = null, bool keep = true)
        {
            if (found == null) { Ready(); return; }
            select ??= keep ? Flag : null;
            string q = filter.Text?.Trim() ?? "";
            bool only = Open != null && onlyIts.IsChecked == true;
            var rows = new List<FlagRow>();
            foreach (int f in found.Flags.Union(Open?.Flags ?? new()).Union(select is int s ? new[] { s } : Array.Empty<int>()).Distinct().Order())
            {
                bool isIn = Open?.Flags.Contains(f) == true;
                if (only && !isIn && f != select) continue;
                string n = main.FlagName(f);
                if (q.Length > 0 && f != select && !(int.TryParse(q, out _) ? f.ToString().StartsWith(q, StringComparison.Ordinal) : q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => n?.Contains(w, StringComparison.OrdinalIgnoreCase) == true))) continue;
                int set = found.Of(f).Count(u => u.Kind != FlagUseKind.Asks), ask = found.Of(f).Count() - set;
                rows.Add(new FlagRow(f, $"{f}  {n ?? "(no name)"}", $"set in {Places(set)}, asked in {Places(ask)}", isIn));
            }
            filling = true;
            flags.ItemsSource = rows;
            flags.SelectedItem = rows.FirstOrDefault(r => r.Flag == select);
            filling = false;
            if (flags.SelectedItem != null) flags.ScrollIntoView(flags.SelectedItem);
            ShowFlag();
            FillUses();
        }

        static string Places(int n) => n == 1 ? "1 place" : $"{n} places";

        void ShowFlag()
        {
            flagName.Text = Flag is int f ? main.FlagName(f) ?? "" : "";
            var with = Flag is int g && found != null ? found.Beside(g) : Array.Empty<int>();
            beside.Text = with.Count == 0 ? "" : "Often together with: " + string.Join(", ", with.Select(FlagInWords));
            put.Content = Flag is int h && Open?.Flags.Contains(h) == true ? "Take out of the quest" : "Put into the quest";
            Ready();
        }

        string FlagInWords(int f) => main.FlagName(f) is { } n ? $"{f} {n}" : $"{f}";

        void FillUses()
        {
            if (found == null) return;
            var of = Flag is int f ? new List<int> { f } : Open?.Flags ?? new List<int>();
            head.Text = Flag is int g ? $"Flag {FlagInWords(g)}" : Open != null ? $"All of \"{Open.Name}\": {of.Count} flag{(of.Count == 1 ? "" : "s")}" : "Pick a flag at the left.";
            var list = of.SelectMany(found.Of).ToList();
            var rows = new List<UseRow>();
            if (kind.SelectedIndex != 3)
            {
                string key(FlagUse u) => u.Talk != null ? (kind.SelectedIndex == 1 ? u.Talk : $"{u.Talk}|{u.Step}") : u.Object != null ? $"{u.Map}|{u.Object.FileOffset}" : $"s{u.Script}";
                foreach (var x in list.GroupBy(key))
                {
                    var u = x.First();
                    bool person = u.Talk != null || u.Object?.Type is > 0 and <= TypeCatalog.LastCreature;
                    if (kind.SelectedIndex == 1 && !person || kind.SelectedIndex == 2 && person) continue;
                    rows.Add(new UseRow(Whose(u, kind.SelectedIndex == 1), What(x), u));
                }
            }
            else
                foreach (var x in of.SelectMany(i => found.Items.Where(t => t.Flag == i)).GroupBy(t => t.Type).OrderBy(g => main.Called(g.Key)))
                    rows.Add(new UseRow(main.Called(x.Key), Upper(string.Join("; ", x.Select(t => $"{t.How} {Whose(t.Where, false)}").Distinct().Take(6))) + ".", x.First().Where));
            if (Flag == null && Open != null)
                foreach (var t in Open.Things)
                {
                    bool person = t.Type <= TypeCatalog.LastCreature;
                    if (kind.SelectedIndex == 0 || kind.SelectedIndex == 1 && person || kind.SelectedIndex == 2 && !person)
                        rows.Add(new UseRow(FormattableString.Invariant($"{main.Called(t.Type)}, map {t.Map} at ({t.X / 128.0:0.#}, {t.Y / 128.0:0.#})"), "Added by you.", null, t));
                }
            uses.ItemsSource = rows;
            if (rows.Count == 0 && Flag == null && Open is { Flags.Count: 0 }) head.Text += ". Pick a flag at the left and put it into the quest, or add an object.";
            else if (rows.Count == 0 && (Flag != null || Open != null)) head.Text += kind.SelectedIndex == 0 ? ". No script and no conversation uses it; the program itself may." : ". Nothing of this kind.";
            Ready();
        }

        static string Upper(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

        string Whose(FlagUse u, bool wholeTalk) => u.Talk != null ? $"{u.Talk}{(u.Person > 0 ? $" ({u.Person})" : "")}{(wholeTalk ? "" : u.Step > 0 ? $", step {u.Step}" : ", before every step")}"
            : u.Object != null ? FormattableString.Invariant($"{main.Called(u.Object.Type)}, map {u.Map} at ({u.Object.PointX:0.#}, {u.Object.PointRow:0.#})") : $"Script {u.Script}, which nothing on a map has";

        string What(IEnumerable<FlagUse> x)
        {
            string Of(FlagUseKind k, string word) => x.Where(u => u.Kind == k).Select(u => FlagInWords(u.Flag)).Distinct().ToList() is { Count: > 0 } l ? Flag != null ? word + " it" : $"{word} {string.Join(", ", l)}" : null;
            string t = string.Join("; ", new[] { Of(FlagUseKind.Sets, "sets"), Of(FlagUseKind.Clears, "clears"), Of(FlagUseKind.Asks, "asks for") }.Where(s => s != null));
            string j = string.Join(" ", x.Where(u => u.Journal != null).Select(u => $"Journal: \"{u.Journal}\"").Distinct());
            var s = x.Select(u => u.Script).Where(n => n > 0).Distinct().ToList();
            return Upper(t) + "." + (s.Count > 0 ? $" Script {string.Join(", ", s)}." : "") + (j.Length > 0 ? " " + j : "");
        }

        void Ready()
        {
            bool quest = Open != null, flag = Flag != null;
            put.IsEnabled = quest && flag;
            putBeside.IsEnabled = quest && flag && beside.Text?.Length > 0;
            putBeside.IsVisible = beside.IsVisible = beside.Text?.Length > 0;
            nameIt.IsEnabled = flagName.IsEnabled = flag;
            newFlag.IsEnabled = found != null;
            whole.IsEnabled = quest && flag;
            delete.IsEnabled = addThing.IsEnabled = quest;
            go.IsEnabled = uses.SelectedItem != null;
            takeOut.IsEnabled = uses.SelectedItem is UseRow { Thing: not null };
        }

        async Task Go()
        {
            if (uses.SelectedItem is not UseRow r) return;
            if (r.Thing != null) main.GoToQuestThing(r.Thing);
            else if (r.Use.Talk != null) await main.GoToTalk(r.Use.Talk, r.Use.Line);
            else if (r.Use.Object != null) main.GoToObject(r.Use.Map, r.Use.Object);
            else main.OpenScript(r.Use.Script);
        }
    }

    public partial class MainWindow
    {
        QuestWindow questWindow;
        internal string QuestPath => QuestFile.PathFor(Settings.Folder, game.Root);

        async void OnQuests(object sender, RoutedEventArgs e)
        {
            if (game == null || triggerScripts == null) { StatusText.Text = "Open a game folder first."; return; }
            if (questWindow != null) { questWindow.Activate(); return; }
            questWindow = new QuestWindow(this);
            questWindow.Closed += (_, _) => questWindow = null;
            questWindow.Show(this);
            await questWindow.ReadAll();
        }

        internal string FlagName(int flag) => triggerNames?.GlobalName(flag);

        /// <summary>Names a flag in the user's names file, for scripts and this window.</summary>
        internal string NameFlag(int flag, string to)
        {
            if (!Regex.IsMatch(to, "^[A-Z][A-Z0-9_]*$")) return "A name has capitals, digits and _ and begins with a letter.";
            if (triggerNames.TryGlobal(to, out int other) && other != flag) return $"Flag {other} has that name.";
            try { triggerNames.SetGlobal(flag, to); } catch (ArgumentException ex) { return ex.Message; }
            ((IScriptHost)this).SaveNames();
            return $"Flag {flag} is {to} now, in scripts as well. In a conversation of a mod, write: name flag {to} = {flag}.";
        }

        /// <summary>The uses on all maps with what is not saved yet; and in words, what was left out.</summary>
        internal async Task<(FlagUses, string)> ReadFlagUses()
        {
            var live = OpenEditors.Where(x => x is { HasChanges: true, Nonfixed: not null }).ToDictionary(x => x.MapNumber, x => x.Nonfixed.ToBytes());
            var (g, scripts, tool, mod, mods) = (game, triggerScripts.Copy(), TalkTool, settings.TalkMod, TextModsFolderOf(game.Root));
            return await Task.Run(() =>
            {
                var files = new List<(string, int, TalkFile)>();
                string left = null;
                string originals = ConversationFiles.FindOriginals(g.Root, tool, ConversationFiles.DefaultCache);
                if (originals == null) left = "Without the conversations: the Linux port takes them out of the game. Open Game > Conversations once to show where it is.";
                else
                {
                    var talks = new ConversationFiles(originals, mods);
                    var names = talks.Names();
                    foreach (var t in talks.List(mod != null && talks.Mods().Contains(mod) ? mod : null)) files.Add((t.Name, t.Person, TalkFile.Read(File.ReadAllText(t.Changed ?? t.Original), names)));
                }
                return (new FlagUses(g.Maps().Select(m => (m.Number, live.TryGetValue(m.Number, out var b) ? ObjectMap.Read(b, ObjectFileKind.Nonfixed)
                    : GamePaths.Find(g.Root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)).ToList(), scripts, files), left);
            });
        }

        internal QuestThing ThingForQuest() => Chosen.Count == 1 && Chosen[0].Source is var o ? new QuestThing(editor.MapNumber, o.Type, o.MapX, o.MapY, o.Z, "") : null;

        internal void GoToObject(int map, MapObject o)
        {
            GoTo(map, (float)o.PointX, (float)o.PointRow, null);
            if (current?.Number == map && editor?.Objects.All.FirstOrDefault(s => !s.Source.Removed && s.Kind == o.Map.Kind && s.Source.Type == o.Type && s.Source.Z == o.Z && s.Source.MapX == o.MapX && s.Source.MapY == o.MapY) is { } there) View.SelectObject(there);
            Activate();
        }

        internal void GoToQuestThing(QuestThing t)
        {
            GoTo(t.Map, t.X / 128f, t.Y / 128f, null);
            if (current?.Number != t.Map || editor == null) return;
            long Far(SceneObject s) { long dx = s.Source.MapX - t.X, dy = s.Source.MapY - t.Y, dz = s.Source.Z - t.Z; return dx * dx + dy * dy + dz * dz; }
            if (editor.Objects.All.Where(s => !s.Source.Removed && s.Source.Type == t.Type).MinBy(Far) is { } there)
            {
                if (Far(there) > 0) GoTo(t.Map, (float)there.Source.PointX, (float)there.Source.PointRow, null);
                View.SelectObject(there);
            }
            else StatusText.Text = $"{Called(t.Type)} is not on this map any more.";
            Activate();
        }

        internal async Task GoToTalk(string name, int line)
        {
            await OpenConversations();
            conversationWindow?.OpenAt(name, line);
        }
    }
}
