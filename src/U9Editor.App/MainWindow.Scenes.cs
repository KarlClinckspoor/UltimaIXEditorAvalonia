using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using U9.Formats.Objects;
using U9.Formats.Triggers.Language;
using U9.Formats.Triggers;
using U9Editor.Core;

namespace U9Editor.App
{
    // The Scenes tab: in-engine scenes (camera moves chained by trigger scripts), played in the view and edited.
    public partial class MainWindow
    {
        sealed class SceneItem
        {
            public SceneEntry Entry;
            public CameraPath Path => Entry.Path;
            public double? Away;
            public override string ToString() => Entry + (Away is double d ? string.Create(CultureInfo.InvariantCulture, $", {d:0} points away") : "");
        }

        sealed class ShotItem
        {
            public CameraShot Shot;
            public override string ToString() => Shot.ToString();
        }

        List<CameraPath> scenes = new List<CameraPath>();
        CameraPath scene;
        DispatcherTimer sceneTimer;
        readonly Stopwatch sceneClock = new Stopwatch();
        double sceneFromMs;
        CameraPose? viewBeforeScene;
        SceneRun sceneRun;
        SceneFiles sceneFiles;
        SceneWorld sceneWorld;
        /// <summary>The scene's sound, mixed in the background when Play is pressed, and what it was mixed from.</summary>
        Task<SceneSoundtrack> soundtrack;
        (SceneRun Run, bool Voices, bool Sounds) soundtrackOf;
        /// <summary>When (on the scene's clock) the sound is to start from where the scene is; NaN while it plays.</summary>
        double soundAt = double.NaN;
        bool settingSceneTime, scenesStale;

        /// <summary>Finds the current map's scenes again, keeping the selected scene and move where they still are.</summary>
        void ShowScenes()
        {
            var keep = scene;
            int keepShot = ShotsList.SelectedIndex;
            var keepAction = (ActionsList.SelectedItem as ActionItem)?.Action;
            scenes = editor?.Nonfixed != null && triggerScripts != null ? Cutscenes.Find(editor.Nonfixed, triggerScripts, View.Space) : new List<CameraPath>();
            _ = SceneData;
            ReadSceneWorld();
            MakeEntries();
            ListScenes(null);
            cameraPoints = editor?.Nonfixed?.Objects.Count(o => !o.Removed && o.Type == CameraPoint.Type) ?? 0;
            ScenesHeader.Text = SceneCount();
            scene = null;
            ShotsList.ItemsSource = null;
            ShotEdit.IsEnabled = false;
            ShowActions();
            if (keep != null && sceneEntries.Find(i => i.Path.Starter == keep.Starter && i.Path.StarterScript == keep.StarterScript) is SceneEntry same)
            {
                ListScenes(same, select: false);
                var again = ItemOf(same);
                ScenesList.SelectedItem = again;     // fills the moves (OnSceneSelected)
                if (keepShot >= 0 && keepShot < again.Path.Shots.Count) ShotsList.SelectedIndex = keepShot;
                if (keepAction != null) SelectAction(a => a.Slot == keepAction.Slot && a.OpIndex == keepAction.OpIndex && a.Who == keepAction.Who);
            }
        }

        /// <summary>What is solid on a map, but for the people and creatures on it.</summary>
        static Func<System.Numerics.Vector2, System.Numerics.Vector2, float, float, StandingGround> SolidIn(MapEditor map, U9.Formats.Models.TypeTable types, Func<int, byte[]> readModel) =>
            map.Terrain == null || types == null ? null : (a, b, radius, height) =>
                new StandingGround(map.Raster, new[] { map.Fixed, map.Nonfixed }.Where(m => m != null).SelectMany(m => m.Objects).Where(o => !o.Removed && o.Type >= 512), types, readModel, a, b, radius, height);

        void ReadSceneWorld()
        {
            scenesStale = false;
            sceneWorld = editor?.Nonfixed != null && triggerScripts != null && sceneFiles != null
                ? sceneFiles.World(editor.MapNumber, editor.Nonfixed, triggerScripts, View.Space, typeTable, (x, y) => editor.GroundZ(x, y),
                                   LocalWater.HeightOf(editor.Terrain, editor.Nonfixed, typeTable), View.ModelBody, models == null ? null : SolidIn(editor, typeTable, models.Read)) : null;
        }

