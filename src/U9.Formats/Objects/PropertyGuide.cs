using System;
using System.Collections.Generic;
using System.Linq;

namespace U9.Formats.Objects
{
    public enum FieldKind
    {
        Number,
        /// <summary>One of <see cref="PropertyField.Choices"/>.</summary>
        Choice,
        /// <summary>One bit.</summary>
        Tick,
        /// <summary>Blue, green and red, a byte each from the lowest.</summary>
        Colour,
        /// <summary>Blue, green and red, five bits each; it darkens, so white leaves things as they are.</summary>
        Tint,
        /// <summary>A minute of the day.</summary>
        Time,
        /// <summary>A trigger script.</summary>
        Script,
        /// <summary>A creature a monster generator can make (a row of the game's own table).</summary>
        Creature,
        /// <summary>An object type.</summary>
        Type,
        /// <summary>A bit for each spell.</summary>
        Spells,
    }

    /// <summary>One thing a property says, and where in its 32 bits (A is the low half, B the high one).</summary>
    public sealed record PropertyField(string Label, int Shift, int Bits, FieldKind Kind = FieldKind.Number, string Tip = null)
    {
        public (int Value, string Text)[] Choices { get; init; }
        /// <summary>The number shown is the stored one less this (a stored 0 stays 0: none).</summary>
        public int Plus { get; init; }
        /// <summary>Bits that must stay clear, and why.</summary>
        public (uint Bits, string Why)? Never { get; init; }
        /// <summary>The largest sensible value; the field may hold more.</summary>
        public long? Most { get; init; }
        public long Max => (1L << Bits) - 1;

        uint Mask => (uint)(((1L << Bits) - 1) << Shift);
        public uint Get(uint value) => (value & Mask) >> Shift;
        public uint Put(uint value, uint field) => value & ~Mask | field << Shift & Mask;
    }

    public enum PropertyUse
    {
        ByHand,
        /// <summary>The game or the editor writes it.</summary>
        Automatic,
        /// <summary>Nothing in the game reads it.</summary>
        Nothing,
    }

    /// <param name="On">What it works on, in words; null for any object.</param>
    public sealed record PropertyMeaning(int Id, string Text, PropertyUse Use, PropertyField[] Fields, string On = null)
    {
        /// <summary>The value in words, such as "How many 5".</summary>
        public string Describe(uint value, Func<PropertyField, uint, string> nameOf = null)
        {
            if (Use == PropertyUse.Nothing) return "no effect";
            var said = new List<string>();
            foreach (var f in Fields)
            {
                uint v = f.Get(value);
                string t = f.Kind switch
                {
                    FieldKind.Tick => v != 0 ? f.Label.ToLowerInvariant() : null,
                    FieldKind.Choice => f.Choices.FirstOrDefault(c => c.Value == v).Text ?? $"{f.Label} {v}",
                    FieldKind.Colour => $"red {v >> 16 & 255}, green {v >> 8 & 255}, blue {v & 255}",
                    FieldKind.Tint => $"red {v >> 10 & 31}, green {v >> 5 & 31}, blue {v & 31} of 31",
                    FieldKind.Time => $"{f.Label.ToLowerInvariant()} {v / 60}:{v % 60:00}",
                    FieldKind.Spells => "spells " + string.Join(", ", Enumerable.Range(0, f.Bits).Where(i => (v >> i & 1) != 0).Select(i => Combat.Spells.Say(i + f.Plus))),
                    FieldKind.Number => v != 0 || said.Count == 0 ? $"{f.Label.ToLowerInvariant()} {(v >= f.Plus ? v - f.Plus : v)}" : null,
                    _ => v == 0 ? null : $"{f.Label.ToLowerInvariant()}{(char.IsAsciiDigit(f.Label[^1]) ? ":" : "")} {nameOf?.Invoke(f, v) ?? v.ToString()}",
                };
                if (!string.IsNullOrEmpty(t)) said.Add(t);
            }
            return said.Count > 0 ? string.Join(", ", said) : "none";
        }
    }

