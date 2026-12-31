using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Formats.Bitmaps;
using U9.Formats.Models;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Every gesture a line of a conversation can have (<see cref="TalkWords.Gestures"/>), played on the person who speaks.</summary>
    public sealed class EmoteWindow : Window
    {
        sealed record Emote(string Word, int Number, string Posture)
        {
            public override string ToString() => $"{Word}  ({Number})" + (Posture == "standing" ? "" : $"   {Posture}");
        }

        const int Side = 260;
        readonly IConversationHost host;
        readonly TextBox filter = new() { PlaceholderText = "Filter: word, sitting, lying", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        readonly ListBox list = new() { FontSize = 12 };
        readonly Image picture = new() { Width = Side, Height = Side };
        readonly TextBlock about = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        readonly Button put = new() { Content = "Put it on the line", FontSize = 12 };
        readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(66) };
        readonly Stopwatch clock = new();
        readonly Dictionary<(int, int), BitmapFrame> textures = new();
        readonly List<Emote> all = TalkWords.Gestures.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new Emote(g.Key, g.Value, TalkWords.PostureOf(g.Key))).ToList();
        byte[] body;
        (Vector3, Vector3) room;
        List<ModelAnimation> parts = new();

        public EmoteWindow(IConversationHost host, Action<string> take)
        {
            this.host = host;
            Title = "Emotes";
            Width = 560; Height = 460; MinWidth = 480; MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ManualWindow.Attach(this, "Emotes");
            ToolTip.SetTip(put, "Double-click in the list or Enter does the same");
            var right = new StackPanel { Spacing = 8, Width = Side, Margin = new Thickness(10, 0, 0, 0), Children = { new Border { Background = new SolidColorBrush(Color.FromRgb(70, 95, 120)), Child = picture }, about, put } };
            var left = new DockPanel();
            DockPanel.SetDock(filter, Dock.Top);
            left.Children.Add(filter);
            left.Children.Add(list);
            var root = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(right, Dock.Right);
            root.Children.Add(right);
            root.Children.Add(left);
            Content = root;
            void Take() { if (list.SelectedItem is Emote e) take(e.Word); }
            put.Click += (o, e) => Take();
            list.DoubleTapped += (o, e) => Take();
            // before the list's rows, which take Enter for themselves
            AddHandler(KeyDownEvent, (o, e) => { if (e.Key == Key.Enter) { Take(); e.Handled = true; } else if (e.Key == Key.Escape) { Close(); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            filter.TextChanged += (o, e) => Fill();
            list.SelectionChanged += (o, e) => Pick();
            timer.Tick += (o, e) => Draw();
            Closed += (o, e) => timer.Stop();
            filter.KeyDown += (o, e) => { if (e.Key == Key.Down) { FocusList(); e.Handled = true; } };
            Fill();
        }

        /// <summary>Shows a person making a gesture (null: the one shown before, or the first).</summary>
        public void Show(int person, string word)
        {
            try { body = host.BodyOf(person) ?? host.BodyOf(0); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { body = null; }
            room = RoomOf(body, host.AnimationOf(TalkWords.AnimationsOf("nod")[0]));
            if (word != null && all.FirstOrDefault(e => e.Word == word) is { } e) { filter.Text = ""; Fill(); list.SelectedItem = e; list.ScrollIntoView(e); }
            Pick();
            Dispatcher.UIThread.Post(FocusList, DispatcherPriority.Background);      // once the list has its rows
        }

        /// <summary>The space round a body that a gesture needs: its size as it stands, and arms' length more.</summary>
        static (Vector3, Vector3) RoomOf(byte[] body, ModelAnimation standing)
        {
            var at = new List<Vector3>();
            try { if (body != null) at = SappearModel.Triangles(body, 0, standing, 0).Where(t => !t.Invisible).SelectMany(t => new[] { t.P0, t.P1, t.P2 }).ToList(); }
            catch (InvalidDataException) { }
            if (at.Count == 0) return (new Vector3(-50, -50, 0), new Vector3(50, 50, 120));
            Vector3 low = at.Aggregate(Vector3.Min), high = at.Aggregate(Vector3.Max), more = new Vector3(0.12f * (high.Z - low.Z));
            return (low - more, high + more);
        }

        void FocusList() => ((Control)list.ContainerFromIndex(Math.Max(0, list.SelectedIndex)) ?? list).Focus();

        void Fill()
        {
            string f = filter.Text?.Trim() ?? "";
            var keep = list.SelectedItem;
            var shown = all.Where(e => e.Word.Contains(f, StringComparison.OrdinalIgnoreCase) || e.Posture.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
            list.ItemsSource = shown;
            list.SelectedItem = keep != null && shown.Contains(keep) ? keep : shown.FirstOrDefault();
        }

        void Pick()
        {
            put.IsEnabled = list.SelectedItem != null;
            if (list.SelectedItem is not Emote e) { timer.Stop(); picture.Source = null; about.Text = ""; return; }
            parts = TalkWords.AnimationsOf(e.Word).Select(host.AnimationOf).Where(a => a is { Milliseconds: > 0 }).ToList();
            string who = e.Posture switch
            {
                "lying down" => "Lying on the back. Only for somebody who lies in bed: a person who stands is suddenly on the ground.",
                "sitting" => "Only for somebody who sits.",
                "dragon" => "Only for dragons.",
                "winged gargoyle" => "Only for winged gargoyles.",
                _ => "For somebody who stands.",
            };
            about.Text = $"[{e.Word}], number {e.Number}. {who}" + (parts.Count > 1 ? $" The game picks one of {parts.Count} movements by chance; they are shown in turn." : "")
                         + (parts.Count > 0 ? $" {parts.Max(a => a.Milliseconds) / 1000.0:0.0} seconds." : "");
            clock.Restart();
            Draw();
            if (body != null && parts.Count > 0) timer.Start(); else timer.Stop();
        }

        void Draw()
        {
            if (body == null || parts.Count == 0) { picture.Source = null; return; }
            // each with a short rest after it
            const int rest = 500;
            double t = clock.Elapsed.TotalMilliseconds % parts.Sum(a => a.Milliseconds + rest);
            int i = 0;
            while (t >= parts[i].Milliseconds + rest) t -= parts[i++].Milliseconds + rest;
            var px = ModelThumbnail.Render(body, host.ReadBitmap, Side, textures, 30, 15, zoom: 1.35f, samples: 1, animation: parts[i], ms: Math.Min(t, parts[i].Milliseconds - 1),
                                           box: room);
            picture.Source = px != null ? MainWindow.ToBitmap(px, Side) : null;
        }
    }
}
