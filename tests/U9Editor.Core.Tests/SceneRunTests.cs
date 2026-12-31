using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Text;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class SceneRunTests
    {
        static string Root()
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            Assert.SkipWhen(g == null, "Ultima IX game data not found");
            return g.Root;
        }

        static readonly Lazy<(SceneFiles Files, TriggerScripts Scripts, TypeTable Types)> game = new(() =>
            (new SceneFiles(Root()), TriggerScripts.Load(GamePaths.Find(Root(), "static/triggers.flx")), TypeTable.Load(GamePaths.Find(Root(), "static/types.dat"))));

        static (SceneRun Run, CameraPath Path) Scene(int map, int type, int link, Action<TriggerScripts> change = null)
        {
            string root = Root();
            var scripts = change == null ? game.Value.Scripts : TriggerScripts.Load(GamePaths.Find(root, "static/triggers.flx"));
            change?.Invoke(scripts);
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed." + map), ObjectFileKind.Nonfixed);
            var space = new MapSpace(1024, 1024);
            var path = Cutscenes.Find(nf, scripts, space).First(p => p.Starter.Type == type && p.Starter.Link == link);
            return (SceneRun.Of(path, game.Value.Files.World(map, nf, scripts, space, game.Value.Types)), path);
        }

        [Fact]
        public void ATrackCanBeReadForwardsAndBackwards()
        {
            var t = new SceneTrack<float>(1);
            t.Add(100, 200, f => (float)f * 10);
            t.Set(400, 7);
            Assert.Equal(1, t.At(99));
            Assert.Equal(5, t.At(150));
            Assert.Equal(10, t.At(300));
            Assert.Equal(7, t.At(1000));
            Assert.Equal(5, t.At(150));
            t.Set(120, 3);          // what was to come later is replaced
            Assert.Equal(3, t.At(1000));
            Assert.Equal(1, t.At(110), 3);
        }

        [Fact]
        public void TheOpeningOnEarthKeepsItsCameraMovesAndTheAnkhSpeaks()
        {
            var (run, path) = Scene(14, 1094, 1504);
            Assert.True(run.CameraAgrees(path));
            // the Ankh by the bed wakes the Avatar with Hawkwind's voice, one line after another
            Assert.Equal(new[] { 4164, 4166, 4167, 4168, 4169 }, run.Lines.Select(l => l.Line));
            Assert.Equal(10500, run.Lines[0].StartMs);
            Assert.All(run.Lines, l => Assert.Equal((3656, 98), (l.Actor.Source.Type, l.Actor.Source.Link)));
            for (int i = 1; i < run.Lines.Count; i++) Assert.Equal(run.Lines[i - 1].EndMs, run.Lines[i].StartMs);
        }

        [Fact]
        public void HairamSpeaksWhileTheHellhoundRuns()
        {
            var (run, path) = Scene(43, 1094, 5);
            Assert.True(run.CameraAgrees(path));
            Assert.Equal(new[] { 5645, 5646, 5647, 5648 }, run.Lines.Select(l => l.Line));
            Assert.Equal(new[] { 8000, 12000, 20000, 28000 }, run.Lines.Select(l => l.StartMs));
            Assert.All(run.Lines, l => { Assert.Equal(96, l.Speaker); Assert.InRange(l.EndMs - l.StartMs, 1000, 3000); });
            var hound = run.Actors.Single(a => a.Source?.Type == 47 && a.Source.Link == 10);
            Assert.False(hound.At(0).Shown);
            Assert.True(hound.At(20000).Shown);
            Assert.Equal(hound.At(20000).Position, hound.At(24000).Position);
            var running = hound.At(29500);
            Assert.NotEqual(hound.At(24000).Position, running.Position);
            Assert.NotEqual(hound.At(24000).Animation, running.Animation);
            // the character himself is not in the map's file: the game puts him there
            var hairam = run.Actors.Single(a => a.Source?.Type == 96);
            Assert.Equal(63.0, hairam.At(0).Position.X / 128, 0.1);
            Assert.True(hairam.At(0).Shown);
        }

        [Fact]
        public void WhoComesLaterInTheStoryIsHeard()
        {
            var (run, _) = Scene(52, 1094, 15);
            Assert.Equal(new[] { 1, 161 }, run.Elsewhere);
            Assert.Equal(new[] { 1555, 1556, 1557, 1558, 1559, 1560 }, run.Lines.Select(l => l.Line));
            Assert.All(run.Lines, l => Assert.Null(l.Actor));
        }

        /// <summary>A lever that goes one way the first time and the other the next: only one of them is a run.</summary>
        [Fact]
        public void AScriptTakesOneSideOfATest()
        {
            var (run, path) = Scene(16, 1111, 69);
            Assert.True(run.Shots.Count < path.Shots.Count);
            Assert.NotEmpty(run.Shots);
        }

        [Fact]
        public void ObjectsMoveTurnGrowAndComeBack()
        {
            // commands added to the opening's first script, for the object that starts it
            const int self = 1094;
            TriggerOp Op(int command, int b) => new((ushort)command, self, (ushort)b);      // any link
            var (run, _) = Scene(14, 1094, 1504, s =>
            {
                const int slot = 6323;      // runs once; its SF1, 6324, runs again when a slide or turn ends
                s.Set(slot, s[slot].Where(x => x.Command != TriggerOp.End).Concat(new[]
                {
                    Op(0x2E, 10 << 9 | 0x10),               // slide 160 units up, less one step of 4: 3.9 s
                    Op(0x22, 2 << 11 | 90),                 // a quarter turn in 1 s
                    Op(0x42, 200),                          // twice its size
                    new TriggerOp(0x10FF, 0, 0),
                }).ToArray());
            });
            var a = run.Actors.Single(x => x.Source?.Type == self && x.Source.Link == 1504);
            var p0 = a.At(-1);
            Assert.Equal(p0.Position.Z + 80, a.At(2000).Position.Z, 1f);
            Assert.Equal(p0.Position.Z + 156, a.At(9000).Position.Z, 0.5f);
            var x = Vector3.Transform(Vector3.UnitX, a.At(2000).Rotation);
            Assert.Equal(1, Vector3.Dot(x, Vector3.Transform(Vector3.UnitY, p0.Rotation)), 0.001f);
            Assert.Equal(new Vector3(2), a.At(10).Scale);
            Assert.Equal(p0.Position, a.At(-1).Position);       // and back
        }

        /// <summary>The opening, its first script ending with more commands (for objects of a class nearby).</summary>
        static (SceneRun Run, CameraPath Path) OpeningWith(params (int Command, int Type, int B)[] more) => Scene(14, 1094, 1504, s =>
            s.Set(6323, s[6323].Where(x => x.Command != TriggerOp.End)
                .Concat(more.Select(m => new TriggerOp((ushort)m.Command, (ushort)m.Type, (ushort)m.B))).Append(new TriggerOp(0x10FF, 0, 0)).ToArray()));

        [Fact]
        public void WhatVanishesWithASoundIsHiddenAtOnce()
        {
            Root();
            var (run, _) = OpeningWith((0x09, game.Value.Types[807].Usecode, 0x30));      // scripts name classes
            var a = run.Actors.First(x => x.Source?.Type == 807 && x.Touched);
            Assert.Contains(run.Events, e => e.Actor == a && e.Kind == SceneEventKind.Sound && e.Text == "Attack 2" && e.Ms == 0);
            Assert.False(a.At(100).Shown);
            Assert.False(a.At(3100).Shown);
        }

        static SceneSoundtrack Sound((SceneRun Run, CameraPath Path) s, int map, bool voices, bool sounds)
        {
            var nf = s.Path.Starter.Map;
            return new SceneSoundtrack(s.Run, s.Path, game.Value.Files.World(map, nf, game.Value.Scripts, new MapSpace(1024, 1024), game.Value.Types), game.Value.Files, Math.Max(s.Path.TotalMs, s.Run.EndMs), voices, sounds);
        }

        static int Loudest(SceneSoundtrack t, double from, double to) =>
            t.Samples[(2 * (int)(from * SceneSoundtrack.Rate))..(2 * (int)(to * SceneSoundtrack.Rate))].Max(v => Math.Abs((int)v));

        [Fact]
        public void VoicesAreHeardWhenTheirLinesAreSaid()
        {
            var t = Sound(Scene(43, 1094, 5), 43, true, true);
            Assert.Equal(34 * SceneSoundtrack.Rate, t.Samples.Length / 2, 2.0);
            Assert.Equal(0, Loudest(t, 0, 7.9));
            foreach (double at in new[] { 8.0, 12, 20, 28 }) Assert.InRange(Loudest(t, at, at + 1.2), 3000, 32767);
            Assert.Equal(0, Loudest(t, 15, 19.9));
            Assert.Equal(44 + 4 * 6 * SceneSoundtrack.Rate, t.Wav(28000).Length, 8.0);
            Assert.Equal(0, Loudest(Sound(Scene(43, 1094, 5), 43, false, true), 0, 33.9));
        }

        [Fact]
        public void SoundsStartLoopAndStopOnTheirChannel()
        {
            // sound 14 (2.3 s) in a loop on channel 2 for as long as another does not take the channel
            var with = Sound(OpeningWith((0x4C, 0, 2 << 13 | 14)), 14, false, true);
            var without = Sound(OpeningWith(), 14, false, true);
            double Sum(SceneSoundtrack t, double from, double to) { double s = 0; for (int i = 2 * (int)(from * 22050); i < 2 * (int)(to * 22050); i++) s += Math.Abs((int)t.Samples[i]); return s; }
            Assert.True(Sum(with, 8, 10.4) > Sum(without, 8, 10.4) * 1.5 + 1e6);
            var ended = Sound(OpeningWith((0x4C, 0, 2 << 13 | 14), (0x4D, 0, 2 << 13)), 14, false, true);
            Assert.Equal(without.Samples, ended.Samples);
        }

        [Fact]
        public void EveryTalkLineHasItsTextAndTheVoiceOfItsSpeaker()
        {
            string root = Root();
            var text = TextTable.Load(GamePaths.Find(root, "static/text.flx"));
            var clips = SpeechTable.ReadHeaders(GamePaths.Find(root, "sound/speech.flx")).ToDictionary(c => c.Record);
            string Plain(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            var npcs = NpcTable.Load(GamePaths.Find(root, "runtime/npc.flx"));
            int lines = 0;
            foreach (var s in SceneTalk.All.SelectMany(t => t.Steps).Where(s => s.Line > 0).DistinctBy(s => s.Line))
            {
                Assert.False(string.IsNullOrEmpty(text[s.Line]) || TextTable.IsMarker(text[s.Line]));
                Assert.Equal(Plain(npcs[s.Speaker].Name), Plain(clips[s.Line].Speaker));
                lines++;
            }
            Assert.Equal(581, lines);
        }

        [Fact]
        public void TheStageShowsAMomentAndLeavesTheMapAlone()
        {
            string root = Root();
            var nf = ObjectMap.Load(GamePaths.Find(root, "runtime/nonfixed.43"), ObjectFileKind.Nonfixed);
            var fx = ObjectMap.Load(GamePaths.Find(root, "static/fixed.43"), ObjectFileKind.Fixed);
            var before = (byte[])nf.Data.Clone();
            var space = new MapSpace(128, 128);
            var objects = SceneObjects.Build(fx, nf, space, null);
            using var sap = FlxArchive.Open(GamePaths.Find(root, "static/sappear.flx"));
            using var bmp = FlxArchive.Open(GamePaths.Find(root, "static/bitmap16.flx"));
            var models = ModelScene.Build(objects, space, game.Value.Types, sap.Read, i => i < bmp.Count ? bmp.Read(i) : null);
            var path = Cutscenes.Find(nf, game.Value.Scripts, space).First(p => p.Starter.Type == 1094 && p.Starter.Link == 5);
            var run = SceneRun.Of(path, game.Value.Files.World(43, nf, game.Value.Scripts, space, game.Value.Types));
            var stage = new SceneStage(run, objects, models, space, game.Value.Files.Animation);
            Assert.Contains(stage.Unseen, o => o.Source.Type == CameraPoint.Type);
            var target = path.Sample(29500).Target;
            var one = stage.At(29500, target).Alone;
            var two = stage.At(29700, target).Alone;
            Assert.Contains(one, d => d.Vertices.Length > 0 && d.ObjectId == -1);               // Hairam
            Assert.Equal(one.Count, two.Count);
            Assert.Contains(one, d => two.All(t => !t.Vertices.SequenceEqual(d.Vertices)));      // someone's limbs moved
            Assert.Empty(stage.At(29700, target).Instances);                                     // nothing new the second time
            Assert.Single(stage.LinesAt(29000));
            Assert.Equal(before, nf.Data);
        }
    }
}
