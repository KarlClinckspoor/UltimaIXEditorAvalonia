using System;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>
    /// Who the characters are and where a new game puts them (runtime/NPC.FLX), and what the types are called
    /// (static/TYPENAME.FLX). Each change is an undo step. Characters' numbers for fights: <see cref="CombatEditing"/>.
    /// </summary>
    public sealed partial class MapEditor
    {
        /// <summary>runtime/NPC.FLX, shared by every map's editor; null when the game has none.</summary>
        public NpcTable Characters { get; set; }
        /// <summary>static/TYPENAME.FLX, shared by every map's editor; null when the game has none.</summary>
        public TypeNames TypeNames { get; set; }

        /// <summary>A character's name or place changed, by an edit, undo or redo.</summary>
        public event Action<int> CharacterEdited;
        /// <summary>A type's name changed, by an edit, undo or redo.</summary>
        public event Action<int> TypeRenamed;

        long charactersSavedAt, typeNamesSavedAt;
        long CharactersTop => TopTouching(s => s.Character != null);
        long TypeNamesTop => TopTouching(s => s.TypeName != null);
        public bool CharactersChanged => CharactersTop != charactersSavedAt;
        public bool TypeNamesChanged => TypeNamesTop != typeNamesSavedAt;

        void PutCharacter(int npc, byte[] from, byte[] to)
        {
            Characters.PutRecord(npc, from, to);
            CharacterEdited?.Invoke(npc);
        }

        void PutTypeName(int type, byte[] record)
        {
            TypeNames.Put(type, record);
            TypeRenamed?.Invoke(type);
        }

        bool ChangeCharacter(int npc, string description, Action change)
        {
            if (Characters == null) throw new InvalidOperationException("This game folder has no runtime/NPC.FLX.");
            if (npc < 1 || npc >= Characters.Count) throw new InvalidOperationException($"Characters are NPCs 1 to {Characters.Count - 1}.");
            var before = Characters.RecordBytes(npc);
            change();
            var after = Characters.RecordBytes(npc);
            if (SameBytes(before, after)) return false;
            undo.Add(new Step { Description = description, Character = (npc, before, after) });
            redo.Clear();
            CharacterEdited?.Invoke(npc);
            return true;
        }

        static string Checked(string name, int max)
        {
            name = (name ?? "").Trim();
            if (name.Any(c => c is < ' ' or > '\xFF')) throw new InvalidOperationException("A name takes Western European letters only.");
            if (name.Length > max) throw new InvalidOperationException($"A name has at most {max} letters.");
            return name;
        }

        /// <summary>Gives a character another name; false when it is the same.</summary>
        public bool RenameCharacter(int npc, string name)
        {
            name = Checked(name, NpcTable.MaxName);
            if (name.Length == 0) throw new InvalidOperationException("A character needs a name.");
            return ChangeCharacter(npc, $"rename NPC {npc}", () => Characters.Rename(npc, name));
        }

        /// <summary>Moves a character's home, where a new game puts them, to a place on a map (object units).</summary>
        public bool MoveCharacter(int npc, int map, int mapX, int mapY, int z)
        {
            if (map is < 1 or > GamePaths.LastMap) throw new InvalidOperationException($"A home is on a map from 1 to {GamePaths.LastMap}.");
            return ChangeCharacter(npc, $"move the home of NPC {npc}", () => Characters.SetPlace(npc, map, mapX, mapY, Math.Clamp(z, 0, 0xFFFF)));
        }

        /// <summary>Gives a type another name, for every object of it; false when it is the same.</summary>
        public bool RenameType(int type, string name)
        {
            if (TypeNames == null) throw new InvalidOperationException("This game folder has no static/TYPENAME.FLX.");
            string had = TypeNames[type] ?? "";
            if (had == (name ?? "")) return false;       // also the types that have an empty name
            name = Checked(name, TypeNames.MaxName);
            if (had == name) return false;
            var before = TypeNames.Record(type);
            var after = TypeNames.Renamed(type, name);
            undo.Add(new Step { Description = $"rename type {type}", TypeName = (type, before, after) });
            redo.Clear();
            PutTypeName(type, after);
            return true;
        }
    }
}
