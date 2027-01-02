using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Interactivity;
using U9.Formats.Triggers.Language;
using U9Editor.Core;

namespace U9Editor.App
{
    // The trigger script editor's link to the main window: the scripts, the names, the open map's undo steps.
    public partial class MainWindow : IScriptHost
    {
        TriggerNames triggerNames, baseTriggerNames;
        ScriptEditorWindow scriptWindow;

        /// <summary>The editor's own names (shipped next to the program) and the user's, which win.</summary>
        static string ShippedNamesFile => Path.Combine(AppContext.BaseDirectory, "names", "trigger-names.txt");
        static string UserNamesFile => Path.Combine(Settings.Folder, "trigger-names.txt");

        void LoadTriggerNames()
        {
            var flags = U9.Formats.Saves.StoryFlagNames.Load(game == null ? null : U9.Mods.GamePaths.FindExe(game.Root));
            baseTriggerNames = TriggerNames.Build(typeNames, typeTable, flags, ShippedNamesFile);
            triggerNames = TriggerNames.Build(typeNames, typeTable, flags, ShippedNamesFile, UserNamesFile);
            triggerNames.HasMap = n => maps.Count == 0 || maps.Any(m => m.Number == n);
            if (triggerNames.Problems.Count > 0) StatusText.Text = "Names file: " + string.Join("; ", triggerNames.Problems.Take(3));
        }

        U9.Formats.Triggers.TriggerScripts IScriptHost.Scripts => triggerScripts;
        TriggerNames IScriptHost.Names => triggerNames ??= new TriggerNames();
        TriggerNames IScriptHost.ShippedNames => baseTriggerNames;
        MapEditor IScriptHost.Editor => editor;

        int[] IScriptHost.SelectedObjectSlots() => selected?.Source is U9.Formats.Objects.MapObject o && !o.Removed ? Cutscenes.ScriptSlots(o) : null;

        Dictionary<int, int> IScriptHost.ScriptUsers()
        {
            var d = new Dictionary<int, int>();
            if (editor?.Nonfixed == null) return d;
            foreach (var o in editor.Nonfixed.Objects)
            {
                if (o.Removed) continue;
                foreach (int s in Cutscenes.ScriptSlots(o).Where(x => x > 0).Distinct())
                    d[s] = d.TryGetValue(s, out int n) ? n + 1 : 1;
            }
            return d;
        }

        bool IScriptHost.RunScriptEdit(Action a)
        {
            if (editor == null) return false;
            string before = StatusText.Text;
            bool ok = true;
            try { a(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is InvalidDataException)
            {
                StatusText.Text = "Not done: " + ex.Message;
                ok = false;
            }
            UpdateTitle();
            return ok;
        }

        int IScriptHost.NewZone(out string message)
        {
            int slot = 0;
            if (SelectedPoint(out int mx, out int my) && ZoneTemplate(out var rec, out var seg))
            {
                SceneObject zone = null;
                Edit(() => zone = editor.NewZone(rec, seg, mx, my, editor.GroundZ(mx, my), new[] { new U9.Formats.Triggers.TriggerOp(0x1000 | U9.Formats.Triggers.TriggerOp.End, 0, 0) }));
                if (zone != null)
                {
                    slot = Cutscenes.ScriptSlots(zone.Source).First(s => s > 0);
                    AfterLinkEdit(zone);
                    StatusText.Text = $"New zone at ({mx / 128.0:F1}, {my / 128.0:F1}) with script {slot}. Its size is in the section Properties. Ctrl+Z undoes it.";
                }
            }
            message = StatusText.Text;
            return slot;
        }

        void IScriptHost.SaveNames()
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                var lines = new List<string> { "# The user's names for the U9 Editor's trigger language (wins over the shipped names file)." };
                lines = TriggerNames.Rewritten(File.Exists(UserNamesFile) ? File.ReadAllLines(UserNamesFile) : lines, triggerNames.Lines(baseTriggerNames));
                SafeFiles.WriteText(UserNamesFile, string.Join(Environment.NewLine, lines) + Environment.NewLine);
            }
            catch (IOException ex) { StatusText.Text = "Names not saved: " + ex.Message; }
            catch (UnauthorizedAccessException ex) { StatusText.Text = "Names not saved: " + ex.Message; }
        }

        /// <summary>Opens the script editor (one window), at a script when given one.</summary>
        void OpenScriptEditor(int slot = 0)
        {
            if (triggerScripts == null) { StatusText.Text = "This game folder has no TRIGGERS.FLX."; return; }
            if (scriptWindow == null)
            {
                scriptWindow = new ScriptEditorWindow(this);
                scriptWindow.Closed += (o, e) => scriptWindow = null;
                scriptWindow.Show(this);
                if (slot > 0) scriptWindow.Load(slot);
            }
            else if (slot > 0) scriptWindow.Open(slot);
            else scriptWindow.Activate();
        }

        void OnOpenScriptEditor(object sender, RoutedEventArgs e) => OpenScriptEditor(0);

        bool scriptsAtStartDone;

        /// <summary>The --scripts start options: open the editor, type text, show a side list, save a picture and quit.</summary>
        void ScriptsAtStart()
        {
            OpenScriptEditor(Program.ScriptsAtStart);
            if (scriptWindow == null) return;
            if (Program.ScriptsTextPath != null && File.Exists(Program.ScriptsTextPath)) scriptWindow.SetText(File.ReadAllText(Program.ScriptsTextPath));
            if (Program.ScriptsSide != null) scriptWindow.ShowSide(Program.ScriptsSide);
            if (Program.ScriptsShotPath != null)
            {
                var t = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                t.Tick += (o, e) => { t.Stop(); scriptWindow.SaveShot(Program.ScriptsShotPath); closeAnyway = true; Close(); };
                t.Start();
            }
        }

        void OnScriptOpenEditor(object sender, RoutedEventArgs e) => OpenScriptEditor(scriptSlot);
    }
}