        /// <summary>The map is being edited: a scene shown ends (the view stays), and the next one starts from the map as it is then.</summary>
        void EndSceneForEdit()
        {
            if (sceneTimer != null || viewBeforeScene != null) StopScene(restore: false);
            scenesStale = true;
            AfterEdited();
        }

        /// <summary>Works the scene out again when the map was edited since, keeping the moment.</summary>
        void FreshScene()
        {
            if (!scenesStale) return;
            double at = SceneTime.Value;
            ShowScenes();
            settingSceneTime = true;
            SceneTime.Value = Math.Min(at, SceneTime.Maximum);
            settingSceneTime = false;
        }

        void OnScriptsEdited()
        {
            // at once: this may be the map's only change, and it must not go when another map is opened
            if (editor != null) editors[editor.MapNumber] = editor;
            UpdateTitle();
            Dispatcher.UIThread.Post(() => { ShowScenes(); scriptWindow?.ScriptsChanged(); AfterEdited(); });
        }

        void OnSceneSelected(object sender, SelectionChangedEventArgs e)
        {
            if (listingScenes) return;
            if (ScenesList.SelectedItem is not SceneItem si) { NameFieldOf(null); return; }
            NameFieldOf(si.Entry);
            if (sceneTimer != null || viewBeforeScene != null) StopScene(restore: true);
            if (scenesStale) ReadSceneWorld();
            scene = si.Path;
            sceneRun = sceneWorld != null ? SceneRun.Of(scene, sceneWorld) : null;
            if (sceneRun?.Shots.Count > 0)
            {
                // the moves of one real run: the list of scenes follows every way a script can go
                scene = new CameraPath { Starter = si.Path.Starter, StarterScript = si.Path.StarterScript, StarterSlot = si.Path.StarterSlot };
                scene.Shots.AddRange(sceneRun.Shots);
            }
            SceneNotes.Text = SceneSummary();
            ShotsList.ItemsSource = scene.Shots.Select(s => new ShotItem { Shot = s }).ToList();
            ShowActions();
            settingSceneTime = true;
            SceneTime.Maximum = Math.Max(0.1, SceneMs / 1000.0);
            SceneTime.Value = 0;
            settingSceneTime = false;
            SceneClock.Text = $"0.0 / {SceneMs / 1000.0:0.0} s";
            var starter = editor?.Objects.Of(scene.Starter);
            if (starter != null) View.SelectObject(starter);
            ShowScript(scene.StarterSlot, $"Script {scene.StarterSlot}: the scene's start ({CameraPath.ScriptName(scene.StarterScript)} of type {scene.Starter.Type} link {scene.Starter.Link})");
            StatusText.Text = $"Starts from {CameraPath.ScriptName(scene.StarterScript)} (script {scene.StarterSlot}: {string.Join(" ", triggerScripts[scene.StarterSlot].Select(o => o.ToString()))}) of the selected object.";
        }

        void OnShotSelected(object sender, SelectionChangedEventArgs e)
        {
            if (ShotsList.SelectedItem is not ShotItem it) { ShotEdit.IsEnabled = false; return; }
            var s = it.Shot;
            ShotEdit.IsEnabled = editor != null;
            ShotSeconds.Text = (s.Move.HalfSeconds / 2.0).ToString("0.#", CultureInfo.InvariantCulture);
            ShotGlide.IsChecked = s.Move.Glides;
            ShotStraight.IsChecked = s.Move.IsLinear;
            ShotBack.IsChecked = s.Move.Returns;
            ShotThen1.IsChecked = s.Move.RunsFirst;
            ShotThen2.IsChecked = s.Move.RunsSecond;
            int users = editor?.Nonfixed?.Objects.Count(o => !o.Removed && Cutscenes.ScriptSlots(o).Contains(s.Slot)) ?? 0;
            ShotInfo.Text = $"Camera point link {s.Point.Link}: {s.Point.Pose}. Sent by op {s.OpIndex} of script {s.Slot} " +
                            $"(of type {s.From.Type} link {s.From.Link}; {users} object{(users == 1 ? "" : "s")} run{(users == 1 ? "s" : "")} that script)" +
                            (s.Also.Length > 0 ? $"; the script also does {s.Also}" : "") + ".";
            ShowScript(s.Slot, $"Script {s.Slot}: sends the camera to point {s.Point.Link} (op {s.OpIndex}; run by type {s.From.Type} link {s.From.Link})");
            if (sceneTimer == null)
            {
                s.Point.Pose.ApplyTo(View.Camera);
                View.Redraw();
                var so = editor?.Objects.Of(s.Point.Object);
                if (so != null) View.SelectObject(so);
            }
        }

