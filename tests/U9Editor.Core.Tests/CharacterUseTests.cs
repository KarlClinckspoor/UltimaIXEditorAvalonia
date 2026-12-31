using System;
using System.Linq;
using U9.Mods;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class CharacterUseTests
    {
        [Fact]
        public void The_maps_and_characters_a_new_game_can_get_to()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root ?? Environment.GetEnvironmentVariable("U9_GAMEDATA");
            Assert.SkipWhen(string.IsNullOrEmpty(root), "U9_GAMEDATA is not set");
            var use = CharacterUse.Of(GameFolder.TryOpen(root));
            Assert.Equal(14, use.Start);
            Assert.Equal(36, use.Reached.Count);
            Assert.Contains(9, use.Reached.Keys);
            Assert.DoesNotContain(4, use.Reached.Keys);
            Assert.Empty(use.Reached.Keys.Intersect(use.Unreached));
            bool Met(int npc) => use.Uses.Any(u => u.Npc == npc && u.Reached);
            foreach (int free in new[] { 43, 196, 199, 212, 271, 299 }) Assert.False(Met(free), $"{free} is met");
            foreach (int met in new[] { 2, 14, 215 }) Assert.True(Met(met), $"{met} is not met");
        }
    }
}
