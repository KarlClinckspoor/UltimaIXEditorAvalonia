using System;
using System.IO;
using System.Linq;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Conversation files of the Linux port. All texts here are invented.</summary>
    public class ConversationTests
    {
        const string Mira = @"# Mira sells bread and has lost a cart.
conversation Mira
program 6ABCD0
person Mira = 217

step 1              # spoken to
    if flag 700 (CART)
        Mira [greet]: ""The cart rolls again!""
        go 4
    Mira [worry 1500]: ""My cart is gone."" => ""My cart was stolen.""
    reply [nod] ""I will look."" -> 2
    reply ""Not my business."" -> thanks
    if Avatar amount of item 908 (gold) > 50 and not flag 702
        reply ""Buy a new one."" -> 5
    ask

step 2
    set flag 701
    journal once 705: ""Mira has lost her cart.""
    end

step 3 thanks
    random
        option weight 2
            Mira: ""As you like.""
        option
            Mira aside everywhere: ""Then go.""
    end

step 4
    select variant of speaker
        case 0, 1
            Mira: ""Low.""
        other
            Mira: ""High.""
    let price = Avatar amount of item 908 / 2 + 1
    if price >= 3
        open buying list 188
    end

step 5
    take from Avatar amount 50 of item 908
    give Mira amount 50 of item 908
    set flag 700
    input Mira: ""What is the word?"" answer ""bread"" -> 2 wrong -> 3 longest 20
    wait
";

        static TalkFile Read(string text) => TalkFile.Read(text.Replace("\r", ""));

        [Fact]
        public void AWholeConversationIsRead()
        {
            var c = Read(Mira);
            Assert.Empty(c.Problems);
            Assert.Equal(("Mira", 0x6ABCD0u, 5), (c.Name, c.Program, c.Steps.Count));
            Assert.Equal(new[] { 4, 2, 3, 5 }, TalkFile.Leads(c.Step(1).Body));
            Assert.Equal("3 thanks", c.Step(3).ToString());
            Assert.Equal((6, 15), (c.Step(1).Line, c.Step(1).LastLine));
            Assert.Equal(new[] { "flag 700", "Avatar amount of item 908", "flag 702", "flag 705", "variant of speaker" }, c.Facts().Select(f => f.Key));
            Assert.Contains((10, "My cart is gone."), c.Keys());
        }

        [Theory]
        [InlineData("    ask\n\nstep 2", "    ask\n    end 5\n\nstep 2", 16, "Not understood")]
        [InlineData("[nod] \"I will look.\"", "[nood] \"I will look.\"", 11, "gesture")]
        [InlineData("\"I will look.\" -> 2", "\"I will look.\" -> 22", 11, "no step 22")]
        [InlineData("\"I will look.\" -> 2", "\"I will look. -> 2", 11, "at its end")]
        [InlineData("        go 4\n", "", 6, null)]
        [InlineData("    ask\n", "", 6, "does not end on every way")]
        [InlineData("set flag 701", "set flag 1024", 18, "0 to 1023")]
        [InlineData("person Mira = 217", "person Mira = 352", 4, "0 to 351")]
        [InlineData("person Mira = 217\n", "", 7, "is no person of this file")]
        [InlineData("program 6ABCD0\n", "", 2, "is missing")]
        [InlineData("step 3 thanks", "step 2 thanks", 22, "there twice")]
        [InlineData("        go 4\n", "      go 4\n", 9, "not indented")]
        [InlineData("option weight 2", "option weight 0", 24, "at least 1")]
        [InlineData("\"Buy a new one.\"", "\"I will look.\"", 14, null)]
        public void AMistakeIsFoundInItsLine(string from, string to, int line, string says)
        {
            string text = Mira.Replace("\r", "");
            Assert.Contains(from, text);
            var c = Read(text.Replace(from, to));
            if (says == null) { Assert.True(c.Usable); return; }
            Assert.False(c.Usable);
            Assert.Contains(c.Problems, p => p.Line == line && p.Message.Contains(says));
        }

        [Fact]
        public void EveryMistakeIsTold()
        {
            var c = Read(Mira.Replace("set flag 701", "set flug 701").Replace("open buying list", "open buyin list").Replace("-> thanks", "-> thank"));
            Assert.Equal(3, c.Problems.Count);
        }

        [Fact]
        public void TwoRepliesAlikeAndStrangeLettersAreWarnings()
        {
            var c = Read(Mira.Replace("\"Not my business.\"", "\"I will look.\"").Replace("Low.", "Low \u4E00."));
            Assert.True(c.Usable);
            Assert.Equal(2, c.Problems.Count);
            // the later one decides, for the earlier too
            var run = new ConversationRun(c);
            run.Start(1);
            Assert.Equal(run.Choices[0].Text, run.Choices[1].Text);
            run.Choose(1);
            Assert.False(run.Facts.ContainsKey("flag 701"));        // step 2 sets it
            Assert.Contains(run.Log, l => l.Text is "As you like." or "Then go.");
        }

        [Fact]
        public void ThingsAreGivenAndTakenAsTheGameDoes()
        {
            ConversationRun Of(string s) { var r = new ConversationRun(Read("conversation A\nprogram 6ABCD0\nperson Mira = 217\nstep 1\n" + s + "    end\n")); r.Start(1); return r; }
            var run = Of("    give Avatar amount 50 of item 908\n    give Avatar amount 5 of item 20\n");
            Assert.Equal(50, run.Facts["Avatar amount of item 908"]);
            Assert.Equal(0, run.Facts.TryGetValue("Avatar amount of item 20", out int some) ? some : 0);
            Assert.Contains(run.Log, l => l.Text.StartsWith("nothing happens"));
            run = Of("    give Avatar amount 50 of item 908\n    take from Avatar item 908\n");
            Assert.Equal(0, run.Facts["Avatar amount of item 908"]);
        }

        [Fact]
        public void MoreRepliesThanAMenuHoldsAreAMistake()
        {
            string Replies(int from, int count, string indent = "    ") => string.Concat(Enumerable.Range(from, count).Select(i => $"{indent}reply \"R{i}\" -> 1\n"));
            TalkFile Of(string s) => Read("conversation A\nprogram 6ABCD0\nstep 1\n" + s);
            Assert.Empty(Of(Replies(0, 32) + "    ask\n").Problems);
            var c = Of(Replies(0, 33) + "    ask\n");
            Assert.False(c.Usable);
            Assert.Equal(36, Assert.Single(c.Problems).Line);
            // those of a step before stay, unless they were shown
            Assert.Contains("32", Assert.Single(Of(Replies(0, 20) + "    go 2\nstep 2\n" + Replies(20, 20) + "    ask\n").Problems).Message);
            Assert.Empty(Of(Replies(0, 20) + "    ask\nstep 2\n" + Replies(20, 20) + "    ask\n").Problems);
            // either these or those
            string either = "    if flag 1\n" + Replies(0, 20, "        ") + "    else\n" + Replies(20, 20, "        ");
            Assert.Empty(Of(either + "    ask\n").Problems);
            Assert.False(Of(either + Replies(40, 20) + "    ask\n").Usable);
            // two conditions that may exclude each other: only a warning
            Assert.True(Of("    if flag 1\n" + Replies(0, 20, "        ") + "    if not flag 1\n" + Replies(20, 20, "        ") + "    ask\n") is { Usable: true, Problems.Count: 1 });
        }

        [Fact]
        public void NamesStandForNumbers()
        {
            var names = new TalkNames();
            names.AddFrom("name flag CART_FOUND = 700\nname number PRICE=50   # gold\nname item GOLD = 908\nnonsense");
            var c = TalkFile.Read(Mira.Replace("\r", "").Replace("flag 700 (CART)", "flag CART_FOUND").Replace("item 908 (gold) > 50", "item GOLD > PRICE"), names);
            Assert.Empty(c.Problems);
            Assert.Equal("flag 700", c.Facts()[0].Key);
            Assert.True(TalkFile.Read("name flag A = 1\n").NamesOnly);
        }

        [Fact]
        public void TheSampleAdventuresConversationsHaveNoMistakes()
        {
            string at = AppContext.BaseDirectory;
            while (at != null && !Directory.Exists(Path.Combine(at, "samples", "lantern-isle"))) at = Path.GetDirectoryName(at);
            Assert.NotNull(at);
            string folder = Path.Combine(at, "samples", "lantern-isle", "dialogue");
            var names = new TalkNames();
            names.AddFrom(File.ReadAllText(Path.Combine(folder, "names.txt")));
            var files = Directory.GetFiles(folder, "*.txt").Where(f => Path.GetFileName(f) != "names.txt").ToList();
            Assert.Equal(3, files.Count);
            foreach (var f in files)
            {
                var c = TalkFile.Read(File.ReadAllText(f), names);
                Assert.Empty(c.Problems);
                Assert.True(c.Usable);
            }
        }

        [Fact]
        public void AConversationIsPlayedAndRemembers()
        {
            var run = new ConversationRun(Read(Mira), n => 0);
            run.Facts["Avatar amount of item 908"] = 60;
            run.Start(1);
            Assert.Equal("My cart was stolen.", run.Log.Single().Text);
            // the game shows the reply written last at the top
            Assert.Equal(new[] { "Buy a new one.", "Not my business.", "I will look." }, run.Choices.Select(c => c.Text));
            run.Choose(0);
            Assert.Equal((ConversationRun.State.Asks, 10), (run.Now, run.Facts["Avatar amount of item 908"]));
            run.Choose(0);      // the right word
            Assert.Equal(ConversationRun.State.Over, run.Now);
            Assert.Contains(run.Log, l => l.Text == "Journal: Mira has lost her cart.");
            Assert.Equal((1, 1, 1), (run.Facts["flag 700"], run.Facts["flag 701"], run.Facts["flag 705"]));
            run.Start(1);
            Assert.Equal(new[] { "The cart rolls again!", "Low.", "open buying list 188" }, run.Log.Select(l => l.Text));
        }

        [Fact]
        public void ACircleAndAWaitStopTheTrial()
        {
            string Head(string s) => "conversation A\nprogram 6ABCD0\nstep 1\n" + s;
            foreach (var s in new[] { "    go 1\n", "    wait\n", "    ask\n" })
            {
                var run = new ConversationRun(Read(Head(s)));
                run.Start(1);
                Assert.Equal(ConversationRun.State.Stopped, run.Now);
            }
            Assert.False(Read(Head("    same as step 1\n")).Usable);
        }

        [Fact]
        public void ChangedConversationsAreFilesOfAMod()
        {
            string root = Path.Combine(Path.GetTempPath(), "u9talk-" + Guid.NewGuid().ToString("N"));
            try
            {
                string originals = Path.Combine(root, "originals"), mods = Path.Combine(root, "mods");
                Directory.CreateDirectory(originals);
                File.WriteAllText(Path.Combine(originals, "Mira.txt"), Mira);
                File.WriteAllText(Path.Combine(originals, "names.txt"), "name flag CART = 700\n");
                var f = new ConversationFiles(originals, mods);
                Assert.Empty(f.Mods());
                Assert.Equal(("Mira", 217, (string)null), f.List("isle").Select(e => (e.Name, e.Person, e.Changed)).Single());
                Assert.NotNull(f.NameProblem("a b"));
                Assert.NotNull(f.NameProblem("extracted"));
                Assert.Null(f.NameProblem("isle_2"));
                string path = f.Save("isle", "Mira", "one", null);
                Assert.Equal(new[] { "isle" }, f.Mods());
                Assert.Equal(path, f.List("isle").Single().Changed);
                f.Save("isle", "Mira", "two", "one");
                Assert.Throws<IOException>(() => f.Save("isle", "Mira", "three", "one"));
                Assert.Equal("two", File.ReadAllText(path));
                Assert.False(f.LeftOut("isle"));
                File.WriteAllText(Path.Combine(mods, "load.txt"), "# order\nother\n");
                Assert.True(f.LeftOut("isle"));
                Assert.Equal("CART", f.ShownNames().Of("flag", 700));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        static string[] Left(string text, Func<string, int?> fact, int start = 1)
        {
            var c = TalkFile.Read(text);
            Assert.True(c.Usable, string.Join("; ", c.Problems));
            var never = ConversationReach.Never(c, new[] { start }, fact);
            return text.Split('\n').Where((_, i) => never.Contains(i + 1)).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        }

        [Fact]
        public void Lines_that_cannot_come_up_are_found_by_what_the_game_knows()
        {
            // nothing known: a new game without gold
            var never = Left(Mira, _ => 0);
            Assert.Contains("Mira [greet]: \"The cart rolls again!\"", never);
            Assert.Contains("reply \"Buy a new one.\" -> 5", never);
            Assert.DoesNotContain(never, l => l.Contains("My cart was stolen") || l.Contains("As you like") || l.Contains("set flag 701"));
            Assert.Contains("step 4", never);       // only the cart leads there

            // the flag is set: the rest of step 1 is over, with the steps its replies lead to
            never = Left(Mira, k => k == "flag 700" ? 1 : 0);
            Assert.DoesNotContain("Mira [greet]: \"The cart rolls again!\"", never);
            Assert.Contains(never, l => l.Contains("My cart was stolen"));
            Assert.Contains("set flag 701", never);
            Assert.DoesNotContain("step 4", never);

            Assert.Equal(new[] { 1, 2, 3 }, ConversationReach.Starts(Read(Mira)));
            Assert.Equal(new[] { 1, 2, 3, 100 }, ConversationReach.Starts(Read(Mira + "\nstep 100\n    go 1\n")));
            // open: everything may come
            Assert.DoesNotContain(Left(Mira, _ => null), l => l.Contains("Mira"));
        }

        [Fact]
        public void Steps_the_game_starts_itself_can_always_come_up()
        {
            const string head = "conversation A\nprogram 6ABCD0\nperson A = 217\n\n";
            foreach (int step in new[] { 2, 3, 99, 100, 214 })
                Assert.Equal(new[] { 1, step }.Union(new[] { 1 }).Order(), ConversationReach.Starts(Read($"{head}step 1\n    if flag 700\n        go {step}\n    A: \"One.\"\n    end\n\nstep {step}\n    A: \"Two.\"\n    end\n")));
            Assert.Equal(new[] { 1 }, ConversationReach.Starts(Read($"{head}step 1\n    if flag 700\n        go 4\n    A: \"One.\"\n    end\n\nstep 4\n    A: \"Two.\"\n    end\n")));
        }

        [Fact]
        public void Steps_that_are_the_same_as_each_other_end()
        {
            string Branches(int to) => "    random\n" + string.Concat(Enumerable.Repeat($"        option\n            same as step {to}\n", 4));
            string t = $"conversation A\nprogram 6ABCD0\nperson A = 217\n\nstep 1\n    A: \"One.\"\n{Branches(4)}\nstep 4\n    A: \"Two.\"\n{Branches(5)}\nstep 5\n    A: \"Three.\"\n{Branches(1)}";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.DoesNotContain(Left(t, _ => 0), l => l.Contains("A:"));
            Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
        }

        [Fact]
        public void What_the_conversation_changes_itself_counts_as_open()
        {
            const string t = @"conversation A
program 6ABCD0
person A = 217

step 1
    if flag 700
        A: ""Again.""
    else
        A: ""First.""
    if flag 701
        A: ""Never.""
    reply ""More."" -> 2
    ask

step 2
    set flag 700
    go 1
";
            var never = Left(t, _ => 0);
            Assert.Equal(new[] { "A: \"Never.\"" }, never);
        }

        [Fact]
        public void Whatever_a_trial_shows_is_never_called_impossible()
        {
            var texts = new System.Collections.Generic.List<(string Name, TalkFile C)> { ("Mira", Read(Mira)) };
            string at = AppContext.BaseDirectory;
            while (at != null && !Directory.Exists(Path.Combine(at, "samples", "lantern-isle"))) at = Path.GetDirectoryName(at);
            // U9_TALKS: a folder with more of them, such as the port's texts of the game's own conversations
            foreach (var folder in new[] { Path.Combine(at, "samples", "lantern-isle", "dialogue"), Environment.GetEnvironmentVariable("U9_TALKS") }.Where(Directory.Exists))
            {
                var names = new TalkNames();
                foreach (var f in Directory.GetFiles(folder, "*.txt")) names.AddFrom(File.ReadAllText(f));
                texts.AddRange(Directory.GetFiles(folder, "*.txt").Select(f => (Path.GetFileName(f), TalkFile.Read(File.ReadAllText(f), names))).Where(c => c.Item2.Usable && c.Item2.Steps.Count > 0));
            }
            Assert.True(texts.Count >= 4);
            var random = new Random(3);
            foreach (var (name, c) in texts)
                for (int n = 0; n < (texts.Count > 20 ? 20 : 100); n++)
                {
                    var run = new ConversationRun(c, random.Next);
                    foreach (var f in c.Facts()) run.Facts[f.Key] = f.YesNo || random.Next(2) == 0 ? random.Next(2) : random.Next(120);
                    var known = new System.Collections.Generic.Dictionary<string, int>(run.Facts);
                    int start = c.Steps[0].Numbers.FirstOrDefault();
                    var never = ConversationReach.Never(c, new[] { start }, k => known.TryGetValue(k, out int v) ? v : 0);
                    run.Start(start);
                    for (int k = 0; k < 20 && run.Now == ConversationRun.State.Asks; k++) run.Choose(random.Next(run.Choices.Count));
                    Assert.True(!run.Log.Any(l => never.Contains(l.Line)), $"{name}, trial {n}: {run.Log.FirstOrDefault(l => never.Contains(l.Line))}");
                }
        }
    }
}
