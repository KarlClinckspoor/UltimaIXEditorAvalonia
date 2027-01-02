using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Threading;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// Recovery copies: every few minutes what is not saved is kept in the editor's own folder, and after a run that was cut off the
    /// next start offers it back. The game folder is not written to.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>The copies of the open game; null without one.</summary>
        public RecoveryCopies Copies { get; private set; }
        RunMarker marker;
        RecoveryWindow recoveryWindow;
        DateTime lastCopy = DateTime.UtcNow;
        bool copying, restoring;

        // U9EDITOR_RECOVERY_SECONDS: for checks, which cannot wait minutes
        static readonly double copySeconds = double.TryParse(Environment.GetEnvironmentVariable("U9EDITOR_RECOVERY_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 0;

        /// <summary>How often a copy is made, in minutes; 0 for never.</summary>
        public int RecoveryMinutes
        {
            get => Math.Clamp(settings.RecoveryMinutes, 0, 240);
            set { settings.RecoveryMinutes = Math.Clamp(value, 0, 240); settings.Save(); }
        }

        public int RecoveryKeep
        {
            get => Math.Clamp(settings.RecoveryKeep, 1, RecoveryCopies.MostKept);
            set { settings.RecoveryKeep = Math.Clamp(value, 1, RecoveryCopies.MostKept); settings.Save(); }
        }

        void InitRecovery()
        {
            if (Program.Scripted) return;       // it takes a picture and quits
            try { marker = RunMarker.OfThisRun(); marker.Write(Settings.Folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception) { marker = null; }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(copySeconds > 0 ? Math.Min(1, copySeconds) : 30) };
            timer.Tick += async (s, e) => await RecoveryTick();
            timer.Start();
            AppDomain.CurrentDomain.UnhandledException += OnLastError;
            Closed += (s, e) => { timer.Stop(); AppDomain.CurrentDomain.UnhandledException -= OnLastError; marker?.Forget(); marker = null; };       // null: a copy still being written must not bring it back
        }

        void RecoveryForGame()
        {
            Copies = Program.Scripted ? null : new RecoveryCopies(Settings.Folder, game.Root);
            lastCopy = DateTime.UtcNow;
            if (marker != null) marker.Copy = null;
            MarkRun();
            recoveryWindow?.Refresh();
            WarnOfOtherEditor();
        }

        /// <summary>Two editors on one game folder: each writes whole files, so the second save takes the first one's work out.</summary>
        void WarnOfOtherEditor()
        {
            if (marker == null) return;
            var gone = RunMarker.LeftBehind(Settings.Folder).Select(m => m.Path).ToHashSet();
            if (RunMarker.All(Settings.Folder).Any(m => m.Pid != marker.Pid && m.Game == game.Root && !gone.Contains(m.Path)))
                Dispatcher.UIThread.Post(async () => await Ask("Open in another editor too", $"{game.Root} is open in another window of the editor.\n\nEach of them writes whole files, so what one saves can replace what the other saved. Before it writes over a file that has changed since it was read, the editor asks. Better work in one of them only.", ("OK", null)));
        }

        /// <summary>Notes what this run holds, for the next one; written only when it has changed.</summary>
        void MarkRun()
        {
            if (marker == null || kitGhost != null || roomGhost || wallPreview) return;      // these are in the map, but nobody's work
            var what = game == null ? new List<string>() : Unsaved();
            string copy = what.Count == 0 ? null : marker.Copy;
            if (marker.Game == game?.Root && marker.Unsaved.SequenceEqual(what) && marker.Copy == copy && File.Exists(marker.Path)) return;
            (marker.Game, marker.Unsaved, marker.Copy) = (game?.Root, what, copy);
            try { marker.Write(Settings.Folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        async Task RecoveryTick()
        {
            if (restoring) return;
            MarkRun();
            double wait = copySeconds > 0 ? copySeconds : RecoveryMinutes * 60;
            if (wait <= 0 || (DateTime.UtcNow - lastCopy).TotalSeconds < wait) return;
            if (editor?.InStroke == true) return;       // the next tick, when the stroke is done
            try { await MakeCopy("by itself", always: false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = "No recovery copy could be made: " + ex.Message; }
        }

        /// <summary>Everything that is not saved, as it is now.</summary>
        List<RecoveryPart> UnsavedParts()
        {
            var parts = new List<RecoveryPart>();
            if (game == null) return parts;
            var all = OpenEditors.OrderBy(x => x.MapNumber).ToList();
            foreach (var ed in all) parts.AddRange(ed.UnsavedOfMap(ObjectPath("static", "fixed", ed.MapNumber), ObjectPath("runtime", "nonfixed", ed.MapNumber)));
            parts.AddRange(MapEditor.UnsavedShared(all));
            if (scriptWindow?.Unapplied == true) parts.Add(new($"script-text.{scriptWindow.Slot}", null, Encoding.UTF8.GetBytes(scriptWindow.Text)));
            if (dialogueWindow != null) parts.AddRange(dialogueWindow.UnsavedParts());
            if (combatWindow != null) parts.AddRange(combatWindow.UnsavedParts());
            if (conversationWindow != null) parts.AddRange(conversationWindow.UnsavedParts());
            if (saveWindow != null) parts.AddRange(saveWindow.UnsavedParts());
            return parts;
        }

        /// <summary>Makes a copy now; null when nothing is unsaved or nothing has changed since the last one.</summary>
        public async Task<RecoveryCopy> MakeCopy(string why, bool always)
        {
            if (Copies == null || copying) return null;
            copying = true;
            lastCopy = DateTime.UtcNow;
            try
            {
                bool drawing = wallPreview;
                DropKitTemporaries();
                var parts = UnsavedParts();
                var what = Unsaved();
                if (drawing && KitDrawPattern() is { } pattern) RefreshWallPreview(pattern, kitHoverShown);
                var store = Copies;
                int map = current?.Number ?? -1, keep = RecoveryKeep;
                var c = await Task.Run(() => store.Write(parts, what, map, why, keep, always, InUse()));
                // nothing new since the last one: that one holds it, also when it was undone and redone in between
                if (store == Copies && (c ?? (parts.Count > 0 ? store.Last : null)) is { } holds) Kept(holds);
                return c;
            }
            finally { copying = false; }
        }

        /// <summary>The copies other runs rely on: they stay, however old.</summary>
        static List<string> InUse() => RunMarker.All(Settings.Folder).Where(m => m.Copy != null).Select(m => m.Copy).ToList();

        void Kept(RecoveryCopy c)
        {
            if (marker != null)
            {
                (marker.Game, marker.Unsaved, marker.Copy) = (game?.Root, c.Unsaved, c.Folder);
                try { marker.Write(Settings.Folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                MarkRun();      // it may have been saved while the copy was written
            }
            recoveryWindow?.Refresh();
        }

        /// <summary>A copy at once, after an error: what it says for the user, or null when there was none to make.</summary>
        string CopyAfterError()
        {
            try
            {
                if (Copies == null) return null;
                try { DropKitTemporaries(); } catch (Exception) { }         // what hangs at the mouse is nobody's work
                var c = Copies.Write(UnsavedParts(), Unsaved(), current?.Number ?? -1, "after an error", RecoveryKeep, always: true, InUse());
                if (c == null) return null;
                if (marker != null) { (marker.Copy, marker.Unsaved) = (c.Folder, c.Unsaved); marker.Write(Settings.Folder); }
                return "What is not saved was kept in a recovery copy (File > Recovery copies).";
            }
            catch (Exception) { return null; }          // whatever broke may have broken this as well
        }

        /// <summary>The program is about to end by an error on another thread, and nothing can stop it.</summary>
        void OnLastError(object sender, UnhandledExceptionEventArgs e)
        {
            try { File.AppendAllText(Path.Combine(Settings.Folder, "errors.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {e.ExceptionObject}\n\n"); } catch (Exception) { }
            CopyAfterError();
        }

        // ---- back again

        /// <summary>At the start: a run that was cut off with unsaved work is offered back.</summary>
        async Task OfferLeftBehind()
        {
            if (Program.Scripted) return;
            RunMarker m = null;
            foreach (var left in RunMarker.LeftBehind(Settings.Folder))
                if (left.Unsaved.Count == 0 || left.Game == null) left.Forget();
                else m ??= left;                // one question: others come at the next starts
            if (m == null) return;
            string when = m.Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), what = string.Join(", ", m.Unsaved);
            var c = m.Copy != null ? RecoveryCopies.Read(m.Copy) : null;
            // the note may have missed one
            c ??= new RecoveryCopies(Settings.Folder, m.Game).List().FirstOrDefault(x => x.Time >= m.Started);
            asking = true;
            try
            {
                if (c == null)
                {
                    await Ask("The editor was cut off", $"The editor did not close as it should ({when}), with unsaved changes in {m.Game}: {what}.\n\nThere was no recovery copy of them yet, so they are lost.", ("Continue", null));
                    m.Forget();
                    return;
                }
                string answer = await Ask("The editor was cut off",
                    $"The editor did not close as it should, with unsaved changes in {m.Game}: {what}.\n\nA recovery copy of {c.Time.ToLocalTime():yyyy-MM-dd HH:mm} has {(c.Unsaved.SequenceEqual(m.Unsaved) ? "all of it" : "this: " + string.Join(", ", c.Unsaved))}.\n\nRestore it? The changes come back unsaved, and nothing is written into the game until you save. The copy also stays in File > Recovery copies.",
                    ("Restore", "restore"), ("Not now", null));
                if (answer != "restore") { m.Forget(); return; }
            }
            finally { asking = false; }
            if (game == null || Path.GetFullPath(game.Root) != Path.GetFullPath(m.Game))
            {
                var g = GameFolder.TryOpen(m.Game);
                if (g == null)
                {
                    await Ask("Recovery copy", $"{m.Game} is not there, or is no game folder any more. The copy stays in {c.Folder}.", ("Continue", null));
                    return;
                }
                LeaveGame();
                OpenGame(g, c.Map);
            }
            string said = await Restore(c, notWhatWasSavedSince: true);
            m.Forget();
            await Ask("Recovery copy", said, ("Continue", null));
        }

        /// <summary>For the list: what is unsaved now is kept in a copy of its own first.</summary>
        public async Task<string> RestoreFromList(RecoveryCopy c)
        {
            if (game == null || Copies == null) return "Open a game folder first.";
            try { await MakeCopy("before restoring another", always: false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return "Not restored, because what is unsaved now could not be kept first: " + ex.Message; }
            return await Restore(c, notWhatWasSavedSince: false);
        }

        static string[] MapPartsOf(int map) => new[] { $"fixed.{map}", $"nonfixed.{map}", $"terrain.{map}" };

        string InWords(string part)
        {
            int map = RecoveryPart.MapOf(part);
            if (map >= 0) return maps.FirstOrDefault(m => m.Number == map) is { } m ? $"map {m.Number} {m.Name}" : $"map {map}";
            int dot = part.IndexOf('.');
            return (dot < 0 ? part : part[..dot]) switch
            {
                "scripts" => "scripts", "books" => "books", "types" => "properties of types", "typenames" => "names of types", "characters" => "characters",
                "schedules" => "schedules", "models" => "models", "animations" => "animations", "textures" => "textures", "pieces" => "the list of your own pieces", "highways" => "highways", "dialogue" => "the dialogue", "voices" => "voices",
                "combat" or "combat-characters" => "the combat balance", "saved-game" => "the saved game",
                "script-text" => $"the text of script {part[(dot + 1)..]} (not applied yet)", "conversation" => $"the conversation {part[(dot + 1)..]}", _ => part,
            };
        }

        /// <summary>What files and edits can go wrong with, which is said rather than ending the program.</summary>
        internal static bool Expected(Exception ex) => ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException or IndexOutOfRangeException;

        /// <summary>Puts a copy's changes back as unsaved ones, its maps opened one after the other; what was done, in words.</summary>
        async Task<string> Restore(RecoveryCopy c, bool notWhatWasSavedSince)
        {
            if (restoring) return "Another copy is being restored.";
            restoring = true;
            var done = new List<string>();
            var not = new List<string>();
            try
            {
                StopKit(null);
                var later = new HashSet<string>(notWhatWasSavedSince ? c.Parts.Where(RecoveryCopies.SavedSince).Select(p => p.Name) : Array.Empty<string>());
                // all maps' groups are in one file, and so are their rooms: they go with the objects of their map
                foreach (var p in c.Parts.Where(p => (p.Name.StartsWith("groups.", StringComparison.Ordinal) || p.Name.StartsWith("rooms.", StringComparison.Ordinal)) && later.Contains(p.Name)).ToList())
                    if (c.Parts.Any(x => MapPartsOf(RecoveryPart.MapOf(p.Name)).Contains(x.Name) && !later.Contains(x.Name))) later.Remove(p.Name);
                var parts = await Task.Run(() => RecoveryCopies.PartsOf(c, p => !later.Contains(p.Name)));
                string step = $"restoring the copy of {c.Time.ToLocalTime():HH:mm}";

                // the map that was open comes last and stays open; what all maps share goes into the same undo step
                bool IsOfWindow(RecoveryPart p) => p.Name is "dialogue" or "voices" or "combat" or "combat-characters" or "saved-game" || p.Name.StartsWith("script-text.", StringComparison.Ordinal) || p.Name.StartsWith("conversation.", StringComparison.Ordinal);
                var shared = parts.Where(p => RecoveryPart.MapOf(p.Name) < 0 && !IsOfWindow(p)).ToList();
                var numbers = parts.Select(p => RecoveryPart.MapOf(p.Name)).Where(n => n >= 0).Distinct().OrderBy(n => n == c.Map).ToList();
                if (numbers.Count == 0 && shared.Count > 0) numbers.Add(current?.Number ?? c.Map);
                foreach (int n in numbers)
                {
                    var its = parts.Where(p => RecoveryPart.MapOf(p.Name) == n).Concat(n == numbers[^1] ? shared : new()).ToList();
                    void Say(List<string> list, string more = "") => list.AddRange(its.Select(p => InWords(p.Name) + more));
                    if (current?.Number != n) MapBox.SelectedItem = maps.FirstOrDefault(m => m.Number == n);
                    if (current?.Number != n || editor == null) { Say(not, " (the map cannot be opened)"); continue; }
                    try { if (editor.PutBack(its, step)) editors[n] = editor; Say(done); }
                    catch (Exception ex) when (Expected(ex)) { Say(not, $" ({ex.Message})"); }
                }

                void With(Func<RecoveryPart, bool> which, Action<List<RecoveryPart>> put)
                {
                    var its = parts.Where(which).ToList();
                    if (its.Count == 0) return;
                    try { put(its); done.AddRange(its.Select(p => InWords(p.Name))); }
                    catch (Exception ex) when (Expected(ex)) { not.AddRange(its.Select(p => $"{InWords(p.Name)} ({ex.Message})")); }
                }
                static T Open<T>(T window) where T : class => window ?? throw new InvalidOperationException("its window cannot be opened");
                With(p => p.Name is "dialogue" or "voices", its => { OpenDialogue(); Open(dialogueWindow).PutBack(its); });
                With(p => p.Name is "combat" or "combat-characters", its => { OpenCombat(); Open(combatWindow).PutBack(its); });
                With(p => p.Name == "saved-game", its => { OnOpenSaves(null, null); Open(saveWindow).PutBack(its[0]); });
                With(p => p.Name.StartsWith("script-text.", StringComparison.Ordinal), its =>
                {
                    OpenScriptEditor();
                    Open(scriptWindow).Load(int.Parse(its[0].Name["script-text.".Length..], System.Globalization.CultureInfo.InvariantCulture));
                    scriptWindow.SetText(Encoding.UTF8.GetString(its[0].Data));
                });
                if (parts.Any(p => p.Name.StartsWith("conversation.", StringComparison.Ordinal)))
                {
                    await OpenConversations();
                    With(p => p.Name.StartsWith("conversation.", StringComparison.Ordinal), its => Open(conversationWindow).PutBack(its));
                }

                if (marker != null && not.Count == 0) (marker.Copy, marker.Unsaved) = (c.Folder, new());
                lastCopy = DateTime.UtcNow;
                UpdateTitle();
                string said = done.Count == 0 ? "Nothing was restored." : $"Restored from the copy of {c.Time.ToLocalTime():yyyy-MM-dd HH:mm}: {string.Join(", ", done.Distinct())}. It is not saved yet: look at it, then save.";
                if (later.Count > 0) said += $"\n\nLeft as it is, because it was saved after the copy was made: {string.Join(", ", later.Select(InWords).Distinct())}.";
                if (not.Count > 0) said += $"\n\nNot restored: {string.Join(", ", not.Distinct())}. The copy stays in File > Recovery copies.";
                StatusText.Text = said.Split('\n')[0];
                return said;
            }
            catch (Exception ex) when (Expected(ex)) { return "The copy could not be read: " + ex.Message; }
            finally { restoring = false; MarkRun(); }

        }

        void OnRecoveryCopies(object sender, RoutedEventArgs e)
        {
            if (recoveryWindow != null) { recoveryWindow.Activate(); return; }
            recoveryWindow = new RecoveryWindow(this);
            recoveryWindow.Closed += (s, a) => recoveryWindow = null;
            recoveryWindow.Show(this);
        }
    }
}
