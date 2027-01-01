using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using U9.Formats.Books;

namespace U9Editor.Core
{
    /// <summary>A line of a shop's list: what it is, what the list calls it, and the gold for one.</summary>
    public sealed record ShopItem(int Type, string Name, int Price)
    {
        public override string ToString() => $"#{Type} \"{Name}\" ${Price}";
    }

    /// <summary>
    /// What a merchant sells or buys: a text of the books file with a line #type "name" $price for each thing. The first line names the shop and lines
    /// with ! are notes; the game skips both. What is not changed stays as it was written.
    /// </summary>
    public sealed class ShopList
    {
        /// <summary>The game reads 100 things of a list and carries 9999 gold at most.</summary>
        public const int Most = 100, MostGold = 9999;
        static readonly Regex Goods = new("^#(\\d{1,5})[^\"\\r\\n]*\"([^\"\\r\\n]*)\"?[^$\\r\\n]*\\$?(\\d*)");

        readonly List<(string Raw, ShopItem Item)> lines = new();

        public int Number { get; }
        public string Title { get; }
        public IReadOnlyList<ShopItem> Items => lines.Where(l => l.Item != null).Select(l => l.Item).ToList();
        /// <summary>The name of the shop in the first line, which the game does not show.</summary>
        public string Shop => lines.Count > 0 && lines[0].Item == null ? lines[0].Raw.TrimStart('!').Trim() : "";

        ShopList(int number, string title, string text)
        {
            Number = number;
            Title = title;
            foreach (string l in text.Replace("\r\n", "\n").Split('\n'))
                lines.Add((l, Goods.Match(l) is { Success: true } m ? new ShopItem(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value,
                    int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : 0) : null));
        }

        /// <summary>A book read as a list; null when it has no line that is a thing with a price, and is not one made here.</summary>
        public static ShopList Of(BookTexts books, int number) =>
            books?.Get(number) is { } b && b.Text is { } t && (t.StartsWith(Mark, StringComparison.Ordinal) || t.Split('\n').Any(l => Goods.IsMatch(l))) ? new ShopList(number, b.Title, t) : null;

        public static List<ShopList> All(BookTexts books) => books == null ? new() : books.Numbers.Order().Select(n => Of(books, n)).Where(l => l != null).ToList();

        /// <summary>How an own list begins, so that it is found while it is still empty.</summary>
        internal const string Mark = "!Shop list: ";

        int At(int index) => lines.Select((l, i) => (l, i)).Where(x => x.l.Item != null).ElementAt(index).i;

        static ShopItem Checked(ShopItem i)
        {
            if (i.Type is < 1 or > 0xFFFF) throw new InvalidOperationException("There is no such type.");
            if (i.Price is < 0 or > MostGold) throw new InvalidOperationException($"A price is 0 to {MostGold}: nobody can carry more gold.");
            string name = (i.Name ?? "").Trim();
            if (name.Length == 0 || name.IndexOfAny(new[] { '"', '\r', '\n' }) >= 0) throw new InvalidOperationException("The name must not be empty or have a \" in it.");
            return i with { Name = name };
        }

        public void Set(int index, ShopItem item)
        {
            item = Checked(item);
            int at = At(index);
            if (lines[at].Item != item) lines[at] = (item.ToString(), item);
        }

        public void Add(ShopItem item)
        {
            item = Checked(item);
            if (Items.Count >= Most) throw new InvalidOperationException($"The game reads only {Most} things of a list.");
            int last = lines.FindLastIndex(l => l.Item != null);
            if (last < 0) last = lines.FindLastIndex(l => l.Raw.Trim().Length > 0);
            lines.Insert(last + 1, (item.ToString(), item));
        }

        public void Remove(int index) => lines.RemoveAt(At(index));

        /// <summary>Changes places with the thing before (-1) or after it (1).</summary>
        public bool Move(int index, int by)
        {
            if (index + by < 0 || index + by >= Items.Count) return false;
            int a = At(index), b = At(index + by);
            (lines[a], lines[b]) = (lines[b], lines[a]);
            return true;
        }

