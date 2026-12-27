using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using static U9Editor.Core.MapEditor;

namespace U9Editor.App
{
    // The Highways tab: the ways NPCs travel by (static/highway.dat), over the map.
    public partial class MainWindow
    {
        HighwayFile highways;
        HighwayPlaces highwayPlaces;
        NpcTable highwayNpcs;

        enum HighwayPick { None, Way, Insert, Point }
        HighwayPick highwayPick;
        readonly List<HighwayStop> highwayStops = new();
        bool fillingHighways;

        sealed class HighwayItem
        {
            public Highway Way;
            public string Text;
            public override string ToString() => Text;
        }

        void InitHighways()
        {
            HighwayLines.View = View;
            View.FrameDrawn += () => { if (HighwayLines.IsVisible) HighwayLines.InvalidateVisual(); };
            View.ClickTaken = OnHighwayClick;
            SideTabs.SelectionChanged += (s, e) => { if (e.Source == SideTabs) ShowHighwayLines(); };
        }

        /// <summary>Reads the network of the game just opened; where its points are takes reading every map, done in the background.</summary>
        void LoadHighways()
        {
            StopHighwayPick(null);
            highways = null;
            highwayPlaces = null;
            highwayNpcs = null;
            string root = game.Root, path = GamePaths.Find(root, "static/highway.dat");
            if (path == null) return;
            HighwayFile file;
            try { file = highways = HighwayFile.Load(path); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { HighwayHeader.Text = "The highways cannot be read: " + ex.Message; return; }
            Task.Run(() =>
            {
                try
                {
                    var maps = Directory.EnumerateFiles(Path.Combine(root, "runtime"), "nonfixed.*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
                        .Select(f => (File: f, Map: int.TryParse(Path.GetExtension(f).TrimStart('.'), out int n) ? n : -1)).Where(f => f.Map >= 0)
                        .Select(f => { try { return (f.Map, Objects: ObjectMap.Load(f.File, ObjectFileKind.Nonfixed)); } catch (InvalidDataException) { return (f.Map, null); } })
                        .Where(f => f.Objects != null);
                    string activity = GamePaths.Find(root, "static/activity.flx"), npc = GamePaths.Find(root, "runtime/npc.flx");
                    var places = HighwayPlaces.Find(file, maps, activity != null ? NpcSchedules.Load(activity) : null);
                    var people = npc != null ? NpcTable.Load(npc) : null;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (highways != file) return;      // another game was opened meanwhile
                        highwayPlaces = places;
                        highwayNpcs = people;
                        foreach (var ed in editors.Values.Append(editor).Where(x => x != null)) ed.HighwayPlaces = places;
                        ShowHighways();
                    });
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    Dispatcher.UIThread.Post(() => HighwayHeader.Text = "The highways cannot be shown: " + ex.Message);
                }
            });
        }

        void OnToggleHighways(object sender, RoutedEventArgs e) => ShowHighwayLines();
        void OnHighwaysEdited() { if (editor != null) editors[editor.MapNumber] = editor; ShowHighways(); UpdateTitle(); }
        void OnHighwayFilter(object sender, TextChangedEventArgs e) => ShowHighways();

        string PeopleOf(IEnumerable<int> npcs) => string.Join(", ", npcs.Select(n => highwayNpcs != null && n < highwayNpcs.Count && highwayNpcs[n].Name is { Length: > 0 } name ? name : "NPC " + n));

