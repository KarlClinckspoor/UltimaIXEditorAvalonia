using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace U9.Formats.Saves
{
    /// <summary>
    /// The game's own names of the story flags 0 to 480, from the table in u9.exe (exe-research.md, section 24). Read from
    /// the user's own copy; the names of the flags above are the editor's, in names/trigger-names.txt.
    /// </summary>
    public static class StoryFlagNames
    {
        public const int Count = 481;
        const uint TableVa = 0x7A35F0, DataDelta = 0x401A00;

        public static IReadOnlyDictionary<int, string> Load(string exePath)
        {
            try { return exePath == null ? new Dictionary<int, string>() : Read(File.ReadAllBytes(exePath)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new Dictionary<int, string>(); }
        }

        /// <summary>
        /// The names in capitals, without the number each begins with. Empty when the table is not where the GOG build has it:
        /// the number in front of every name tells.
        /// </summary>
        public static IReadOnlyDictionary<int, string> Read(byte[] exe)
        {
            var none = new Dictionary<int, string>();
            var names = new Dictionary<int, string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            long table = TableVa - DataDelta;
            if (exe.Length < table + 4 * Count) return none;
            for (int n = 0; n < Count; n++)
            {
                long at = (long)BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan((int)table + 4 * n)) - DataDelta;
                if (at < 0 || at >= exe.Length) return none;
                int end = Array.IndexOf(exe, (byte)0, (int)at, (int)Math.Min(80, exe.Length - at));
                if (end < 0) return none;
                string s = Encoding.Latin1.GetString(exe, (int)at, end - (int)at);
                if (!s.StartsWith(n.ToString("000"), StringComparison.Ordinal)) return none;
                string name = s.Substring(3).ToUpperInvariant();
                if (name.Length == 0 || !(char.IsAsciiLetterUpper(name[0]) || name[0] == '_') || !name.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')) return none;
                if (seen.Add(name)) names[n] = name;
            }
            return names;
        }
    }
}
