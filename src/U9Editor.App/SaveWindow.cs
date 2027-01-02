using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using U9.Formats.Combat;
using U9.Formats.Saves;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>What the saved games window needs of the main window.</summary>
    public interface ISaveHost
    {
        /// <summary>The open game's folder, or null.</summary>
        string GameRoot { get; }
        string MapName(int map);
        /// <summary>The name the scripts window gives a story flag, or null.</summary>
        string FlagName(int flag);
        /// <summary>The place in the middle of the view, in points and object units; null when there is none.</summary>
        (int Map, double X, double Row, int Z)? Middle();
    }

    /// <summary>
    /// Game > Saved games: the saved games of the game folder, what is wrong with one and its repair, the Avatar's numbers and
    /// spells, the story flags, the journal, and putting the Avatar elsewhere.
    /// </summary>
    public sealed class SaveWindow : Window
    {
        sealed record Line(SaveEntry Save, string Text) { public override string ToString() => Text; }
        sealed record FlagLine(int Number, string Text) { public override string ToString() => Text; }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly (string Name, WeaponSkill Skill)[] Skills =
        {
            ("Bare hands", WeaponSkill.BareHands), ("One-handed", WeaponSkill.OneHanded), ("Two-handed", WeaponSkill.TwoHanded), ("Staff", WeaponSkill.Staff), ("Bow", WeaponSkill.Bow),
        };

        /// <summary>The spells of the spellbook; the two behind them are none a player casts.</summary>
        static readonly Spell[] Learnable = Spells.All.Where(s => s.Number <= 45).ToArray();

        readonly ISaveHost host;
        SaveEditing ed;
        bool filling, closeAnyway, asking;
        readonly List<Action> fill = new(), commit = new();

        readonly ListBox saves = new() { FontSize = 12 };
        readonly Button save = B("Save", "Writes over the file. The file as it was stays beside it, as .before-edit-1 and so on. (Ctrl+S)"),
            saveNew = B("Save as new", "Writes a new saved game with the next free number; the journal lists it as well"),
            undo = B("Undo", "Ctrl+Z"), redo = B("Redo", "Ctrl+Y"), repair = B("Repair", "Takes the ticked faults out of the saved game");
        readonly TextBlock status = T(12), title = T(16, true), where = T(12), file = T(11), noneWrong = T(12);
        readonly Image picture = new() { Width = 256, Height = 128, Stretch = Stretch.Fill };
        readonly TextBlock noPicture = T(11);
        readonly StackPanel faults = new() { Spacing = 2 };
        readonly List<(CheckBox Box, SaveFault Fault)> ticks = new();
        readonly DockPanel page = new() { IsVisible = false };
        readonly TextBlock nothing = T(13);
        readonly ListBox flags = new() { FontSize = 12, FontFamily = FontFamily.Parse("monospace") };
        readonly TextBox flagFilter = new() { FontSize = 12, PlaceholderText = "Filter: number or name" }, flagNumber = N(), flagValue = N();
        readonly CheckBox onlySet = new() { Content = "Only flags that are set", IsChecked = true, FontSize = 12 };
        readonly TextBox journal = new() { FontSize = 13, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        readonly TextBox toMap = N(), toX = N(), toRow = N(), toZ = N();
        readonly TextBlock toName = T(12);

        static TextBlock T(double size, bool bold = false) => new() { FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        static TextBlock T(string text, double size = 12, bool bold = false) { var t = T(size, bold); t.Text = text; return t; }
        static TextBox N() => new() { FontSize = 12, Width = 72 };
        static Button B(string text, string tip) { var b = new Button { Content = text, FontSize = 12 }; ToolTip.SetTip(b, tip); return b; }
        static StackPanel Row(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; p.Children.AddRange(c); return p; }

        public SaveWindow(ISaveHost host)
        {
            this.host = host;
            Title = "Saved games";
            Width = 1120; Height = 760; MinWidth = 820; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Saved games");

            var bar = new DockPanel { Margin = new Thickness(8, 8, 8, 6) };
            var buttons = Row(save, saveNew, undo, redo);
            buttons.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(buttons, Dock.Left);
            bar.Children.Add(buttons);
            bar.Children.Add(status);

            var open = B("Open a file…", "A saved game that lies elsewhere");
            var again = B("Refresh", "Reads the list of the game's saved games again");
            var left = new DockPanel { Width = 310, Margin = new Thickness(8, 0, 8, 8) };
            var foot = Row(open, again);
            foot.Margin = new Thickness(0, 6, 0, 0);
            DockPanel.SetDock(foot, Dock.Bottom);
            left.Children.Add(foot);
            left.Children.Add(saves);

            var head = new DockPanel { MinHeight = 156, Margin = new Thickness(0, 0, 0, 8) };
            noPicture.Text = "No picture in this saved game";
            noPicture.HorizontalAlignment = HorizontalAlignment.Center;
            var frame = new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = new Panel { Width = 256, Height = 128, Children = { noPicture, picture } } };
            DockPanel.SetDock(frame, Dock.Left);
            head.Children.Add(frame);
            file.Opacity = 0.7;
            repair.HorizontalAlignment = HorizontalAlignment.Left;
            head.Children.Add(new StackPanel { Spacing = 3, Children = { title, where, file, new TextBlock { Text = "Faults", FontSize = 13, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) }, noneWrong, faults, repair } });
            DockPanel.SetDock(head, Dock.Top);

            var tabs = new TabControl { Padding = new Thickness(0) };
            foreach (var (name, content) in new (string, Control)[] { ("Avatar", AvatarTab()), ("Story flags", FlagsTab()), ("Move the Avatar", MoveTab()), ("Journal", journal) })
                tabs.Items.Add(new TabItem { Header = name, Content = content, FontSize = 13 });
            page.Children.Add(head);
            page.Children.Add(tabs);
            nothing.Text = "Pick a saved game at the left, or open a file.";
            nothing.HorizontalAlignment = HorizontalAlignment.Center;

            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(bar);
            root.Children.Add(left);
            root.Children.Add(new Panel { Margin = new Thickness(0, 0, 8, 8), Children = { nothing, page } });
            Content = root;

            save.Click += (s, e) => SaveNow();
            saveNew.Click += (s, e) => SaveAsNew();
            undo.Click += (s, e) => { if (ed?.CanUndo == true) { ed.Undo(); Show("Undone."); } };
            redo.Click += (s, e) => { if (ed?.CanRedo == true) { ed.Redo(); Show("Done again."); } };
            repair.Click += (s, e) => Repair();
            again.Click += (s, e) => FillList();
            open.Click += async (s, e) =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a saved game", FileTypeFilter = new[] { new FilePickerFileType("Saved games of Ultima IX") { Patterns = new[] { "*.sav", "*.SAV", "*.before-edit-*" } } } });
                if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) Pick(path);
            };
            saves.SelectionChanged += (s, e) => { if (!filling && saves.SelectedItem is Line l && l.Save.Path != ed?.Path) Pick(l.Save.Path); };
            KeyDown += OnKey;
            Closing += OnClosing;
            FillList();
            Show(null);
            if (saves.ItemCount == 0)
                status.Text = host.GameRoot == null ? "No game folder is open: open a saved game with the button below." : "The game's folder savegame holds no saved games yet.";
        }

        // ---- the list

        void FillList()
        {
            bool was = filling;
            filling = true;
            try
            {
                var list = SaveFiles.List(SaveFiles.FolderOf(host.GameRoot));
                saves.ItemsSource = list.Select(s => new Line(s, s.Problem != null ? $"{s.Number}  cannot be opened"
                    : $"{s.Number}  {(s.Title.Length > 0 ? s.Title : "(no title)")}\n     {Map(s.Map)}, {s.Written:yyyy-MM-dd HH:mm}")).ToList();
                saves.SelectedItem = saves.Items.OfType<Line>().FirstOrDefault(l => l.Save.Path == ed?.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status.Text = "The saved games could not be listed: " + ex.Message; }
            finally { filling = was; }
        }

        string Map(int n) => host.MapName(n) is { Length: > 0 } name ? $"map {n} {name}" : $"map {n}";

        async void Pick(string path)
        {
            if (!await MayLeave("opening another")) { FillList(); return; }
            OpenFile(path);
        }

        public List<RecoveryPart> UnsavedParts() => ed?.UnsavedParts() ?? new();

        /// <summary>Opens the file a recovery copy's saved game came from and puts its changes in, unsaved.</summary>
        public void PutBack(RecoveryPart part)
        {
            if (!File.Exists(part.File)) throw new InvalidOperationException($"{part.File} is not there any more");
            OpenFile(part.File);
            if (ed?.Path != part.File) throw new InvalidOperationException($"{part.File} cannot be opened");
            ed.PutBack(part.Data);
            Show("Restored from a recovery copy. Not saved yet.");
        }

        void OpenFile(string path)
        {
            try
            {
                ed = SaveEditing.Open(path, host.GameRoot);
                toMap.Text = ed.Game.Map.ToString(Inv);
                var (x, y, z) = ed.Game.Place;
                toX.Text = (x / 128.0).ToString("0.0", Inv);
                toRow.Text = (y / 128.0).ToString("0.0", Inv);
                toZ.Text = z.ToString(Inv);
                Show(ed.LooksForBlows ? "Opened." : "Opened. Blows about to land are not looked for: that needs the game's folder open.");
            }
            catch (Exception ex) when (Expected(ex)) { status.Text = $"{Path.GetFileName(path)} was not opened: {ex.Message}"; }
            FillList();
        }

        static bool Expected(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FormatException or OverflowException;

        // ---- showing

        void Show(string said)
        {
            filling = true;
            try
            {
                bool any = ed != null;
                page.IsVisible = any;
                nothing.IsVisible = !any;
                save.IsEnabled = any && ed.HasChanges;
                saveNew.IsEnabled = any;
                undo.IsEnabled = any && ed.CanUndo;
                redo.IsEnabled = any && ed.CanRedo;
                Title = "Saved games" + (any ? $": {Path.GetFileName(ed.Path)}{(ed.HasChanges ? " *" : "")}" : "");
                if (said != null) status.Text = said;
                if (!any) return;
                var g = ed.Game;
                var (x, y, z) = g.Place;
                title.Text = SaveFiles.TitleOf(g) is { Length: > 0 } t ? t : "(no title)";
                where.Text = string.Create(Inv, $"{Map(g.Map)}, x {x / 128.0:0.0}, y {y / 128.0:0.0}, z {z}") + (ed.Bound != null ? $"\nAt the first step to {ed.Bound}" : "");
                file.Text = Path.GetFileName(ed.Path);
                ToolTip.SetTip(file, ed.Path);
                picture.Source = Decode();
                noPicture.IsVisible = picture.Source == null;
                ShowFaults();
                foreach (var f in fill) f();
                ShowFlags();
                journal.Text = g.Diary.Replace("\u00BC\u00BD\u00BE", "— — —").Trim();
            }
            finally { filling = false; }
        }

        Bitmap Decode()
        {
            if (ed.Picture() is not { } f) return null;
            var bmp = new WriteableBitmap(new PixelSize(f.Width, f.Height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Unpremul);
            using var fb = bmp.Lock();
            for (int y = 0; y < f.Height; y++) System.Runtime.InteropServices.Marshal.Copy(f.Rgba, y * f.Width * 4, fb.Address + y * fb.RowBytes, f.Width * 4);
            return bmp;
        }

        void ShowFaults()
        {
            faults.Children.Clear();
            ticks.Clear();
            if (ed.Game.DamagedMaps() is { Count: > 0 } bad)
            {
                noneWrong.Text = $"This saved game is damaged: the objects of map {string.Join(", ", bad)} cannot be read. What else is wrong was not looked for.";
                noneWrong.IsVisible = true;
                repair.IsVisible = false;
                return;
            }
            foreach (var f in ed.Game.Faults())
            {
                string text = SaveFiles.Describe(ed.Game, f);
                var c = new CheckBox { IsChecked = !SavedGame.OnlyWhenNamed(f), Content = T(char.ToUpperInvariant(text[0]) + text[1..] + "."), FontSize = 12 };
                c.IsCheckedChanged += (s, e) => repair.IsEnabled = ticks.Any(k => k.Box.IsChecked == true);
                ticks.Add((c, f));
                faults.Children.Add(c);
            }
            noneWrong.Text = "None known: the original game can load this.";
            noneWrong.IsVisible = ticks.Count == 0;
            repair.IsVisible = ticks.Count > 0;
            repair.IsEnabled = ticks.Any(k => k.Box.IsChecked == true);
        }

        /// <summary>One change as one undo step; the status says why when it cannot be done.</summary>
        bool Try(Func<string> change)
        {
            if (ed == null) return false;
            try { Show(change()); return true; }
            catch (Exception ex) when (Expected(ex)) { Show("Not done: " + (ex is ArgumentOutOfRangeException ? ex.Message.Split(" (Parameter")[0] : ex.Message)); return false; }
        }

        void Repair()
        {
            var which = ticks.Where(k => k.Box.IsChecked == true).Select(k => k.Fault).ToList();
            if (!Commit() || which.Count == 0) return;
            Try(() => string.Join(" ", new[] { $"{(which.Count == 1 ? "One fault" : $"{which.Count} faults")} repaired; not saved yet." }.Concat(ed.Repair(which))));
        }

        // ---- the tabs

        /// <summary>A number that is written when the field is left or Enter is pressed.</summary>
        TextBox Number(Func<SavedCharacter, int> get, Action<SavedCharacter, int> set)
        {
            var box = N();
            string shown = "";
            fill.Add(() => box.Text = shown = get(ed.Game.Character(0)).ToString(Inv));
            void Write()
            {
                if (filling || ed == null || box.Text == shown) return;
                if (!int.TryParse(box.Text, NumberStyles.Integer, Inv, out int v)) { string typed = box.Text; Show($"Not done: '{typed}' is not a whole number."); failed = true; return; }
                if (!Try(() => { ed.Do(g => set(g.Character(0), v)); return ""; })) failed = true;
            }
            commit.Add(Write);
            box.LostFocus += (s, e) => Write();
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Write(); e.Handled = true; } };
            return box;
        }
        bool failed;

        /// <summary>Takes over what is typed in a field that still has the keyboard. False when it is no good.</summary>
        bool Commit()
        {
            failed = false;
            foreach (var c in commit) c();
            return !failed;
        }

        ComboBox Points(Func<SavedCharacter, int> get, Action<SavedCharacter, int> set)
        {
            var box = new ComboBox { ItemsSource = new[] { "0", "1", "2", "3" }, FontSize = 12, Width = 72 };
            fill.Add(() => box.SelectedIndex = get(ed.Game.Character(0)) is >= 0 and <= 3 and int v ? v : -1);
            box.SelectionChanged += (s, e) => { int v = box.SelectedIndex; if (!filling && v >= 0) Try(() => { ed.Do(g => set(g.Character(0), v)); return ""; }); };
            return box;
        }

        Control AvatarTab()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("90,Auto,28,90,Auto"), HorizontalAlignment = HorizontalAlignment.Left };
            void Put(int row, int column, string label, Control c)
            {
                while (g.RowDefinitions.Count <= row) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var t = T(label);
                foreach (var (x, at) in new[] { ((Control)t, column), (c, column + 1) }) { Grid.SetRow(x, row); Grid.SetColumn(x, at); x.Margin = new Thickness(0, 2); g.Children.Add(x); }
            }
            Put(0, 0, "Health", Row(Number(a => a.Health, (a, v) => a.SetHealth(v)), T("of"), Number(a => a.MaxHealth, (a, v) => a.SetMaxHealth(v))));
            Put(1, 0, "Mana", Row(Number(a => a.Mana, (a, v) => a.SetMana(v)), T("of"), Number(a => a.MaxMana, (a, v) => a.SetMaxMana(v))));
            Put(2, 0, "Strength", Points(a => a.Strength, (a, v) => a.Strength = v));
            Put(3, 0, "Dexterity", Points(a => a.Dexterity, (a, v) => a.Dexterity = v));
            Put(4, 0, "Intelligence", Points(a => a.Intelligence, (a, v) => a.Intelligence = v));
            for (int i = 0; i < Skills.Length; i++)
            {
                var skill = Skills[i].Skill;
                Put(i, 3, Skills[i].Name, Points(a => a.Skill(skill), (a, v) => a.SetSkill(skill, v)));
            }
            var hint = T("A new largest value also fills up. Strength and intelligence leave health and mana alone here; in the game a point gives 30 health or 10 mana.", 11);
            hint.Opacity = 0.7;

            var spells = new UniformGrid { Columns = 4 };
            foreach (var spell in Learnable)
            {
                int n = spell.Number;
                var c = new CheckBox { Content = spell.Name, FontSize = 12 };
                fill.Add(() => c.IsChecked = ed.Game.Character(0).KnowsSpell(n));
                c.IsCheckedChanged += (s, e) => { bool on = c.IsChecked == true; if (!filling) Try(() => { ed.Do(x => x.Character(0).SetSpell(n, on)); return ""; }); };
                spells.Children.Add(c);
            }
            var all = B("All", "The Avatar knows every spell");
            var none = B("None", "The Avatar knows no spell");
            foreach (var (b, on) in new[] { (all, true), (none, false) })
                b.Click += (s, e) => Try(() => { ed.Do(x => { foreach (var spell in Learnable) x.Character(0).SetSpell(spell.Number, on); }); return ""; });
            return new ScrollViewer { Content = new StackPanel { Margin = new Thickness(10), Spacing = 8, Children = { g, hint, Row(T("Spells known", 13, true), all, none), spells } } };
        }

        Control FlagsTab()
        {
            var set = B("Set", "Writes the value; Enter does the same");
            void Write()
            {
                if (!int.TryParse(flagNumber.Text, NumberStyles.Integer, Inv, out int n) || !int.TryParse(flagValue.Text, NumberStyles.Integer, Inv, out int v)) { status.Text = "Not done: a flag is a number from 0 to 1023, its value one from 0 to 255."; return; }
                if (Try(() => { ed.Do(g => g.SetFlag(n, v)); return $"Flag {n} is {v}."; }))
                    flags.SelectedItem = flags.Items.OfType<FlagLine>().FirstOrDefault(l => l.Number == n);
            }
            set.Click += (s, e) => Write();
            flagNumber.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Write(); e.Handled = true; } };
            flagValue.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Write(); e.Handled = true; } };
            flags.SelectionChanged += (s, e) =>
            {
                if (filling || flags.SelectedItem is not FlagLine l) return;
                flagNumber.Text = l.Number.ToString(Inv);
                flagValue.Text = ed.Game.GetFlag(l.Number).ToString(Inv);
            };
            flagFilter.TextChanged += (s, e) => { if (!filling && ed != null) ShowFlags(); };
            onlySet.IsCheckedChanged += (s, e) => { if (!filling && ed != null) ShowFlags(); };
            flagFilter.Width = 200;
            var hint = T("Most flags are 0 or 1. Setting one does not make the game do what usually goes with it. The scripts window (Ctrl+T) shows under Globals which scripts set and test a flag.", 11);
            hint.Opacity = 0.7;
            var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { Row(flagFilter, onlySet), Row(T("Flag"), flagNumber, T("Value"), flagValue, set), hint } };
            DockPanel.SetDock(top, Dock.Top);
            return new DockPanel { Margin = new Thickness(10), Children = { top, flags } };
        }

        void ShowFlags()
        {
            string f = (flagFilter.Text ?? "").Trim();
            var list = new List<FlagLine>();
            for (int n = 0; n < 1024; n++)
            {
                int v = ed.Game.GetFlag(n);
                string name = host.FlagName(n) ?? "";
                if (onlySet.IsChecked == true && v == 0) continue;
                if (f.Length > 0 && !n.ToString(Inv).Contains(f) && !name.Contains(f, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new FlagLine(n, $"{n,4} = {v,-3}  {name}"));
            }
            flags.ItemsSource = list;
        }

        Control MoveTab()
        {
            var view = B("From the view", "Fills in the place in the middle of the main window's view");
            var move = B("Move the Avatar", "Puts them there, or sends them to the other map");
            view.Click += (s, e) =>
            {
                if (host.Middle() is not { } m) { status.Text = "There is no place in the middle of the view."; return; }
                toMap.Text = m.Map.ToString(Inv);
                toX.Text = m.X.ToString("0.0", Inv);
                toRow.Text = m.Row.ToString("0.0", Inv);
                toZ.Text = Math.Clamp(m.Z + 30, 0, 32767).ToString(Inv);        // a little above the ground: they fall onto it
            };
            move.Click += (s, e) => Try(() =>
            {
                int Whole(TextBox b, string what) => int.TryParse(b.Text, NumberStyles.Integer, Inv, out int v) ? v : throw new FormatException($"{what} is a whole number.");
                double Any(TextBox b, string what) => double.TryParse(b.Text, NumberStyles.Float, Inv, out double v) && Math.Abs(v) < 100000 ? v : throw new FormatException($"{what} is a number.");
                int map = Whole(toMap, "The map");
                return ed.Move(map, Any(toX, "X"), Any(toRow, "Y"), map == ed.Game.Map ? Whole(toZ, "The height") : 0);
            });
            toMap.TextChanged += (s, e) => toName.Text = int.TryParse(toMap.Text, NumberStyles.Integer, Inv, out int n) ? host.MapName(n) ?? "no such map" : "";
            var hint = T("On the same map the height should be a little above the ground: the Avatar falls onto it. A place in the same square of 8 by 8 points as somebody is refused, because the game would crash.\n\n" +
                "On another map the Avatar comes to the arrival of a door, the nearest to this place. Load the saved game and take a step, and the game changes the map. Save there and repair that saved game here, since the door on the old map would take the Avatar away again. A few maps have no door that can be used.", 12);
            hint.MaxWidth = 620;
            hint.HorizontalAlignment = HorizontalAlignment.Left;
            return new StackPanel { Margin = new Thickness(10), Spacing = 10, Children = { Row(T("Map"), toMap, toName), Row(T("X"), toX, T("Y"), toRow, T("Height"), toZ, view), Row(move), hint } };
        }

        // ---- saving and leaving

        public bool HasChanges => ed?.HasChanges == true;

        /// <summary>Writes over the file, a copy kept. False when it could not be written; the status says why.</summary>
        public bool SaveNow()
        {
            if (!Commit()) return false;
            if (!HasChanges) return true;
            return Written(() => $"Saved. The file as it was is {Path.GetFileName(ed.Save())}.");
        }

        void SaveAsNew()
        {
            if (ed == null || !Commit()) return;
            Written(() =>
            {
                ed.SaveAsNew(SaveFiles.NextPath(SaveFiles.FolderOf(host.GameRoot) ?? Path.GetDirectoryName(Path.GetFullPath(ed.Path))));
                return $"Saved as {Path.GetFileName(ed.Path)}.";
            });
        }

        bool Written(Func<string> write)
        {
            bool done = Try(() =>
            {
                string said = write();
                // where a record lies in the file decides it, so a change elsewhere can bring it about
                return said + (ed.Game.PoisonStopsLoading ? " The game cannot load it as it is: repair the poison's fault first." : "");
            });
            FillList();
            return done;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            if (e.Key == Key.S) SaveNow();
            else if (e.Key == Key.Z && ed?.CanUndo == true) { ed.Undo(); Show("Undone."); }
            else if (e.Key == Key.Y && ed?.CanRedo == true) { ed.Redo(); Show("Done again."); }
            else return;
            e.Handled = true;
        }

        async System.Threading.Tasks.Task<bool> MayLeave(string before)
        {
            Commit();
            if (!HasChanges) return true;
            if (asking) return false;
            asking = true;
            string answer = null;
            try
            {
                var dlg = new Window { Title = "Unsaved changes", SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
                var row = Row();
                row.HorizontalAlignment = HorizontalAlignment.Right;
                foreach (var (label, key) in new[] { ("Save", "save"), ("Discard", "drop"), ("Cancel", null) })
                {
                    var b = new Button { Content = label, IsDefault = key == "save", IsCancel = key == null };
                    b.Click += (s, a) => { answer = key; dlg.Close(); };
                    row.Children.Add(b);
                }
                dlg.Content = new StackPanel { Margin = new Thickness(14), Spacing = 10, Children = { T($"Save the changes to {Path.GetFileName(ed.Path)} before {before}?", 13), row } };
                await dlg.ShowDialog(this);
            }
            finally { asking = false; }
            return answer == "drop" || answer == "save" && SaveNow();
        }

        async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            // when the main window closes, it asks about everything at once
            if (closeAnyway || e.CloseReason == WindowCloseReason.OwnerWindowClosing) return;
            Commit();
            if (!HasChanges) return;
            e.Cancel = true;
            if (await MayLeave("closing")) CloseNow();
        }

        public void CloseNow() { closeAnyway = true; Close(); }
    }
}
