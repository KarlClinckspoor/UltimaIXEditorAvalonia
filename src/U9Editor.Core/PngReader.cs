using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace U9Editor.Core
{
    /// <summary>A picture: RGBA bytes, top row first.</summary>
    public sealed record Picture(int Width, int Height, byte[] Rgba);

    /// <summary>Reads PNG pictures of every colour type and depth, but not interlaced ones.</summary>
    public static class PngReader
    {
        const int Most = 16384;

        public static bool IsPng(ReadOnlySpan<byte> b) => b.Length > 8 && BinaryPrimitives.ReadUInt64BigEndian(b) == 0x89504E470D0A1A0A;

        /// <summary>The picture; null when it is interlaced. Throws InvalidDataException for a damaged one.</summary>
        public static Picture Read(byte[] png)
        {
            if (!IsPng(png)) throw new InvalidDataException("Not a PNG picture.");
            int w = 0, h = 0, depth = 0, kind = 0;
            byte[] palette = null, clear = null;
            var packed = new MemoryStream();
            for (int at = 8; at + 12 <= png.Length;)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
                if (length < 0 || at + 12L + length > png.Length) throw new InvalidDataException("The PNG picture is cut short.");
                var data = png.AsSpan(at + 8, length);
                switch (System.Text.Encoding.ASCII.GetString(png, at + 4, 4))
                {
                    case "IHDR":
                        if (length < 13) throw new InvalidDataException("The PNG picture is damaged.");
                        (w, h, depth, kind) = (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data[4..]), data[8], data[9]);
                        if (data[12] != 0) return null;
                        break;
                    case "PLTE": palette = data.ToArray(); break;
                    case "tRNS": clear = data.ToArray(); break;
                    case "IDAT": packed.Write(data); break;
                }
                at += 12 + length;
            }
            int parts = kind switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
            if (w is < 1 or > Most || h is < 1 or > Most || parts == 0 || depth is not (1 or 2 or 4 or 8 or 16) || depth < 8 && parts > 1 || kind == 3 && (palette == null || depth == 16)) throw new InvalidDataException("The PNG picture is damaged.");
            int row = (w * parts * depth + 7) / 8, step = Math.Max(1, parts * depth / 8);
            var raw = new byte[(long)(row + 1) * h];
            packed.Position = 0;
            using (var z = new ZLibStream(packed, CompressionMode.Decompress))
                try { z.ReadExactly(raw); } catch (EndOfStreamException) { throw new InvalidDataException("The PNG picture is cut short."); }
            var line = new byte[row];
            var above = new byte[row];
            var o = new byte[4L * w * h];
            for (int y = 0; y < h; y++)
            {
                int from = y * (row + 1), filter = raw[from];
                if (filter > 4) throw new InvalidDataException("The PNG picture is damaged.");
                for (int i = 0; i < row; i++)
                {
                    int a = i >= step ? line[i - step] : 0, b = above[i], c = i >= step ? above[i - step] : 0;
                    line[i] = (byte)(raw[from + 1 + i] + filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Nearest(a, b, c), _ => 0 });
                }
                int Part(int i) => depth switch { 16 => line[2 * i], 8 => line[i], _ => line[i * depth / 8] >> (8 - depth - i * depth % 8) & (1 << depth) - 1 };
                int Whole(int i) => depth == 16 ? line[2 * i] << 8 | line[2 * i + 1] : Part(i);
                int Key(int k) => clear != null && clear.Length >= 2 * k + 2 ? clear[2 * k] << 8 | clear[2 * k + 1] : -1;
                for (int x = 0; x < w; x++)
                {
                    int t = 4 * (x + y * w), r, g, b, alpha = 255;
                    if (kind == 3)
                    {
                        int n = Part(x);
                        if (3 * n + 2 >= palette.Length) throw new InvalidDataException("The PNG picture is damaged.");
                        (r, g, b) = (palette[3 * n], palette[3 * n + 1], palette[3 * n + 2]);
                        if (clear != null && n < clear.Length) alpha = clear[n];
                    }
                    else if (kind is 0 or 4)
                    {
                        r = g = b = depth < 8 ? Part(x) * 255 / ((1 << depth) - 1) : Part(x * parts);
                        if (kind == 4) alpha = Part(2 * x + 1); else if (Whole(x) == Key(0)) alpha = 0;
                    }
                    else
                    {
                        (r, g, b) = (Part(x * parts), Part(x * parts + 1), Part(x * parts + 2));
                        if (kind == 6) alpha = Part(4 * x + 3);
                        else if (clear != null && Whole(3 * x) == Key(0) && Whole(3 * x + 1) == Key(1) && Whole(3 * x + 2) == Key(2)) alpha = 0;
                    }
                    (o[t], o[t + 1], o[t + 2], o[t + 3]) = ((byte)r, (byte)g, (byte)b, (byte)alpha);
                }
                (line, above) = (above, line);
            }
            return new Picture(w, h, o);
        }

        static int Nearest(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }
}
