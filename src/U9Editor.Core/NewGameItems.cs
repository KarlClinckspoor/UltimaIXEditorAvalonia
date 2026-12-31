using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>A thing the Avatar has from the start; Count is its amount (property 0x11), 0 for a single one.</summary>
    public readonly record struct StartItem(int Type, int Count = 0);

    /// <summary>
    /// What the Avatar has when a new game begins. u9.exe gives nothing: the parts of the screen panel come with things found
    /// on the way. The patch gives things as conversations do (NpcRecord::CreateItem, 0x4F37C0), so a compass, a book, the
    /// backpack or the belt turns into its part of the panel. Its code lies where the program reads a character from a text
    /// file (0x554160, for the option Start of the section Game, which then does nothing), and both ways into a new game call
    /// it in place of a file's removal: the program's own start (0x5540EE) and New Game in the menu (0x51E618).
    /// Kept with the start's place in u9.exe.patches.json. See docs/exe-research.md, "A new game's things".
    /// </summary>
    public static class NewGameItems
    {
        /// <summary>The things that become a part of the panel, the backpack first, for what follows goes into it. The belt is given after everything else: it would take things before the backpack does.</summary>
        public static readonly (int Type, string Name, string Shows)[] Parts =
        {
            (0x148B, "Backpack", "its button; without it other things lie on the ground at the start"),
            (0x14B3, "Compass", "the compass at the bottom left"),
            (0x3B2, "Journal", "the journal and the health bar"),
            (0x3B1, "Spellbook", "the spellbook and the mana bar"),
            (Belt, "Toolbelt", "the belt at the bottom of the screen"),
        };
        public const int Belt = 0x14B4, Most = 60;
        /// <summary>The usecode classes of gold and arrows: the game puts what is given of them onto the heap the Avatar has.</summary>
        public const int GoldClass = 0x38C, ArrowClass = 0x512;
        /// <summary>How many of these the Avatar can have, or null when the game counts them singly.</summary>
        public static int? HeapLimit(int usecode) => usecode switch { GoldClass => 9999, ArrowClass => 999, _ => null };

        const uint Routine = 0x554160, RoutineEnd = 0x554950, Remove = 0x711890, Give = 0x4F37C0, SetProperty = 0x4BF0D0, Root = 0x5C3FA0;
        static readonly uint[] Hooks = { 0x5540EE, 0x51E618 };
        static readonly (uint Va, string Bytes)[] Expected =
        {
            (Give, "6AFF6870DA7200"), (SetProperty, "53558B2DE0F09100"), (Root, "8B416083F8FF7E07"),
        };
        const int CodeAt = 4;

        /// <summary>The code with the list behind it.</summary>
        static byte[] Build(IReadOnlyList<StartItem> items)
        {
            var b = new List<byte>();
            void X(string hex) => b.AddRange(Convert.FromHexString(hex));
            void I(uint v) { var four = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(four, v); b.AddRange(four); }
            void Call(uint to) { b.Add(0xE8); I(to - (Routine + (uint)b.Count + 4)); }
            int Jump(string op) { X(op + "00"); return b.Count; }
            void Land(int from) => b[from - 1] = checked((byte)(sbyte)(b.Count - from));

            X("33C0C390");                              // the character file: return 0, as if there were none
            X("FF742404"); Call(Remove); X("59");       // the call this stands in for
            X("60");                                    // pushad
            X("833D1CF3980000"); int noPeople = Jump("74");       // no NPC records ([98F31C])
            X("8B0DC4593201"); Call(Root);              // the root window of [13259C4]
            X("85C0"); int noWindow = Jump("74");
            X("8BB8D8000000" + "85FF"); int noPanel = Jump("74"); // edi = the panel
            X("66C7475F0000");                          // no flashes, no sounds
            X("BE"); int list = b.Count; I(0);          // esi = the list
            int next = b.Count;
            X("0FB706" + "85C0"); int end = Jump("74");
            X("50" + "8B0D1CF39800"); Call(Give);       // the Avatar is record 0
            X("0FB74E02" + "83C604");
            X("85C0"); b.Add(0x74); b.Add((byte)(sbyte)(next - b.Count - 1));
            X("85C9"); b.Add(0x74); b.Add((byte)(sbyte)(next - b.Count - 1));
            X("51" + "6A11" + "8BC8"); Call(SetProperty);
            b.Add(0xEB); b.Add((byte)(sbyte)(next - b.Count - 1));
            Land(end);
            X("66C7475F0101");
            Land(noPeople); Land(noWindow); Land(noPanel);
            X("61C3");
            while (b.Count % 4 != 0) b.Add(0x90);
            var at = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(at, Routine + (uint)b.Count);
            for (int i = 0; i < 4; i++) b[list + i] = at[i];
            foreach (var i in items) I((uint)(i.Type | i.Count << 16));
            I(0);
            return b.ToArray();
        }

        static readonly int ListAt = Build(Array.Empty<StartItem>()).Length - 4;

        static byte[] HookCall(uint hook, uint to) { var c = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(c, to - (hook + 5)); return c; }

        static bool Has(byte[] image, uint va, ReadOnlySpan<byte> bytes) =>
            ExePatches.FileOffset(image, va) is >= 0 and var at && at + bytes.Length <= image.Length && image.AsSpan(at, bytes.Length).SequenceEqual(bytes);

        /// <summary>Whether a program is the version known here (1.19f, GOG), with or without the patch.</summary>
        static bool Fits(byte[] image) => Expected.All(e => Has(image, e.Va, Convert.FromHexString(e.Bytes))) &&
            Hooks.All(h => Has(image, h, new byte[] { 0xE8 }) && (Has(image, h + 1, HookCall(h, Remove)) || Has(image, h + 1, HookCall(h, Routine + CodeAt))));

        // the known version's sections lie so that every address here is 0x400C00 above its place in the file
        const uint FromFile = 0x400C00;
        public static bool IsItems(ExePatch p) => p.Offset >= Routine - FromFile && p.Offset < RoutineEnd - FromFile || Hooks.Any(h => p.Offset == h + 1 - FromFile);

        /// <summary>The things in a program's bytes: none when it is as it came, null when it is another version.</summary>
        public static List<StartItem> In(byte[] image)
        {
            if (!Fits(image)) return null;
            var res = new List<StartItem>();
            if (!Hooks.All(h => Has(image, h + 1, HookCall(h, Routine + CodeAt)))) return res;
            int at = ExePatches.FileOffset(image, Routine) + ListAt;
            for (; res.Count < Most && BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(at)) is not 0 and var v; at += 4) res.Add(new StartItem(v & 0xFFFF, v >>> 16));
            return res;
        }

        /// <summary>The things a game folder's new games begin with; null without a u9.exe of the known version.</summary>
        public static List<StartItem> Of(string gameRoot)
        {
            if (GamePaths.FindExe(gameRoot) is not string path) return null;
            var exe = File.ReadAllBytes(path);
            if (!Fits(exe)) return null;
            foreach (var p in ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), exe)?.Where(IsItems) ?? Array.Empty<ExePatch>()) p.New.CopyTo(exe, p.Offset);
            return In(exe);
        }

        /// <summary>Sets what new games begin with; an empty list puts the program's own way back. Written at once; the other patches stay.</summary>
        public static void Set(string gameRoot, IEnumerable<StartItem> items)
        {
            string path = GamePaths.FindExe(gameRoot) ?? throw new InvalidOperationException("There is no u9.exe in the game folder.");
            var exe = File.ReadAllBytes(path);
            if (!Fits(exe)) throw new InvalidOperationException("This u9.exe is not version 1.19f, the only one whose start the editor can change.");
            var list = items.OrderBy(i => i.Type == Belt ? 100 : Array.FindIndex(Parts, p => p.Type == i.Type) is >= 0 and var n ? n : Parts.Length).ToList();
            if (list.Count > Most) throw new InvalidOperationException($"A new game can begin with at most {Most} things.");
            if (list.FirstOrDefault(i => i.Type is < 1 or > 0xFFFF || i.Count is < 0 or > 0xFFFF) is { Type: not 0 } bad) throw new InvalidOperationException($"There is no thing {bad.Type} with the amount {bad.Count}.");
            var patches = (ExePatchFile.Load(ExePatchFile.PathIn(gameRoot), exe) ?? new List<ExePatch>()).Where(p => !IsItems(p)).ToList();
            if (list.Count > 0)
            {
                void Put(uint va, byte[] value, string note)
                {
                    int at = ExePatches.FileOffset(exe, va);
                    patches.Add(new ExePatch { Offset = at, Old = exe.AsSpan(at, value.Length).ToArray(), New = value, Note = note });
                }
                var code = Build(list);
                if (code.Length > RoutineEnd - Routine) throw new InvalidOperationException("Too many things.");
                Put(Routine, code, "New game: " + string.Join(", ", list.Select(i => "type " + i.Type + (i.Count > 0 ? " x " + i.Count : ""))));
                foreach (uint h in Hooks) Put(h + 1, HookCall(h, Routine + CodeAt), "New game: gives the Avatar its things");
            }
            ExePatchFile.Save(ExePatchFile.PathIn(gameRoot), FileId.Of(exe), patches);
        }

        /// <summary>Takes the things of one image over into another, so that only other differences are left.</summary>
        internal static void Copy(byte[] from, byte[] to)
        {
            if (!Fits(from) || !Fits(to)) return;
            int at = ExePatches.FileOffset(from, Routine), n = (int)(RoutineEnd - Routine);
            from.AsSpan(at, n).CopyTo(to.AsSpan(at));
            foreach (uint h in Hooks) { at = ExePatches.FileOffset(from, h + 1); from.AsSpan(at, 4).CopyTo(to.AsSpan(at)); }
        }
    }
}
