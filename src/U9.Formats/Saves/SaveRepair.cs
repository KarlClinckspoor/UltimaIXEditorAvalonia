using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;

namespace U9.Formats.Saves
{
    /// <summary>Something in a saved game that makes the original game crash, or may.</summary>
    public enum SaveFault
    {
        /// <summary>Saved while silver serpent venom works: crashes at every load.</summary>
        SerpentVenom,
        /// <summary>Saved within about 2 seconds of drinking a white potion (Infernal Armor): crashes at every load.</summary>
        ArmorFade,
        /// <summary>Saved while Armageddon was being cast: crashes at every load.</summary>
        Armageddon,
        /// <summary>Saved in a fight less than a picture before a blow lands: crashes at every load. Found only with <see cref="SavedGame.Animations"/>.</summary>
        Blow,
        /// <summary>Saved while the doors of a wardrobe swing: crashes at every load.</summary>
        WardrobeDoors,
        /// <summary>Saved during Time Stop: after loading the world may stand still, and the next Time Stop crashes the game.</summary>
        TimeStop,
        /// <summary>Saved on the way to a chair or bed, or on it: the Avatar steps over 15 units only instead of 50, or keeps the marks of one who lies, for good.</summary>
        Seat,
        /// <summary>Saved within 5 seconds of a purple potion: the Avatar takes no damage, for good.</summary>
        Invulnerable,
        /// <summary>The Avatar is invisible without a spell that would end it.</summary>
        Invisible,
        /// <summary>Saved while an invisibility spell worked: loading loses the mark that it has to end, so the Avatar may stay invisible for good.</summary>
        InvisibilityRunning,
        /// <summary>Saved while the camera flew by itself: can crash when the flight ends, or leaves the interface hidden.</summary>
        CameraFlight,
        /// <summary>Saved while poisoned: loading writes over the process of the green edge. About 1 in 300 cannot be loaded (<see cref="SavedGame.PoisonStopsLoading"/>); in the others only the edge is wrong.</summary>
        PoisonEdge,
        /// <summary>A door this program put on another map to move the Avatar is still there, and would take them away again.</summary>
        UsedDoor,
        /// <summary>Such a door is on the map the Avatar is on: it takes them to another map when they step on it, at once when they stand there. As it should be until they have gone.</summary>
        WaitingDoor,
        /// <summary>Saved while the Wizard Eye flew: its story flag stays set, and the mouse does nothing in the world until the spell is cast again and ends.</summary>
        WizardEye,
        /// <summary>A ship under way on the Avatar's map: after loading, the game hands it to the player, whoever steered it. As it should be when that was the Avatar.</summary>
        ShipUnderWay,
    }

    public sealed partial class SavedGame
    {
        const int VenomType = 0xD2, FadeType = 0x99, ArmageddonType = 0x97, PoisonType = 0xA3, LastType = 0xE4;
        /// <summary>The part all processes write first: nine numbers and a name of 100 bytes.</summary>
        const int BaseSize = 136;
        const int WardrobeType = 0x3C, TimeStopType = 0x87, InvisibilityType = 0x84;
        /// <summary>Bits of the number at 0x48 of a character.</summary>
        const int State = 0x48, InvulnerableBit = 1, InvisibleBit = 0x200;
        const float WrongStep = 15, RightStep = 50;
        /// <summary>Marks of the Avatar's movement: 0x4000 is missing while they sit or lie, the others are set then.</summary>
        const int Standing = 0x4000, SeatMarks = 0xE00;
        const int VenomFlag = 0x1E3, VenomMark = 0x400, WizardEyeFlag = 766;
        /// <summary>The way of moving of ships, in a character's record.</summary>
        const int Controller = 0xB0, ShipController = 19;

        /// <summary>Whether a process's own part can begin here: a name that ends inside its 100 bytes, version 0, at most ten objects.</summary>
        bool IsProcessPart(int at)
        {
            if (at + BaseSize + 12 > characters2) return false;
            int z = state.AsSpan(at + 36, 100).IndexOf((byte)0);
            if (z < 3) return false;
            foreach (byte c in state.AsSpan(at + 36, z)) if (c is < 32 or > 126) return false;
            return I32(at + BaseSize) == 0 && I32(at + BaseSize + 4) is >= 0 and <= 10;
        }

        int EndOfProcessPart(int at) => at + BaseSize + 12 + 4 * I32(at + BaseSize + 4);

