using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace U9Editor.Core
{
    /// <summary>Reads the text of a conversation. A mistake costs its own line (and what belongs to it); the rest is still read.</summary>
    sealed class TalkReader
    {
        sealed class Mistake : Exception { public int Line, Column; public Mistake(int line, int column, string message) : base(message) { Line = line; Column = column; } }
        sealed record Row(int No, int Indent, int Start, string Text);

        readonly TalkNames names;
        readonly List<Row> rows = new();
        readonly TalkFile c = new();
        readonly HashSet<int> steps = new();
        readonly Dictionary<string, int> stepNames = new();
        readonly List<string> lets = new();
        readonly string[] source;
        bool other;
        // the row being read, and the place in its text
        int i, p, depth;
        string s = "";

        public TalkReader(string text, TalkNames names)
        {
            this.names = names;
            source = text.TrimStart('\uFEFF').Replace("\r", "").Split('\n');
            for (int n = 0; n < source.Length; n++)
            {
                string l = source[n].TrimEnd(' ', '\t');
                int start = 0, indent = 0;
                for (; start < l.Length && l[start] is ' ' or '\t'; start++) indent = l[start] == '\t' ? (indent / 4 + 1) * 4 : indent + 1;
                if (start < l.Length && l[start] != '#') rows.Add(new Row(n + 1, indent, start, l));
            }
        }

        // ---- signs and words

        Mistake Bad(string message, int at = -1) => new(rows.Count == 0 ? 1 : rows[Math.Min(i, rows.Count - 1)].No, at < 0 ? p : at, message);
        string Rest => p < s.Length ? s[p..Math.Min(s.Length, p + 40)] : "the end of the line";
        void Begin(int row) { i = row; s = rows[row].Text; p = rows[row].Start; depth = 0; }
        void Blanks() { while (p < s.Length && s[p] is ' ' or '\t') p++; }
        static bool Letter(char ch) => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or >= '\x80';
        static bool Digit(char ch) => ch is >= '0' and <= '9';

        /// <summary>The word at this place, without taking it; null for none.</summary>
        string Peek()
        {
            Blanks();
            int q = p;
            if (q >= s.Length || !Letter(s[q])) return null;
            while (q < s.Length && (Letter(s[q]) || Digit(s[q]) || s[q] == '\'' || s[q] == '-' && q + 1 < s.Length && Letter(s[q + 1]))) q++;
            return s[p..q];
        }

        string Word(string what) { var w = Peek() ?? throw Bad($"{what} expected at \"{Rest}\""); p += w.Length; return w; }
        bool Take(string word) { if (Peek() != word) return false; p += word.Length; return true; }
        bool Sign(string sign) { Blanks(); if (string.CompareOrdinal(s, p, sign, 0, sign.Length) != 0) return false; p += sign.Length; return true; }

        void Remark()
        {
            Blanks();
            if (p >= s.Length || s[p] != '(') return;
            int end = s.IndexOf(')', p);
            if (end < 0) throw Bad("a remark that starts with ( has no )");
            p = end + 1;
        }

        public static bool Number(string t, out int v)
        {
            bool minus = t.StartsWith('-');
            string d = minus ? t[1..] : t;
            v = 0;
            if (d.Length == 0 || !Digit(d[0])) return false;
            bool ok = !minus && (d.StartsWith("0x", StringComparison.Ordinal) || d.StartsWith("0X", StringComparison.Ordinal)) ? long.TryParse(d[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long n)
                : long.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out n);
            v = unchecked((int)(minus ? -n : n));
            return ok;
        }

        bool PlainNumber(out int v)
        {
            Blanks();
            int q = p;
            v = 0;
            if (q < s.Length && s[q] == '-') q++;
            if (q >= s.Length || !Digit(s[q])) return false;
            while (q < s.Length && (Digit(s[q]) || Letter(s[q]))) q++;
            if (!Number(s[p..q], out v)) return false;
            p = q;
            Remark();
            return true;
        }

        bool TryNumber(string kind, out int v)
        {
            int at = p;
            if (PlainNumber(out v)) { }
            else
            {
                if (Peek() is not string w || !names.Find(kind, w, out v)) return false;
                p += w.Length;
                Remark();
            }
            if (kind == "flag" && v is < 0 or > TalkFile.LastFlag) throw Bad($"Flags go from 0 to {TalkFile.LastFlag}.", at);
            if (kind == "item" && v is < 0 or > 65535) throw Bad("Items go from 0 to 65535.", at);
            return true;
        }

        int Num(string kind, string what) => TryNumber(kind, out int v) ? v : throw Bad($"{what} expected at \"{Rest}\"");

        int StepNo()
        {
            int at = p;
            if (PlainNumber(out int v))
                return steps.Contains(v) || v is 0 or 255 || other ? v : throw Bad($"There is no step {v} in this file.", at);
            if (Peek() is string w && stepNames.TryGetValue(w, out v)) { p += w.Length; return v; }
            throw Bad($"The number or name of a step expected at \"{Rest}\"");
        }

        int Arrow(string before = null)
        {
            if (before != null && !Take(before)) throw Bad($"{before} -> expected at \"{Rest}\"");
            if (!Sign("->")) throw Bad($"-> and the number of a step expected at \"{Rest}\"");
            return StepNo();
        }

        string Person()
        {
            var w = Peek();
            if (w == null || w is not ("Avatar" or "speaker") && c.Persons.All(x => x.Name != w)) return null;
            p += w.Length;
            return w;
        }

        string Text()
        {
            Blanks();
            if (p >= s.Length || s[p] != '"') throw Bad($"A text in \"...\" expected at \"{Rest}\"");
            int at = p;
            var b = new StringBuilder();
            for (p++; ; p++)
            {
                if (p >= s.Length) throw Bad("The text has no \" at its end.", at);
                if (s[p] == '"') break;
                if (s[p] != '\\') { b.Append(s[p]); continue; }
                p++;
                b.Append(p < s.Length ? s[p] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '"' => '"', '\\' => '\\', _ => throw Bad("Unknown sign after \\: use \\\" \\\\ \\n \\r or \\t.") } : throw Bad("The text has no \" at its end.", at));
            }
            p++;
            if (b.ToString().Any(ch => !TalkLetters.Known(ch)))
                c.Problems.Add(new TalkProblem(rows[i].No, at, "The text has a letter the game cannot show; it becomes \"?\".", true));
            return b.ToString();
        }

        (string Key, string Shown) Texts() { var key = Text(); return (key, Sign("=>") ? Text() : null); }
        void LineEnd() { Blanks(); if (p < s.Length && s[p] != '#') throw Bad($"Not understood: \"{Rest}\""); }

        // ---- conditions and numbers

        bool Fits(string words, List<TalkValue> values)
        {
            int start = p;
            values.Clear();
            foreach (var w in words.Split(' '))
            {
                if (!TalkWords.IsPlace(w)) { if (Take(w)) continue; p = start; return false; }
                if (w is "P" or "Q")
                {
                    if (Person() is not string who) { p = start; return false; }
                    values.Add(new TalkPerson(who));
                }
                else if (TryNumber(w switch { "F" => "flag", "I" => "item", "G" => "gesture", _ => "number" }, out int v)) values.Add(new TalkNumber(v));
                else if (Peek() is string name && lets.Contains(name)) { p += name.Length; values.Add(new TalkName(name)); }
                else { p = start; return false; }
            }
            return true;
        }

        /// <summary>The longest of the phrases that fits here.</summary>
        (string Words, List<TalkValue> Values)? Phrase(string[] phrases)
        {
            int start = p, end = -1;
            string best = null;
            List<TalkValue> kept = null;
            Mistake range = null;
            foreach (var w in phrases)
            {
                p = start;
                var values = new List<TalkValue>();
                try { if (!Fits(w, values) || p <= end) continue; }
                catch (Mistake m) { range = m; continue; }
                (best, kept, end) = (w, values, p);
            }
            if (range != null && best == null) throw range;
            p = best != null ? end : start;
            return best != null ? (best, kept) : null;
        }

        TalkValue Primary()
        {
            if (++depth > 60) throw Bad("Too many brackets.");
            TalkValue x;
            if (Sign("("))
            {
                x = Expression();
                if (!Sign(")")) throw Bad($") expected at \"{Rest}\"");
            }
            else if (Take("not")) x = new TalkNot(Primary());
            else if (PlainNumber(out int v)) x = new TalkNumber(v);
            else if (Take("chance"))
            {
                int of = Num("number", "A number");
                if (!Take("in")) throw Bad("Write it as: chance 1 in 3");
                int all = Num("number", "A number");
                if (all < 1) throw Bad("The second number of chance must be at least 1.");
                x = new TalkChance(of, all);
            }
            else if (Take("step")) x = new TalkStepNumber();
            else if (Phrase(TalkWords.Asked) is { } f) x = new TalkAsked(f.Words, f.Values);
            else if (Peek() is string w && lets.Contains(w)) { p += w.Length; x = new TalkName(w); }
            else if (Peek() is string n && names.Find("number", n, out v)) { p += n.Length; x = new TalkNumber(v); }
            else throw Bad($"Condition or number not understood: \"{Rest}\"");
            depth--;
            return x;
        }

        TalkValue Product() { var x = Primary(); while (true) if (Sign("*")) x = new TalkPair("*", x, Primary()); else if (Sign("/")) x = new TalkPair("/", x, Primary()); else return x; }

        TalkValue Sum()
        {
            var x = Product();
            while (true)
            {
                if (Sign("+")) { x = new TalkPair("+", x, Product()); continue; }
                Blanks();
                if (p >= s.Length || s[p] != '-' || p + 1 < s.Length && s[p + 1] == '>') return x;
                p++;
                x = new TalkPair("-", x, Product());
            }
        }

        TalkValue Comparison()
        {
            var x = Sum();
            Blanks();
            if (string.CompareOrdinal(s, p, "=>", 0, 2) == 0) return x;
            foreach (var o in new[] { "!=", "<=", ">=", "<", ">", "=" }) if (Sign(o)) return new TalkPair(o, x, Sum());
            return x;
        }

        TalkValue Both() { var x = Comparison(); while (Take("and")) x = new TalkPair("and", x, Comparison()); return x; }
        TalkValue Expression() { var x = Both(); while (Take("or")) x = new TalkPair("or", x, Both()); return x; }

        // ---- lines

        void Gesture(bool wait, bool first)
        {
            while (Sign("["))
            {
                if (first && Take("first")) Num("gesture", "The number or name of a gesture");
                else { Num("gesture", "The number or name of a gesture"); if (wait) TryNumber("number", out _); }
                if (!Sign("]")) throw Bad($"] expected at \"{Rest}\"");
            }
        }

        /// <summary>The lines indented under this one.</summary>
        List<TalkLine> Inner()
        {
            LineEnd();
            int own = rows[i].Indent, row = i;
            if (i + 1 >= rows.Count || rows[i + 1].Indent <= own) throw Bad("The lines that belong to this one must follow, indented.", rows[i].Start);
            i++;
            var body = Block(rows[i].Indent, own);
            if (body.Count == 0 && i == row) i++;
            return body;
        }

        /// <summary>After a mistake: past the line and all that is indented under it.</summary>
        void Skip(int row)
        {
            i = Math.Max(i, row);
            int own = rows[row].Indent;
            i = row + 1;
            while (i < rows.Count && rows[i].Indent > own) i++;
        }

        List<TalkLine> Block(int indent, int outer)
        {
            var list = new List<TalkLine>();
            while (i < rows.Count && rows[i].Indent > outer)
            {
                int row = i;
                try
                {
                    Begin(i);
                    if (rows[i].Indent != indent) throw Bad("This line is not indented like the ones before.");
                    if (Peek() == "else") throw Bad("else without if.");
                    list.Add(Statement());
                }
                catch (Mistake m)
                {
                    c.Problems.Add(new TalkProblem(m.Line, m.Column, m.Message));
                    broken = true;
                    Skip(row);
                    // the rest of an if whose condition is wrong
                    while (i < rows.Count && rows[i].Indent == rows[row].Indent && rows[i].Text[rows[i].Start..].StartsWith("else", StringComparison.Ordinal) && rows[row].Text[rows[row].Start..].StartsWith("if", StringComparison.Ordinal)) Skip(i);
                }
            }
            return list;
        }
        bool broken;        // the step has a mistake: whether it ends cannot be told

        TalkLine Done(TalkLine x) { LineEnd(); i++; return x; }

        TalkLine Statement()
        {
            int row = i, line = rows[i].No, own = rows[i].Indent;
            if (Take("if"))
            {
                var condition = Expression();
                var then = Inner();
                List<TalkLine> otherwise = null;
                if (i < rows.Count && rows[i].Indent == own)
                {
                    int at = i;
                    Begin(i);
                    if (Take("else"))
                    {
                        if (Peek() == "if") otherwise = new List<TalkLine> { Statement() };
                        else otherwise = Inner();
                    }
                    else i = at;
                }
                return new TalkIf(line, condition, then, otherwise);
            }
            if (Peek() is "random" or "select")
            {
                bool random = Take("random");
                if (!random) Take("select");
                var value = random ? null : Expression();
                LineEnd();
                if (i + 1 >= rows.Count || rows[i + 1].Indent <= own) throw Bad(random ? "Options must follow, indented." : "Cases must follow, indented.", rows[i].Start);
                i++;
                int indent = rows[i].Indent;
                var options = new List<(int, List<TalkLine>)>();
                var cases = new List<(List<int>, List<TalkLine>)>();
                while (i < rows.Count && rows[i].Indent > own)
                {
                    Begin(i);
                    if (rows[i].Indent != indent) throw Bad("This line is not indented like the ones before.");
                    if (random)
                    {
                        if (!Take("option")) throw Bad("option expected.");
                        int weight = Take("weight") ? Num("number", "The weight") : 1;
                        if (weight < 1) throw Bad("The weight must be at least 1.");
                        options.Add((weight, Inner()));
                    }
                    else
                    {
                        List<int> numbers = null;
                        if (!Take("other"))
                        {
                            if (!Take("case")) throw Bad("case or other expected.");
                            numbers = new List<int>();
                            do numbers.Add(Num("number", "A number")); while (Sign(","));
                        }
                        cases.Add((numbers, Inner()));
                    }
                }
                return random ? new TalkRandom(line, options) : new TalkSelect(line, value, cases);
            }
            if (Take("end")) return Done(new TalkGo(line, 0));
            if (Take("go")) return Done(new TalkGo(line, StepNo()));
            if (Take("next")) return Done(new TalkNext(line, StepNo()));
            if (Take("same")) return Take("as") && Take("step") ? Done(new TalkSame(line, StepNo())) : throw Bad("Write it as: same as step 5");
            if (Take("ask")) return Done(new TalkAsk(line, true));
            if (Take("wait")) return Done(new TalkWait(line));
            if (Take("quit")) return Done(new TalkQuit(line));
            if (Take("nothing")) return Done(new TalkNothing(line));
            if (Take("show")) return Take("replies") ? Done(new TalkAsk(line, false)) : throw Bad("Write it as: show replies");
            if (Peek() is "reply" or "more")
            {
                if (Take("more") && Peek() != "reply") throw Bad("Write it as: more reply");
                Take("reply");
                Gesture(false, false);
                Sign(":");
                var t = Texts();
                return Done(new TalkReply(line, t.Key, t.Shown, Arrow()));
            }
            if (Take("question"))
            {
                var who = Person() ?? throw Bad($"A person expected at \"{Rest}\"");
                Sign(":");
                var t = Texts();
                return Done(new TalkQuestion(line, who, t.Key, t.Shown));
            }
            if (Take("journal"))
            {
                int flag = Take("once") ? Num("flag", "The number of a flag") : -1;
                Take("dated");
                Sign(":");
                var t = Texts();
                if (t.Shown != null) c.Problems.Add(new TalkProblem(line, 0, "The journal shows the first text, not the new words. Change the first text itself: a journal entry has no voice.", true));
                return Done(new TalkJournal(line, flag, t.Key, t.Shown));
            }
            if (Take("input"))
            {
                bool gate = Take("moongate");
                var who = Person() ?? throw Bad($"A person expected at \"{Rest}\"");
                Sign(":");
                var t = Texts();
                var ways = new List<(string, int)>();
                if (gate)
                {
                    ways.Add(("types an unknown word", Arrow("unknown")));
                    ways.Add(("types the word of a closed moongate", Arrow("closed")));
                    ways.Add(("types the word of an open moongate", Arrow("open")));
                    if (!Take("longest")) throw Bad($"longest expected at \"{Rest}\"");
                    Num("number", "A number");
                }
                else
                {
                    if (!Take("answer")) throw Bad($"answer \"...\" expected at \"{Rest}\"");
                    var a = Texts();
                    ways.Add(($"types \"{a.Shown ?? a.Key}\"", Arrow()));
                    ways.Add(("types something else", Arrow("wrong")));
                    if (Take("longest") && Num("number", "A number") is < 1 or > 255) throw Bad("longest goes from 1 to 255.");
                }
                return Done(new TalkInput(line, who, t.Key, t.Shown, ways));
            }
            if (Take("let"))
            {
                int at = p;
                var name = Word("A name");
                if (name.Length > 23) throw Bad("The name is too long.", at);
                if (!Sign("=")) throw Bad("= expected.");
                var value = Expression();
                if (!lets.Contains(name))
                {
                    if (lets.Count == TalkFile.MostNames) throw Bad($"A file can have {TalkFile.MostNames} names with let.");
                    lets.Add(name);
                }
                return Done(new TalkLet(line, name, value));
            }
            if (Phrase(TalkWords.Actions) is { } act)
            {
                string text = s[rows[row].Start..p];
                return Done(new TalkDo(line, act.Words, act.Values, text));
            }
            if (Person() is string speaker)
            {
                bool aside = Take("aside");
                Take("everywhere");
                Gesture(true, true);
                if (!Sign(":")) throw Bad($": and a text expected at \"{Rest}\"");
                var t = Texts();
                return Done(new TalkSay(line, speaker, aside, t.Key, t.Shown));
            }
            throw Bad(Peek() is string w && s.IndexOf(':', p) > 0 ? $"\"{w}\" is no person of this file: add a line \"person {w} = NUMBER\" at the top." : $"Not understood: \"{Rest}\"");
        }

        // ---- the file

        public TalkFile Read()
        {
            void Try(Action a) { try { a(); } catch (Mistake m) { c.Problems.Add(new TalkProblem(m.Line, m.Column, m.Message)); } }
            bool program = false;
            // first the persons and the numbers of the steps, so the text may use them before
            for (int row = 0; row < rows.Count; row++)
            {
                if (rows[row].Indent > 0) continue;
                Begin(row);
                Try(() =>
                {
                    if (Take("name"))
                    {
                        if (Peek() is not ("flag" or "item" or "gesture" or "number")) throw Bad("Write it as: name flag WORD = 5 (or item, gesture, number)");
                        Word("");
                        Word("A name");
                        if (!Sign("=")) throw Bad("= expected.");
                        Num("number", "A number");
                        LineEnd();
                    }
                    else if (Take("conversation"))
                    {
                        if (c.Name != null) throw Bad("A file holds only one conversation.");
                        c.Name = Word("The name of the conversation");
                        LineEnd();
                    }
                    else if (Take("program"))
                    {
                        Blanks();
                        int q = p;
                        while (q < s.Length && Uri.IsHexDigit(s[q])) q++;
                        uint.TryParse(s[p..q], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c.Program);
                        program = true;
                        if (c.Program == 0) throw Bad("The address of a conversation expected.");
                        p = q;
                        LineEnd();
                    }
                    else if (Take("person"))
                    {
                        if (c.Persons.Count == TalkFile.MostPersons) throw Bad($"A file can have {TalkFile.MostPersons} persons.");
                        var name = Word("The name of the person");
                        if (!Sign("=")) throw Bad("= expected.");
                        int at = p, n = Num("number", "The number of the person");
                        if (n is < 0 or > TalkFile.LastPerson) throw Bad($"Persons have numbers from 0 to {TalkFile.LastPerson}.", at);
                        c.Persons.Add((name, n));
                        LineEnd();
                    }
                    else if (Take("step"))
                    {
                        if (Take("other")) { if (other) throw Bad("step other is there twice."); other = true; return; }
                        int first = -1;
                        do
                        {
                            int at = p, n = Num("number", "The number of the step");
                            if (!steps.Add(n)) throw Bad($"Step {n} is there twice.", at);
                            if (first < 0) first = n;
                            last = n;
                        } while (Sign(","));
                        if (Peek() is string w) { p += w.Length; stepNames.TryAdd(w, last); }
                        LineEnd();
                    }
                    else if (!Take("before")) throw Bad(row > 0 && steps.Count > 0 || Peek() is "set" or "if" or "reply" or "ask" or "end" or "go" or "journal" ? "This line belongs to no step: indent it under one." : $"Not understood: \"{Rest}\"");
                });
            }
            c.NamesOnly = c.Name == null && steps.Count == 0;
            if (c.NamesOnly) return c;
            if (!program) c.Problems.Add(new TalkProblem(rows[0].No, 0, "The line \"program ADDRESS\" is missing. Start from an original conversation, which has it."));

            for (i = 0; i < rows.Count;)
            {
                int row = i;
                Begin(i);
                if (rows[i].Indent > 0) { c.Problems.Add(new TalkProblem(rows[i].No, p, "This line belongs to no step.")); while (i < rows.Count && rows[i].Indent > 0) i++; continue; }
                if (Peek() is not ("step" or "before")) { i++; continue; }
                broken = false;
                TalkPart step = null;
                List<TalkLine> body = null;
                try
                {
                    if (Take("before"))
                    {
                        if (c.Before != null) throw Bad("before is there twice.");
                        c.Before = body = Inner();
                    }
                    else
                    {
                        Take("step");
                        step = new TalkPart { Line = rows[row].No, Other = Take("other") };
                        if (!step.Other) { do if (TryNumber("number", out int n)) step.Numbers.Add(n); while (Sign(",")); if (Peek() is string w) { p += w.Length; step.Name = w; } }
                        c.Steps.Add(step);
                        step.Body = body = Inner();
                    }
                }
                catch (Mistake m)
                {
                    if (!c.Problems.Any(x => x.Line == m.Line)) c.Problems.Add(new TalkProblem(m.Line, m.Column, m.Message));
                    broken = true;
                    Skip(row);
                }
                if (step != null)
                {
                    step.LastLine = rows[i - 1].No;
                    if (!broken && !TalkFile.Ends(body)) c.Problems.Add(new TalkProblem(step.Line, 0, "This step does not end on every way: write go, end, ask, wait or quit as its last line."));
                }
                if (body != null) SameReplies(body);
            }
            foreach (var st in c.Steps.Where(x => !x.Other))
            {
                var at = st;
                for (int n = 0; at?.Body.FirstOrDefault() is TalkSame same; n++)
                {
                    if (n > c.Steps.Count) { c.Problems.Add(new TalkProblem(st.Line, 0, "The step is only \"same as\" itself.")); break; }
                    at = c.Step(same.Step);
                }
            }
            MenuSizes();
            c.Problems.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
            return c;
        }
        int last;

        /// <summary>
        /// The replies of a menu go into two tables of 32 without a check; one more overwrites what the next step deletes, which
        /// crashes. They wait until a menu is shown, so those given before a "go" count in the next step too. Certain: a mistake.
        /// Only on some way through the conditions, which may exclude each other: a warning.
        /// </summary>
        void MenuSizes()
        {
            const int over = TalkFile.MostReplies + 1;
            var waiting = c.Steps.ToDictionary(s => s, s => 0);
            var told = new Dictionary<int, bool>();
            // the fewest and the most replies that wait after these lines; null: no way comes out at their end
            (int Low, int High)? Through(List<TalkLine> body, int low, int high, Action<int, int> goes, bool tell)
            {
                foreach (var x in body)
                {
                    switch (x)
                    {
                        case TalkReply:
                            low++;
                            high = Math.Min(high + 1, over);
                            if (tell && high == over) { bool sure = low >= over; if (!told.TryGetValue(x.Line, out bool was) || sure && !was) told[x.Line] = sure; }
                            break;
                        case TalkAsk a: if (a.Waits) return null; low = high = 0; break;
                        case TalkGo g: goes(g.Step, high); return null;
                        case TalkSame s: goes(s.Step, high); return null;
                        case TalkWait or TalkQuit: return null;
                        case TalkIf or TalkRandom or TalkSelect:
                            var ways = TalkFile.Blocks(x).Select(b => Through(b, low, high, goes, tell)).ToList();
                            if (x is TalkIf { Else: null } || x is TalkSelect sel && sel.Cases.All(k => k.Numbers != null)) ways.Add((low, high));
                            var open = ways.Where(w => w != null).Select(w => w.Value).ToList();
                            if (open.Count == 0) return null;
                            low = open.Min(w => w.Low);
                            high = open.Max(w => w.High);
                            break;
                    }
                }
                return (low, high);
            }
            var todo = new Queue<TalkPart>(c.Steps);
            while (todo.Count > 0)
            {
                var step = todo.Dequeue();
                Through(step.Body, 0, waiting[step], (n, high) =>
                {
                    if (n == 0 || c.Step(n) is not TalkPart to || waiting[to] >= high) return;
                    waiting[to] = high;
                    todo.Enqueue(to);
                }, false);
            }
            foreach (var step in c.Steps) Through(step.Body, 0, waiting[step], (_, _) => { }, true);
            if (told.Count == 0) return;
            var first = told.Where(t => t.Value).DefaultIfEmpty(told.OrderBy(t => t.Key).First()).OrderBy(t => t.Key).First();
            c.Problems.Add(new TalkProblem(first.Key, 0, first.Value
                ? $"A menu can hold {TalkFile.MostReplies} replies; the game crashes with more."
                : $"This can become a menu of more than {TalkFile.MostReplies} replies, with which the game crashes, unless the conditions exclude each other.", !first.Value));
        }

        /// <summary>The game finds the chosen reply by its text, the last one given first: two alike in one menu lead where the later one does.</summary>
        void SameReplies(List<TalkLine> body)
        {
            var seen = new Dictionary<string, TalkReply>();
            foreach (var x in body)
            {
                if (x is TalkAsk) seen.Clear();
                if (x is TalkReply r)
                {
                    if (seen.TryGetValue(r.Shown ?? r.Key, out var earlier) && earlier.Step != r.Step)
                        c.Problems.Add(new TalkProblem(earlier.Line, 0, $"The reply in line {r.Line} has the same text, so this one leads where that one does.", true));
                    seen[r.Shown ?? r.Key] = r;
                }
                foreach (var b in TalkFile.Blocks(x)) SameReplies(b);
            }
        }
    }

    static class TalkLetters
    {
        const string High = "\u20AC\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u017D\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u017E\u0178";
        /// <summary>Has Windows-1252 this letter?</summary>
        public static bool Known(char ch) => ch < 0x80 || ch is >= '\xA0' and <= '\xFF' || High.Contains(ch);
    }
}
