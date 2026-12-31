using System;
using System.IO;
using System.Linq;
using U9.Formats.Saves;
using U9.Formats.Tests;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>What the saved games window does to a file: undo, repair, and that nothing the player had is lost.</summary>
    public sealed class SaveEditingTests : IDisposable
    {
        readonly string folder = Directory.CreateTempSubdirectory("u9saves").FullName;
        public void Dispose() => Directory.Delete(folder, true);

        string Put(string name, byte[] b) { string p = Path.Combine(folder, name); File.WriteAllBytes(p, b); return p; }

        [Fact]
        public void Changes_are_undone_and_done_again_and_a_refused_one_changes_nothing()
        {
            var e = SaveEditing.Open(Put("u9game1.sav", MadeSave.Game()), null);
            var first = e.Game.ToBytes();
            e.Do(g => g.Character(0).SetMaxHealth(200));
            e.Do(g => g.SetFlag(700, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => e.Do(g => { g.SetFlag(701, 1); g.Character(0).Strength = 9; }));
            Assert.Equal((200, 1, 0), (e.Game.Character(0).MaxHealth, e.Game.GetFlag(700), e.Game.GetFlag(701)));
            e.Do(g => g.SetFlag(700, 1));           // no change, no step
            e.Undo();
            Assert.Equal((200, 0), (e.Game.Character(0).MaxHealth, e.Game.GetFlag(700)));
            e.Undo();
            Assert.False(e.CanUndo || e.HasChanges);
            Assert.Equal(first, e.Game.ToBytes());
            e.Redo();
            e.Redo();
            Assert.True(e.HasChanges && !e.CanRedo);
            Assert.Equal(1, e.Game.GetFlag(700));
        }

        [Fact]
        public void A_repair_is_one_step()
        {
            var e = SaveEditing.Open(Put("u9game1.sav", MadeSave.Game(flight: true)), null);
            Assert.Equal(new[] { SaveFault.CameraFlight }, e.Game.Faults());
            Assert.Single(e.Repair(e.Game.Faults()));
            Assert.Empty(e.Game.Faults());
            e.Undo();
            Assert.Equal(new[] { SaveFault.CameraFlight }, e.Game.Faults());
        }

        [Fact]
        public void Each_saving_keeps_the_file_as_it_was_where_the_game_does_not_list_it()
        {
            var original = MadeSave.Game();
            string path = Put("u9game3.sav", original);
            var e = SaveEditing.Open(path, null);
            e.Do(g => g.SetFlag(5, 1));
            string one = e.Save();
            Assert.False(e.HasChanges);
            e.Do(g => g.SetFlag(6, 1));
            string two = e.Save();
            Assert.NotEqual(one, two);
            Assert.Equal(original, File.ReadAllBytes(one));
            Assert.Equal((1, 0), (SavedGame.Load(two).GetFlag(5), SavedGame.Load(two).GetFlag(6)));
            Assert.Equal((1, 1), (SavedGame.Load(path).GetFlag(5), SavedGame.Load(path).GetFlag(6)));
            Assert.Single(SaveFiles.List(folder));
            Assert.Equal(3, Directory.GetFiles(folder).Length);
            e.Undo();
            Assert.True(e.HasChanges);              // the file has the change, this has not
        }

        [Fact]
        public void A_file_the_game_wrote_meanwhile_is_not_written_over()
        {
            string path = Put("u9game3.sav", MadeSave.Game());
            var e = SaveEditing.Open(path, null);
            e.Do(g => g.SetFlag(5, 1));
            var newer = MadeSave.Game(flight: true);
            File.WriteAllBytes(path, newer);
            Assert.Throws<InvalidOperationException>(() => e.Save());
            Assert.Equal(newer, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(folder));
            Assert.True(e.HasChanges);
        }

        [Fact]
        public void A_new_one_gets_the_next_number_and_never_replaces_another()
        {
            var b = MadeSave.Game();
            string path = Put("u9game2.sav", b);
            Put("u9game10.sav", b);
            Put("notes.txt", b);
            Put("u9game4.sav", new byte[20]);
            var list = SaveFiles.List(folder);
            Assert.Equal(new[] { 2, 4, 10 }, list.Select(s => s.Number).Order());
            Assert.NotNull(list.Single(s => s.Number == 4).Problem);
            Assert.Equal(("x", MadeSave.Map), (list.Single(s => s.Number == 2).Title, list.Single(s => s.Number == 2).Map));
            var e = SaveEditing.Open(path, null);
            e.Do(g => g.SetFlag(5, 1));
            Assert.Throws<IOException>(() => e.SaveAsNew(Path.Combine(folder, "u9game10.sav")));
            string next = SaveFiles.NextPath(folder);
            Assert.Equal("u9game11.sav", Path.GetFileName(next));
            e.SaveAsNew(next);
            Assert.Equal((next, false), (e.Path, e.HasChanges));
            Assert.Equal(b, File.ReadAllBytes(path));
        }

        [Fact]
        public void The_picture_has_the_colours_of_the_games_palette()
        {
            Directory.CreateDirectory(Path.Combine(folder, "static"));
            var palette = new byte[1024];
            palette[4 * 7] = 200; palette[4 * 7 + 1] = 100; palette[4 * 7 + 2] = 50;
            Put("static/ankh.pal", palette);
            var p = new byte[556 + 256 * 128];
            p[29] = 1;                              // 256 wide
            p[32] = 128;
            Assert.Null(SaveEditing.Open(Put("u9game1.sav", MadeSave.Game(picture: p)), folder).Picture());     // nothing drawn
            p[556 + 256 + 3] = 7;
            string path = Put("u9game2.sav", MadeSave.Game(picture: p));
            var f = SaveEditing.Open(path, folder).Picture();
            Assert.Equal((256, 128), (f.Width, f.Height));
            Assert.Equal(new byte[] { 200, 100, 50, 255 }, f.Rgba[(4 * 259)..(4 * 260)]);
            Assert.Null(SaveEditing.Open(path, null).Picture());
            Assert.Null(SaveEditing.Open(Put("u9game3.sav", MadeSave.Game()), folder).Picture());
        }
    }
}
