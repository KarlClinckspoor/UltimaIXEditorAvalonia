using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;

namespace U9Editor.Core
{
    /// <summary>
    /// The game's textures, in the three files that hold each of them and the three tables of sizes, with those of this session, which stay
    /// in memory until saved. Shared by every map's editor.
    /// </summary>
    public sealed class TextureStore : IDisposable
    {
        readonly string[] paths;
        readonly Dictionary<int, TextureRecords> changed = new();
        FlxArchive pictures;
        public IReadOnlyList<string> Files => paths;
        byte[] palette;
        readonly string folder;

        /// <param name="staticFolder">The game's static folder; it must have bitmap16.flx.</param>
        public TextureStore(string staticFolder)
        {
            folder = staticFolder;
            paths = TextureRecords.Files.Select(Find).ToArray();
            if (paths[0] == null) throw new FileNotFoundException("The game has no bitmap16.flx.");
            pictures = FlxArchive.Open(paths[0]);
        }

        string Find(string name) => Directory.EnumerateFiles(folder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault();

        /// <summary>bitmap16.flx, which the editor draws from.</summary>
        public string Path => paths[0];
        public int Count => pictures.Count;
        public byte[] Palette => palette ??= File.ReadAllBytes(Find("ankh.pal") ?? throw new FileNotFoundException("The game has no ankh.pal."));
        /// <summary>Why no texture can be added to this game; null when one can.</summary>
        public string WhyNot => paths.Any(p => p == null) ? "This game folder has no " + TextureRecords.Files[Array.FindIndex(paths, p => p == null)] + "." : Find("ankh.pal") == null ? "This game folder has no ankh.pal." : null;

        /// <summary>A texture's record of bitmap16.flx; null for none.</summary>
        public byte[] Read(int texture) => changed.TryGetValue(texture, out var t) ? t.Bitmap16 : texture >= 0 && texture < Count ? pictures.Read(texture) : null;

        /// <summary>The textures changed since they were saved.</summary>
        public IReadOnlyDictionary<int, TextureRecords> Changed => changed;

        /// <summary>All six records of a texture.</summary>
        public TextureRecords Records(int texture)
        {
            if (changed.TryGetValue(texture, out var t)) return t;
            return TextureRecords.Of(paths.Select(p =>
            {
                if (p == null) return null;
                using var a = FlxArchive.Open(p);
                return texture < a.Count ? a.Read(texture) : null;
            }).ToArray());
        }

        public void Set(int texture, TextureRecords records)
        {
            if (texture < 1 || texture >= Count) throw new ArgumentOutOfRangeException(nameof(texture), $"The game has no texture {texture}.");
            changed[texture] = records ?? TextureRecords.None;
        }

        /// <summary>The numbers of no texture in any of the files.</summary>
        public List<int> Free()
        {
            var taken = new HashSet<int>(changed.Where(c => c.Value.Bitmap16 != null).Select(c => c.Key));
            int count = Count;
            foreach (string p in paths)
            {
                if (p == null) continue;
                using var a = FlxArchive.Open(p);
                count = Math.Min(count, a.Count);
                foreach (int i in a.UsedIndices()) if (!changed.ContainsKey(i)) taken.Add(i);
            }
            return Enumerable.Range(1, count - 1).Where(i => !taken.Contains(i)).ToList();
        }

        /// <summary>Writes the changed textures into the files, keeping each as .orig the first time; the paths written.</summary>
        public IReadOnlyList<string> Save()
        {
            if (changed.Count == 0) return Array.Empty<string>();
            if (WhyNot is string no) throw new InvalidDataException(no);
            // room for each file once more while it is written, and for the .orig it does not have yet
            long need = paths.Sum(p => new FileInfo(p).Length * (File.Exists(p + SafeFiles.Original) ? 1 : 2)), free = U9.Mods.GameCopy.Free(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(paths[0])));
            if (free < need) throw new IOException($"Saving the textures needs {need / 1e9:0.0} GB of free space, and there are {free / 1e9:0.0} GB.");
            void Drop() { foreach (string p in paths) U9.Formats.SafeFile.Drop(p + ".new"); }
            try
            {
            foreach (string p in paths) SafeFiles.KeepCopy(p);
            // added to a copy that then takes the file's place, never to the file: it may be a link to another game folder's
            for (int i = 0; i < paths.Length; i++)
            {
                File.Copy(paths[i], paths[i] + ".new", true);
                FlxArchive.Append(paths[i] + ".new", changed.ToDictionary(c => c.Key, c => c.Value.Parts[i]));
            }
            }
            catch { Drop(); throw; }
            pictures.Dispose();         // Windows does not replace a file that is open
            try
            {
                // all textures stay listed until every file has them, so that saving again tries all
                foreach (string p in paths) U9.Formats.SafeFile.Place(p + ".new", p);
                changed.Clear();
            }
            catch { Drop(); throw; }
            finally { pictures = FlxArchive.Open(paths[0]); }
            return paths;
        }

        public void Dispose() => pictures.Dispose();
    }
}
