using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace U9Editor.App
{
    /// <summary>Plays a WAV held in memory: Windows' PlaySound, on Linux and macOS the system's own player program.</summary>
    static class SoundPlayback
    {
        [DllImport("winmm.dll", SetLastError = true)]
        static extern bool PlaySound(byte[] sound, IntPtr module, uint flags);
        [DllImport("winmm.dll", SetLastError = true)]
        static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

        const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;
        static GCHandle playing;

        static readonly string player = OperatingSystem.IsWindows() ? null
            : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(_ => new[] { "pw-play", "paplay", "aplay", "afplay" }, (dir, name) => (dir, name))
                .Where(p => File.Exists(Path.Combine(p.dir, p.name)))
                .OrderBy(p => Array.IndexOf(new[] { "pw-play", "paplay", "aplay", "afplay" }, p.name))
                .Select(p => Path.Combine(p.dir, p.name)).FirstOrDefault();
        static Process running;
        static string file;

        public static bool Available => OperatingSystem.IsWindows() || player != null;

        public static bool Play(byte[] wav)
        {
            if (!Available) return false;
            Stop();
            if (player != null)
            {
                try
                {
                    file = Path.Combine(Path.GetTempPath(), $"u9editor-{Environment.ProcessId}.wav");
                    File.WriteAllBytes(file, wav);
                    var start = new ProcessStartInfo(player) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
                    start.ArgumentList.Add(file);
                    running = Process.Start(start);
                    return running != null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
            }
            // The buffer must stay put while Windows plays it asynchronously.
            playing = GCHandle.Alloc(wav, GCHandleType.Pinned);
            return PlaySound(playing.AddrOfPinnedObject(), IntPtr.Zero, SND_ASYNC | SND_NODEFAULT | SND_MEMORY);
        }

        public static void Stop()
        {
            if (!Available) return;
            if (player != null)
            {
                try { if (running is { HasExited: false }) running.Kill(); } catch (InvalidOperationException) { }
                running?.Dispose();
                running = null;
                try { if (file != null) File.Delete(file); } catch (IOException) { }
                file = null;
                return;
            }
            PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
            if (playing.IsAllocated) playing.Free();
        }
    }
}
