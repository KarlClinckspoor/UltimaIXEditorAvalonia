using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class AnimationListTests
    {
        static string Root()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            return root;
        }
        static string File(string name) => GamePaths.Find(Root(), "static/" + name);

        static AnimationEntry Entry(params (int, float)[] bones) => new(1, "made", "", 100, false, bones.ToDictionary(b => b.Item1, b => new Vector3(b.Item2, 0, 0)));

        [Fact]
        public void An_animation_suits_a_body_with_the_same_limbs_as_long()
        {
            var a = Entry((1, 0), (2, 5), (3, 10), (4, 10), (5, 10));
            Dictionary<int, Vector3> Body(float length, params int[] limbs) => limbs.ToDictionary(l => l, l => new Vector3(length, 0, 0));
            Assert.True(a.Suits(Body(10, 1, 2, 3, 4, 5, 6)));
            Assert.True(a.Suits(Body(11, 1, 2, 3, 4, 5)));
            Assert.False(a.Suits(Body(20, 1, 2, 3, 4, 5)));       // longer limbs
            Assert.False(a.Suits(Body(10, 3, 4)));                // too few of them
            Assert.False(a.Suits(Body(10, 1, 2)));                // only those that are moved
            Assert.False(a.Suits(new Dictionary<int, Vector3>()));
        }

        [Fact]
        public void Events_are_named_and_those_without_effect_are_not()
        {
            string Say(int kind, int value) => AnimationList.Say(new ModelAnimation.Event(0, kind, value));
            Assert.Equal("back to 0.50 s", AnimationList.Say(new ModelAnimation.Event(900, 1, 15)));
            Assert.Equal("stays as it is", Say(1, 260));
            Assert.Equal("the end", Say(2, 999));
            Assert.Equal("blow or touch (3)", Say(2, 3));
            Assert.Null(Say(8, 1));
            Assert.Null(Say(2, 998));
        }

        [Fact]
        public void Each_body_of_the_game_gets_the_animations_of_its_own_kind()
        {
            var all = AnimationList.Read(File("anim.flx"));
            Assert.Equal(857, all.Count);
            using var sap = FlxArchive.Open(File("sappear.flx"));
            string[] Kinds(int model) => all.Where(a => a.Suits(SappearModel.LimbPlaces(sap.Read(model)))).Select(a => a.Kind).Distinct().OrderBy(k => k).ToArray();
            Assert.Equal(new[] { "dragon" }, Kinds(1163));
            Assert.Contains("humanoid", Kinds(3303));
            Assert.DoesNotContain("wolf", Kinds(3303));
            Assert.DoesNotContain("dragon", Kinds(3303));
            // what characters stand and walk with is made for them
            var types = TypeTable.Load(File("types.dat"));
            var npcs = new SceneFiles(Root()).Npcs;
            int right = 0, wrong = 0;
            for (int t = 1; t < npcs.Count; t++)
            {
                var (idle, walk) = NpcMotion.Of(npcs.ControllerOf(t), npcs.IsFemale(t));
                if (idle == 0 || types[t].DefaultModel <= 0 || !sap.Has(types[t].DefaultModel)) continue;
                var limbs = SappearModel.LimbPlaces(sap.Read(types[t].DefaultModel));
                if (limbs.Count < 3) continue;
                foreach (int n in new[] { idle, walk }) if (all.First(a => a.Number == n).Suits(limbs)) right++; else wrong++;
            }
            Assert.True(right > 300 && wrong * 20 < right, $"{right} suit, {wrong} do not");
        }

        [Fact]
        public void The_dying_stay_on_the_ground_and_a_climber_ends_above_it()
        {
            using var sap = FlxArchive.Open(File("sappear.flx"));
            using var anim = FlxArchive.Open(File("anim.flx"));
            var man = sap.Read(3303);
            float Lowest(int number, double part)
            {
                var a = ModelAnimation.Read(anim.Read(number));
                return SappearModel.Triangles(man, 0, a, part * a.EndMs).Min(t => Math.Min(t.P0.Z, Math.Min(t.P1.Z, t.P2.Z))) + AnimationList.Way(a, man, part * a.EndMs).Z;
            }
            foreach (int death in new[] { 597, 599, 600, 601, 602, 603, 604 })
                foreach (double part in new[] { 0, 0.3, 0.6, 1 }) Assert.InRange(Lowest(death, part), -14, 6);
            Assert.InRange(Lowest(245, 1), 160, 190);
        }

        [Fact]
        public void The_picture_of_a_model_moves_with_its_animation()
        {
            using var sap = FlxArchive.Open(File("sappear.flx"));
            using var anim = FlxArchive.Open(File("anim.flx"));
            var man = sap.Read(3222);
            var walk = ModelAnimation.Read(anim.Read(NpcMotion.Walk));
            var box = AnimationList.Box(man, 0, walk, false);
            byte[] At(double ms, Vector3 shift = default) => ModelThumbnail.Render(man, null, 64, zoom: 1, samples: 1, animation: walk, ms: ms, box: box, shift: shift);
            Assert.NotEqual(At(0), At(400));
            Assert.Equal(At(400), At(400));
            Assert.NotEqual(At(400), At(400, new Vector3(0, -40, 0)));
            // its way: forward is -y, further as time goes on; and the box grows by it
            Assert.True(AnimationList.Way(walk, man, 900).Y < AnimationList.Way(walk, man, 100).Y - 50);
            var far = AnimationList.Box(man, 0, walk, true).Value;
            Assert.True(far.High.Y - far.Low.Y > box.Value.High.Y - box.Value.Low.Y + 50);
        }
    }
}