        bool IsType(int at) => at + 4 <= characters2 && (I32(at) == -1 || I32(at) is > 0 and <= LastType);

        /// <summary>
        /// The records of one type in the list of processes, as (start, end). They have no length, so each must fit what its
        /// class writes, and another record or the end of the list must follow.
        /// </summary>
        /// <param name="lead">Bytes the class writes before the common part.</param>
        /// <param name="own">Bytes it writes behind it.</param>
        IEnumerable<(int Start, int End)> Records(int type, int lead, int own, Func<int, int, bool> fits)
        {
            for (int at = processes; at + 4 + lead + BaseSize + 12 + own < characters2; at++)
            {
                if (I32(at) != type || !IsProcessPart(at + 4 + lead)) continue;
                int mine = EndOfProcessPart(at + 4 + lead), end = mine + own;
                if (IsType(end) && fits(at, mine)) yield return (at, end);
            }
        }

        List<(int Start, int End)> VenomRecords() => Records(VenomType, 0, 24, (_, own) => I32(own) == 0).ToList();
        // only the fading in (the number at 12 is 0) takes model and light from a spell that has none
        List<(int Start, int End)> FadeRecords() => Records(FadeType, 0, 36, (_, own) => I32(own) == 1 && I32(own + 12) == 0).ToList();
        List<(int Start, int End)> PoisonRecords() => Records(PoisonType, 4, 18, (at, _) => F32(at + 4) == 1.4f).ToList();

        /// <summary>
        /// Whether a saved game with <see cref="SaveFault.PoisonEdge"/> cannot be loaded. The game reads its file 4096 bytes at a
        /// time and writes the last 14 bytes of the record where it should read them, which fails when such a piece ends in them.
        /// </summary>
        public bool PoisonStopsLoading => PoisonRecords().Any(r => (4096 - (r.End - 14) % 4096) % 4096 < 14);

        /// <summary>An invisibility spell: the part of every spell (version 4, 60 bytes, the spell's number at 24), then version 1 and four zeros.</summary>
        List<(int Start, int End)> InvisibilityRecords() => Records(InvisibilityType, 0, 80, (_, own) => I32(own) == 4 && I32(own + 24) == 0x1A && I32(own + 60) == 1).ToList();

        /// <summary>Things that are used write 152 bytes more (0x65D320); then come version 2, the angle and step of the doors, whether they open, and four zeros.</summary>
        List<(int Start, int End)> WardrobeRecords() => Records(WardrobeType, 0, 152 + 29, (_, own) => I32(own) == 0 && I32(own + 152) == 2 && I32(own + 156) == 110 && I32(own + 160) == 10).ToList();

        List<(int Start, int End)> ArmageddonRecords() => BareRecords(ArmageddonType);
        List<(int Start, int End)> TimeStopRecords() => BareRecords(TimeStopType);

        /// <summary>
        /// Armageddon and Time Stop write nothing but their type: a number right in front of the next record. Other records can
        /// end in the same number, so it counts only when a running spell has no record of its own.
        /// </summary>
        List<(int Start, int End)> BareRecords(int type) => SpellsWithoutRecord().Count > 0 ? BareNumbers(type) : new();

        /// <summary>Takes one out, and its number off the list of running spells: left there, it would vouch for the next such number.</summary>
        void CutBare(int type)
        {
            var found = BareRecords(type);
            if (found.Count == 0) return;
            var without = SpellsWithoutRecord();
            if (BareNumbers(ArmageddonType).Count + BareNumbers(TimeStopType).Count > without.Count)
                throw new InvalidDataException("More than one place in the saved game looks like Time Stop or Armageddon, and which one it is cannot be told. Nothing was changed.");
            foreach (var (start, end) in Enumerable.Reverse(found))
            {
                int list = SpellList(), id = without[^1];
                without.RemoveAt(without.Count - 1);
                int k = Enumerable.Range(0, I32(list + 4)).First(i => I32(list + 8 + 4 * i) == id);
                Put(list + 4, I32(list + 4) - 1);
                Cut(list + 8 + 4 * k, 4);           // behind the processes, so their places stay
                Cut(start, end - start);
            }
        }