        /// <summary>The highways of the open map in the list, the picked one's points, and the lines in the view.</summary>
        void ShowHighways()
        {
            if (editor == null || highways == null || highwayPlaces == null)
            {
                HighwayHeader.Text = highways == null ? "This game folder has no static/highway.dat." : "Reading where the points are…";
                HighwayList.ItemsSource = HighwayPoints.ItemsSource = null;
                ShowHighwayLines();
                return;
            }
            var here = editor.HighwaysHere();
            var had = (HighwayList.SelectedItem as HighwayItem)?.Way;
            int point = HighwayPoints.SelectedIndex;
            string q = HighwayFilter.Text?.Trim() ?? "";
            var items = here.Select(h => new HighwayItem { Way = h, Text = $"{h.From} → {h.To}   {h.Points.Count} points, cost {h.Cost}   {(highwayPlaces.Travellers(h.From, h.To) is { Count: > 0 } t ? PeopleOf(t) : "nobody")}" })
                            .Where(i => i.Text.Contains(q, StringComparison.OrdinalIgnoreCase) || (int.TryParse(q, out int id) && i.Way.Points.Contains(id))).ToList();
            fillingHighways = true;
            HighwayList.ItemsSource = items;
            HighwayList.SelectedItem = had == null ? null : items.FirstOrDefault(i => i.Way.From == had.From && i.Way.To == had.To);
            fillingHighways = false;
            int points = highways.Points.Count(p => highwayPlaces.MapOf(p.Id) == editor.MapNumber);
            HighwayHeader.Text = here.Count == 0 && points == 0 ? $"This map has no highways. The game has {highways.Highways.Count}, most of them on map 9."
                : $"{here.Count} highway{(here.Count == 1 ? "" : "s")} and {points} point{(points == 1 ? "" : "s")} on this map" + (items.Count < here.Count ? $", {items.Count} shown" : "") + ".";
            ShowHighwayPoints(point);
            ShowHighwayLines();
        }

        Highway PickedHighway => (HighwayList.SelectedItem as HighwayItem)?.Way;

        void ShowHighwayPoints(int keep = -1)
        {
            var h = PickedHighway;
            HighwayPoints.ItemsSource = h?.Points.Select((id, i) => $"{i + 1}:  point {id}" + (highways[id] is { } p ? $" at {p.X / 128.0:0.0}, {p.Y / 128.0:0.0}" : "")).ToList();
            if (h != null && keep >= 0 && keep < h.Points.Count) HighwayPoints.SelectedIndex = keep;
            HighwayDelete.IsEnabled = HighwayInsert.IsEnabled = HighwayTake.IsEnabled = h != null;
        }

        void OnHighwaySelected(object sender, SelectionChangedEventArgs e)
        {
            if (fillingHighways) return;
            ShowHighwayPoints();
            ShowHighwayLines();
        }

        void OnHighwayGo(object sender, TappedEventArgs e)
        {
            if (PickedHighway is { } h && highways[h.From] is { } p) View.LookAt(p.X / 128.0, p.Y / 128.0, 40);
        }

        void OnHighwayPointGo(object sender, TappedEventArgs e)
        {
            if (PickedHighway is not { } h || HighwayPoints.SelectedIndex is not (>= 0 and int i) || highways[h.Points[i]] is not { } p) return;
            View.LookAt(p.X / 128.0, p.Y / 128.0, 25);
            if (editor.HighwayPointsHere().TryGetValue(p.Id, out var at) && at.Marker != null) View.SelectObject(at.Marker);
        }

        /// <summary>The lines over the view: while the tab is open, or always with View > Highways.</summary>
        void ShowHighwayLines()
        {
            bool on = HighwaysItem.IsChecked || SideTabs.SelectedItem == HighwayTab;
            HighwayLines.IsVisible = on && editor != null && highwayPlaces != null && View.Space != null;
            if (!HighwayLines.IsVisible) return;
            var here = editor.HighwayPointsHere();
            var at = here.ToDictionary(p => p.Key, p => World(p.Value.Point.X, p.Value.Point.Y, p.Value.Marker?.Source.Z ?? editor.GroundZ(p.Value.Point.X, p.Value.Point.Y)));
            var ways = editor.HighwaysHere();
            var onWay = ways.SelectMany(h => h.Points).ToHashSet();
            HighwayLines.Dots = here.Select(p => new HighwayOverlay.Dot(p.Key, at[p.Key], onWay.Contains(p.Key), p.Value.Marker != null)).ToList();
            var legs = new HashSet<(int, int)>();
            foreach (var h in ways)
                for (int i = 1; i < h.Points.Count; i++)
                    if (at.ContainsKey(h.Points[i - 1]) && at.ContainsKey(h.Points[i])) legs.Add((Math.Min(h.Points[i - 1], h.Points[i]), Math.Max(h.Points[i - 1], h.Points[i])));
            HighwayLines.Legs = legs.Select(l => (at[l.Item1], at[l.Item2])).ToList();
            HighwayLines.Picked = PickedHighway?.Points.Where(at.ContainsKey).Select(id => at[id]).ToList() ?? new();
            HighwayLines.Making = highwayStops.Where(s => s.IsNew || at.ContainsKey(s.Id)).Select(s => s.IsNew ? World(s.X, s.Y, s.Z) : at[s.Id]).ToList();
            HighwayLines.InvalidateVisual();

            // a little above the ground, so that a line and the ground under it do not run into each other
            Vector3 World(float x, float y, float z) => new(x / MapSpace.ObjectUnitsPerPoint, MapSpace.WorldYFromObject(z + 24), View.Space.WorldZ(y / MapSpace.ObjectUnitsPerPoint));
        }

