using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace U9.Formats.Bitmaps
{
    /// <summary>A texture as the game keeps it: its record in each of the three texture files and in each of the three tables of sizes. All null: no texture.</summary>
    public sealed record TextureRecords(byte[] Bitmap16, byte[] BitmapSh, byte[] BitmapC, byte[] Info16, byte[] InfoSh, byte[] InfoC)
    {
        public static readonly TextureRecords None = new(null, null, null, null, null, null);
        /// <summary>The files of the records, in the order of <see cref="Parts"/>.</summary>
        public static readonly string[] Files = { "bitmap16.flx", "bitmapsh.flx", "bitmapC.flx", "sdInfo16.flx", "sdInfo.flx", "sdInfoC.flx" };
        public byte[][] Parts => new[] { Bitmap16, BitmapSh, BitmapC, Info16, InfoSh, InfoC };
        public static TextureRecords Of(byte[][] p) => new(p[0], p[1], p[2], p[3], p[4], p[5]);
        public bool Same(TextureRecords other)
        {
            byte[][] a = Parts, b = other.Parts;
            for (int i = 0; i < a.Length; i++) if (a[i] == null ? b[i] != null : b[i] == null || !a[i].AsSpan().SequenceEqual(b[i])) return false;
            return true;
        }
    }

    /// <summary>
    /// Makes a texture from a picture, the way the shipped ones are laid out (see <see cref="Bitmap16"/>): one frame, its smaller copies
    /// after it, in 16 bits, in the 256 colours of ankh.pal, and compressed (DXT1). A picture with holes gets a key colour.
    /// </summary>
    public static class TextureWriter
    {
        /// <summary>The sides the game's model textures have.</summary>
        public const int Smallest = 16, Largest = 256;
        const int Hole = 254;       // the palette's entry for what is not drawn

        /// <summary>The side a picture's side is brought to: the nearest power of two the game can draw.</summary>
        public static int Side(int length) => Math.Clamp(1 << (int)MathF.Round(MathF.Log2(Math.Max(1, length))), Smallest, Largest);

        /// <summary>The size a picture is brought to; its sides differ at most four times, as with the game's own.</summary>
        public static (int Width, int Height) SizeFor(int width, int height)
        {
            float shrink = Math.Min(1, (float)Largest / Math.Max(width, height));
            int w = Side((int)MathF.Round(width * shrink)), h = Side((int)MathF.Round(height * shrink));
            return (Math.Max(w, h / 4), Math.Max(h, w / 4));
        }

        /// <summary>The picture (RGBA, top row first) at another size, each new pixel the mean of what it covers.</summary>
        public static byte[] Resize(byte[] rgba, int width, int height, int toWidth, int toHeight)
        {
            if (rgba.Length != 4 * width * height) throw new ArgumentException("The picture's bytes do not fit its size.");
            if ((width, height) == (toWidth, toHeight)) return (byte[])rgba.Clone();
            var across = Shares(width, toWidth); var down = Shares(height, toHeight);
            var o = new byte[4 * toWidth * toHeight];
            for (int y = 0; y < toHeight; y++)
                for (int x = 0; x < toWidth; x++)
                {
                    float r = 0, g = 0, b = 0, a = 0, all = 0;
                    foreach (var (sy, wy) in down[y])
                        foreach (var (sx, wx) in across[x])
                        {
                            int i = 4 * (sx + sy * width);
                            float w = wx * wy, seen = w * rgba[i + 3];      // what is not seen gives no colour
                            r += seen * rgba[i]; g += seen * rgba[i + 1]; b += seen * rgba[i + 2]; a += seen; all += w;
                        }
                    int t = 4 * (x + y * toWidth);
                    if (a > 0) { o[t] = Byte(r / a); o[t + 1] = Byte(g / a); o[t + 2] = Byte(b / a); }
                    o[t + 3] = Byte(a / all);
                }
            return o;
        }

        static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);

        static List<(int From, float Share)>[] Shares(int from, int to)
        {
            var all = new List<(int, float)>[to];
            for (int i = 0; i < to; i++)
            {
                var l = all[i] = new List<(int, float)>();
                double a = (double)i * from / to, b = (double)(i + 1) * from / to;
                if (to > from)
                {
                    // larger: between the two nearest
                    double c = (a + b) / 2 - 0.5;
                    int lo = (int)Math.Floor(c);
                    float f = (float)(c - lo);
                    l.Add((((lo % from) + from) % from, 1 - f));
                    l.Add((((lo + 1) % from + from) % from, f));
                    continue;
                }
                for (int s = (int)a; s < b && s < from; s++) l.Add((s, (float)(Math.Min(b, s + 1) - Math.Max(a, s))));
            }
            return all;
        }

        /// <param name="rgba">The picture, top row first; its sides powers of two from 16 to 256 (<see cref="SizeFor"/>).</param>
        /// <param name="palette">ankh.pal: 256 colours of four bytes.</param>
        public static TextureRecords Build(byte[] rgba, int width, int height, byte[] palette)
        {
            if (Side(width) != width || Side(height) != height) throw new ArgumentException($"A texture of {width} x {height} is not one the game can draw.");
            if (rgba.Length != 4 * width * height) throw new ArgumentException("The picture's bytes do not fit its size.");
            if (palette == null || palette.Length < 1024) throw new ArgumentException("The palette needs 256 colours.");
            bool holes = false;
            long r = 0, g = 0, b = 0, n = 0;
            for (int i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i + 3] < 128) { holes = true; continue; }
                r += rgba[i]; g += rgba[i + 1]; b += rgba[i + 2]; n++;
            }
            if (n == 0) throw new ArgumentException("The picture is clear all over.");
            var mean = (R: (int)(r / n), G: (int)(g / n), B: (int)(b / n));

            int shorter = BitOperations.Log2((uint)Math.Min(width, height));
            int small = Math.Clamp(shorter - 2, 0, 5);      // 16 and 8 bits: down to four pixels, five copies at most
            var levels = new List<(byte[] Px, int W, int H)> { (rgba, width, height) };
            for (int l = 1; l <= shorter; l++)
            {
                int w = width >> l, h = height >> l;
                levels.Add((Resize(rgba, width, height, w, h), w, h));
            }
            var near = Nearest(palette);
            int key555 = To555(mean.R, mean.G, mean.B), key565 = To565(mean.R, mean.G, mean.B);

            byte[] Pixels(int most, Func<byte[], int, int, byte[]> write)
            {
                var all = new List<byte>();
                for (int l = 0; l <= most; l++) all.AddRange(write(levels[l].Px, levels[l].W, levels[l].H));
                return all.ToArray();
            }
            byte[] Sixteen(byte[] px, int w, int h)
            {
                var o = new byte[2 * w * h];
                for (int i = 0; i < w * h; i++)
                {
                    int R = px[4 * i], G = px[4 * i + 1], B = px[4 * i + 2];
                    int v = !holes ? To565(R, G, B) : px[4 * i + 3] < 128 ? key555 : 0x8000 | To555(R, G, B);
                    if (!holes && v == 0xF81F) v = 0xF83F;          // pure magenta is not drawn
                    if (holes && v == 0xFC1F) v = 0xFC3F;
                    BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(2 * i), (ushort)v);
                }
                return o;
            }
            byte[] Eight(byte[] px, int w, int h)
            {
                var o = new byte[w * h];
                for (int i = 0; i < w * h; i++) o[i] = holes && px[4 * i + 3] < 128 ? (byte)Hole : near[(px[4 * i] >> 3) << 10 | (px[4 * i + 1] >> 3) << 5 | px[4 * i + 2] >> 3];
                return o;
            }
            uint Head(int format, int key) => (holes ? 0x20000000u | (uint)key << 12 : 0x60000000u) | (uint)format << 8;
            byte[] Info(int format, int copies, bool sixteen, bool packed, int key)
            {
                var o = new byte[48];
                void Put(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(4 * at), v);
                Put(0, (format & 1) << 8);
                Put(1, BitOperations.Log2((uint)height) << 8 | BitOperations.Log2((uint)width));
                Put(2, copies | (sixteen ? 0x10000 : 0));
                Put(3, holes ? 0x1000100 : 0x1010100);
                Put(4, holes ? key : 0);
                Put(5, width); Put(6, height); Put(9, width); Put(10, height);
                Put(11, packed ? 0x10001 : 1);
                return o;
            }
            return new TextureRecords(
                Record(width, height, small, false, Head(holes ? 5 : 4, key555), 2 * width, Pixels(small, Sixteen)),
                Record(width, height, small, false, Head(0, key565), width, Pixels(small, Eight)),
                Record(width, height, shorter, true, Head(holes ? 1 : 0, key555), 0, Pixels(shorter, (px, w, h) => Dxt1(px, w, h, holes))),
                Info(holes ? 5 : 4, small, true, false, key555), Info(0, small, false, false, key565), Info(holes ? 1 : 0, shorter, false, true, key555));
        }

        static int To555(int r, int g, int b) => r >> 3 << 10 | g >> 3 << 5 | b >> 3;
        static int To565(int r, int g, int b) => r >> 3 << 11 | g >> 2 << 5 | b >> 3;

        static byte[] Record(int width, int height, int copies, bool packed, uint head, int rowBytes, byte[] pixels)
        {
            const int Frame = 24;
            int rows = 0x14 + 4 * height;
            var o = new byte[Frame + rows + pixels.Length];
            void U16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(o.AsSpan(at), (ushort)v);
            void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(at), v);
            U16(0, width); U16(2, copies); U16(4, height); U16(6, packed ? 1 : 0);
            U32(8, 1);
            U32(12, (uint)(BitOperations.Log2((uint)height) << 16 | BitOperations.Log2((uint)width) << 12));
            U32(16, Frame); U32(20, (uint)(o.Length - Frame));
            U32(Frame, head); U32(Frame + 4, (uint)width); U32(Frame + 8, (uint)height);
            // where each row starts; of a compressed picture, where each copy starts
            int at = rows;
            for (int y = 0; y < height; y++)
            {
                U32(Frame + 0x14 + 4 * y, packed && y > copies ? 0xFF000000 : (uint)at);
                at += !packed ? rowBytes : y > copies ? 0 : 8 * Math.Max(1, (width >> y) + 3 >> 2) * Math.Max(1, (height >> y) + 3 >> 2);
            }
            pixels.CopyTo(o, Frame + rows);
            return o;
        }

        static (byte[] Palette, byte[] Near)? lastNear;

        /// <summary>For each colour of five bits a part the nearest of the palette, leaving out the entry for holes.</summary>
        static byte[] Nearest(byte[] palette)
        {
            if (lastNear is { } l && l.Palette.AsSpan().SequenceEqual(palette.AsSpan(0, 1024))) return l.Near;
            var near = new byte[32768];
            for (int c = 0; c < near.Length; c++)
            {
                int r = (c >> 10) * 255 / 31, g = (c >> 5 & 31) * 255 / 31, b = (c & 31) * 255 / 31, best = int.MaxValue;
                for (int i = 0; i < 256; i++)
                {
                    if (i == Hole) continue;
                    int dr = palette[4 * i] - r, dg = palette[4 * i + 1] - g, db = palette[4 * i + 2] - b, d = 3 * dr * dr + 4 * dg * dg + 2 * db * db;
                    if (d < best) (best, near[c]) = (d, (byte)i);
                }
            }
            lastNear = (palette.AsSpan(0, 1024).ToArray(), near);
            return near;
        }

        // ---- DXT1: blocks of 4 x 4 pixels, two colours of 16 bits and two bits a pixel between them

        static byte[] Dxt1(byte[] px, int w, int h, bool holes)
        {
            int across = Math.Max(1, w + 3 >> 2), down = Math.Max(1, h + 3 >> 2);
            var o = new byte[8 * across * down];
            var block = new (Vector3 C, bool Seen)[16];
            for (int by = 0; by < down; by++)
                for (int bx = 0; bx < across; bx++)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        int p = 4 * (Math.Min(w - 1, 4 * bx + (i & 3)) + Math.Min(h - 1, 4 * by + (i >> 2)) * w);
                        block[i] = (new Vector3(px[p], px[p + 1], px[p + 2]), !holes || px[p + 3] >= 128);
                    }
                    Block(block, o.AsSpan(8 * (bx + by * across), 8));
                }
            return o;
        }

        static void Block((Vector3 C, bool Seen)[] px, Span<byte> o)
        {
            var mean = Vector3.Zero; int n = 0;
            foreach (var p in px) if (p.Seen) { mean += p.C; n++; }
            bool clear = n < 16;
            if (n == 0) { o.Fill(0xFF); o[..4].Clear(); return; }
            mean /= n;
            // the line the colours lie along: the longest way through them
            var line = new Vector3(0.3f, 0.6f, 0.1f);
            for (int k = 0; k < 6; k++)
            {
                var next = Vector3.Zero;
                foreach (var p in px) if (p.Seen) { var d = p.C - mean; next += d * Vector3.Dot(d, line); }
                if (next.LengthSquared() < 1e-3f) break;
                line = Vector3.Normalize(next);
            }
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var p in px) if (p.Seen) { float t = Vector3.Dot(p.C - mean, line); lo = Math.Min(lo, t); hi = Math.Max(hi, t); }
            float inset = (hi - lo) / 32;
            ushort a = Pack(mean + line * (hi - inset)), b = Pack(mean + line * (lo + inset));
            // a above b: four colours; else three and the hole
            if (clear ? a > b : a < b) (a, b) = (b, a);
            Vector3 A = Unpack(a), B = Unpack(b);
            bool four = a > b;
            uint bits = 0;
            for (int i = 0; i < 16; i++)
            {
                int pick = 3;
                if (px[i].Seen)
                {
                    float best = float.MaxValue;
                    for (int c = 0; c < (four ? 4 : 3); c++)
                    {
                        var at = c == 0 ? A : c == 1 ? B : four ? (c == 2 ? (2 * A + B) / 3 : (A + 2 * B) / 3) : (A + B) / 2;
                        float d = Vector3.DistanceSquared(at, px[i].C);
                        if (d < best) (best, pick) = (d, c);
                    }
                }
                bits |= (uint)pick << (2 * i);
            }
            BinaryPrimitives.WriteUInt16LittleEndian(o, a);
            BinaryPrimitives.WriteUInt16LittleEndian(o[2..], b);
            BinaryPrimitives.WriteUInt32LittleEndian(o[4..], bits);
        }

        static ushort Pack(Vector3 c) => (ushort)((int)Math.Clamp(MathF.Round(c.X * 31 / 255), 0, 31) << 11 | (int)Math.Clamp(MathF.Round(c.Y * 63 / 255), 0, 63) << 5 | (int)Math.Clamp(MathF.Round(c.Z * 31 / 255), 0, 31));
        static Vector3 Unpack(int v) => new((v >> 11) * 255 / 31f, (v >> 5 & 63) * 255 / 63f, (v & 31) * 255 / 31f);
    }
}
