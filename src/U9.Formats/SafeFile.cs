using System;
using System.IO;

namespace U9.Formats
{
    /// <summary>Replacing a file by one written beside it, so that a crash or a power cut leaves the old one or the new one, whole.</summary>
    public static class SafeFile
    {
        /// <summary>Puts a file that was written beside another in its place, once it is on the disk: without that a power cut can keep the new name and lose the content.</summary>
        public static void Place(string written, string path)
        {
            if (OperatingSystem.IsWindows() && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                throw new IOException($"{path} is marked read-only, as files copied from a CD are. Take the mark off in its Properties, then save again.");
            using (var f = new FileStream(written, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) f.Flush(true);
            File.Move(written, path, true);
        }

        public static void Write(string path, byte[] data)
        {
            File.WriteAllBytes(path + ".new", data);
            Place(path + ".new", path);
        }
    }
}
