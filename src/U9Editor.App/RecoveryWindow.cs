using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>File > Recovery copies: how often and how many, and the copies of the open game.</summary>
    public sealed class RecoveryWindow : Window
    {
        readonly MainWindow main;
        readonly ListBox list = new() { FontSize = 12 };
        readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        readonly Button restore = new() { Content = "Restore" }, delete = new() { Content = "Delete" };

        public RecoveryWindow(MainWindow main)
        {
            this.main = main;
            Title = "Recovery copies";
            Width = 800; Height = 520; MinWidth = 520; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Recovery copies");

            NumericUpDown Number(int value, int least, int most, Action<int> set)
            {
                var n = new NumericUpDown { Value = value, Minimum = least, Maximum = most, Increment = 1, FormatString = "0", Width = 120, FontSize = 12 };
                n.ValueChanged += (s, e) => { if (n.Value is { } v) set((int)v); };
                return n;
            }
            static TextBlock T(string text) => new() { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            StackPanel Row(params Control[] children)
            {
                var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                r.Children.AddRange(children);
                return r;
            }

            var now = new Button { Content = "Make one now" };
            now.Click += async (s, e) =>
            {
                try { status.Text = await main.MakeCopy("by hand", always: true) is { } c ? $"Made: {c}" : "Nothing is unsaved."; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { status.Text = "Not made: " + ex.Message; }
            };
            restore.Click += async (s, e) => await Restore();
            list.DoubleTapped += async (s, e) => await Restore();
            delete.Click += (s, e) => { if (Picked is { } c) { status.Text = main.Copies.Delete(c) ? "Deleted." : "It could not be deleted."; Refresh(); } };
            list.SelectionChanged += (s, e) => restore.IsEnabled = delete.IsEnabled = Picked != null;

            var head = new StackPanel
            {
                Spacing = 10, Margin = new Thickness(0, 0, 0, 10), Children =
                {
                    Row(T("Every"), Number(main.RecoveryMinutes, 0, 240, v => main.RecoveryMinutes = v), T("minutes (0: never). Keep the newest"),
                        Number(main.RecoveryKeep, 1, RecoveryCopies.MostKept, v => main.RecoveryKeep = v)),
                    T("A copy holds everything that is not saved, and is made only when something has changed: objects, groups, ground, scripts, highways, schedules, characters, books, types, models, the text of a script that is not applied yet, dialogue, voices, combat, conversations and an open saved game."),
                    T("Left out: the undo steps, and what is typed into a field but not applied yet."),
                    T("Restoring brings the changes back unsaved. What is unsaved now is kept in a copy first, and what the copy does not hold stays as it is. Nothing is written into the game until you save."),
                },
            };
            var foot = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { Row(now, restore, delete), status } };
            DockPanel.SetDock(head, Dock.Top);
            DockPanel.SetDock(foot, Dock.Bottom);
            Content = new DockPanel { Margin = new Thickness(14), Children = { head, foot, list } };
            Refresh();
        }

        RecoveryCopy Picked => list.SelectedItem as RecoveryCopy;

        async Task Restore()
        {
            if (Picked is not { } c) return;
            string said = await main.RestoreFromList(c);
            Refresh();
            status.Text = said;
        }

        public void Refresh()
        {
            string was = Picked?.Folder;
            var all = main.Copies?.List() ?? new List<RecoveryCopy>();
            list.ItemsSource = all;
            list.SelectedItem = all.FirstOrDefault(c => c.Folder == was);
            restore.IsEnabled = delete.IsEnabled = Picked != null;
            if (main.Copies == null) status.Text = "Open a game folder first.";
            else if (all.Count == 0) status.Text = "There is no copy for this game yet.";
            else if (string.IsNullOrEmpty(status.Text)) status.Text = $"They are in {main.Copies.Root}.";
        }
    }
}