    /// <summary>
    /// What every property of an object means and which parts its two numbers have, from the code of u9.exe 1.19f that reads
    /// them (docs/exe-research.md, "What the properties mean"). Some mean different things on different types.
    /// </summary>
    public static class PropertyGuide
    {
        /// <summary>Bolt of Flame: it works on the player's crosshair whoever casts it (0x64B6E0).</summary>
        public const int AvatarOnlySpell = 23;

        static PropertyField A(string label, string tip = null, int bits = 16) => new(label, 0, bits, FieldKind.Number, tip);
        static PropertyField B(string label, string tip = null, int bits = 16) => new(label, 16, bits, FieldKind.Number, tip);
        static PropertyField Tick(string label, int bit, string tip = null) => new(label, bit, 1, FieldKind.Tick, tip);
        static PropertyField Script(string label, int shift, string tip = null) => new(label, shift, 16, FieldKind.Script, tip);
        static PropertyField Percent(string label, string tip = null) => new(label, 0, 16, FieldKind.Number, tip) { Most = 100 };
        static PropertyField Pick(string label, int shift, int bits, params (int, string)[] choices) => new(label, shift, bits, FieldKind.Choice) { Choices = choices };

        static PropertyMeaning Hand(string text, params PropertyField[] fields) => new(0, text, PropertyUse.ByHand, fields);
        static PropertyMeaning Own(string text) => new(0, text + " The game writes it itself; there is no use in setting it.", PropertyUse.Automatic, new[] { A("A"), B("B") });
        static PropertyMeaning None(string text) => new(0, text, PropertyUse.Nothing, new[] { A("A"), B("B") });

        const int CameraPoint = 2218, Proximity = 5113;
        /// <summary>Signs, birds and carcasses that hang and swing (behaviour class 589).</summary>
        const int Hanging = 589;

        const int LightSource = 1510;
        const string LightNeedsBoth = " Set colour and range together: without a range the light has no limit and lights the whole map, and without a colour it is black. With neither, and no Light Flicker, it is white with a radius of 400.";
        /// <summary>On a lamp the whole number is the radius: the ticks of a light source would make it reach over the whole map.</summary>
        static readonly PropertyMeaning lamp = Hand("How far the light reaches, in object units (128 are one point). Without it the lamp has the range of its type.", new PropertyField("Radius", 0, 32)) with { On = "lamps, candles and torches" };

        static readonly PropertyField[] twoScripts = { Script("Script 1", 0), Script("Script 2", 16) };

