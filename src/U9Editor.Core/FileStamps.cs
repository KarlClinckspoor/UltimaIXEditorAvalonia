using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9Editor.Core
{
    /// <summary>
    /// How long each file of the game was, and when it was written, when the editor read it. A save writes whole files: one that another editor or
    /// the mod manager has written since would lose what they did.
    /// </summary>
    public sealed class FileStamps
    {
        readonly Dictionary<string, (long, DateTime)> read = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        static (long, DateTime) Of(string path)
        {
            var f = new FileInfo(path);
            return f.Exists ? (f.Length, f.LastWriteTimeUtc) : (-1, default);
        }

        /// <summary>The file is being read, or has just been written, by this editor.</summary>
        public void Note(string path) { if (path != null) read[Path.GetFullPath(path)] = Of(path); }

        /// <summary>Those that somebody else has written, or taken away, since.</summary>
        public List<string> Changed(IEnumerable<string> paths) =>
            paths.Where(p => p != null && read.TryGetValue(Path.GetFullPath(p), out var was) && was != Of(p)).Distinct().ToList();
    }

    public sealed partial class MapEditor
    {
        /// <summary>What the files were when they were read; null: not kept. Shared by every map's editor.</summary>
        public FileStamps Stamps { get; set; }

        /// <summary>The files <see cref="Save"/> would write over now. NPC.FLX is not among them: it takes in what is in the file first, as groups and rooms do.</summary>
        public List<string> FilesToSave(string fixedPath, string nonfixedPath)
        {
            var l = new List<string>();
            void If(bool changed, string path) { if (changed && path != null) l.Add(path); }
            If(ScriptsChanged, Scripts?.Path);
            If(BooksChanged, Books?.Path);
            If(TypesChanged, Types?.Path);
            If(TypeNamesChanged, TypeNames?.Path);
            If(SchedulesChanged, Schedules?.Path);
            If(HighwaysChanged, Highways?.Path);
            if (TexturesChanged && TextureFile != null) l.AddRange(TextureFile.Files);
            If(AnimationsChanged, Animations?.Path);
            If(ModelsChanged, ModelFile?.Path);
            If(FixedChanged || fixedRepair != null, Fixed == null ? null : fixedPath);
            If(NonfixedChanged || nonfixedRepair != null, Nonfixed == null ? null : nonfixedPath);
            If(TerrainChanged, Terrain == null ? null : TerrainPath);
            return l;
        }
    }
}
