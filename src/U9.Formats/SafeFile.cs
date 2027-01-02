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
            try { File.WriteAllBytes(path + ".new", data); Place(path + ".new", path); }
            catch { Drop(path + ".new"); throw; }
        }

        /// <summary>Writes a file that must not be there yet: whole, or not at all.</summary>
        public static void WriteNew(string path, byte[] data)
        {
            if (File.Exists(path)) throw new IOException($"{path} is there already.");
            string part = path + ".part";
            try
            {
                File.WriteAllBytes(part, data);
                using (var f = new FileStream(part, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) f.Flush(true);
                File.Move(part, path);
            }
            catch { Drop(part); throw; }
        }

        /// <summary>Takes away what was written so far of a file that could not be finished; the error that stopped it is the one to hear of.</summary>
        public static void Drop(string part)
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
