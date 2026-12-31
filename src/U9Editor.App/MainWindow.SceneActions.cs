using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using U9Editor.Core;

namespace U9Editor.App
{
    // The Scenes tab's Characters part: what the scene's scripts tell characters to do and say, listed by time and edited.
    public partial class MainWindow
    {
        sealed class ActionItem
        {
            public SceneAction Action;
            public string Text;
            public override string ToString() => Text;
        }

        /// <summary>An entry of the lists for who does what with what.</summary>
        /// <param name="Here">The place is the selected ground point.</param>
        sealed record Choice(string Text, int Value, bool Here = false) { public override string ToString() => Text; }

        /// <summary>The kinds in the Does list: the activities by their number, and these.</summary>
        const int DoSay = -1, DoAsItIs = -2;
        bool fillingAction;

        void OnScenePart(object sender, RoutedEventArgs e)
        {
            if (ActionEdit == null || ActionsList == null) return;      // during InitializeComponent
            bool actions = SceneActionsPart.IsChecked == true;
            ShotEdit.IsVisible = ShotsList.IsVisible = !actions;
            ActionEdit.IsVisible = ActionsList.IsVisible = actions;
        }

        string WhoName(int who) => who == 0 ? "The Avatar" : sceneFiles?.SpeakerName(who) ?? "NPC " + who;

        /// <summary>The first words of a talk.</summary>
        string TalkStart(int who, int number)
        {
            int line = SceneTalk.Of(who, number)?.Steps.FirstOrDefault(s => s.Line != 0).Line ?? 0;
            string s = line == 0 ? null : sceneFiles.Line(line)?.Replace('\n', ' ').Trim();
            return string.IsNullOrEmpty(s) ? null : s.Length > 48 ? s[..48].TrimEnd() + "…" : s;
        }

        /// <summary>Fills the list from the scene worked out last.</summary>
        void ShowActions()
        {
            fillingAction = true;
            var items = sceneRun == null || scene == null ? new List<ActionItem>()
                : sceneRun.Actions.Where(a => a.Ms <= SceneMs).Select(a => new ActionItem
                { Action = a, Text = $"{a.Ms / 1000.0,5:0.0} s  {WhoName(a.Who)} {SceneAction.Describe(a.Command, a.Op.B, sceneFiles.Animation, TalkStart, a.Who)}" }).ToList();
            ActionsList.ItemsSource = items;
            SceneActionsPart.Content = items.Count == 0 ? "Characters" : $"Characters ({items.Count})";
            var who = new List<Choice> { new("The Avatar", 0) };
            if (sceneRun != null)
                who.AddRange(sceneRun.Actors.Where(a => a.IsNpc && !a.IsAvatar && !a.IsCopy).Select(a => a.Type).Concat(sceneRun.Actions.Select(a => a.Who)).Where(t => t != 0).Distinct()
                    .Select(t => new Choice(WhoName(t), t)).OrderBy(c => c.Text, StringComparer.CurrentCultureIgnoreCase));
            // who does or says something already comes first
            int first = items.Count > 0 ? items[0].Action.Who : who.Count > 1 ? who[1].Value : 0;
            ActionWho.ItemsSource = who;
            ActionWho.SelectedItem = who.FirstOrDefault(c => c.Value == first);
            fillingAction = false;
            ActionEdit.IsEnabled = editor != null && scene != null && sceneRun != null;
            ShowAction(null);
        }

        void SelectAction(Func<SceneAction, bool> which)
        {
            if (ActionsList.ItemsSource is not List<ActionItem> items || items.Find(i => which(i.Action)) is not { } it) return;
            fillingAction = true;
            ActionsList.SelectedItem = it;
            fillingAction = false;
            ShowAction(it.Action);
        }

        void OnActionSelected(object sender, SelectionChangedEventArgs e)
        {
            if (fillingAction) return;
            var a = (ActionsList.SelectedItem as ActionItem)?.Action;
            ShowAction(a);
            if (a == null || sceneTimer != null) return;
            SceneTime.Value = Math.Min(a.Ms / 1000.0, SceneTime.Maximum);      // shows the scene at that moment
        }

        /// <summary>Puts an action in the fields (null: the fields are for a new one).</summary>
        void ShowAction(SceneAction a)
        {
            ActionSet.IsEnabled = ActionRemove.IsEnabled = a != null;
            if (a == null)
            {
                ActionInfo.Text = "Pick an entry to change it, or fill in the fields and press Add.";
                ActionSeconds.Text ??= "0";
                FillDoes(null, SceneAction.Gesture);
                return;
            }
            ActionSeconds.Text = (a.Ms / 1000.0).ToString("0.##", CultureInfo.InvariantCulture);
            fillingAction = true;
            ActionWho.SelectedItem = (ActionWho.ItemsSource as List<Choice>)?.Find(c => c.Value == a.Who);
            fillingAction = false;
            FillDoes(a, KindOf(a));
            int users = editor?.Nonfixed?.Objects.Count(o => !o.Removed && Cutscenes.ScriptSlots(o).Contains(a.Slot)) ?? 0;
            int also = sceneRun.Actions.Count(x => x != a && x.Slot == a.Slot && x.OpIndex == a.OpIndex);
            ActionInfo.Text = $"Op {a.OpIndex} of script {a.Slot}, run by type {a.Owner.Type} link {a.Owner.Link} ({users} object{(users == 1 ? " runs" : "s run")} it)"
                              + (also > 0 ? $"; the same op also makes {also} other entr{(also == 1 ? "y" : "ies")} here" : "") + ".";
            ShowScript(a.Slot, $"Script {a.Slot}: {WhoName(a.Who)} (op {a.OpIndex}; run by type {a.Owner.Type} link {a.Owner.Link})");
        }