        /// <summary>
        /// The list of running spells (0, how many, the numbers of their processes), or -1 when what stands before it is not as
        /// expected: behind the interface come the lights, two lists of 70 bytes each, and the weather with a list of numbers.
        /// </summary>
        int SpellList()
        {
            bool Is(int at, int version) => at >= 0 && at + 4 <= state.Length && I32(at) == version;
            int CountAt(int at, int most) => at + 4 <= state.Length && I32(at) is >= 0 and var n && n <= most ? n : -1;
            int lights = Panel + 4 + 11 + 11 + 4 + 1 + 8192;
            if (!Is(Panel, 3) || !Is(lights, 1)) return -1;
            int at = lights + 20;
            for (int i = 0; i < 2; i++)
            {
                int n = CountAt(at, 5000);
                if (n < 0) return -1;
                at += 4 + 70 * n;
            }
            at += 100;
            if (!Is(at, 2)) return -1;
            int numbers = CountAt(at + 161, 100);
            if (numbers < 0) return -1;
            at += 161 + 4 + 4 * numbers + 40;
            int spells = Is(at, 0) ? CountAt(at + 4, 200) : -1;
            return spells >= 0 && Is(at + 8 + 4 * spells, 1) ? at : -1;      // the physics follow, version 1
        }

        /// <summary>The numbers of running spells that no process in the saved game has.</summary>
        List<int> SpellsWithoutRecord()
        {
            int list = SpellList();
            if (list < 0) return new();
            var ids = Enumerable.Range(0, I32(list + 4)).Select(i => I32(list + 8 + 4 * i)).ToList();
            if (ids.Count == 0) return ids;
            for (int at = processes; at + 8 < characters2; at++)
                if (I32(at) is > 0 and <= LastType and var type)
                    foreach (int lead in LeadsOf(type))
                        if (at + 8 + lead <= characters2 && ids.Contains(I32(at + 4 + lead)) && IsProcessPart(at + 4 + lead)) ids.Remove(I32(at + 4 + lead));
            return ids;
        }

        List<(int Start, int End)> BareNumbers(int type)
        {
            var l = new List<(int, int)>();
            for (int at = processes; at + 8 <= characters2; at++)
            {
                if (I32(at) != type) continue;
                int next = I32(at + 4);
                bool end = next == -1 && at + 8 < characters2 && I32(at + 8) == 1;      // the end of the list, then the loaded chunks
                bool record = next is > 0 and <= LastType && LeadsOf(next).Any(k => IsProcessPart(at + 8 + k));
                if (end || record) l.Add((at, at + 4));
            }
            return l;
        }

        /// <summary>How many bytes a type may write in front of the common part.</summary>
        static int[] LeadsOf(int type) => type switch
        {
            0x55 or 0x60 or 0x61 => new[] { 10 },       // movement of people
            0x5F => new[] { 18 },                       // of brutes
            MovementType => new[] { 45 },               // of the Avatar
            _ => new[] { 0, 4 },
        };

        /// <summary>The own part of the Avatar's movement, or -1 when it is not as expected: marks at 4, the height they can step over at 290 (a float).</summary>
        int OwnMovement()
        {
            for (int at = processes; at + 400 <= characters2; at++)
            {
                if (I32(at) != MovementType || I32(at + 4) != 3 || !IsProcessPart(at + 49)) continue;
                int own = EndOfProcessPart(at + 49);
                return I32(own) == 1 && own + 294 <= characters2 ? own : -1;
            }
            return -1;
        }

        /// <summary>Who sits or lies is not in a saved game, so after loading these are leftovers in any case.</summary>
        bool HasSeatMarks => OwnMovement() is > 0 and var own && (F32(own + 290) == WrongStep || (I32(own + 4) & Standing) == 0);

        void StandUp()
        {
            if (!HasSeatMarks) return;
            int own = OwnMovement();
            Put(own + 290, RightStep);
            Put(own + 4, I32(own + 4) & ~SeatMarks | Standing);
            FreeSeat();
        }

        const int ChairClass = 0x227, BedClass = 0x222, SeatTaken = 0x58;
        const uint InUse = 0x4000;
        /// <summary>The usecode class of a type (TYPES.DAT), or null: without it the chair or bed the Avatar was on stays marked as in use.</summary>
        public Func<int, int> ClassOf { get; set; }
        /// <summary>Whether the last seat repair found the chair or bed and made it free.</summary>
        public bool SeatFreed { get; private set; }

