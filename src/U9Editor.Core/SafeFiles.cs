using System;
using System.IO;

namespace U9Editor.Core
{
    /// <summary>Writing into the game folder so that a crash or power cut never leaves half a file, nor half a backup.</summary>
    public static class SafeFiles
    {
        public const string Original = ".orig", BeforeRepair = ".before-repair";

        /// <summary>
        /// Keeps a copy of a file beside it (name.orig) unless there is one. It is copied under another name first: half a
        /// copy would be taken for the original ever after.
        /// </summary>
        public static void KeepCopy(string path, string suffix = Original)
        {
            if (!File.Exists(path) || File.Exists(path + suffix)) return;
            string part = path + suffix + ".part";
            File.Copy(path, part, true);
            File.Move(part, path + suffix);
        }

        /// <summary>Replaces a file with new content, written beside it first.</summary>
        public static void Write(string path, byte[] data)
        {
            File.WriteAllBytes(path + ".new", data);
            File.Move(path + ".new", path, true);
        }

        public static void WriteText(string path, string text) => Write(path, new System.Text.UTF8Encoding(false).GetBytes(text));
    }
}
