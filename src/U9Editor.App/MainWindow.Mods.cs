using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using U9.Mods;

namespace U9Editor.App
{
    /// <summary>File > Export changes as mod: a .u9mod of what the editor saved into the game folder (docs/mod-format.md).</summary>
    public partial class MainWindow
    {
        async void OnExportMod(object sender, RoutedEventArgs e)
        {
            if (game == null) return;
            combatWindow?.TakeField();
            if (OpenEditors.Any(x => x.HasChanges) || scriptWindow?.Unapplied == true)
            {
                StatusText.Text = "Save first (Ctrl+S): a mod is made from the saved files against their .orig copies.";
                return;
            }
            if (DialogueUnsaved)
            {
                StatusText.Text = "Save the dialogue window's changes first: the mod is made from saved files.";
                return;
            }
            if (CombatUnsaved)
            {
                StatusText.Text = "Save the combat balance window's changes first: the mod is made from saved files.";
                return;
            }
            if (ConversationsUnsaved)
            {
                StatusText.Text = "Save the conversations first: the mod is made from saved files.";
                return;
            }
            System.Collections.Generic.List<(string Path, string Original, string Edited)> changed;
            System.Collections.Generic.List<string> talkMods;
            System.Collections.Generic.List<string> carried;
            int added;
            try { talkMods = GamePaths.TextModsIn(TextModsFolderOf(game.Root)); added = ModMaker.NewMapFiles(game.Root).Select(f => Path.GetExtension(f.Path)).Distinct().Count(); changed = ModMaker.ChangedByEditor(game.Root); carried = ModMaker.CarriedMods(game.Root); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
            {
                StatusText.Text = "No mod made: " + ex.Message;
                return;
            }
            bool exe = GamePaths.FindExe(game.Root) is string x && (File.Exists(x + ".orig") || File.Exists(ExePatchFile.PathIn(game.Root)));
            if (changed.Count == 0 && added == 0 && !exe && talkMods.Count == 0)
            {
                StatusText.Text = "Nothing to export: no file has a .orig copy (the first save of a file keeps one), no new map was made, no changes to u9.exe are saved, and no text mod has conversations.";
                return;
            }
            // what will not work is said first, and keeps nobody from making the mod
            StatusText.Text = "Checking all maps for problems…";
            System.Collections.Generic.List<U9Editor.Core.GameProblem> problems;
            try { problems = await FindProblems(); StatusText.Text = ""; }
            catch (Exception ex) when (Expected(ex)) { problems = new(); StatusText.Text = "The check for problems did not work: " + ex.Message; }
            var asked = await AskModDetails(changed.Count, added, exe, carried, talkMods, problems);
            if (asked == null) return;
            var (meta, textMod) = asked.Value;
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the mod", DefaultExtension = "u9mod", SuggestedFileName = meta.Id + ModPackage.Extension,
                FileTypeChoices = new[] { new FilePickerFileType("Ultima IX mod") { Patterns = new[] { "*" + ModPackage.Extension } } },
            });
            string path = f?.TryGetLocalPath();
            if (path == null) return;
            StatusText.Text = "Making the mod…";
            string root = game.Root;
            try
            {
                var mod = await Task.Run(() => ModMaker.FromEditorCopies(root, meta, textMod: textMod));
                if (mod.Files.Count == 0 && !mod.ChangesExe) { StatusText.Text = "Nothing to export: every file is the same as its .orig copy, and no conversations were picked."; return; }
                await Task.Run(() => mod.Write(path));
                StatusText.Text = $"Saved {mod}: {mod.Summary()}, {new FileInfo(path).Length / 1024.0:0.#} KB, at {path}. The U9 Mod Manager applies it.";
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
            {
                StatusText.Text = "No mod made: " + ex.Message;
            }
        }