        /// <summary>The selected object, when it is a point's marker, said in the tab.</summary>
        void ShowHighwayOf(SceneObject o)
        {
            var p = editor?.HighwayPointOf(o);
            HighwayPointDelete.IsEnabled = p != null;
            if (p is not { } at) { HighwayPointText.Text = "Click a point in the view to select it. The Move tool (2) moves it with its highways."; return; }
            var ways = highways.Through(at.Id).ToList();
            var goers = highwayPlaces.Goers(at.Id);
            HighwayPointText.Text = $"Point {at.Id}: " + (ways.Count == 0 ? "on no highway" : $"on {string.Join(", ", ways.Select(h => $"{h.From} → {h.To}"))}") + "." +
                                    (goers.Count > 0 ? $" Schedules send {PeopleOf(goers)} straight here." : "");
        }

        // ---- making and changing

        void OnHighwayNew(object sender, RoutedEventArgs e)
        {
            if (highwayPick == HighwayPick.Way) { FinishHighway(); return; }
            BeginHighwayPick(HighwayPick.Way, "New highway: click existing points or the ground, in order. Enter or Finish makes it, Backspace removes the last point, Esc stops.");
            HighwayNew.Content = "Finish";
        }

        void OnHighwayInsert(object sender, RoutedEventArgs e)
        {
            if (PickedHighway is not { } h) return;
            if (HighwayPoints.SelectedIndex < 0 || HighwayPoints.SelectedIndex >= h.Points.Count - 1) { StatusText.Text = "Pick the point to insert after: any but the last."; return; }
            BeginHighwayPick(HighwayPick.Insert, $"Click the point that comes after {h.Points[HighwayPoints.SelectedIndex]}, or the ground for a new one. Esc stops.");
        }

        void OnHighwayTake(object sender, RoutedEventArgs e)
        {
            if (PickedHighway is not { } h) return;
            int i = HighwayPoints.SelectedIndex;
            if (i < 0) { StatusText.Text = "Pick a point of the highway first."; return; }
            Edit(() => { editor.TakeFromHighway(h, i); StatusText.Text = $"Took point {h.Points[i]} out of {h.From} → {h.To}. Ctrl+Z puts it back."; });
        }

        void OnHighwayDelete(object sender, RoutedEventArgs e)
        {
            if (PickedHighway is not { } h) return;
            var who = highwayPlaces.Travellers(h.From, h.To);
            Edit(() =>
            {
                editor.DeleteHighway(h);
                StatusText.Text = $"Deleted the highway {h.From} → {h.To}." + (who.Count > 0 ? $" {PeopleOf(who)} will no longer make this trip." : "") + " Ctrl+Z brings it back.";
            });
        }

        void OnHighwayPointNew(object sender, RoutedEventArgs e) => BeginHighwayPick(HighwayPick.Point, "Click the ground where the new point goes. Esc stops.");

        void OnHighwayPointDelete(object sender, RoutedEventArgs e)
        {
            var o = selected;
            if (editor?.HighwayPointOf(o) is not { } p) return;
            Edit(() => { editor.DeleteHighwayPoint(o); StatusText.Text = $"Deleted point {p.Id} and its marker. Ctrl+Z brings them back."; });
        }

        void BeginHighwayPick(HighwayPick pick, string say)
        {
            if (editor == null || highways == null || highwayPlaces == null) { StatusText.Text = "The highways are not loaded."; return; }
            SetMode(ViewMode.Select);
            StopHighwayPick(null);
            highwayPick = pick;
            StatusText.Text = say;
            View.Focus();
        }

        void StopHighwayPick(string say)
        {
            highwayPick = HighwayPick.None;
            highwayStops.Clear();
            HighwayNew.Content = "New highway…";
            if (say != null) { StatusText.Text = say; ShowHighwayLines(); }
        }