        void OnShotLook(object sender, RoutedEventArgs e)
        {
            if (ShotsList.SelectedItem is not ShotItem it) return;
            it.Shot.Point.Pose.ApplyTo(View.Camera);
            View.Redraw();
        }

        void OnShotKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OnShotSet(sender, null); e.Handled = true; }
        }

        void OnShotSet(object sender, RoutedEventArgs e)
        {
            if (ShotsList.SelectedItem is not ShotItem it || editor == null) return;
            if (!double.TryParse(ShotSeconds.Text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0 || sec > 1023.5)
            {
                StatusText.Text = "Seconds: 0 to 1023.5, in half seconds.";
                return;
            }
            var move = CameraMove.Make((int)Math.Round(sec * 2), ShotGlide.IsChecked == true, ShotStraight.IsChecked == true, ShotBack.IsChecked == true,
                                       ShotThen1.IsChecked == true, ShotThen2.IsChecked == true);
            Edit(() => editor.SetCameraMove(it.Shot, move));
            UpdateTitle();
            StatusText.Text = $"Move to point {it.Shot.Point.Link}: {move} (script {it.Shot.Slot}). Ctrl+S saves TRIGGERS.FLX.";
        }

        void OnShotFromView(object sender, RoutedEventArgs e)
        {
            if (ShotsList.SelectedItem is not ShotItem it || editor == null) return;
            var so = editor.Objects.Of(it.Shot.Point.Object);
            if (so == null) return;
            var c = View.Camera;
            Edit(() => editor.SetCameraPoint(so, new CameraPose(c.Target, c.Yaw, c.Pitch, c.Distance)));
            ShowScenes();
            StatusText.Text = $"Moved camera point {it.Shot.Point.Link} to where the view is. Ctrl+Z undoes it.";
        }

        // ---- scripts and new scenes

        int scriptSlot;
        string scriptShown = "", scriptHead = "";
        (int Slot, string Header)? scriptNext;          // what would be in the box, had nothing been typed there

        /// <summary>Something was typed into the section's script box and is not applied.</summary>
        bool SceneScriptTyped => scriptSlot > 0 && (ScriptText.Text ?? "") != scriptShown;

        void ShowScript(int slot, string header, bool drop = false)
        {
            if (SceneScriptTyped && !drop)
            {
                // Play goes from move to move: what was typed stays until it is applied or dropped
                scriptNext = (slot, header);
                ScriptHeader.Text = $"Script {scriptSlot}, with what you typed: not applied. Apply it, or Reload drops it.";
                return;
            }
            scriptNext = null;
            scriptSlot = slot;
            ScriptHeader.Text = scriptHead = header;
            ScriptText.Text = scriptShown = triggerScripts != null && slot > 0 ? TriggerPrinter.Print(triggerScripts[slot], triggerNames, slot) : "";
        }

        /// <summary>The section is higher while its lower parts are open, so that the list of moves keeps its place.</summary>
        void OnScenesUnfold(object sender, RoutedEventArgs e)
        {
            if (ScenesSection == null || ScriptExpander == null || MakeScenesExpander == null) return;
            ScenesSection.Least = 560 + (ScriptExpander.IsExpanded ? 210 : 0) + (MakeScenesExpander.IsExpanded ? 210 : 0);
        }

        void OnScriptReload(object sender, RoutedEventArgs e) { if (scriptSlot <= 0) return; var (slot, header) = scriptNext ?? (scriptSlot, scriptHead); ShowScript(slot, header, drop: true); }

        void OnScriptApply(object sender, RoutedEventArgs e)
        {
            if (editor == null || scriptSlot <= 0) { StatusText.Text = "Pick a scene or a move first."; return; }
            TriggerOp[] ops;
            var compiled = TriggerCompiler.Compile(ScriptText.Text, triggerNames, scriptSlot);
            if (!compiled.Ok) { StatusText.Text = "Script not applied: " + string.Join("; ", compiled.Diagnostics.Where(d => !d.Warning).Take(3)); return; }
            ops = compiled.Ops;
            int slot = scriptSlot;
            string header = scriptHead;
            if (!Edit(() => editor.SetScriptOps(slot, ops))) return;
            UpdateTitle();
            ShowScript(slot, header, drop: true);
            StatusText.Text = $"Script {slot} applied: {ops.Length - 1} op{(ops.Length == 2 ? "" : "s")}. Ctrl+Z undoes it, Ctrl+S saves TRIGGERS.FLX.";
        }

        CameraPose ViewPose() { var c = View.Camera; return new CameraPose(c.Target, c.Yaw, c.Pitch, Math.Max(c.Distance, 0.07f)); }

        /// <summary>A trigger zone to copy (record and property segment): one on this map, else on Britannia.</summary>
        bool ZoneTemplate(out byte[] record, out byte[] segment)
        {
            record = segment = null;
            bool ok(MapObject z) => z.Type == 1111 && z.Map.PropertiesOf(z).Any(p => p.Id == PropertySegment.OoTrigger) && z.Map.PropertiesOf(z).Any(p => p.Id == PropertySegment.TriggerArea);
            var z = editor?.Nonfixed?.Objects.FirstOrDefault(o => !o.Removed && ok(o))
                    ?? mapLinks?.From(9).Select(l => l.Zone).FirstOrDefault(ok);
            if (z == null) { StatusText.Text = "Not done: There is no trigger zone to copy."; return false; }
            record = z.Raw;
            segment = z.Map.Data.AsSpan(z.Map.DataStart + z.PropertyOffset, 16).ToArray();
            return true;
        }

        void AfterSceneMade(SceneObject zone, string what)
        {
            UpdateTitle();
            ShowScenes();
            if (zone != null && sceneEntries.Find(i => i.Path.Starter == zone.Source) is SceneEntry made)
            {
                ListScenes(made, select: false);
                ScenesList.SelectedItem = ItemOf(made);
            }
            StatusText.Text = what + " Ctrl+Z undoes it; Ctrl+S saves the objects and TRIGGERS.FLX.";
        }

        void OnSceneNew(object sender, RoutedEventArgs e)
        {
            if (editor == null || !SelectedPoint(out int mx, out int my) || !ZoneTemplate(out var rec, out var seg)) return;
            double.TryParse(ShotSeconds.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec);
            int half = sec > 0 ? (int)Math.Round(sec * 2) : 4;
            SceneObject zone = null;
            var pose = ViewPose();
            Edit(() => zone = editor.NewScene(rec, seg, mx, my, editor.GroundZ(mx, my), pose, half));
            if (zone != null) AfterSceneMade(zone, $"New scene: walking into the zone at ({mx / 128.0:F1}, {my / 128.0:F1}) shows this view for {half / 2.0:0.#} s.");
        }

        void OnSceneAddMove(object sender, RoutedEventArgs e)
        {
            if (editor == null || scene == null) { StatusText.Text = "Pick a scene first."; return; }
            if (!double.TryParse(ShotSeconds.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec <= 0) sec = 3;
            var move = CameraMove.Make((int)Math.Round(sec * 2), ShotGlide.IsChecked != false, ShotStraight.IsChecked == true, false, false, false);
            var keep = scene;
            var pose = ViewPose();
            Edit(() => editor.AddSceneMove(keep, pose, move));
            AfterSceneMade(editor.Objects.Of(keep.Starter), $"Move added: {move} to a new camera point where the view is.");
        }

        void OnSceneOrbit(object sender, RoutedEventArgs e)
        {
            if (editor == null || selected == null) { StatusText.Text = "Select the object to circle first, then click the ground where the trigger zone goes."; return; }
            var ci = CultureInfo.InvariantCulture;
            if (!float.TryParse(OrbitRadius.Text?.Replace(',', '.'), NumberStyles.Float, ci, out float r) || r <= 0 ||
                !int.TryParse(OrbitHeight.Text, out int h) || !int.TryParse(OrbitCount.Text, out int n) ||
                !float.TryParse(OrbitSeconds.Text?.Replace(',', '.'), NumberStyles.Float, ci, out float lap) || lap <= 0)
            { StatusText.Text = "Orbit: radius (points), height (object units), points and lap seconds, as numbers."; return; }
            if (!SelectedPoint(out int mx, out int my) || !ZoneTemplate(out var rec, out var seg)) return;
            var o = selected;
            // the middle of its model, else where it stands
            int cz = o.Model >= 0 ? (int)Math.Round(o.BoundCentre.Y * MapSpace.HeightUnitsPerPoint * 4) : o.Source.Z;
            SceneObject zone = null;
            Edit(() => zone = editor.NewOrbitScene(rec, seg, mx, my, editor.GroundZ(mx, my), (float)o.Source.PointX, (float)o.Source.PointRow, cz, r, h, n, lap));
            if (zone != null) AfterSceneMade(zone, $"Orbit scene round {o.Called ?? "type " + o.Source.Type}: {n} camera points, radius {r:0.#}, {lap:0.#} s a lap, started by the zone at ({mx / 128.0:F1}, {my / 128.0:F1}).");
        }

        // ---- playing

        void OnScenePlay(object sender, RoutedEventArgs e)
        {
            if (sceneTimer != null) { StopScene(restore: true); return; }
            FreshScene();
            if (scene == null) { StatusText.Text = "Pick a scene first."; return; }
            var c = View.Camera;
            viewBeforeScene ??= new CameraPose(c.Target, c.Yaw, c.Pitch, c.Distance);
            BeginScene();
            sceneFromMs = SceneTime.Value * 1000 >= SceneMs - 1 ? 0 : SceneTime.Value * 1000;
            sceneClock.Restart();
            sceneTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => SceneTick());
            PrepareSound();
            sceneTimer.Start();
            ShowAbout(null);
            ScenePlay.Content = "Stop";
        }

        void SceneTick()
        {
            if (scene == null) { StopScene(restore: true); return; }
            // the picture waits for the sound to be ready, or both would not start together
            if (soundAt == 0 && soundtrack is { IsCompleted: false } && soundWait.ElapsedMilliseconds < 3000) sceneClock.Restart();
            double ms = sceneFromMs + sceneClock.Elapsed.TotalMilliseconds;
            PlaySound(ms);
            ShowSceneAt(Math.Min(ms, SceneMs));
            if (ms > SceneMs + 400) StopScene(restore: false);
        }

        void ShowSceneAt(double ms)
        {
            scene.Sample(ms).ApplyTo(View.Camera);
            AboutPanel.IsVisible = false;           // the picture is the scene's now
            View.ShowScene(ms);
            ShowTalk(ms);
            float black = sceneRun?.Darkness.At(ms) ?? 0;
            SceneBlack.IsVisible = black > 0;
            SceneBlack.Opacity = black;
            View.Redraw();
            settingSceneTime = true;
            SceneTime.Value = ms / 1000;
            settingSceneTime = false;
            SceneClock.Text = $"{ms / 1000:0.0} / {SceneMs / 1000.0:0.0} s";
            int at = scene.Shots.FindLastIndex(s => s.StartMs <= ms);
            if (at >= 0 && ShotsList.SelectedIndex != at && sceneTimer != null) ShotsList.SelectedIndex = at;
        }

        void OnSceneScrub(object sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (settingSceneTime || scene == null) return;
            if (sceneTimer != null) { sceneFromMs = SceneTime.Value * 1000; sceneClock.Restart(); SoundPlayback.Stop(); soundAt = 150; return; }
            if (viewBeforeScene == null) FreshScene();
            if (scene == null) return;
            if (viewBeforeScene == null) { var c = View.Camera; viewBeforeScene = new CameraPose(c.Target, c.Yaw, c.Pitch, c.Distance); BeginScene(); }
            ShowSceneAt(SceneTime.Value * 1000);
        }

        /// <summary>Stops playing; with <paramref name="restore"/> the view goes back to where it was before.</summary>
        void StopScene(bool restore)
        {
            sceneTimer?.Stop();
            sceneTimer = null;
            ScenePlay.Content = "Play";
            View.EndScene();
            SoundPlayback.Stop();
            soundAt = double.NaN;
            SceneTalkBox.IsVisible = SceneBlack.IsVisible = false;
            if (restore && viewBeforeScene is CameraPose v) { v.ApplyTo(View.Camera); View.Redraw(); }
            viewBeforeScene = null;
            ShowAbout(selected);
        }

        int SceneMs => Math.Max(scene?.TotalMs ?? 0, sceneRun?.EndMs ?? 0);

        void BeginScene()
        {
            if (sceneRun != null) View.BeginScene(sceneRun, sceneFiles.Animation);
        }

        /// <summary>What is being said: the words under the picture, and the voice when a line starts while the scene plays.</summary>
        void ShowTalk(double ms)
        {
            var lines = View.Stage?.LinesAt(ms).ToList();
            SceneTalkBox.IsVisible = lines is { Count: > 0 };
            if (lines is not { Count: > 0 }) return;
            SceneTalkText.Text = string.Join("\n", lines.Select(l => $"{sceneFiles.SpeakerName(l.Speaker)}: {sceneFiles.Line(l.Line) ?? "(line " + l.Line + ")"}"));
        }

        readonly Stopwatch soundWait = new Stopwatch();

        /// <summary>Mixes the scene's sound unless it is there already, to be played from the moment the scene is at.</summary>
        void PrepareSound()
        {
            soundWait.Restart();
            soundAt = 0;
            var of = (sceneRun, SceneVoices.IsChecked == true, SceneSounds.IsChecked == true);
            if (soundtrack != null && of == soundtrackOf) return;
            soundtrackOf = of;
            soundtrack = null;
            if (sceneRun == null || sceneWorld == null || !SoundPlayback.Available || !(of.Item2 || of.Item3)) return;
            var (path, world, files, length) = (scene, sceneWorld, sceneFiles, SceneMs);
            soundtrack = Task.Run(() => new SceneSoundtrack(of.sceneRun, path, world, files, length, of.Item2, of.Item3));
        }

        void PlaySound(double ms)
        {
            if (double.IsNaN(soundAt) || sceneClock.ElapsedMilliseconds < soundAt || soundtrack is not { IsCompleted: true }) return;
            soundAt = double.NaN;
            if (soundtrack.IsCompletedSuccessfully) SoundPlayback.Play(soundtrack.Result.Wav(ms));
            else StatusText.Text = "The scene's sound could not be read: " + soundtrack.Exception?.GetBaseException().Message;
        }

        void OnSceneSoundChoice(object sender, RoutedEventArgs e)
        {
            if (sceneTimer == null) return;
            SoundPlayback.Stop();
            PrepareSound();
            soundAt = 1;        // the scene goes on meanwhile
        }

        /// <summary>What the scene has beside the camera, and what of it is not shown here.</summary>
        string SceneSummary()
        {
            if (sceneRun == null) return "";
            var parts = new List<string>();
            int moved = sceneRun.Actors.Count(a => a.Touched);
            if (moved > 0) parts.Add(moved == 1 ? "1 object or character takes part" : $"{moved} objects and characters take part");
            if (sceneRun.Lines.Count > 0)
                parts.Add($"{sceneRun.Lines.Count} line{(sceneRun.Lines.Count == 1 ? "" : "s")} said by {string.Join(", ", sceneRun.Lines.Select(l => sceneFiles.SpeakerName(l.Speaker)).Distinct())}"
                          + (sceneRun.Lines.Exists(l => l.Varies) ? " (what is said depends on the game so far)" : ""));
            if (sceneRun.Elsewhere.Count > 0)
                parts.Add($"{string.Join(", ", sceneRun.Elsewhere.Select(sceneFiles.SpeakerName))} {(sceneRun.Elsewhere.Count == 1 ? "comes" : "come")} to this map later in the story: heard here, not seen");
            if (sceneRun.Effects.Exists(e => e.Known)) parts.Add("light and effects are shown close to the game's");
            var hidden = sceneRun.Events.Where(e => e.Kind == SceneEventKind.Effect ? !SceneEffect.Knows(e.Value) : e.Kind is SceneEventKind.Movie or SceneEventKind.Other)
                .Select(e => e.Kind == SceneEventKind.Effect ? $"effect {e.Value}" : e.Kind == SceneEventKind.Movie ? "a movie" : e.Text.Replace('_', ' ')).Distinct().ToList();
            if (hidden.Count > 0) parts.Add("not shown here: " + string.Join(", ", hidden));
            if (sceneRun.Guesses > 0) parts.Add("some of its scripts depend on the game so far: the branch with the camera moves is shown");
            return parts.Count == 0 ? "" : string.Join("; ", parts) + ".";
        }
    }
}
