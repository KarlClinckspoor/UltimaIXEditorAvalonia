using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Interactivity;
using U9Editor.Core;

namespace U9Editor.App
{
    // View > Hide, Lock and Cut away what is above: the bar at the bottom of the view says what is out of sight.
    public partial class MainWindow
    {
        bool showingCut;
        /// <summary>From the height something stands on to where the cut is first put: doors and people whole, ceilings gone.</summary>
        const int CutAbove = 256;

        void InitSeeing()
        {
            View.SeeingChanged += ShowSeeing;
            bool wheeled = false;
            View.CutWheel += way => { wheeled = true; SetCut(View.CutHeight + (way > 0 ? 32 : -32)); };
            // letting go of Alt would put the keys into the menu bar
            AddHandler(KeyUpEvent, (s, e) =>
            {
                if (!wheeled || e.Key is not (Avalonia.Input.Key.LeftAlt or Avalonia.Input.Key.RightAlt)) return;
                wheeled = false;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { MainMenu.Close(); View.Focus(); });
            }, RoutingStrategies.Tunnel);
            CutSlider.PropertyChanged += (s, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty && !showingCut) SetCut((float)CutSlider.Value); };
            CutBox.Stepped += b => SetCut((float?)b.Value);
            CutBox.AddHandler(KeyDownEvent, (s, e) => { if (e.Key == Avalonia.Input.Key.Enter && CutBox.Value is { } v) { SetCut((float)v); e.Handled = true; } });
            ShowSeeing();
        }

        void SetCut(float? z)
        {
            if (z is { } v) z = MathF.Round(Math.Clamp(v, -70000, 70000));
            View.CutHeight = z;
            EndArrows.InvalidateVisual();
        }

        void ShowSeeing()
        {
            int away = View.AwayCount, locked = View.LockedCount;
            CutItem.IsChecked = CutRow.IsVisible = View.CutHeight != null;
            AwayRow.IsVisible = away > 0;
            LockedRow.IsVisible = locked > 0;
            AwayText.Text = $"{away} hidden";
            LockedText.Text = $"{locked} locked";
            AfterRow.IsVisible = afterShown.Count > 0;
            AfterText.Text = afterShown.Count == 1 ? "As after 1 script" : $"As after {afterShown.Count} scripts";
            SeeingBar.IsVisible = CutRow.IsVisible || afterShown.Count > 0 || away > 0 || locked > 0;
            if (View.CutHeight is not { } cut) return;
            showingCut = true;
            if (cut < CutSlider.Minimum) CutSlider.Minimum = cut;
            if (cut > CutSlider.Maximum) CutSlider.Maximum = cut;
            CutSlider.Value = cut;
            CutBox.Show(Math.Round(cut));
            showingCut = false;
        }

        // the objects' marks live as long as their map's editor
        void KeepMarks() { if (editor != null) editors[editor.MapNumber] = editor; }

        static string Some(int n) => n == 1 ? "1 object" : $"{n} objects";

        void OnHide(object sender, RoutedEventArgs e)
        {
            var these = View.Selection.ToHashSet();
            if (these.Count == 0) { StatusText.Text = View.SelectedPerson != null ? "View > Characters hides the characters, all at once." : "Select what to hide first."; return; }
            KeepMarks();
            View.Seeing(o => o.PutAway |= these.Contains(o));
            StatusText.Text = $"Hid {Some(these.Count)}, in the editor only. Ctrl+H shows everything again.";
        }

        void OnHideOthers(object sender, RoutedEventArgs e)
        {
            var these = View.Selection.ToHashSet();
            if (these.Count == 0) { StatusText.Text = "Select what is to stay first."; return; }
            KeepMarks();
            View.Seeing(o => o.PutAway = !these.Contains(o));
            StatusText.Text = $"Only {Some(these.Count)} left in sight. Ctrl+H shows everything again.";
        }

        // what Ctrl+H last brought back, to hide again
        HashSet<SceneObject> putBack = new();
        MapEditor putBackOn;

        void OnShowAll(object sender, RoutedEventArgs e)
        {
            int n = View.AwayCount;
            if (n == 0 && putBack.Count > 0 && putBackOn == editor)
            {
                KeepMarks();
                View.Seeing(o => o.PutAway = putBack.Contains(o));
                StatusText.Text = $"Hid {Some(View.AwayCount)} again. Ctrl+H shows them.";
                return;
            }
            (putBack, putBackOn) = (new HashSet<SceneObject>(), editor);
            View.Seeing(o => { if (o.PutAway) putBack.Add(o); o.PutAway = false; });
            StatusText.Text = n == 0 ? "Nothing was hidden." : $"{Some(n)} back in sight. Ctrl+H hides the same again.";
        }

        void OnLock(object sender, RoutedEventArgs e)
        {
            var these = View.Selection.ToHashSet();
            if (these.Count == 0) { StatusText.Text = "Select what to lock first."; return; }
            KeepMarks();
            View.Seeing(o => o.Locked |= these.Contains(o));
            StatusText.Text = $"Locked {Some(these.Count)}: clicks and boxes leave them alone. Right-click one to unlock it, Shift+L unlocks all.";
        }

        void OnUnlockAll(object sender, RoutedEventArgs e)
        {
            int n = View.LockedCount;
            View.Seeing(o => o.Locked = false);
            StatusText.Text = n == 0 ? "Nothing was locked." : $"Unlocked {Some(n)}.";
        }

        /// <summary>A locked object, and its group with it.</summary>
        void Unlock(SceneObject o)
        {
            var these = (editor.GroupOf(o) ?? (IReadOnlyCollection<SceneObject>)new[] { o }).ToHashSet();
            View.Seeing(x => x.Locked &= !these.Contains(x));
            StatusText.Text = $"Unlocked {Some(these.Count)}.";
        }

        void OnToggleCut(object sender, RoutedEventArgs e) => ToggleCut();
        void OnCutOff(object sender, RoutedEventArgs e) => SetCut(null);

        // what the mouse is on may be a roof: the ground below it then, unless it is far down, as under a floating dungeon
        float Foot(float mapX, float mapY, float z)
        {
            float ground = editor.Raster.HeightAt(mapX / MapSpace.ObjectUnitsPerPoint, mapY / MapSpace.ObjectUnitsPerPoint) * 4;
            return ground < z && z - ground < 2000 ? ground : z;
        }

        void ToggleCut()
        {
            if (View.CutHeight != null) { SetCut(null); StatusText.Text = "Nothing is cut away."; return; }
            if (editor == null) { ShowSeeing(); return; }
            // from the lowest thing to the highest, and the ground between
            var all = editor.Objects.All.Where(o => !o.Source.Removed).Select(o => (float)o.Source.Z).ToList();
            float low = all.Count > 0 ? all.Min() : 0, high = all.Count > 0 ? all.Max() : 0;
            high = Math.Max(high, editor.Raster.MaxHeight * 4f) + 512;
            float at = View.Selection.Count > 0 ? View.Selection[^1].Source.Z
                     : View.WorkHeight ?? (View.MouseAt is { } p && View.PlacePointAt(p, false, null) is { } on ? Foot(on.MapX, on.MapY, on.Z) : MapSpace.ObjectZFromWorld(View.Camera.Target.Y));
            showingCut = true;
            CutSlider.Minimum = low;
            CutSlider.Maximum = high;
            showingCut = false;
            SetCut(at + CutAbove);
            StatusText.Text = $"Everything higher than {at + CutAbove:0} is cut away, for clicks too. Slide it at the bottom, or Alt+wheel. C shows all again.";
        }
    }
}