        /// <summary>A click in the view while points are picked: the point drawn there, else the ground.</summary>
        bool OnHighwayClick(Point at)
        {
            if (highwayPick == HighwayPick.None)
            {
                // with the tab open, a click on a point selects its marker
                if (SideTabs.SelectedItem != HighwayTab || !HighwayLines.IsVisible || View.Placing || View.Paste != null || HighwayLines.PointAt(at) is not (> 0 and int point)) return false;
                if (!editor.HighwayPointsHere().TryGetValue(point, out var there) || there.Marker == null) { StatusText.Text = $"Point {point} has no marker on this map."; return true; }
                View.SelectObject(there.Marker);
                return true;
            }
            int id = highwayPick == HighwayPick.Point ? 0 : HighwayLines.PointAt(at);
            HighwayStop stop;
            if (id > 0) stop = HighwayStop.At(id);
            else if (View.KitPointAt(at) is { } k) stop = HighwayStop.New((int)MathF.Round(k.MapX), (int)MathF.Round(k.MapY), (int)MathF.Round(k.Z));
            else { StatusText.Text = "There is no ground there."; return true; }
            switch (highwayPick)
            {
                case HighwayPick.Way:
                    if (highwayStops.Count > 0 && !stop.IsNew && highwayStops[^1].Id == stop.Id) return true;
                    highwayStops.Add(stop);
                    SayHighwayStops();
                    ShowHighwayLines();
                    break;
                case HighwayPick.Insert when PickedHighway is { } h:
                    int after = HighwayPoints.SelectedIndex;
                    StopHighwayPick(null);
                    Edit(() =>
                    {
                        var now = editor.InsertHighwayPoint(h, after, stop);
                        StatusText.Text = $"Point {now.Points[after + 1]} is now on {h.From} → {h.To}, cost {now.Cost}. Ctrl+Z undoes it.";
                    });
                    HighwayPoints.SelectedIndex = after + 1;
                    break;
                case HighwayPick.Point:
                    StopHighwayPick(null);
                    Edit(() =>
                    {
                        int made = editor.NewHighwayPoint(stop.X, stop.Y, stop.Z);
                        if (editor.HighwayPointsHere().TryGetValue(made, out var p) && p.Marker != null) View.SelectObject(p.Marker);
                        StatusText.Text = $"Made point {made}. Ctrl+Z undoes it.";
                    });
                    break;
                default: StopHighwayPick(null); break;
            }
            return true;
        }

        void SayHighwayStops() =>
            StatusText.Text = $"New highway: {highwayStops.Count} point{(highwayStops.Count == 1 ? "" : "s")}. Enter makes it, Backspace removes the last point, Esc stops.";

        void FinishHighway()
        {
            if (highwayStops.Count < 2) { StatusText.Text = "A highway needs at least two points. Esc stops."; return; }
            var stops = highwayStops.ToList();
            bool back = HighwayBack.IsChecked == true;
            Edit(() =>
            {
                var h = editor.NewHighway(stops, back);
                StopHighwayPick(null);
                HighwayFilter.Text = "";
                ShowHighways();
                HighwayList.SelectedItem = (HighwayList.ItemsSource as List<HighwayItem>)?.FirstOrDefault(i => i.Way.From == h.From && i.Way.To == h.To);
                if (HighwayList.SelectedItem != null) HighwayList.ScrollIntoView(HighwayList.SelectedItem);
                StatusText.Text = $"Made the highway {h.From} → {h.To}{(back && h.From != h.To ? " and the way back" : "")}, cost {h.Cost}." +
                                  (highwayPlaces.Travellers(h.From, h.To).Count == 0 ? " No schedule uses it." : "") + " Ctrl+Z undoes it.";
            });
        }

        /// <summary>The keys while points are picked.</summary>
        bool HighwayKey(Key key)
        {
            if (highwayPick == HighwayPick.None) return false;
            switch (key)
            {
                case Key.Escape: StopHighwayPick("Stopped."); return true;
                case Key.Enter when highwayPick == HighwayPick.Way: FinishHighway(); return true;
                case Key.Back when highwayPick == HighwayPick.Way:
                    if (highwayStops.Count > 0) highwayStops.RemoveAt(highwayStops.Count - 1);
                    SayHighwayStops();
                    ShowHighwayLines();
                    return true;
            }
            return false;
        }
    }
}
