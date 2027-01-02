using System;
using System.IO;

namespace U9.Formats
{
    /// <summary>Reading of files whose numbers may be anything: what a wrong offset or length leads to is one kind of error.</summary>
    static class DamagedFile
    {
        public static T Guard<T>(string what, Func<T> read)
        {
            try { return read(); }
            catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new InvalidDataException($"The {what} is damaged: {e.Message.Split('\n')[0].TrimEnd()}", e); }
        }
    }
}
