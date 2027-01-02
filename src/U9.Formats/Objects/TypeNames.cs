using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using U9.Formats.Flx;

namespace U9.Formats.Objects
{
    /// <summary>
    /// static/TYPENAME.FLX: one record per object type: u32 the note (book number) that opens in the journal when the
    /// Avatar first picks up a thing of the type, 0 for none; u16 its picture in the backpack; and a NUL-terminated Latin-1 name. Most scenery types have an empty name.
    /// </summary>
    public sealed class TypeNames
    {
        const int NameAt = 6;
        /// <summary>The picture of types that have none.</summary>
        const int NoPicture = 0x1B81;
        public const int MaxName = 63;
        readonly Dictionary<int, string> names = new Dictionary<int, string>();
        readonly FlxArchive flx;

        TypeNames(byte[] file, string path)
        {
            Path = path;
            flx = FlxArchive.Open(new MemoryStream(file));
            foreach (int i in flx.UsedIndices()) Note(i, flx.Read(i));
        }

        void Note(int type, byte[] r)
        {
            names.Remove(type);
            if (r == null || r.Length <= NameAt) return;
            int end = Array.IndexOf(r, (byte)0, NameAt);
            string s = Encoding.Latin1.GetString(r, NameAt, (end < 0 ? r.Length : end) - NameAt);
            if (s.Length > 0) names[type] = s;
        }

        public string Path { get; }
        public static TypeNames Load(string path) => new TypeNames(File.ReadAllBytes(path), path);
        public static TypeNames Read(byte[] file) => new TypeNames(file, null);

        /// <summary>The type's name, or null when it has none.</summary>
        public string this[int type] => names.TryGetValue(type, out var s) ? s : null;
        public int Count => names.Count;
        /// <summary>How many types the file has room for, named or not.</summary>
        public int Slots => flx.Count;

        /// <summary>A type's record as stored; null without one.</summary>
        public byte[] Record(int type) => type >= 0 && type < flx.Count && flx.Has(type) ? flx.Read(type) : null;
        public void Put(int type, byte[] record) { flx.Write(type, record); Note(type, record); }

        /// <summary>The record of a type with another name.</summary>
        public byte[] Renamed(int type, string name)
        {
            // without a record the game uses this picture and no note, so a new one changes nothing but the name
            var had = Record(type) ?? new byte[] { 0, 0, 0, 0, NoPicture & 0xFF, NoPicture >> 8 };
            var text = Encoding.Latin1.GetBytes(name);
            var r = new byte[NameAt + text.Length + 1];
            had.AsSpan(0, Math.Min(NameAt, had.Length)).CopyTo(r);
            text.CopyTo(r, NameAt);
            return r;
        }

        public byte[] ToBytes()
        {
            var o = new MemoryStream();
            flx.Save(o, FlxLayout.Preserve);
            return o.ToArray();
        }
    }
}
