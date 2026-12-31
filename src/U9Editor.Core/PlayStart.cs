using System;
using System.Buffers.Binary;
using System.Linq;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// A start point for u9.exe itself, with no loader or DLL to help: a small routine added to the copy of the program that a
    /// test run gets (never to the game's own). The game's message loop asks Windows for messages through it. Once a world
    /// and the Avatar are there for 2 s it does what the Linux loader's script does (see <see cref="PlayTest.Calls"/>): the map
    /// by its number, the Avatar to the point, and 2 s later the end of a fade and the cheats. Then it only passes the calls on.
    /// </summary>
    public static class PlayStart
    {
        /// <summary>The message loop's call of PeekMessageA (FF 15, the address in the import table).</summary>
        const uint Loop = 0x5D6FBA;
        static readonly byte[] LoopCall = { 0xFF, 0x15, 0x74, 0x03, 0x74, 0x00 };
        /// <summary>The functions the routine calls, by how they start: another version of the program has something else there.</summary>
        static readonly (uint Va, string Bytes)[] Expected =
        {
            (0x4DF250, "6AFF68ABD07200"), (0x49ED20, "558BEC6AFF682CB17200"), (0x49B7C0, "8B442418A820"), (0x49B7F0, "64A1000000006AFF"),
            (0x5BEC10, "33C0BAFFFF0000"),
        };

        // What the routine works with, before its code: state (0 waiting for a world, 1 it is up, 2 the Avatar is there,
        // 4 busy with a step, or done), since when (ms), map, position (3 floats), rotation (4 floats w, x, y, z: about the vertical), cheats (1 invulnerable, 2 fly).
        const int MapAt = 8, PositionAt = 12, RotationWAt = 24, CheatsAt = 40, CodeAt = 44;
        const uint Writable = 0xE0000060;       // code and data; run, read, write

        static readonly byte[] Code = Convert.FromHexString(
            "60" + "E800000000" + "5B" + "81EB32000000" + "89E5" +         // pushad; ebx = the data; ebp = esp
            "833D2802850000" + "0F8496000000" +                           // no Avatar yet ([850228]): out
            "833D1CF3980000" + "0F8489000000" +                                   // no NPC records ([98F31C]): out
            "FF1510017400" +                                              // GetTickCount
            "8B0B" + "E350" + "83F903" + "737A" +                         // state 0: first; 3 or more: out
            "2B4304" + "3DD0070000" + "7270" +                            // less than 2000 ms since: out
            "C70304000000" + "49" + "753F" +                              // busy (the calls may ask for messages too); it was 2: the cheats, the last step
            "8B4B08" + "B850F24D00" + "FFD0" + "85C0" + "7459" +          // 4DF250(ecx = map); no such map: out
            "6A00" + "8D5318" + "52" + "8D530C" + "52" + "6A00" + "6A00" + "50" +
            "8B0D28028500" + "B820ED4900" + "FFD0" + "89EC" +             // 49ED20(map, 0, 0, position, rotation, 0), ecx = [850228]
            "FF1510017400" + "C70301000000" +
            "FF03" + "894304" + "EB28" +                                  // first: the next state, since now; out
            "B9D8063201" + "B810EC5B00" + "FFD0" +                        // 5BEC10: ends a fade the map left behind, whose black picture would stay
            "B8C0B74900" + "F6432801" + "E817000000" +                    // the cheats: 49B7C0 and 49B7F0
            "B8F0B74900" + "F6432802" + "E809000000" +
            "89EC" + "61" + "FF2574037400" +                              // out: popad; on to PeekMessageA
            "7412" + "6A006A006A20" + "6A006A006A006A006A00" + "FFD0" +   // calls eax as a pressed key would, if the bit is set
            "C3");

        /// <summary>Why this program cannot be given a start point, or null.</summary>
        public static string Problem(byte[] image)
        {
            bool Has(uint va, byte[] bytes) => ExePatches.FileOffset(image, va) is >= 0 and var at && at + bytes.Length <= image.Length && image.AsSpan(at, bytes.Length).SequenceEqual(bytes);
            return Has(Loop, LoopCall) && Expected.All(e => Has(e.Va, Convert.FromHexString(e.Bytes))) ? null
                : "This u9.exe is not version 1.19f, the only one that can be started at a point.";
        }

        /// <summary>The program with the start in it, as new bytes: a section more at its end, and the message loop's call led there.</summary>
        public static byte[] Add(byte[] image, PlaySpot spot, bool invulnerable, bool fly)
        {
            if (Problem(image) is string problem) throw new InvalidOperationException(problem);
            int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(at));
            int pe = I(0x3C), optional = pe + 24, sections = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(pe + 6));
            int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(pe + 20)), entry = table + 40 * sections;
            int imageBase = I(optional + 28), sectionStep = I(optional + 32), fileStep = I(optional + 36), headers = I(optional + 60);
            static int Up(int n, int step) => (n + step - 1) / step * step;
            if (entry + 40 > headers || image.AsSpan(entry, 40).ContainsAnyExcept((byte)0)) throw new InvalidOperationException("u9.exe has no room for another section.");
            int last = table + 40 * (sections - 1), rva = Up(I(last + 12) + Math.Max(I(last + 8), I(last + 16)), sectionStep);
            int size = CodeAt + Code.Length, raw = Up(image.Length, fileStep), rawSize = Up(size, fileStep);

            var res = new byte[raw + rawSize];
            image.CopyTo(res, 0);
            void Put(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(res.AsSpan(at), v);
            void PutF(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(res.AsSpan(at), v);
            BinaryPrimitives.WriteUInt16LittleEndian(res.AsSpan(pe + 6), (ushort)(sections + 1));
            Put(optional + 56, Up(rva + size, sectionStep));      // the size of the whole in memory
            ".u9start"u8.CopyTo(res.AsSpan(entry));
            Put(entry + 8, size); Put(entry + 12, rva); Put(entry + 16, rawSize); Put(entry + 20, raw);
            BinaryPrimitives.WriteUInt32LittleEndian(res.AsSpan(entry + 36), Writable);

            Put(raw + MapAt, spot.Map);
            PutF(raw + PositionAt, spot.X); PutF(raw + PositionAt + 4, spot.Y); PutF(raw + PositionAt + 8, spot.Z);
            PutF(raw + RotationWAt, spot.Turn.W); PutF(raw + RotationWAt + 12, spot.Turn.Z);
            Put(raw + CheatsAt, (invulnerable ? 1 : 0) | (fly ? 2 : 0));
            Code.CopyTo(res, raw + CodeAt);

            int call = ExePatches.FileOffset(image, Loop);
            res[call] = 0xE8;       // call the routine; nop
            Put(call + 1, imageBase + rva + CodeAt - ((int)Loop + 5));
            res[call + 5] = 0x90;
            return res;
        }
    }
}
