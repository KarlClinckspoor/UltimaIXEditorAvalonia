using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// The parts of a property as fields to fill in, from <see cref="PropertyGuide"/>: numbers, choices, ticks, colours, times.
    /// The two numbers they are stored as are there too, folded away.
    /// </summary>
    public sealed class PropertyFields : StackPanel
    {
        uint value;
        bool filling;
        PropertyMeaning meaning;
        readonly List<Action> refresh = new();
        readonly TextBox rawA = new() { Width = 70, FontSize = 12 }, rawB = new() { Width = 70, FontSize = 12 };
        string wrong;

        /// <summary>Enter was pressed in a field.</summary>
        public event Action Entered;
        /// <summary>A type's name.</summary>
        public Func<int, string> TypeName { get; set; } = _ => null;
        /// <summary>Opens a trigger script.</summary>
        public Action<int> OpenScript { get; set; }

        public PropertyFields()
        {
            Spacing = 4;
            KeyDown += (s, e) => { if (e.Key == Key.Enter && e.Source is TextBox) { Entered?.Invoke(); e.Handled = true; } };
            void Raw(TextBox box, int shift) => box.TextChanged += (s, e) =>
            {
                if (filling) return;
                if (int.TryParse(box.Text, out int v) && v is >= 0 and <= 0xFFFF) Set(value & ~(0xFFFFu << shift) | (uint)v << shift, except: box);
                else wrong = "A and B are whole numbers from 0 to 65535.";
            };
            Raw(rawA, 0);
            Raw(rawB, 16);
        }

        /// <summary>The value as filled in; null, with the reason, when a field holds nonsense.</summary>
        public uint? Read(out string why) { why = wrong; return wrong == null ? value : null; }

        void Set(uint v, Control except = null)
        {
            value = v;
            wrong = null;
            filling = true;
            foreach (var r in refresh) r();
            if (except != rawA) rawA.Text = (value & 0xFFFF).ToString();
            if (except != rawB) rawB.Text = (value >> 16).ToString();
            filling = false;
        }

        public void Clear() { Children.Clear(); refresh.Clear(); meaning = null; wrong = null; }

        public void Show(PropertyMeaning m, uint v)
        {
            Clear();
            meaning = m;
            bool open = m.Use == PropertyUse.ByHand;
            if (open)
                foreach (var f in m.Fields) Children.Add(Field(f));
            rawA.IsEnabled = rawB.IsEnabled = m.Id is not (PropertyNames.Handle or PropertyNames.Contents or PropertyNames.NextPropertyPointer);
            foreach (var box in new[] { rawA, rawB }) (box.Parent as Panel)?.Children.Remove(box);
            var raw = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Label("A"), rawA, Label("B"), rawB } };
            if (m.Id != PropertyNames.Contents) Children.Add(new Expander { Header = new TextBlock { Text = "As the two numbers in the file", FontSize = 11 }, Content = raw, IsExpanded = !open, HorizontalAlignment = HorizontalAlignment.Stretch });
            Set(v);
        }

        static TextBlock Label(string text) => new() { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

        Control Row(PropertyField f, params Control[] controls)
        {
            var g = new Grid { ColumnDefinitions = new("135,*") };
            var label = Label(f.Label);
            label.TextWrapping = TextWrapping.Wrap;
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var c in controls) right.Children.Add(c);
            Grid.SetColumn(right, 1);
            g.Children.Add(label);
            g.Children.Add(right);
            if (f.Tip != null) ToolTip.SetTip(g, f.Tip);
            return g;
        }

        Control Field(PropertyField f)
        {
            void Put(uint v, Control from) { if (!filling) Set(f.Put(value, v), from); }
            // a box for a number from 0 to most; the one being typed in is not rewritten
            TextBox Number(double width, long most, Func<uint, long> show, Func<long, uint> store, string what)
            {
                var box = new TextBox { Width = width, FontSize = 12 };
                bool typing = false;
                box.TextChanged += (s, e) =>
                {
                    if (filling) return;
                    if (!long.TryParse(string.IsNullOrWhiteSpace(box.Text) ? "0" : box.Text.Trim(), out long n) || n < 0 || n > most) { wrong = $"{what} is a whole number from 0 to {most}."; return; }
                    typing = true;
                    Put(store(n), box);
                    typing = false;
                };
                refresh.Add(() => { if (!typing) box.Text = show(f.Get(value)).ToString(CultureInfo.InvariantCulture); });
                return box;
            }
            switch (f.Kind)
            {
                case FieldKind.Tick:
                {
                    var tick = new CheckBox { Content = f.Label, FontSize = 12 };
                    if (f.Tip != null) ToolTip.SetTip(tick, f.Tip);
                    tick.IsCheckedChanged += (s, e) => Put(tick.IsChecked == true ? 1u : 0u, tick);
                    refresh.Add(() => tick.IsChecked = f.Get(value) != 0);
                    return tick;
                }
                case FieldKind.Choice:
                case FieldKind.Creature:
                {
                    var all = f.Kind == FieldKind.Choice ? f.Choices.ToList()
                        : Spawns.Creatures.Select(c => (Value: c.Row, Text: $"{TypeName(c.Type) ?? "type " + c.Type} ({c.Type})")).OrderBy(c => c.Text, StringComparer.OrdinalIgnoreCase).ToList();
                    var box = new ComboBox { Width = 200, FontSize = 12 };
                    foreach (var c in all) box.Items.Add(c.Text);
                    box.SelectionChanged += (s, e) => { if (box.SelectedIndex >= 0 && box.SelectedIndex < all.Count) Put((uint)all[box.SelectedIndex].Value, box); };
                    refresh.Add(() =>
                    {
                        uint v = f.Get(value);
                        int i = all.FindIndex(c => c.Value == v);
                        if (i < 0) { all.Add(((int)v, f.Kind == FieldKind.Creature ? $"none (row {v})" : $"no meaning ({v})")); box.Items.Add(all[^1].Text); i = all.Count - 1; }
                        box.SelectedIndex = i;
                    });
                    return Row(f, box);
                }
                case FieldKind.Colour:
                case FieldKind.Tint:
                {
                    int bits = f.Kind == FieldKind.Tint ? 5 : 8, top = (1 << bits) - 1;
                    var swatch = new Border { Width = 26, Height = 22, BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
                    TextBox Part(string name, int at) => Number(44, 255, v => (long)Math.Round((v >> at & (uint)top) * 255.0 / top),
                        n => f.Get(value) & ~((uint)top << at) | (uint)Math.Round(n * top / 255.0) << at, name);
                    var parts = new[] { Part("Red", 2 * bits), Part("Green", bits), Part("Blue", 0) };
                    foreach (var (p, n) in parts.Zip(new[] { "Red", "Green", "Blue" })) ToolTip.SetTip(p, n + ", 0 to 255");
                    refresh.Add(() =>
                    {
                        uint v = f.Get(value);
                        byte Of(int at) => (byte)Math.Round((v >> at & (uint)top) * 255.0 / top);
                        swatch.Background = new SolidColorBrush(Color.FromRgb(Of(2 * bits), Of(bits), Of(0)));
                    });
                    return Row(f, parts[0], parts[1], parts[2], swatch);
                }
                case FieldKind.Time:
                {
                    var box = new TextBox { Width = 60, FontSize = 12, PlaceholderText = "18:30" };
                    bool typing = false;
                    box.TextChanged += (s, e) =>
                    {
                        if (filling) return;
                        var t = (box.Text ?? "").Split(':');
                        if (t.Length > 2 || !int.TryParse(t[0], out int h) || h is < 0 or > 23 || (t.Length == 2 && !int.TryParse(t[1], out _))) { wrong = "A time is an hour and minutes, such as 18:30."; return; }
                        int min = t.Length == 2 ? int.Parse(t[1]) : 0;
                        if (min is < 0 or > 59) { wrong = "Minutes go from 0 to 59."; return; }
                        typing = true;
                        Put((uint)(h * 60 + min), box);
                        typing = false;
                    };
                    refresh.Add(() => { if (!typing) { uint v = f.Get(value); box.Text = $"{v / 60}:{v % 60:00}"; } });
                    return Row(f, box);
                }
                case FieldKind.Spells:
                {
                    var wrap = new WrapPanel();
                    for (int i = f.Plus == 0 ? 1 : 0; i < f.Bits; i++)
                    {
                        int bit = i;
                        var tick = new CheckBox { Content = U9.Formats.Combat.Spells.Say(bit + f.Plus), FontSize = 11, MinWidth = 130 };
                        if (U9.Formats.Combat.Spells.Of(bit + f.Plus) is { } spell) ToolTip.SetTip(tick, spell.Use);
                        if (bit + f.Plus == PropertyGuide.AvatarOnlySpell)
                        {
                            // it can be taken away where it is, not given
                            ToolTip.SetTip(tick, "Only the Avatar can cast this. A creature that chooses it takes over the player's crosshair and probably crashes the game.");
                            ToolTip.SetShowOnDisabled(tick, true);
                            refresh.Add(() => { bool on = (f.Get(value) >> bit & 1) != 0; tick.IsEnabled = on; if (on) tick.Foreground = Brushes.OrangeRed; else tick.ClearValue(CheckBox.ForegroundProperty); });
                        }
                        tick.IsCheckedChanged += (s, e) => Put(tick.IsChecked == true ? f.Get(value) | 1u << bit : f.Get(value) & ~(1u << bit), tick);
                        refresh.Add(() => tick.IsChecked = (f.Get(value) >> bit & 1) != 0);
                        wrap.Children.Add(tick);
                    }
                    return new StackPanel { Children = { Label(f.Label), wrap } };
                }
                case FieldKind.Script:
                {
                    var box = Number(70, 65535, v => v, n => (uint)n, f.Label);
                    var open = new Button { Content = "Open…", FontSize = 11 };
                    open.Click += (s, e) => OpenScript?.Invoke((int)f.Get(value));
                    refresh.Add(() => open.IsEnabled = f.Get(value) != 0);
                    return Row(f, box, open);
                }
                case FieldKind.Type:
                {
                    var box = Number(70, 65535, v => v, n => (uint)n, f.Label);
                    var name = Label("");
                    refresh.Add(() => name.Text = f.Get(value) is uint t && t != 0 ? TypeName((int)t) ?? "" : "");
                    return Row(f, box, name);
                }
                default:
                {
                    long most = f.Max - f.Plus;
                    return Row(f, Number(f.Bits > 16 ? 110 : 70, most, v => v >= f.Plus ? v - f.Plus : v, n => (uint)(n + (f.Plus > 0 ? f.Plus : 0)), f.Label),
                               f.Most is { } m ? new TextBlock { Text = $"up to {m}", FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center } : new TextBlock());
                }
            }
        }
    }
}
