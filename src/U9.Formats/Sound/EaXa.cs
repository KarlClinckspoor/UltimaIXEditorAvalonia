using System;

namespace U9.Formats.Sound
{
    /// <summary>
    /// EA-XA ADPCM, codec 1 of the clips in sfx.flx and music.flx: 28 samples in 15 bytes a channel, two 4-bit steps a
    /// byte, high half first (u9.exe 0x43B210). A block starts with the predictor (high half) and the scale; in stereo two
    /// bytes hold both channels' predictors, then both scales, and every byte after them a step of each channel, left high.
    /// </summary>
    public static class EaXa
    {
        public const int BlockBytes = 15, BlockSamples = 28;
        static readonly int[] First = { 0, 240, 460, 392 }, Second = { 0, 0, -208, -220 };

        /// <summary>The samples, channels interleaved. A last block that is cut off is left out.</summary>
        public static short[] Decode(ReadOnlySpan<byte> data, int channels)
        {
            if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));
            int size = BlockBytes * channels, blocks = data.Length / size;
            var o = new short[blocks * BlockSamples * channels];
            Span<int> last = stackalloc int[2], before = stackalloc int[2], predictor = stackalloc int[2], scale = stackalloc int[2];
            last.Clear(); before.Clear();
            int at = 0;
            for (int b = 0; b < blocks; b++)
            {
                var d = data.Slice(b * size, size);
                if (channels == 1) { predictor[0] = d[0] >> 4; scale[0] = d[0] & 15; }
                else { predictor[0] = d[0] >> 4; predictor[1] = d[0] & 15; scale[0] = d[1] >> 4; scale[1] = d[1] & 15; }
                for (int i = channels; i < size; i++)
                    for (int half = 0; half < 2; half++)
                    {
                        int c = channels == 1 ? 0 : half, p = predictor[c] & 3;
                        int step = (half == 0 ? d[i] >> 4 : d[i] & 15) << 28 >> (scale[c] + 8);
                        int v = Math.Clamp((step + First[p] * last[c] + Second[p] * before[c] + 0x80) >> 8, short.MinValue, short.MaxValue);
                        before[c] = last[c];
                        last[c] = v;
                        o[at++] = (short)v;
                    }
            }
            return o;
        }
    }
}
