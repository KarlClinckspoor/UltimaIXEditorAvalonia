using System;
using System.Collections.Generic;
using System.Linq;

namespace U9Editor.Core
{
    /// <summary>
    /// Which lines of a conversation can come up when the game knows certain things. Every reply and every chance is followed, and whatever the
    /// conversation changes on a way it can take counts as open afterwards: a line left out here cannot come up, one that is in may.
    /// </summary>
    public sealed class ConversationReach
    {
        readonly TalkFile c;
        readonly Func<string, int?> fact;
        readonly HashSet<string> changed = new();
        readonly HashSet<int> lines = new();
        readonly HashSet<int> steps = new();
        readonly Queue<int> todo = new();
        bool others;            // things of the game other than flags may have changed
        Dictionary<string, int?> lets = new();
        int step, flows;
        const int MostFlows = 200_000;
        readonly HashSet<int> same = new();         // the steps whose text is being followed by "same as"

        /// <param name="fact">What is known by <see cref="TalkFact.Key"/>; null for what may be either way.</param>
        ConversationReach(TalkFile c, Func<string, int?> fact) { this.c = c; this.fact = fact; }

        /// <summary>The steps the game may begin with: the first, those the game starts by itself (2 and 3 when the Avatar comes near and goes, 99, and all from 100), and those no other step leads to.</summary>
        public static List<int> Starts(TalkFile c)
        {
            if (c.Steps.Count == 0) return new();
            var led = new HashSet<TalkPart>();
            foreach (var l in TalkFile.All(c.Steps.SelectMany(p => p.Body).Concat(c.Before ?? new())))
                foreach (int to in l switch { TalkReply r => new[] { r.Step }, TalkInput i => i.Ways.Select(w => w.Step).ToArray(), TalkGo g => new[] { g.Step }, TalkNext n => new[] { n.Step }, TalkSame s => new[] { s.Step }, _ => Array.Empty<int>() })
                    if (c.Step(to) is { } p) led.Add(p);
            return c.Steps.Where((p, i) => p.Numbers.Count > 0 && (i == 0 || p.Numbers.Any(n => n is 1 or 2 or 3 or 99 or >= 100) || !led.Contains(p))).SelectMany(p => p.Numbers).ToList();
        }

        /// <summary>The lines that cannot come up, from some steps on: what is said and done, and the headings of it.</summary>
        public static HashSet<int> Never(TalkFile c, IReadOnlyList<int> starts, Func<string, int?> fact)
        {
            var r = new ConversationReach(c, fact);
            int known;
            do
            {
                known = r.changed.Count + (r.others ? 1 : 0) + r.steps.Count;
                r.steps.Clear();
                foreach (int start in starts) r.Visit(start);
                while (r.todo.TryDequeue(out int s)) { r.step = s; r.lets = new(); if (c.Before == null || r.Flow(c.Before, 0)) if (c.Step(s) is { } p) r.Flow(p.Body, 0); }
            }
            while (known != r.changed.Count + (r.others ? 1 : 0) + r.steps.Count);
            return r.Rest();
        }

        HashSet<int> Rest()
        {
            var never = new HashSet<int>();
            foreach (var p in c.Steps)
            {
                var all = TalkFile.All(p.Body).Select(l => l.Line).Distinct().Order().ToList();
                // a part may be there for other steps to use (same as step) without ever being gone to
                if (!all.Any(lines.Contains) && !steps.Any(s => c.Step(s) == p)) { for (int l = p.Line; l <= p.LastLine; l++) never.Add(l); continue; }
                // headings inside (else, option, case) go with what comes first below them
                int at = 0;
                for (int l = p.Line + 1; l <= p.LastLine; l++)
                {
                    while (at < all.Count && all[at] < l) at++;
                    if (at < all.Count && !lines.Contains(all[at])) never.Add(l);
                }
            }
            return never;
        }

        void Visit(int s) { if (s != 0 && steps.Add(s)) todo.Enqueue(s); }

