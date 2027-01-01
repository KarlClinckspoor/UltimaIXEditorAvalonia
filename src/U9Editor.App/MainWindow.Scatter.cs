using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>The section Scatter: trees, rocks, grass and the like strewn with a brush.</summary>
    public partial class MainWindow
    {
        readonly List<TypeItem> scatterTypes = new();
        readonly Dictionary<int, FloorPlan> scatterPlans = new();
        ScatterStroke scatterStroke;
        bool scatterErases;
        Vector2 scatterAt;

        void InitScatter()
        {
            ScatterKind.ItemsSource = ModelPictures.KindNames();
            ScatterKind.SelectedIndex = Math.Max(0, TypeKind.All.ToList().FindIndex(k => k.Group == "Trees"));
            ScatterList.ItemTemplate = ModelPictures.Rows(() => pictures);
            // a click picks the row, adds it or takes it out, and leaves the list as it was
            ScatterList.SelectionChanged += (s, e) =>
            {
                if (ScatterList.SelectedItem is not TypeItem t) return;
                if (!scatterTypes.Remove(t)) scatterTypes.Add(t);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => ScatterList.SelectedItem = null);
                ShowScatterTypes();
            };
            var roomPress = View.ToolPress;
            var (roomMove, roomRelease) = (View.ToolMove, View.ToolRelease);
            View.ToolPress = (p, keys) => View.Circle > 0 ? ScatterPress(p, keys) : roomPress?.Invoke(p, keys) == true;
            View.ToolMove = p => { if (scatterStroke != null) ScatterTo(p); else if (View.Circle == 0) roomMove?.Invoke(p); };
            View.ToolRelease = (p, dragged) => { if (View.Circle > 0) EndScatter(); else roomRelease?.Invoke(p, dragged); };
            View.CircleWheel += by => { ScatterRadius.Value = Math.Clamp(ScatterRadius.Value * Math.Pow(1.15, by), ScatterRadius.Minimum, ScatterRadius.Maximum); };
            View.ModeChanged += () => StopScatter();
            ScatterSection.Changed += s => { if (s.IsOpen) FillScatterList(); else StopScatter(); };
            OnScatterSlider(null, null);
        }

        void ScatterGameOpened() { StopScatter(); scatterPlans.Clear(); scatterTypes.Clear(); ShowScatterTypes(); if (ScatterSection.IsOpen) FillScatterList(); }

        void OnScatterKind(object sender, SelectionChangedEventArgs e) => FillScatterList();
        void FillScatterList()
        {
            if (ScatterList == null) return;
            ScatterList.ItemsSource = TypeItem.Filter(allTypes.Where(t => MapEditor.WhyOneBody(characters, t.Type) == null && t.Type != 0), "", ModelPictures.KindAt(ScatterKind.SelectedIndex));
        }

        void ShowScatterTypes()
        {
            ScatterChosen.Children.Clear();
            foreach (var t in scatterTypes)
            {
                var picture = new Image { Width = 40, Height = 40 };
                pictures?.Show(t.Model, picture);
                var chip = new Border { Child = picture, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(4), Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(40, 128, 128, 128)), Cursor = new Cursor(StandardCursorType.Hand) };
                ToolTip.SetTip(chip, $"{Called(t.Type)}. A click takes it out.");
                chip.PointerPressed += (s, e) => { scatterTypes.Remove(t); ShowScatterTypes(); e.Handled = true; };
                ScatterChosen.Children.Add(chip);
            }
            ScatterNone.IsVisible = scatterTypes.Count == 0;
            if (scatterTypes.Count == 0) StopScatter();
        }

        void OnScatterSelected(object sender, RoutedEventArgs e)
        {
            var types = View.Selection.Select(o => o.Source.Type).Distinct().Where(t => MapEditor.WhyOneBody(characters, t) == null && t != 0).ToList();
            if (types.Count == 0) { StatusText.Text = "Select some objects first: their types are then scattered."; return; }
            foreach (var t in allTypes.Where(t => types.Contains(t.Type) && !scatterTypes.Contains(t))) scatterTypes.Add(t);
            ShowScatterTypes();
        }

        void OnScatterClear(object sender, RoutedEventArgs e) { scatterTypes.Clear(); ShowScatterTypes(); }

        void OnScatterSlider(object sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (ScatterRadiusText == null || ScatterApartText == null || ScatterSteepText == null) return;
            ScatterRadiusText.Text = ScatterRadius.Value.ToString("0.#", CultureInfo.InvariantCulture);
            ScatterApartText.Text = ScatterApart.Value.ToString("0.#", CultureInfo.InvariantCulture);
            ScatterSteepText.Text = ScatterSteep.Value.ToString("0", CultureInfo.InvariantCulture) + "°";
            if (View?.Circle > 0) View.Circle = (float)ScatterRadius.Value;
        }

        void OnScatterToggle(object sender, RoutedEventArgs e)
        {
            if (ScatterToggle.IsChecked != true) { StopScatter("Scattering stopped."); return; }
            if (editor == null || scatterTypes.Count == 0)
            {
                ScatterToggle.IsChecked = false;
                StatusText.Text = editor == null ? "No map open." : "Click some types in the list first: trees, rocks, grass…";
                return;
            }
            SetMode(ViewMode.Select);
            View.SelectObject(null);
            View.Circle = (float)ScatterRadius.Value;
            StatusText.Text = "Scatter: drag over the ground. Ctrl+drag takes these types away, [ and ] change the radius, a right drag turns the view, Esc stops.";
            View.Focus();
        }

        void StopScatter(string said = null)
        {
            if (View.Circle == 0) return;
            EndScatter();
            View.Circle = 0;
            ScatterToggle.IsChecked = false;
            if (said != null) StatusText.Text = said;
        }

        bool ScatterPress(Point p, KeyModifiers keys)
        {
            if (editor == null || View.GroundAt(p) is not { } at) return true;
            scatterErases = keys.HasFlag(KeyModifiers.Control);
            var brush = new ScatterBrush
            {
                Types = scatterTypes.Select(t => t.Type).ToList(), Radius = (float)ScatterRadius.Value, Apart = (float)ScatterApart.Value, Steepest = (float)ScatterSteep.Value,
                Turn = ScatterTurn.IsChecked == true, Dry = ScatterDry.IsChecked == true, Clear = ScatterClear.IsChecked == true, SameGround = ScatterSame.IsChecked == true,
                File = ScatterFile.SelectedIndex switch { 1 => ObjectFileKind.Fixed, 2 => ObjectFileKind.Nonfixed, _ => null },
            };
            scatterStroke = new ScatterStroke(editor, brush, at.X, at.Y, m => models?.Read(m), scatterPlans);
            scatterAt = at;
            ScatterDab(at);
            return true;
        }

        void ScatterDab(Vector2 at)
        {
            if (scatterStroke is not { } s) return;
            if (!Edit(() => { if (scatterErases) s.Erase(at.X, at.Y); else s.Dab(at.X, at.Y); })) scatterStroke = null;
        }

        void ScatterTo(Point p)
        {
            if (View.GroundAt(p) is not { } to) return;
            View.ShowCircle(to);
            float step = Math.Max(0.5f, (float)ScatterRadius.Value / 2), far = Vector2.Distance(scatterAt, to);
            if (far < step) return;
            var way = (to - scatterAt) / far;
            for (float d = step; d <= Math.Min(far, 40 * step) && scatterStroke != null; d += step) ScatterDab(scatterAt + way * d);
            scatterAt = to;
        }

        void EndScatter()
        {
            if (scatterStroke is not { } s) return;
            scatterStroke = null;
            string what = s.Count == 1 ? "1 object" : $"{s.Count} objects";
            s.End(scatterErases ? $"take away {what}" : $"scatter {what}");
            UpdateTitle();
            StatusText.Text = s.Count > 0 ? $"{(scatterErases ? "Took away" : "Scattered")} {what}. Ctrl+Z undoes the stroke."
                : scatterErases ? "None of these types are in the circle." : "No room there: too steep, in water, or something stands there already.";
        }

        bool ScatterKey(Key key)
        {
            if (View.Circle == 0) return false;
            switch (key)
            {
                case Key.Escape: StopScatter("Scattering stopped."); return true;
                case Key.OemOpenBrackets: ScatterRadius.Value = Math.Max(ScatterRadius.Minimum, ScatterRadius.Value / 1.25); return true;
                case Key.OemCloseBrackets: ScatterRadius.Value = Math.Min(ScatterRadius.Maximum, ScatterRadius.Value * 1.25); return true;
            }
            return false;
        }
    }
}
