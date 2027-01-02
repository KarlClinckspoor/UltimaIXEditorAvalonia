using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Edit > Repeat: the selection copied many times, each a step on from the last.</summary>
    public sealed class RepeatWindow : Window
    {
        readonly StepBox times = new() { LargeStep = 5 }, x = new() { Step = 16, LargeStep = 128 }, y = new() { Step = 16, LargeStep = 128 }, z = new() { Step = 16, LargeStep = 128 },
            turn = new() { Step = 15, LargeStep = 90 };
        readonly CheckBox ground = new() { Content = "Each up and down with the ground", FontSize = 12 };
        readonly TextBlock said = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 8, 0, 0) };
        bool made;

        public RepeatWindow(MainWindow main, string what, (Vector3 Along, Vector3 Deep, Vector3 Up) size, bool onGround)
        {
            Title = "Repeat";
            Width = 430; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Copying, cutting and repeating");
            ground.IsChecked = onGround;
            var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,90,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto") };
            void Row(int i, string name, StepBox box, string unit)
            {
                var a = new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                var c = new TextBlock { Text = unit, FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                box.Margin = new Thickness(0, 2, 0, 2);
                foreach (var (v, col) in new (Control, int)[] { (a, 0), (box, 1), (c, 2) }) { Grid.SetRow(v, i); Grid.SetColumn(v, col); fields.Children.Add(v); }
            }
            Row(0, "Copies", times, "");
            Row(1, "Step east", x, "object units, 128 to a point");
            Row(2, "Step along the rows", y, "");
            Row(3, "Step up", z, "");
            Row(4, "Turn of each", turn, "degrees; the step turns along");
            void Set(Vector3 v) { x.Show(Math.Round(v.X)); y.Show(Math.Round(v.Y)); z.Show(Math.Round(v.Z)); }
            Button By(string text, Vector3 v, string tip)
            {
                var b = new Button { Content = text, FontSize = 12, Margin = new Thickness(0, 0, 6, 4) };
                b.Click += (_, _) => Set(v);
                ToolTip.SetTip(b, tip);
                return b;
            }
            var wide = size.Along.Length() >= size.Deep.Length();
            var sizes = new WrapPanel { Margin = new Thickness(0, 8, 0, 4), Children =
            {
                new TextBlock { Text = "By its own size:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4) },
                By("Length", wide ? size.Along : size.Deep, "End to end, as for a fence or a wall"), By("Depth", wide ? size.Deep : size.Along, "Side by side, as for benches"), By("Height", size.Up, "One on top of the other, as for a column"),
            } };
            var back = new Button { Content = "Other way", FontSize = 12, Margin = new Thickness(0, 0, 6, 4) };
            back.Click += (_, _) => Set(-Step);
            sizes.Children.Add(back);
            times.Show(5);
            turn.Show(0);
            Set(wide ? size.Along : size.Deep);
            var go = new Button { Content = "Repeat", IsDefault = true };
            var undo = new Button { Content = "Undo", IsEnabled = false };
            var close = new Button { Content = "Close", IsCancel = true };
            go.Click += (_, _) =>
            {
                if (times.Value is not { } n || x.Value is not { } dx || y.Value is not { } dy || z.Value is not { } dz || turn.Value is not { } t) { said.Text = "Fill in all numbers."; return; }
                bool kept = made && !main.UndoRepeat();         // the same again with other numbers
                string answer = main.Repeat((int)n, new Vector3((float)dx, (float)dy, (float)dz), (float)t, ground.IsChecked == true, out made);
                undo.IsEnabled = made;
                said.Text = (kept ? "Something else was done since, so the copies from before stay. " : "") + (made ? answer + " Repeat makes them anew with other numbers." : answer);
            };
            undo.Click += (_, _) => { bool done = made && main.UndoRepeat(); made = undo.IsEnabled = false; said.Text = done ? "Undone." : "Something else was done since: the copies stay. Ctrl+Z in the main window takes one step after the other back."; };
            close.Click += (_, _) => Close();
            Content = new StackPanel
            {
                Margin = new Thickness(14), Children =
                {
                    new TextBlock { Text = what, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) },
                    fields, sizes, ground, said,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { go, undo, close } },
                },
            };
        }

        Vector3 Step => new((float)(x.Value ?? 0), (float)(y.Value ?? 0), (float)(z.Value ?? 0));
    }
}
