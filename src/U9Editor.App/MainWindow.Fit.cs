using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using U9Editor.Core;

namespace U9Editor.App
{
    // Fit by faces (T): a click on a face of the object to move, another on a face of the one that stays.
    public partial class MainWindow
    {
        bool facesFit;
        FaceFitting fitter;
        object fitterFor;
        FitFace fitMoves, fitTo;
        IReadOnlyList<SceneObject> fitObjects = Array.Empty<SceneObject>();     // what moves: the object, or its group, or the selection
        List<SceneObject> fitGhosts = new();
        KeyModifiers fitKeys;
        bool fitReady;

        FitWay WayToFit => FitInLine.IsChecked == true ? FitWay.InLine : FitWay.Meet;
        bool FitsEach => FitEach.IsVisible && FitEach.IsChecked == true;
        float GapToFit => FitGap.Value is { } n ? (float)n : 0;

        void OnFit(object sender, RoutedEventArgs e)
        {
            if (facesFit) { StopFitting(); StatusText.Text = "Fitting stopped."; View.Focus(); return; }
            if (editor == null || models == null) { FitButton.IsChecked = false; StatusText.Text = editor == null ? "Open a map first." : "The game folder has no models (static/sappear.flx)."; return; }
            SetMode(ViewMode.Select);
            CloseMeasure();
            StopHighwayPick(null);
            if (View.Paste != null) StopPasting();
            if (!fitReady)
            {
                fitReady = true;
                FitFacesShown.View = View;
                View.FrameDrawn += () => { if (FitFacesShown.IsVisible) FitFacesShown.InvalidateVisual(); };
                View.PointerMoved += (_, a) => { fitKeys = a.KeyModifiers; if (facesFit && !a.GetCurrentPoint(View).Properties.IsLeftButtonPressed) FitHover(a.GetPosition(View)); };
                View.AddHandler(PointerPressedEvent, (_, a) => fitKeys = a.KeyModifiers, RoutingStrategies.Tunnel, true);
            }
            if (fitterFor != (object)models)
            {
                var read = models;
                fitter = new FaceFitting(o => o.Model, n => n >= 0 && n < read.Count ? read.Read(n) : null);
                fitterFor = models;
            }
            facesFit = true;
            FitButton.IsChecked = true;
            if (FitGap.Value == null) FitGap.Show(0);
            fitMoves = fitTo = null;
            FitPanel.IsVisible = FitFacesShown.IsVisible = true;
            ShowAbout(null);
            OnFitWay(null, null);
            StatusText.Text = "Fit by faces: click a face of the object to move, then one of the object that stays. Shift takes exactly the face under the mouse. Esc stops.";
            View.Focus();
        }

        void StopFitting()
        {
            if (!facesFit) return;
            EndFitGhosts();
            facesFit = false;
            fitMoves = fitTo = null;
            FitButton.IsChecked = false;
            FitPanel.IsVisible = FitFacesShown.IsVisible = false;
            ShowAbout(selected);
        }

        void OnFitWay(object sender, RoutedEventArgs e)
        {
            if (!facesFit) return;
            FitEach.IsVisible = WayToFit == FitWay.InLine && Chosen.Count > 1;
            fitMoves = fitTo = null;
            EndFitGhosts();
            ShowFit(null);
        }

        /// <summary>After an edit or undo the faces may lie elsewhere.</summary>
        void FitAfterEdit()
        {
            if (!facesFit) return;
            fitGhosts.Clear();
            OnFitWay(null, null);
        }

        FitFace FaceUnder(Point at)
        {
            bool second = fitMoves != null;
            if (View.ModelAt(at, o => !(second && fitObjects.Contains(o)) && !(FitsEach && Chosen.Contains(o))) is not { } hit) return null;
            return fitter.FaceAt(hit.Object, hit.At, hit.Ray, WayToFit, fitKeys.HasFlag(KeyModifiers.Shift));
        }

