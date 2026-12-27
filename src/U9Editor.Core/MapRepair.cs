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
        /// at. Returns what was repaired, null for nothing.
        /// </summary>
        public string PrepareFiles(string gameRoot)
        {
            if (undo.Count > 0 || redo.Count > 0) throw new InvalidOperationException("Files are repaired before they are edited.");
            if (MapNumber == 0 && Nonfixed != null && GamePaths.Find(gameRoot, "runtime/npc.flx") is string npc)
                Nonfixed.Pinned = NpcTable.Load(npc).MapRecordOffsets().ToHashSet();
            fixedRepair = Fixed?.Repair();
            nonfixedRepair = Nonfixed?.Repair();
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
