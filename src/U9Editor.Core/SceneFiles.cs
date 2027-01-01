using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Sound;
using U9.Formats.Text;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// The files of the game that playing a scene needs beside the map: animations, characters, their schedules, the
    /// conversation lines and their voices. Each is read when first asked for; one that is missing or broken only leaves
    /// out what it holds.
    /// </summary>
    public sealed class SceneFiles
    {
        readonly string root;
        readonly Lazy<FlxArchive> animations;
        readonly Dictionary<int, ModelAnimation> clips = new();
        readonly Lazy<NpcTable> npcs;
        readonly Lazy<Dictionary<int, IReadOnlyList<NpcSchedule>>> schedules;
        readonly Lazy<TextTable> text;
        readonly Lazy<ObjectMap> characters;
        readonly Dictionary<int, double?> seconds = new();
        readonly Lazy<SoundTemplates> sounds;

        /// <summary>The schedules as edited; without it they are read from the game folder.</summary>
        public NpcScheduleFile Edited { get; init; }

        /// <summary>The animations as edited; without them they are read from the game folder.</summary>
        public AnimationStore EditedAnimations { get; init; }

        /// <summary>An animation changed: it is read again when it is next asked for.</summary>
        public void Forget(int animation) { lock (clips) clips.Remove(animation); }

        public SceneFiles(string gameRoot)
        {
            root = gameRoot;
            animations = new(() => Read("static/anim.flx", FlxArchive.Open));
            npcs = new(() => Read("runtime/npc.flx", NpcTable.Load));
            schedules = new(() => Read("static/activity.flx", NpcSchedules.Load) ?? new());
            text = new(() => Read("static/text.flx", TextTable.Load));
            sounds = new(() => Path("sound/sfxcat.flx") is string c && Path("sound/sfxtmpl.flx") is string t && Path("sound/sfxassoc.flx") is string a
                ? Read("sound/sfx.flx", _ => SoundTemplates.Load(c, t, a)) : null);
            characters = new(() => Read("runtime/nonfixed.0", p => ObjectMap.Load(p, ObjectFileKind.Nonfixed)));
        }

        string Path(string file) => GamePaths.Find(root, file);

        T Read<T>(string file, Func<string, T> read) where T : class
        {
            try { return GamePaths.Find(root, file) is string p ? read(p) : null; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
        }

        public NpcTable Npcs => npcs.Value;

        public ModelAnimation Animation(int number)
        {
            lock (clips)
            {
                if (clips.TryGetValue(number, out var a)) return a;
                try { a = (EditedAnimations != null ? EditedAnimations.Read(number) : animations.Value?.Read(number)) is { Length: > 40 } r ? ModelAnimation.Read(r) : null; }
                catch (Exception e) when (e is IOException or InvalidDataException) { a = null; }
                return clips[number] = a;
            }
        }

        public IReadOnlyList<NpcSchedule> Schedules(int npc) => Edited != null ? Edited.Of(npc) : schedules.Value.TryGetValue(npc, out var s) ? s : Array.Empty<NpcSchedule>();

        public string Line(int line) => text.Value?[line];
        public string SpeakerName(int npc) => npc == SceneTalk.Hawkwind ? "Hawkwind" : Npcs != null && npc < Npcs.Count ? Npcs[npc].Name : "NPC " + npc;

        byte[] Clip(int line) => Read("sound/speech.flx", p => SpeechTable.ReadRecord(p, line));

        /// <summary>How long a line's voice lasts; null without one.</summary>
        public double? LineSeconds(int line)
        {
            lock (seconds)
            {
                if (seconds.TryGetValue(line, out var s)) return s;
                if (Clip(line) is byte[] r && SpeechClip.Parse(line, r, r.Length) is SpeechClip c && c.Rate > 0)
                    s = c.Codec == 2 ? MicroTalk.SampleCount(r.AsSpan(SpeechClip.HeaderSize)) / (double)c.Rate
                      : c.Codec == 0 && c.Bits > 0 && c.Channels > 0 ? c.DataLength / (double)(c.Rate * c.Bits / 8 * c.Channels) : null;
                return seconds[line] = s;
            }
        }

        /// <summary>A line's voice as the bytes of a WAV file, or null.</summary>
        public byte[] Voice(int line)
        {
            return VoiceSamples(line) is { } s ? MicroTalk.Wav(s.Samples, s.Rate, s.Channels) : null;
        }

        /// <summary>Samples of a clip, channels interleaved.</summary>
        public sealed record Sound(string Name, short[] Samples, int Rate, int Channels) { public int Frames => Samples.Length / Channels; }

        public Sound VoiceSamples(int line) => Decode(Clip(line), line);
        /// <summary>A record of sfx.flx.</summary>
        public Sound Effect(int record) => Decode(Read("sound/sfx.flx", p => SpeechTable.ReadRecord(p, record)), record);
        public Sound Music(int record) => Decode(Read("sound/music.flx", p => SpeechTable.ReadRecord(p, record)), record);

        /// <summary>Which sound belongs to what; null when the files are not there.</summary>
        public SoundTemplates Sounds => sounds.Value;

        /// <summary>How long the first sound of a category of an object's own template lasts, in seconds.</summary>
        double? SoundSeconds(MapObject o, int type, int usecodeClass, string category)
        {
            var t = Sounds?.Of(o?.Map.PropertiesOf(o).Find(p => p.Id == 6)?.Offset32, type, usecodeClass);
            return t != null && t.Categories.TryGetValue(Sounds.CategoryNamed(category), out var all) && all.Count > 0 && Effect(all[0].Sample) is { } s ? s.Frames / (double)s.Rate : null;
        }

        /// <summary>The samples of a record of Speech.flx, sfx.flx or music.flx, in any of the three codecs; null when it is none of them.</summary>
        public static Sound Decode(byte[] r, int record)
        {
            if (r == null || SpeechClip.Parse(record, r, r.Length) is not SpeechClip c || c.Rate <= 0 || c.Channels is not (1 or 2)) return null;
            int bytes = Math.Min(c.DataLength, r.Length - SpeechClip.HeaderSize);
            switch (c.Codec)
            {
                case 2 when c.Channels == 1: return new(c.Name, MicroTalk.Decode(r, SpeechClip.HeaderSize), c.Rate, 1);
                case 1: return new(c.Name, EaXa.Decode(r.AsSpan(SpeechClip.HeaderSize, bytes), c.Channels), c.Rate, c.Channels);
                case 0 when c.Bits == 16:
                    var samples = new short[bytes / 2 / c.Channels * c.Channels];
                    Buffer.BlockCopy(r, SpeechClip.HeaderSize, samples, 0, samples.Length * 2);
                    return new(c.Name, samples, c.Rate, c.Channels);
                default: return null;
            }
        }

        readonly Dictionary<int, byte[]> models = new();
        /// <summary>Where a limb of a model is at a moment of an animation (0: none), in model space.</summary>
        Vector3? LimbPlace(int model, int limb, int animation, double ms, bool repeat)
        {
            byte[] r;
            lock (models)
                if (!models.TryGetValue(model, out r)) models[model] = r = model > 0 ? Read("static/sappear.flx", p => SpeechTable.ReadRecord(p, model)) : null;
            if (r == null) return null;
            var clip = animation > 0 ? Animation(animation) : null;
            try { return SappearModel.LimbPlace(r, limb, clip, clip?.Wrap(Math.Max(0, ms), repeat) ?? 0); }
            catch (InvalidDataException) { return null; }
        }

        /// <summary>What the scenes of a map are worked out from.</summary>
        public SceneWorld World(int map, ObjectMap nonfixed, TriggerScripts scripts, MapSpace space, TypeTable types, Func<int, int, int> ground = null,
                                Func<int, int, int> water = null, Func<int, (float Height, float Radius)> modelBody = null,
                                Func<Vector2, Vector2, float, float, StandingGround> solid = null) => new()
        {
            Solid = solid, Map = map, Characters = characters.Value, Objects = nonfixed, Scripts = scripts, Space = space, Ground = ground, Water = water ?? ground, ModelBody = modelBody ?? (_ => (96, 24)), Npcs = Npcs, Animation = Animation, LimbPlace = LimbPlace, Schedules = Schedules, LineSeconds = LineSeconds,
            SoundSeconds = (o, t, name) => SoundSeconds(o, t, types != null && (uint)t < (uint)types.Count ? types[t].Usecode : t, name),
            ClassOf = t => types != null && (uint)t < (uint)types.Count ? types[t].Usecode : t,
            DefaultModel = t => types != null && (uint)t < (uint)types.Count ? types[t].DefaultModel : 0,
            ModelOf = o => o.Model >= 0 ? o.Model : types?[o.Type].DefaultModel ?? 0,
        };
    }
}