        List<(IReadOnlyList<SceneObject>, FitMove)> MovesTo(FitFace to)
        {
            if (!FitsEach) return new() { (fitObjects, FaceFitting.MoveTo(fitMoves, to, WayToFit, FitTurn.IsChecked == true, GapToFit)) };
            var list = new List<(IReadOnlyList<SceneObject>, FitMove)>();
            foreach (var o in Chosen)
                if (!o.Locked && o != to.Object && fitter.LongSide(o, to.Normal) is { } side) list.Add((new[] { o }, FaceFitting.MoveTo(side, to, FitWay.InLine, FitTurn.IsChecked == true, GapToFit)));
            return list.Count > 0 ? list : throw new InvalidOperationException("None of the selected objects can move there.");
        }

        void FitHover(Point at)
        {
            var face = FaceUnder(at);
            EndFitGhosts();
            string wrong = null;
            FitMove? there = null;
            if ((fitMoves != null || FitsEach) && (fitTo = face) != null)
                try
                {
                    foreach (var (objects, move) in MovesTo(face))
                    {
                        there = move;
                        foreach (var t in editor.RigidTargets(objects, move.Shift, move.Turn, move.About))
                        {
                            View.Preview(t.Object, t.X, t.Y, t.Z, t.Rotation);
                            fitGhosts.Add(t.Object);
                        }
                    }
                }
                catch (InvalidOperationException ex) { wrong = ex.Message; }
            ShowFit(face, wrong, there);
        }

        void EndFitGhosts()
        {
            if (fitGhosts.Count == 0) return;
            var back = fitGhosts;
            fitGhosts = new();
            View.RefreshEdited(back, false);
        }

        void ShowFit(FitFace under, string wrong = null, FitMove? there = null)
        {
            FitFacesShown.Faces.Clear();
            void Light(FitFace f, Avalonia.Media.Color c) { if (f != null) FitFacesShown.Faces.Add((f.Shape.Select(World).ToList(), c, f.OfBox)); }
            bool second = fitMoves != null || FitsEach;
            Light(there is { } m && fitMoves != null ? fitMoves with { Shape = fitMoves.Shape.Select(m.Of).ToList() } : fitMoves, FitOverlay.Moves);
            Light(under, second ? FitOverlay.Stays : FitOverlay.Moves);
            FitFacesShown.InvalidateVisual();
            string moved = fitObjects.Count == 1 ? "It" : $"Its group of {fitObjects.Count}";
            FitText.Text = wrong ?? (FitsEach ? $"Click the wall that the {Chosen.Count} selected objects are to follow."
                : second ? $"{moved} moves. Now click the face that stays. Backspace takes the first click back."
                : WayToFit == FitWay.Meet ? "Click the end of the object that is to move." : "Click the side of the object that is to move.");
        }

        bool OnFitClick(Point at)
        {
            if (!facesFit) return false;
            var face = FaceUnder(at);
            if (face == null) { StatusText.Text = "There is no object there."; return true; }
            if (fitMoves == null && !FitsEach)
            {
                if (face.Object.Locked) { StatusText.Text = "That object is locked (L unlocks it)."; return true; }
                fitMoves = face;
                fitObjects = (Chosen.Contains(face.Object) ? Chosen : editor.WithGroups(new[] { face.Object })).Where(o => !o.Locked).ToList();
                ShowFit(null);
                return true;
            }
            string what = FitsEach ? $"{Chosen.Count} objects in line" : WayToFit == FitWay.Meet ? "Faces met" : "Faces in line";
            EndFitGhosts();
            long before = editor.NewestStep;
            string wrong = null;
            Edit(() =>
            {
                try { editor.MoveEach(MovesTo(face), FitsEach ? "objects in line" : "fit by faces"); }
                catch (InvalidOperationException ex) { wrong = ex.Message; }
            });
            if (wrong != null) { ShowFit(face, wrong); return true; }
            OnFitWay(null, null);
            StatusText.Text = editor.NewestStep == before ? "It was there already." : what + ". Ctrl+Z undoes it; click the next one, or Esc stops.";
            return true;
        }

        bool FitKey(Key key)
        {
            if (!facesFit || key is not (Key.Escape or Key.Back)) return false;
            if (fitMoves != null) { OnFitWay(null, null); StatusText.Text = "First click taken back."; }
            else if (key == Key.Escape) { StopFitting(); StatusText.Text = "Fitting stopped."; }
            return true;
        }
    }
}
