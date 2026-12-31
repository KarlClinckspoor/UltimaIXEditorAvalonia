using System;
using System.Collections.Generic;
using System.Linq;
using U9.Formats.Models;

namespace U9Editor.Core
{
    /// <summary>What kind of thing an object type is, for filtering the type lists.</summary>
    public enum TypeCategory
    {
        People, Weapons, Armour, Containers, Doors, Switches, Reading, Food, Magic, Lights, Furniture, Plants, Valuables, Items, Named, Unnamed, Helpers,
    }

    /// <summary>
    /// Sorts the object types into kinds. The behaviour class decides where the game itself tells them apart (u9.exe's table of
    /// handlers: which classes open as doors, hold things, are eaten or read, see docs/exe-research.md); the rest goes by the name.
    /// </summary>
    public static class TypeCatalog
    {
        /// <summary>The kinds in the order they are listed, with their names.</summary>
        public static readonly (TypeCategory Category, string Name)[] Categories =
        {
            (TypeCategory.People, "People and creatures"), (TypeCategory.Weapons, "Weapons"), (TypeCategory.Armour, "Armour"),
            (TypeCategory.Containers, "Containers"), (TypeCategory.Doors, "Doors and gates"), (TypeCategory.Switches, "Switches and machines"),
            (TypeCategory.Reading, "Books, maps and signs"), (TypeCategory.Food, "Food and drink"), (TypeCategory.Magic, "Magic"),
            (TypeCategory.Lights, "Lights and fire"), (TypeCategory.Furniture, "Furniture"), (TypeCategory.Plants, "Plants"),
            (TypeCategory.Valuables, "Money, gems and keys"), (TypeCategory.Items, "Other things to pick up"),
            (TypeCategory.Named, "Other scenery"), (TypeCategory.Unnamed, "Without a name"), (TypeCategory.Helpers, "Invisible helpers"),
        };

        public static string NameOf(TypeCategory c) => Categories.First(x => x.Category == c).Name;

        /// <summary>Types up to this one are people and creatures.</summary>
        public const int LastCreature = 351;

        /// <summary>What the invisible helper types do; they have no names in the game's files.</summary>
        static readonly Dictionary<int, string> helpers = new()
        {
            [1094] = "timer", [1111] = "trigger zone", [1134] = "marker", [5454] = "ship's quay", [5455] = "open water", [5780] = "quay (Avatar's ship)", [5781] = "open water (Avatar's ship)", [1255] = "sound emitter", [2218] = "camera point", [3803] = "Monster Generator",
            [5113] = "proximity sensor", [5269] = "fog area", [5608] = "detector zone", [5609] = "sun remover",
        };

        /// <summary>What an invisible helper type is, or null for every other type.</summary>
        public static string HelperName(int type) => helpers.GetValueOrDefault(type);

        // ---- names of the editor's own (names/type-names.txt)

