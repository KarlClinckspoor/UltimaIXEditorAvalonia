using System;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Text;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Replaced voices over several sessions, on a small made-up game folder (no game files needed).</summary>
    public sealed class VoiceSaveTests : IDisposable
    {
        const int Slots = 6;
        readonly string root = Path.Combine(Path.GetTempPath(), "u9voice-" + Guid.NewGuid().ToString("N"));
        string Speech => Path.Combine(root, "sound", "Speech.flx");

        public VoiceSaveTests()
        {
            Directory.CreateDirectory(Path.Combine(root, "static"));
            Directory.CreateDirectory(Path.Combine(root, "sound"));
            using (var t = new FlxArchive())
            {
                t.Resize(Slots + 2);
                for (int i = 0; i < t.Count; i++) t.Write(i, System.Text.Encoding.Latin1.GetBytes($"Line {i}\0"));
                t.Save(Path.Combine(root, "static", "text.flx"));
            }
            using var s = new FlxArchive();
            s.Resize(Slots);
            for (int i = 0; i < Slots - 1; i++) s.Write(i, DialogueEditing.PcmRecord(i, $"Shipped_{i}", new short[] { 1, 2, 3 }, 22050));
            s.Save(Speech);
        }

        public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

        static byte[] Wav(int samples) => MicroTalk.Wav(Enumerable.Repeat((short)1000, samples).ToArray(), 22050);

        int Samples(int line) => (SpeechTable.ReadRecord(Speech, line).Length - SpeechClip.HeaderSize) / 2;

        [Fact]
        public void VoicesOfAnEarlierSessionStay()
        {
            var shipped = File.ReadAllBytes(Speech);
            var one = DialogueEditing.Open(root);
            one.ImportWav(1, Wav(100));
            one.Save();

            var two = DialogueEditing.Open(root);
            two.ImportWav(2, Wav(200));
            two.Save();
            Assert.Equal((3, 100, 200, 3), (Samples(0), Samples(1), Samples(2), Samples(3)));

            Assert.Equal((200, 22050, 1), SceneFiles.Decode(SpeechTable.ReadRecord(Speech, 2), 2) is { } v ? (v.Frames, v.Rate, v.Channels) : default);

            // undone after saving, a voice is the one this session found, and plays as such
            two.ImportWav(1, Wav(300));
            two.Save();
            long size = new FileInfo(Speech).Length;
            two.ImportWav(1, Wav(300));
            two.Save();
            Assert.Equal(size, new FileInfo(Speech).Length);
            two.Undo(); two.Undo();
            Assert.Equal(44 + 200, two.ClipWav(1).Length);
            two.Save();
            Assert.Equal((100, 200), (Samples(1), Samples(2)));

            one.Undo();      // the first session, still open, takes its own voice back and leaves the second's
            one.Save();
            Assert.Equal((3, 200), (Samples(1), Samples(2)));
            Assert.Equal(shipped, File.ReadAllBytes(Speech + ".orig"));
        }

        [Fact]
        public void AVoiceForALineWithoutASlotIsRefusedUpFront()
        {
            var ed = DialogueEditing.Open(root);
            ed.ImportWav(Slots - 1, Wav(50));           // an empty slot is fine
            Assert.Contains("Speech.flx", Assert.Throws<InvalidDataException>(() => ed.ImportWav(Slots, Wav(50))).Message);
            ed.SetLine(Slots, "Changed");
            Assert.Equal(2, ed.Save().Count);
            Assert.Equal(50, Samples(Slots - 1));

            File.Delete(Speech);
            var silent = DialogueEditing.Open(root);
            Assert.Throws<InvalidDataException>(() => silent.ImportWav(1, Wav(50)));
            Assert.False(silent.HasChanges);
        }

        [Fact]
        public void WhenTheVoicesCannotBeWrittenTheTextIsNotEither()
        {
            var ed = DialogueEditing.Open(root);
            string text = Path.Combine(root, "static", "text.flx");
            var before = File.ReadAllBytes(text);
            ed.SetLine(1, "Changed");
            ed.ImportWav(1, Wav(50));
            Directory.CreateDirectory(Speech + ".new");      // nothing can be written there
            Assert.ThrowsAny<Exception>(() => ed.Save());
            Assert.Equal(before, File.ReadAllBytes(text));
            Assert.True(ed.HasChanges);
            Directory.Delete(Speech + ".new");
            Assert.Equal(2, ed.Save().Count);
        }
    }
}
