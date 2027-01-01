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
    public class LinkPlanTests
    {
        static MapLink Way(int from, int to) => new() { SourceMap = from, DestinationMap = to };

        static void NothingOverlaps(LinkPlan p)
        {
            foreach (var column in p.Boxes.GroupBy(b => b.Column))
            {
                var rows = column.Select(b => b.Row).OrderBy(r => r).ToList();
                for (int i = 1; i < rows.Count; i++) Assert.True(rows[i] - rows[i - 1] >= 0.99f, $"column {column.Key}: rows {rows[i - 1]} and {rows[i]}");
            }
            Assert.Equal(p.Boxes.Count, p.Boxes.Select(b => b.Map).Distinct().Count());
        }

        [Fact]
        public void The_map_with_most_neighbours_is_the_middle_and_others_hang_on_it()
        {
            var p = LinkPlan.Of(new[] { Way(1, 2), Way(2, 1), Way(1, 3), Way(1, 4), Way(4, 5), Way(1, 1), Way(70, 71), Way(99, 1) }, Array.Empty<int>(), all: false);
            NothingOverlaps(p);
            Assert.Equal(1, p.Boxes[0].Map);
            Assert.Equal(0, p.Boxes[0].Column);
            Assert.Equal(new[] { 70, 99 }, p.LeftOut);           // no way leads there
            Assert.Equal(2, Math.Abs(p.Boxes.Single(b => b.Map == 5).Column));
            var both = p.Lines.Single(l => l.B == 2);
            Assert.True(both.There && both.Back && both.A == 1 && both.Links.Count == 2);
            Assert.Equal(4, p.Lines.Count);
            Assert.DoesNotContain(99, LinkPlan.Of(new[] { Way(99, 1) }, new[] { 99 }, all: false).LeftOut);
            Assert.Empty(LinkPlan.Of(new List<MapLink>(), Array.Empty<int>(), all: true).Boxes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_maps_of_the_game(bool all)
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            var links = new MapLinks(TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx")), n => GamePaths.Find(root, $"runtime/nonfixed.{n}") is { } f && File.Exists(f) ? ObjectMap.Load(f, ObjectFileKind.Nonfixed) : null);
            var ways = Enumerable.Range(0, 256).SelectMany(links.From).ToList();
            var p = LinkPlan.Of(ways, Array.Empty<int>(), all);
            NothingOverlaps(p);
            Assert.Equal(9, p.Boxes[0].Map);
            Assert.Contains(p.Boxes, b => b.Column < 0);
            if (all) Assert.Equal(ways.Count(l => l.SourceMap != l.DestinationMap), p.Lines.Sum(l => l.Links.Count));
            else Assert.Contains(164, p.LeftOut);
        }
    }
}
