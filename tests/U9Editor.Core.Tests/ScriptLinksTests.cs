using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ScriptLinksTests
    {
        static SceneWorld World(int map, Action<ObjectMap, TriggerScripts> change = null)
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            var nf = ObjectMap.Load(GamePaths.Find(g.Root, "runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var scripts = TriggerScripts.Load(GamePaths.Find(g.Root, "static/triggers.flx"));
            change?.Invoke(nf, scripts);
            return new SceneFiles(g.Root).World(map, nf, scripts, new MapSpace(1024, 1024), TypeTable.Load(GamePaths.Find(g.Root, "static/types.dat")));
        }

        [Fact]
        public void Every_branch_counts_and_both_ends_know_of_it()
        {
            var o = new MapObject[6];
            var world = World(9, (m, scripts) =>
            {
                o[0] = m.Objects.First(x => x.Link > 0 && x.Type > 512 && Cutscenes.ScriptSlots(x)[0] > 0 && m.CanLeaveChunk(x));
                var free = m.Objects.Where(x => x.Type is > 512 and not 1134 && m.CanLeaveChunk(x) && x != o[0] && Cutscenes.ScriptSlots(x).All(s => s == 0)).ToList();
                var markers = m.Objects.Where(x => x.Type == 1134 && m.CanLeaveChunk(x) && Cutscenes.ScriptSlots(x).All(s => s == 0)).ToList();
                (o[1], o[2], o[3], o[4], o[5]) = (free[0], free[1], free[2], markers[0], free[3]);
                for (int i = 1; i < 6; i++)
                {
                    o[i].MoveTo(o[0].MapX + 100, o[0].MapY, o[0].Z);
                    m.SetLink(o[i], i == 4 ? 222 : 29000 + i);
                }
                o[5].MoveTo(o[0].MapX + 3000, o[0].MapY, o[0].Z);       // too far away
                var made = TriggerCompiler.Compile("""
                    link = 29001
                    if (any(class == any, link).has_any_flags(FLAG_20000)) goto other
                    each(class == any, link + 1).glide_to(222, 4s, LEVEL | THROUGH)
                    end
                    other:
                    each(class == any, link + 2).conceal()
                    each(class == any, link + 4).conceal()
                    change_map(12)
                    """, TriggerNames.Build(null, null), 0);
                Assert.True(made.Ok, string.Join("; ", made.Diagnostics));
                foreach (int k in new[] { 0, 1, 2, 3 }) if (Cutscenes.ScriptSlots(o[0])[k] is > 0 and var slot) scripts.Set(slot, made.Ops);
            });
            var links = new ScriptLinks(world);
            var mine = links.Of(o[0]).ToDictionary(l => l.To);
            Assert.Equal(new HashSet<MapObject> { o[1], o[2], o[3], o[4] }, mine.Keys.ToHashSet());
            Assert.True(mine[o[1]].OnlyLooks);
            Assert.All(new[] { o[2], o[3], o[4] }, x => Assert.False(mine[x].OnlyLooks));
            Assert.Contains(links.To(o[3]), l => l.From == o[0]);
            Assert.Equal(new[] { 12 }, links.MapsOf(o[0]));
            Assert.DoesNotContain(links.To(o[5]), l => l.From == o[0]);
        }

        /// <summary>What a script's run changes, in the run that J shows, is reached by lines: its own, or those of what it set going.</summary>
        [Theory]
        [InlineData(9)]
        [InlineData(20)]
        [InlineData(26)]
        public void Nothing_a_run_changes_is_without_a_line(int map)
        {
            var world = World(map);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var links = new ScriptLinks(world);
            double took = clock.Elapsed.TotalSeconds;
            var missing = new List<string>();
            int looked = 0, all = world.Objects.Objects.Where(o => !o.Removed).Sum(o => links.Of(o).Count);
            var starters = world.Objects.Objects.Where(o => !o.Removed && o.Link != 0 && AfterScripts.ScriptsOf(o, world).Count > 0).ToList();
            foreach (var s in starters.Where((_, i) => i % Math.Max(1, starters.Count / 250) == 0))
                foreach (int k in AfterScripts.ScriptsOf(s, world))
                {
                    var near = new HashSet<MapObject> { s };
                    for (var next = new Queue<MapObject>(near); next.TryDequeue(out var o);) foreach (var l in links.Of(o)) if (near.Add(l.To)) next.Enqueue(l.To);
                    foreach (var c in AfterScripts.Of(s, k, world).Changed.Where(c => !c.IsCopy)) { looked++; if (!near.Contains(c.Source)) missing.Add($"{s.Type} link {s.Link} script {Cutscenes.ScriptSlots(s)[k]} -> {c.Source.Type} link {c.Source.Link}"); }
                }
            TestContext.Current.TestOutputHelper?.WriteLine($"map {map}: {starters.Count} with scripts, {all} lines in {took:0.00} s; {looked} changes looked at, {missing.Count} without a line");
            Assert.True(looked > 0);
            Assert.True(missing.Count == 0, $"{missing.Count} of {looked}: " + string.Join("; ", missing.Distinct().Take(12)));
        }
    }
}
