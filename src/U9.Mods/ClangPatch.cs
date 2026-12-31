using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace U9.Mods
{
    /// <summary>
    /// u9_clang.patch of the clang build: what turns the player's own u9.exe into u9_clang.exe. The patch names the programs
    /// it takes by size and SHA-256, and the SHA-256 of what comes out; both are checked here.
    /// Little-endian: "U9PATCH1", size and hash of the program, size and hash of the result, a count, and that many pieces
    /// (place, length, bytes). For each further program: "U9ALSO01", its size and hash, the result's hash, a count, pieces on top.
    /// </summary>
    public static class ClangPatch
    {
        public const string Name = "u9_clang.patch", ResultName = "u9_clang.exe";
        const int HeadSize = 84, AlsoSize = 80;
        const int LargestResult = 64 << 20;

        public static bool IsPatch(ReadOnlySpan<byte> bytes) => bytes.StartsWith("U9PATCH1"u8);

        /// <summary>u9_clang.exe's bytes. Throws InvalidDataException for a program the patch is not made for, and for a damaged patch.</summary>
        public static byte[] Apply(byte[] program, byte[] patch)
        {
            if (!IsPatch(patch) || patch.Length < HeadSize) throw Damaged();
            int Int(int at) => at >= 0 && at <= patch.Length - 4 ? BinaryPrimitives.ReadInt32LittleEndian(patch.AsSpan(at)) : throw Damaged();
            var hash = SHA256.HashData(program);
            bool Mine(int at) => Int(at) == program.Length && patch.AsSpan(at + 4, 32).SequenceEqual(hash);

            bool found = Mine(8);
            int size = Int(44), expected = 48;
            if (size is <= 0 or > LargestResult) throw Damaged();
            var result = new byte[size];
            program.AsSpan(0, Math.Min(size, program.Length)).CopyTo(result);
            int Pieces(int at, int count, bool write)
            {
                for (int i = 0; i < count; i++)
                {
                    int place = Int(at), length = Int(at + 4);
                    at += 8;
                    if (place < 0 || length < 0 || length > patch.Length - at || place > size - length) throw Damaged();
                    if (write) patch.AsSpan(at, length).CopyTo(result.AsSpan(place));
                    at += length;
                }
                return at;
            }
            int next = Pieces(HeadSize, Int(80), true);
            while (next < patch.Length)
            {
                if (next > patch.Length - AlsoSize || !patch.AsSpan(next, 8).SequenceEqual("U9ALSO01"u8)) throw Damaged();
                bool this_ = !found && Mine(next + 8);
                if (this_) { found = true; expected = next + 44; }
                next = Pieces(next + AlsoSize, Int(next + 76), this_);
            }
            if (!found) throw new InvalidDataException("The clang build cannot be made from this u9.exe. It has to be the one GOG sells, or the unofficial version 1.19f, unchanged.");
            if (!patch.AsSpan(expected, 32).SequenceEqual(SHA256.HashData(result))) throw Damaged();
            return result;
        }

        static InvalidDataException Damaged() => new($"{Name} is damaged.");
    }
}
