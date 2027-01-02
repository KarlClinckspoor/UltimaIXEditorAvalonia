using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Flx;

namespace U9Editor.Core
{
    /// <summary>static/sappear.flx with the models replaced in this session, which stay in memory until saved. Shared by every map's editor, and by what reads models on other threads: nothing else may keep the file open, or Windows could not replace it.</summary>
    public sealed class ModelStore : IDisposable
    {
        FlxArchive archive;
        readonly Dictionary<int, byte[]> replaced = new Dictionary<int, byte[]>();
        readonly object hold = new();
        bool closed;
        public string Path { get; }

        public ModelStore(string path) { Path = path; archive = FlxArchive.Open(path); }

        public int Count => archive.Count;
        public bool Has(int model) { lock (hold) return !closed && model >= 0 && model < Count && archive.Has(model); }
        public byte[] Read(int model) { lock (hold) return !closed && model >= 0 && model < Count ? archive.Read(model) : null; }

        /// <summary>The models replaced since the file was read or saved.</summary>
        public IReadOnlyDictionary<int, byte[]> Replaced => replaced;

        /// <summary>Puts a record in place of a model's (null: none); <see cref="Save"/> writes it.</summary>
        public void Set(int model, byte[] record)
        {
            if (model < 0 || model >= Count) throw new ArgumentOutOfRangeException(nameof(model), $"sappear.flx has no model {model}.");
            lock (hold) archive.Write(model, record);
            replaced[model] = record;
        }

        /// <summary>Writes the replaced models into the file, and their sizes into dimension.dat, keeping both as .orig the first time; the paths written.</summary>
        public IReadOnlyList<string> Save()
        {
            if (replaced.Count == 0) return Array.Empty<string>();
            SafeFiles.KeepCopy(Path);
            lock (hold)
            {
                archive.Save(Path + ".new");
                archive.Dispose();          // Windows does not replace a file that is open
                try { U9.Formats.SafeFile.Place(Path + ".new", Path); }
                catch
                {
                    archive = FlxArchive.Open(Path);
                    foreach (var kv in replaced) archive.Write(kv.Key, kv.Value);
                    throw;
                }
                archive = FlxArchive.Open(Path);
            }
            // the models stay listed until their sizes are written too, so that saving again tries both
            string sizes = ModelBounds.Update(Path, replaced);
            replaced.Clear();
            return sizes == null ? new[] { Path } : new[] { Path, sizes };
        }

        public void Dispose() { lock (hold) { closed = true; archive.Dispose(); } }
    }

    public sealed partial class MapEditor
    {
        /// <summary>The game's models, for replacing them; null when the game has none.</summary>
        public ModelStore ModelFile { get; set; }

        /// <summary>A model was replaced (its number), by an edit, undo or redo: every object showing it changes.</summary>
        public event Action<int> ModelReplaced;

        long modelsSavedAt;
        long ModelsTop => TopTouching(s => s.Model != null);
        public bool ModelsChanged => ModelsTop != modelsSavedAt;

        /// <summary>Replaces a model's record; one undo step, written with the maps.</summary>
        public void ReplaceModel(int model, byte[] record)
        {
            if (ModelFile == null) throw new InvalidOperationException("The game has no sappear.flx.");
            var before = ModelFile.Read(model);
            if (SameBytes(before, record)) return;
            ModelFile.Set(model, record);
            undo.Add(new Step { Description = $"replace model {model}", Model = (model, before, record) });
            redo.Clear();
            ModelReplaced?.Invoke(model);
        }

        void PutModel(int model, byte[] record)
        {
            ModelFile.Set(model, record);
            ModelReplaced?.Invoke(model);
        }

        static bool SameBytes(byte[] a, byte[] b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);
    }
}
