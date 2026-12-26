using System;
using System.Collections.Generic;
using System.IO;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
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

        public SceneFiles(string gameRoot)
        {
            root = gameRoot;
            animations = new(() => Read("static/anim.flx", FlxArchive.Open));
            npcs = new(() => Read("runtime/npc.flx", NpcTable.Load));
            schedules = new(() => Read("static/activity.flx", NpcSchedules.Load) ?? new());
            text = new(() => Read("static/text.flx", TextTable.Load));
            characters = new(() => Read("runtime/nonfixed.0", p => ObjectMap.Load(p, ObjectFileKind.Nonfixed)));
        }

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
                try { a = animations.Value?.Read(number) is { Length: > 40 } r ? ModelAnimation.Read(r) : null; }
                catch (Exception e) when (e is IOException or InvalidDataException) { a = null; }
                return clips[number] = a;
            }
        }

        public IReadOnlyList<NpcSchedule> Schedules(int npc) => schedules.Value.TryGetValue(npc, out var s) ? s : Array.Empty<NpcSchedule>();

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
            if (Clip(line) is not byte[] r || SpeechClip.Parse(line, r, r.Length) is not SpeechClip c) return null;
            if (c.Codec == 2) return MicroTalk.Wav(MicroTalk.Decode(r, SpeechClip.HeaderSize), c.Rate);
            if (c.Codec != 0 || c.Bits != 16) return null;
            var samples = new short[Math.Min(c.DataLength, r.Length - SpeechClip.HeaderSize) / 2];
            Buffer.BlockCopy(r, SpeechClip.HeaderSize, samples, 0, samples.Length * 2);
            return MicroTalk.Wav(samples, c.Rate, c.Channels);
        }

        /// <summary>What the scenes of a map are worked out from.</summary>
        public SceneWorld World(int map, ObjectMap nonfixed, TriggerScripts scripts, MapSpace space, TypeTable types, Func<int, int, int> ground = null) => new()
        {
            Map = map, Characters = characters.Value, Objects = nonfixed, Scripts = scripts, Space = space, Ground = ground, Npcs = Npcs, Animation = Animation, Schedules = Schedules, LineSeconds = LineSeconds,
            ClassOf = t => types != null && (uint)t < (uint)types.Count ? types[t].Usecode : t,
            DefaultModel = t => types != null && (uint)t < (uint)types.Count ? types[t].DefaultModel : 0,
            ModelOf = o => o.Model >= 0 ? o.Model : types?[o.Type].DefaultModel ?? 0,
        };
    }
}
