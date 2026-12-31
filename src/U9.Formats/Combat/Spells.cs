using System.Collections.Generic;

namespace U9.Formats.Combat
{
    /// <summary>A spell of the game: the table in its code (0x5ECE90), docs/mechanics/spells.md.</summary>
    /// <param name="Group">0 attack, 1 control, 2 healing, 3 movement, 5 of other use.</param>
    /// <param name="Damage">Lowest and highest damage, empty for none.</param>
    public sealed record Spell(int Number, string Name, int Group, int Mana, string Damage)
    {
        public string Use => (Number is >= 37 and <= 45 ? "ritual" : Group switch { 0 => "attack", 1 => "control", 2 => "healing", 3 => "movement", _ => "other use" })
                             + (Mana > 0 ? $", {Mana} mana" : "") + (Damage.Length > 0 ? $", damage {Damage}" : "");
    }

    public static class Spells
    {
        public static readonly IReadOnlyList<Spell> All = new Spell[]
        {
            new(1, "Stone", 0, 0, "1-3"),
            new(2, "Gust", 5, 0, ""),
            new(3, "Ignite", 5, 0, ""),
            new(4, "Douse", 5, 0, ""),
            new(5, "Create Reagents", 5, 5, ""),
            new(6, "Telekinesis", 5, 15, ""),
            new(7, "Light", 5, 5, ""),
            new(8, "Light Heal", 2, 5, ""),
            new(9, "Crystal Barrier", 1, 10, ""),
            new(10, "Lightning Bolt", 0, 5, "22-25"),
            new(11, "Infernal Armor", 5, 10, "5-10"),
            new(12, "Cure", 2, 10, ""),
            new(13, "Meteorite", 0, 30, "50-55"),
            new(14, "Wizard Eye", 5, 20, ""),
            new(15, "Fireball", 0, 15, "30-35"),
            new(16, "Fog", 5, 15, ""),
            new(17, "Charm", 0, 15, ""),
            new(18, "Ethereal Sight", 5, 10, ""),
            new(19, "Day", 5, 20, ""),
            new(20, "Freeze", 1, 20, ""),
            new(21, "Summon Undead", 1, 25, ""),
            new(22, "Levitate", 3, 25, ""),
            new(23, "Bolt of Flame", 0, 25, "10-15"),
            new(24, "Full Heal", 2, 25, ""),
            new(25, "Death", 0, 35, "100-100"),
            new(26, "Invisibility", 5, 30, ""),
            new(27, "Ring of Fire", 0, 30, "20-35"),
            new(28, "Mana Breath", 5, 30, ""),
            new(29, "Time Stop", 5, 20, ""),
            new(30, "Teleport", 3, 35, ""),
            new(31, "Summon Daemon", 5, 35, ""),
            new(32, "Frost Storm", 0, 35, "5-40"),
            new(33, "Earthquake", 0, 40, "30-50"),
            new(34, "Lightning Storm", 0, 40, "40-45"),
            new(35, "Inferno", 0, 40, "35-40"),
            new(36, "Searing Rain", 0, 40, "10-85"),
            new(37, "Sanctify", 5, 0, ""),
            new(38, "Bind", 5, 0, ""),
            new(39, "Restoration", 5, 0, ""),
            new(40, "Return", 5, 0, ""),
            new(41, "Spirit Speak", 5, 0, ""),
            new(42, "Reunite Body and Spirit", 0, 0, ""),
            new(43, "Summon Pyros", 5, 0, ""),
            new(44, "Barrier of Life", 5, 0, ""),
            new(45, "Armageddon", 5, 0, ""),
            new(46, "(none)", 5, 0, ""),
            new(47, "Big Stone", 0, 10, "10-20"),
        };

        public static Spell Of(int number) => number >= 1 && number <= All.Count ? All[number - 1] : null;
        /// <summary>"10 Lightning Bolt"; the number alone when there is no such spell.</summary>
        public static string Say(int number) => Of(number) is { } s && number != 46 ? $"{number} {s.Name}" : number.ToString();
    }
}