        /// <summary>
        /// A chair or bed in use cannot be used by anybody. Which one the Avatar was going to is not saved, so it is made free
        /// only when it is the one marked piece around, and near: another may have somebody on it.
        /// </summary>
        void FreeSeat()
        {
            SeatFreed = false;
            if (ClassOf == null || !maps.TryGetValue(Map, out var bytes)) return;
            var here = ObjectMap.Read((byte[])bytes.Clone(), ObjectFileKind.Nonfixed);
            var (x, y, _) = Place;
            double Away(MapObject o) => Math.Sqrt(Math.Pow(o.MapX - x, 2) + Math.Pow(o.MapY - y, 2)) / 128;
            var marked = here.Objects.Where(o => (o.Flags & InUse) != 0 && Away(o) < 15 && ClassOf(o.Type) is ChairClass or BedClass).ToList();
            if (marked.Count != 1 || Away(marked[0]) > 3) return;
            here.ClearFlags(marked[0], InUse);
            foreach (var p in here.PropertiesOf(marked[0]).Where(p => p.Id == SeatTaken).ToList()) here.RemoveProperty(marked[0], p);
            maps[Map] = here.ToBytes();
            SeatFreed = true;
        }

        /// <summary>Whether a fault is taken out only when named: this one can be as it should be.</summary>
        public static bool OnlyWhenNamed(SaveFault f) => f is SaveFault.ShipUnderWay or SaveFault.WaitingDoor;

        /// <summary>The game takes a ship with this flag for the one the player steers when it loads it (0x622750).</summary>
        List<MapObject> ShipsUnderWay(ObjectMap here) => here.Objects.Where(o => (o.Flags & InUse) != 0 && o.Type is > 0 and < CharacterCount && Raw2(o.Type)[Controller] == ShipController).ToList();
        bool HasShipUnderWay => maps.TryGetValue(Map, out var bytes) && ShipsUnderWay(ObjectMap.Read(bytes, ObjectFileKind.Nonfixed)).Count > 0;

        void StopShips()
        {
            if (!maps.TryGetValue(Map, out var bytes)) return;
            var here = ObjectMap.Read((byte[])bytes.Clone(), ObjectFileKind.Nonfixed);
            var ships = ShipsUnderWay(here);
            if (ships.Count == 0) return;
            foreach (var s in ships) here.ClearFlags(s, InUse);
            maps[Map] = here.ToBytes();
        }

        int AvatarState => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Raw2(0).Slice(State));
        void ClearAvatarState(int bit) => Character(0).PutInt(State, AvatarState & ~bit);

        bool HasSpell(int type)
        {
            for (int at = processes; at + 4 < characters2; at++) if (I32(at) == type && IsProcessPart(at + 4)) return true;
            return false;
        }

