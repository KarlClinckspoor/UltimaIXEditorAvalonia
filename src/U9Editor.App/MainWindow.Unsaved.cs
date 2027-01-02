using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// Unsaved work, wherever it is (maps, models, dialogue, combat, a script's text): one question before it would be
    /// lost, by closing, by opening another game folder, or after an unexpected error.
    /// </summary>
    public partial class MainWindow
    {
        bool asking;

        /// <summary>The maps being worked on: every one with changes, and the one that is shown, which is kept in <see cref="editors"/> only once it has some.</summary>
        IEnumerable<MapEditor> OpenEditors => editors.Values.Append(editor).Where(e => e != null).Distinct();

        /// <summary>What is not saved, in words; empty for nothing.</summary>
        List<string> Unsaved()
        {
            var list = OpenEditors.Where(e => e.HasChanges).OrderBy(e => e.MapNumber)
                              .Select(e => maps.FirstOrDefault(m => m.Number == e.MapNumber) is { } m ? $"map {m.Number} {m.Name}" : $"map {e.MapNumber}").ToList();
            if (scriptWindow?.Unapplied == true) list.Add($"the text of script {scriptWindow.Slot} (not applied yet)");
            if (SceneScriptTyped) list.Add($"the text of script {scriptSlot} in the section Scenes (not applied yet)");
            if (DialogueUnsaved) list.Add("the dialogue");
            if (CombatUnsaved) list.Add("the combat balance");
            if (ConversationsUnsaved) list.Add("the conversations");
            if (SavesUnsaved) list.Add("the saved game");
            return list;
        }

        /// <summary>Saves everything there is, the script text applied first. False when something could not be saved (the reason is shown).</summary>
        bool SaveEverything()
        {
            if (scriptWindow?.Unapplied == true && !scriptWindow.ApplyNow())
            {
                scriptWindow.Activate();
                StatusText.Text = $"Script {scriptWindow.Slot} was not applied, so nothing was saved: its window says why.";
                return false;
            }
            if (SceneScriptTyped)
            {
                OnScriptApply(null, null);
                if (SceneScriptTyped) return false;         // the line below says why
            }
            OnSave(null, null);
            if (OpenEditors.Any(e => e.HasChanges)) return false;
            if (DialogueUnsaved && !dialogueWindow.SaveNow()) { dialogueWindow.Activate(); StatusText.Text = "The dialogue was not saved: its window says why."; return false; }
            if (ConversationsUnsaved && !conversationWindow.SaveNow()) { conversationWindow.Activate(); StatusText.Text = "The conversations were not saved: pick a mod for them in their window."; return false; }
            if (CombatUnsaved && !combatWindow.SaveNow()) { combatWindow.Activate(); StatusText.Text = "The combat balance was not saved: its window says why."; return false; }
            if (SavesUnsaved && !saveWindow.SaveNow()) { saveWindow.Activate(); StatusText.Text = "The saved game was not saved: its window says why."; return false; }
            return true;
        }

        /// <summary>Asks what to do with unsaved work, if there is any. True when it is saved or may go.</summary>
        async Task<bool> MayLeave(string before)
        {
            DropKitTemporaries();       // a ghost or wall preview is not an unsaved change
            combatWindow?.TakeField();
            var what = Unsaved();
            if (what.Count == 0) return true;
            if (asking) return false;
            asking = true;
            try
            {
                string answer = await Ask("Unsaved changes", $"Save before {before}?\n\nNot saved: {string.Join(", ", what)}.", ("Save", "save"), ("Discard", "drop"), ("Cancel", null));
                return answer == "drop" || answer == "save" && SaveEverything();
            }
            finally { asking = false; }
        }

        /// <summary>A question with a button for each answer; null when the window is closed otherwise.</summary>
        async Task<string> Ask(string title, string text, params (string Label, string Answer)[] answers)
        {
            var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            string answer = null;
            var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, FontSize = 13 });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var (label, key) in answers)
            {
                var b = new Button { Content = label, IsCancel = key == null, IsDefault = label == answers[0].Label };
                b.Click += (s, e) => { answer = key; dlg.Close(); };
                buttons.Children.Add(b);
            }
            panel.Children.Add(buttons);
            dlg.Content = panel;
            await dlg.ShowDialog(this);
            return answer;
        }

        async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            DropKitTemporaries();
            combatWindow?.TakeField();
            if (closeAnyway || Unsaved().Count == 0) { leaving = true; settings.Save(); return; }
            e.Cancel = true;
            if (!await MayLeave("closing")) return;
            closeAnyway = true;
            Close();
        }

        /// <summary>Lets go of the open game folder: its windows, editors and undo steps (nothing of it may be saved into another).</summary>
        void LeaveGame()
        {
            CloseEndPanel();
            StopKit(null);
            clipCut = null;
            scriptWindow?.CloseNow();
            dialogueWindow?.CloseNow();
            combatWindow?.CloseNow();
            conversationWindow?.CloseNow();
            saveWindow?.CloseNow();
            // every other window shows something of this game too, and would write it into the next one; only the manual, the recovery copies
            // and the sections in windows of their own do not
            foreach (var w in OwnedWindows.Where(w => w is not (ManualWindow or RecoveryWindow) && !looseWindows.ContainsValue(w)).ToList()) w.Close();
            housesWindow?.Close();          // these two belong to no window
            pieceWindow?.Close();
            search = null;
            FindResults.ItemsSource = null;
            FindHeader.Text = "";
            Select(null);
            View.SelectObject(null);
            if (editor != null) Listen(editor, false);
            View.Editor = null;
            editor = null;
            editors.Clear();
            currentNonfixed = null;
            modelScene = null;
            bookShown = 0;
            current = null;
        }

        // ---- unexpected errors

        bool crashShown;

        /// <summary>
        /// An error nobody caught would close the app and lose the work: it is written down and shown, with the choice to
        /// save. Scripted runs, and errors before the window is up, end the app as they always did.
        /// </summary>
        void OnUnexpected(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (!IsVisible || Program.Scripted) return;
            if (crashShown) { e.Handled = true; return; }      // more of the same while the question is open
            e.Handled = true;
            crashShown = true;
            string log = Path.Combine(Settings.Folder, "errors.txt");
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {e.Exception}\n\n");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { log = null; }
            var error = e.Exception;
            string kept = CopyAfterError();
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    var what = Unsaved();
                    string text = $"The editor ran into an unexpected error:\n{error.Message}" + (log != null ? $"\n\nThe details are in {log}." : "") + (kept != null ? "\n\n" + kept : "");
                    if (what.Count == 0) await Ask("Unexpected error", text, ("Continue", null));
                    else
                    {
                        string answer = await Ask("Unexpected error", text + $"\n\nNot saved: {string.Join(", ", what)}. Save now? The originals stay beside the files as .orig.", ("Save", "save"), ("Continue without saving", null));
                        if (answer == "save") SaveEverything();
                    }
                }
                finally { crashShown = false; }
            });
        }
    }
}