        /// <summary>False: nothing below is come to.</summary>
        bool Flow(List<TalkLine> body, int deep)
        {
            if (deep > 20) return true;
            if (++flows > MostFlows) return true;           // steps that are the same as each other, in many branches
            foreach (var x in body)
            {
                lines.Add(x.Line);
                switch (x)
                {
                    case TalkReply r: Visit(r.Step); break;
                    case TalkInput i: foreach (var (_, to) in i.Ways) Visit(to); break;
                    case TalkJournal { Flag: >= 0 } j: changed.Add("flag " + j.Flag); break;
                    case TalkAsk { Waits: true }: case TalkWait: case TalkQuit: return false;
                    case TalkGo g: Visit(g.Step); return false;
                    case TalkNext n: Visit(n.Step); break;
                    case TalkSame as_:
                        if (c.Step(as_.Step) is not TalkPart there || !same.Add(there.Line)) return false;      // round and round: nothing new comes of it
                        try { return Flow(there.Body, deep + 1); } finally { same.Remove(there.Line); }
                    case TalkIf i:
                        int? v = Value(i.Condition);
                        if (!Ways(new[] { v != 0 ? i.Then : null, v is null or 0 ? i.Else ?? new() : null }, deep)) return false;
                        break;
                    case TalkRandom r: if (!Ways(r.Options.Where(o => o.Weight > 0).Select(o => o.Body), deep)) return false; break;
                    case TalkSelect s:
                        int? n1 = Value(s.Value);
                        if (n1 is int is1) { if (s.Cases.FirstOrDefault(k => k.Numbers == null || k.Numbers.Contains(is1)).Body is { } hit && !Flow(hit, deep)) return false; }
                        else if (!Ways(s.Cases.Select(k => k.Body).Concat(s.Cases.Any(k => k.Numbers == null) ? Array.Empty<List<TalkLine>>() : new[] { new List<TalkLine>() }), deep)) return false;
                        break;
                    case TalkLet l: lets[l.Name] = Value(l.Value); break;
                    case TalkDo d:
                        if (d.Words is "set flag F" or "clear flag F" or "set value of flag F to N") { if (Value(d.Values[0]) is int f) changed.Add("flag " + f); else changed.Add("flag ?"); }
                        else others = true;
                        break;
                }
            }
            return true;
        }

        /// <summary>Takes each of several ways; what they make of a name differently is open afterwards.</summary>
        bool Ways(IEnumerable<List<TalkLine>> ways, int deep)
        {
            var before = lets;
            Dictionary<string, int?> after = null;
            foreach (var w in ways)
            {
                if (w == null) continue;
                lets = new(before);
                if (!Flow(w, deep)) continue;
                if (after == null) after = lets;
                else foreach (var k in after.Keys.Union(lets.Keys).ToList()) if (after.GetValueOrDefault(k, 0) != lets.GetValueOrDefault(k, 0)) after[k] = null;
            }
            lets = after ?? before;
            return after != null;
        }

        int? Value(TalkValue v)
        {
            static int? B(bool b) => b ? 1 : 0;
            switch (v)
            {
                case TalkNumber n: return n.Value;
                case TalkName n: return lets.TryGetValue(n.Name, out var x) ? x : 0;
                case TalkStepNumber: return step;
                case TalkChance k: return k.Of <= 0 ? 0 : k.Of >= k.In ? 1 : null;
                case TalkNot n: return Value(n.A) is int a0 ? B(a0 == 0) : null;
                case TalkAsked { Words: "random N" or "tries before" }: return null;
                case TalkAsked a:
                    if (a.Values.Any(x => x is not TalkPerson && Value(x) == null)) return null;
                    var f = TalkFact.Of(a, n => Value(n).Value);
                    return (f.Flag >= 0 ? changed.Contains(f.Key) || changed.Contains("flag ?") : others) ? null : fact(f.Key);
                case TalkPair { Sign: "and" } p:
                    var (l, r) = (Value(p.A), Value(p.B));
                    return l == 0 || r == 0 ? 0 : l == null || r == null ? null : 1;
                case TalkPair { Sign: "or" } p:
                    (l, r) = (Value(p.A), Value(p.B));
                    return l is not (null or 0) || r is not (null or 0) ? 1 : l == null || r == null ? null : 0;
                case TalkPair p:
                    if (Value(p.A) is not int a1 || Value(p.B) is not int b1) return null;
                    return p.Sign switch
                    {
                        "=" => B(a1 == b1), "!=" => B(a1 != b1), "<" => B(a1 < b1), ">" => B(a1 > b1), "<=" => B(a1 <= b1), ">=" => B(a1 >= b1),
                        "+" => unchecked(a1 + b1), "-" => unchecked(a1 - b1), "*" => unchecked(a1 * b1), _ => b1 != 0 ? (int)((long)a1 / b1) : 0,
                    };
                default: return 0;
            }
        }
    }
}
