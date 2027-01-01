using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Threading;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    // View > Jump to after its script (J): a lever pulled, a zone entered, and the map seen as it is then. Editing goes on meanwhile.
    public partial class MainWindow
    {
        readonly List<(MapObject Starter, int Script)> afterShown = new();
        bool afterAsked, afterSearching;

        async void OnToggleAfter(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            if (selected?.Source is not { } o)
            {
                if (afterShown.Count > 0) AfterOff();
                else StatusText.Text = "Select a lever, a trigger zone, or something a script moves, and press J to see it as after the script.";
                return;
            }
            var world = WorldForAfter();
            if (world == null) { StatusText.Text = "The scripts of this map cannot be read."; return; }
            if (AfterScripts.ScriptsOf(o, world) is { Count: > 0 } own) { ToggleAfter(o, own[0]); return; }
            // it has none itself: what does something to it?
            if (afterShown.FindIndex(s => AfterScripts.Of(s.Starter, s.Script, world).Changed.Any(c => c.Source == o)) is >= 0 and var i)
            {
                afterShown.RemoveAt(i);
                ShowAfter();
                StatusText.Text = "As at the start again.";
                return;
            }
            if (afterSearching) return;
            afterSearching = true;
            StatusText.Text = "Looking for a script that changes it…";
            var ed = editor;
            AfterScripts found = null;
            try { found = await Task.Run(() => AfterScripts.ThatChanges(o, world)); }
            catch (InvalidOperationException) { }         // the map was edited meanwhile
            finally { afterSearching = false; }
            if (editor != ed) return;
            if (found == null) StatusText.Text = "No script near it moves, turns, shows or hides it.";
            else ToggleAfter(found.Starter, found.Script);
        }

        void ToggleAfter(MapObject starter, int script)
        {
            int at = afterShown.IndexOf((starter, script));
            if (at >= 0) afterShown.RemoveAt(at); else afterShown.Add((starter, script));
            var last = ShowAfter();
            string who = $"{TypeCatalog.Called(starter.Type, typeNames?[starter.Type]) ?? "type " + starter.Type}";
            StatusText.Text = at >= 0 ? "As at the start again."
                : last == null || last.Changed.Count == 0 ? $"The script of {who} moves, turns, shows or hides nothing here."
                : $"As after the script of {who}: {Some(last.Changed.Count)} changed. Clicks go through them; J shows the start again." + (last.GoesOn ? " It goes on for ever: this is one moment of it." : "")
                  + (last.Guesses > 0 ? " It asks for things only a running game knows; this is how a new game would answer." : "");
            if (at < 0 && last is { Changed.Count: 0 }) { afterShown.Remove((starter, script)); ShowAfter(); }
        }

        void OnAfterOff(object sender, RoutedEventArgs e) => AfterOff();
        void AfterOff() { afterShown.Clear(); ShowAfter(); StatusText.Text = "As at the start again."; }

        SceneWorld WorldForAfter()
        {
            if (scenesStale || sceneWorld == null) { ReadSceneWorld(); scenesStale = true; }       // the list of scenes is still to be made anew
            return sceneWorld;
        }

        /// <summary>Works the shown scripts out from the map as it is now; gives the last one.</summary>
        AfterScripts ShowAfter()
        {
            afterShown.RemoveAll(s => s.Starter.Removed);
            var all = new List<AfterScripts>();
            if (afterShown.Count > 0 && WorldForAfter() is { } world) all = afterShown.Select(s => AfterScripts.Of(s.Starter, s.Script, world)).ToList();
            View.SetAfter(all.SelectMany(a => a.Changed).ToList());
            ShowSeeing();
            return all.LastOrDefault();
        }

        /// <summary>After an edit: once for all that happens in the same moment.</summary>
        void AfterEdited()
        {
            LinksEdited();
            if (afterShown.Count == 0 || afterAsked) return;
            afterAsked = true;
            Dispatcher.UIThread.Post(() => { afterAsked = false; ShowAfter(); }, DispatcherPriority.Background);
        }
    }
}
