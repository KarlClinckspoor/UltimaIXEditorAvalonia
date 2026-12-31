using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace U9Editor.Core
{
    /// <summary>
    /// static/dimension.dat: the game reads the size of models 0 to 7999 from here and not from sappear.flx, to know which
    /// chunks a thing reaches into. All radii (a float each), all centres (three floats), then the lowest and the highest
    /// corners of the first 2666 models. The game makes the file only when it is missing.
    /// </summary>
    public static class ModelBounds
    {
        public const int Models = 8000, Boxed = 2666, FileSize = 192000;
        const int Centres = 32000, Lowest = 128000, Highest = 160000;

        /// <summary>The file beside a sappear.flx, or null when the game has not made it yet.</summary>
        public static string PathBeside(string sappear) =>
            Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(sappear))).FirstOrDefault(f => Path.GetFileName(f).Equals("dimension.dat", StringComparison.OrdinalIgnoreCase));

        /// <summary>Puts the sizes of models into the file's bytes; true when that changed any.</summary>
        public static bool Put(byte[] file, int model, byte[] record)
        {
            if (file.Length != FileSize) throw new InvalidDataException($"dimension.dat has {file.Length} bytes instead of {FileSize}.");
            if (model is < 0 or >= Models || record == null || record.Length < 0x48) return false;
            bool changed = false;
            void Copy(int from, int count, int to)
            {
                var a = record.AsSpan(from, count);
                var b = file.AsSpan(to, count);
                if (a.SequenceEqual(b)) return;
                a.CopyTo(b);
                changed = true;
            }
            Copy(0x28, 4, 4 * model);
            Copy(0x1C, 12, Centres + 12 * model);
            if (model < Boxed)
            {
                Copy(0x30, 12, Lowest + 12 * model);
                Copy(0x3C, 12, Highest + 12 * model);
            }
            return changed;
        }

        /// <summary>Writes the sizes of changed models beside sappear.flx, keeping dimension.dat.orig the first time; the path when anything was written.</summary>
        public static string Update(string sappear, IEnumerable<KeyValuePair<int, byte[]>> models)
        {
            if (PathBeside(sappear) is not string path) return null;
            var file = File.ReadAllBytes(path);
            bool changed = false;
            foreach (var m in models) changed |= Put(file, m.Key, m.Value);
            if (!changed) return null;
            SafeFiles.KeepCopy(path);
            SafeFiles.Write(path, file);
            return path;
        }
    }
}
