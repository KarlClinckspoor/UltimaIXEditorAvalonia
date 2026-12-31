using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace U9Editor.App
{
    /// <summary>
    /// A small box for a number that can be typed, or changed by its arrows, the up and down keys and the mouse wheel over it. Shift
    /// makes small steps, Ctrl large ones.
    /// </summary>
    public sealed class StepBox : UserControl
    {
        readonly TextBox box = new() { FontSize = 12, MinWidth = 0, Padding = new Thickness(4, 3, 2, 3) };
        string shown = "";

        public double Step { get; set; } = 1;
        public double SmallStep { get; set; } = 1;
        public double LargeStep { get; set; } = 10;
        /// <summary>Where the numbers begin again, such as 360 degrees; 0 for never.</summary>
        public double Around { get; set; }
        public string Format { get; set; } = "0.###";

        /// <summary>The arrows, keys or wheel changed the number (typing does not raise it).</summary>
        public event Action<StepBox> Stepped;

        public StepBox()
        {
            RepeatButton Arrow(string sign, int way)
            {
                var b = new RepeatButton
                {
                    Content = new TextBlock { Text = sign, FontSize = 7, LineHeight = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    Padding = new Thickness(0), Width = 16, MinHeight = 0, MinWidth = 0, Focusable = false, VerticalAlignment = VerticalAlignment.Stretch, CornerRadius = default, Interval = 60, Delay = 350,
                };
                b.AddHandler(PointerPressedEvent, (s, e) => keys = e.KeyModifiers, RoutingStrategies.Tunnel);
                b.Click += (s, e) => Go(way, keys);
                return b;
            }
            var arrows = new Grid { RowDefinitions = new RowDefinitions("*,*") };
            var up = Arrow("▲", 1);
            var down = Arrow("▼", -1);
            Grid.SetRow(down, 1);
            arrows.Children.Add(up);
            arrows.Children.Add(down);
            var all = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(arrows, 1);
            all.Children.Add(box);
            all.Children.Add(arrows);
            Content = all;
            AddHandler(PointerWheelChangedEvent, (s, e) =>
            {
                e.Handled = true;       // the panel stays where it is
                double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;       // some systems turn a wheel with Shift sideways
                if (d != 0) Go(d > 0 ? 1 : -1, e.KeyModifiers);
            }, RoutingStrategies.Tunnel);
            AddHandler(KeyDownEvent, (s, e) =>
            {
                if (e.Key is not (Key.Up or Key.Down)) return;
                e.Handled = true;
                Go(e.Key == Key.Up ? 1 : -1, e.KeyModifiers);
            }, RoutingStrategies.Tunnel);
        }

        KeyModifiers keys;

        void Go(int way, KeyModifiers k)
        {
            if (!IsEffectivelyEnabled || Value is not { } v) return;
            double step = (k & KeyModifiers.Shift) != 0 ? SmallStep : (k & KeyModifiers.Control) != 0 ? LargeStep : Step;
            v += way * step;
            if (Around > 0) v = Math.IEEERemainder(v, Around);
            box.Text = Text(v);
            Stepped?.Invoke(this);
        }

        string Text(double v) => (Math.Round(v, 3) + 0.0).ToString(Format, CultureInfo.InvariantCulture);      // + 0.0: no "-0"

        /// <summary>The number in the box; null when it is none.</summary>
        public double? Value => double.TryParse(box.Text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;

        /// <summary>Shows a number as it is (null: empties the box).</summary>
        public void Show(double? v) => box.Text = shown = v is { } n ? Text(n) : "";

        /// <summary>The box no longer says what <see cref="Show"/> put there.</summary>
        public bool IsChanged => box.Text != shown;
    }
}
