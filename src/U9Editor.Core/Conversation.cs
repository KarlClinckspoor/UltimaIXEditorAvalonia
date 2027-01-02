using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace U9Editor.Core
{
    // What a conversation of the Linux port consists of. Line: the line of the file, from 1.
    public abstract record TalkLine(int Line);
    /// <summary>Someone says something. Shown: other words for the text (after =>), or null.</summary>
    public sealed record TalkSay(int Line, string Person, bool Aside, string Key, string Shown) : TalkLine(Line);
    public sealed record TalkReply(int Line, string Key, string Shown, int Step) : TalkLine(Line);
    public sealed record TalkQuestion(int Line, string Person, string Key, string Shown) : TalkLine(Line);
    /// <summary>A journal entry; Flag: written only when it is not set, which sets it (-1: always).</summary>
    public sealed record TalkJournal(int Line, int Flag, string Key, string Shown) : TalkLine(Line);
    /// <summary>The player types an answer; Ways: what may come of it, and the step it leads to.</summary>
    public sealed record TalkInput(int Line, string Person, string Key, string Shown, IReadOnlyList<(string What, int Step)> Ways) : TalkLine(Line);
    /// <summary>ask, or show replies (which goes on at once).</summary>
    public sealed record TalkAsk(int Line, bool Waits) : TalkLine(Line);
    public sealed record TalkWait(int Line) : TalkLine(Line);
    public sealed record TalkQuit(int Line) : TalkLine(Line);
    /// <summary>go N; 0: end.</summary>
    public sealed record TalkGo(int Line, int Step) : TalkLine(Line);
    public sealed record TalkNext(int Line, int Step) : TalkLine(Line);
    public sealed record TalkSame(int Line, int Step) : TalkLine(Line);
    public sealed record TalkNothing(int Line) : TalkLine(Line);
    public sealed record TalkIf(int Line, TalkValue Condition, List<TalkLine> Then, List<TalkLine> Else) : TalkLine(Line);
    /// <summary>select; Numbers null: other.</summary>
    public sealed record TalkSelect(int Line, TalkValue Value, List<(List<int> Numbers, List<TalkLine> Body)> Cases) : TalkLine(Line);
    public sealed record TalkRandom(int Line, List<(int Weight, List<TalkLine> Body)> Options) : TalkLine(Line);
    public sealed record TalkLet(int Line, string Name, TalkValue Value) : TalkLine(Line);
    /// <summary>One of the actions: its words, with a capital for each value.</summary>
    public sealed record TalkDo(int Line, string Words, IReadOnlyList<TalkValue> Values, string Text) : TalkLine(Line);

    public abstract record TalkValue;
    public sealed record TalkNumber(int Value) : TalkValue;
    public sealed record TalkName(string Name) : TalkValue;
    public sealed record TalkPerson(string Name) : TalkValue;
    public sealed record TalkStepNumber : TalkValue;
    public sealed record TalkChance(int Of, int In) : TalkValue;
    public sealed record TalkNot(TalkValue A) : TalkValue;
    public sealed record TalkPair(string Sign, TalkValue A, TalkValue B) : TalkValue;
    /// <summary>Something asked of the game: its words, with a capital for each value.</summary>
    public sealed record TalkAsked(string Words, IReadOnlyList<TalkValue> Values) : TalkValue;

    public sealed record TalkProblem(int Line, int Column, string Message, bool Warning = false)
    {
        public override string ToString() => $"line {Line}: {Message}";
    }

    public sealed class TalkPart
    {
        public List<int> Numbers = new();
        public string Name;
        public int Line, LastLine;
        /// <summary>"step other": for every number the file does not have.</summary>
        public bool Other;
        public List<TalkLine> Body = new();
        public override string ToString() => Other ? "other" : string.Join(", ", Numbers) + (Name != null ? " " + Name : "");
    }

    /// <summary>
    /// A conversation as the Linux port reads it from mods/&lt;mod&gt;/dialogue/*.txt: numbered steps of lines, replies, conditions and
    /// actions. The port takes a file whole or not at all and stops at the first mistake; this reader goes on and tells them all.
    /// </summary>
    public sealed class TalkFile
    {
        public string Name;
        /// <summary>The address of the conversation it replaces.</summary>
        public uint Program;
        public readonly List<(string Name, int Number)> Persons = new();
        public readonly List<TalkPart> Steps = new();
        public List<TalkLine> Before;
        public readonly List<TalkProblem> Problems = new();
        /// <summary>The file has only names for numbers.</summary>
        public bool NamesOnly;
        public bool Usable => Problems.All(p => p.Warning);

        public const int LastFlag = 1023, LastPerson = 351, MostPersons = 24, MostNames = 16, MostReplies = 32;

        public TalkPart Step(int number) => Steps.FirstOrDefault(s => s.Numbers.Contains(number)) ?? Steps.FirstOrDefault(s => s.Other);

        public static TalkFile Read(string text, TalkNames names = null) => new TalkReader(text, names ?? new TalkNames()).Read();

        /// <summary>Every statement below these, also inside if, random and select.</summary>
        public static IEnumerable<TalkLine> All(IEnumerable<TalkLine> body)
        {
            foreach (var x in body ?? Enumerable.Empty<TalkLine>())
            {
                yield return x;
                foreach (var inner in Blocks(x)) foreach (var y in All(inner)) yield return y;
            }
        }

        internal static IEnumerable<List<TalkLine>> Blocks(TalkLine x) => x switch
        {
            TalkIf i => i.Else == null ? new[] { i.Then } : new[] { i.Then, i.Else },
            TalkSelect s => s.Cases.Select(c => c.Body),
            TalkRandom r => r.Options.Select(o => o.Body),
            _ => Array.Empty<List<TalkLine>>(),
        };

        public IEnumerable<TalkLine> AllLines() => All(Before).Concat(Steps.SelectMany(s => All(s.Body)));

        /// <summary>The steps a step may lead to.</summary>
        public static IEnumerable<int> Leads(IEnumerable<TalkLine> body) => All(body).SelectMany(x => x switch
        {
            TalkReply r => new[] { r.Step },
            TalkGo g => new[] { g.Step },
            TalkNext n => new[] { n.Step },
            TalkSame s => new[] { s.Step },
            TalkInput i => i.Ways.Select(w => w.Step),
            _ => Enumerable.Empty<int>(),
        }).Where(n => n != 0 && n != 255).Distinct();

        /// <summary>The words that are the key of a voice and a translation, by line.</summary>
        public IEnumerable<(int Line, string Key)> Keys() => AllLines().Select(x => x switch
        {
            TalkSay s => (s.Line, s.Key),
            TalkReply r => (r.Line, r.Key),
            TalkQuestion q => (q.Line, q.Key),
            TalkInput i => (i.Line, i.Key),
            _ => (0, null),
        }).Where(k => k.Item2 != null);

        /// <summary>What the conversation asks the game, each once, in the words of the file.</summary>
        public List<TalkFact> Facts()
        {
            var list = new List<TalkFact>();
            void Look(TalkValue v)
            {
                switch (v)
                {
                    case TalkNot n: Look(n.A); break;
                    case TalkPair p: Look(p.A); Look(p.B); break;
                    case TalkAsked a when a.Values.All(x => x is not TalkName):
                        var f = TalkFact.Of(a, _ => 0);
                        if (list.All(x => x.Key != f.Key)) list.Add(f);
                        break;
                }
            }
            foreach (var x in AllLines())
                switch (x)
                {
                    case TalkIf i: Look(i.Condition); break;
                    case TalkSelect s: Look(s.Value); break;
                    case TalkLet l: Look(l.Value); break;
                    case TalkJournal { Flag: >= 0 } j: Look(new TalkAsked("flag F", new[] { new TalkNumber(j.Flag) })); break;
                }
            return list;
        }

        /// <summary>Does the block end the step on every way through it?</summary>
        public static bool Ends(IEnumerable<TalkLine> body) => body.Any(x => x switch
        {
            TalkGo or TalkWait or TalkQuit or TalkSame => true,
            TalkAsk a => a.Waits,
            TalkIf i => i.Else != null && Ends(i.Then) && Ends(i.Else),
            TalkRandom r => r.Options.Count > 0 && r.Options.All(o => Ends(o.Body)),
            TalkSelect s => s.Cases.Any(c => c.Numbers == null) && s.Cases.All(c => Ends(c.Body)),
            _ => false,
        });
    }

    /// <summary>One thing the game knows: its words with the values in them, and whether it is a number or yes and no.</summary>
    public sealed record TalkFact(string Key, bool YesNo, int Flag)
    {
        public static TalkFact Of(TalkAsked a, Func<TalkName, int> value)
        {
            int i = 0;
            var words = a.Words.Split(' ').Select(w => TalkWords.IsPlace(w) ? a.Values[i++] switch
            {
                TalkPerson p => p.Name,
                TalkNumber n => n.Value.ToString(CultureInfo.InvariantCulture),
                TalkName v => value(v).ToString(CultureInfo.InvariantCulture),
                _ => "?",
            } : w);
            string key = string.Join(" ", words);
            int flag = a.Words is "flag F" or "value of flag F" && int.TryParse(key.Split(' ')[^1], out int f) ? f : -1;
            // both ways to ask read the same flag
            return new TalkFact(flag >= 0 ? "flag " + flag : key, a.Words is not "value of flag F" && TalkWords.YesNo.Contains(a.Words), flag);
        }
    }

    /// <summary>Names for numbers: "name flag CART_FOUND = 700" in any file of a dialogue folder.</summary>
    public sealed class TalkNames
    {
        readonly Dictionary<(string Kind, string Word), int> names = new();
        public void Add(string kind, string word, int value) => names[(kind, word)] = value;

        /// <summary>These names, and those that texts give which are not in the files yet.</summary>
        public TalkNames With(IEnumerable<string> texts)
        {
            var all = new TalkNames();
            foreach (var ((kind, word), value) in names) all.Add(kind, word, value);
            foreach (string t in texts) all.AddFrom(t);
            return all;
        }
        public bool Find(string kind, string word, out int value) => names.TryGetValue((kind, word), out value) || kind == "gesture" && TalkWords.Gestures.TryGetValue(word, out value);
        public string Of(string kind, int value) => names.FirstOrDefault(n => n.Key.Kind == kind && n.Value == value).Key.Word;

        /// <summary>Takes the names out of a file's text; lines it does not understand are left to <see cref="TalkFile.Read"/>.</summary>
        public void AddFrom(string text)
        {
            foreach (var l in text.Split('\n'))
            {
                var p = l.Split('#')[0].Replace("=", " = ").Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 5 && p[0] == "name" && p[3] == "=" && p[1] is "flag" or "item" or "gesture" or "number" && TalkReader.Number(p[4], out int v)) Add(p[1], p[2], v);
            }
        }
    }

    /// <summary>The words of the format: what can be asked, what can be done, and the gestures.</summary>
    public static class TalkWords
    {
        /// <summary>P, Q: a person; F: flag; I: item; G: gesture; N, M, K: a number.</summary>
        public static bool IsPlace(string word) => word.Length == 1 && word[0] is >= 'A' and <= 'Z';

        public static readonly HashSet<string> YesNo = new()
        {
            "flag F", "P has item I", "P has item I quality K", "P in region N", "this is region N", "something to sell for list N", "journal carried",
            "Avatar wounded", "Avatar on moving ground", "P dead", "object of P has all bits N", "interface there", "interface part N on", "questions of the Gypsy",
        };

        public static readonly string[] Asked = YesNo.Concat(new[]
        {
            "P amount of item I", "hour", "random N", "P dexterity", "one-handed skill", "two-handed skill", "staff skill", "ranged skill",
            "P strength points", "P dexterity points", "P intelligence points", "P mana", "value of flag F", "variant of speaker", "tries before",
        }).ToArray();

        public static readonly string[] Actions =
        {
            "set flag F", "clear flag F", "set value of flag F to N", "run trigger N of P", "gesture P G", "gesture P G after M",
            "give P item I quality K", "give P item I quality K quietly", "take from P item I", "take from P item I quality K",
            "give P amount N of item I", "take from P amount N of item I", "give P book I text N", "give P book I quality K text N",
            "fight P against Q", "fight against P", "begin waiting fight of P", "open buying list N", "open selling list N",
            "heal P by N", "teach P spell N", "change mana of P for good by N", "raise largest health of P by N", "raise largest mana of P by N",
            "raise strength of P by N", "raise dexterity of P by N", "raise intelligence of P by N",
            "raise unarmed skill", "raise one-handed skill", "raise two-handed skill", "raise staff skill", "raise ranged skill",
            "begin silently", "finish shrine flight", "special function N M", "enable map", "shuffle the virtues",
            "camera beside the speakers", "camera held", "camera stays after the talk", "leave the camera move alone after the talk", "talk mode is on",
            "do not wait for the camera move", "camera distance N", "shot kind N", "shot turn N", "shot tilt N", "shot pan N", "shot distance N",
            "shot zoom N to M", "last line stays N seconds", "shot without bits N", "mark object of P with bits N", "run script N of speaker",
            "release camera flight", "stop camera flight", "spirit of speaker goes back to item N with link M", "give interface back", "clear lines",
            "P leaves the talk", "mana ritual of speaker",
        };

        public static readonly IReadOnlyDictionary<string, int> Gestures = Parse(
            "accuse 0 admonish 1 anger 2 anger_a 3 anger_b 4 apology 5 boast 9 bobhead 10 bow 11 bow_a 12 bow_b 13 cheer 14 chant 15 conspire 16 cough 17 cringe 23 cry 24 " +
            "divination 25 excited 26 flirt 27 giggle 28 greet 29 greet_a 30 greet_b 31 gusto 32 herald 33 insist 37 insist_a 38 insist_b 39 insist_c 40 introduce 41 laugh 42 " +
            "laugh_a 43 laugh_b 44 lecture 45 listen 46 negate 53 negate_a 54 negate_b 55 negate_c 56 nod 57 nod_a 58 nod_b 59 nod_c 60 large 61 medium 62 small 63 plead 64 " +
            "pleased 65 pleased_a 66 pleased_b 67 point 70 pray 88 proffer 89 regret 90 relief 91 remember 92 rubhands 93 salute 94 salute_a 95 salute_b 96 sarcasm 97 shhh 98 " +
            "shiver 99 shrug 100 sigh 101 spit 103 squirm 104 sulk 105 sway 106 tapfoot 107 wave 109 wave_a 110 wave_b 111 worry 112 dragon_a 113 dragon_b 114 dragon_c 115 " +
            "fly 116 sit_back 117 sit_chant 118 sit_forward 119 sit_offer 120 sit_nod 121 sit_question 122 sit_negate 123 sit_greet 124 take 125 give 126");

        // by number (0x616E30); a word whose name others extend with _a, _b, _c has none of its own
        static readonly IReadOnlyDictionary<int, int> animations = Pairs(
            "0 258 1 259 3 260 4 261 5 262 9 263 10 264 12 266 13 265 14 268 15 267 16 270 17 271 23 273 24 274 25 275 26 276 27 277 28 278 30 279 31 280 " +
            "32 281 33 282 38 283 39 284 40 285 41 286 43 287 44 288 45 289 46 290 54 291 55 292 56 293 58 294 59 295 60 296 61 297 62 298 63 299 64 506 " +
            "66 302 67 301 70 303 88 340 89 304 90 305 91 306 92 307 93 308 95 309 96 310 97 311 98 312 99 313 100 314 101 315 103 317 104 318 105 319 " +
            "106 320 107 321 110 324 111 325 112 326 113 850 114 851 115 852 116 899 117 327 118 328 119 329 120 334 121 333 122 335 123 332 124 331 125 " +
            "555 126 579");

        static Dictionary<int, int> Pairs(string s)
        {
            var p = s.Split(' ').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            return Enumerable.Range(0, p.Length / 2).ToDictionary(i => p[2 * i], i => p[2 * i + 1]);
        }

        /// <summary>The animations (records of anim.flx) of a gesture word; several when the game picks one of them by chance.</summary>
        public static IReadOnlyList<int> AnimationsOf(string word)
        {
            if (!Gestures.TryGetValue(word, out int n)) return Array.Empty<int>();
            if (animations.TryGetValue(n, out int a)) return new[] { a };
            return new[] { "_a", "_b", "_c" }.Where(x => Gestures.ContainsKey(word + x)).Select(x => animations[Gestures[word + x]]).ToArray();
        }

        /// <summary>Who can make a gesture: a word for how the body is while it goes on.</summary>
        public static string PostureOf(string word) => word switch
        {
            "squirm" => "lying down",
            "fly" => "winged gargoyle",
            _ when word.StartsWith("sit_", StringComparison.Ordinal) => "sitting",
            _ when word.StartsWith("dragon_", StringComparison.Ordinal) => "dragon",
            _ => "standing",
        };

        static readonly System.Text.RegularExpressions.Regex said = new(@"^(?<who>\s*(?:reply|[^\s\[\]"":#][^\[\]"":#]*?))(?<acts>(?:\s*\[[^\]]*\])*)(?<rest>\s*:?\s*"".*)$");

        /// <summary>A line of a conversation or a reply with this gesture, in place of the last one it has; null for any other kind of line.</summary>
        public static string WithGesture(string line, string word)
        {
            var m = said.Match(line);
            if (!m.Success || m.Groups["who"].Value.TrimStart() is var who && (who == "reply") == m.Groups["rest"].Value.TrimStart().StartsWith(':') || who.StartsWith("journal", StringComparison.Ordinal)) return null;
            string acts = m.Groups["acts"].Value;
            int last = acts.LastIndexOf('[');
            // how long it waits stays
            var had = last < 0 ? Array.Empty<string>() : acts[(last + 1)..].TrimEnd(']', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string wait = had.Length > 1 && had[^1].All(char.IsAsciiDigit) ? " " + had[^1] : "", first = had.Length > 1 && had[0] == "first" ? "first " : "";
            return m.Groups["who"].Value + (last < 0 ? " " : acts[..last]) + $"[{first}{word}{wait}]" + m.Groups["rest"].Value;
        }

        static Dictionary<string, int> Parse(string s)
        {
            var p = s.Split(' ');
            return Enumerable.Range(0, p.Length / 2).ToDictionary(i => p[2 * i], i => int.Parse(p[2 * i + 1], CultureInfo.InvariantCulture));
        }
    }
}
