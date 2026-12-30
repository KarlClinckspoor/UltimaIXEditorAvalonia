using System;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Putting things into containers, their squares in the bag's window, and the characters shown on a map.</summary>
    public class InsideTests
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        const int Bag = Containers.Bag, Cheese = 537, Chalice = 538;

        static MapEditor Open(int map)
        {
            var (ed, _, _) = MapFiles.Open(game, map);
            ed.Types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            ed.TypeNames = TypeNames.Load(GamePaths.Find(game.Root, "static/typename.flx"));
            ed.Templates = new ObjectTemplates(game.Root);
            return ed;
        }

        static ObjectMap Again(MapEditor ed) => ObjectMap.Read((byte[])ed.Nonfixed.Data.Clone(), ObjectFileKind.Nonfixed);

        [Fact]
        public void ThingsGoIntoANewBagAndOutAgain()
        {
            var ed = Open(9);
            var before = (byte[])ed.Nonfixed.Data.Clone();
            var bag = ed.Place(ObjectFileKind.Nonfixed, Bag, 500 * 128, 500 * 128, 100);
            Assert.Empty(ed.ContentsOf(bag.Source));

            var cheese = ed.PutInside(bag, bag.Source, Cheese);
            Assert.Equal((1, 1), ed.Nonfixed.PlaceInside(cheese));
            var chalice = ed.PutInside(bag, bag.Source, Chalice, (3, 3), 7);
            Assert.Throws<InvalidOperationException>(() => ed.PutInside(bag, bag.Source, Cheese, (3, 3)));      // taken
            Assert.Throws<InvalidOperationException>(() => ed.PutInside(bag, bag.Source, 1111));                 // a trigger zone has no picture

            // as the file has it, read afresh
            var file = Again(ed);
            var there = file.Objects.Single(o => o.FileOffset == bag.Source.FileOffset);
            var inside = file.ContentsOf(there);
            Assert.Equal(new[] { Cheese, Chalice }, inside.Select(i => i.Type));
            Assert.All(inside, i => Assert.Equal(0x200u, (uint)i.Flags & 0x200u));
            Assert.Equal(7, file.PropertiesOf(inside[1]).Single(p => p.Id == PropertyNames.Quantity).A);

            // to a taken square: the two change places
            ed.MoveInside(bag, bag.Source, chalice, (1, 1));
            Assert.Equal((1, 1), ed.Nonfixed.PlaceInside(chalice));
            Assert.Equal((3, 3), ed.Nonfixed.PlaceInside(cheese));

            ed.TakeOut(bag, bag.Source, ed.ContentsOf(bag.Source)[0]);
            Assert.Equal(new[] { Chalice }, ed.ContentsOf(bag.Source).Select(i => i.Type));
            ed.TakeOut(bag, bag.Source, ed.ContentsOf(bag.Source)[0]);
            Assert.Empty(ed.ContentsOf(bag.Source));
            Assert.DoesNotContain(ed.PropertiesOf(bag.Source), p => p.Id == PropertyNames.Contents);

            while (ed.UndoDescription != null) ed.Undo();
            Assert.True(before.AsSpan().SequenceEqual(ed.Nonfixed.Data.AsSpan(0, before.Length)));
        }

        [Fact]
        public void ABagTakesNineThings()
        {
            var ed = Open(9);
            var bag = ed.Place(ObjectFileKind.Nonfixed, Bag, 500 * 128, 500 * 128, 100);
            for (int i = 0; i < 9; i++) ed.PutInside(bag, bag.Source, Cheese);
            var shown = ContainerWindow.Bag.Arrange(ed.ContentsOf(bag.Source));
            Assert.Equal(9, shown.Select(s => s.Square).Distinct().Count());
            Assert.All(shown, s => Assert.True(s.Own));
            Assert.Throws<InvalidOperationException>(() => ed.PutInside(bag, bag.Source, Cheese));
        }

        /// <summary>Every bag of every map: what is in it finds a square, and one thing more fits or is refused.</summary>
        [Fact]
        public void TheBagsOfTheGameTakeOneMore()
        {
            int bags = 0, full = 0;
            foreach (var m in game.Maps())
            {
                if (GamePaths.Find(game.Root, "runtime/nonfixed." + m.Number) == null) continue;
                var ed = Open(m.Number);
                foreach (var bag in ed.Objects.All.Where(o => o.Kind == ObjectFileKind.Nonfixed && o.Source.Type == Bag).ToList())
                {
                    bags++;
                    int n = ed.ContentsOf(bag.Source).Count;
                    if (n >= 9) { full++; continue; }
                    ed.PutInside(bag, bag.Source, Cheese);
                    Assert.Equal(n + 1, ed.ContentsOf(bag.Source).Count);
                    Assert.All(ContainerWindow.Bag.Arrange(ed.ContentsOf(bag.Source)), s => Assert.NotNull(s.Square));
                }
                var file = Again(ed);
                foreach (var bag in file.Objects.Where(o => o.Type == Bag)) Assert.NotEmpty(file.ContentsOf(bag));
            }
            Assert.True(bags > 50, $"{bags} bags, {full} full");
        }

        [Fact]
        public void EveryCharacterWithAHomeIsOnItsMap()
        {
            var people = NpcTable.Load(GamePaths.Find(game.Root, "runtime/npc.flx"));
            var objects = ObjectMap.Load(GamePaths.Find(game.Root, "runtime/nonfixed.0"), ObjectFileKind.Nonfixed);
            var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            int homes = Enumerable.Range(1, people.Count - 1).Count(i => people.PlaceOf(i) != null);
            var all = Enumerable.Range(0, 256).SelectMany(m => MapCharacter.On(m, people, objects, types)).ToList();
            Assert.Equal(homes, all.Count);
            Assert.Equal(all.Count, all.Select(c => c.Npc).Distinct().Count());
            Assert.True(MapCharacter.On(9, people, objects, types).Count > 100);
            Assert.All(all, c => Assert.True(c.Model > 0, c.Npc + " " + c.Name));
        }
    }
}
