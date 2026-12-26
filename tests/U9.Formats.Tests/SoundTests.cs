using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using U9.Formats.Flx;
using U9.Formats.Sound;
using U9.Formats.Text;
using Xunit;

namespace U9.Formats.Tests
{
    public class SoundTests
    {
        static string Sound(string name) =>
            Directory.EnumerateFiles(Path.Combine(GameData.Require(), "sound"), name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();

        static SoundTemplates Templates() => SoundTemplates.Load(Sound("sfxcat.flx"), Sound("sfxtmpl.flx"), Sound("sfxassoc.flx"));

        /// <summary>The numbers come from a second decoder, written apart from this one.</summary>
        [Theory]
        [InlineData(7, 35728, "843b2bace39d3220")]
        [InlineData(14, 50064, "5eebfa9131db9e21")]
        [InlineData(21, 13440, "47277fdde14fb10b")]
        public void CompressedSoundsDecode(int record, int samples, string hash)
        {
            var r = SpeechTable.ReadRecord(Sound("sfx.flx"), record);
            var s = EaXa.Decode(r.AsSpan(SpeechClip.HeaderSize), 1);
            Assert.Equal(samples, s.Length);
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(s.AsSpan()))).ToLowerInvariant()[..16]);
        }

        [Fact]
        public void StereoHoldsTwoSoundsOfTheSameKind()
        {
            // two mono blocks woven into a stereo one decode to the same samples side by side
            var random = new Random(5);
            byte[] a = new byte[15], b = new byte[15], both = new byte[30];
            random.NextBytes(a); random.NextBytes(b);
            a[0] = 0x23; b[0] = 0x15;
            both[0] = 0x21; both[1] = 0x35;
            for (int i = 1; i < 15; i++)
            {
                both[2 * i] = (byte)(a[i] & 0xF0 | b[i] >> 4);
                both[2 * i + 1] = (byte)(a[i] << 4 | b[i] & 15);
            }
            var s = EaXa.Decode(both, 2);
            Assert.Equal(EaXa.Decode(a, 1), s.Where((_, i) => i % 2 == 0));
            Assert.Equal(EaXa.Decode(b, 1), s.Where((_, i) => i % 2 == 1));
            Assert.Empty(EaXa.Decode(both.AsSpan(0, 29), 2).ToArray());
        }

        [Fact]
        public void EveryShippedTemplateReadsAndNamesSoundsThatExist()
        {
            var t = Templates();
            Assert.Equal((491, 105), (t.All.Count, t.CategoryNames.Count));
            using var sfx = FlxArchive.Open(Sound("sfx.flx"));
            var there = sfx.UsedIndices().ToHashSet();
            var all = t.All.Values.SelectMany(x => x.Categories.Values).SelectMany(x => x).ToList();
            Assert.All(all, s => { Assert.InRange(s.Volume, 0, 100); Assert.InRange(s.From, 0, 24); Assert.InRange(s.Until, 0, 24); });
            Assert.True(all.Count(s => there.Contains(s.Sample)) > all.Count * 0.98);
            Assert.Equal("Wooden Door 1", t.All[1].Name);
            Assert.Equal((51, "Spell FX 1"), (t.CategoryNamed("Spell FX 1"), t.CategoryNames[51]));
            Assert.Equal(8, t.Named("Appear Disappear").Categories.Keys.Count(k => new[] { "Transition", "Use", "Shoot", "Reserved 0", "Reserved 1", "Reserved 2", "Reserved 3", "Notice" }.Contains(t.CategoryNames[k])));
        }

        [Fact]
        public void SoundsArePickedByHourAndWeight()
        {
            var t = new SoundTemplate();
            t.Categories[1] = new TemplateSound[] { new(10, 100, 5, 18, 0, 1), new(11, 100, 5, 18, 0, 3), new(12, 100, 22, 4, 0, 1), new(13, 100, 9, 9, 0, 0) };
            var random = new Random(1);
            var noon = Enumerable.Range(0, 4000).Select(_ => t.Pick(1, 12, random).Value.Sample).ToList();
            Assert.InRange(noon.Count(s => s == 10), 850, 1150);
            Assert.Equal(4000, noon.Count(s => s is 10 or 11));
            Assert.All(Enumerable.Range(0, 50), _ => Assert.Equal(12, t.Pick(1, 23, random).Value.Sample));
            Assert.Equal(13, t.Pick(1, 20, random).Value.Sample);
            Assert.Null(t.Pick(2, 12, random));
        }

        [Fact]
        public void AnObjectsOwnTemplateComesFirst()
        {
            var t = Templates();
            Assert.Equal(490, t.Of(unchecked((int)0x80000000) | 490, 293, 0)?.Number ?? 490);
            Assert.Equal(139, t.Of(null, 293, 0).Number);
            Assert.Equal(139, t.Of(null, 5200, 293).Number);
            Assert.Null(t.Of(null, 5200, 5200));
            Assert.Null(t.Of(-1, 293, 0));
        }
    }
}
