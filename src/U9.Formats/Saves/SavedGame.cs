using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Objects;

namespace U9.Formats.Saves
{
    /// <summary>
    /// A saved game, savegame/u9game(n).sav: a head, a picture, then three kinds of parts with their length in front: the
    /// state of the program (processes.dat), the journal (diary.txt) and the objects of each map visited (nonfixed.N).
    /// docs/exe-research.md, section 23, describes it. What is not understood is kept byte for byte.
    /// </summary>
    public sealed partial class SavedGame
    {
        static readonly byte[] Mark = Encoding.ASCII.GetBytes("U9:008");
        const int HeadSize = 52, Flags = 8, FlagCount = 1024, Characters = Flags + FlagCount, CharacterSize = 316, CharacterCount = 512;
        const int StartPlace = Characters + CharacterSize * CharacterCount;
        const int CameraFixed = 57, SpriteSize = 310, FlightFlag = 176, ViewSize = 180, FlightSize = 173, CursorSize = 48;

        byte[] name, description, head, picture, state, diary;
        readonly SortedDictionary<int, byte[]> maps = new SortedDictionary<int, byte[]>();

        /// <summary>Where things are in the state; found again after each change of its length.</summary>
        int handles, camera, view, processes, characters2;

        public static SavedGame Load(string path) => Read(File.ReadAllBytes(path));

        public static SavedGame Read(byte[] file)
        {
            var g = new SavedGame();
            try
            {
                if (file.Length < 6 || !file.AsSpan(0, 6).SequenceEqual(Mark)) throw new InvalidDataException("This is not a saved game of Ultima IX (it does not begin with U9:008).");
                int at = 6;
                byte[] Take(int n)
                {
                    if (n < 0 || n > file.Length - at) throw new InvalidDataException("The saved game is cut short.");
                    at += n;
                    return file.AsSpan(at - n, n).ToArray();
                }
                int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
                g.name = Take(Int());
                g.description = Take(Int());
                g.head = Take(HeadSize);
                g.picture = Take(Int());
                g.state = Take(Int());
                g.diary = Take(Int());
                for (int map = Int(); map != -1; map = Int())
                {
                    if (map < 0 || map > 255 || g.maps.ContainsKey(map)) throw new InvalidDataException($"The saved game names a map {map} that cannot be.");
                    g.maps[map] = Take(Int());
                }
                if (at != file.Length) throw new InvalidDataException("There is something behind the end of the saved game.");
                g.Locate();
            }
            catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException) { throw new InvalidDataException("The saved game is damaged: a part of it is shorter than it must be.", e); }
            return g;
        }

