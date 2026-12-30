using System;
using System.IO;
using System.Linq;
using U9.Mods;
using U9Editor.Core;
using Xunit;

public class NewGameItemsTests
{
    [Fact]
    public void ThingsOfANewGameAreSetReadAndTakenBack()
    {
        string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
        string game = !string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "static")) ? env : GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
        Assert.SkipWhen(game == null, "Ultima IX game data not found");
        string root = Path.Combine(Path.GetTempPath(), "u9items-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string exe = Path.Combine(root, "u9.exe");
            File.Copy(GamePaths.FindExe(game), exe);
            var original = File.ReadAllBytes(exe);
            Assert.Empty(NewGameItems.Of(root));
            NewGameStart.Set(root, new StartPlace(9, 100, 200, 300, 60));
            NewGameItems.Set(root, new[] { new StartItem(NewGameItems.Belt), new StartItem(908, 50), new StartItem(0x148B) });
            // the backpack first, the belt last
            Assert.Equal(new[] { new StartItem(0x148B), new StartItem(908, 50), new StartItem(NewGameItems.Belt) }, NewGameItems.Of(root));
            Assert.Equal(9, NewGameStart.Of(root).Value.Place.Map);
            var image = (byte[])original.Clone();
            var patches = ExePatchFile.Load(ExePatchFile.PathIn(root), original);
            ExePatches.Apply(image, patches);
            Assert.Empty(ExePatches.U9glClashes(original, patches));
            Assert.Equal(3, NewGameItems.In(image).Count);
            Assert.False(TextMod.OtherChanges(original, image));
            // combat changes and the start's place keep them
            CheckKept(() => NewGameStart.Set(root, null));
            NewGameItems.Set(root, Array.Empty<StartItem>());
            Assert.Empty(NewGameItems.Of(root));
            Assert.Equal(original, File.ReadAllBytes(exe));
            Assert.Throws<InvalidOperationException>(() => NewGameItems.Set(root, Enumerable.Repeat(new StartItem(908), 61)));
            NewGameItems.Set(root, Enumerable.Repeat(new StartItem(908, 65535), 60));
            Assert.Equal(60, NewGameItems.Of(root).Count);

            void CheckKept(Action change) { change(); Assert.Equal(3, NewGameItems.Of(root).Count); }
        }
        finally { Directory.Delete(root, true); }
    }
}
