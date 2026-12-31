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

        static void SameWhenPosed(byte[] was, byte[] now, ModelAnimation a, float within)
        {
            foreach (double ms in new[] { 0, a.Milliseconds * 0.4, a.Milliseconds })
            {
                // each limb's corners, in whatever order the faces are now
                var x = SappearModel.Triangles(was, 0, a, ms).ToLookup(t => (t.Limb, t.Texture));
                var y = SappearModel.Triangles(now, 0, a, ms).ToLookup(t => (t.Limb, t.Texture));
                Assert.Equal(x.Select(g => (g.Key, g.Count())).Order(), y.Select(g => (g.Key, g.Count())).Order());
                foreach (var g in x)
                    foreach (var t in g)
                        Assert.True(y[g.Key].Any(u => ((u.P0 + u.P1 + u.P2) - (t.P0 + t.P1 + t.P2)).Length() < 3 * within), $"a face of limb {g.Key.Limb} is not where it was at {ms:0} ms");
            }
        }

        [Theory]
        [InlineData(598, 174)]         // the Avatar walks
        [InlineData(1163, 837)]        // a dragon
        [InlineData(2368, 0)]          // a spider, with any animation made for it
        public void A_model_with_limbs_is_built_as_it_was(int model, int number)
        {
            using var sap = FlxArchive.Open(Static("sappear.flx"));
            using var anim = FlxArchive.Open(Static("anim.flx"));
            var body = sap.Read(model);
            if (number == 0) number = AnimationList.Read(Static("anim.flx")).First(e => e.Suits(SappearModel.LimbPlaces(body))).Number;
            var a = ModelAnimation.Read(anim.Read(number));
            var direct = SappearWriter.BuildLimbs(SappearModel.Triangles(body), body);
            SameWhenPosed(body, direct, a, 0.02f);
            Assert.Equal(SappearModel.LimbIds(body), SappearModel.LimbIds(direct));
            var notes = new List<string>();
            var through = GltfModel.Build(GltfModel.ExportAnimated(body, model, a, null), null, n => n == model ? body : null, notes);
            SameWhenPosed(body, through, a, 0.05f);
            Assert.Empty(notes);
        }

        /// <summary>Takes the materials' own values out of a .glb, as Blender does unless told to keep them.</summary>
        static byte[] WithoutExtras(byte[] glb, Action<System.Text.Json.Nodes.JsonObject> change = null)
        {
            int n = BitConverter.ToInt32(glb, 12);
            var root = System.Text.Json.Nodes.JsonNode.Parse(glb.AsSpan(20, n)).AsObject();
            foreach (var m in root["materials"].AsArray()) m.AsObject().Remove("extras");
            change?.Invoke(root);
            var text = System.Text.Encoding.UTF8.GetBytes(root.ToJsonString()).ToList();
            while (text.Count % 4 != 0) text.Add(32);
            var made = glb.Take(12).Concat(BitConverter.GetBytes(text.Count)).Concat(glb.Skip(16).Take(4)).Concat(text).Concat(glb.Skip(20 + n)).ToArray();
            BitConverter.GetBytes(made.Length).CopyTo(made, 8);
            return made;
        }

        [Fact]
        public void Textures_are_told_by_the_materials_names_alone()
        {
            using var sap = FlxArchive.Open(Static("sappear.flx"));
            using var anim = FlxArchive.Open(Static("anim.flx"));
            var body = sap.Read(1163);
            var a = ModelAnimation.Read(anim.Read(837));
            var glb = WithoutExtras(GltfModel.ExportAnimated(body, 1163, a, null));
            var made = SappearModel.Triangles(GltfModel.Build(glb, null, n => body));
            Assert.Equal(SappearModel.Triangles(body).GroupBy(t => t.Texture).Select(g => (g.Key, g.Count())).Order(), made.GroupBy(t => t.Texture).Select(g => (g.Key, g.Count())).Order());
            Assert.Contains(made, t => t.Texture >= 0);
            // a texture that this model does not have, on a copied material
            glb = WithoutExtras(glb, r => r["materials"][0]["name"] = "u9_tex1231_f0.001");
            Assert.Contains(SappearModel.Triangles(GltfModel.Build(glb, null, n => body)), t => t.Texture == 1231);
        }

        [Fact]
        public void An_event_after_the_end_is_brought_back()
        {
            using var sap = FlxArchive.Open(Static("sappear.flx"));
            using var anim = FlxArchive.Open(Static("anim.flx"));
            var a = ModelAnimation.Read(anim.Read(172));
            var late = a.With(a.Tracks, a.Events.Select(e => e with { Ms = e.Ms * 8 }).ToList());
            var notes = new List<string>();
            var made = GltfModel.ImportAnimation(GltfModel.ExportAnimated(sap.Read(598), 598, a, null), sap.Read(598), late, null, notes);
            Assert.NotEmpty(made.Events);
            Assert.All(made.Events, e => Assert.InRange(e.Ms, 0, made.Milliseconds));
            Assert.Contains(notes, n => n.Contains("after the end"));
        }
    }
}