        /// <summary>The maps whose objects cannot be read: the saved game is damaged there, and its faults cannot be looked for.</summary>
        public IReadOnlyList<int> DamagedMaps()
        {
            var bad = new List<int>();
            foreach (var (map, bytes) in maps)
                try { ObjectMap.Read(bytes, ObjectFileKind.Nonfixed); }
                catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException) { bad.Add(map); }
            return bad;
        }

        /// <summary>What in this saved game crashes the original game, or may.</summary>
        public IReadOnlyList<SaveFault> Faults()
        {
            var l = new List<SaveFault>();
            if (VenomRecords().Count > 0) l.Add(SaveFault.SerpentVenom);
            if (FadeRecords().Count > 0) l.Add(SaveFault.ArmorFade);
            if (ArmageddonRecords().Count > 0) l.Add(SaveFault.Armageddon);
            if (WardrobeRecords().Count > 0) l.Add(SaveFault.WardrobeDoors);
            if (TimeStopRecords().Count > 0) l.Add(SaveFault.TimeStop);
            if (Blows().Count > 0) l.Add(SaveFault.Blow);
            if (InFlight) l.Add(SaveFault.CameraFlight);
            if (HasSeatMarks) l.Add(SaveFault.Seat);
            if ((AvatarState & InvulnerableBit) != 0) l.Add(SaveFault.Invulnerable);
            if ((AvatarState & InvisibleBit) != 0 && !HasSpell(InvisibilityType)) l.Add(SaveFault.Invisible);
            if (InvisibilityRecords().Count > 0) l.Add(SaveFault.InvisibilityRunning);
            if (PoisonRecords().Count > 0) l.Add(SaveFault.PoisonEdge);
            if (UsedDoors().Count > 0) l.Add(SaveFault.UsedDoor);
            if (HasWaitingDoor) l.Add(SaveFault.WaitingDoor);
            if (GetFlag(WizardEyeFlag) != 0) l.Add(SaveFault.WizardEye);
            if (HasShipUnderWay) l.Add(SaveFault.ShipUnderWay);
            return l;
        }

        /// <summary>Takes a fault out, so that the original game can load the saved game. Nothing happens when it is not there.</summary>
        public void Repair(SaveFault fault)
        {
            switch (fault)
            {
                case SaveFault.SerpentVenom:
                    if (VenomRecords().Count == 0) return;
                    CutAll(VenomRecords);
                    // what the end of the venom does, without its damage: the mark of the drinker and the story flag
                    var avatar = Character(0);
                    avatar.PutInt(0xC4, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Raw2(0).Slice(0xC4)) & ~VenomMark);
                    SetFlag(VenomFlag, 0);
                    break;
                case SaveFault.ArmorFade: CutAll(FadeRecords); break;          // the spell then puts the armor on itself
                case SaveFault.Armageddon: CutBare(ArmageddonType); break;
                case SaveFault.WardrobeDoors: CutAll(WardrobeRecords); break;
                case SaveFault.TimeStop: CutBare(TimeStopType); break;
                case SaveFault.Seat: StandUp(); break;
                case SaveFault.Invulnerable: ClearAvatarState(InvulnerableBit); break;
                case SaveFault.Invisible: ClearAvatarState(InvisibleBit); break;
                case SaveFault.InvisibilityRunning:
                    if (InvisibilityRecords().Count == 0) return;
                    // with its numbers off the list of running spells: left there, they would vouch for a sound record that looks like Time Stop
                    CutAll(InvisibilityRecords, at => DropSpell(I32(at + 4)));
                    ClearAvatarState(InvisibleBit);
                    break;
                case SaveFault.Blow: SkipBlows(); break;
                case SaveFault.PoisonEdge: CutAll(PoisonRecords); break;
                case SaveFault.CameraFlight: EndFlight(); break;
                case SaveFault.UsedDoor: RemoveUsedDoors(); break;
                case SaveFault.WaitingDoor: RemoveWaitingDoor(); break;
                case SaveFault.WizardEye: SetFlag(WizardEyeFlag, 0); break;
                case SaveFault.ShipUnderWay: StopShips(); break;
            }
        }

        /// <summary>Takes a process off the list of running spells, which is behind the processes: their places stay.</summary>
        void DropSpell(int id)
        {
            int list = SpellList();
            if (list < 0) return;
            for (int k = I32(list + 4) - 1; k >= 0; k--)
            {
                if (I32(list + 8 + 4 * k) != id) continue;
                Put(list + 4, I32(list + 4) - 1);
                Cut(list + 8 + 4 * k, 4);
            }
        }

        void CutAll(Func<List<(int Start, int End)>> find, Action<int> first = null)
        {
            for (var l = find(); l.Count > 0; l = find())
            {
                int before = state.Length;
                first?.Invoke(l[^1].Start);
                Cut(l[^1].Start, l[^1].End - l[^1].Start);
                if (state.Length >= before) throw new InvalidDataException("The record could not be taken out.");
            }
        }

        /// <summary>Ends a camera flight as the game does: the camera goes back to where it was, interface and control come back.</summary>
        void EndFlight()
        {
            if (!InFlight) return;
            int flight = view + ViewSize;
            if (I32(flight) != 5) throw new InvalidDataException("The camera flight in the saved game has a version the game does not write.");
            state.AsSpan(flight + 16, 12).CopyTo(state.AsSpan(camera + 4));     // place, then yaw and pitch
            state.AsSpan(flight + 28, 8).CopyTo(state.AsSpan(camera + 16));
            Put(camera + 28, (int)F32(flight + 36));                            // distance
            // the panel, behind the characters' second table: owned, shown, state
            int panel = Panel;
            if (I32(panel) != 3) throw new InvalidDataException("The interface was not found in the saved game.");
            state.AsSpan(panel + 4, 11).CopyTo(state.AsSpan(panel + 15));
            Put(panel + 26, 0);
            state[panel + 30] = 1;
            Put(view + FlightFlag, 0);
            Cut(flight, FlightSize);
        }

        /// <summary>Behind the characters: 512 x 16 bytes, the offsets of their objects and 3 numbers, 352 numbers, 4 spare ones; then the interface.</summary>
        int ObjectTable => characters2 + CharacterSize * CharacterCount + 16 * CharacterCount;
        int Panel => ObjectTable + 4 * CharacterCount + 12 + 4 * 352 + 16;
    }
}
