using System;
using System.Collections.Generic;
using System.Linq;

namespace U9Editor.Core
{
    /// <summary>A map in the picture: the middle of its box in columns (0 the middle one) and rows.</summary>
    public sealed record PlanBox(int Map, int Column, float Row);

    /// <summary>All ways between two maps, both directions. <see cref="A"/> is the one nearer the middle.</summary>
    public sealed record PlanLine(int A, int B, IReadOnlyList<MapLink> Links)
    {
        public bool There => Links.Any(l => l.SourceMap == A);
        public bool Back => Links.Any(l => l.SourceMap == B);
        /// <summary>A way that leads to no arrival.</summary>
        public bool Broken => Links.Any(l => !l.Resolved);
    }

    /// <summary>
    /// All maps and the ways between them, laid out as a tree from the map with the most neighbours, half of it to each side; the other lines go
    /// across. Maps that hang together with none of these follow below.
    /// </summary>
    public sealed class LinkPlan
    {
        public IReadOnlyList<PlanBox> Boxes { get; private init; }
        public IReadOnlyList<PlanLine> Lines { get; private init; }
        /// <summary>Maps with ways out that no way leads to, when they were left out.</summary>
        public IReadOnlyList<int> LeftOut { get; private init; }

        /// <param name="links">The ways of all maps; those within one map are not drawn.</param>
        /// <param name="always">Maps to show though no way leads there: the open one, the one a new game starts on.</param>
        public static LinkPlan Of(IEnumerable<MapLink> links, IReadOnlyCollection<int> always, bool all)
        {
            var between = links.Where(l => l.SourceMap != l.DestinationMap).ToList();
            var ins = between.Select(l => l.DestinationMap).ToHashSet();
            var leftOut = all ? new List<int>() : between.Select(l => l.SourceMap).Distinct().Where(m => !ins.Contains(m) && !always.Contains(m)).OrderBy(m => m).ToList();
            between.RemoveAll(l => leftOut.Contains(l.SourceMap));
            var near = new SortedDictionary<int, SortedSet<int>>();
            void Near(int a, int b) { if (!near.TryGetValue(a, out var s)) near[a] = s = new(); s.Add(b); }
            foreach (var l in between) { Near(l.SourceMap, l.DestinationMap); Near(l.DestinationMap, l.SourceMap); }

            var boxes = new List<PlanBox>();
            var order = new Dictionary<int, int>();       // when a map was reached: the lower number of a line's two ends is nearer the middle
            float below = 0;
            while (near.Keys.Where(m => !order.ContainsKey(m)).OrderByDescending(m => near[m].Count).ThenBy(m => m).Cast<int?>().FirstOrDefault() is { } root)
            {
                var children = new Dictionary<int, List<int>>();
                var queue = new Queue<int>(new[] { root });
                order[root] = order.Count;
                while (queue.TryDequeue(out int m))
                {
                    children[m] = near[m].Where(n => !order.ContainsKey(n)).ToList();
                    foreach (int n in children[m]) { order[n] = order.Count; queue.Enqueue(n); }
                }
                int Leaves(int m) => Math.Max(1, children[m].Sum(Leaves));
                // the first tree grows to both sides, the small ones below to the right only
                var right = new List<int>();
                var left = new List<int>();
                int half = boxes.Count == 0 ? (children[root].Sum(Leaves) + 1) / 2 : int.MaxValue, had = 0;
                foreach (int c in children[root]) { (had < half ? right : left).Add(c); had += Leaves(c); }
                float deepest = below;
                float Side(List<int> list, int step)
                {
                    float next = below;
                    float Put(int m, int column)
                    {
                        var rows = children[m].Select(c => Put(c, column + step)).ToList();
                        float row = rows.Count == 0 ? next++ : (rows[0] + rows[^1]) / 2;
                        boxes.Add(new(m, column, row));
                        return row;
                    }
                    foreach (int c in list) Put(c, step);
                    deepest = Math.Max(deepest, next);
                    return (below + Math.Max(below, next - 1)) / 2;
                }
                float middle = Side(right, 1);
                if (left.Count > 0) middle = Math.Max(middle, Side(left, -1));
                boxes.Add(new(root, 0, middle));
                below = Math.Max(deepest, below + 1) + 1;
            }
            var lines = between.GroupBy(l => order[l.SourceMap] < order[l.DestinationMap] ? (l.SourceMap, l.DestinationMap) : (l.DestinationMap, l.SourceMap))
                .OrderBy(g => order[g.Key.Item1]).ThenBy(g => order[g.Key.Item2]).Select(g => new PlanLine(g.Key.Item1, g.Key.Item2, g.ToList())).ToList();
            return new LinkPlan { Boxes = boxes.OrderBy(b => order[b.Map]).ToList(), Lines = lines, LeftOut = leftOut };
        }
    }
}
