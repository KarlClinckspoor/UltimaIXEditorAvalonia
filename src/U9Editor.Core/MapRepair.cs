using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Objects;
using U9.Mods;

namespace U9Editor.Core
{
    public sealed partial class MapEditor
    {
        ObjectRepair fixedRepair, nonfixedRepair;

        /// <summary>A file was put right on opening (<see cref="PrepareFiles"/>) and not saved since.</summary>
        public bool RepairPending => fixedRepair != null || nonfixedRepair != null;

        /// <summary>
        /// For object files just read, before any edit: puts right what older versions of the editor damaged (the next
        /// save writes it, keeping the damaged file as name.before-repair), and on map 0 notes the records NPC.FLX points
        /// at, elsewhere the characters whose belongings are in map 0's file. Returns what was repaired, null for nothing.
        /// </summary>
        public string PrepareFiles(string gameRoot)
        {
            if (undo.Count > 0 || redo.Count > 0) throw new InvalidOperationException("Files are repaired before they are edited.");
            var people = Nonfixed != null && GamePaths.Find(gameRoot, "runtime/npc.flx") is string npc ? NpcTable.Load(npc) : null;
            if (MapNumber == 0 && people != null) Nonfixed.Pinned = people.MapRecordOffsets().ToHashSet();
            fixedRepair = Fixed?.Repair();
            nonfixedRepair = Nonfixed?.Repair();
            if (MapNumber != 0 && people != null) Nonfixed.CarriesElsewhere = Enumerable.Range(0, people.Count).Where(i => !people[i].IsTemplate).ToHashSet();
            var parts = new List<string>();
            if (fixedRepair != null) parts.Add($"fixed.{MapNumber}: {fixedRepair}");
            if (nonfixedRepair != null) parts.Add($"nonfixed.{MapNumber}: {nonfixedRepair}");
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }

        static void KeepBeforeRepair(ObjectRepair repair, string path)
        {
            if (repair != null) SafeFiles.KeepCopy(path, SafeFiles.BeforeRepair);
        }
    }
}
