using System.Collections.Generic;

namespace U9.Formats.Triggers.Language
{
    /// <summary>What the words of the trigger language that are not in TriggerForm do, one line each, for the completion list.</summary>
    public static class TriggerMeanings
    {
        /// <summary>The meaning of an action or a property after each(...). ; null when there is none.</summary>
        /// <summary>What to know before using a constant; null for nothing special.</summary>
        public static string OfConstant(string name) => name switch
        {
            "DELETE_INVENTORY" => "deletes what the Avatar carries: cannot be undone",
            "END_GAME" => "opens the journal and takes all health: the Avatar dies",
            "END_SCRIPTS" => "ends this script and those that called it, while the Avatar or Raven talks",
            _ => null,
        };

        public static string OfAction(string word) => TriggerForm.Find(word, false)?.Meaning ?? Actions.GetValueOrDefault(word);

        /// <summary>The meaning of a property after any(...). in a test.</summary>
        public static string OfTest(string word) => Tests.GetValueOrDefault(word);

        /// <summary>The meaning of a word that starts a statement.</summary>
        public static string OfStatement(string word) =>
            (TriggerForm.Find(word, true) ?? TriggerForm.Find(word, true, true))?.Meaning ?? Statements.GetValueOrDefault(word);

        static readonly Dictionary<string, string> Actions = new()
        {
            ["activate"] = "activates the objects, with a number their usecode reads",
            ["move"] = "camera points: the camera moves here, in so many seconds",
            ["run_script"] = "runs the objects' script OO1, OO2, SF1 or SF2",
            ["link"] = "the objects' link: =, += or -=",
            ["type"] = "the objects become another type",
            ["model"] = "the objects get another model",
            ["variable"] = "the objects' Variable property: = or +=, or = random(n)",
            ["translucency"] = "0 to 255: =, += or -=",
            ["scale"] = "the size on all axes, 1.0 as shipped: = or +=",
            ["scale_x"] = "the size along x",
            ["scale_y"] = "the size along y",
            ["scale_z"] = "the size along z",
            ["scale_xy"] = "the size along x and y",
            ["scale_xz"] = "the size along x and z",
            ["scale_yz"] = "the size along y and z",
            ["hit_points"] = "the objects' hit points, 0 to 4095",
            ["quantity"] = "how many of it there are, 0 to 4095",
            ["owner"] = "the objects' Owner property, 0 to 4095",
            ["hint_level"] = "the objects' Hint level property, 0 to 4095",
            ["tint"] = "the objects' colour: = rgb(31, 0, 0)",
            ["fade_tint"] = "a tenth of the way to this colour, each time the script runs",
            ["set_flags"] = "sets object flags, by name or number",
            ["clear_flags"] = "clears object flags, by name or number",
            ["toggle_flags"] = "flips object flags, by name or number",
            ["activity"] = "NPCs: what they do, and with what",
        };

        static readonly Dictionary<string, string> Tests = new()
        {
            ["variable"] = "the Variable property: < or >, 0 to 255",
            ["translucency"] = "< or >, 0 to 255",
            ["hit_points"] = "< or >, 0 to 4095",
            ["scale_x"] = "the size along x: < or >",
            ["scale_y"] = "the size along y: < or >",
            ["scale_z"] = "the size along z: < or >",
            ["tint"] = "only != rgb(...), and only with goto label 1 or end",
            ["has_any_flags"] = "one of the objects has at least one of these flags",
            ["has_all_flags"] = "one of the objects has all of these flags",
        };

        static readonly Dictionary<string, string> Statements = new()
        {
            ["if"] = "if (test) goto label, or end",
            ["goto"] = "continues at a label",
            ["end"] = "the script ends here",
            ["each"] = "each(selection).action: does it to every matching object",
            ["link"] = "the script's link: =, += or -=",
            ["range"] = "how far round the trigger to look, in points (1280u: in object units)",
            ["square_range"] = "the same as range",
            ["options"] = "which objects are reached: the trigger itself, those not live, those normally skipped",
            ["pick"] = "takes up to so many matches, at random; the next statement works on them",
            ["change_map"] = "goes to a map, at the marker with this link; the script ends there if the marker exists",
            ["movie"] = "plays a movie; SF1 runs when it ends, SF2 if it was cut short",
            ["global"] = "global[NAME] = n: one of the game's globals, 0 to 127",
            ["clock"] = "the time of day: = 6:00 or += 1:30",
            ["npc"] = "npc[n].schedule: what an NPC does through the day",
            ["avatar"] = "the Avatar: mana (taking more than there is fills it), attributes, armour, breathing, controls",
            ["once"] = "never again after this run: the trigger's link becomes 0",
            ["nop"] = "nothing",
            ["use_trigger"] = "Hawkwind's voice speaks from the trigger: his conversation in state n (0 ends it)",
            ["raw"] = "six bytes as they are",
        };
    }
}
