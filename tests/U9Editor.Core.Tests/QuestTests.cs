using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class QuestTests
    {
        const string Talk = @"conversation Ann
program 6ABCD0
person Ann = 217

step 1
    if flag 490 and not flag 491
        give Avatar item 573 quality 0
        set flag 491
    if Avatar has item 908
        Ann: ""Rich.""
    journal once 705: ""Ann has a key.""
    end

step 2
    clear flag 492
    end
";

        static FlagUses Of(params (string, int, TalkFile)[] talks) => new(Array.Empty<(int, ObjectMap)>(), null, talks);

        [Fact]
        public void A_conversations_flags_come_with_their_step_and_its_items()
        {
            var c = TalkFile.Read(Talk);
            Assert.True(c.Usable, string.Join("; ", c.Problems));
            var f = Of(("Ann", 217, c));
            Assert.Equal(new[] { 490, 491, 492, 705 }, f.Flags);
            Assert.Equal(new[] { FlagUseKind.Asks, FlagUseKind.Sets }, f.Of(491).Select(u => u.Kind).Order().Reverse().ToArray());
            Assert.All(f.Of(491), u => Assert.Equal(("Ann", 217, 1), (u.Talk, u.Person, u.Step)));
            Assert.Equal("Ann has a key.", f.Of(705).Single().Journal);
            Assert.Equal((FlagUseKind.Clears, 2), (f.Of(492).Single().Kind, f.Of(492).Single().Step));
            Assert.Equal(new[] { 491, 705 }, f.Beside(490));
            Assert.Empty(f.Beside(492));
            Assert.Equal(new[] { (573, "given by"), (908, "asked for by") }, f.Items.Where(i => i.Flag == 490).Select(i => (i.Type, i.How)).Order());
            Assert.Equal(481, f.Free(_ => false));
            Assert.Equal(493, f.Free(n => n < 490));
            Assert.Equal(-1, f.Free(_ => true));
        }

        [Fact]
        public void The_scripts_of_all_maps_tell_who_sets_and_asks()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var scripts = TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
            var f = new FlagUses(GameFolder.TryOpen(root).Maps().Select(m => (m.Number, GamePaths.Find(root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)), scripts, Array.Empty<(string, int, TalkFile)>());
            Assert.True(f.Flags.Count() > 100);
            Assert.All(f.Flags, n => Assert.InRange(n, 0, FlagUses.LastForScripts));
            Assert.All(f.All.Where(u => u.Object != null), u => Assert.Contains(u.Script, Cutscenes.ScriptSlots(u.Object)));
            // each script with a flag command is there, on an object or without one
            var with = Enumerable.Range(1, scripts.Count - 1).Where(s => scripts.IsUsed(s) && scripts[s].Any(o => o.Command is 0x0D or 0x0E or 0x5B)).ToHashSet();
            Assert.Equal(with.Order(), f.All.Select(u => u.Script).Distinct().Order());
        }

        [Fact]
        public void Quests_are_kept_in_a_file_of_the_editor()
        {
            string dir = Path.Combine(Path.GetTempPath(), "u9q-" + Guid.NewGuid().ToString("N")), path = Path.Combine(dir, "quests.json");
            try
            {
                Assert.Empty(QuestFile.Load(path));
                var q = new Quest { Name = "The lost cart", Notes = "two\nlines", Flags = { 490, 491 }, Things = { new QuestThing(9, 573, 1000, 2000, 30, "") } };
                QuestFile.Save(path, new List<Quest> { q });
                var back = Assert.Single(QuestFile.Load(path));
                Assert.Equal((q.Name, q.Notes), (back.Name, back.Notes));
                Assert.Equal(q.Flags, back.Flags);
                Assert.Equal(q.Things, back.Things);
                File.WriteAllText(path, "{");
                Assert.Throws<InvalidDataException>(() => QuestFile.Load(path));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
