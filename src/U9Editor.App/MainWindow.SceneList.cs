using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using U9Editor.Core;

namespace U9Editor.App
{
    // The list of the section Scenes: names the user gives, and which scenes it shows (Britannia has 131).
    public partial class MainWindow
    {
        List<SceneEntry> sceneEntries = new List<SceneEntry>();
        SceneLabels sceneLabels;
        int cameraPoints;
        /// <summary>The list is being filled again: what is selected in it stays, and nothing is to follow from that.</summary>
        bool listingScenes;
        DispatcherTimer scenesFollow;

        static string SceneNamesFile => Path.Combine(Settings.Folder, "scene-names.json");

        void MakeEntries()
        {
            string problem = null;
            if (sceneLabels == null)
                try { sceneLabels = SceneLabels.Load(SceneNamesFile); }
                catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { problem = e.Message; }
            if (problem != null) StatusText.Text = "The names of scenes could not be read: " + problem;
            var names = sceneLabels != null && editor != null ? sceneLabels.Of(editor.MapNumber, scenes) : new Dictionary<CameraPath, string>();
            sceneEntries = triggerScripts == null || sceneFiles == null ? new List<SceneEntry>()
                : SceneEntry.Of(scenes, triggerScripts, names, sceneFiles.SpeakerName, t => typeNames?[t]);
        }

        SceneItem ItemOf(SceneEntry e) => (ScenesList.ItemsSource as List<SceneItem>)?.Find(i => i.Entry == e);

        string SceneCount()
        {
            int shown = (ScenesList.ItemsSource as List<SceneItem>)?.Count ?? 0;
            return $"Scenes: {(shown == scenes.Count ? "" : $"{shown} of ")}{scenes.Count}; {cameraPoints} camera points on this map";
        }

        /// <summary>
        /// Fills the list with the scenes that fit the filter, and the one to keep even if it does not. That one stays selected
        /// without its moves being filled in again; with select false the caller selects it, and they are.
        /// </summary>
        void ListScenes(SceneEntry keep, bool select = true)
        {
            bool near = SceneNear.IsChecked == true && View.Space != null;
            double radius = 0;
            if (near && !(double.TryParse(SceneRadius.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out radius) && radius > 0)) near = false;
            var at = View.Camera.Target;
            var items = sceneEntries.Where(e => e.Matches(SceneFilterText.Text))
                .Select(e => new SceneItem { Entry = e, Away = near ? e.DistanceFrom(at.X, View.Space.Row(at.Z), View.Space) : null })
                .Where(i => !near || i.Away <= radius || i.Entry == keep).ToList();
            if (keep != null && items.All(i => i.Entry != keep)) items.Insert(0, new SceneItem { Entry = keep });
            if (near) items = items.OrderBy(i => i.Away ?? 0).ToList();
            if (ScenesList.ItemsSource is List<SceneItem> old && old.Select(i => i.ToString()).SequenceEqual(items.Select(i => i.ToString())) && old.Select(i => i.Entry).SequenceEqual(items.Select(i => i.Entry))) return;
            bool outer = listingScenes;
            listingScenes = true;
            try
            {
                ScenesList.ItemsSource = items;
                ScenesList.SelectedItem = select && keep != null ? ItemOf(keep) : null;
            }
            finally { listingScenes = outer; }
        }

        void OnSceneFilter(object sender, RoutedEventArgs e)
        {
            if (ScenesList == null || SceneNear == null || SceneRadius == null) return;      // while the window is made
            ListScenes((ScenesList.SelectedItem as SceneItem)?.Entry);
            ScenesHeader.Text = SceneCount();
        }

        /// <summary>The list of scenes near the view follows the camera, a few times a second and not while a scene plays.</summary>
        void ScenesFollow()
        {
            if (SceneNear.IsChecked != true || sceneTimer != null) return;
            if (scenesFollow == null)
            {
                scenesFollow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                scenesFollow.Tick += (_, _) =>
                {
                    scenesFollow.Stop();
                    if (sceneTimer == null) OnSceneFilter(null, null);
                };
            }
            if (!scenesFollow.IsEnabled) scenesFollow.Start();
        }

        void OnSceneGo(object sender, TappedEventArgs e)
        {
            if (sceneTimer != null || ScenesList.SelectedItem is not SceneItem { Path.Shots.Count: > 0 } it) return;
            it.Path.Shots[0].Point.Pose.ApplyTo(View.Camera);
            View.Redraw();
            ScenesFollow();
        }

        void NameFieldOf(SceneEntry e)
        {
            SceneName.IsEnabled = SceneNameSet.IsEnabled = e != null && sceneLabels != null;
            SceneName.Text = e?.Label ?? "";
            SceneName.Watermark = e != null ? e.About : "pick a scene to name it";
        }

        void OnSceneNameKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { OnSceneNameSet(sender, e); e.Handled = true; } }

        void OnSceneNameSet(object sender, RoutedEventArgs e)
        {
            if (ScenesList.SelectedItem is not SceneItem it || editor == null || sceneLabels == null) return;
            try { sceneLabels.Set(editor.MapNumber, scenes, it.Path, SceneName.Text); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { StatusText.Text = "The name was not kept: " + ex.Message; return; }
            int number = it.Entry.Number;
            MakeEntries();
            var now = sceneEntries[number];
            ListScenes(now);
            NameFieldOf(now);
            ScenesHeader.Text = SceneCount();
            ShowAbout(selected);
            StatusText.Text = now.Label != null ? $"Scene #{number} is now called \"{now.Label}\"." : $"Scene #{number} has no name of its own any more.";
        }
    }
}
