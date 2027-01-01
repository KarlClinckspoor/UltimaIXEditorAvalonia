using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // Script lines (K): from the object under the mouse, or else the selected one, to all its scripts name, and to it from all whose scripts name it.
    public partial class MainWindow
    {
        ScriptLinks links;
        bool linksAsked;
        int linksRun;
        SceneObject linksUnder;
        MapCharacter linksPerson;

        void OnToggleLinks(object sender, RoutedEventArgs e)
        {
            bool on = !LinkLines.IsVisible && editor != null;
            LinkLines.IsVisible = LinksKey.IsVisible = on;
            LinksButton.IsChecked = on;
            if (!on) { links = null; LinkLines.Lines.Clear(); return; }
            if (LinkLines.View == null)
            {
                LinkLines.View = View;
                View.Drawing += () => { if (LinkLines.IsVisible) LinkLines.InvalidateVisual(); };
                View.ObjectHovered += o => { if (o == linksUnder) return; linksUnder = o; ShowLinks(); };
                View.PersonHovered += p => { if (p == linksPerson) return; linksPerson = p; ShowLinks(); };
            }
            ShowLinks();
        }

        void ShowLinks()
        {
            if (!LinkLines.IsVisible) return;
            LinkLines.Lines.Clear();
            if (links == null)
            {
                LinksUses.Text = "reading the scripts of this map…";
                LinksUsedBy.Text = "";
                LinkLines.InvalidateVisual();
                ReadLinks();
                return;
            }
            if (linksUnder?.Source.Removed == true) linksUnder = null;
            var person = linksPerson ?? (linksUnder == null ? View.SelectedPerson : null);
            var o = person != null ? links.Character(person.Npc) : (linksUnder ?? selected)?.Source;
            int uses = 0, users = 0;
            if (o != null)
            {
                var here = Middle(o);
                foreach (var l in links.Of(o)) LinkLines.Lines.Add((here, Middle(l.To), LinksOverlay.Uses, l.OnlyLooks));
                foreach (var l in links.To(o)) LinkLines.Lines.Add((Middle(l.From), here, LinksOverlay.UsedBy, l.OnlyLooks));
                (uses, users) = (links.Of(o).Count, links.To(o).Count);
            }
            LinksUses.Text = o == null ? "what its scripts work on" : $"its scripts work on {uses}" + (uses > 0 && ScriptLinks.NeverRuns(o) ? ", but never run: its link number is 0" : "")
                + (o != null && links.MapsOf(o) is { Count: > 0 } to ? $", and lead to {string.Join(", ", to.Select(n => MapInWords(n) is var w && char.IsDigit(w[0]) ? "map " + w : w))}" : "");
            LinksUsedBy.Text = o == null ? "what works on it" : $"{users} work{(users == 1 ? "s" : "")} on it";
            LinkLines.InvalidateVisual();

            Vector3 Middle(MapObject m) => editor.Objects.Of(m) is { } s ? View.MiddleOf(s) : MapView.OnMap(links.PlaceOf(m) + new Vector3(0, 0, 76));
        }

        bool linksReading;
        /// <summary>Goes through the scripts of the whole map, beside the window's own work: a second on the largest.</summary>
        async void ReadLinks()
        {
            if (linksReading || WorldForAfter() is not { } world) return;
            linksReading = true;
            int run = linksRun;
            ScriptLinks read = null;
            try { read = await Task.Run(() => new ScriptLinks(world)); }
            catch (InvalidOperationException) { run = -1; }         // the map was edited meanwhile
            finally { linksReading = false; }
            if (run == linksRun) links = read;
            ShowLinks();
        }

        /// <summary>After an edit or another map: once for all that happens in the same moment.</summary>
        void LinksEdited()
        {
            links = null;
            linksRun++;
            linksUnder = null;
            linksPerson = null;
            if (!LinkLines.IsVisible || linksAsked) return;
            linksAsked = true;
            Dispatcher.UIThread.Post(() => { linksAsked = false; ShowLinks(); }, DispatcherPriority.Background);
        }
    }
}
