using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia.Interactivity;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>The section Selected object: place and turn in numbers, groups, and how drags and new objects take their height.</summary>
    public partial class MainWindow
    {
        StepBox[] ObjectBoxes => new[] { EditX, EditY, EditZ, TurnX, TurnY, TurnZ };
        // a run of steps in one box is one undo step
        StepBox stepped;
        long stepRun;
        readonly HashSet<object> steppedOn = new();       // what the run moves: with another selection a new one starts
        /// <summary>The turns shown, unrounded; a turn past 90 degrees about Y has two ways to be written, and the user's stays.</summary>
        (float X, float Y, float Z) turnsShown;

        static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);

        void InitObjectPanel()
        {
            foreach (var b in ObjectBoxes) b.Stepped += ApplyFields;
            GizmoLines.View = View;
            View.Drawing += () => GizmoLines.InvalidateVisual();
            View.ModeChanged += View.Redraw;
            View.AxisDragging += (shift, axis, degrees) => StatusText.Text = View.Mode == ViewMode.Rotate
                ? $"turning {degrees:0}° about {"XYZ"[axis]}   (Shift: steps of 15°, Esc puts it back)"
                : $"moving {(shift.X + shift.Y + shift.Z) / 128:0.###} points {new[] { "east (X)", "north (Y)", "up (Z)" }[axis]}, {shift.X + shift.Y + shift.Z:0} units   (Shift: steps of 1/8 point, Esc puts it back)";
            View.AxisDragged += (list, shift, turn, about) => Edit(() =>
            {
                editor.MoveRigid(list, shift, turn, about);
                StatusText.Text = turn == null && list.Count == 1 ? Moved(list[0]) : $"{(turn != null ? "Turned" : "Moved")} {(list.Count == 1 ? list[0].Called ?? "type " + list[0].Source.Type : list.Count + " objects")}. Ctrl+Z undoes it.";
            });
            View.FlySpeed = Math.Clamp(settings.FlySpeed, MapView.SlowestFly, MapView.FastestFly);
            View.FlySpeedChanged += () => { settings.FlySpeed = View.FlySpeed; settings.Save(); StatusText.Text = $"Fly camera: {View.FlySpeed:0.#} points a second, with Shift three times that. + and - change it."; };
            SetFollow(settings.FollowGround);
            PlaceHeight.SelectedIndex = Math.Clamp(settings.PlaceHeight, 0, 2);
        }

        void OnFlyFaster(object sender, RoutedEventArgs e) => View.ChangeFlySpeed(true);
        void OnFlySlower(object sender, RoutedEventArgs e) => View.ChangeFlySpeed(false);

        void SetFollow(bool on) { View.FollowTerrain = on; FollowTick.IsChecked = FollowItem.IsChecked = on; }
        void OnToggleFollow(object sender, RoutedEventArgs e) => FollowPicked(FollowItem.IsChecked);
        void OnFollowTick(object sender, RoutedEventArgs e) => FollowPicked(FollowTick.IsChecked == true);
        void FollowPicked(bool on) { SetFollow(on); settings.FollowGround = on; settings.Save(); }

        void OnPlaceHeight(object sender, Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (PlaceWallRow != null) ShowPlaceWall();
            if (PlaceZ == null) return;     // while the window is being made
            PlaceZ.IsVisible = PlaceHeight.SelectedIndex == 2;
            if (PlaceZ.IsVisible && PlaceZ.Value == null)
                PlaceZ.Show(selected?.Source.Z ?? (View.Space != null ? Math.Round(MapSpace.ObjectZFromWorld(View.Camera.Target.Y)) : 0));
            if (settings.PlaceHeight == PlaceHeight.SelectedIndex) return;
            settings.PlaceHeight = PlaceHeight.SelectedIndex;
            settings.Save();
        }

        void ShowPlace(int x, int y, int z) { EditX.Show(x / 128.0); EditY.Show(y / 128.0); EditZ.Show(z); }
        void ShowTurns((float X, float Y, float Z) t) { turnsShown = t; TurnX.Show(Math.Round(t.X, 1)); TurnY.Show(Math.Round(t.Y, 1)); TurnZ.Show(Math.Round(t.Z, 1)); }

        void OnApplyObject(object sender, RoutedEventArgs e) => ApplyFields(null);

        /// <summary>Puts the selection where the changed fields say: all of it moves by what the object shown moves, and turns about the middle.</summary>
        /// <param name="by">The box whose arrows or wheel changed it; null for typed numbers.</param>
        void ApplyFields(StepBox by)
        {
            if (selected == null && View.SelectedPerson == null || editor == null) return;
            if (ObjectBoxes.Any(b => b.Value == null)) { StatusText.Text = "Not done: X and Y are points (such as 502.25), Z is a height in object units, and the turns are degrees."; return; }
            bool others = ObjectBoxes.Any(b => b != by && b.IsChanged);
            var on = View.SelectedPerson is { } who ? new object[] { who.Npc } : (Many ?? new List<SceneObject> { selected }).ToArray<object>();
            long last = by != null && by == stepped && !others && steppedOn.SetEquals(on) ? stepRun : 0;
            steppedOn.Clear();
            steppedOn.UnionWith(on);
            stepped = others ? null : by;
            int x = (int)Math.Round(EditX.Value.Value * 128), y = (int)Math.Round(EditY.Value.Value * 128), z = (int)Math.Round(EditZ.Value.Value);
            if (View.SelectedPerson != null) { MovePersonTo(x, y, Math.Clamp(z, 0, 0xFFFF), last); return; }
            bool toX = EditX.IsChanged, toY = EditY.IsChanged, toZ = EditZ.IsChanged, turned = TurnX.IsChanged || TurnY.IsChanged || TurnZ.IsChanged;
            if (!(toX || toY || toZ || turned)) return;
            var t = turnsShown;
            if (TurnX.IsChanged) t.X = (float)TurnX.Value.Value;
            if (TurnY.IsChanged) t.Y = (float)TurnY.Value.Value;
            if (TurnZ.IsChanged) t.Z = (float)TurnZ.Value.Value;
            var o = selected;
            var all = Many ?? new List<SceneObject> { o };
            bool done = Edit(() => stepRun = editor.Instead(last, () =>
            {
                var s = o.Source;
                var about = MapEditor.TurningPoint(all);
                Quaternion? q = turned ? Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Inverse(s.Rotation), MapEditor.FromAngles(t.X, t.Y, t.Z))) : null;
                var at = new Vector3(s.MapX, s.MapY, s.Z);
                if (q is { } r) at = about + Vector3.Transform(at - about, r);
                editor.MoveRigid(all, new Vector3(toX ? x - at.X : 0, toY ? y - at.Y : 0, toZ ? z - at.Z : 0), q, about);
            }));
            if (!done) { Select(selected); return; }
            if (turned) ShowTurns(t);
            StatusText.Text = all.Count > 1 ? $"{(turned ? "Turned" : "Moved")} {all.Count} objects. Ctrl+Z undoes it."
                : turned && !(toX || toY || toZ) ? $"Turned {o.Called ?? "type " + o.Source.Type} to {TurnX.Value:0.#}°, {TurnY.Value:0.#}°, {TurnZ.Value:0.#}° about X, Y and Z. Ctrl+Z undoes it." : Moved(o);
        }

        // ---- groups

        void OnGroup(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            Edit(() =>
            {
                var g = editor.MakeGroup(View.Selection);
                GroupsTouched();
                View.SetSelection(g, selected);
                StatusText.Text = $"{g.Count} objects are now a group: a click picks all of it, a second click one piece. Shift+G takes it apart, Ctrl+S saves it.";
            });
        }

        void OnUngroup(object sender, RoutedEventArgs e)
        {
            if (editor == null || View.Selection.Count == 0) return;
            int n = editor.TakeApart(View.Selection);
            if (n == 0) { StatusText.Text = "What is selected is in no group."; return; }
            GroupsTouched();
            Select(selected);
            StatusText.Text = n == 1 ? "The group is taken apart; its objects stay where they are." : $"{n} groups are taken apart; their objects stay where they are.";
        }

        void GroupsTouched() { editors[editor.MapNumber] = editor; UpdateTitle(); }
    }
}
