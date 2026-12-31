using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Combat;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>A creature that can fight others. Strength: from docs/mechanics/creature-strengths.md, average 1000; 0: not measured.</summary>
    public sealed record Fighter(int Type, string Name, int Strength, bool Dragon = false, string Note = null);

    /// <summary>Two sides of 1 to <see cref="CreatureFights.Most"/> creatures each, and how long they have.</summary>
    public sealed record CreatureFight(Fighter A, int CountA, Fighter B, int CountB, int Seconds)
    {
        public override string ToString() => $"{Side(A, CountA)} against {Side(B, CountB)}";
        static string Side(Fighter f, int n) => n == 1 ? f.Name : $"{n} × {f.Name}";
    }

    /// <summary>How a fight stands: creatures and health (0 to 1) left on each side. Winner 1 or 2; 0 with Over: undecided, or without Begun: a side never came.</summary>
    public readonly record struct FightState(bool Begun, int LeftA, int LeftB, double HealthA, double HealthB, bool Over, int Winner, double Seconds);

    /// <summary>
    /// Creatures fighting each other on an empty map while the Avatar looks on: a run of the game in the Linux port (see
    /// <see cref="PlayTest"/>), in a folder of its own. The creatures come out of monster generators, each side with a link
    /// number of its own, which makes enemies of them. The loader's script writes their health into the log.
    /// </summary>
    public static class CreatureFights
    {
        /// <summary>The most creatures on one side.</summary>
        public const int Most = 5;
        const int MapSize = 128, Half = MapSize / 2 * 128, Ground = 1024;
        /// <summary>Between the sides, and from the Avatar to them. Dragons attack only while the Avatar is within 0.8 of their notice range: 400 for the Red Dragon.</summary>
        const int Gap = 280, DragonGap = 520, TwoDragonsGap = 1100, Away = 420;
        /// <summary>The creature numbers of generators (u32 each, from 0), of which the script sets the first ones.</summary>
        const uint GeneratorTypes = 0x785BE4;
        /// <summary>The game gives new characters the last free records of 512.</summary>
        const int FirstSlot = 496, LastSlot = 511, NameWords = 8;
        /// <summary>Seconds from the first message loop: the first and last look at who is there.</summary>
        const double FirstLook = 3, LastNames = 9;
        const double SetNoon = 2.6;
        const string NpcTablePointer = "98F31C";
        internal const string WorldClock = "83D3B0";

        public static readonly IReadOnlyList<Fighter> All = new Fighter[]
        {
            new(130, "Slasher Demon", 1495), new(33, "Bloated Demon", 1472), new(184, "Demon", 1456), new(66, "Ghost", 1411),
            new(134, "Stone Demon", 1365), new(74, "Guard of Wrong", 1310), new(300, "Liche", 1275), new(47, "Hellhound", 1272),
            new(202, "Gazer", 1267), new(203, "Skeleton", 1258), new(34, "Goblin Captain", 1228), new(137, "Terfin Gargoyle Drone", 1216),
            new(45, "Creeper Plant", 1195), new(149, "Blue Dragon", 1132, true), new(326, "Dragon", 1126, true), new(195, "Phase Spider", 1106),
            new(220, "Gargoyle Drone", 1069), new(46, "Ice Hound", 1062), new(191, "Amy's Gazer", 1042), new(142, "Crusty", 1040),
            new(212, "Red Dragon", 1031, true), new(152, "Arctic Wolf", 981), new(15, "Pirate", 945), new(210, "Spirit", 940, Note: "drains mana only"),
            new(44, "Ninja", 937), new(242, "Giant Spider", 927), new(35, "Vampire Bat", 904), new(193, "Giant Bat", 893, Note: "hardly ever bites"),
            new(206, "Zombie", 888), new(192, "Goblin Grunt", 877), new(187, "Vulture", 872), new(198, "Wolf", 859),
            new(207, "Brute", 859), new(56, "Terfin Winged Gargoyle", 853, Note: "hardly ever hits"), new(196, "Skeleton Archer", 826), new(19, "Bandit", 822),
            new(50, "Robinhood", 817), new(194, "Giant Rat", 758), new(158, "Small Spider", 750), new(17, "Goblin Commander", 690, Note: "hardly ever hits"),
            new(16, "Winged Gargoyle", 671, Note: "hardly ever hits"), new(205, "Torsoid", 653, Note: "hardly ever hits"), new(204, "Leggy", 651, Note: "hardly ever hits"), new(288, "Thug", 634),
            new(76, "Mage", 594, Note: "hardly ever hits"), new(304, "Dog", 568, Note: "hardly ever bites"),
        };

        /// <summary>Why the two cannot fight, or null.</summary>
        public static string Problem(CreatureFight f)
        {
            if (f.A == null || f.B == null) return "Choose two creatures.";
            if (f.A.Type == f.B.Type) return "Choose two different creatures: the editor tells the sides apart by name.";
            if (f.CountA is < 1 or > Most || f.CountB is < 1 or > Most) return $"A side has 1 to {Most} creatures.";
            if (f.A.Dragon && f.CountA > 1 || f.B.Dragon && f.CountB > 1) return "Dragons need so much room that only one fits on a side.";
            return f.Seconds is < 10 or > 600 ? "A fight lasts 10 to 600 seconds." : null;
        }

        /// <summary>The folder of a run with the fight in it; start it as <see cref="PlayTest.StartInfo"/> says.</summary>
        public static string Prepare(string gameRoot, string playRoot, CreatureFight f, PlayOptions o)
        {
            if (Problem(f) is string problem) throw new InvalidOperationException(problem);
            if (o.With != PlayWith.LinuxPort) throw new InvalidOperationException("Creature fights run in the Linux port.");
            var generator = new ObjectTemplates(gameRoot).Find(ObjectFileKind.Nonfixed, Spawns.GeneratorType) ?? throw new InvalidDataException("No map of this game has a monster generator to copy.");
            var free = NewMap.FreeNumbers(gameRoot);
            if (free.Count == 0) throw new InvalidOperationException("Every map number is taken: there is none for the arena.");
            int map = free[^1];
            var at = new PlaySpot(map, Half, Half + Away, Ground);
            string folder = PlayTest.Prepare(gameRoot, playRoot, at, o);
            try
            {
                OwnStatic(folder);
                NewMap.Create(folder, new NewMapOptions(map, "Arena", MapSize) { Ground = Ground / 4 });
                PutGenerators(GamePaths.Find(folder, $"runtime/nonfixed.{map}"), generator, f);
                LeaveTheAvatarAlone(GamePaths.Find(folder, "runtime/NPC.FLX") ?? throw new InvalidDataException("The game has no runtime/NPC.FLX."));
                string exe = Path.Combine(folder, "u9.exe");
                var image = File.ReadAllBytes(exe);
                if (MoveBonesOutOfView(image)) File.WriteAllBytes(exe, image);
                File.WriteAllText(Path.Combine(folder, PlayTest.CallsName), Script(f, PlayTest.Calls(at, o)));
            }
            catch { Directory.Delete(folder, true); throw; }
            return folder;
        }

        /// <summary>The run's static/ is a link to the game's: a folder of links instead, so that the arena goes into the run only.</summary>
        static void OwnStatic(string folder)
        {
            string dir = Directory.EnumerateDirectories(folder).First(d => Path.GetFileName(d).Equals("static", StringComparison.OrdinalIgnoreCase));
            var target = new DirectoryInfo(dir).ResolveLinkTarget(false)?.FullName;
            if (target == null) return;
            Directory.Delete(dir);          // the link, not what it leads to
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.EnumerateFiles(target)) File.CreateSymbolicLink(Path.Combine(dir, Path.GetFileName(f)), f);
            foreach (var d in Directory.EnumerateDirectories(target)) Directory.CreateSymbolicLink(Path.Combine(dir, Path.GetFileName(d)), d);
        }

        static void PutGenerators(string path, byte[] generator, CreatureFight f)
        {
            var m = ObjectMap.Load(path, ObjectFileKind.Nonfixed);
            int gap = f.A.Dragon && f.B.Dragon ? TwoDragonsGap : f.A.Dragon || f.B.Dragon ? DragonGap : Gap;
            // the Avatar looks south: what is east is on the left
            foreach (var (side, count, x, link) in new[] { (1, f.CountA, Half + gap / 2, 9001), (2, f.CountB, Half - gap / 2, 9002) })
                for (int i = 0; i < count; i++)
                {
                    // 0, 1, -1, 2, -2: beside each other, across the line between the sides
                    int row = (i + 1) / 2 * (i % 2 == 1 ? 1 : -1) * 120;
                    var o = m.Add(generator, null, x, Half + row, Ground + 4);
                    m.AddProperty(o, 0x80, side, 0);        // which creature of the generators' table
                    m.AddProperty(o, 0x81, 100, 0);         // chance in percent
                    m.AddProperty(o, 0x82, 99, 0);          // no limit
                    m.AddProperty(o, 0x83, link, 0);
                }
            m.Save(path);
        }

        /// <summary>Creatures that are friendly to the Avatar (record +0xC4 bit 0x2000), all of them.</summary>
        static void LeaveTheAvatarAlone(string path)
        {
            var t = NpcTable.Load(path);
            for (int i = 1; i < t.Count; i++)
            {
                if ((t[i].Flags48 & 0x800) == 0) continue;
                var was = t.RecordBytes(i);
                var now = (byte[])was.Clone();
                now[0xC5] |= 0x20;
                t.PutRecord(i, was, now);
            }
            t.Save(path);
        }

        /// <summary>
        /// The game moves the bones of a creature only while it is in view, and tests its blows at the old place of its hand or
        /// head otherwise (docs/exe-research.md, section 19). In the run's own copy they always move, so a fight behind the
        /// camera goes on fairly. False, and nothing changed, when another program or mod has something else there.
        /// </summary>
        public static bool MoveBonesOutOfView(byte[] image)
        {
            const uint Mark = 0x55A49A, MarkDirty = 0x5A7F70, UpdateMatrices = 0x5A7FE0, StopBones = 0x560094, DisablePosing = 0x55B010, Skip = 0x55A489, Room = 0x73FB00;
            static byte[] Jump(byte op, uint from, uint to) { var b = new byte[5]; b[0] = op; BitConverter.TryWriteBytes(b.AsSpan(1), (int)(to - from - 5)); return b; }
            // push ecx; call MarkDirty; pop ecx; jmp UpdateMatrices
            var code = new byte[] { 0x51 }.Concat(Jump(0xE8, Room + 1, MarkDirty)).Append((byte)0x59).Concat(Jump(0xE9, Room + 7, UpdateMatrices)).ToArray();
            var changes = new (uint Va, byte[] Old, byte[] New)[]
            {
                (Room, new byte[code.Length], code), (Mark, Jump(0xE8, Mark, MarkDirty), Jump(0xE8, Mark, Room)),
                (StopBones, Jump(0xE8, StopBones, DisablePosing), new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90 }), (Skip, new byte[] { 0x74, 0x14 }, new byte[] { 0x90, 0x90 }),
            };
            int At(uint va) => image.Length < 0x400 ? -1 : (int)(va - 0x400C00);        // .text of version 1.19f
            if (changes.Any(c => At(c.Va) is var at && (at < 0 || at + c.Old.Length > image.Length || !image.AsSpan(at, c.Old.Length).SequenceEqual(c.Old)))) return false;
            foreach (var c in changes) c.New.CopyTo(image, At(c.Va));
            return true;
        }

        static string Hex(int n) => n.ToString("X", CultureInfo.InvariantCulture);
        const int HealthAt = 0x34, KindAt = 0x44, NameAt = 4;

        /// <summary>The loader's script: the creatures' numbers for the generators, the Avatar's way there, and every second the health of who is in the last records.</summary>
        static string Script(CreatureFight f, string calls)
        {
            var lines = new List<(double At, string Line)> { (1, $"poke {GeneratorTypes + 4:X} {f.A.Type}"), (1, $"poke {GeneratorTypes + 8:X} {f.B.Type}") };
            foreach (var l in calls.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                int space = l.IndexOf(' ');
                lines.Add((double.Parse(l[..space], CultureInfo.InvariantCulture), l[(space + 1)..]));
            }
            // by daylight: the opening puts the clock to 6:20 within its first second, so it is set after that
            lines.Add((SetNoon, $"42F020 ecx=&{WorldClock}+A8 0x10000700 {12 * 60 * 9000} 0"));
            for (double t = FirstLook; t <= FirstLook + f.Seconds + LastNames; t++)
                for (int s = FirstSlot; s <= LastSlot; s++)
                {
                    int record = s * NpcTable.RecordSize;
                    if (t <= LastNames) for (int w = 0; w < NameWords; w++) lines.Add((t, $"show *{NpcTablePointer}+{Hex(record + NameAt + 4 * w)}"));
                    lines.Add((t, $"show *{NpcTablePointer}+{Hex(record + KindAt)}"));
                    lines.Add((t, $"show *{NpcTablePointer}+{Hex(record + HealthAt)}"));
                }
            return string.Concat(lines.OrderBy(l => l.At).Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.At} {l.Line}\n")));
        }

        sealed class One { public int Side, Kind, Full, Health; public bool Gone; }

        /// <summary>
        /// How a fight stands, from the run's log. names: the two creatures' names in NPC.FLX. A creature is gone when its record
        /// is empty or somebody else's: what it called up, or the halves of a zombie, do not count.
        /// </summary>
        public static FightState Read(IEnumerable<string> log, CreatureFight f, (string A, string B) names)
        {
            var who = new Dictionary<int, One>();
            var name = new byte[4 * NameWords];
            int address = -1, kind = 0;
            double time = 0, begun = -1, ended = -1;
            int winner = 0;
            (int, int, double, double) Sides()
            {
                double H(int side) { var s = who.Values.Where(o => o.Side == side).ToList(); double full = s.Sum(o => o.Full); return full <= 0 ? 0 : Math.Min(1, s.Where(o => !o.Gone).Sum(o => o.Health) / full); }
                int N(int side) => who.Values.Count(o => o.Side == side && !o.Gone);
                return (N(1), N(2), H(1), H(2));
            }
            foreach (var line in log)
            {
                if (!line.StartsWith("test: ", StringComparison.Ordinal)) continue;
                if (line.StartsWith("test: = ", StringComparison.Ordinal))
                {
                    if (address < 0 || !uint.TryParse(line.AsSpan(8, line.IndexOf(' ', 8) is > 0 and var e ? e - 8 : line.Length - 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) continue;
                    int slot = address / NpcTable.RecordSize, field = address % NpcTable.RecordSize;
                    address = -1;
                    if (field >= NameAt && field < NameAt + name.Length) { BitConverter.TryWriteBytes(name.AsSpan(field - NameAt), v); continue; }
                    if (field == KindAt) { kind = (int)v; continue; }
                    if (field != HealthAt) continue;
                    int health = (short)v;
                    if (who.TryGetValue(slot, out var o))
                    {
                        if (o.Gone) { }     // stays so, whoever has the record now
                        else if (health <= 0 || kind != o.Kind) o.Gone = true; else o.Health = health;
                    }
                    else if (time <= LastNames && health > 0)
                    {
                        int end = Array.IndexOf(name, (byte)0);
                        string n = Encoding.Latin1.GetString(name, 0, end < 0 ? name.Length : end);
                        int side = n == names.A ? 1 : n == names.B ? 2 : 0;
                        if (side != 0 && who.Values.Count(x => x.Side == side) < (side == 1 ? f.CountA : f.CountB)) who[slot] = new One { Side = side, Kind = kind, Full = health, Health = health };
                    }
                    if (slot != LastSlot || ended >= 0) continue;
                    // everybody was looked at
                    var (a, b, _, _) = Sides();
                    if (begun < 0 && who.Values.Any(x => x.Side == 1) && who.Values.Any(x => x.Side == 2)) begun = time;
                    if (begun < 0 && time >= LastNames + 2) { ended = time; break; }        // somebody never came
                    if (begun < 0 || a > 0 && b > 0 && time - begun < f.Seconds) continue;
                    ended = time;
                    winner = a > 0 == b > 0 ? 0 : a > 0 ? 1 : 2;
                    break;
                }
                address = -1;
                var w = line.Split(' ');        // test: SECONDS show *98F31C+OFFSET
                if (w.Length != 4 || w[2] != "show" || !w[3].StartsWith("*" + NpcTablePointer + "+", StringComparison.Ordinal)) continue;
                if (double.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double t)) time = t;
                if (int.TryParse(w[3].AsSpan(NpcTablePointer.Length + 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int at)) address = at;
            }
            var (la, lb, ha, hb) = Sides();
            return new FightState(begun >= 0, la, lb, ha, hb, ended >= 0, winner, begun < 0 ? 0 : (ended >= 0 ? ended : time) - begun);
        }

        /// <summary>The state of the fight in a run's folder.</summary>
        public static FightState StateOf(string folder, CreatureFight f, (string A, string B) names)
        {
            try
            {
                using var s = new FileStream(PlayTest.LogIn(folder), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(s, Encoding.Latin1);
                var text = r.ReadToEnd();
                return Read(text[..(text.LastIndexOf('\n') + 1)].Split('\n'), f, names);     // the last line may be half written
            }
            catch (IOException) { return default; }
        }

        /// <summary>The names the game's records give the two creatures.</summary>
        public static (string A, string B) NamesIn(string gameRoot, CreatureFight f)
        {
            var t = NpcTable.Load(GamePaths.Find(gameRoot, "runtime/NPC.FLX") ?? throw new InvalidDataException("The game has no runtime/NPC.FLX."));
            if (f.A.Type >= t.Count || f.B.Type >= t.Count) throw new InvalidDataException("The game's NPC.FLX has no such creature.");
            var (a, b) = (t[f.A.Type].Name, t[f.B.Type].Name);
            if (a == b) throw new InvalidOperationException($"Both creatures are called {a} in this game, so the editor cannot tell them apart.");
            return (a, b);
        }
    }

    /// <summary>A tournament of creatures, one against one: who fights next, and how everybody stands.</summary>
    public sealed class CreatureTournament
    {
        public sealed class Standing
        {
            public Fighter Fighter { get; init; }
            public int Won, Lost, Undecided;
            /// <summary>In a knockout the round it went out in; 0: still in.</summary>
            public int OutIn;
            public double Points => Won + Undecided / 2.0;
        }

        public sealed record Result(int Round, Fighter A, Fighter B, FightState State, Fighter GoesOn, string Why);

        readonly Dictionary<int, Standing> standings;
        readonly Queue<(Fighter A, Fighter B)> queue = new();
        readonly List<Fighter> nextRound = new();
        readonly Random random;
        public bool Knockout { get; }
        public int Round { get; private set; } = 1;
        public List<Result> Results { get; } = new();

        public CreatureTournament(IEnumerable<Fighter> who, bool knockout, int? seed = null)
        {
            var all = who.ToList();
            if (all.Count < 2) throw new InvalidOperationException("Choose at least two creatures.");
            random = seed is int s ? new Random(s) : new Random();
            Knockout = knockout;
            standings = all.ToDictionary(f => f.Type, f => new Standing { Fighter = f });
            for (int i = all.Count - 1; i > 0; i--) { int j = random.Next(i + 1); (all[i], all[j]) = (all[j], all[i]); }
            if (knockout) Pair(all);
            else
            {
                // everybody in a circle: in each round all fight once, so nobody fights many times running
                var ring = all.Cast<Fighter>().ToList();
                if (ring.Count % 2 == 1) ring.Add(null);
                for (int r = 0; r < ring.Count - 1; r++)
                {
                    for (int i = 0; i < ring.Count / 2; i++)
                        if (ring[i] is { } a && ring[^(i + 1)] is { } b) queue.Enqueue(r % 2 == 0 ? (a, b) : (b, a));
                    ring.Insert(1, ring[^1]);
                    ring.RemoveAt(ring.Count - 1);
                }
            }
            Total = CountOf(all.Count, knockout);
        }

        public int Total { get; }
        public static int CountOf(int creatures, bool knockout) => creatures < 2 ? 0 : knockout ? creatures - 1 : creatures * (creatures - 1) / 2;

        /// <summary>The pairs of a knockout round. Those left over go on without a fight, in the first round only: after it their number is a power of two.</summary>
        void Pair(List<Fighter> who)
        {
            int size = 1;
            while (size < who.Count) size *= 2;
            int rest = size - who.Count;
            nextRound.AddRange(who.Take(rest));
            for (int i = rest; i + 1 < who.Count; i += 2) queue.Enqueue((who[i], who[i + 1]));
        }

        /// <summary>The next two, or null when it is over.</summary>
        public (Fighter A, Fighter B)? Next => queue.Count > 0 ? queue.Peek() : null;
        public Fighter Champion => Next != null ? null : Knockout ? Table()[0].Fighter : Table() is var t && (t.Count < 2 || t[0].Points > t[1].Points) ? t[0].Fighter : null;

        /// <summary>Takes the outcome of the next fight. A knockout fight without a winner goes to the one with more of its health left, else to chance.</summary>
        public Result Report(FightState s)
        {
            var (a, b) = queue.Dequeue();
            var (sa, sb) = (standings[a.Type], standings[b.Type]);
            Fighter winner = s.Winner == 1 ? a : s.Winner == 2 ? b : null, on = winner;
            string why = null;
            if (winner == null) { sa.Undecided++; sb.Undecided++; }
            else { standings[winner.Type].Won++; (winner == a ? sb : sa).Lost++; }
            if (Knockout)
            {
                if (on == null && Math.Abs(s.HealthA - s.HealthB) >= 0.005) { on = s.HealthA > s.HealthB ? a : b; why = "more health left"; }
                else if (on == null) { on = random.Next(2) == 0 ? a : b; why = "drawn by lot"; }
                (on == a ? sb : sa).OutIn = Round;
            }
            var r = new Result(Round, a, b, s, on, why);
            Results.Add(r);
            if (Knockout)
            {
                nextRound.Add(on);
                if (queue.Count == 0 && nextRound.Count > 1)
                {
                    var next = nextRound.ToList();
                    nextRound.Clear();
                    Round++;
                    Pair(next);
                }
            }
            return r;
        }

        /// <summary>Best first: in a knockout who stayed in longest, else by points (an undecided fight is half a one).</summary>
        public List<Standing> Table() => standings.Values.OrderByDescending(s => Knockout ? s.OutIn == 0 ? int.MaxValue : s.OutIn : 0)
            .ThenByDescending(s => s.Points).ThenBy(s => s.Lost).ThenBy(s => s.Fighter.Name, StringComparer.Ordinal).ToList();
    }
}
