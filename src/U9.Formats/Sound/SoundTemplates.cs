using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Flx;

namespace U9.Formats.Sound
{
    /// <summary>One of the sounds a template has for a category.</summary>
    /// <param name="Sample">The record of sfx.flx.</param>
    /// <param name="Volume">0 to 100.</param>
    /// <param name="From">The hour from which it may play, until <paramref name="Until"/>; the same twice: always.</param>
    /// <param name="Pitch">How far the pitch may be off, in percent, up or down.</param>
    /// <param name="Weight">How often it is picked beside the others.</param>
    public readonly record struct TemplateSound(int Sample, int Volume, int From, int Until, int Pitch, int Weight)
    {
        public bool PlaysAt(int hour) => From == Until || (From < Until ? hour >= From && hour < Until : hour >= From || hour < Until);
    }

    /// <summary>What a kind of object sounds like: its sounds by category ("Open", "Idle", "Spell FX 1"...).</summary>
    public sealed class SoundTemplate
    {
        public int Number { get; init; }
        public string Name { get; init; }
        /// <summary>Whether it has a place: it is louder the nearer it is.</summary>
        public bool HasPlace { get; init; }
        /// <summary>In metres (64 object units): full volume up to the first, nothing beyond the second.</summary>
        public int Near { get; init; }
        public int Far { get; init; }
        public Dictionary<int, IReadOnlyList<TemplateSound>> Categories { get; } = new();

        /// <summary>Picks a sound as the game does (u9.exe 0x531D60): by weight among those for this hour; null if there is none.</summary>
        public TemplateSound? Pick(int category, int hour, Random random)
        {
            if (!Categories.TryGetValue(category, out var all)) return null;
            var may = all.Where(s => s.PlaysAt(hour)).OrderBy(s => s.Weight).ToList();
            if (may.Count == 0) return null;
            int r = random.Next(Math.Max(1, may.Sum(s => s.Weight))) + 1, sum = 0;
            foreach (var s in may)
                if ((sum += s.Weight) >= r) return s;
            return may[^1];
        }
    }

    /// <summary>
    /// The tables that say which sound belongs to what: sound/sfxcat.flx (the names of the categories), SFXTMPL.FLX (the
    /// templates) and sfxassoc.flx (u32: the template of an object type).
    /// <para>A template: u32 number, 36 bytes name, u32 count of categories, i32 inner and outer angle of its sound cone (0:
    /// no place), u8 near, u8 far, 2 unused; then each category: u8 number, 35 bytes name, u32 count, and for each sound 16
    /// bytes: u8 number, 3 unused, u32 record of sfx.flx, u8 volume, u8 volume outside the cone, u8 from and u8 until hour,
    /// u8 pitch spread, u8 weight, 2 unused (u9.exe 0x5318F0, 0x535B20).</para>
    /// </summary>
    public sealed class SoundTemplates
    {
        readonly Dictionary<int, SoundTemplate> templates = new();
        readonly Dictionary<int, int> ofType = new();
        public IReadOnlyDictionary<int, SoundTemplate> All => templates;
        public IReadOnlyDictionary<int, string> CategoryNames { get; }

        SoundTemplates(Dictionary<int, string> names) => CategoryNames = names;

        public static SoundTemplates Load(string categories, string templates, string types)
        {
            var names = new Dictionary<int, string>();
            using (var c = FlxArchive.Open(categories))
                foreach (int i in c.UsedIndices()) if (c.Read(i) is { Length: >= 36 } r) names[r[0]] = Text(r.AsSpan(1, 35));
            var t = new SoundTemplates(names);
            using (var a = FlxArchive.Open(templates))
                foreach (int i in a.UsedIndices()) t.templates[i] = Read(a.Read(i));
            using (var y = FlxArchive.Open(types))
                foreach (int i in y.UsedIndices()) if (y.Read(i) is { Length: >= 4 } r) t.ofType[i] = BinaryPrimitives.ReadInt32LittleEndian(r);
            return t;
        }

        public static SoundTemplate Read(byte[] r)
        {
            int I(int at) => at + 4 <= r.Length ? BinaryPrimitives.ReadInt32LittleEndian(r.AsSpan(at)) : throw new InvalidDataException("a sound template is cut off");
            int count = I(0x28), at = 0x38;
            if (r.Length < at) throw new InvalidDataException("a sound template is cut off");
            var t = new SoundTemplate { Number = I(0), Name = Text(r.AsSpan(4, 36)), HasPlace = I(0x2C) > 0, Near = r[0x34], Far = r[0x35] };
            for (int c = 0; c < count; c++)
            {
                int n = I(at + 0x24);
                if (n < 0 || n > (r.Length - at - 0x28) / 16) throw new InvalidDataException("a sound template is cut off");
                var sounds = new TemplateSound[n];
                for (int s = 0; s < n; s++)
                {
                    int e = at + 0x28 + 16 * s;
                    sounds[s] = new TemplateSound(I(e + 4), r[e + 8], r[e + 10], r[e + 11], r[e + 12], r[e + 13]);
                }
                t.Categories.TryAdd(r[at], sounds);
                at += 0x28 + 16 * n;
            }
            return t;
        }

        static string Text(ReadOnlySpan<byte> b) { int n = b.IndexOf((byte)0); return Encoding.Latin1.GetString(n < 0 ? b : b[..n]); }

        /// <summary>The template of an object (u9.exe 0x4C0D30): its own (property 6, when the top bit is set), else its type's, else that of its type's class.</summary>
        public SoundTemplate Of(int? property6, int type, int usecodeClass)
        {
            int n = property6 is < 0 ? property6.Value & 0x7FFFFFFF : ofType.TryGetValue(type, out int a) ? a : ofType.TryGetValue(usecodeClass, out int b) ? b : -1;
            return templates.GetValueOrDefault(n);
        }

        public SoundTemplate Named(string name) => templates.Values.FirstOrDefault(t => t.Name == name);
        public int CategoryNamed(string name) => CategoryNames.Where(c => c.Value == name).Select(c => c.Key).DefaultIfEmpty(-1).First();
    }
}
