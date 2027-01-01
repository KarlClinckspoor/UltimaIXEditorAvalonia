using System;
using System.Linq;
using U9.Formats.Books;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class ShopListTests
    {
        static (BookTexts Books, TypeTable Types) Open()
        {
            string root = GameFolder.FindNear(AppContext.BaseDirectory)?.Root;
            Assert.SkipWhen(root == null, "Ultima IX game data not found");
            string types = GamePaths.Find(root, "static/types.dat");
            return (BookTexts.Load(BookTexts.FilesIn(System.IO.Path.GetDirectoryName(types)).First()), TypeTable.Load(types));
        }

        [Fact]
        public void Every_list_of_the_game_comes_back_as_it_was_and_every_merchant_has_one()
        {
            var (books, types) = Open();
            var all = ShopList.All(books);
            Assert.Equal(56, all.Count);
            // a few lines end in a lone line feed; that is all that may differ
            Assert.All(all, l => Assert.Equal(books.Get(l.Number).Value.Text.Replace("\r\n", "\n"), l.ToString().Replace("\r\n", "\n")));
            Assert.All(all.SelectMany(l => l.Items), i => Assert.True(i.Type < types.Count && i.Price is >= 0 and <= ShopList.MostGold && i.Name.Length > 0, i.ToString()));
            Assert.All(Merchant.All, m => Assert.NotEmpty(ShopList.Of(books, m.List).Items));
            Assert.Equal(new ShopItem(5651, "Arrows (10)", 6), ShopList.Of(books, 192).Items[1]);
            Assert.Equal("Britain Blacksmith", ShopList.Of(books, 188).Shop);
        }

        [Fact]
        public void Goods_change_and_the_notes_between_them_stay()
        {
            var (books, _) = Open();
            var list = ShopList.Of(books, 4);
            int notes = list.ToString().Split("\r\n").Count(l => l.StartsWith('!'));
            list.Set(0, list.Items[0] with { Price = 12 });
            list.Add(new ShopItem(576, " Torch ", 4));
            list.Remove(1);
            Assert.True(list.Move(0, 1) && !list.Move(0, -1));
            Assert.Equal(new[] { "#1299 \"Longbow\" $73", "#2685 \"Dagger\" $12" }, list.Items.Take(2).Select(i => i.ToString()));
            Assert.Equal(new ShopItem(576, "Torch", 4), list.Items[^1]);
            Assert.Equal(notes, list.ToString().Split("\r\n").Count(l => l.StartsWith('!')));
            list.Scale(1);
            Assert.All(list.Items, i => Assert.InRange(i.Price, 1, 8));
            Assert.Throws<InvalidOperationException>(() => list.Add(new ShopItem(576, "a \"b\"", 4)));
            Assert.Throws<InvalidOperationException>(() => list.Add(new ShopItem(576, "a", 10000)));
            while (list.Items.Count < ShopList.Most) list.Add(new ShopItem(576, "Torch", 4));
            Assert.Throws<InvalidOperationException>(() => list.Add(new ShopItem(576, "Torch", 4)));
        }
    }
}
