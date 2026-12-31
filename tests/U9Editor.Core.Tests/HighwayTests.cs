using System;
using System.IO;
using System.Linq;
using System.Reflection;
using U9.Formats.Combat;
using U9.Formats.Highways;
using U9.Formats.Objects;
using U9Editor.Core;
using Xunit;
using static U9Editor.Core.MapEditor;

namespace U9Editor.Core.Tests
{
    public class HighwayTests
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        static string File(string name) => Directory.EnumerateFiles(game.StaticFolder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();
        static readonly byte[] shipped = System.IO.File.ReadAllBytes(File("highway.dat"));

        static HighwayPlaces Places(HighwayFile f, params int[] maps) => HighwayPlaces.Find(f,
            maps.Select(m => (m, ObjectMap.Load(Path.Combine(game.Root, "runtime", "nonfixed." + m), ObjectFileKind.Nonfixed))), NpcSchedules.Load(File("activity.flx")));

        /// <summary>Britannia with its highways.</summary>
        static (MapEditor Editor, IDisposable Keep) Open()
        {
            var b = typeof(EditorTests).GetMethod("Open", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            var ed = (MapEditor)b.GetType().GetField("Editor").GetValue(b);
            ed.Highways = HighwayFile.Read(shipped);
            ed.HighwayPlaces = Places(ed.Highways, 9);
            return (ed, (IDisposable)b);
        }

        [Fact]
        public void TheShippedFileIsReadAndWrittenByteForByte()
        {
            var f = HighwayFile.Read(shipped);
            Assert.Equal(815, f.Points.Count);
            Assert.Equal(149, f.Highways.Count);
            Assert.Equal(shipped, f.ToBytes());
            Assert.All(f.Highways, h => { Assert.Equal(h.From, h.Points[0]); Assert.Equal(h.To, h.Points[^1]); Assert.All(h.Points, p => Assert.True(f.Has(p))); });
            // the cost is the length over 16; the shipped ones are up to 4 off
            Assert.All(f.Highways, h => Assert.InRange(h.Cost - f.CostOf(h.Points), -4, 4));
            Assert.Equal(82, f.CostOf(f.Find(53508, 53501).Points));
            Assert.Throws<InvalidDataException>(() => HighwayFile.Read(shipped[..500]));
        }

        [Fact]
        public void EveryHighwayIsOnesSchedulesAskFor()
        {
            var f = HighwayFile.Read(shipped);
            var p = Places(f, 9, 164);
            Assert.Equal(f.Highways.Select(h => (h.From, h.To)).ToHashSet(), p.Asked.ToHashSet());
            Assert.All(f.Highways, h => Assert.NotEmpty(p.Travellers(h.From, h.To)));
            Assert.Equal(9, p.MapOf(53501));          // not the unused copy of Britannia
        }

        [Fact]
        public void AMarkerThatIsMovedTakesItsPointAlong()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            int told = 0;
            ed.HighwaysEdited += () => told++;
            var (before, marker) = ed.HighwayPointsHere()[53505];
            Assert.NotNull(marker);
            int cost = ed.Highways.Find(53508, 53501).Cost;
            ed.Move(marker, marker.Source.MapX + 640, marker.Source.MapY, marker.Source.Z);
            var now = ed.Highways[53505].Value;
            Assert.Equal((marker.Source.MapX, marker.Source.MapY), (now.X, now.Y));
            var way = ed.Highways.Find(53508, 53501);
            Assert.Equal(ed.Highways.CostOf(way.Points), way.Cost);
            Assert.True(way.Cost > cost);
            Assert.True(ed.HighwaysChanged);
            Assert.Equal("move", ed.Undo());
            Assert.Equal(shipped, ed.Highways.ToBytes());
            Assert.False(ed.HighwaysChanged);
            ed.Redo();
            Assert.Equal(now, ed.Highways[53505]);
            Assert.Equal(3, told);
            ed.Undo();
            // with others too, and raised alone it stays
            var other = ed.Objects.All.First(o => o.Kind == ObjectFileKind.Fixed);
            ed.MoveGroup(new[] { marker, other }, 256, 0, 0, false);
            Assert.Equal(before.X + 256, ed.Highways[53505].Value.X);
            ed.Undo();
            ed.Move(marker, marker.Source.MapX, marker.Source.MapY, marker.Source.Z + 40);
            Assert.False(ed.HighwaysChanged);
            // a copy of the marker is not the point
            ed.Undo();
            var copy = ed.Duplicate(marker, marker.Source.MapX + 1280, marker.Source.MapY, marker.Source.Z);
            Assert.Null(ed.HighwayPointOf(copy));
            Assert.Equal(shipped, ed.Highways.ToBytes());
        }

        [Fact]
        public void AWayIsMadeOfPointsThereAreAndNewOnes()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            int objects = ed.Nonfixed.Objects.Count;
            var a = ed.Highways[53501].Value;
            var way = ed.NewHighway(new[] { HighwayStop.At(53501), HighwayStop.New(a.X + 1000, a.Y, 1200), HighwayStop.New(a.X + 1000, a.Y + 600, 1200) }, back: true);
            Assert.Equal(objects + 2, ed.Nonfixed.Objects.Count);
            Assert.Equal(100, way.Cost);              // 1600 units
            Assert.Equal(way.Points.Reverse(), ed.Highways.Find(way.To, way.From).Points);
            Assert.Equal(817, ed.Highways.Points.Count);
            var marker = ed.HighwayPointsHere()[way.To].Marker;
            Assert.Equal((1134, way.To, 1200), (marker.Source.Type, marker.Source.Link, marker.Source.Z));
            // back from bytes as written
            Assert.Equal(151, HighwayFile.Read(ed.Highways.ToBytes()).Highways.Count);
            // a point taken out and put back in
            var shorter = ed.TakeFromHighway(way, 1);
            Assert.Equal(new[] { way.From, way.To }, shorter.Points);
            var longer = ed.InsertHighwayPoint(shorter, 0, HighwayStop.At(53503));
            Assert.Equal(new[] { way.From, 53503, way.To }, longer.Points);
            Assert.Equal(ed.Highways.CostOf(longer.Points), longer.Cost);
            // a round trip would end at its first point
            Assert.Throws<InvalidOperationException>(() => ed.NewHighway(new[] { HighwayStop.At(way.To), HighwayStop.At(53503), HighwayStop.At(way.To) }, back: false));
            Assert.Throws<InvalidOperationException>(() => ed.InsertHighwayPoint(longer, 0, HighwayStop.At(way.To)));
            Assert.Equal(151, ed.Highways.Highways.Count);
            Assert.Throws<InvalidOperationException>(() => ed.NewHighway(new[] { HighwayStop.At(53503), HighwayStop.At(53503) }, false));
            for (int i = 0; i < 3; i++) Assert.NotNull(ed.Undo());
            Assert.Equal(shipped, ed.Highways.ToBytes());
            Assert.Equal(objects, ed.Nonfixed.Objects.Count);
        }

