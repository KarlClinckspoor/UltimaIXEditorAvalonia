using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>Game > Conversations: the window over the open game folder and the folder of text mods.</summary>
    public partial class MainWindow : IConversationHost
    {
        ConversationWindow conversationWindow;
        ConversationFiles talks;
        bool openingTalks;

        ConversationFiles IConversationHost.Talks => talks;
        string IConversationHost.GameRoot => game?.Root;
        string IConversationHost.TalkTool => TalkTool;
        string TalkTool => ConversationFiles.Tool(settings.LinuxPort, game?.Root);
        string IConversationHost.TalkMod { get => settings.TalkMod; set { settings.TalkMod = value; settings.Save(); } }
        IReadOnlyList<(int Number, string Name)> IConversationHost.People => characters == null ? Array.Empty<(int, string)>() : TalkPeople.CanSpeak(characters, PlacedPeople);
        IReadOnlyList<TalkProblem> IConversationHost.PeopleProblems(TalkFile file, TalkFile original) =>
            characters == null ? Array.Empty<TalkProblem>() : TalkPeople.Problems(file, original, characters, PlacedPeople);

        // the Avatar's own model is a dummy the game puts skin and clothes on: a townsperson stands in
        const int StandIn = 311;
        byte[] IConversationHost.BodyOf(int person) => typeTable != null && models != null && typeTable[person == 0 ? StandIn : person].DefaultModel is > 0 and var m ? models.Read(m) : null;
        byte[] IConversationHost.ReadBitmap(int number) => ReadBitmap(number);
        U9.Formats.Models.ModelAnimation IConversationHost.AnimationOf(int number) => AnimationOf(number);

        (string Root, HashSet<int> Types) placedPeople;
        /// <summary>The people and creatures on the maps of the game folder as saved, read once, and those placed since on the open map.</summary>
        ICollection<int> PlacedPeople
        {
            get
            {
                if (placedPeople.Types == null || placedPeople.Root != game.Root)
                    placedPeople = (game.Root, TalkPeople.PlacedIn(Path.GetDirectoryName(GamePaths.Find(game.Root, "runtime/npc.flx")) ?? ""));
                foreach (var ed in editors.Values) if (ed.Nonfixed != null) foreach (var o in ed.Nonfixed.Objects) if (o.Type <= TalkFile.LastPerson) placedPeople.Types.Add(o.Type);
                return placedPeople.Types;
            }
        }

        /// <summary>The folder of text mods chosen in the Play menu, if it is there. The example adventure keeps to its own conversations.</summary>
        string ChosenTextMods => settings.TextModsFolder != null && Directory.Exists(settings.TextModsFolder) && SampleGame.SourceOf(game?.Root) == null ? settings.TextModsFolder : null;

        /// <summary>The folder with the text mods: the one chosen in the Play menu, else the game's own.</summary>
        string TextModsFolderOf(string root) => ChosenTextMods
            ?? Directory.EnumerateDirectories(root).FirstOrDefault(d => Path.GetFileName(d).Equals("mods", StringComparison.OrdinalIgnoreCase)) ?? Path.Combine(root, "mods");

        bool ConversationsUnsaved => conversationWindow?.HasChanges == true;

        async void OnOpenConversations(object sender, RoutedEventArgs e) => await OpenConversations();

        async Task OpenConversations()
        {
            if (game == null) { StatusText.Text = "Open a game folder first."; return; }
            if (openingTalks) return;
            int person = PersonSelected(TalkFile.LastPerson);
            if (conversationWindow != null) { conversationWindow.Activate(); if (person > 0) conversationWindow.OpenPerson(person); return; }
            openingTalks = true;
            try
            {
                string root = game.Root, tool = TalkTool;
                if (tool == null && GamePaths.Find(root, "mods/extracted/dialogue/names.txt") == null)
                {
                    StatusText.Text = "The Linux port reads these files. Show its program u9linux; u9mods must lie beside it.";
                    if (!await FindLoader(PlayWith.LinuxPort)) return;
                    tool = TalkTool;
                    if (tool == null) { StatusText.Text = $"There is no u9mods beside {settings.LinuxPort}: it takes the conversations out of your game."; return; }
                }
                StatusText.Text = "Taking the conversations out of your game…";
                string originals = await Task.Run(() => ConversationFiles.FindOriginals(root, tool, ConversationFiles.DefaultCache));
                if (game?.Root != root) return;
                string mods = TextModsFolderOf(root);
                talks = new ConversationFiles(originals, mods);
                conversationWindow = new ConversationWindow(this);
                conversationWindow.Closed += (s, a) => conversationWindow = null;
                conversationWindow.Show(this);
                StatusText.Text = $"Text mods are in {mods}.";
                if (person > 0) conversationWindow.OpenPerson(person);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.ComponentModel.Win32Exception)
            {
                StatusText.Text = "The conversations cannot be opened: " + ex.Message;
            }
            finally { openingTalks = false; }
        }
    }
}