        public byte[] ToBytes()
        {
            var s = new MemoryStream();
            void Int(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); s.Write(b); }
            void Part(byte[] b) { Int(b.Length); s.Write(b); }
            s.Write(Mark);
            Part(name);
            Part(description);
            s.Write(head);
            Part(picture);
            Part(state);
            Part(diary);
            foreach (var m in maps) { Int(m.Key); Part(m.Value); }
            Int(-1);
            return s.ToArray();
        }

        void Locate()
        {
            if (I32(0) != 8 || I32(4) != 2) throw new InvalidDataException($"The state of the saved game has version {I32(0)}.{I32(4)}; the game reads 8.2 only.");
            // behind the characters: the Avatar's place, the armor levels and two clocks; then the table of handles
            handles = -1;
            for (int at = StartPlace + 40; at < Math.Min(state.Length - 16, StartPlace + 400000) && handles < 0; at++)
            {
                int n = I32(at + 4);
                if (I32(at) != 1 || n < 1000 || n > 65536 || at + 12 + 12L * n > state.Length || I32(at + 8) < 0 || I32(at + 8) >= n) continue;
                bool good = true;
                for (int i = 0; i < n && good; i++) good = I32(at + 16 + 12 * i) is >= -1 and < 256;
                if (good) handles = at;
            }
            if (handles < 0) throw new InvalidDataException("The table of object handles was not found in the saved game.");
            camera = handles + 12 + 12 * I32(handles + 4);
            int sprites = I32(camera + 53);
            if (I32(camera) != 2 || sprites is < 0 or > 64) throw new InvalidDataException("The camera was not found in the saved game.");
            view = camera + CameraFixed + SpriteSize * sprites;
            if (I32(view) != 2) throw new InvalidDataException("The view was not found in the saved game.");
            processes = view + ViewSize + (InFlight ? FlightSize : 0) + CursorSize;

            // the characters are in the state twice; the second time, behind the processes, is the one that counts in the end
            characters2 = -1;
            for (int at = processes; at + 4 + CharacterSize * CharacterCount <= state.Length && characters2 < 0; at++)
            {
                if (I32(at) != 2 || !state.AsSpan(at + 8, 32).SequenceEqual(state.AsSpan(Characters + 4, 32))) continue;
                bool same = true;
                for (int i = 1; i < 352 && same; i++) same = state.AsSpan(at + 8 + CharacterSize * i, 32).SequenceEqual(state.AsSpan(Characters + 4 + CharacterSize * i, 32));
                if (same) characters2 = at + 4;
            }
            if (characters2 < 0) throw new InvalidDataException("The second table of the characters was not found in the saved game.");
        }

        int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(state.AsSpan(at));
        float F32(int at) => BinaryPrimitives.ReadSingleLittleEndian(state.AsSpan(at));
        void Put(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(state.AsSpan(at), v);
        void Put(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(state.AsSpan(at), v);

        void Cut(int at, int length)
        {
            state = state.AsSpan(0, at).ToArray().Concat(state.AsSpan(at + length).ToArray()).ToArray();
            Locate();
        }

        static string Text(byte[] b) => Encoding.Latin1.GetString(b).TrimEnd('\0');

        public string Name => Text(name);
        public string Description => Text(description);
        public string Diary => Text(diary);
        /// <summary>The picture the journal shows, 256 x 128 numbers of the palette static/ankh.pal behind 556 bytes; empty when the game had none to keep.</summary>
        public byte[] Picture => (byte[])picture.Clone();
        /// <summary>The maps whose objects are in the saved game: those visited, and 0, which holds the characters' belongings.</summary>
        public IEnumerable<int> Maps => maps.Keys;
        public int Map => BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(40));
        /// <summary>Where the Avatar stands, in object units (1024 to a chunk of the ground).</summary>
        public (int X, int Y, int Z) Place => (I32(StartPlace), I32(StartPlace + 4), I32(StartPlace + 8));
        /// <summary>A camera flight is going on (a scene): interface and control are taken away until it ends.</summary>
        public bool InFlight => I32(view + FlightFlag) != 0;

        /// <summary>A story flag, 0 to 1023; most are 0 or 1, some hold a small number.</summary>
        public int GetFlag(int n) => state[Flags + CheckFlag(n)];
        public void SetFlag(int n, int value)
        {
            if (value is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(value), "A story flag holds 0 to 255.");
            state[Flags + CheckFlag(n)] = (byte)value;
        }
        static int CheckFlag(int n) => n is >= 0 and < FlagCount ? n : throw new ArgumentOutOfRangeException(nameof(n), "Story flags have the numbers 0 to 1023.");

        /// <summary>The numbers of a character (0 is the Avatar).</summary>
        public SavedCharacter Character(int n) => n is >= 0 and < CharacterCount ? new SavedCharacter(this, n) : throw new ArgumentOutOfRangeException(nameof(n), "Characters have the numbers 0 to 511.");

        internal Span<byte> Raw(int n) => state.AsSpan(Characters + CharacterSize * n, CharacterSize);
        internal Span<byte> Raw2(int n) => state.AsSpan(characters2 + CharacterSize * n, CharacterSize);
    }

    public enum WeaponSkill { BareHands, OneHanded, TwoHanded, Staff, Bow }

    /// <summary>A character's numbers in a saved game. Every change goes into both tables that hold them.</summary>
    public sealed class SavedCharacter
    {
        readonly SavedGame game;
        public int Number { get; }
        internal SavedCharacter(SavedGame g, int n) { game = g; Number = n; }

        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(game.Raw2(Number).Slice(at));
        int Byte(int at) => game.Raw2(Number)[at];
        void PutU16(int at, int v, string what)
        {
            if (v is < 0 or > 65535) throw new ArgumentOutOfRangeException(what, $"{what} must be 0 to 65535.");
            BinaryPrimitives.WriteUInt16LittleEndian(game.Raw(Number).Slice(at), (ushort)v);
            BinaryPrimitives.WriteUInt16LittleEndian(game.Raw2(Number).Slice(at), (ushort)v);
        }
        internal void PutInt(int at, int v)
        {
            BinaryPrimitives.WriteInt32LittleEndian(game.Raw(Number).Slice(at), v);
            BinaryPrimitives.WriteInt32LittleEndian(game.Raw2(Number).Slice(at), v);
        }
        void PutPoints(int at, int v, string what)
        {
            if (v is < 0 or > 3) throw new ArgumentOutOfRangeException(what, $"{what} goes from 0 to 3.");
            game.Raw(Number)[at] = game.Raw2(Number)[at] = (byte)v;
        }

        public string Name
        {
            get { var b = game.Raw2(Number).Slice(4, 32); int z = b.IndexOf((byte)0); return Encoding.Latin1.GetString(z < 0 ? b : b[..z]); }
        }

        public int Health => U16(0x34);
        public int MaxHealth => U16(0x36);
        public int Mana => U16(0x3A);
        public int MaxMana => U16(0x3C);

        /// <summary>Health now; not above the largest.</summary>
        public void SetHealth(int v)
        {
            if (v < 1 || v > MaxHealth) throw new ArgumentOutOfRangeException("health", $"Health must be 1 to {MaxHealth}, the largest it can be now. Raise that first (maxhealth).");
            PutU16(0x34, v, "health");
        }
        /// <summary>The largest health, with its base value; heals fully, as the game does when it changes.</summary>
        public void SetMaxHealth(int v)
        {
            if (v < 1) throw new ArgumentOutOfRangeException("maxhealth", "The largest health must be at least 1.");
            PutU16(0x36, v, "maxhealth"); PutU16(0x38, v, "maxhealth"); PutU16(0x34, v, "maxhealth");
        }
        public void SetMana(int v)
        {
            if (v < 0 || v > MaxMana) throw new ArgumentOutOfRangeException("mana", $"Mana must be 0 to {MaxMana}, the largest it can be now. Raise that first (maxmana).");
            PutU16(0x3A, v, "mana");
        }
        public void SetMaxMana(int v) { PutU16(0x3C, v, "maxmana"); PutU16(0x3E, v, "maxmana"); PutU16(0x3A, v, "maxmana"); }

        /// <summary>0 to 3. Changing one leaves health and mana alone; in the game a point gained also gives 30 health or 10 mana.</summary>
        public int Strength { get => Byte(0x28); set => PutPoints(0x28, value, "strength"); }
        public int Dexterity { get => Byte(0x2C); set => PutPoints(0x2C, value, "dexterity"); }
        public int Intelligence { get => Byte(0x30); set => PutPoints(0x30, value, "intelligence"); }

        public int Skill(WeaponSkill s) => BinaryPrimitives.ReadInt32LittleEndian(game.Raw2(Number).Slice(0x124 + 4 * (int)s));
        public void SetSkill(WeaponSkill s, int v)
        {
            if (v is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(v), "A weapon skill goes from 0 to 3.");
            PutInt(0x124 + 4 * (int)s, v);
        }

        public bool KnowsSpell(int n) => (Byte(0x118 + CheckSpell(n) / 8) >> n % 8 & 1) != 0;
        public void SetSpell(int n, bool known)
        {
            int at = 0x118 + CheckSpell(n) / 8, bit = 1 << n % 8;
            byte b = (byte)(known ? Byte(at) | bit : Byte(at) & ~bit);
            game.Raw(Number)[at] = game.Raw2(Number)[at] = b;
        }
        static int CheckSpell(int n) => n is >= 0 and < 64 ? n : throw new ArgumentOutOfRangeException(nameof(n), "Spells have the numbers 0 to 63.");
    }
}