        [Fact]
        public void WhatWouldBreakTheNetworkIsRefusedAndChangesNothing()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            var way = ed.Highways.Find(53508, 53501);
            Assert.Throws<InvalidOperationException>(() => ed.TakeFromHighway(way, 0));
            Assert.Throws<InvalidOperationException>(() => ed.InsertHighwayPoint(way, way.Points.Count - 1, HighwayStop.At(53501)));
            Assert.Throws<InvalidOperationException>(() => ed.NewHighway(new[] { HighwayStop.At(53508), HighwayStop.At(53501) }, false));
            Assert.Throws<InvalidOperationException>(() => ed.NewHighway(new[] { HighwayStop.At(53508) }, false));
            Assert.Throws<InvalidOperationException>(() => ed.DeleteHighwayPoint(ed.HighwayPointsHere()[53505].Marker));
            int away = ed.Highways.Points.Select(p => p.Id).First(id => ed.HighwayPlaces.MapOf(id) < 0);
            // a new point made before the bad one is taken back too
            int objects = ed.Nonfixed.Objects.Count;
            Assert.Throws<InvalidOperationException>(() => ed.NewHighway(new[] { HighwayStop.New(5000, 5000, 100), HighwayStop.At(away) }, false));
            Assert.Equal(objects, ed.Nonfixed.Objects.Count);
            Assert.Equal(shipped, ed.Highways.ToBytes());
            Assert.Null(ed.UndoDescription);
            // a lone point can go, with its marker
            int id = ed.NewHighwayPoint(60000, 50000, 900);
            var m = ed.HighwayPointsHere()[id].Marker;
            ed.DeleteHighwayPoint(m);
            Assert.True(m.Source.Removed);
            Assert.Equal(shipped, ed.Highways.ToBytes());
        }

        [Fact]
        public void AChangedNetworkIsSavedBesideItsOriginal()
        {
            var (ed, keep) = Open();
            using var _ = keep;
            string dir = Directory.CreateTempSubdirectory("u9ways").FullName;
            try
            {
                string path = Path.Combine(dir, "highway.dat");
                System.IO.File.WriteAllBytes(path, shipped);
                ed.Highways = HighwayFile.Load(path);
                ed.DeleteHighway(ed.Highways.Find(60000, 60001));
                Assert.Contains(path, ed.Save(null, null));
                Assert.False(ed.HighwaysChanged);
                Assert.Equal(148, HighwayFile.Load(path).Highways.Count);
                Assert.Equal(shipped, System.IO.File.ReadAllBytes(path + ".orig"));
                ed.Undo();
                Assert.True(ed.HighwaysChanged);
                ed.Save(null, null);
                Assert.Equal(shipped, System.IO.File.ReadAllBytes(path));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
