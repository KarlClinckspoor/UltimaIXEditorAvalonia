using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Map > Keys and locks: what is locked and where its key is, on all maps; and a key for what is selected.</summary>
    public sealed class KeysWindow : Window
    {
        readonly MainWindow main;
        readonly ListBox list = new() { FontSize = 12 };
        readonly ComboBox which = new() { FontSize = 12, MinWidth = 250 }, where = new() { FontSize = 12, MinWidth = 110 }, type = new() { FontSize = 12, MinWidth = 200 };
        readonly TextBlock said = Words(""), selection = Words(""), place = Words(""), done = Words("");
        readonly Button go = new() { Content = "Go there", IsEnabled = false }, other = new() { Content = "Go to what fits", IsEnabled = false }, again = new() { Content = "Read again" };
        readonly Button click = new() { Content = "At a place…" }, inside = new() { Content = "In the selected one" }, make = new() { Content = "Lock it and make the key" };
        KeysAndLocks all;
        int nextFitting;

        sealed record Row(LockOrKey Of, string Title, string Text);

        static TextBlock Words(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        public KeysWindow(MainWindow main)
        {
            this.main = main;
            Title = "Keys and locks";
            Width = 720; Height = 600; MinWidth = 560; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Keys and locks");
            which.ItemsSource = new[] { "What is locked", "Locked, and no key found", "Keys", "Keys that fit nothing" };
            where.ItemsSource = new[] { "This map", "All maps" };
            which.SelectedIndex = where.SelectedIndex = 0;
            which.SelectionChanged += (_, _) => Fill();
            where.SelectionChanged += (_, _) => Fill();
            list.ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? new TextBlock() : new StackPanel
            {
                Children = { new TextBlock { Text = r.Title, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap } },
            });
            ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
            list.SelectionChanged += (_, _) =>
            {
                nextFitting = 0;
                go.IsEnabled = list.SelectedItem != null;
                other.IsEnabled = list.SelectedItem is Row r && all.Fitting(r.Of).Count > 0;
            };
            list.DoubleTapped += (_, _) => Go();
            go.Click += (_, _) => Go();
            other.Click += (_, _) =>
            {
                if (list.SelectedItem is not Row r || all.Fitting(r.Of) is not { Count: > 0 } fits) return;
                main.GoToLockOrKey(fits[nextFitting++ % fits.Count]);
            };
            ToolTip.SetTip(other, "The key of something locked, or what a key opens. Press it again for the next one");
            again.Click += async (_, _) => await ReadAll();
            click.Click += (_, _) => main.PickKeyPlace();
            inside.Click += (_, _) => { main.PutKeyInSelected(); Refresh(); };
            ToolTip.SetTip(inside, "A bag or a person, or a chest that holds something. Select it, press this, and then select what is to be locked");
            make.Click += async (_, _) =>
            {
                if (all == null || type.SelectedItem is not TypeItem t) return;
                done.Text = main.MakeKey(all, t.Type);
                await ReadAll();
            };
            type.ItemsSource = main.KeyTypes();
            type.SelectedIndex = 0;

            static StackPanel Line(params Control[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; p.Children.AddRange(c); return p; }
            var head = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8), Children = { Line(which, where, again), said } };
            place.MaxWidth = 330;
            var foot = new StackPanel
            {
                Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children =
                {
                    Line(go, other),
                    new Border { Height = 1, Background = Brushes.Gray, Opacity = 0.4 },
                    new TextBlock { Text = "A new lock and its key", FontSize = 12, FontWeight = FontWeight.SemiBold },
                    Words("Say where the key is. Then select the door or chest in the view (both halves of a double door) and make it. The Avatar only has to carry the key; it is used up."),
                    Line(Words("The key is"), click, inside, place),
                    Line(Words("It looks like"), type, make),
                    selection, done,
                },
            };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { head, foot, list } };
            Activated += (_, _) => Refresh();
            Refresh();
        }

        void Go() { if (list.SelectedItem is Row r) main.GoToLockOrKey(r.Of); }

        /// <summary>What is selected in the view, and where the key goes.</summary>
        internal void Refresh()
        {
            var (text, ready) = main.ThingsToLock();
            selection.Text = text;
            (place.Text, bool put) = main.KeyPlaceInWords();
            make.IsEnabled = ready && put && all != null;
        }

        internal async Task ReadAll()
        {
            if (!again.IsEnabled) return;
            again.IsEnabled = false;
            if (all == null) said.Text = "Reading all maps…";
            try { all = await main.ReadKeys(); Fill(); }
            catch (Exception ex) when (MainWindow.Expected(ex)) { said.Text = "Not read: " + ex.Message; }
            finally { again.IsEnabled = true; Refresh(); }
        }

        internal void Fill()
        {
            if (all == null) return;
            bool keys = which.SelectedIndex >= 2, odd = which.SelectedIndex is 1 or 3;
            var rows = (keys ? all.Keys : all.Locks).Where(x => (where.SelectedIndex == 1 || x.Map == main.MapNow) && (!odd || all.Fitting(x).Count == 0)).ToList();
            list.ItemsSource = rows.Select(x => new Row(x, $"{main.Called(x.Object.Type)}, {main.SpotInWords(x)}", Fits(x))).ToList();
            said.Text = $"{rows.Count} found, with what is not saved yet." + (which.SelectedIndex == 1 ? " A conversation or a script may still give the key." : "");
        }

        string Fits(LockOrKey x)
        {
            var fits = all.Fitting(x);
            string script = all.ByScript(x) ? " A script with this number on the map opens or shuts doors." : "";
            if (x.Link == 0) return x.IsKey ? $"No link number: it opens whatever is locked without one ({fits.Count} on all maps)." : $"No link number: any key without one opens it ({fits.Count} on all maps).";
            if (fits.Count == 0) return $"Link number {x.Link}: {(x.IsKey ? "nothing locked has it." : "no key has it.")}{script}";
            string more = fits.Count > 1 ? $", and {fits.Count - 1} more" : "";
            return $"Link number {x.Link}: {(x.IsKey ? "opens" : "its key is")} {main.Called(fits[0].Object.Type)}, {main.SpotInWords(fits[0])}{more}.{script}";
        }
    }

    public partial class MainWindow
    {
        KeysWindow keysWindow;
        /// <summary>Where the next key goes: a place, or what it goes into.</summary>
        (MapEditor Editor, Vector3 At, SceneObject Into)? keyPlace;
        bool pickingKeyPlace;

        internal int MapNow => editor?.MapNumber ?? -1;

        async void OnKeys(object sender, RoutedEventArgs e)
        {
            if (game == null || typeTable == null) { StatusText.Text = "Open a game folder first."; return; }
            if (keysWindow == null)
            {
                keyPlace = null;
                keysWindow = new KeysWindow(this);
                keysWindow.Closed += (_, _) => { keysWindow = null; pickingKeyPlace = false; };
                keysWindow.Show(this);
            }
            else keysWindow.Activate();
            await keysWindow.ReadAll();
        }

        internal List<TypeItem> KeyTypes() => (allTypes ?? new List<TypeItem>()).Where(t => KeysAndLocks.IsKey(t.Type, typeTable)).ToList();

        internal string SpotInWords(LockOrKey x) =>
            (x.Inside ? $"in {Called(x.Owner.Type)}, " : "") + FormattableString.Invariant($"{(x.Map == MapNow ? "this map" : "map " + x.Map)} at ({x.Owner.PointX:0.#}, {x.Owner.PointRow:0.#})");

        /// <summary>The keys and locks of all maps, with the edits that are not saved.</summary>
        internal Task<KeysAndLocks> ReadKeys()
        {
            var live = editors.Values.Append(editor).Where(x => x is { HasChanges: true, Nonfixed: not null }).Distinct().ToDictionary(x => x.MapNumber, x => x.Nonfixed.ToBytes());
            var (g, types, scripts) = (game, typeTable, triggerScripts?.Copy());
            return Task.Run(() => new KeysAndLocks(g.Maps().Select(m => (m.Number, live.TryGetValue(m.Number, out var b) ? ObjectMap.Read(b, ObjectFileKind.Nonfixed)
                : GamePaths.Find(g.Root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)).ToList(), types, scripts));
        }

        internal void GoToLockOrKey(LockOrKey x)
        {
            var o = x.Owner;
            GoTo(x.Map, (float)o.PointX, (float)o.PointRow, null);
            if (current?.Number == x.Map && editor?.Objects.All.FirstOrDefault(s => !s.Source.Removed && s.Kind == ObjectFileKind.Nonfixed && s.Source.Type == o.Type && s.Source.Z == o.Z
                && s.Source.MapX == o.MapX && s.Source.MapY == o.MapY) is { } there) View.SelectObject(there);
            StatusText.Text = $"{Called(x.Object.Type)}, {SpotInWords(x)}, link number {x.Link}";
            Activate();
        }

        internal void PickKeyPlace()
        {
            pickingKeyPlace = true;
            StatusText.Text = "The key: click its place in the view, on the ground, a floor or a table. Esc leaves it.";
            Activate();
            View.Focus();
        }

        bool OnKeyPlaceClick(Point at)
        {
            if (!pickingKeyPlace || editor == null) return false;
            if (View.StandingPointAt(at) is not { } p) { StatusText.Text = "There is no ground there."; return true; }
            pickingKeyPlace = false;
            keyPlace = (editor, new Vector3(p.MapX, p.MapY, p.Z), null);
            StatusText.Text = "The place of the key is picked. Now select what it opens.";
            keysWindow?.Refresh();
            keysWindow?.Activate();
            return true;
        }

        internal void PutKeyInSelected()
        {
            if (Chosen.Count != 1 || !Containers.CanHold(Chosen[0].Source, typeTable, typeNames)) { StatusText.Text = "Select one bag or person, or a chest that holds something already."; return; }
            keyPlace = (editor, default, Chosen[0]);
        }

        internal (string, bool) KeyPlaceInWords() =>
            pickingKeyPlace ? ("click it in the view…", false)
            : keyPlace is not { } k || k.Into?.Source.Removed == true ? ("not said yet", false)
            : k.Editor != editor ? ("on another map: its lock must be there too", false)
            : (k.Into != null ? "in " + Called(k.Into.Source.Type) : FormattableString.Invariant($"at ({k.At.X / 128:0.#}, {k.At.Y / 128:0.#})"), true);

        internal (string, bool) ThingsToLock()
        {
            int can = Chosen.Count(o => KeysAndLocks.CanLock(o.Source, typeTable));
            return (Chosen.Count == 0 ? "Nothing is selected to lock."
                : can < Chosen.Count ? $"{Chosen.Count - can} of the {Chosen.Count} selected cannot be locked: only loose doors, chests and bags can."
                : $"To lock: {string.Join(", ", Chosen.Take(3).Select(o => Called(o.Source.Type)))}{(can > 3 ? $" and {can - 3} more" : "")}.", can > 0 && can == Chosen.Count);
        }

        internal string MakeKey(KeysAndLocks all, int type)
        {
            if (keyPlace is not { } k || k.Editor != editor) return "Say where the key is.";
            string said = MakeSetUp(() => all.MakeKey(editor, Chosen, type, k.Into == null ? k.At : null, k.Into));
            if (said.StartsWith("Done", StringComparison.Ordinal)) keyPlace = null;
            return said;
        }
    }
}