        static readonly Dictionary<int, PropertyMeaning> meanings = new()
        {
            [PropertyNames.Handle] = Own("The object's number in the running game."),
            [PropertyNames.Contents] = new(0, "Where in the file the things inside it are. The editor writes it: put things in or take them out below.", PropertyUse.Automatic, new[] { new PropertyField("File offset", 0, 32) }),
            [0x06] = Hand("The sounds it makes: a template of sounds instead of its type's own.", A("Template", "A number in SFXTMPL.FLX; 65535 with the tick is no sound at all"), Tick("Use it", 31, "Without it the type's own sounds are used")),
            [0x07] = Hand("How long its light burns. 65535 is endless and 0 cannot be lit. Without this it has 20 seconds. The first time the Avatar lights it in hand it is filled: 240 for a torch (576), 600 for a lantern. Candles, lamps and braziers never burn down.", A("Seconds left")) with { On = "torches (576, 951) and lanterns (574, 575, 863, 864)" },
            [0x08] = Own("Which opening between two rooms a door closes."),
            [0x09] = Own("The second opening a door closes."),
            [0x0A] = Own("Marks what was taken from the Avatar and is to be given back."),
            [0x10] = Hand("On people and creatures: the health it starts with. It can only start wounded: more than its usual health changes nothing. On spikes, traps and missiles: the damage it does. On other things: the durability left. Hits lower it but never to 0, so it breaks nothing by itself; a script can test it.",
                          A("Hit points or damage", "Keep damage to 127 at most, a fire trap's to 42 (it does three times as much)")) with { On = "people, creatures, spikes, traps, missiles and things with hit points" },
            [PropertyNames.Quantity] = Hand("How many there are. Without it, 1. Only gold and arrows are real heaps. On other things the number shows in the name and scripts count it, but the first use takes the whole object: put in several objects instead. A coin or arrow type that stands for several (5 gold, 10 arrows) has that many when this is below 2.", A("How many")),
            [0x13] = None("Whose it is. Nothing in the game reads it."),
            [0x14] = Hand("The spell held in an enchanted item. It works only on the type Enchanted item (5523). Using it costs mana like a cast from the spellbook, and it is never used up.", new PropertyField("Spell", 16, 16) { Most = 45 }) with { On = "type 5523" },
            [0x15] = None("Two highway points. Nothing in the game reads it: the roads are in the Highways tab. The makers' own editor left it on 1,144 markers."),
            [0x20] = Hand("How much one sees through it: 1 is nearly solid, 128 half, 256 not drawn at all; 0 is its type's own. It works only when the object is marked as translucent (flag 0x1000).", new PropertyField("See-through", 0, 16) { Most = 256 }),
            [0x21] = Hand("The colour of the light." + LightNeedsBoth, new PropertyField("Colour", 0, 24, FieldKind.Colour)) with { On = "light sources (1510)" },
            [0x22] = Hand("How far the light reaches, in object units (128 are one point)." + LightNeedsBoth, new PropertyField("Radius", 0, 12),
                          Tick("Darkens instead", 21, "It takes light away. The maps have 562 of these."), Tick("Makes surfaces shine", 22), Tick("Flickers", 23, "How is in Light Flicker")) with { On = "light sources (1510)" },
            [0x23] = Hand("How the light flickers. Light Range needs its Flickers tick, or this does nothing.", new PropertyField("Tenths of a flicker a second", 0, 8, Tip: "10 is once a second"),
                          new PropertyField("Percent lost at the darkest", 8, 7) { Most = 100 }, new PropertyField("In jumps, not a smooth wave", 15, 1, FieldKind.Tick)) with { On = "light sources (1510)" },
            [PropertySegment.SfTrigger] = Hand("Two more trigger scripts. On a path marker, script 3 runs when a walker reaches it. The object needs a link number, or no script runs.", Script("Script 3", 0), Script("Script 4", 16)),
            [0x3C] = Hand("A number that scripts set, count up and test. A value below 32768 is forgotten when the object leaves the loaded area; from 32768 on it stays. On lifts and floating lanterns: the link number of the first marker of their track, which must be 32768 or more, or be the lift's own link number.", new PropertyField("Number", 0, 32)),
            [PropertySegment.MiscUsecode1] = Own("Doors, gates, plates and lifts keep their state here. A level designer sets it only on camera points, proximity sensors, roasting spits (the milliseconds of one turn, 5000 without it) and hanging things."),
            [PropertySegment.OoTrigger] = Hand("The object's trigger scripts. What starts them depends on the type. A zone: 1 on entering, 2 on leaving. A light: 1 on, 2 off. A pressure plate: 1 pressed, 2 let go. Other things: 1 when used. The object needs a link number, or no script runs.", twoScripts),
            [0x3F] = Hand("When its scripts run: script 1 after the time. With a first part, script 1 at its end and script 2 at the end of the whole.", B("Hundredths of a second", "0: it does nothing"),
                          Tick("Repeats", 0), Tick("Waits for a script to start it", 1), Tick("Runs on when far away", 2), Tick("Then without scripts", 3),
                          new PropertyField("First part, tenths of the time", 4, 4) { Most = 9 }, new PropertyField("Clock", 8, 3, Tip: "Leave it at 0. 1 goes on in real time when the picture stutters; the others are the same as 0")) with { On = "timers (1094)" },
            [PropertySegment.TriggerArea] = Hand("The size of the zone and who sets it off. The size is unit times number, in object units; the Zone fields above set it in points.",
                          Pick("Who", 0, 2, (0, "Anything"), (1, "The Avatar only"), (2, "The Avatar only (2)"), (3, "Only things with its link number")),
                          new PropertyField("Unit", 2, 6), new PropertyField("Width", 8, 8), new PropertyField("Depth", 16, 8), new PropertyField("Height", 24, 8)) with { On = "trigger zones (1111) and detectors (5608)" },
            [PropertySegment.MiscUsecode2] = Own("Some machines keep their state here. A level designer sets it only on hanging things."),
            [0x42] = Hand("The size of its model. 100 is as it is.", A("Percent")),
            [0x43] = Hand("Keeps it out of all fights: it does not fight and is not attacked.", Pick("Fights", 0, 32, (0, "As usual"), (1, "Never"), (65535, "Never (65535)"))) with { On = "people and creatures" },
            [0x44] = Hand("What it does when nothing else is due, such as 3 wander, 4 walk between markers, 24 a gesture, 31 sit.", A("Activity"), B("With", "A marker's link number, a gesture or a seat; 0 for the rest")) with { On = "people and creatures" },
            [0x45] = Hand("When it notices enemies. Both numbers count as soon as one is set: Within 0 then means never. Without the property it is its own way of fighting.", A("Within", "Object units, 128 are one point"), B("Sees degrees", "The whole angle; 0 is all round", 8)) with { On = "people and creatures" },
            [0x46] = Own("The place it goes back to."), [0x47] = Own("The place it goes back to, second half."),
            [0x48] = Own("The marker it was walking to when the game was saved."),
            [0x49] = Hand("Its model's size along its own x, instead of Scale. 100 leaves it to Scale; 0 makes it 100, whatever Scale says.", A("Percent")) with { On = "things, not characters" },
            [0x4A] = Hand("Its model's size along its own y, instead of Scale. 100 leaves it to Scale; 0 makes it 100, whatever Scale says.", A("Percent")) with { On = "things, not characters" },
            [0x4B] = Hand("Its model's height, instead of Scale. 100 leaves it to Scale; 0 makes it 100, whatever Scale says.", A("Percent")) with { On = "things, not characters" },
            [0x4C] = Hand("For scenery larger than 8 points: the game then finds it from every part of the map it covers, not only from its middle. Only for types with weight 255.", Pick("Covers all it touches", 0, 32, (0, "No"), (1, "Yes"))),
            [PropertyNames.BookNumber] = Hand("Which text it shows; the text itself is further down.", A("Text", "1 is the first, 4096 the last the game has room for") with { Most = 4096 }) with { On = "books, scrolls, signs and graves" },
            [0x4E] = Hand("The model's colours are multiplied by this one, so it can only darken: white changes nothing. 0 is no tint, so full black cannot be had.", new PropertyField("Colour", 0, 15, FieldKind.Tint)),
            [0x4F] = Hand("The ship or other thing it stands on and moves with.", A("Its link number"), new PropertyField("Its type", 16, 16, FieldKind.Type)),
            [0x50] = None("The distance to a marker. Nothing in the game reads it."), [0x51] = None("The place of a marker. Nothing in the game reads it."),
            [0x52] = Hand("How far from it there is no daylight, in object units: none within half of this, all of it again at the full. Without it 1000.", A("Radius")) with { On = "sun removers (5609)" },
            [0x53] = Hand("A flash and a sound when the Avatar sees it.", Pick("Shows itself", 0, 32, (0, "No"), (1, "Until it is picked up"), (2, "Always"))),
            [0x54] = Hand("This one stays hidden, and the game puts a copy in its place when the Avatar comes there: without its properties and without a link number. By the code a new copy comes each time the last one is gone; in tries with jumps to far places and back it did not.", Pick("Grows back", 0, 32, (0, "No"), (1, "Yes"))),
            [0x55] = None("How long it takes to grow back. Nothing in the game reads it."),
            [0x56] = Hand("When it is there. With From later than Until it is there overnight. It counts when the Avatar comes near from far away.", new PropertyField("From", 0, 16, FieldKind.Time), new PropertyField("Until", 16, 16, FieldKind.Time)) with { On = "creatures, not characters with a name" },
            [0x57] = Hand("Used at once, without the Avatar's hand moving to it. It says nothing about how near one must be.", Pick("Used", 0, 32, (0, "As usual"), (1, "As usual (1)"), (2, "At once"))),
            [0x58] = Hand("The player cannot drag it. On a thing that can be used it works only until the first use: the game then clears it. For one that must stay, take a type with weight 255, or place it as a fixed object.", Pick("Fixed in place", 0, 32, (0, "No"), (1, "Yes"))),
            [0x59] = Own("Lets a thing talk as Hawkwind."),
            [0x5A] = Hand("A text that opens with a fanfare when the Avatar takes it, and goes into the journal. Once only.", A("Text", "1 is the first")),
            [0x60] = Hand("How far a pond reaches from its middle, in points. Its link number must be 32768 or more.", new PropertyField("West", 0, 8), new PropertyField("East", 8, 8), new PropertyField("South", 16, 8), new PropertyField("North", 24, 8)) with { On = "water (3030)" },
            [0x61] = Hand("The colour of the fog.", new PropertyField("Colour", 0, 24, FieldKind.Colour)) with { On = "fog areas (5269)" },
            [0x62] = Hand("How far the fog reaches, in half points, and how much it tints. It is strongest in the middle.", A("Radius in half points", bits: 15), new PropertyField("Percent", 16, 8) { Most = 100 }) with { On = "fog areas (5269)" },
            [0x70] = Own("It hangs on the belt."), [0x71] = Own("How a scroll or enchanted item on the belt was used: 1 at the thing under the mouse, 0 the player picks a target."), [0x74] = Own("It is worn, or in the purse or quiver."),
            [0x72] = Hand("The spells it knows, by number. It casts only attacks (1, 10, 13, 15, 25, 27, 32), control spells (9, 20, 21) and movement spells (22, 30); the others are never chosen. Leave out healing (8, 12, 24): when wounded, it then often casts nothing at all. Stone (1) costs nothing and is used before every other attack. Death (25) also hurts the one who casts it. Not 23, which only the Avatar can cast. A slasher demon always casts Lightning Bolt, whatever is ticked.", new PropertyField("Spells", 0, 32, FieldKind.Spells) { Never = (1, "There is no spell 0 (the lowest bit): the game would read outside its table of spells and may crash.") }) with { On = "mages and slasher demons" },
            [0x73] = Hand("More spells it knows, 33 to 46. 33 to 36 are attacks; the others do nothing.", new PropertyField("Spells", 0, 14, FieldKind.Spells) { Plus = 32 }) with { On = "mages and slasher demons" },
            [0x75] = Hand("How long it stays shut down. 0 is 10 seconds. Only a wyrmguard with flag 0x4000 can be shut down.", A("Seconds")) with { On = "wyrmguards" },
            [0x76] = Hand("The damage of its blows, instead of its weapon's. 0 and 0 is as usual.", A("From"), B("To")) with { On = "people and creatures" },
            [0x77] = Hand("What is taken off each hit on it, instead of 0 to its defence. Not against traps and spells. 0 and 0 is as usual.", A("From"), B("To")) with { On = "people and creatures" },
            [0x80] = Hand("What the generator makes: one, each time the Avatar comes near from far away.", new PropertyField("Creature", 0, 16, FieldKind.Creature)) with { On = "monster generators (3803)" },
            [0x81] = Hand("How likely it makes one each time.", Percent("Percent")) with { On = "monster generators (3803)" },
            [0x82] = Hand("It makes one only while fewer than this many of the kind are within 15 points. Without it, or with 0, it never makes any.", A("At most")) with { On = "monster generators (3803)" },
            [0x83] = Hand("The link number of what it makes, so that scripts can find it.", A("Link number")) with { On = "monster generators (3803)" },
            [0x90] = Hand("Full volume up to this distance, in object units.", A("Full within")) with { On = "ambient sounds (1255)" },
            [0x91] = Hand("Silent beyond this distance, in object units.", A("Heard within")) with { On = "ambient sounds (1255)" },
            [0x92] = Hand("Which sound it plays.", new PropertyField("Sound", 0, 16, Tip: "The record in sfx.flx") { Plus = 1 }) with { On = "ambient sounds (1255)" },
            [0x93] = Own("The sound now playing."),
            [0x94] = Hand("How loud it is at most. 0 is 100.", Percent("Percent")) with { On = "ambient sounds (1255)" },
            [0xA0] = Own("Where the player left its window."),
            [PropertyNames.NextPropertyPointer] = Own("Where in the file its further properties are."),
        };