        /// <summary>The mod's id, name, version, author and description, and the folder of the text mod whose conversations go in (or null); null when cancelled.</summary>
        async Task<(ModPackage Meta, string TextMod)?> AskModDetails(int files, int maps, bool exe, System.Collections.Generic.List<string> carried, System.Collections.Generic.List<string> talkMods, System.Collections.Generic.List<U9Editor.Core.GameProblem> problems)
        {
            var dlg = new Window { Title = "Export changes as mod", Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
            TextBox Box(string text, string placeholder) => new TextBox { Text = text, PlaceholderText = placeholder, FontSize = 12 };
            var name = Box("", "what players see, e.g. Moonglow garden");
            var id = Box("", "lower case, e.g. yourname.moonglow-garden");
            var version = Box("1.0.0", "");
            var author = Box(Environment.UserName, "");
            var desc = new TextBox { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 80, FontSize = 12, PlaceholderText = "what it changes" };
            // the text mod worked on last, if there are several
            var talk = new ComboBox { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "(none)" }.Concat(talkMods.Select(Path.GetFileName)).ToList() };
            talk.SelectedIndex = talkMods.Count == 1 ? 1 : talkMods.FindIndex(d => Path.GetFileName(d) == settings.TalkMod) + 1;
            ToolTip.SetTip(talk, "The text mod whose conversations go into the mod. The Linux port reads them; the original program does not.");
            name.TextChanged += (s, e) =>
            {
                if (id.Tag as string == "typed") return;
                var slug = new string((name.Text ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
                while (slug.Contains("--")) slug = slug.Replace("--", "-");
                id.Text = slug.Length > 0 ? slug[..Math.Min(slug.Length, 64)] : "";
            };
            id.KeyDown += (s, e) => id.Tag = "typed";
            var problem = new TextBlock { Foreground = Avalonia.Media.Brushes.DarkRed, TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12 };
            (ModPackage, string)? result = null;
            var ok = new Button { Content = "Make the mod", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            ok.Click += (s, e) =>
            {
                var m = new ModPackage
                {
                    Id = (id.Text ?? "").Trim(), Name = (name.Text ?? "").Trim(), Version = (version.Text ?? "").Trim(), Description = desc.Text ?? "",
                    MadeWith = "U9 Editor " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? ""),
                };
                if (!string.IsNullOrWhiteSpace(author.Text)) m.Authors.Add(author.Text.Trim());
                if (m.Name.Length == 0) { problem.Text = "Give the mod a name."; return; }
                if (!ModPackage.IsValidId(m.Id)) { problem.Text = "The id is 3 to 64 lower-case letters, digits, '.', '_' or '-'."; return; }
                result = (m, talk.SelectedIndex > 0 ? talkMods[talk.SelectedIndex - 1] : null);
                dlg.Close();
            };
            cancel.Click += (s, e) => dlg.Close();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto") };
            void Row(int r, string label, Control c)
            {
                var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4), FontSize = 12 };
                Grid.SetRow(t, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1);
                c.Margin = new Thickness(0, 3);
                grid.Children.Add(t); grid.Children.Add(c);
            }
            Row(0, "Name", name); Row(1, "Id", id); Row(2, "Version", version); Row(3, "Author", author); Row(4, "Description", desc);
            if (talkMods.Count > 0) Row(5, "Conversations", talk);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
            panel.Children.Add(new TextBlock
            {
                TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12,
                Text = (files > 0 ? $"The mod holds only the differences between {files} file{(files == 1 ? "" : "s")} and the original{(files == 1 ? "" : "s")} the editor kept (.orig), never the files themselves." : "") +
                       (maps > 0 ? $"{(files > 0 ? " " : "")}{(maps == 1 ? "The new map goes" : $"{maps} new maps go")} in whole." : "") +
                       (exe ? (files + maps > 0 ? " " : "") + "Changes to u9.exe go in as patches, which the mod manager writes into a copy, u9-mod.exe." : "") +
                       (talkMods.Count > 0 ? (files + maps > 0 || exe ? " " : "") + "Conversations go in without the game's own longer lines, which come from the player's u9.exe." : "") +
                       (GamePaths.Find(game.Root, "sound/speech.flx") is { } voices && File.Exists(voices + ".orig") ? "\n\nVoices you have changed stay out: a mod of this kind cannot hold them." : "") +
                       (carried.Count > 0 ? $"\n\nThe game has mods applied ({string.Join(", ", carried)}), and you edited files they changed: the new mod carries their changes to those files too." : ""),
            });
            if (problems.Count > 0)
            {
                var show = new Button { Content = "Show them", FontSize = 12 };
                show.Click += (s, e) => { dlg.Close(); ShowProblems().Put(problems); };
                DockPanel.SetDock(show, Dock.Right);
                panel.Children.Add(new DockPanel
                {
                    Children =
                    {
                        show,
                        new TextBlock
                        {
                            FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                            Text = $"The check found {problems.Count} problem{(problems.Count == 1 ? "" : "s")} that the original game does not have. You can make the mod all the same.",
                        },
                    },
                });
            }
            panel.Children.Add(grid);
            panel.Children.Add(problem);
            panel.Children.Add(buttons);
            dlg.Content = panel;
            dlg.Opened += (s, e) => name.Focus();
            await dlg.ShowDialog(this);
            return result;
        }
    }
}
