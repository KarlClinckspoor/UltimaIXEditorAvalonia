using System;
using System.Linq;
using U9.Formats.Objects;
using Xunit;

namespace U9.Formats.Tests
{
    public class PropertyGuideTests
    {
        [Fact]
        public void EveryPropertyIsExplainedAndItsPartsDoNotOverlap()
        {
            foreach (var (type, usecode) in new[] { (0, 0), (2218, 0), (5113, 0), (1, 589) })
                foreach (int id in PropertyNames.All.Keys)
                {
                    var m = PropertyGuide.Of(id, type, usecode);
                    Assert.Equal(id, m.Id);
                    Assert.NotEmpty(m.Text);
                    Assert.DoesNotContain("not checked", m.Text);
                    Assert.NotEmpty(m.Fields);
                    ulong used = 0;
                    foreach (var f in m.Fields)
                    {
                        Assert.InRange(f.Shift + f.Bits, 1, 32);
                        ulong bits = (ulong)f.Max << f.Shift;
                        Assert.True((used & bits) == 0, $"{PropertyNames.NameOf(id)}: {f.Label}");
                        used |= bits;
                        // what is put in comes out again, and the rest stays
                        uint top = (uint)f.Max;
                        Assert.Equal(top, f.Get(f.Put(0, top)));
                        Assert.Equal(~(uint)bits, f.Put(uint.MaxValue, 0));
                        if (f.Kind == FieldKind.Choice) Assert.NotEmpty(f.Choices);
                    }
                    Assert.NotEmpty(m.Describe(0));
                    Assert.NotEmpty(m.Describe(uint.MaxValue));
                }
        }

        [Theory]
        [InlineData(0x11, 5, 0, "how many 5")]
        [InlineData(0x21, 0, 255, "red 255, green 0, blue 0")]
        [InlineData(0x56, 1080, 360, "from 18:00, until 6:00")]
        [InlineData(0x92, 12, 0, "sound 11")]
        [InlineData(0x72, 0b1010, 0, "spells 1 Stone, 3 Ignite")]
        [InlineData(0x13, 7, 0, "no effect")]
        [InlineData(0x40, 0x0A05, 0x0302, "The Avatar only, unit 1, width 10, depth 2, height 3")]
        public void ValuesAreSaidInWords(int id, int a, int b, string words) =>
            Assert.Equal(words, PropertyGuide.Of(id).Describe((uint)a | (uint)b << 16));
    }
}
