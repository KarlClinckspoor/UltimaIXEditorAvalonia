using System;
using System.IO;
using System.Linq;
using System.Reflection;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ScheduleTests
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        static string PathOf(string name) => Directory.EnumerateFiles(game.StaticFolder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();
        static readonly byte[] shipped = File.ReadAllBytes(PathOf("activity.flx"));

        static (MapEditor Editor, IDisposable Keep) Open()
        {
            var b = typeof(EditorTests).GetMethod("Open", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            var ed = (MapEditor)b.GetType().GetField("Editor").GetValue(b);
            ed.Schedules = NpcScheduleFile.Read(shipped);
            ed.Highways = HighwayFile.Load(PathOf("highway.dat"));
            ed.HighwayPlaces = HighwayPlaces.Find(ed.Highways, new[] { (9, ed.Nonfixed) }, ed.Schedules.All);
            return (ed, (IDisposable)b);
        }

        [Fact]
        public void EveryShippedRecordIsWrittenAsItWasRead()
        {
            var f = NpcScheduleFile.Read(shipped);
            Assert.Equal(215, f.All.Count);
            foreach (var (npc, list) in f.All) Assert.Equal(f.Record(npc), NpcSchedules.Write(list));
            Assert.Equal(shipped, f.ToBytes());
            Assert.Equal(1078, f.All.Values.SelectMany(l => l).Sum(s => s.Entries.Count));
        }

        [Fact]
        public void AChangeIsOneStepAndTellsTheHighways()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            const int npc = 91;                      // has none
            Assert.Empty(ed.Schedules.Of(npc));
            int told = 0;
            ed.SchedulesEdited += n => { Assert.Equal(npc, n); told++; };
            var s = new NpcSchedule(1, "My day", new[] { new ScheduleEntry(3, 53508, 0, 360, 0), new ScheduleEntry(1, 53508, 53501, 0, 20), new ScheduleEntry(4, 1, 0, 0, 0) });
            Assert.True(ed.SetSchedules(npc, new[] { s }, "new schedule"));
            Assert.False(ed.SetSchedules(npc, ed.Schedules.Of(npc), "again"));
            Assert.Contains(npc, ed.HighwayPlaces.Travellers(53508, 53501));
            Assert.Contains(npc, ed.HighwayPlaces.Goers(53508));
            Assert.True(ed.HasChanges);
            var back = NpcScheduleFile.Read(ed.Schedules.ToBytes());
            Assert.Equal("My day", back.Of(npc)[0].Name);
            Assert.Equal(s.Entries, back.Of(npc)[0].Entries);
            Assert.Equal(216, back.All.Count);
            Assert.Equal("new schedule", ed.Undo());
            Assert.Empty(ed.Schedules.Of(npc));
            Assert.DoesNotContain(npc, ed.HighwayPlaces.Travellers(53508, 53501));
            Assert.False(ed.HasChanges);
            ed.Redo();
            Assert.Equal(s.Entries, ed.Schedules.Of(npc)[0].Entries);
            Assert.Equal(3, told);
        }

        [Fact]
        public void WhatTheFileCannotHoldIsRefused()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            NpcSchedule With(int number, params ScheduleEntry[] e) => new(number, "x", e);
            void No(params NpcSchedule[] l) => Assert.Throws<InvalidOperationException>(() => ed.SetSchedules(91, l, "no"));
            No(With(0));
            No(With(1), With(1));
            No(With(1, Enumerable.Repeat(new ScheduleEntry(0, 0, 0, 0, 0), 32).ToArray()));
            No(With(1, new ScheduleEntry(4, 1, 70000, 0, 0)));
            No(With(1, new ScheduleEntry(4, 1, 0, 0, 20000)));
            No(With(1, new ScheduleEntry(4, 1, 0, 1440, 0)));
            Assert.Null(ed.UndoDescription);
            // the one shipped schedule of 32 entries can still be changed
            var (npc, list) = ed.Schedules.All.First(a => a.Value.Any(x => x.Entries.Count == 32));
            var full = list.First(x => x.Entries.Count == 32);
            Assert.True(ed.SetSchedules(npc, list.Select(x => x == full ? x with { Name = "Full" } : x).ToList(), "rename"));
            Assert.Equal(32, NpcSchedules.Read(ed.Schedules.Record(npc)).First(x => x.Number == full.Number).Entries.Count);
        }

        [Fact]
        public void WhatWillNotWorkIsSaid()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            var bad = new NpcSchedule(2, "Bad", new[]
            {
                new ScheduleEntry(1, 53501, 53508, 600, 0), new ScheduleEntry(3, 7, 9, 300, 0), new ScheduleEntry(4, 99, 0, 700, 0),
                new ScheduleEntry(10, 5, 0, 0, 0), new ScheduleEntry(12, 3, 0, 0, 0),
            });
            var said = ScheduleGuide.Problems(new[] { bad }, ed.Highways, ed.HighwayPlaces);
            foreach (var part in new[] { "not the first", "no highway from", "no highway point 7", "earlier", "no activity 99", "no schedule 5", "does nothing more until" }) Assert.Contains(said, x => x.Contains(part));
            var good = new NpcSchedule(1, "Good", new[] { new ScheduleEntry(1, 53508, 53501, 0, 0), new ScheduleEntry(4, 13, 0, 0, 30) });
            Assert.Empty(ScheduleGuide.Problems(new[] { good }, ed.Highways, ed.HighwayPlaces));
            var night = good with { Entries = new[] { new ScheduleEntry(4, 13, 0, 1320, 0), new ScheduleEntry(4, 1, 0, 420, 0), new ScheduleEntry(4, 13, 0, 720, 0) } };
            Assert.Empty(ScheduleGuide.Problems(new[] { night }));         // 22:00, 7:00, 12:00: once past midnight
            var stuck = good with { Entries = new[] { new ScheduleEntry(4, 1, 0, 0, 0), new ScheduleEntry(1, 53508, 53501, 0, 0) } };
            Assert.Contains("never runs", Assert.Single(ScheduleGuide.Problems(new[] { stuck }, ed.Highways, ed.HighwayPlaces)));
            var once = good with { Entries = new[] { new ScheduleEntry(4, 1, 0, 0, 5), new ScheduleEntry(4, 32, 0, 1200, 0) } };
            Assert.Contains("the only time", Assert.Single(ScheduleGuide.Problems(new[] { once })));
            // the shipped ones have leftovers: activities and points the game does not have
            var all = ed.Schedules.All.SelectMany(a => ScheduleGuide.Problems(a.Value, ed.Highways, ed.HighwayPlaces).Select(p => $"{a.Key}: {p}")).ToList();
            var shippedOnce = all.Where(p => p.Contains("the only time")).ToList();
            Assert.True(all.Count - shippedOnce.Count == 41, string.Join("\n", all));
            Assert.NotEmpty(shippedOnce);
        }

        [Fact]
        public void ARoundThatTakesNoTimeIsToldAndRefused()
        {
            static NpcSchedule Of(params (int Tag, int A)[] e) => new(1, "Round", e.Select(x => new ScheduleEntry(x.Tag, x.A, 0, 0, 0)).ToArray());
            var endless = Of((11, 1), (9, 0), (12, 1));
            Assert.Contains("the game freezes here", Assert.Single(ScheduleGuide.Problems(new[] { endless })));
            Assert.Contains("may freeze", Assert.Single(ScheduleGuide.Problems(new[] { Of((11, 1), (9, 0), (8, 0), (12, 1)) }), p => p.Contains("freeze")));
            Assert.Empty(ScheduleGuide.EndlessRounds(Of((11, 1), (4, 1), (12, 1))));
            Assert.Empty(ScheduleGuide.EndlessRounds(Of((12, 1), (9, 0), (11, 1))));          // forward
            Assert.Single(ScheduleGuide.EndlessRounds(Of((4, 1), (11, 1), (11, 2), (4, 1), (12, 2), (11, 3), (12, 3))));
            var (ed, keep) = Open();
            using var _ = keep;
            Assert.Throws<InvalidOperationException>(() => ed.SetSchedules(91, new[] { endless }, "freeze"));
            Assert.False(ed.HasChanges);
            Assert.DoesNotContain(ed.Schedules.All.SelectMany(a => a.Value), s => ScheduleGuide.EndlessRounds(s).Count > 0);      // none is shipped
        }

        [Fact]
        public void TimesAndEntriesReadInWords()
        {
            Assert.True(ScheduleGuide.TryClock("6:30", out int m) && m == 390);
            Assert.True(ScheduleGuide.TryClock("0:00", out m) && m == 1);
            Assert.True(ScheduleGuide.TryClock("", out m) && m == 0);
            foreach (var no in new[] { "24:00", "6", "6:5", "x:00", "6:60" }) Assert.False(ScheduleGuide.TryClock(no, out m));
            Assert.Equal("at 20:00  switch to schedule 2 (Night)", ScheduleGuide.Describe(new ScheduleEntry(10, 2, 0, 1200, 0), null, n => "Night"));
            Assert.Equal("walk from 1 to 2 in 9 s", ScheduleGuide.Describe(new ScheduleEntry(1, 1, 2, 0, 9)));
            Assert.Equal("stand, 6 s", ScheduleGuide.Describe(new ScheduleEntry(4, 1, 0, 0, 6)));
        }

        [Fact]
        public void SavedBesideTheOriginal()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            string dir = Directory.CreateTempSubdirectory("u9days").FullName;
            try
            {
                string path = Path.Combine(dir, "activity.flx");
                File.WriteAllBytes(path, shipped);
                ed.Schedules = NpcScheduleFile.Load(path);
                ed.SetSchedules(22, Array.Empty<NpcSchedule>(), "delete");
                Assert.Contains(path, ed.Save(null, null));
                Assert.False(ed.SchedulesChanged);
                Assert.Equal(214, NpcSchedules.Load(path).Count);
                Assert.Equal(shipped, File.ReadAllBytes(path + ".orig"));
                ed.Undo();
                ed.Save(null, null);
                Assert.Equal(215, NpcSchedules.Load(path).Count);
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
