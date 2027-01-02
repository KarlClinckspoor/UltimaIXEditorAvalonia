using System;
using System.Buffers.Binary;
using System.IO;

namespace U9.Formats.Bitmaps
{
    /// <summary>One decoded frame: RGBA bytes, row 0 first as stored.</summary>
    public sealed class BitmapFrame
    {
        public int Width { get; init; }
        public int Height { get; init; }
        public byte[] Rgba { get; init; }
        /// <summary>Pixel format: 3 = 8-bit intensity (blended), 4 = RGB565, 5 = ARGB1555.</summary>
        public int Format { get; init; }
        /// <summary>Some pixels are transparent (alpha 0: the ARGB1555 alpha bit or the colour key).</summary>
        public bool HasTransparency { get; init; }
    }

    /// <summary>
    /// A record of static/bitmap16.flx: terrain and model textures, 16 bits per pixel.
    /// <para>Record header (little-endian):</para>
    /// <list type="bullet">
    /// <item>0x00 u16: largest frame width. 0x02 u8: number of smaller pictures (mip levels below the full size).</item>
    /// <item>0x04 u16: largest frame height. 0x06 u16: compression, 0 in every shipped bitmap16 record.</item>
    /// <item>0x08 u32: frame count. 0x0C u32: bits 0-2 how the frames run (1 once, 2 round, 3 there and back, 4 random, 5 by facing, 6 switched), 4-11
    /// frames a second, 12-15 and 16-19 log2 of width and height, 20-23 first and 24-31 last frame.</item>
    /// <item>0x10: per frame, (u32 offset from the record start, u32 length).</item>
    /// </list>
    /// <para>Frame: 0x00 u16, 0x02 u16 (byte 1's low nibble is the pixel format, see below; the rest unknown), 0x04 u32 width, 0x08 u32 height,
    /// 0x0C 8 bytes unknown (zero), 0x14 one u32 offset per row (from the frame start; 30 frames leave it unwritten, 0xCDCDCDCD, with the rows packed right after it), then the pixels, then
    /// smaller mipmaps (ignored here: the renderer builds its own).</para>
    /// <para>Pixel formats: 4 = RGB565 opaque (all terrain, most model textures); 5 = ARGB1555, bits 10-14 red, 5-9
    /// green, 0-4 blue, bit 15 set = opaque (alpha-tested textures, interface pictures such as the world map, record
    /// 534); 3 = 8-bit intensity, no palette (glow, smoke, lightning: returned as grey with alpha = value). Checked by
    /// eye on terrain textures 1, 2, 8, 10, 11, 24, 36, 46 and on record 534.</para>
    /// <para>The colour key, a colour that is not drawn, is in the frame's first u32: bits 12-27 the colour, bit 30 set
    /// for none (0x41E3A0); a material can switch it off as well. In ARGB1555 frames the key has no opaque bit, so those
    /// pixels are clear anyway; 19 RGB565 frames use one (records 1630, 2033, 3334, 4331 and 6213).</para>
    /// <para>Pure magenta (RGB565 0xF81F, ARGB1555 0x7C1F with or without the opaque bit) is taken as a key too: those
    /// pixels are not drawn. 28 RGB565 and 26 ARGB1555 records use it, some for the whole frame (records 1765 and
    /// 2501: invisible walls, such as Moonglow's); they come back fully transparent.</para>
    /// <para>Terrain: a point's texture number is the record number and its frame number the frame.</para>
    /// </summary>
    public static class Bitmap16
    {
        public static int FrameCount(byte[] record)
        {
            if (record == null || record.Length < 0x10) return 0;
            return (int)BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(8));
        }

        public static BitmapFrame ReadFrame(byte[] record, int frame)
        {
            var r = record.AsSpan();
            int count = FrameCount(record);
            if ((uint)frame >= (uint)count) throw new ArgumentOutOfRangeException(nameof(frame));
            if (BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(6)) != 0)
                throw new InvalidDataException("Compressed bitmap16 records are not supported");
            if (0x18L + frame * 8L > record.Length) throw new InvalidDataException($"The picture is damaged: it has no frame {frame}.");
            int fo = (int)BinaryPrimitives.ReadUInt32LittleEndian(r.Slice(0x10 + frame * 8));
            int fl = (int)BinaryPrimitives.ReadUInt32LittleEndian(r.Slice(0x14 + frame * 8));
            if (fo < 0 || (long)fo + fl > record.Length || fl < 0x14) throw new InvalidDataException($"Frame {frame} lies outside the record");
            var f = r.Slice(fo, fl);
            int w = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.Slice(4));
            int h = (int)BinaryPrimitives.ReadUInt32LittleEndian(f.Slice(8));
            if (w <= 0 || h <= 0 || w > 4096 || h > 4096 || 0x14 + 4 * h > fl) throw new InvalidDataException($"Frame {frame} has a bad size {w}x{h}");
            int format = (f[1] & 0x0F);
            if (format != 3 && format != 4 && format != 5) format = 5;
            uint head = BinaryPrimitives.ReadUInt32LittleEndian(f);
            int key = (head & 0x40000000) == 0 ? (int)(head >> 12) & 0xFFFF : -1;
            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                // 30 shipped frames have the row table left as 0xCDCDCDCD (never written); their rows follow the table
                int bpp = format == 3 ? 1 : 2;
                long ro = BinaryPrimitives.ReadUInt32LittleEndian(f.Slice(0x14 + 4 * y));
                if (ro < 0x14 + 4 * h || ro + w * bpp > fl) ro = 0x14 + 4 * h + (long)y * w * bpp;
                if (ro + w * bpp > fl) throw new InvalidDataException($"Row {y} of frame {frame} lies outside the frame");
                for (int x = 0; x < w; x++)
                {
                    int o = (x + y * w) * 4;
                    if (format == 3)
                    {
                        byte i = f[(int)ro + x];
                        rgba[o] = rgba[o + 1] = rgba[o + 2] = rgba[o + 3] = i;
                        continue;
                    }
                    ushort v = BinaryPrimitives.ReadUInt16LittleEndian(f.Slice((int)ro + x * 2));
                    if (v == key) continue;
                    // pure magenta is the colour key for "not drawn" in both formats, even with the opaque bit set
                    if (format == 4 ? v == 0xF81F : (v & 0x7FFF) == 0x7C1F) continue;     // left transparent black
                    if (format == 4)
                    {
                        rgba[o] = Expand(v >> 11);
                        rgba[o + 1] = (byte)(((v >> 5) & 63) << 2 | ((v >> 5) & 63) >> 4);
                        rgba[o + 2] = Expand(v & 31);
                        rgba[o + 3] = 255;
                    }
                    else
                    {
                        rgba[o] = Expand((v >> 10) & 31);
                        rgba[o + 1] = Expand((v >> 5) & 31);
                        rgba[o + 2] = Expand(v & 31);
                        rgba[o + 3] = (v & 0x8000) != 0 ? (byte)255 : (byte)0;
                    }
                }
            }
            bool clear = false;
            if (format != 3) for (int i = 3; i < rgba.Length && !clear; i += 4) clear = rgba[i] == 0;
            return new BitmapFrame { Width = w, Height = h, Rgba = rgba, Format = format, HasTransparency = clear };
        }

        static byte Expand(int c5) => (byte)((c5 << 3) | (c5 >> 2));
    }
}