        static readonly Lazy<Dictionary<int, (string Name, string[] Groups)>> own = new(() =>
        {
            using var s = new System.IO.StreamReader(typeof(TypeCatalog).Assembly.GetManifestResourceStream("type-names.txt"));
            return s.ReadToEnd().Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.TrimEnd('\r').Split('\t'))
                .ToDictionary(p => int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), p => (p[2], p[1].Split(", ")));
        });

        /// <summary>What a type is called: its name in the game, what an invisible helper is, or the name the editor gives it; null for none.</summary>
        public static string Called(int type, string name) =>
            !string.IsNullOrWhiteSpace(name) ? name : HelperName(type) ?? (own.Value.TryGetValue(type, out var o) ? o.Name : null);

        /// <summary>Groups of the types the game does not name, such as "Cave parts" and "Statues", in the order they are listed.</summary>
        public static IReadOnlyList<string> Groups => groups.Value;
        static readonly Lazy<List<string>> groups = new(() => own.Value.Values.SelectMany(o => o.Groups).Distinct()
            .OrderBy(g => g is "Test pieces" or "Unclear" ? 3 : g.StartsWith("Other", StringComparison.Ordinal) ? 1 : g.EndsWith(" parts", StringComparison.Ordinal) ? 0 : 2).ThenBy(g => g, StringComparer.Ordinal).ToList());

        // named types that belong to a group as well
        static readonly Dictionary<string, string[]> groupWords = new()
        {
            ["Statues"] = new[] { "statue", "statues", "bust" }, ["Flowers"] = new[] { "flower", "flowers", "lily", "campions", "poppy", "poppies", "rosemary", "snowdrops", "foxglove" },
            ["Trees"] = new[] { "tree", "stump" }, ["Mushrooms"] = new[] { "mushroom", "mushrooms", "fungus" },
        };

        /// <summary>The groups a type is in; a piece used in several dungeons is in the group of each.</summary>
        public static IReadOnlyList<string> GroupsOf(int type, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return own.Value.TryGetValue(type, out var o) ? o.Groups : Array.Empty<string>();
            var said = name.ToLowerInvariant().Split(new[] { ' ', ':', ',', '-' }, StringSplitOptions.RemoveEmptyEntries);
            return groupWords.Where(g => said.Any(w => Array.IndexOf(g.Value, w) >= 0)).Select(g => g.Key).ToList();
        }

        /// <summary>The kind to list a type under when the game gives it no name, by its group.</summary>
        public static TypeCategory OfGroup(int type) => GroupsOf(type, null).FirstOrDefault() switch
        {
            null or "Unclear" => TypeCategory.Unnamed,
            "Flowers" or "Trees" or "Bushes and grass" or "Mushrooms" => TypeCategory.Plants,
            "Lights and fire" => TypeCategory.Lights, "Furniture" => TypeCategory.Furniture, "Containers" => TypeCategory.Containers, "Food" => TypeCategory.Food,
            "Signs" => TypeCategory.Reading, "Machines" => TypeCategory.Switches, "Magic and effects" => TypeCategory.Magic,
            _ => TypeCategory.Named,
        };

        /// <summary>The classes whose "use" handler is the eating one (0x5E8D40).</summary>
        static readonly int[] FoodClasses = 
        {
            537, 539, 540, 740, 741, 742, 743, 744, 745, 746, 747, 748, 758, 760, 761, 799, 801, 806, 808, 809, 2268, 2269, 2270, 2271, 2284,
            2285, 2286, 2456, 2457, 4613, 4728, 4729, 4731, 4736, 4737, 4738, 4739, 4740, 4770, 4771,
        };

        static readonly Dictionary<int, TypeCategory> byClass = ByClass();
        static Dictionary<int, TypeCategory> ByClass()
        {
            var d = new Dictionary<int, TypeCategory>();
            void Put(TypeCategory c, params int[] classes) { foreach (int k in classes) d[k] = c; }
            Put(TypeCategory.Doors, 1096, 1097, 1098, 1033, 3284);
            Put(TypeCategory.Containers, 534, 535, 590, 1221, 1882, 1884, 1886, 1887, 1888, 2202, 2203, 2205, 2206, 2342, 3321);
            Put(TypeCategory.Switches, 1022, 1698, 1723, 2028, 2032, 2220, 2394, 3414, 5146);
            Put(TypeCategory.Reading, 826, 2165, 2171, 3155, 5373, 5374, 5375, 5376, 5507, 5599, 5600, 5601);
            for (int m = 5705; m <= 5713; m++) d[m] = TypeCategory.Reading;
            Put(TypeCategory.Food, 542, 3130, 3132, 3134, 3136, 4881, 5396, 5488, 5611);
            Put(TypeCategory.Food, FoodClasses);
            Put(TypeCategory.Lights, 576, 1015, 1510);
            Put(TypeCategory.Plants, 520);
            Put(TypeCategory.Magic, 833, 834, 835, 836, 837, 838, 839, 840, 1408, 4870, 5522);
            return d;
        }

        // whole words of the name, tried in this order
        static readonly (TypeCategory Category, string[] Words)[] words =
        {
            (TypeCategory.Containers, new[] { "chest", "box", "bag", "barrel", "crate", "backpack", "pouch", "basket", "urn", "cupboard", "toolbox" }),
            (TypeCategory.Doors, new[] { "door", "gate", "portcullis" }),
            (TypeCategory.Switches, new[] { "lever", "button", "valve", "lift", "elevator", "winch", "teleporter" }),
            (TypeCategory.Reading, new[] { "book", "books", "journal", "letter", "note", "map", "sign", "signpost", "plaque", "charts", "scrawl", "headstone", "poster" }),
            (TypeCategory.Magic, new[] { "potion", "scroll", "wand", "rune", "glyph", "spellbook", "moongate", "orb", "pearl", "moss", "garlic", "ginseng", "mandrake", "nightshade", "silk", "ash", "crystal", "ankh", "pentagram", "sigil" }),
            (TypeCategory.Weapons, new[] { "sword", "broadsword", "longsword", "shortsword", "dagger", "axe", "battleaxe", "mace", "club", "halberd", "pike", "longbow", "crossbow", "bow", "arrow", "arrows", "bolt", "warhammer", "scimitar", "cutlass", "claymore", "staff", "cannonball", "cannon", "catapult" }),
            (TypeCategory.Armour, new[] { "shield", "buckler", "helm", "coif", "cap", "gauntlets", "leggings", "boots", "tunic", "sleeves", "armor", "breastplate" }),
            (TypeCategory.Valuables, new[] { "gold", "coin", "coins", "gem", "gems", "ruby", "emerald", "sapphire", "diamond", "topaz", "amethyst", "key", "keys", "keyring", "ring", "necklace", "bracelet", "amulet", "lockpick", "ingot" }),
            (TypeCategory.Food, new[] { "bread", "cake", "muffin", "muffins", "steak", "fish", "trout", "stew", "gruel", "carrots", "onion", "cabbage", "tomato", "eggplant", "peas", "greens", "turkey", "ale", "wine", "whiskey", "rum" }),
            (TypeCategory.Lights, new[] { "torch", "lantern", "lamp", "candle", "candles", "brazier", "campfire", "bonfire", "fireplace", "chandelier", "streetlamp", "fire" }),
            (TypeCategory.Furniture, new[] { "bed", "bunkbeds", "table", "chair", "bench", "stool", "desk", "couch", "sofa", "armchair", "throne", "bookshelf", "bookcase", "shelf", "carpet", "rug", "painting", "tapestry", "mirror", "pew", "counter", "podium", "clock", "cushions", "pillow" }),
            (TypeCategory.Plants, new[] { "tree", "stump", "lily", "lilypad", "campions", "poppy", "poppies", "rosemary", "snowdrops", "mushroom", "mushrooms", "fungus", "foxglove", "vine", "herb", "fern", "plant", "wheat", "hay" }),
        };

        /// <summary>The kind of a type. Weapons and armour of u9.exe's combat tables may be given; without them their names decide.</summary>
        public static TypeCategory Of(int type, string name, TypeInfo info, ISet<int> weapons = null, ISet<int> armour = null)
        {
            if (helpers.ContainsKey(type)) return TypeCategory.Helpers;
            if (type <= LastCreature) return TypeCategory.People;
            if (weapons?.Contains(type) == true) return TypeCategory.Weapons;
            if (armour?.Contains(type) == true) return TypeCategory.Armour;
            if (byClass.TryGetValue(info.Usecode, out var c)) return c;
            if (string.IsNullOrWhiteSpace(name)) return TypeCategory.Unnamed;
            var said = name.ToLowerInvariant().Split(new[] { ' ', ':', ',', '\'', '-' }, StringSplitOptions.RemoveEmptyEntries);
            // what is broken, burnt or for show is none of the useful kinds
            if (said[0] is not ("broken" or "burnt" or "display" or "decorative" or "statue"))
                foreach (var (category, list) in words)
                    if (said.Any(w => Array.IndexOf(list, w) >= 0)) return category;
            return info.Weight < 254 ? TypeCategory.Items : TypeCategory.Named;
        }
    }
}
