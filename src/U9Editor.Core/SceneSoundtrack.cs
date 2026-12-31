using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using U9.Formats.Sound;

namespace U9Editor.Core
{
    /// <summary>
    /// What is heard while a scene plays, mixed into one piece: voices, the sounds and music its scripts start. As in the game
    /// the ear is at the camera (u9.exe 0x53AE60), and a sound with a place has full volume within its template's near
    /// distance, then near / distance of it, and nothing beyond the far distance. Left and right are only approximate.
    /// </summary>
    public sealed class SceneSoundtrack
    {
        public const int Rate = 22050;
        const int Block = 441;                                      // 20 ms: how often volume and side follow what moves
        const float VoiceVolume = 0.8f, MusicVolume = 0.75f;        // Options.ini as the game ships it
        const float UnitsPerMetre = 64, FlatFalloff = 2200;
        /// <summary>The time of day for sounds that have hours: scenes do not say it.</summary>
        const int Hour = 12;

        readonly float[] mix;
        readonly SceneFiles files;
        readonly CameraPath camera;
        readonly SceneWorld world;
        readonly Dictionary<int, SceneFiles.Sound> effects = new();

        /// <summary>The whole scene, left and right interleaved.</summary>
        public short[] Samples { get; }
        /// <summary>What was heard: when, what, and its loudest volume (0 to 1).</summary>
        public List<(double Ms, string Name, float Volume)> Heard { get; } = new();

        public SceneSoundtrack(SceneRun run, CameraPath camera, SceneWorld world, SceneFiles files, double milliseconds, bool voices = true, bool sounds = true)
        {
            this.camera = camera; this.world = world; this.files = files;
            mix = new float[2 * (int)(milliseconds * Rate / 1000 + 1)];
            if (voices)
                foreach (var l in run.Lines)
                    if (files.VoiceSamples(l.Line) is { } v) Add(v, l.StartMs, l.EndMs, false, 1, _ => (VoiceVolume, VoiceVolume));
            if (sounds) AddSounds(run);
            Samples = new short[mix.Length];
            for (int i = 0; i < mix.Length; i++) Samples[i] = (short)Math.Clamp(mix[i], short.MinValue, short.MaxValue);
            mix = null;
        }

        /// <summary>The rest of the scene from a moment on, as the bytes of a WAV file.</summary>
        public byte[] Wav(double fromMs)
        {
            int at = 2 * (int)Math.Clamp(fromMs * Rate / 1000, 0, Samples.Length / 2);
            return U9.Formats.Text.MicroTalk.Wav(Samples[at..], Rate, 2);
        }

        void AddSounds(SceneRun run)
        {
            // moments in order; those of one moment as they came
            var events = run.Events.OrderBy(e => e.Ms).ToList();
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                double until = double.MaxValue;
                if (e.Kind == SceneEventKind.Music)
                {
                    // the last piece asked for is the one heard; it goes on in a loop
                    int fade = 0;
                    if (events.Skip(i + 1).FirstOrDefault(n => n.Kind == SceneEventKind.Music || n.Kind == SceneEventKind.StopMusic && n.Link == e.Link) is { } next) { until = next.Ms; fade = next.Extra; }
                    if (files.Music(e.Value) is not { } m) continue;
                    float Fade(double ms) => MusicVolume * (float)(Math.Clamp((ms - e.Ms) / Math.Max(1, e.Extra), 0, 1) * (ms < until ? 1 : Math.Clamp(1 - (ms - until) / Math.Max(1, fade), 0, 1)));
                    Add(m, e.Ms, until + fade, true, 1, ms => (Fade(ms), Fade(ms)));
                    continue;
                }
                if (e.Kind is not (SceneEventKind.Sound or SceneEventKind.LoopSound)) continue;
                bool loop = e.Kind == SceneEventKind.LoopSound;
                if (e.Actor == null && e.Text != null)
                {
                    // a spell's sound that is heard everywhere
                    if (Pick(e, new Random(HashCode(e))) is var (_, spell) && Effect(spell.Sample) is { } h)
                        Add(h, e.Ms, until, loop, 1, _ => (Math.Min(spell.Volume, 100) / 100f, Math.Min(spell.Volume, 100) / 100f));
                    continue;
                }
                if (e.Actor == null)
                {
                    if (e.Extra != 0 && events.Skip(i + 1).FirstOrDefault(n => n.Actor == null
                            && (n.Kind == SceneEventKind.StopSound ? n.Value == e.Extra : n.Kind is SceneEventKind.Sound or SceneEventKind.LoopSound && n.Extra == e.Extra)) is { } end) until = end.Ms;
                    if (Effect(e.Value) is { } s) Add(s, e.Ms, until, loop, 1, _ => (1, 1));
                    continue;
                }
                // an object has one sound at a time
                if (events.Skip(i + 1).FirstOrDefault(n => n.Actor == e.Actor && n.Kind is SceneEventKind.Sound or SceneEventKind.LoopSound or SceneEventKind.StopSound) is { } then) until = then.Ms;
                AddObjectSound(e, until, loop, new Random(HashCode(e)));
            }
        }