        /// <summary>Makes all prices so many percent of what they are; what costs something still costs 1 at least.</summary>
        public void Scale(double percent)
        {
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Item is { Price: > 0 } item) Put(i, item with { Price = (int)Math.Clamp(Math.Round(item.Price * percent / 100, MidpointRounding.AwayFromZero), 1, MostGold) });
            void Put(int i, ShopItem item) { if (lines[i].Item != item) lines[i] = (item.ToString(), item); }
        }

        public override string ToString() => string.Join("\r\n", lines.Select(l => l.Raw));

        /// <summary>A new, empty list with a number of its own; one undo step. Somebody has to open it: a conversation (Linux port).</summary>
        public static int New(MapEditor ed, string name)
        {
            if (ed.Books == null) throw new InvalidOperationException("The game has no book texts.");
            int n = ed.Books.FreeNumber();
            ed.SetBook(n, $"{n}: {name}", Mark + name + "\r\n");
            return n;
        }

        public void Save(MapEditor ed) => ed.SetBook(Number, Title, ToString());
    }

    /// <summary>Who opens which list: the numbers stand in u9.exe, one call in each merchant's conversation.</summary>
    public sealed record Merchant(int List, string Name, string Town, bool Sells, string When = null)
    {
        public static readonly IReadOnlyList<Merchant> All = new Merchant[]
        {
            new(188, "Olwyn", "Britain", true, "before the voyage to Terfin"), new(189, "Olwyn", "Britain", true, "after the voyage to Terfin"),
            new(190, "Olwyn", "Britain", false, "before the voyage to Terfin"), new(191, "Olwyn", "Britain", false, "after the voyage to Terfin"),
            new(192, "Leon", "Britain", true), new(193, "Leon", "Britain", false), new(194, "Nicodemus", "Britain", true), new(195, "Nicodemus", "Britain", false),
            new(196, "Bailey", "Britain", true), new(197, "Bailey", "Britain", false), new(198, "Dara", "Britain", true), new(187, "Jastral", "Britain", true),
            new(220, "Cameron", "Britain", false), new(199, "Hayley", "Paws", true), new(179, "Phillipa", "Moonglow", true),
            new(177, "James", "Yew", true), new(207, "James", "Yew", false), new(178, "Lucy", "Yew", true), new(180, "Raliegh", "Yew", true),
            new(216, "Vaclav", "Minoc", true, "before Sacrifice is cleansed"), new(218, "Vaclav", "Minoc", true, "after Sacrifice is cleansed"), new(418, "Vaclav", "Minoc", true, "once"),
            new(343, "Vaclav", "Minoc", false, "before Sacrifice is cleansed"), new(225, "Vaclav", "Minoc", false, "after Sacrifice is cleansed"),
            new(212, "Irene", "Minoc", true, "before Sacrifice is cleansed"), new(214, "Irene", "Minoc", true, "after Sacrifice is cleansed"),
            new(344, "Irene", "Minoc", false, "before Sacrifice is cleansed"), new(221, "Irene", "Minoc", false, "after Sacrifice is cleansed"),
            new(208, "Elena", "Minoc", true, "before Sacrifice is cleansed"), new(210, "Elena", "Minoc", true, "after Sacrifice is cleansed"),
            new(342, "Elena", "Minoc", false, "before Sacrifice is cleansed"), new(222, "Elena", "Minoc", false, "after Sacrifice is cleansed"),
            new(201, "Rupert", "Trinsic", true), new(202, "Rupert", "Trinsic", false), new(206, "Lorence", "Trinsic", true), new(207, "Lorence", "Trinsic", false),
            new(203, "Sergio", "Trinsic", true), new(204, "Sergio", "Trinsic", false), new(205, "Synnovea", "Trinsic", true),
            new(223, "Old Jak", "Valoria", true), new(348, "Old Jak", "Valoria", false), new(175, "Herzog", "Buccaneer's Den", true), new(425, "Herzog", "Buccaneer's Den", false),
            new(176, "Warrick", "Buccaneer's Den", true), new(162, "Aneassa", "Buccaneer's Den", true), new(428, "Aneassa", "Buccaneer's Den", true, "one special thing"),
            new(224, "Grond", "Terfin", true), new(347, "Grond", "Terfin", false),
        };

        public override string ToString() => $"{Name}, {Town}: {(Sells ? "sells" : "buys")}{(When == null ? "" : ", " + When)}";
    }
}