        static int KindOf(SceneAction a) =>
            a.Command == SceneAction.Talk && a.Op.B != 0 && a.Who != SceneTalk.Hawkwind ? DoSay
            : a.Command == SceneAction.Activity && a.Doing is SceneAction.Walk or SceneAction.Gesture or SceneAction.Turn or SceneAction.Pray or SceneAction.ToSchedule ? a.Doing : DoAsItIs;

        void FillDoes(SceneAction a, int kind)
        {
            fillingAction = true;
            var does = new List<Choice> { new("Gesture", SceneAction.Gesture), new("Walk to", SceneAction.Walk), new("Turn to", SceneAction.Turn), new("Say", DoSay), new("Pray", SceneAction.Pray), new("Go back to the schedule", SceneAction.ToSchedule) };
            if (a != null && KindOf(a) == DoAsItIs) does.Insert(0, new("As it is", DoAsItIs));
            ActionDo.ItemsSource = does;
            ActionDo.SelectedItem = does.Find(d => d.Value == kind) ?? does[0];
            fillingAction = false;
            FillWith(a);
        }

        void OnActionWhat(object sender, SelectionChangedEventArgs e)
        {
            if (!fillingAction && ActionDo?.ItemsSource != null) FillWith((ActionsList.SelectedItem as ActionItem)?.Action);
        }

        int ChosenWho => (ActionWho.SelectedItem as Choice)?.Value ?? 0;
        int ChosenDo => (ActionDo.SelectedItem as Choice)?.Value ?? DoAsItIs;

        /// <summary>The choices for what is walked to, said and so on; the selected action's own first when it is of that kind.</summary>
        void FillWith(SceneAction a)
        {
            int who = ChosenWho, kind = ChosenDo;
            var l = new List<Choice>();
            int? own = a != null && KindOf(a) == kind ? kind == DoSay ? a.Op.B : a.Target : null;
            switch (kind)
            {
                case SceneAction.Gesture:
                    for (int i = 0; i < 0x200 && U9.Formats.Models.NpcMotion.Gesture(i) > 0; i++) l.Add(new(SceneAction.GestureName(i, sceneFiles.Animation), i));
                    l = l.OrderBy(c => c.Text, StringComparer.Ordinal).ToList();
                    break;
                case DoSay:
                    l.AddRange(SceneTalk.All.Where(t => t.Npc == who).OrderBy(t => t.Number).Select(t => new Choice($"{t.Number}: {TalkStart(who, t.Number) ?? "(no words)"}", t.Number)));
                    break;
                case SceneAction.Walk:
                case SceneAction.Turn:
                    if (own is int t0 && t0 != 0) l.Add(new($"{(kind == SceneAction.Walk ? "marker" : "link")} {t0}, as now", t0));
                    if (kind == SceneAction.Turn) l.Add(new("the Avatar", 0));
                    l.Add(new("the selected ground point", 0, Here: true));
                    if (kind == SceneAction.Turn && sceneRun != null)
                        l.AddRange(sceneRun.Actors.Where(x => x.IsNpc && !x.IsAvatar && x.Type != who && x.Source?.Link is > 0 and < 0x200).Select(x => new Choice(WhoName(x.Type), x.Source.Link)));
                    if (selected?.Source is { } o && o.Map == editor?.Nonfixed && o.Link is > 0 and < 0x200 && o.Link != own && (kind == SceneAction.Turn || o.Type == 1134))
                        l.Add(new($"the selected object (link {o.Link})", o.Link));
                    break;
            }
            ActionWith.ItemsSource = l;
            ActionWith.IsEnabled = l.Count > 0;
            ActionWith.SelectedItem = own is int v ? l.Find(c => c.Value == v && !c.Here) ?? l.FirstOrDefault() : l.FirstOrDefault();
        }

