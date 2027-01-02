using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Books;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>What objects carry: their properties, what is inside them, and book texts.</summary>
    public sealed partial class MapEditor
    {
        /// <summary>The game's book texts (shared by every map's editor); null when the game has none.</summary>
        public BookTexts Books { get; set; }

        /// <summary>A book's text changed (its number), by an edit, undo or redo.</summary>
        public event Action<int> BookEdited;

        long booksSavedAt;
        long BooksTop => TopTouching(s => s.Book != null);
        public bool BooksChanged => BooksTop != booksSavedAt;

        /// <summary>The properties of an object (or of an object inside one), following chained segments.</summary>
        public List<ObjectProperty> PropertiesOf(MapObject o) => o?.Map?.PropertiesOf(o) ?? new List<ObjectProperty>();

        /// <summary>What is inside a container or carried by an NPC (records in no list).</summary>
        public List<MapObject> ContentsOf(MapObject o) => o?.Map?.ContentsOf(o) ?? new List<MapObject>();

        /// <summary>
        /// Sets a property's two values on <paramref name="target"/>, which is <paramref name="owner"/>'s own record or
        /// one inside it; one undo step.
        /// </summary>
        public void SetProperty(SceneObject owner, MapObject target, ObjectProperty p, int a, int b)
        {
            if (owner == null || target == null || p == null) throw new ArgumentNullException(nameof(p));
            if ((uint)a > 0xFFFF || (uint)b > 0xFFFF) throw new ArgumentOutOfRangeException(nameof(a), "Property values are 0 to 65535.");
            CheckValue(p.Id, a, b);
            var map = owner.Source.Map;
            Apply(map, $"set {p.Name}", () =>
            {
                map.SetProperty(target, p, a, b);
                return 0;
            });
        }

        /// <summary>Gives <paramref name="target"/> (the owner's record or one inside it) a new property; one undo step.</summary>
        public void AddProperty(SceneObject owner, MapObject target, int id, int a, int b)
        {
            if (owner == null || target == null) throw new ArgumentNullException(nameof(target));
            CheckValue(id, a, b);
            var map = owner.Source.Map;
            Apply(map, $"add {PropertyNames.NameOf(id)}", () => { map.AddProperty(target, id, a, b); return 0; });
        }

        /// <summary>Refuses values that make the game crash.</summary>
        static void CheckValue(int id, int a, int b)
        {
            uint value = (uint)(a & 0xFFFF | (b & 0xFFFF) << 16);
            foreach (var f in PropertyGuide.Of(id)?.Fields ?? Array.Empty<PropertyField>())
                if (f.Never is { } never && (f.Get(value) & never.Bits) != 0) throw new InvalidOperationException(never.Why);
        }

        /// <summary>Takes a property off <paramref name="target"/>; one undo step.</summary>
        public void RemoveProperty(SceneObject owner, MapObject target, ObjectProperty p)
        {
            if (owner == null || target == null || p == null) throw new ArgumentNullException(nameof(p));
            var map = owner.Source.Map;
            Apply(map, $"remove {p.Name}", () => { map.RemoveProperty(target, p); return 0; });
        }

        /// <summary>Replaces a book's title and text; one undo step (saved into the books file with the maps).</summary>
        public void SetBook(int number, string title, string text)
        {
            if (Books == null) throw new InvalidOperationException("The game has no book texts.");
            var lost = (title + text).EnumerateRunes().Where(r => r.Value > 0xFF && System.Text.Encoding.Latin1.GetString(System.Text.Encoding.Latin1.GetBytes(r.ToString())) is var s && (s.Contains('?') || char.IsLetter(s[0]))).Select(r => r.ToString()).Distinct().Take(8).ToList();
            if (lost.Count > 0) throw new InvalidOperationException($"The game's books have no {string.Join(" ", lost)}. They know the letters of Western Europe only.");
            var before = Books.Get(number);
            if (before is { } bv && bv.Title == title && bv.Text == text) return;
            PutBook(number, (title, text));
            // what the file now holds: characters it has no code for became "?"
            undo.Add(new Step { Description = $"change text of book {number}", Book = (number, before, Books.Get(number)) });
            redo.Clear();
        }

        void PutBook(int number, (string Title, string Text)? value)
        {
            if (Books == null) return;
            if (value is { } v) Books.Set(number, v.Title, v.Text); else Books.Remove(number);
            BookEdited?.Invoke(number);
        }
    }
}
