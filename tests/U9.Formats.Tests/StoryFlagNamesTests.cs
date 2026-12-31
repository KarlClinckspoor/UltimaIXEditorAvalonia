using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using U9.Formats.Saves;
using U9.Formats.Triggers.Language;
using Xunit;

namespace U9.Formats.Tests
{
    /// <summary>The names of the story flags: the game's table in u9.exe, and the editor's for the flags above it.</summary>
    public class StoryFlagNamesTests
    {
        const int Table = 0x7A35F0 - 0x401A00, Texts = Table + 4 * StoryFlagNames.Count;

        static byte[] Made(Func<int, string> name)
        {
            var exe = new byte[Texts + 40 * StoryFlagNames.Count];
            for (int n = 0; n < StoryFlagNames.Count; n++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(Table + 4 * n), (uint)(Texts + 40 * n + 0x401A00));
                Encoding.ASCII.GetBytes(name(n)).CopyTo(exe, Texts + 40 * n);
            }
            return exe;
        }

        static string Shipped()
        {
            string d = AppContext.BaseDirectory;
            while (d != null && !File.Exists(Path.Combine(d, "names", "trigger-names.txt"))) d = Path.GetDirectoryName(d);
            return Path.Combine(d ?? throw new FileNotFoundException("names/trigger-names.txt"), "names", "trigger-names.txt");
        }

        [Fact]
        public void The_table_is_read_without_the_numbers_and_in_capitals()
        {
            var names = StoryFlagNames.Read(Made(n => $"{n:000}MadeUp_{n}"));
            Assert.Equal(StoryFlagNames.Count, names.Count);
            Assert.Equal("MADEUP_7", names[7]);
        }

        [Fact]
        public void Another_program_gives_no_names()
        {
            Assert.Empty(StoryFlagNames.Read(new byte[100]));
            Assert.Empty(StoryFlagNames.Read(new byte[Texts + 1000]));
            Assert.Empty(StoryFlagNames.Read(Made(n => n == 300 ? "299WRONG" : $"{n:000}NAME_{n}")));
            Assert.Empty(StoryFlagNames.Read(Made(n => n == 300 ? "300NOT A NAME" : $"{n:000}NAME_{n}")));
            Assert.Empty(StoryFlagNames.Load(null));
        }

        [Fact]
        public void The_names_file_names_every_used_flag_above_the_games_once()
        {
            var game = StoryFlagNames.Read(Made(n => $"{n:000}MADEUP_{n}"));
            var names = TriggerNames.Build(null, null, game, Shipped());
            Assert.Empty(names.Problems);
            Assert.Equal(StoryFlagNames.Count + 268, names.Globals.Count());      // a name used twice would take the first away
            Assert.Equal("MADEUP_480", names.GlobalName(480));
            Assert.Equal("WIZARD_EYE_FLYING", names.GlobalName(766));
            Assert.Null(names.GlobalName(491));
        }

        [Fact]
        public void Scripts_take_names_up_to_511_only()
        {
            var names = new TriggerNames();
            names.SetGlobal(511, "THE_LAST");
            names.SetGlobal(512, "OUT_OF_REACH");
            Assert.Throws<ArgumentException>(() => names.SetGlobal(1024, "TOO_HIGH"));
            Assert.True(TriggerCompiler.Compile("global[THE_LAST] = 1\nend", names, 0).Ok);
            var r = TriggerCompiler.Compile("global[OUT_OF_REACH] = 1\nend", names, 0);
            Assert.False(r.Ok);
            Assert.Contains("0 to 511", string.Join(" ", r.Diagnostics));
            Assert.Equal(new[] { 511 }, names.ScriptGlobals.Select(k => k.Key));
        }

        [Fact]
        public void The_games_own_names_do_not_clash_with_the_editors()
        {
            string exe = Path.Combine(GameData.Require(), "u9.exe");
            Assert.SkipWhen(!File.Exists(exe), "The game folder has no u9.exe.");
            var game = StoryFlagNames.Load(exe);
            Assert.Equal(StoryFlagNames.Count, game.Count);
            var names = TriggerNames.Build(null, null, game, Shipped());
            Assert.Equal(StoryFlagNames.Count + 268, names.Globals.Count());
        }
    }
}