        static readonly PropertyMeaning camera = Hand("How far the camera is from what it looks at, in object units.", A("Distance"));
        static readonly PropertyMeaning near = Hand("Two circles around it: script 1 runs when the Avatar comes into the inner one, script 2 when they leave the outer one. In object units; the Avatar must be within 100 in height.",
            new PropertyField("Inner circle", 0, 12), new PropertyField("Outer circle", 16, 12), Tick("On from the start", 12), Tick("Both must be passed in turn", 13), Tick("Also runs when it appears", 14));
        static readonly PropertyMeaning swing = Hand("How it swings.", Tick("Swings", 0, "To hold it still write any other bit without this tick; 0 for the whole value is its type's own swing"), new PropertyField("Tenths of a second for one swing", 1, 6), new PropertyField("Degrees", 7, 6), new PropertyField("Dies down in seconds", 13, 6, Tip: "0: never"));
        static readonly PropertyMeaning twist = Hand("How it turns about itself.", Pick("Turns", 0, 3, (0, "No"), (1, "Yes")), new PropertyField("Tenths of a second for one turn", 3, 6), Tick("The angle is in degrees", 9), new PropertyField("Angle", 10, 6), new PropertyField("Dies down in seconds", 16, 6, Tip: "0: never"));

        const int Detector = 5608;
        static readonly PropertyMeaning detector = meanings[PropertySegment.TriggerArea] with
        {
            Fields = meanings[PropertySegment.TriggerArea].Fields.Select(f => f.Label != "Who" ? f
                : Pick("Who", 0, 2, (0, "The Avatar: runs its scripts"), (1, "Sets story flags 751 to 753, no script"), (2, "Nothing"), (3, "Nothing (3)"))).ToArray(),
        };

        /// <summary>What a property means on a type.</summary>
        /// <param name="usecode">The type's behaviour class (TYPES.DAT +4).</param>
        public static PropertyMeaning Of(int id, int type = 0, int usecode = 0)
        {
            var m = id == PropertySegment.MiscUsecode1 && type == CameraPoint ? camera
                : id == PropertySegment.MiscUsecode1 && type == Proximity ? near
                : id == PropertySegment.TriggerArea && type == Detector ? detector
                : id == PropertySegment.MiscUsecode1 && usecode == Hanging ? swing
                : id == PropertySegment.MiscUsecode2 && usecode == Hanging ? twist
                : id == 0x22 && type != LightSource && type != 0 ? lamp
                : meanings.TryGetValue(id, out var known) ? known
                : new PropertyMeaning(id, "Not a property the game knows.", PropertyUse.Nothing, new[] { A("A"), B("B") });
            return m with { Id = id };
        }

        public static uint Value(this ObjectProperty p) => (uint)p.A | (uint)p.B << 16;
    }
}
