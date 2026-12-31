using System;
using System.Collections.Generic;
using System.Linq;

namespace U9Editor.Core
{
    /// <summary>
    /// Plays a conversation outside the game: the lines in their order, the replies to choose from, and what is asked of the game
    /// answered from <see cref="Facts"/>, which the actions change.
    /// </summary>
    public sealed class ConversationRun
    {
        /// <summary>Who: null for what is done, not said.</summary>
        public sealed record Said(int Line, string Who, string Text);
        public sealed record Choice(int Line, string Text, int Step);
        public enum State { Asks, Over, Stopped }

        readonly TalkFile c;
        readonly Func<int, int> random;
        readonly Dictionary<string, int> lets = new();
        readonly List<Choice> offered = new();
        int step, next;
        bool asking;

        /// <summary>What the game would answer, by <see cref="TalkFact.Key"/>; what is not there is 0 (and noon).</summary>
        public readonly Dictionary<string, int> Facts = new() { ["hour"] = 12 };
        public readonly List<Said> Log = new();
        /// <summary>From the top, as the game shows them: the reply written last is the first.</summary>
        public IReadOnlyList<Choice> Choices => offered;
        public State Now { get; private set; } = State.Over;
        /// <summary>The step that is shown.</summary>
        public int Step => step;

        public ConversationRun(TalkFile c, Func<int, int> random = null)
        {
            this.c = c;
            this.random = random ?? Random.Shared.Next;
        }

        public void Start(int at) { Log.Clear(); Go(at); }

        public void Choose(int index)
        {
            var r = offered[index];
            Log.Add(new Said(r.Line, "Avatar", r.Text));
            Go(offered.First(o => o.Text == r.Text).Step);       // the game looks for the text, the last one given comes first
        }

        void Go(int at)
        {
            step = at;
            offered.Clear();
            asking = false;
            for (int n = 0; ; n++)
            {
                if (step == 0 || c.Step(step) is not TalkPart s) { Now = State.Over; return; }
                if (n > 200) { Stop("The conversation goes round without an end."); return; }
                next = -1;
                lets.Clear();
                if (c.Before == null || !Run(c.Before)) Run(s.Body);
                if (quit) { quit = false; Now = State.Over; return; }
                if (offered.Count > 0 && asking) { Now = State.Asks; return; }
                if (asking) { Stop("The replies are to be shown here, but there are none."); return; }
                if (next < 0) { Stop("The conversation waits here for something in the game."); return; }
                step = next;
            }
        }
        bool quit;

        void Stop(string why) { Log.Add(new Said(c.Step(step)?.Line ?? 0, null, why)); Now = State.Stopped; }

        /// <summary>True: the step is over.</summary>
        bool Run(List<TalkLine> body, int deep = 0)
        {
            if (deep > 100) return true;
            foreach (var x in body)
                switch (x)
                {
                    case TalkSay s: Log.Add(new Said(s.Line, s.Person, s.Shown ?? s.Key)); break;
                    case TalkQuestion q: Log.Add(new Said(q.Line, q.Person, q.Shown ?? q.Key)); break;
                    case TalkReply r: offered.Insert(0, new Choice(r.Line, r.Shown ?? r.Key, r.Step)); break;
                    case TalkInput i:
                        Log.Add(new Said(i.Line, i.Person, i.Shown ?? i.Key));
                        foreach (var (what, to) in i.Ways) offered.Add(new Choice(i.Line, "(" + what + ")", to));
                        asking = true;
                        break;
                    case TalkJournal j:
                        if (j.Flag >= 0) { if (Fact("flag " + j.Flag) != 0) break; Facts["flag " + j.Flag] = 1; }
                        Log.Add(new Said(j.Line, null, "Journal: " + j.Key));
                        break;
                    case TalkAsk a: asking = true; if (a.Waits) return true; break;
                    case TalkGo g: next = g.Step; return true;
                    case TalkNext n: next = n.Step; break;
                    case TalkWait: return true;
                    case TalkQuit: quit = true; return true;
                    case TalkSame same: return c.Step(same.Step) is not TalkPart there || Run(there.Body, deep + 1);
                    case TalkIf i:
                        if (Value(i.Condition) != 0 ? Run(i.Then, deep) : i.Else != null && Run(i.Else, deep)) return true;
                        break;
                    case TalkRandom r:
                        int pick = random(r.Options.Sum(o => o.Weight));
                        foreach (var (weight, inner) in r.Options)
                        {
                            if (pick >= weight) { pick -= weight; continue; }
                            if (Run(inner, deep)) return true;
                            break;
                        }
                        break;
                    case TalkSelect s:
                        int v = Value(s.Value);
                        var hit = s.Cases.FirstOrDefault(k => k.Numbers == null || k.Numbers.Contains(v));
                        if (hit.Body != null && Run(hit.Body, deep)) return true;
                        break;
                    case TalkLet l: lets[l.Name] = Value(l.Value); break;
                    case TalkDo d: Do(d); break;
                }
            return false;
        }

