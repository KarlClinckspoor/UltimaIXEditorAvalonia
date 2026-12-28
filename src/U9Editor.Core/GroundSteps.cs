using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Sound;

namespace U9Editor.Core
{
    /// <summary>
    /// What a step sounds like (u9.exe 0x4955D0, docs/exe-research.md 18): on the ground the texture says it, by a table in
    /// u9.exe; on an object the object does.
    /// </summary>
    public sealed class GroundSteps
    {
        /// <summary>The kinds of ground, in the order of u9.exe's table of names (0x786530).</summary>
        public static readonly string[] Names = { "burned", "dirt", "grass", "gravel", "leaves", "mud", "rock", "sand", "snow", "water", "wood" };
        /// <summary>A colour for each, red, green and blue from 0 to 1.</summary>
        public static readonly (float R, float G, float B)[] Colours =
        {
            (0.32f, 0.20f, 0.20f), (0.62f, 0.42f, 0.22f), (0.30f, 0.68f, 0.24f), (0.70f, 0.66f, 0.80f), (0.90f, 0.52f, 0.12f), (0.42f, 0.36f, 0.10f),
            (0.55f, 0.57f, 0.60f), (0.95f, 0.85f, 0.50f), (0.96f, 0.98f, 1.00f), (0.20f, 0.50f, 0.95f), (0.80f, 0.30f, 0.50f),
        };
        public static readonly (float R, float G, float B) SilentColour = (0.10f, 0.10f, 0.12f);
        const int Rock = 6, TableAt = 0x786738 - 0x401A00;
        /// <summary>How many textures u9.exe has a sound for; a map with a higher one makes it read past the table.</summary>
        public const int Textures = 58;

        readonly int[] kinds;
        GroundSteps(int[] kinds) => this.kinds = kinds;

        /// <summary>Reads the table; throws InvalidDataException for a u9.exe whose tables are not known.</summary>
        public static GroundSteps Read(byte[] exe)
        {
            if (CombatTables.Check(exe) is { } why) throw new InvalidDataException(why);
            var k = new int[Textures];
            for (int i = 0; i < k.Length; i++)
            {
                k[i] = BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(TableAt + 4 * i));
                if (k[i] < -1 || k[i] >= Names.Length) throw new InvalidDataException("The table of footsteps is not where it should be in u9.exe.");
            }
            return new GroundSteps(k);
        }

        /// <summary>The kind of ground of a texture, an index of <see cref="Names"/>; -1 when steps on it make no sound, null outside the table.</summary>
        public int? KindOf(int texture) => texture >= 0 && texture < kinds.Length ? kinds[texture] : null;

        public string NameOf(int texture) => KindOf(texture) switch { null => "not in the game's table", -1 => "silent", int k => Names[k] };

        /// <summary>What steps on an object sound like: its sound template's "Stepped On", else rock.</summary>
        public static string OnObject(SoundTemplates sounds, MapObject o, TypeTable types)
        {
            var t = sounds?.Of(o.Map.PropertiesOf(o).Find(p => p.Id == 6)?.Offset32, o.Type, types[o.Type].Usecode);
            return t != null && t.Categories.TryGetValue(sounds.CategoryNamed("Stepped On"), out var s) && s.Count > 0 ? t.Name : Names[Rock];
        }
    }
}
