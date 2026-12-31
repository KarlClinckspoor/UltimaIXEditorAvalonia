using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace U9.Formats.Triggers.Language
{
    /// <summary>One argument of a <see cref="TriggerForm"/>: some bits of the op's B.</summary>
    public sealed class TriggerField
    {
        public enum Kinds { Number, Signed, Choice, Flags }

        public Kinds Kind;
        /// <summary>The word before the colon (sound: 3); null for an argument known by its place.</summary>
        public string Key;
        public int Shift, Width = 16;
        /// <summary>What one step is worth, and the unit written after it ("s", "ms", "u" or none).</summary>
        public decimal Scale = 1;
        public string Unit = "";
        /// <summary>Added to the stored number: effect 1 is stored as 0.</summary>
        public int Add;
        public int Min;
        /// <summary>Written even when it is 0 (arguments known by their place always are).</summary>
        public bool Always;
        /// <summary>The names of a choice's values, or of a flag set's bits (as they stand in B).</summary>
        public (string Name, int Value)[] Names = Array.Empty<(string, int)>();

        public int Mask => Kind == Kinds.Flags ? Names.Aggregate(0, (m, n) => m | n.Value) : ((1 << Width) - 1) << Shift;
    }

    /// <summary>A command written as a call: name(arguments). The printer, the compiler and the completion all read
    /// <see cref="All"/>, so they cannot disagree.</summary>
    public sealed class TriggerForm
    {
        public string Name;
        public int Command;
        /// <summary>The bits of B that tell this form from the command's others, and what they are for it.</summary>
        public int FixedMask, FixedValue;
        public TriggerField[] Fields = Array.Empty<TriggerField>();
        /// <summary>A test: B's top three bits are the label.</summary>
        public bool Test;
        /// <summary>class == ... comes last among the arguments (for commands the interpreter does itself).</summary>
        public bool Selects;
        public string Meaning;

        public bool Interpreted => TriggerCompiler.Interpreted.Contains(Command);
        /// <summary>The bits of B the game does not look at.</summary>
        public int Unused => 0xFFFF & ~(FixedMask | (Test ? 0xE000 : 0) | Fields.Aggregate(0, (m, f) => m | f.Mask));

        static TriggerField Num(int shift, int width, string key = null, decimal scale = 1, string unit = "", int add = 0, int min = 0, bool always = false) =>
            new TriggerField { Kind = TriggerField.Kinds.Number, Key = key, Shift = shift, Width = width, Scale = scale, Unit = unit, Add = add, Min = min, Always = always };
        static TriggerField Signed(int width) => new TriggerField { Kind = TriggerField.Kinds.Signed, Width = width };
        static TriggerField Choice(int shift, int width, string key, params (string, int)[] names) =>
            new TriggerField { Kind = TriggerField.Kinds.Choice, Key = key, Shift = shift, Width = width, Names = names, Always = true };
        static TriggerField Flags(params (string, int)[] names) => new TriggerField { Kind = TriggerField.Kinds.Flags, Names = names };
        static TriggerForm Form(int command, string name, string meaning, params TriggerField[] fields) =>
            new TriggerForm { Command = command, Name = name, Meaning = meaning, Fields = fields };
        static TriggerForm When(int mask, int value, TriggerForm f) { f.FixedMask = mask; f.FixedValue = value; return f; }

        static readonly (string, int)[] Appear = { ("FADE_4S", 1), ("FADE_2S", 2), ("SIZE_4S", 4), ("SIZE_2S", 8), ("ANYWAY", 0x4000), ("WAIT", 0x8000) };
        /// <summary>The missiles that only have a type number carry it in their name: the game has no other.</summary>
        static readonly (string, int)[] Missiles =
        {
            ("GLOW", 0), ("GLOW_EXPLODES", 1), ("GLOW_SLOW", 2), ("GLOW_SLOW_EXPLODES", 3), ("FIREBALL", 4), ("ARROW", 5), ("ORB", 6), ("TYPE_5244", 7), ("TYPE_5239", 8),
            ("ORB_2", 9), ("TYPE_5240", 10), ("TYPE_5241", 11), ("TYPE_5242", 12), ("TYPE_5243", 13), ("TYPE_5245", 14), ("TYPE_5246", 15), ("TYPE_5247", 16), ("TYPE_5248", 17),
        };
        static readonly (string, int)[] Specials =
        {
            ("CLEANSE_SHRINE", 0), ("LIGHTS_AGAIN", 1), ("CAMERA_UPSIDE_DOWN", 2), ("CAMERA_UPRIGHT", 3), ("RED_LIGHT", 4), ("WHITE_LIGHT", 5), ("BLUE_LIGHT", 6), ("NO_LIGHT", 7),
            ("DRAW_WEAPON", 8), ("TAKE_INVENTORY", 12), ("GIVE_BACK_INVENTORY", 13), ("DELETE_INVENTORY", 14), ("LIE_DOWN", 15), ("GET_UP", 16), ("END_GAME", 17),
            ("SCREEN_EFFECT", 18), ("END_CAMERA_MOVE", 19), ("START_VALUES", 20), ("END_SCRIPTS", 21), ("BOARD_SHIP", 22), ("RAVEN_SAILS", 23),
        };
        static readonly (string, int)[] Steps =
        {
            ("X_PLUS", 1), ("X_MINUS", 2), ("Y_PLUS", 4), ("Y_MINUS", 8), ("Z_PLUS", 0x10), ("Z_MINUS", 0x20),
            ("THROUGH", 0x40), ("WAIT", 0x80), ("DOUBLE", 0x100),
        };
        static readonly (string, int)[] Sizes = { ("SIZE_1", 0), ("SIZE_8", 1), ("SIZE_20", 2), ("SIZE_40", 3), ("SIZE_90", 4), ("SIZE_170", 5), ("SIZE_300", 6), ("SIZE_500", 7) };
        static TriggerField[] Turn() => new[] { Signed(10), Num(11, 5, "time", 0.5m, "s"), Flags(("ABSOLUTE", 0x400)) };

        /// <summary>In the order they are tried: a command's special cases first.</summary>
        public static readonly TriggerForm[] All =
        {
            // ---- done by the interpreter
            new TriggerForm
            {
                Command = 0x2A, Name = "fire_missile", Selects = true, Meaning = "the trigger shoots at the nearest matching object",
                Fields = new[] { Choice(11, 5, null, Missiles), Choice(9, 2, "aim", ("DIRECTION", 0), ("NEAREST", 1), ("FORWARD", 2), ("AVATAR", 3)), Num(0, 9, "direction") },
            },
            Form(0x33, "sound", "a sound heard everywhere, once", Num(0, 13), Num(13, 3, "channel")),
            Form(0x4C, "loop_sound", "a sound heard everywhere, again and again", Num(0, 13), Num(13, 3, "channel")),
            Form(0x4D, "stop_sound", "ends the sound of a channel", Num(13, 3)),
            Form(0x35, "music", "a piece of music for this trigger's link", Num(0, 8), Num(8, 8, "fade", 0.1m, "s")),
            Form(0x36, "stop_music", "ends the music this trigger's link started", Num(0, 16, "fade", 0.1m, "s")),
            Form(0x34, "npcs_to_combat", "every NPC that is not fighting gets the combat activity"),
            Form(0x3E, "avatar.wear_armor", "the Avatar wears a whole set of armour", Num(0, 16)),
            Form(0x5C, "camera_keeps", "what stays awake far from the Avatar while a camera scene runs", Flags(("NPCS_ACTIVE", 1), ("OBJECTS_SHOWN", 2))),
            Form(0x5E, "avatar.controls", "whether the player can move the Avatar", Choice(0, 1, null, ("OFF", 0), ("ON", 1))),
            Form(0x60, "avatar.water_breathing", "whether the Avatar can breathe under water", Choice(0, 1, null, ("ON", 0), ("OFF", 1))),
            When(0x7FFF, 0x0000, Form(0x63, "screen_black", "turns the whole screen black at once")),
            When(0x7FFF, 0x0080, Form(0x63, "screen_clear", "ends a fade: the picture is back at once")),
            When(0x80, 0x00, Form(0x63, "fade_out", "to black: ms for each of 255 steps, in the middle and in the corners", Num(0, 7, null, 1, "ms", min: 1), Num(8, 7, null, 1, "ms", min: 1))),
            When(0x80, 0x80, Form(0x63, "fade_in", "from black: ms for each of 255 steps, in the middle and in the corners", Num(0, 7, null, 1, "ms", min: 1), Num(8, 7, null, 1, "ms", min: 1))),
            new TriggerForm
            {
                Command = 0x58, Name = "avatar.has_panel", Test = true, Meaning = "the Avatar has all of these parts of the screen panel",
                Fields = new[] { Flags(("HEALTH_BAR", 1), ("MANA_BAR", 2), ("BREATH_BAR", 4), ("COMPASS", 8), ("BACKPACK", 0x10), ("SPELLBOOK", 0x20), ("JOURNAL", 0x40), ("TOOLBELT", 0x80)) },
            },
            new TriggerForm { Command = 0x64, Name = "small_install", Test = true, Meaning = "map 40 is not there: a cut-down copy of the game" },

            // ---- sent to objects
            Form(0x09, "conceal", "hides the objects; reveal brings them back", Flags(Appear), Num(4, 4, "sound")),
            Form(0x0B, "destroy", "deletes the objects", Flags(Appear), Num(4, 4, "sound")),
            Form(0x0A, "reveal", "shows concealed objects", Flags(Appear), Num(4, 4, "sound")),
            Form(0x0C, "create_copy", "a visible copy of a concealed object, which stays as the pattern", Flags(Appear), Num(4, 4, "sound")),
            Form(0x0F, "effect", "an effect on the object, or from it to the marker with its link + 1", Num(0, 6, null, add: 1), Num(7, 3, "style", add: 1, always: true),
                 Choice(10, 3, "first", Sizes), Choice(13, 3, "second", Sizes), Flags(("OWN_MODEL", 0x40))),
            Form(0x10, "stop_effects", "ends the effects on the object"),
            Form(0x1B, "glide_to", "slides to the marker with this link; SF1 at the end, SF2 when blocked", Num(8, 8), Num(0, 5, null, 0.5m, "s"),
                 Flags(("WAIT", 0x20), ("LEVEL", 0x40), ("THROUGH", 0x80))),
            Form(0x1C, "put_at", "moves at once to the marker with this link", Num(4, 12), Flags(("IF_FREE", 1), ("FREE_NEARBY", 2), ("TURN", 4), ("LEVEL", 8))),
            Form(0x1D, "trigger_faces", "the trigger turns to the nearest of the objects", Num(0, 9), Num(11, 5, "time", 0.5m, "s")),
            Form(0x1E, "push_to", "a push toward the marker with this link (0: only wakes the object so that it falls)", Num(0, 8), Flags(("SPIN", 0x100), ("SPIN_FAST", 0x200), ("LEVEL", 0x400))),
            Form(0x20, "sound", "the object's own sound of a category (0 to 255, sfxcat.flx: Open, Idle, Use ...), once", Num(0, 8)),
            Form(0x26, "loop_sound", "the object's own sound of a category (0 to 255), again and again", Num(0, 8)),
            Form(0x32, "stop_sound", "ends the object's sound"),
            Form(0x22, "turn", "turns by degrees round the upright axis; SF1 at the end, SF2 when blocked", Turn()),
            Form(0x24, "tilt_x", "turns by degrees round its x axis; SF1 at the end, SF2 when blocked", Turn()),
            Form(0x25, "tilt_y", "turns by degrees round its y axis; SF1 at the end, SF2 when blocked", Turn()),
            Form(0x2B, "stop", "ends everything that moves or changes the object"),
            Form(0x2E, "slide", "moves along the axes, 40 units a second, one step (4 units) less than written; SF1 at the end, SF2 when blocked", Num(9, 7, null, 16, "u"), Flags(Steps)),
            Form(0x54, "slide_fast", "as slide, 160 units a second, 16 units less than written", Num(9, 7, null, 16, "u"), Flags(Steps)),
            Form(0x38, "float", "bobs and circles in its place for good", Num(0, 7, "circle", 0.2m, "u"), Num(8, 7, "height", 0.2m, "u"), Flags(("REVERSE", 0x80))),
            Form(0x39, "follow_path", "goes along the markers with this link, + 1, + 2 ... and round again", Num(0, 11), Num(11, 5, "slowness")),
            When(0xFFFF, 0, Form(0x30, "close_windows", "closes the object's windows")),
            Form(0x30, "use", "uses the object, or talks to it, with a number its usecode reads", Num(0, 16, min: 1)),
            Form(0x3C, "storm", "the storm moves to the object and changes by the difference between this strength (0 to 15) and what is felt at the camera; game seconds it takes", Num(12, 4), Num(0, 11, null, 1, "s"), Flags(("HALF_FOG", 0x800))),
            Form(0x3D, "special", "one of the game's built-in special functions", Choice(0, 16, null, Specials)),
            When(0x40, 0x40, Form(0x49, "stop_casting", "ends this spell of the object", Num(0, 6))),
            Form(0x49, "cast", "the object casts a spell at the marker with this link (none: at itself)", Num(0, 6), Num(7, 9, "marker")),
            When(0x40, 0x40, Form(0x59, "trigger_stops_casting", "ends this spell of the trigger", Num(0, 6))),
            Form(0x59, "trigger_casts", "the trigger casts a spell at the object", Num(0, 6)),
            Form(0x4A, "belongs_to_all_cells", "a large object counts in every part of the map it reaches into"),
            When(0x800, 0x800, Form(0x50, "heal", "gives an NPC hit points", Num(0, 8))),
            Form(0x50, "damage", "hurts the object", Num(0, 8),
                 Choice(12, 4, null, ("SLASH", 0), ("BLUNT", 1), ("THRUST", 2), ("ARROW", 3), ("FIRE", 6), ("COLD", 7), ("MAGIC", 8), ("LIGHTNING", 10)),
                 Flags(("NO_ATTACKER", 0x100), ("ARMOR_HELPS", 0x400))),
            When(0xFFFF, 0, Form(0x55, "fight_avatar", "the NPC attacks the Avatar")),
            When(0x8000, 0x8000, Form(0x55, "fight_type", "the NPC attacks the nearest one of a type", Num(0, 15))),
            Form(0x55, "fight_link", "the NPC attacks the nearest one with this link", Num(0, 15, min: 1)),
            When(0xFFFF, 0, Form(0x56, "face_avatar", "the NPC turns to the Avatar")),
            Form(0x56, "face_link", "the NPC turns to the nearest object with this link", Num(0, 16, min: 1)),
            Form(0x5D, "npc_state", "PEACEFUL: neither fights nor is attacked; INVULNERABLE: cannot be hurt; what is not named is taken back", Flags(("PEACEFUL", 1), ("INVULNERABLE", 2))),
        };

        // these are made when first asked for: they need the compiler's own tables, which are made from them
        /// <summary>The first word of statements that stand alone.</summary>
        public static string[] Statements => madeStatements ??= All.Where(f => f.Interpreted && !f.Test && !f.Name.Contains('.')).Select(f => f.Name).ToArray();
        static string[] madeStatements;
        public static string[] Actions => madeActions ??= All.Where(f => !f.Interpreted).Select(f => f.Name).ToArray();
        static string[] madeActions;
        /// <summary>What may follow "avatar.", without and with a test around it.</summary>
        public static string[] OfAvatar => madeOfAvatar ??= All.Where(f => f.Name.StartsWith("avatar.", StringComparison.Ordinal)).Select(f => f.Name.Substring(7)).ToArray();
        static string[] madeOfAvatar;

        /// <summary>The form of this name where it is used: alone, as each(...).name, or in a test.</summary>
        public static TriggerForm Find(string name, bool interpreted, bool test = false) =>
            All.FirstOrDefault(f => f.Name == name && f.Interpreted == interpreted && f.Test == test);

        public static IEnumerable<TriggerForm> Of(int command) => All.Where(f => f.Command == command);

        /// <summary>The arguments for this B, or null when B belongs to another form of the command.</summary>
        public string Arguments(int b)
        {
            if ((b & FixedMask) != FixedValue) return null;
            var parts = new List<string>();
            foreach (var f in Fields)
            {
                if (f.Kind == TriggerField.Kinds.Flags)
                {
                    var on = f.Names.Where(n => (b & n.Value) != 0).Select(n => n.Name).ToList();
                    if (on.Count > 0) parts.Add(string.Join(" | ", on));
                    else if (Fields.Length == 1 && !(Command >= 0x09 && Command <= 0x0C)) parts.Add("0");
                    continue;
                }
                int v = (b & f.Mask) >> f.Shift;
                if (v == 0 && f.Key != null && !f.Always) continue;
                string s;
                if (f.Kind == TriggerField.Kinds.Choice) s = f.Names.FirstOrDefault(n => n.Value == v).Name ?? v.ToString(CultureInfo.InvariantCulture);
                else if (f.Kind == TriggerField.Kinds.Signed)
                {
                    int sign = 1 << (f.Width - 1);
                    s = ((v & sign) != 0 ? "-" : "") + (v & (sign - 1)).ToString(CultureInfo.InvariantCulture);
                }
                else s = (v * f.Scale + f.Add).ToString("0.##", CultureInfo.InvariantCulture) + f.Unit;
                parts.Add(f.Key == null ? s : $"{f.Key}: {s}");
            }
            if ((b & Unused) != 0) parts.Add($"ignored: 0x{b & Unused:X}");
            return string.Join(", ", parts);
        }
    }
}
