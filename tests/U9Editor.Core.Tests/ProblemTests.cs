using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ProblemTests
    {
        static GameFolder Game()
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            var g = !string.IsNullOrEmpty(env) ? GameFolder.TryOpen(env) : GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g;
        }

        static (CheckedGame Now, CheckedGame Original, Dictionary<(int, ObjectFileKind), ObjectMap> Live) Open(GameFolder g, int map)
        {
            var (_, was) = ProblemCheck.Read(g);
            var live = new[] { ObjectFileKind.Fixed, ObjectFileKind.Nonfixed }.ToDictionary(k => (map, k), k => ObjectMap.Read(was.Objects(map, k).ToBytes(), k));
            var (now, original) = ProblemCheck.Read(g, (n, k) => live.GetValueOrDefault((n, k)));
            return (now, original, live);
        }

        [Fact]
        public void The_original_game_has_no_problems_of_its_own_to_tell()
        {
            var g = Game();
            var (_, original) = ProblemCheck.Read(g);
            using var sap = FlxArchive.Open(GamePaths.Find(g.Root, "static/sappear.flx"));
            var library = new PieceLibrary(TypeTable.Load(GamePaths.Find(g.Root, "static/types.dat")), sap.Read);
            Assert.Empty(ProblemCheck.New(original, original, library));
            Assert.NotEmpty(ProblemCheck.New(original, new CheckedGame { Objects = (_, _) => null }, null));
        }

        [Fact]
        public void New_faults_are_found_and_old_ones_stay_out_even_when_moved()
        {
            var (now, original, live) = Open(Game(), 9);
            var nf = live[(9, ObjectFileKind.Nonfixed)];
            Assert.Empty(ProblemCheck.New(now, original, null));

            // a fault of the original, moved
            var old = nf.Objects.First(o => o.Link == 0 && o.Type >= 0x200 && o.Properties?.TriggerSlots().Any(now.Scripts.IsUsed) == true && nf.CanLeaveChunk(o));
            old.MoveTo(old.MapX + 200, old.MapY, old.Z);
            Assert.Empty(ProblemCheck.New(now, original, null));

            // a script that no longer runs
            var other = nf.Objects.First(o => o.Link > 0 && o.Type >= 0x200 && o.Type != 1111 && o.Properties?.TriggerSlots().Any(now.Scripts.IsUsed) == true);
            nf.SetLink(other, 0);
            var said = ProblemCheck.New(now, original, null);
            var script = Assert.Single(said, p => p.Kind == ProblemKind.Script);
            Assert.Equal((9, (int)other.Type, (float)other.PointX), (script.Map, script.Type, script.X));

            // map changes without their arrival
            foreach (var m in nf.Objects.Where(o => o.Type == MapLink.ArrivalType).ToList()) nf.SetLink(m, 0);
            said = ProblemCheck.New(now, original, null);
            Assert.Contains(said, p => p.Kind == ProblemKind.Link && p.Map != 9 && p.Text.Contains("map 9 has no arrival marker"));
        }

        [Fact]
        public void A_fault_in_a_schedule_is_found_by_its_character()
        {
            var g = Game();
            var file = NpcScheduleFile.Load(GamePaths.Find(g.Root, "static/activity.flx"));
            int npc = file.All.First(s => s.Value.Count > 0 && s.Value[0].Entries.Count is > 1 and < 20).Key;
            var list = file.Of(npc).ToList();
            list[0] = list[0] with { Entries = list[0].Entries.Prepend(new ScheduleEntry(3, 64999, 0, 0, 0)).ToList() };
            file.Put(npc, NpcSchedules.Write(list));
            var (now, original) = ProblemCheck.Read(g, schedules: file);
            var p = Assert.Single(ProblemCheck.New(now, original, null));
            Assert.Equal((ProblemKind.Schedule, npc), (p.Kind, p.Npc));
            Assert.Contains("64999", p.Text);
        }
    }
}
