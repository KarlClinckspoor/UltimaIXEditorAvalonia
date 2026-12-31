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
    public class AnimationEditTests
    {
        static string Static(string name)
        {
            var root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root ?? Environment.GetEnvironmentVariable("U9_GAMEDATA");
            Assert.SkipWhen(root == null, "no gamedata");
            return GamePaths.Find(root, "static/" + name);
        }

        [Fact]
        public void Every_animation_of_the_game_is_written_as_it_was_read()
        {
            using var anim = FlxArchive.Open(Static("anim.flx"));
            int n = 0;
            foreach (int i in anim.UsedIndices())
            {
                var r = anim.Read(i);
                Assert.True(r.AsSpan().SequenceEqual(ModelAnimation.Read(r).Write()), $"animation {i} came out different");
                n++;
            }
            Assert.Equal(857, n);
        }

        [Theory]
        [InlineData(3303, 172)]
        [InlineData(3303, 596)]        // falls over: the root moves
        [InlineData(3303, 174)]
        [InlineData(1163, 837)]        // a dragon, whose root is another limb
        public void An_animation_comes_back_through_gltf_as_it_was(int model, int number)
        {
            using var sap = FlxArchive.Open(Static("sappear.flx"));
            using var anim = FlxArchive.Open(Static("anim.flx"));
            var body = sap.Read(model);
            var a = ModelAnimation.Read(anim.Read(number));
            var glb = GltfModel.ExportAnimated(body, model, a, null);
            Assert.Equal(model, GltfModel.ModelOf(glb));
            var notes = new List<string>();
            var b = GltfModel.ImportAnimation(glb, body, a, null, notes);
            Assert.Empty(notes);
            Assert.Equal(a.FrameCount, b.FrameCount);
            Assert.Equal(a.Events, b.Events);
            Assert.Equal(a.Tracks.Select(t => (t.Limb, t.Name, t.Keys.Length)), b.Tracks.Select(t => (t.Limb, t.Name, t.Keys.Length)));
            foreach (double ms in new[] { 0, a.Milliseconds * 0.37, a.Milliseconds * 0.8, a.Milliseconds })
            {
                var was = SappearModel.Triangles(body, 0, a, ms);
                var now = SappearModel.Triangles(body, 0, b, ms);
                Assert.True(was.Zip(now, (x, y) => (x.P0 - y.P0).Length()).Max() < 0.1f, $"a corner moved at {ms:0} ms");
                Assert.True((AnimationList.Way(a, body, ms) - AnimationList.Way(b, body, ms)).Length() < 0.05f);
            }
            Assert.Equal(b.Write(), ModelAnimation.Read(b.Write()).Write());
        }
    }
}