        /// <summary>The same scene sounds the same each time, although the game picks anew.</summary>
        static int HashCode(SceneEvent e) => unchecked(e.Ms * 31 + e.Value * 7919 + (e.Actor?.Source?.FileOffset ?? 0));

        void AddObjectSound(SceneEvent e, double until, bool loop, Random random)
        {
            if (Pick(e, random) is not var (t, s) || Effect(s.Sample) is not { } sound || s.Volume <= 0) return;
            double pitch = Math.Clamp(100 + (random.Next(2) == 0 ? -1 : 1) * (s.Pitch > 0 ? random.Next(s.Pitch) : 0), 70, 130) / 100.0;
            bool gone = false, vanishes = e.Text != null && SceneRun.VanishSounds.Contains(e.Text);
            Add(sound, e.Ms, until, loop, pitch, ms =>
            {
                var p = e.Actor.At(ms);
                if (!vanishes && (gone |= !p.Shown)) return null;      // what vanishes falls silent
                var (gain, side) = Place(t, p.Position, ms);
                gain *= Math.Min(s.Volume, 100) / 100f;
                return (gain * Math.Min(1, 1 - side), gain * Math.Min(1, 1 + side));
            });
        }

        (SoundTemplate, TemplateSound)? Pick(SceneEvent e, Random random)
        {
            if (files.Sounds is not { } all) return null;
            if (e.Text != null && e.Value == SceneRun.SpellSound)
            {
                var parts = e.Text.Split('/');
                return all.Named(parts[0]) is { } spell && spell.Pick(all.CategoryNamed(parts[1]), Hour, random) is { } found ? (spell, found) : null;
            }
            var o = e.Actor.Source;
            // a sound with a name is one of the object's own, or that of appearing or vanishing, from a template for these
            var t = e.Text != null && e.Value == SceneRun.LightSound ? all.Named("Torch")
                : e.Text != null && e.Value != SceneRun.OwnSound ? all.Named(SceneRun.AppearTemplate)
                : all.Of(o?.Map.PropertiesOf(o).Find(p => p.Id == 6)?.Offset32, e.Actor.Type, world.ClassOf(e.Actor.Type));
            int category = e.Text != null ? all.CategoryNamed(e.Text) : e.Value;
            return t?.Pick(category, Hour, random) is { } s ? (t, s) : null;
        }

        /// <summary>How loud something at a place is, and how far to the right (-1 to 1, halved so that both ears hear it).</summary>
        (float Gain, float Side) Place(SoundTemplate t, Vector3 position, double ms)
        {
            var view = new OrbitCamera();
            camera.Sample(ms).ApplyTo(view);
            var way = new Vector3(position.X / MapSpace.ObjectUnitsPerPoint, MapSpace.WorldYFromObject(position.Z), world.Space.WorldZ(position.Y / MapSpace.ObjectUnitsPerPoint)) - view.Eye;
            float units = way.Length() * MapSpace.ObjectUnitsPerPoint;
            float side = units < 1 ? 0 : 0.5f * Vector3.Dot(Vector3.Normalize(way), view.Right);
            if (!t.HasPlace) return (Math.Clamp((FlatFalloff - units) / (FlatFalloff - 10), 0, 1), side);
            float near = Math.Max(1, t.Near), far = Math.Max(near, t.Far), d = units / UnitsPerMetre;
            return (d > far ? 0 : d <= near ? 1 : near / d, side);
        }

        SceneFiles.Sound Effect(int record) => effects.TryGetValue(record, out var s) ? s : effects[record] = files.Effect(record);

        /// <summary>Mixes a sound in; the volume is asked for every 20 ms, null ends it.</summary>
        void Add(SceneFiles.Sound s, double fromMs, double untilMs, bool loop, double pitch, Func<double, (float Left, float Right)?> volume)
        {
            if (s.Frames < 2) return;
            double step = pitch * s.Rate / Rate, at = 0;
            int start = (int)(fromMs * Rate / 1000), end = (int)Math.Min(mix.Length / 2, untilMs * Rate / 1000);
            float loudest = 0;
            if (volume(fromMs) is not { } now) return;
            for (int i = start; i < end; i += Block)
            {
                var next = volume((i + Block) * 1000.0 / Rate);
                var to = next ?? (0, 0);                    // fades out within the block instead of a click
                loudest = Math.Max(loudest, Math.Max(now.Left, now.Right));
                for (int k = 0; k < Block && i + k < end; k++, at += step)
                {
                    if (at >= s.Frames - 1)
                    {
                        if (!loop) { next = null; break; }
                        at %= s.Frames - 1;
                    }
                    int f = (int)at;
                    float r = (float)(at - f), q = k / (float)Block;
                    float One(int c) { float a = s.Samples[f * s.Channels + c]; return a + (s.Samples[(f + 1) * s.Channels + c] - a) * r; }
                    float left = One(0), right = s.Channels == 2 ? One(1) : left;
                    mix[2 * (i + k)] += left * (now.Left + (to.Left - now.Left) * q);
                    mix[2 * (i + k) + 1] += right * (now.Right + (to.Right - now.Right) * q);
                }
                if (next == null) break;
                now = to;
            }
            Heard.Add((fromMs, s.Name, loudest));
        }
    }
}
