using System;
using System.IO;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>The game the tests read: the folder U9_GAMEDATA names, or gamedata/ above the tests. A test that needs it is skipped without.</summary>
    static class TestGame
    {
        static readonly Lazy<GameFolder> found = new(() =>
        {
            string env = Environment.GetEnvironmentVariable("U9_GAMEDATA");
            return !string.IsNullOrEmpty(env) && GameFolder.TryOpen(env) is { } named ? named : GameFolder.FindNear(AppContext.BaseDirectory);
        });

        public static GameFolder Folder()
        {
            Assert.SkipWhen(found.Value == null, "Ultima IX game data not found: set U9_GAMEDATA or put the install in gamedata/");
            return found.Value;
        }
    }
}