        int Fact(string key) => Facts.TryGetValue(key, out int v) ? v : 0;

        int Value(TalkValue v)
        {
            static int B(bool b) => b ? 1 : 0;
            switch (v)
            {
                case TalkNumber n: return n.Value;
                case TalkName n: return lets.TryGetValue(n.Name, out int x) ? x : 0;
                case TalkStepNumber: return step;
                case TalkChance k: return B(random(k.In) >= k.In - k.Of);
                case TalkNot n: return B(Value(n.A) == 0);
                case TalkAsked { Words: "random N" } r: return Math.Max(0, random(Math.Max(1, Value(r.Values[0]))));
                case TalkAsked { Words: "tries before" }: int tries = Fact("tries before"); Facts["tries before"] = tries + 1; return tries;
                case TalkAsked a: return Fact(TalkFact.Of(a, Value).Key);
                case TalkPair { Sign: "and" } p: return B(Value(p.A) != 0 && Value(p.B) != 0);
                case TalkPair { Sign: "or" } p: return B(Value(p.A) != 0 || Value(p.B) != 0);
                case TalkPair p:
                    int a1 = Value(p.A), b1 = Value(p.B);
                    return p.Sign switch
                    {
                        "=" => B(a1 == b1), "!=" => B(a1 != b1), "<" => B(a1 < b1), ">" => B(a1 > b1), "<=" => B(a1 <= b1), ">=" => B(a1 >= b1),
                        "+" => unchecked(a1 + b1), "-" => unchecked(a1 - b1), "*" => unchecked(a1 * b1), _ => b1 != 0 ? (int)((long)a1 / b1) : 0,
                    };
                default: return 0;      // a person
            }
        }

        const int Gold = 908;

        void Do(TalkDo d)
        {
            Log.Add(new Said(d.Line, null, d.Text));
            string P(int i) => (d.Values[i] as TalkPerson)?.Name;
            int N(int i) => Value(d.Values[i]);
            void Amount(string who, int item, int by)
            {
                string key = $"{who} amount of item {item}";
                Facts[key] = Math.Max(0, Fact(key) + by);
                Facts[$"{who} has item {item}"] = Facts[key] > 0 ? 1 : 0;
            }
            switch (d.Words)
            {
                case "set flag F": Facts["flag " + N(0)] = 1; break;
                case "clear flag F": Facts["flag " + N(0)] = 0; break;
                case "set value of flag F to N": Facts["flag " + N(0)] = N(1) & 255; break;
                case "give P item I quality K": case "give P item I quality K quietly": Amount(P(0), N(1), 1); Facts[$"{P(0)} has item {N(1)} quality {N(2)}"] = 1; break;
                // the whole heap goes; quality 0 is any
                case "take from P item I": case "take from P item I quality K" when N(2) == 0: Amount(P(0), N(1), int.MinValue / 2); break;
                case "take from P item I quality K": Amount(P(0), N(1), -1); Facts[$"{P(0)} has item {N(1)} quality {N(2)}"] = 0; break;
                case "give P amount N of item I":
                    // only gold for the Avatar is made; anything else only adds to a heap that is there
                    if (!(P(0) == "Avatar" && N(2) == Gold) && Fact($"{P(0)} amount of item {N(2)}") == 0) { Log.Add(new Said(d.Line, null, $"nothing happens: {P(0)} has none to add to")); break; }
                    Amount(P(0), N(2), N(1)); break;
                case "take from P amount N of item I": Amount(P(0), N(2), -N(1)); break;
            }
        }
    }
}
