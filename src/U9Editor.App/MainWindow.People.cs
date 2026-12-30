using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Interactivity;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // The characters that live on the open map: shown in the view, moved there, and in the panel of the selected object.
    public partial class MainWindow
    {
        /// <summary>runtime/nonfixed.0, which holds the characters' objects.</summary>
        ObjectMap characterObjects;

        void InitPeople()
        {
            View.PersonPicked += ShowPerson;
            View.PersonHovered += c => { if (c != null) objectStatus = $"{c.Name}, character {c.Npc}: where a new game puts them"; };
            View.PersonDragged += (c, x, y, z) =>
            {
                if (!Edit(() => editor.MoveCharacter(c.Npc, editor.MapNumber, x, y, z))) { ShowPeople(); return; }
                StatusText.Text = $"A new game now puts {c.Name} at ({x / 128.0:0.##}, {y / 128.0:0.##}). Ctrl+Z undoes it.";
            };
        }

        /// <summary>Shows who lives on the open map.</summary>
        void ShowPeople()
        {
            if (editor == null || characters == null) { View.SetPeople(Array.Empty<MapCharacter>(), null); ListPeople(new()); return; }
            characterObjects ??= LoadObjectFile("runtime", "nonfixed", 0, ObjectFileKind.Nonfixed);
            var here = MapCharacter.On(editor.MapNumber, characters, characterObjects, typeTable).ToList();
            ListPeople(here);
            View.SetPeople(here, sceneFiles != null ? sceneFiles.Animation : null);
        }

        bool listingPeople;

        /// <summary>The section Characters here: everyone who lives on this map.</summary>
        void ListPeople(System.Collections.Generic.List<MapCharacter> here)
        {
            listingPeople = true;
            PeopleList.ItemsSource = here.Select(c => new PersonItem(c)).OrderBy(p => p.Text, StringComparer.OrdinalIgnoreCase).ToList();
            PeopleHeader.Text = here.Count == 0 ? "Nobody lives on this map." : here.Count == 1 ? "One character lives here." : $"{here.Count} characters live here. Click one to go there.";
            MarkPerson(View.SelectedPerson);
            listingPeople = false;
        }

        sealed record PersonItem(MapCharacter Who)
        {
            public string Text => string.Create(CultureInfo.InvariantCulture, $"{Who.Name}  ({Who.Npc}), at {Who.MapX / 128.0:0}, {Who.MapY / 128.0:0}");
            public override string ToString() => Text;
        }

        void MarkPerson(MapCharacter c)
        {
            bool was = listingPeople;
            listingPeople = true;
            PeopleList.SelectedItem = c == null ? null : (PeopleList.ItemsSource as System.Collections.Generic.List<PersonItem>)?.FirstOrDefault(p => p.Who.Npc == c.Npc);
            listingPeople = was;
        }

        void OnPersonListed(object sender, Avalonia.Controls.SelectionChangedEventArgs e)
        {
            if (listingPeople || PeopleList.SelectedItem is not PersonItem p || View.Space == null) return;
            if (!View.PeopleShown) { PeopleItem.IsChecked = true; View.PeopleShown = true; }
            View.SelectPerson(p.Who);
            View.Camera.Target = new System.Numerics.Vector3(p.Who.MapX / 128f, MapSpace.WorldYFromObject(p.Who.Z), View.Space.WorldZ(p.Who.MapY / 128f));
            View.Redraw();
        }

        void ShowPerson(MapCharacter c)
        {
            MarkPerson(c);
            if (c == null) return;
            ObjectFields.IsEnabled = true;
            EditYaw.IsEnabled = false;
            ObjectButtons.IsVisible = false;
            PersonButtons.IsVisible = true;
            ObjectTitle.Text = $"{c.Name}, character {c.Npc}";
            var ci = CultureInfo.InvariantCulture;
            EditX.Text = (c.MapX / 128.0).ToString("0.###", ci);
            EditRow.Text = (c.MapY / 128.0).ToString("0.###", ci);
            EditZ.Text = c.Z.ToString(ci);
            EditYaw.Text = (Math.Round(MapEditor.Yaw(c.Rotation), 1) + 0.0).ToString("0.#", ci);
            ObjectDetails.Text = $"This is where a new game puts them; their schedule takes them from there. Draws model {c.Model}.";
        }

        /// <summary>The selected object's panel for an object again.</summary>
        void PanelForObjects()
        {
            EditYaw.IsEnabled = true;
            ObjectButtons.IsVisible = true;
            PersonButtons.IsVisible = false;
        }

        void MovePersonTo(int x, int y, int z)
        {
            if (View.SelectedPerson is not { } c) return;
            if (x < 0 || y < 0 || x >= View.Space.Width * 128 || y >= View.Space.Height * 128) { StatusText.Text = "Not done: that is outside the map."; return; }
            Edit(() =>
            {
                if (editor.MoveCharacter(c.Npc, editor.MapNumber, x, y, z)) StatusText.Text = $"A new game now puts {c.Name} at ({x / 128.0:0.##}, {y / 128.0:0.##}). Ctrl+Z undoes it.";
            });
        }

        void OnPersonToGround(object sender, RoutedEventArgs e)
        {
            if (View.SelectedPerson is { } c) MovePersonTo(c.MapX, c.MapY, editor.GroundZ(c.MapX, c.MapY));
        }

        void OnPersonSchedule(object sender, RoutedEventArgs e) => OpenSchedules();
        async void OnPersonTalk(object sender, RoutedEventArgs e) => await OpenConversations();
        void OnPersonFight(object sender, RoutedEventArgs e) => OpenCombat();
        void OnTogglePeople(object sender, RoutedEventArgs e) => View.PeopleShown = PeopleItem.IsChecked;

        /// <summary>The number of the selected character, whether it lives here or stands among the map's objects; 0 for none.</summary>
        int PersonSelected(int last) => View.SelectedPerson?.Npc ?? (selected is { } o && o.Source.Type is > 0 && o.Source.Type <= last ? o.Source.Type : 0);
    }
}
