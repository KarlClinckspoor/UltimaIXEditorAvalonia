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

        static ModelAnimation Get(int number) { using var anim = FlxArchive.Open(Static("anim.flx")); return ModelAnimation.Read(anim.Read(number)); }

        static float Apart(byte[] body, ModelAnimation a, double atA, ModelAnimation b, double atB) =>
            SappearModel.Triangles(body, 0, a, atA).Zip(SappearModel.Triangles(body, 0, b, atB), (x, y) => (x.P0 - y.P0).Length()).Max();

        [Theory]
        [InlineData(173, 2)]
        [InlineData(173, 0.5)]
        [InlineData(596, 1.3)]
        public void Another_speed_moves_the_same_way_in_another_time(int number, double speed)
        {
            using var sap = FlxArchive.Open(Static("sappear.flx"));
            var body = sap.Read(3303);
            var a = Get(number);
            var b = ModelAnimation.Read(AnimationEditing.Speed(a, speed).Write());
            Assert.InRange(b.Milliseconds, a.Milliseconds / speed - 34, a.Milliseconds / speed + 34);
            Assert.All(b.Tracks, t => Assert.Equal(b.FrameCount, t.Keys.Length));
            foreach (double f in new[] { 0, 0.25, 0.5, 0.9, 1 }) Assert.InRange(Apart(body, a, f * a.Milliseconds, b, f * b.Milliseconds), 0, 6);
            Assert.Equal(a.Events.Select(e => e.Kind), b.Events.Select(e => e.Kind));
            Assert.All(b.Events, e => Assert.InRange(e.Ms, 0, b.Milliseconds));
            Assert.Equal(a.Loop == null, b.Loop == null);
            if (a.Loop is { } l) Assert.InRange(b.Loop.Value.BackMs, l.BackMs / speed - 34, l.BackMs / speed + 34);
        }

        [Fact]
        public void Every_animation_can_be_made_faster_and_cut()
        {
            using var anim = FlxArchive.Open(Static("anim.flx"));
            foreach (int i in anim.UsedIndices())
            {
                var a = ModelAnimation.Read(anim.Read(i));
                if (a.FrameCount < 4) continue;
                var fast = AnimationEditing.Speed(a, 1.5);
                var part = AnimationEditing.Cut(a, a.Milliseconds * 0.3, a.Milliseconds, out _);
                foreach (var b in new[] { fast, part })
                {
                    Assert.True(a.Loop == null == (b.Loop == null), $"{i} {a.Name} {string.Join(" ", a.Events)} -> {string.Join(" ", b.Events)}");
                    Assert.Equal(b == fast ? a.Events.Count(e => e.Ms > a.Milliseconds) : 0, b.Events.Count(e => e.Ms > b.Milliseconds));
                    Assert.Equal(b.Write(), ModelAnimation.Read(b.Write()).Write());
                }
                var whole = AnimationEditing.Cut(a, 0, a.Milliseconds, out int lost);
                Assert.Equal(0, lost);
                Assert.Equal(a.FrameCount, whole.FrameCount);
                Assert.InRange(whole.Events.Count, a.Events.Count(e => e.Ms <= a.Milliseconds), a.Events.Count);
            }
        }

        [Fact]
        public void A_part_is_kept_with_its_events_and_begins_where_the_object_stands()
        {
            var run = Get(173);      // steps at 300, 699 and 1066 ms, back to 400 at 1133
            var part = AnimationEditing.Cut(run, 400, 1133, out int lost);
            Assert.Equal(1, lost);
            Assert.Equal(new[] { 4, 4, 1 }, part.Events.Select(e => e.Kind));
            Assert.Equal(299, part.Events[0].Ms);
            Assert.Equal((part.Milliseconds, 0), part.Loop);
            Assert.InRange((run.At(1, 0).Value.Position - part.At(1, 0).Value.Position).Length(), 0, 0.01f);
            var way = run.At(1, 400).Value.Position - run.At(1, 0).Value.Position;
            var was = run.At(1, 900).Value.Position - way - part.At(1, 500).Value.Position;
            Assert.InRange(was.Length(), 0, 0.5f);
            Assert.Throws<InvalidDataException>(() => AnimationEditing.Cut(run, 400, 410, out _));
        }

        [Fact]
        public void Events_are_added_moved_and_taken_away()
        {
            var a = Get(173);
            var b = AnimationEditing.Add(a, new(5000, 2, 994));
            Assert.Equal(a.Milliseconds, b.Events.Single(e => e.Value == 994).Ms);       // one after the end would never come
            int i = b.Events.ToList().FindIndex(e => e.Value == 994);
            b = AnimationEditing.Put(b, i, b.Events[i] with { Ms = 100 });
            Assert.Equal((100, 994), (b.Events[0].Ms, b.Events[0].Value));
            Assert.Equal(a.Events, AnimationEditing.Remove(b, 0).Events);
            var r = AnimationEditing.Repeat(a, 1000, 200);
            Assert.Equal((1000, 200), r.Loop);
            Assert.Single(r.Events, e => e.Kind == ModelAnimation.LoopEvent);
            Assert.Throws<InvalidDataException>(() => AnimationEditing.Repeat(a, 200, 1000));
        }

        [Fact]
        public void A_change_is_undone_saved_and_put_back_and_a_linked_file_stays()
        {
            string dir = Directory.CreateTempSubdirectory("u9anim").FullName, shipped = Static("anim.flx"), path = Path.Combine(dir, "anim.flx");
            try
            {
                Assert.SkipWhen(OperatingSystem.IsWindows(), "links need rights there");
                File.CreateSymbolicLink(path, shipped);
                var size = new FileInfo(shipped).Length;
                using var store = new AnimationStore(path);
                var ed = new MapEditor(0, null, null, null, null, null) { Animations = store };
                var heard = new List<int>();
                ed.AnimationEdited += heard.Add;
                var was = store.Read(173);
                var fast = AnimationEditing.Speed(ModelAnimation.Read(was), 2).Write();
                Assert.True(ed.ChangeAnimation(173, fast, "change the speed of"));
                Assert.False(ed.ChangeAnimation(173, fast, "change the speed of"));
                Assert.True(ed.HasChanges);
                ed.Undo();
                Assert.Equal(was, store.Read(173));
                Assert.False(ed.HasChanges);
                ed.Redo();
                Assert.Equal(new[] { 173, 173, 173 }, heard);
                Assert.Equal(new[] { path }, ed.Save(null, null));
                Assert.False(ed.HasChanges);
                Assert.Null(new FileInfo(path).LinkTarget);
                Assert.Equal(size, new FileInfo(shipped).Length);
                using (var a = FlxArchive.Open(path)) { Assert.Equal(fast, a.Read(173)); Assert.Equal(store.Read(174), a.Read(174)); }
                Assert.Equal(was, store.Original(173));
                Assert.True(ed.ChangeAnimation(173, store.Original(173), "put back"));
                Assert.Throws<InvalidOperationException>(() => ed.ChangeAnimation(7999, fast, "x"));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
