using System;
using System.IO;
using System.Linq;
using Avalonia.Interactivity;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    // The schedule window's link to the main window.
    public partial class MainWindow : IScheduleHost
    {
        NpcScheduleFile npcSchedules;
        ScheduleWindow scheduleWindow;
        NpcTable characters;

        void LoadSchedules()
        {
            npcSchedules = null;
            characters = null;
            scheduleWindow?.Close();
            sceneFiles = null;          // it reads the game folder and these schedules
            try
            {
                if (GamePaths.Find(game.Root, "static/activity.flx") is string path) npcSchedules = NpcScheduleFile.Load(path);
                if (GamePaths.Find(game.Root, "runtime/npc.flx") is string npc) characters = NpcTable.Load(npc);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { StatusText.Text = "The NPC schedules cannot be read: " + ex.Message; }
        }

        MapEditor IScheduleHost.Editor => editor;
        string IScheduleHost.NpcName(int npc) => characters != null && npc < characters.Count ? characters[npc].Name : "";
        string IScheduleHost.TypeName(int type) => typeNames?[type];
        Highway IScheduleHost.PickedHighway => PickedHighway;
        int IScheduleHost.SelectedPoint => editor?.HighwayPointOf(selected)?.Id ?? 0;

        string IScheduleHost.RunEdit(Action a)
        {
            if (editor == null) return "Open a map first.";
            string no = null;
            try { a(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is InvalidDataException) { no = ex.Message; }
            UpdateTitle();
            return no;
        }

        /// <summary>Goes to where an entry leads, on this map, with its highway picked in the section Highways.</summary>
        void IScheduleHost.ShowPlace(ScheduleEntry e)
        {
            if (e.Tag is not (1 or 2 or 3) || highways?[e.A] is not { } p) { StatusText.Text = "Only highways and highway points are on the map."; return; }
            if (highwayPlaces?.MapOf(p.Id) is int map && map != editor?.MapNumber) { StatusText.Text = map < 0 ? $"No map has a marker for point {p.Id}." : $"Point {p.Id} is on map {map}: open that map first."; return; }
            ShowSection(HighwaySection);
            if (e.Tag != 3)
            {
                HighwayFilter.Text = "";
                ShowHighways();
                HighwayList.SelectedItem = (HighwayList.ItemsSource as System.Collections.Generic.List<HighwayItem>)?.FirstOrDefault(i => i.Way.From == e.A && i.Way.To == e.B);
                if (HighwayList.SelectedItem != null) HighwayList.ScrollIntoView(HighwayList.SelectedItem);
            }
            View.LookAt(p.X / 128.0, p.Y / 128.0, 25);
        }

        void OnSchedulesEdited(int npc)
        {
            if (editor != null) editors[editor.MapNumber] = editor;
            ShowHighways();
            scheduleWindow?.Changed(npc);
            UpdateTitle();
        }

        void OnCharacterEdited(int npc)
        {
            if (editor != null) editors[editor.MapNumber] = editor;
            ShowHighways();
            ShowPeople();
            if (View.SelectedPerson is { } p) ShowPerson(p);
            scheduleWindow?.Changed(npc);
            UpdateTitle();
        }

        void OnTypeRenamed(int type)
        {
            if (editor != null) editors[editor.MapNumber] = editor;
            foreach (var ed in OpenEditors)
                foreach (var o in ed.Objects.All.Where(o => o.Source.Type == type)) o.Name = typeNames[type];
            ListTypes();
            RefreshTypeList();
            Select(selected);
            UpdateTitle();
        }

        /// <summary>The selected object's place, else the ground in the middle of the view.</summary>
        (int Map, int X, int Y, int Z, string What)? IScheduleHost.PlaceForHome()
        {
            if (editor == null) return null;
            if (selected is { } o) return (editor.MapNumber, o.Source.MapX, o.Source.MapY, o.Source.Z, "where the selected object is");
            return View.KitPointAt(new Avalonia.Point(View.Bounds.Width / 2, View.Bounds.Height / 2)) is { } k ? (editor.MapNumber, (int)k.MapX, (int)k.MapY, (int)k.Z, "in the middle of the view") : null;
        }

        void IScheduleHost.ShowHome(int npc)
        {
            if (characters?.PlaceOf(npc) is not { } p) return;
            if (p.Map != editor?.MapNumber)
            {
                if (maps.FirstOrDefault(m => m.Number == p.Map) is not { } m) { StatusText.Text = $"There is no map {p.Map}."; return; }
                lookAfterLoad = (p.MapX / 128f, p.MapY / 128f);
                MapBox.SelectedItem = m;
            }
            else View.LookAt(p.MapX / 128.0, p.MapY / 128.0, 25);
        }

        /// <summary>Undo, redo and save in a window whose changes are steps of the map.</summary>
        /// <param name="say">Shows there what the main window's status line says; null: the line is enough.</param>
        void PassKeys(Avalonia.Controls.Window w, Action<string> say = null) => w.KeyDown += (o, e) =>
        {
            if (e.Source is Avalonia.Controls.TextBox && e.Key != Avalonia.Input.Key.S || (e.KeyModifiers & Avalonia.Input.KeyModifiers.Control) == 0) return;
            if (e.Key == Avalonia.Input.Key.Z) { if ((e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0) OnRedo(null, null); else OnUndo(null, null); }
            else if (e.Key == Avalonia.Input.Key.Y) OnRedo(null, null);
            else if (e.Key == Avalonia.Input.Key.S) OnSave(null, null);
            else return;
            e.Handled = true;
            say?.Invoke(StatusText.Text);
        };

        void OnOpenSchedules(object sender, RoutedEventArgs e) => OpenSchedules();

        /// <summary>Opens the schedule window (one), at the selected character.</summary>
        void OpenSchedules()
        {
            if (npcSchedules == null) { StatusText.Text = "This game folder has no static/activity.flx."; return; }
            if (scheduleWindow == null)
            {
                scheduleWindow = new ScheduleWindow(this);
                scheduleWindow.Closed += (o, e) => scheduleWindow = null;
                PassKeys(scheduleWindow, t => scheduleWindow?.Say(t));
                scheduleWindow.Show(this);
            }
            else scheduleWindow.Activate();
            if (PersonSelected(NpcSchedules.Npcs - 1) is > 0 and var npc) scheduleWindow.Open(npc);
        }
    }
}
