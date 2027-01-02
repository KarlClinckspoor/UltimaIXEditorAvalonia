using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Objects;

namespace U9.Formats.Saves
{
    public sealed partial class SavedGame
    {
        const int MovementType = 0xA6, ChunkRecord = 21, GroundChunk = 1024, OwnMovementSize = 1394;

        /// <summary>
        /// Puts the Avatar elsewhere on the map they are on, in object units. The game lets them fall from the height given
        /// to the ground below it, so a little too high is right; far below the ground they fall to height 0 and stay there, unharmed.
        /// </summary>
        public void MoveAvatar(int x, int y, int z)
        {
            if (z is < 0 or > 32767) throw new ArgumentOutOfRangeException(nameof(z), "The height must be 0 to 32767.");
            int map = Map;
            var (ox, oy, oz) = Place;
            if (!maps.TryGetValue(map, out var bytes)) throw new InvalidDataException($"The objects of map {map}, where the Avatar is, are not in the saved game.");
            RemoveWaitingDoor();            // one put there to send them away would do it when they come by
            bytes = maps[map];
            var objects = ObjectMap.Read((byte[])bytes.Clone(), ObjectFileKind.Nonfixed);
            if (x < 0 || y < 0 || x >= objects.Width * ObjectMap.ChunkUnits || y >= objects.Height * ObjectMap.ChunkUnits)
                throw new ArgumentOutOfRangeException(nameof(x), $"Map {map} goes from 0,0 to {objects.Width * ObjectMap.ChunkUnits - 1},{objects.Height * ObjectMap.ChunkUnits - 1}.");

            int oldOffset = I32(ObjectTable);
            var avatar = objects.Objects.SingleOrDefault(o => o.Type == 0 && o.FileOffset - objects.DataStart == oldOffset)
                         ?? throw new InvalidDataException("The Avatar's object was not found where the saved game says it is.");
            // while it loads, the game looks for the saved movement of everybody in a loaded chunk; those at the new place have none
            var other = objects.Objects.FirstOrDefault(o => o != avatar && o.Type < CharacterCount && (o.ChunkX + o.X) / GroundChunk == x / GroundChunk && (o.ChunkY + o.Y) / GroundChunk == y / GroundChunk);
            if (other != null && !LoadedChunks().Contains((x / GroundChunk, y / GroundChunk)))
                throw new InvalidOperationException($"{Character(other.Type).Name} (character {other.Type}) is in the same square of 8 by 8 points as that place, and the game would crash. Take a place in another square: x from {x / GroundChunk * 8} to {x / GroundChunk * 8 + 8} and row from {y / GroundChunk * 8} to {y / GroundChunk * 8 + 8} are taken.");
            EndFlight();        // it would take the camera back to the old place
            int offset = objects.CarryCharacter(avatar, x, y, z);

            // The movement controller has the last word about the place, which it keeps in several fields. The camera
            // stays: the game then loads what was round the Avatar as always, and goes to them when it runs.
            int movement = Movement();
            int dx = x - ox, dy = y - oy, dz = z - oz;
            int own = OwnMovement(), stop = own > 0 ? own + OwnMovementSize : Math.Min(movement + 3000, characters2);      // not into the next process
            for (int at = movement; at + 12 <= stop; at++)
            {
                if (!(Math.Abs(F32(at) - ox) <= 40 && Math.Abs(F32(at + 4) - oy) <= 40 && Math.Abs(F32(at + 8) - oz) <= 200)) continue;
                Put(at, F32(at) + dx);
                Put(at + 4, F32(at + 4) + dy);
                Put(at + 8, F32(at + 8) + dz);
                at += 11;
            }

            // the handle by which everything else knows the Avatar's object
            for (int i = 1, n = I32(handles + 4); i < n; i++)
            {
                int at = handles + 12 + 12 * i;
                if (I32(at + 4) == map && I32(at + 8) == oldOffset) Put(at + 8, offset);
            }
            Put(ObjectTable, offset);

            var c = Character(0);
            c.PutInt(0x5C, x);
            c.PutInt(0x60, y);
            c.PutInt(0x64, BinaryPrimitives.ReadInt32LittleEndian(Raw2(0).Slice(0x64)) & ~0xFFFF | z);
            Put(StartPlace, x);
            Put(StartPlace + 4, y);
            Put(StartPlace + 8, z);
            BinaryPrimitives.WriteSingleLittleEndian(head, x);
            BinaryPrimitives.WriteSingleLittleEndian(head.AsSpan(4), y);
            BinaryPrimitives.WriteSingleLittleEndian(head.AsSpan(8), z);
            maps[map] = objects.ToBytes();
            LoadChunkOf(x, y);
        }

        int Movement()
        {
            int found = -1;
            for (int at = processes; at + 8 <= characters2; at++)
                if (I32(at) == MovementType && I32(at + 4) == 3)
                    found = found < 0 ? at : throw new InvalidDataException("The Avatar's movement is in the saved game more than once.");
            return found >= 0 ? found : throw new InvalidDataException("The Avatar's movement was not found in the saved game.");
        }

        /// <summary>
        /// Adds the chunk of the Avatar's new place to the list of loaded ones. The old ones stay: what lives there needs
        /// them while the game loads, and the game lets go of them by itself, as when the Avatar walks away.
        /// </summary>
        void LoadChunkOf(int x, int y)
        {
            var there = LoadedChunks();
            int end = characters2 - 5;
            if (there.Contains((x / GroundChunk, y / GroundChunk))) return;
            var add = new List<byte> { 1 };
            foreach (int v in new[] { x / GroundChunk, y / GroundChunk, x / GroundChunk, y / GroundChunk, 3 }) add.AddRange(BitConverter.GetBytes(v));     // 1 shown, 2 its objects made
            state = state.AsSpan(0, end).ToArray().Concat(add).Concat(state.AsSpan(end).ToArray()).ToArray();
            Locate();
        }

        /// <summary>The loaded chunks of the ground (column, row), listed right in front of the characters' second table.</summary>
        HashSet<(int, int)> LoadedChunks()
        {
            int at = characters2 - 5;
            if (state[at] != 0) throw new InvalidDataException("The list of loaded chunks was not found in the saved game.");
            var there = new HashSet<(int, int)>();
            while (state[at - ChunkRecord] == 1 && I32(at - ChunkRecord + 1) is >= 0 and < 256 && I32(at - ChunkRecord + 5) is >= 0 and < 256)
            {
                at -= ChunkRecord;
                there.Add((I32(at + 1), I32(at + 5)));
            }
            return I32(at - 4) == 1 ? there : throw new InvalidDataException("The list of loaded chunks was not found in the saved game.");
        }
    }
}