        void OnActionNow(object sender, RoutedEventArgs e) => ActionSeconds.Text = SceneTime.Value.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Reads the fields; says what is wrong with them.</summary>
        bool ReadAction(SceneAction a, out SceneAsk ask, out int ms)
        {
            ask = null; ms = 0;
            if (!double.TryParse(ActionSeconds.Text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) || sec < 0)
            { StatusText.Text = "Not done: Give At second as a number of seconds from the start of the scene."; return false; }
            ms = (int)Math.Round(sec * 100) * 10;
            if (a != null && Math.Abs(ms - a.Ms) < 10) ms = a.Ms;
            if (ms > SceneMs) { StatusText.Text = $"The scene ends at {SceneMs / 1000.0:0.0} s: make its last camera move longer first."; return false; }
            int who = ChosenWho, kind = ChosenDo;
            var with = ActionWith.SelectedItem as Choice;
            if (kind == DoAsItIs)
            {
                if (a == null || who != a.Who) { StatusText.Text = "Pick what this character should do."; return false; }
                ask = new SceneAsk(who, a.Command, a.Op.B);
                return true;
            }
            if (who == SceneTalk.Hawkwind) { StatusText.Text = "Hawkwind is only a voice here: pick another character."; return false; }
            if (kind is SceneAction.Pray or SceneAction.ToSchedule) { ask = SceneAsk.Do(who, kind); return true; }
            if (with == null) { StatusText.Text = kind == DoSay ? $"{WhoName(who)} has no talk that a script can start." : "Pick something in the list on the right first."; return false; }
            if (kind == DoSay) { ask = SceneAsk.Say(who, with.Value); return true; }
            ask = SceneAsk.Do(who, kind, with.Here ? 0 : with.Value);
            if (!with.Here) return true;
            if (!SelectedPoint(out int mx, out int my)) return false;
            try { ask = editor.AskToPlace(sceneRun, who, kind, mx, my, ms); }
            catch (ArgumentException) { StatusText.Text = $"{WhoName(who)} is not on this map."; return false; }
            return true;
        }

        void OnActionAdd(object sender, RoutedEventArgs e)
        {
            FreshScene();
            if (editor == null || scene == null || sceneRun == null || !ReadAction(null, out var ask, out int ms)) return;
            var keep = scene;
            if (ChangeActions(() => editor.AddSceneAction(keep, ask, ms))) AfterAction(ask, ms, "Added");
        }

        void OnActionSet(object sender, RoutedEventArgs e)
        {
            FreshScene();
            if (editor == null || scene == null || ActionsList.SelectedItem is not ActionItem it || !ReadAction(it.Action, out var ask, out int ms)) return;
            var (keep, run) = (scene, sceneRun);
            if (ChangeActions(() => editor.ChangeSceneAction(keep, run, it.Action, ask, ms))) AfterAction(ask, ms, "Set");
        }

        void OnActionRemove(object sender, RoutedEventArgs e)
        {
            FreshScene();
            if (editor == null || ActionsList.SelectedItem is not ActionItem it) return;
            var run = sceneRun;
            string what = it.Text.Trim();
            if (ChangeActions(() => editor.RemoveSceneAction(run, it.Action))) StatusText.Text = $"Removed: {what}. Ctrl+Z puts it back; Ctrl+S saves.";
        }

        bool ChangeActions(Action change)
        {
            bool done = false;
            EndSceneForEdit();
            Edit(() => { change(); done = true; });
            if (!done) return false;
            UpdateTitle();
            ActionsList.SelectedItem = null;
            ShowScenes();
            scriptWindow?.ScriptsChanged();
            return true;
        }

        void AfterAction(SceneAsk ask, int ms, string word)
        {
            SelectAction(a => a.Who == ask.Who && a.Command == ask.Command && Math.Abs(a.Ms - ms) < 10 && (ask.Command == SceneAction.Talk ? a.Op.B == ask.B : a.Doing == (ask.B & 0x7F) && (ask.To != null || a.Op.B == ask.B)));
            settingSceneTime = true;
            SceneTime.Value = Math.Min(ms / 1000.0, SceneTime.Maximum);
            settingSceneTime = false;
            SceneClock.Text = $"{SceneTime.Value:0.0} / {SceneMs / 1000.0:0.0} s";
            string text = (ActionsList.SelectedItem as ActionItem)?.Text.Trim();
            string more = "";
            if (text == null) more = " The scene does not get to it: something in its scripts comes first.";
            else if (ask.Command == SceneAction.Activity && (ask.B & 0x7F) == SceneAction.Walk && sceneRun.Actors.FirstOrDefault(x => x.Type == ask.Who && x.IsNpc && !x.IsCopy) is { } who)
            {
                int still = SceneMs;
                var end = who.At(still).Position;
                while (still > ms && Vector3.DistanceSquared(who.At(still - 100).Position, end) < 1) still -= 100;
                more = still <= ms ? " The character does not move: is the place too near?" : still > SceneMs - 100 ? " They are still walking when the scene ends." : $" They stand still from {still / 1000.0:0.0} s on.";
            }
            StatusText.Text = $"{word}: {text ?? SceneAction.Describe(ask.Command, ask.B)}.{more} Ctrl+Z undoes it; Ctrl+S saves.";
        }
    }
}
