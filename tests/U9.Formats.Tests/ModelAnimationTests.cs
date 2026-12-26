using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using Xunit;

namespace U9.Formats.Tests
{
    public class ModelAnimationTests
    {
        static string Static(string name) =>
            Directory.EnumerateFiles(Path.Combine(GameData.Require(), "static"), name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();

        [Fact]
        public void EveryShippedAnimationReads()
        {
            using var a = FlxArchive.Open(Static("anim.flx"));
            int n = 0;
            foreach (int i in a.UsedIndices())
            {
                var m = ModelAnimation.Read(a.Read(i));
                Assert.NotEmpty(m.Tracks);
                Assert.DoesNotContain(m.Tracks, t => Array.Exists(t.Keys, k => MathF.Abs(k.Rotation.Length() - 1) > 0.01f));
                if (m.Loop is { } l) Assert.InRange(l.BackMs, 0, l.AtMs - 1);
                n++;
            }
            Assert.Equal(857, n);
        }

        [Fact]
        public void WalkingLoopsAndCarriesForward()
        {
            using var a = FlxArchive.Open(Static("anim.flx"));
            var walk = ModelAnimation.Read(a.Read(NpcMotion.WalkCasual));
            Assert.Equal("walkcasual_npc", walk.Name);
            Assert.InRange(walk.ForwardSpeed, 90, 100);
            var (at, back) = walk.Loop.Value;
            Assert.Equal(300, walk.Wrap(300));
            Assert.Equal(back + 10, walk.Wrap(at + 10), 3);
            Assert.Equal(back + 10, walk.Wrap(at + 5 * (at - back) + 10), 3);
            var take = ModelAnimation.Read(a.Read(542));
            Assert.Null(take.Loop);
            Assert.Equal(1533, take.EndMs);
            Assert.Equal(take.Milliseconds, take.Wrap(99999));
        }

        [Fact]
        public void APoseMovesTheLimbsAndKeepsTheTriangles()
        {
            using var s = FlxArchive.Open(Static("sappear.flx"));
            using var a = FlxArchive.Open(Static("anim.flx"));
            var man = s.Read(3222);
            var walk = ModelAnimation.Read(a.Read(NpcMotion.WalkCasual));
            var standing = SappearModel.Triangles(man);
            var one = SappearModel.Triangles(man, 0, walk, 900);
            var two = SappearModel.Triangles(man, 0, walk, 1400);
            Assert.Equal(standing.Count, one.Count);
            float Most(List<ModelTriangle> x, List<ModelTriangle> y) => x.Zip(y, (p, q) => Vector3.Distance(p.P0, q.P0)).Max();
            Assert.InRange(Most(one, two), 10, 200);         // a leg swings, nothing flies off
            // limbs keep their size: each triangle's sides are as long as before
            for (int i = 0; i < one.Count; i++)
                Assert.Equal(Vector3.Distance(standing[i].P0, standing[i].P1), Vector3.Distance(one[i].P0, one[i].P1), 0.05f);
        }

        [Fact]
        public void BrokenAnimationsAreRefused()
        {
            using var a = FlxArchive.Open(Static("anim.flx"));
            var r = a.Read(NpcMotion.Breathe);
            foreach (int n in new[] { 0, 10, 40, 200, r.Length - 1 })
                Assert.Throws<InvalidDataException>(() => ModelAnimation.Read(r.AsSpan(0, n).ToArray()));
        }

        [Fact]
        public void GesturesAreNumberedAsInTheGame()
        {
            Assert.Equal(258, NpcMotion.Gesture(0));
            Assert.Equal(301, NpcMotion.Gesture(41));
            Assert.Equal(326, NpcMotion.Gesture(64));
            Assert.Equal(340, NpcMotion.Gesture(65));
            Assert.Equal(327, NpcMotion.Gesture(74));
            Assert.Equal(460, NpcMotion.Gesture(90));
            Assert.Equal(1112, NpcMotion.Gesture(116));
            Assert.Equal(426, NpcMotion.Gesture(120));
            Assert.Equal(0, NpcMotion.Gesture(121));
            Assert.Equal(533, NpcMotion.ReachFor(NpcMotion.Reach.Take, 0));
            Assert.Equal(564, NpcMotion.ReachFor(NpcMotion.Reach.Put, 1.2));
        }

        [Fact]
        public void EveryShippedScheduleReads()
        {
            var all = NpcSchedules.Load(Static("activity.flx"));
            Assert.Equal(215, all.Count);
            Assert.All(all.Values.SelectMany(s => s).SelectMany(s => s.Entries), e => Assert.InRange(e.Tag, 0, 12));
        }
    }
}
