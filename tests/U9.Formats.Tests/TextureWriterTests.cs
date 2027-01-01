using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using Xunit;

namespace U9.Formats.Tests
{
    public class TextureWriterTests
    {
        static byte[] Palette() { var p = new byte[1024]; for (int i = 0; i < 256; i++) { p[4 * i] = (byte)((i >> 5) * 255 / 7); p[4 * i + 1] = (byte)((i >> 2 & 7) * 255 / 7); p[4 * i + 2] = (byte)((i & 3) * 255 / 3); } return p; }

        static byte[] Picture(int w, int h, Func<int, int, (int, int, int, int)> at)
        {
            var p = new byte[4 * w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var (r, g, b, a) = at(x, y); int i = 4 * (x + y * w); (p[i], p[i + 1], p[i + 2], p[i + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a); }
            return p;
        }

        /// <summary>The largest picture of a compressed record.</summary>
        static byte[] Unpacked(byte[] rec)
        {
            int f = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(16)), w = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 4)), h = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 8));
            int at = f + (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 0x14));
            var o = new byte[4 * w * h];
            for (int b = 0; b < w * h / 16; b++, at += 8)
            {
                int c0 = BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(at)), c1 = BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(at + 2));
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(at + 4));
                int[] U(int c) => new[] { (c >> 11) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31, 255 };
                int[] A = U(c0), B = U(c1);
                for (int i = 0; i < 16; i++)
                {
                    int p = (int)(bits >> (2 * i)) & 3, t = 4 * (4 * (b % (w / 4)) + (i & 3) + (4 * (b / (w / 4)) + (i >> 2)) * w);
                    for (int k = 0; k < 4; k++) o[t + k] = (byte)(p == 0 ? A[k] : p == 1 ? B[k] : c0 > c1 ? (p == 2 ? (2 * A[k] + B[k]) / 3 : (A[k] + 2 * B[k]) / 3) : p == 2 ? (A[k] + B[k]) / 2 : 0);
                }
            }
            return o;
        }

        static byte[] OfPalette(byte[] rec, byte[] pal)
        {
            int f = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(16)), w = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 4)), h = (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 8));
            int at = f + (int)BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(f + 0x14));
            var o = new byte[4 * w * h];
            for (int i = 0; i < w * h; i++) { int c = rec[at + i]; if (c != 254) { pal.AsSpan(4 * c, 3).CopyTo(o.AsSpan(4 * i)); o[4 * i + 3] = 255; } }
            return o;
        }

        static double Off(byte[] a, byte[] b) { long d = 0; for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]); return (double)d / a.Length; }

        [Theory]
        [InlineData(1024, 1024, 256, 256)]
        [InlineData(1024, 512, 256, 128)]
        [InlineData(100, 100, 128, 128)]
        [InlineData(4, 4, 16, 16)]
        [InlineData(2000, 20, 256, 64)]
        [InlineData(64, 256, 64, 256)]
        public void A_picture_gets_a_size_the_game_draws(int w, int h, int tw, int th) => Assert.Equal((tw, th), TextureWriter.SizeFor(w, h));

        [Fact]
        public void A_picture_comes_back_from_all_three_forms()
        {
            var pal = Palette();
            var px = Picture(64, 128, (x, y) => (4 * x, 2 * y, 128, 255));
            var t = TextureWriter.Build(px, 64, 128, pal);
            var back = Bitmap16.ReadFrame(t.Bitmap16, 0);
            Assert.Equal((64, 128, 4, false), (back.Width, back.Height, back.Format, back.HasTransparency));
            Assert.InRange(Off(px, back.Rgba), 0, 3);
            Assert.InRange(Off(px, Unpacked(t.BitmapC)), 0, 4);
            Assert.InRange(Off(px, OfPalette(t.BitmapSh, pal)), 0, 30);
        }

        [Fact]
        public void Holes_stay_holes_in_all_three_forms()
        {
            var px = Picture(64, 64, (x, y) => (200, 40, 255, (x / 8 + y / 8) % 2 == 0 ? 255 : 0));
            var t = TextureWriter.Build(px, 64, 64, Palette());
            foreach (var back in new[] { Bitmap16.ReadFrame(t.Bitmap16, 0).Rgba, Unpacked(t.BitmapC), OfPalette(t.BitmapSh, Palette()) })
                for (int i = 3; i < px.Length; i += 4) Assert.Equal(px[i], back[i]);
            Assert.Throws<ArgumentException>(() => TextureWriter.Build(new byte[4 * 32 * 32], 32, 32, Palette()));
            Assert.Throws<ArgumentException>(() => TextureWriter.Build(new byte[4 * 48 * 32], 48, 32, Palette()));
        }

        [Fact]
        public void Pure_magenta_that_is_to_be_seen_is_seen()
        {
            var t = TextureWriter.Build(Picture(16, 16, (_, _) => (255, 0, 255, 255)), 16, 16, Palette());
            Assert.All(Enumerable.Range(0, 256), i => Assert.Equal(255, Bitmap16.ReadFrame(t.Bitmap16, 0).Rgba[4 * i + 3]));
        }

        /// <summary>The game's own textures, made again from their pixels, have the same layout to the byte.</summary>
        [Fact]
        public void The_games_textures_are_laid_out_the_same()
        {
            GameData.Require();
            FlxArchive Open(string n) => FlxArchive.Open(Directory.EnumerateFiles(Path.Combine(GameData.Root, "static"), n, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Single());
            var files = TextureRecords.Files.Select(Open).ToArray();
            var pal = File.ReadAllBytes(Path.Combine(GameData.Root, "static", "ankh.pal"));
            int seen = 0, clear = 0;
            double sh = 0, packed = 0;
            for (int i = 1; i < 8000; i += 7)
            {
                var was = files.Select(f => i < f.Count ? f.Read(i) : null).ToArray();
                if (was.Any(x => x == null) || Bitmap16.FrameCount(was[0]) != 1 || BitConverter.ToUInt16(was[2], 6) != 1 || was[0][2] == 0) continue;
                var p = Bitmap16.ReadFrame(was[0], 0);
                if (p.Format == 3 || TextureWriter.Side(p.Width) != p.Width || TextureWriter.Side(p.Height) != p.Height) continue;
                if ((p.Format == 5) != p.HasTransparency) continue;
                if (was.Take(3).Any(r => BitConverter.ToUInt16(r, 0) != p.Width || BitConverter.ToUInt16(r, 4) != p.Height)) continue;       // a few are smaller in one file
                if (new[] { 0, 1, 2 }.Any(k => (was[k][27] & 0x40) == 0 != p.HasTransparency)) continue;       // some name a key colour they do not use
                var now = TextureWriter.Build(p.Rgba, p.Width, p.Height, pal).Parts;
                for (int k = 0; k < 3; k++)
                {
                    Assert.Equal(was[k].Length, now[k].Length);
                    int pixels = 24 + 0x14 + 4 * (k == 2 ? now[k][2] + 1 : p.Height);      // a compressed picture says where its copies are; the rest is filler
                    for (int b = 0; b < pixels; b++)
                        if (b is < 24 or > 27 && was[k][b] != now[k][b]) Assert.Fail($"texture {i}, file {k}, byte 0x{b:X}: {was[k][b]:X2} and not {now[k][b]:X2}");
                    // the key colour and a colour number differ; what kind of picture it is does not
                    Assert.Equal(was[k][25] & 15, now[k][25] & 15);
                    Assert.Equal(was[k][27] & 0xF0, now[k][27] & 0xF0);
                    for (int b = 4; b < 48; b++) if (b is < 16 or >= 20 && was[k + 3][b] != now[k + 3][b]) Assert.Fail($"texture {i}, table {k}, byte 0x{b:X}: {was[k + 3][b]:X2} and not {now[k + 3][b]:X2}");
                }
                if (!p.HasTransparency) Assert.Equal(was[0].AsSpan(0x2C + 4 * p.Height, 2 * p.Width * p.Height).ToArray(), now[0].AsSpan(0x2C + 4 * p.Height, 2 * p.Width * p.Height).ToArray());
                else clear++;
                sh += Off(OfPalette(was[1], pal), OfPalette(now[1], pal)); packed += Off(Unpacked(was[2]), Unpacked(now[2]));
                seen++;
            }
            foreach (var f in files) f.Dispose();
            Assert.InRange(seen, 300, 8000);
            Assert.InRange(clear, 20, 8000);
            Assert.InRange(sh / seen, 0, 8);
            Assert.InRange(packed / seen, 0, 4);
        }

        [Fact]
        public void Records_are_added_to_an_archive_in_place()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".flx");
            try
            {
                var a = new FlxArchive();
                a.Resize(6);
                a.Write(1, new byte[] { 1, 2, 3 }); a.Write(2, new byte[] { 4 }); a.Write(3, new byte[] { 5 });
                a.Save(path);
                FlxArchive.Append(path, new Dictionary<int, byte[]> { [4] = new byte[] { 9, 9 }, [1] = new byte[] { 7 }, [2] = null });
                using var b = FlxArchive.Open(path);
                Assert.Equal(new[] { 1, 3, 4 }, b.UsedIndices());
                Assert.Equal(new byte[] { 7 }, b.Read(1)); Assert.Equal(new byte[] { 5 }, b.Read(3)); Assert.Equal(new byte[] { 9, 9 }, b.Read(4));
                Assert.Equal(new FileInfo(path).Length, BitConverter.ToUInt32(File.ReadAllBytes(path), 0x58));
            }
            finally { File.Delete(path); }
        }
    }
}
