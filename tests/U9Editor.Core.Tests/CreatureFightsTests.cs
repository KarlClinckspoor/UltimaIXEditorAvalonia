using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Combat;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Creatures fighting each other: the run's folder, what its log says, and tournaments.</summary>
    public class CreatureFightsTests
    {
        static Fighter Of(int type) => CreatureFights.All.Single(f => f.Type == type);
        static readonly Fighter Crusty = Of(142), Thug = Of(288);
        static readonly (string, string) Names = ("Crusty", "Generic Thug");
        static CreatureFight Fight(int a = 1, int b = 1, int seconds = 60) => new(Crusty, a, Thug, b, seconds);

        /// <summary>A log as the loader writes it: at each time, who is in records 496 to 511 (name, kind, health).</summary>
        static List<string> Log(params (double At, (int Slot, string Name, int Kind, int Health)[] Who)[] looks)
        {
            var lines = new List<string> { "u9linux: something else" };
            foreach (var (at, who) in looks)
                for (int slot = 496; slot < 512; slot++)
                {
                    var o = who.FirstOrDefault(w => w.Slot == slot);
                    void Show(int field, uint v)
                    {
                        lines.Add(string.Create(CultureInfo.InvariantCulture, $"test: {at} show *98F31C+{slot * 316 + field:X}"));
                        lines.Add($"test: = {v:x} ({(int)v}, 0)");
                    }
                    if (at <= 9)
                    {
                        var name = new byte[32];
                        Encoding.Latin1.GetBytes(o.Name ?? "").CopyTo(name, 0);
                        for (int w = 0; w < 8; w++) Show(4 + 4 * w, BitConverter.ToUInt32(name, 4 * w));
                    }
                    Show(0x44, (uint)o.Kind);
                    Show(0x34, (uint)o.Health | 0xABCD0000);        // the health is the lower half
                }
            return lines;
        }

        [Fact]
        public void The_one_whose_record_is_emptied_has_lost()
        {
            var log = Log((3, new[] { (511, "Crusty", 4, 200) }), (4, new[] { (511, "Crusty", 4, 200), (510, "Generic Thug", 49, 40) }),
                          (12, new[] { (511, "Crusty", 4, 150), (510, "Generic Thug", 49, 10) }));
            var s = CreatureFights.Read(log, Fight(), Names);
            Assert.Equal((true, false, 1, 1, 0.75, 0.25, 8.0), (s.Begun, s.Over, s.LeftA, s.LeftB, s.HealthA, s.HealthB, s.Seconds));
            log.AddRange(Log((13, new[] { (511, "Crusty", 4, 150) })));
            s = CreatureFights.Read(log, Fight(), Names);
            Assert.Equal((true, 1, 9.0, 0.0), (s.Over, s.Winner, s.Seconds, s.HealthB));
        }

        [Fact]
        public void Somebody_else_in_the_record_does_not_bring_the_dead_back()
        {
            var log = Log((4, new[] { (511, "Crusty", 4, 200), (510, "Generic Thug", 49, 40) }), (12, new[] { (511, "Crusty", 4, 200), (510, "Hellhound", 27, 99) }));
            Assert.Equal(1, CreatureFights.Read(log, Fight(), Names).Winner);
        }

        [Fact]
        public void A_side_loses_with_its_last_creature_and_time_ends_a_fight()
        {
            var two = new[] { (511, "Crusty", 4, 200), (510, "Generic Thug", 49, 40), (509, "Generic Thug", 49, 40) };
            var log = Log((4, two), (30, two[..2]));
            var s = CreatureFights.Read(log, Fight(1, 2), Names);
            Assert.Equal((false, 1, 0.5), (s.Over, s.LeftB, s.HealthB));
            log.AddRange(Log((64, two[..2])));
            s = CreatureFights.Read(log, Fight(1, 2), Names);
            Assert.Equal((true, 0), (s.Over, s.Winner));
        }

        [Fact]
        public void The_end_is_seen_when_the_last_record_was_emptied_first()
        {
            var log = Log((4, new[] { (511, "Generic Thug", 49, 40), (510, "Generic Thug", 49, 40), (509, "Crusty", 4, 200) }),
                          (12, new[] { (510, "Generic Thug", 49, 40), (509, "Crusty", 4, 200) }), (20, new[] { (509, "Crusty", 4, 200) }));
            var s = CreatureFights.Read(log, Fight(1, 2), Names);
            Assert.Equal((true, 1, 16.0), (s.Over, s.Winner, s.Seconds));
        }

        [Fact]
        public void A_side_that_never_comes_ends_it_too()
        {
            var s = CreatureFights.Read(Log((4, new[] { (511, "Crusty", 4, 200) }), (11, new[] { (511, "Crusty", 4, 200) })), Fight(), Names);
            Assert.Equal((true, false), (s.Over, s.Begun));
        }

        [Fact]
        public void Fights_that_cannot_be_are_refused()
        {
            Assert.Null(CreatureFights.Problem(Fight(5, 5)));
            Assert.NotNull(CreatureFights.Problem(Fight(6)));
            Assert.NotNull(CreatureFights.Problem(new CreatureFight(Crusty, 1, Crusty, 1, 60)));
            Assert.NotNull(CreatureFights.Problem(new CreatureFight(Of(149), 2, Crusty, 1, 60)));
            Assert.Equal(CreatureFights.All.Count, CreatureFights.All.Select(f => f.Type).Distinct().Count());
        }

        static FightState Won(int side) => new(true, side == 1 ? 1 : 0, side == 2 ? 1 : 0, side == 1 ? 1 : 0, side == 2 ? 1 : 0, true, side, 10);

        [Theory]
        [InlineData(2)] [InlineData(3)] [InlineData(5)] [InlineData(8)] [InlineData(13)]
        public void In_a_knockout_every_fight_puts_one_out(int n)
        {
            var t = new CreatureTournament(CreatureFights.All.Take(n), true, n);
            var strongest = CreatureFights.All.Take(n).MaxBy(f => f.Type);
            int fights = 0;
            while (t.Next is { } next)
            {
                Assert.DoesNotContain(t.Results, r => r.GoesOn != next.A && (r.A == next.A || r.B == next.A));      // nobody comes back
                Assert.DoesNotContain(t.Results, r => r.GoesOn != next.B && (r.A == next.B || r.B == next.B));
                t.Report(Won(next.A.Type > next.B.Type ? 1 : 2));
                fights++;
            }
            Assert.Equal((n - 1, t.Total), (fights, fights));
            Assert.Equal(strongest, t.Champion);
            Assert.Equal((int)Math.Ceiling(Math.Log2(n)), t.Round);
            Assert.Single(t.Table(), s => s.OutIn == 0);
        }

        [Theory]
        [InlineData(2)] [InlineData(5)] [InlineData(6)]
        public void Everybody_meets_everybody_once(int n)
        {
            var t = new CreatureTournament(CreatureFights.All.Take(n), false, 1);
            var met = new HashSet<(int, int)>();
            while (t.Next is { } next)
            {
                Assert.True(met.Add((Math.Min(next.A.Type, next.B.Type), Math.Max(next.A.Type, next.B.Type))));
                t.Report(Won(next.A.Type > next.B.Type ? 1 : 2));
            }
            Assert.Equal(n * (n - 1) / 2, met.Count);
            Assert.Equal(CreatureFights.All.Take(n).OrderByDescending(f => f.Type), t.Table().Select(s => s.Fighter));
            Assert.Equal(t.Table()[0].Fighter, t.Champion);
        }

        [Fact]
        public void An_undecided_knockout_fight_goes_to_the_healthier_one()
        {
            var t = new CreatureTournament(new[] { Crusty, Thug }, true, 1);
            var r = t.Report(new FightState(true, 1, 1, 0.4, 0.9, true, 0, 60));
            Assert.Equal((r.B, "more health left"), (r.GoesOn, r.Why));
            Assert.Equal(r.B, t.Champion);
            t = new CreatureTournament(new[] { Crusty, Thug }, true, 1);
            Assert.Equal("drawn by lot", t.Report(new FightState(true, 1, 1, 1, 1, true, 0, 60)).Why);
        }

        [Fact]
        public void The_fight_is_in_the_runs_folder_and_the_game_stays_as_it_is()
        {
            string game = Environment.GetEnvironmentVariable("U9_GAMEDATA") ?? FindGame();
            if (!OperatingSystem.IsLinux() || game == null) return;
            string play = Path.Combine(Path.GetTempPath(), "u9fight-" + Guid.NewGuid().ToString("N")[..8]);
            var maps = Directory.GetFiles(Path.Combine(game, "static")).Order().ToList();
            var npcs = File.ReadAllBytes(GamePaths.Find(game, "runtime/NPC.FLX"));
            try
            {
                var f = Fight(2, 3);
                string folder = CreatureFights.Prepare(game, play, f, new PlayOptions { With = PlayWith.LinuxPort, Invulnerable = true });
                var added = Directory.GetFiles(Path.Combine(folder, "static")).Select(Path.GetFileName).Except(maps.Select(Path.GetFileName)).Order().ToList();
                Assert.Equal(2, added.Count);
                string map = Path.GetExtension(added[0]);
                var m = ObjectMap.Load(GamePaths.Find(folder, "runtime/nonfixed" + map), ObjectFileKind.Nonfixed);
                Assert.Equal(new[] { (1, 9001), (1, 9001), (2, 9002), (2, 9002), (2, 9002) }, m.Objects.Select(o => (m.PropertiesOf(o).First(p => p.Id == 0x80).A, m.PropertiesOf(o).First(p => p.Id == 0x83).A)).Order());
                Assert.True(new[] { 142, 288 }.All(i => (NpcTable.Load(GamePaths.Find(folder, "runtime/NPC.FLX"))[i].FlagsC4 & 0x2000) != 0));
                var calls = File.ReadAllLines(Path.Combine(folder, "play.calls"));
                Assert.Contains("1 poke 785BE8 142", calls);
                var times = calls.Select(l => double.Parse(l.Split(' ')[0], CultureInfo.InvariantCulture)).ToList();
                Assert.Equal(times.Order(), times);
                Assert.Equal(maps, Directory.GetFiles(Path.Combine(game, "static")).Order());
                Assert.Equal(npcs, File.ReadAllBytes(GamePaths.Find(game, "runtime/NPC.FLX")));
                var exe = File.ReadAllBytes(GamePaths.FindExe(game));
                Assert.True(CreatureFights.MoveBonesOutOfView(exe));
                Assert.False(CreatureFights.MoveBonesOutOfView(exe));           // once only
                Assert.False(CreatureFights.MoveBonesOutOfView(new byte[100]));
            }
            finally { if (Directory.Exists(play)) Directory.Delete(play, true); }
        }

        static string FindGame()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "gamedata", "static"))) return Path.Combine(d.FullName, "gamedata");
            return null;
        }
    }
}
