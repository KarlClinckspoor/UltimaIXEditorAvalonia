using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>
    /// The window a container opens in the game: its picture (bitmap16.flx) and the squares for what is inside, 32 by 32
    /// pixels each. From the table at 0x7A1A20; the bag is the only object of the maps that has one.
    /// </summary>
    public sealed record ContainerWindow(int Picture, int Columns, int Rows, int Gap, int FirstX, int FirstY)
    {
        public const int Square = 32;
        public static readonly ContainerWindow Bag = new(513, 3, 3, 2, 78, 86), Backpack = new(557, 5, 4, 1, 110, 124);

        /// <summary>The window of a type; null when the game shows none. What is seen in an open chest are objects of the map.</summary>
        public static ContainerWindow Of(int type) => type == Containers.Bag ? Bag : null;

        public bool Has(int column, int row) => column >= 1 && row >= 1 && column <= Columns && row <= Rows;
        public (int X, int Y) At(int column, int row) => (FirstX + (column - 1) * (Square + Gap), FirstY + (row - 1) * (Square + Gap));

        /// <summary>
        /// Where the game shows each thing: at its own square, even if another thing is there (the game draws one over the
        /// other), or, without a usable one, in the first free one. Null for what finds no room; the game puts it on the ground when the window opens.
        /// </summary>
        public List<(MapObject Item, (int Column, int Row)? Square, bool Own)> Arrange(IEnumerable<MapObject> items)
        {
            var taken = new HashSet<(int, int)>();
            var list = items.Select(i => (Item: i, Square: ((int, int)?)null, Own: false)).ToList();
            for (int k = 0; k < list.Count; k++)
            {
                var at = list[k].Item.Map.PlaceInside(list[k].Item);
                if (Has(at.Column, at.Row)) { taken.Add(at); list[k] = (list[k].Item, at, true); }
            }
            for (int k = 0; k < list.Count; k++)
                if (list[k].Square == null && Free(taken) is { } free) { taken.Add(free); list[k] = (list[k].Item, free, false); }
            return list;
        }

        public (int Column, int Row)? Free(ICollection<(int, int)> taken)
        {
            for (int r = 1; r <= Rows; r++) for (int c = 1; c <= Columns; c++) if (!taken.Contains((c, r))) return (c, r);
            return null;
        }
    }

    /// <summary>What can hold something, and what goes in.</summary>
    public static class Containers
    {
        public const int Bag = 2342;
        /// <summary>A type whose picture in the backpack is this one has none.</summary>
        const int NoPicture = 0x1B81;

        /// <summary>The picture of a type in the backpack (a bitmap16.flx record), or 0.</summary>
        public static int PictureOf(TypeNames names, int type) =>
            names?.Record(type) is { Length: >= 6 } r && BitConverter.ToUInt16(r, 4) is var p && p != NoPicture ? p : 0;

        /// <summary>Whether something can be put into an object: a bag, people and creatures (what they carry), and whatever holds something already. A chest only lifts its lid, and a broken crate or barrel is deleted with its contents (0x658060, 0x658BE0).</summary>
        public static bool CanHold(MapObject o, TypeTable types, TypeNames names) =>
            o != null && o.Map.Kind == ObjectFileKind.Nonfixed && o.Type > 0 && !o.Map.CarriesElsewhere.Contains(o.Type) &&
            (o.Type <= TypeCatalog.LastCreature || o.Type == Bag || o.Map.ContentsOf(o).Count > 0);

        /// <summary>How many things fit; null: the editor sets no limit. The game: Avatar 20, other people 10, bag 9 (0x4401D0), and only when the player puts something in.</summary>
        public static int? Room(int type) => type == Bag ? 9 : null;

        /// <summary>Why the game would not let the player put a type into a container, or null.</summary>
        /// <param name="container">The type it goes into, 0 for any.</param>
        public static string WhyNot(TypeTable types, TypeNames names, int type, int container = 0) =>
            type <= 0 || types == null || type >= types.Count ? "There is no such type."
            : container == Bag && type == Bag ? "The game puts no bag into a bag."
            : types[type].Weight >= 254 ? "It is too heavy to be picked up."
            : PictureOf(names, type) == 0 ? "It has no picture for the backpack, so it could not be taken out." : null;
    }

    public sealed partial class MapEditor
    {
        /// <summary>
        /// Puts a new thing of a type into a container (the owner's own record or one inside it), at a square of its window
        /// when it has one; one undo step. Returns it, or the first of several.
        /// </summary>
        /// <param name="quantity">For a heap (gold, arrows): how many it is.</param>
        /// <param name="count">How many objects.</param>
        public MapObject PutInside(SceneObject owner, MapObject container, int type, (int Column, int Row)? at = null, int quantity = 0, int count = 1)
        {
            if (owner == null || container == null) throw new ArgumentNullException(nameof(container));
            if (Containers.WhyNot(Types, TypeNames, type, container.Type) is string no) throw new InvalidOperationException(no);
            var map = owner.Source.Map;
            var inside = map.ContentsOf(container);
            if (Containers.Room(container.Type) is int room && inside.Count + count > room) throw new InvalidOperationException(inside.Count >= room ? $"It is full: {room} things fit." : $"That is too many: {room} things fit, and {inside.Count} are in it.");
            var squares = new List<(int Column, int Row)?> { at };
            if (ContainerWindow.Of(container.Type) is { } w)
            {
                var taken = w.Arrange(inside).Where(i => i.Square != null).Select(i => i.Square.Value).ToHashSet();
                if (at is { } want && (!w.Has(want.Column, want.Row) || taken.Contains(want))) throw new InvalidOperationException("That square is taken.");
                squares[0] ??= w.Free(taken);
                while (squares.Count < count)
                {
                    if (squares[^1] is { } last) taken.Add(last);
                    squares.Add(w.Free(taken));
                }
            }
            var record = (Templates?.FindInside(type) ?? TemplateFor(ObjectFileKind.Nonfixed, type)) ?? throw new InvalidOperationException("There is nothing to make it from.");
            BitConverter.TryWriteBytes(record.AsSpan(0x14), BitConverter.ToUInt32(record, 0x14) & ~StandingGround.AbsentFlags);
            BitConverter.TryWriteBytes(record.AsSpan(0x1A), (ushort)0);
            BitConverter.TryWriteBytes(record.AsSpan(0x1C), 0u);
            string name = TypeNames?[type] ?? "type " + type;
            return Apply(map, count > 1 ? $"put {count} {name} inside" : $"put {name} inside", () =>
            {
                MapObject first = null;
                for (int i = 0; i < count; i++)
                {
                    var square = i < squares.Count ? squares[i] : null;
                    var item = map.AddInside(container, new ObjectTree { Record = (byte[])record.Clone() }, square?.Column ?? 0, square?.Row ?? 0);
                    if (quantity > 0) map.AddProperty(item, PropertyNames.Quantity, quantity, 0);
                    first ??= item;
                }
                return first;
            });
        }

        /// <summary>Takes a thing out of its container and off the map; one undo step.</summary>
        public void TakeOut(SceneObject owner, MapObject container, MapObject item)
        {
            var map = owner.Source.Map;
            Apply(map, $"take {TypeNames?[item.Type] ?? "type " + item.Type} out", () => { map.RemoveInside(container, item); return 0; });
        }

        /// <summary>Moves a thing to a square of its container's window; what is there goes to the square it leaves. One undo step.</summary>
        public void MoveInside(SceneObject owner, MapObject container, MapObject item, (int Column, int Row) to)
        {
            var map = owner.Source.Map;
            var w = ContainerWindow.Of(container.Type) ?? throw new InvalidOperationException("The game shows no window for this container.");
            if (!w.Has(to.Column, to.Row)) throw new ArgumentOutOfRangeException(nameof(to));
            var all = w.Arrange(map.ContentsOf(container));
            var me = all.Find(i => i.Item.FileOffset == item.FileOffset);
            var other = all.Find(i => i.Square == to && i.Item.FileOffset != item.FileOffset);
            Apply(map, $"move {TypeNames?[item.Type] ?? "type " + item.Type} inside", () =>
            {
                map.SetPlaceInside(item, to.Column, to.Row);
                if (other.Item != null && me.Square is { } from) map.SetPlaceInside(other.Item, from.Column, from.Row);
                return 0;
            });
        }
    }
}
