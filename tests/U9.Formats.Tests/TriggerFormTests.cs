using System;
using System.Linq;
using System.Threading.Tasks;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using Xunit;

namespace U9.Formats.Tests
{
    /// <summary>The commands written as calls (TriggerForms.cs): the bits each argument stands for.</summary>
    public class TriggerFormTests
    {
        const string Each = "each(class == 640, link + 1).";

        [Fact]
        public void EveryWordOfferedHasAMeaning()
        {
            Assert.Empty(TriggerCompiler.Actions.Where(w => TriggerMeanings.OfAction(w) == null));
            Assert.Empty(TriggerCompiler.Tests.Where(w => TriggerMeanings.OfTest(w) == null));
            string[] starters = { "if", "goto", "end", "each", "link", "range", "square_range", "options", "pick", "change_map", "movie", "global", "clock", "npc", "avatar", "once", "nop", "use_trigger", "raw" };
            Assert.Empty(starters.Concat(TriggerForm.Statements).Where(w => TriggerMeanings.OfStatement(w) == null));
        }

        static TriggerCompileResult C(string text) => TriggerCompiler.Compile(text, new TriggerNames());

        [Theory]
        [InlineData("conceal()", 0x09, 0)]
        [InlineData("conceal(FADE_2S, sound: 7)", 0x09, 0x72)]
        [InlineData("destroy(FADE_2S)", 0x0B, 2)]
        [InlineData("reveal(FADE_2S | SIZE_2S | ANYWAY)", 0x0A, 0x400A)]
        [InlineData("create_copy(WAIT)", 0x0C, 0x8000)]
        [InlineData("effect(21, style: 4, first: SIZE_20, second: SIZE_40)", 0x0F, 0x6994)]
        [InlineData("glide_to(7, 2.5s, WAIT | THROUGH)", 0x1B, 0x7A5)]
        [InlineData("put_at(1168, LEVEL)", 0x1C, 0x4908)]
        [InlineData("trigger_faces(180, time: 1s)", 0x1D, 0x10B4)]
        [InlineData("push_to(14, SPIN_FAST)", 0x1E, 0x20E)]
        [InlineData("sound(51)", 0x20, 51)]
        [InlineData("loop_sound(52)", 0x26, 52)]
        [InlineData("stop_sound()", 0x32, 0)]
        [InlineData("turn(90, time: 7.5s)", 0x22, 0x785A)]
        [InlineData("tilt_x(-90, time: 8s)", 0x24, 0x825A)]
        [InlineData("tilt_y(45, ABSOLUTE)", 0x25, 0x42D)]
        [InlineData("stop()", 0x2B, 0)]
        [InlineData("slide(160u, Z_PLUS | THROUGH)", 0x2E, 0x1450)]
        [InlineData("slide_fast(288u, Z_MINUS | THROUGH | DOUBLE)", 0x54, 0x2560)]
        [InlineData("float(circle: 1.6u, height: 2u)", 0x38, 0xA08)]
        [InlineData("follow_path(107, slowness: 13)", 0x39, 0x686B)]
        [InlineData("close_windows()", 0x30, 0)]
        [InlineData("use(100)", 0x30, 100)]
        [InlineData("storm(15, 8s, HALF_FOG)", 0x3C, 0xF808)]
        [InlineData("cast(8, marker: 21)", 0x49, 0xA88)]
        [InlineData("stop_casting(8)", 0x49, 0x48)]
        [InlineData("trigger_casts(26)", 0x59, 26)]
        [InlineData("belongs_to_all_cells()", 0x4A, 0)]
        [InlineData("damage(255, FIRE)", 0x50, 0x60FF)]
        [InlineData("damage(5, MAGIC, NO_ATTACKER | ARMOR_HELPS)", 0x50, 0x8505)]
        [InlineData("heal(20)", 0x50, 0x814)]
        [InlineData("fight_avatar()", 0x55, 0)]
        [InlineData("fight_link(13)", 0x55, 13)]
        [InlineData("fight_type(27)", 0x55, 0x801B)]
        [InlineData("face_avatar()", 0x56, 0)]
        [InlineData("face_link(153)", 0x56, 153)]
        [InlineData("npc_state(0)", 0x5D, 0)]
        [InlineData("npc_state(PEACEFUL | INVULNERABLE)", 0x5D, 3)]
        [InlineData("model = 1239", 0x05, 1239)]
        public void ActionsStandForTheirBits(string text, int command, int b)
        {
            var op = new TriggerOp((ushort)(0x1100 | command), 640, (ushort)b);
            var r = C(Each + text);
            Assert.True(r.Ok, string.Join("; ", r.Diagnostics));
            Assert.Equal(op, r.Ops[0]);
            Assert.Equal(Each + text, TriggerPrinter.Statement(op, null).Text);
        }

        [Theory]
        [InlineData("sound(223, channel: 1)", 0x33, 0x20DF)]
        [InlineData("loop_sound(84, channel: 2)", 0x4C, 0x4054)]
        [InlineData("stop_sound(1)", 0x4D, 0x2000)]
        [InlineData("music(2, fade: 2s)", 0x35, 0x1402)]
        [InlineData("stop_music(fade: 2s)", 0x36, 20)]
        [InlineData("npcs_to_combat()", 0x34, 0)]
        [InlineData("npcs_to_combat(ignored: 0x1)", 0x34, 1)]
        [InlineData("avatar.wear_armor(6)", 0x3E, 6)]
        [InlineData("camera_keeps(NPCS_ACTIVE | OBJECTS_SHOWN)", 0x5C, 3)]
        [InlineData("avatar.controls(OFF)", 0x5E, 0)]
        [InlineData("avatar.water_breathing(ON)", 0x60, 0)]
        [InlineData("screen_black()", 0x63, 0)]
        [InlineData("screen_clear()", 0x63, 0x80)]
        [InlineData("fade_out(3ms, 5ms)", 0x63, 0x503)]
        [InlineData("fade_in(20ms, 10ms)", 0x63, 0xA94)]
        [InlineData("avatar.mana = 5", 0x52, 5)]
        [InlineData("avatar.max_mana += 1", 0x52, 0x1001)]
        [InlineData("avatar.max_mana -= 10", 0x52, 0x200A)]
        [InlineData("if (avatar.has_panel(BACKPACK)) goto L1", 0x58, 0x2010)]
        [InlineData("if (small_install()) goto L1", 0x64, 0x2000)]
        public void StatementsStandForTheirBits(string text, int command, int b)
        {
            var op = new TriggerOp((ushort)(0x1000 | command), 0, (ushort)b);
            var r = C(text);
            Assert.True(r.Ok, string.Join("; ", r.Diagnostics));
            Assert.Equal(op, r.Ops[0]);
            Assert.Equal(text, TriggerPrinter.Statement(op, null).Text);
        }

        [Fact]
        public void AMissileAndAMapChangeNameTheirParts()
        {
            var missile = new TriggerOp(0x112A, 1134, 0x2600);
            Assert.Equal("fire_missile(FIREBALL, aim: AVATAR, class == 1134, link + 1)", TriggerPrinter.Statement(missile, null).Text);
            Assert.Equal(missile, C("fire_missile(FIREBALL, aim: AVATAR, class == 1134, link + 1)").Ops[0]);
            var map = new TriggerOp(0x101F, 0, 0x8109);
            Assert.Equal("change_map(9, link, flags: TELEPORT | KEEP_OFFSET)", TriggerPrinter.Statement(map, null).Text);
            Assert.Equal(map, C("change_map(9, link, flags: 0x81)").Ops[0]);        // numbers, as before
        }

        /// <summary>Whatever stands in B: the text gives the same op back. Bits the game does not read are kept as "ignored:".</summary>
        [Fact]
        public void EveryValueComesBack()
        {
            var commands = TriggerForm.All.Select(f => f.Command).Append(0x05).Append(0x52).Append(0x1F).Distinct().ToArray();
            Parallel.ForEach(commands, c =>
            {
                for (int b = c % 13; b < 0x10000; b += 13)
                {
                    var op = new TriggerOp((ushort)(0x1000 | c), 640, (ushort)b);
                    var line = TriggerPrinter.Statement(op, null);
                    var r = C(line.Text);
                    Assert.True(r.Ok && r.Ops[0].Equals(op), $"{c:X2} {b:X4}: {line.Text}");
                }
            });
        }

        [Fact]
        public void NoFormHidesAnother()
        {
            foreach (var g in TriggerForm.All.GroupBy(f => (f.Name, f.Interpreted, f.Test))) Assert.Single(g);
            foreach (var f in TriggerForm.All)
            {
                int seen = f.FixedMask;
                foreach (var x in f.Fields) { Assert.Equal(0, seen & x.Mask); seen |= x.Mask; }
                Assert.False(string.IsNullOrEmpty(f.Meaning));
            }
        }

        [Theory]
        [InlineData("glide_to(7)", "needs 2")]
        [InlineData("glide_to(7, 2)", "write the unit")]
        [InlineData("glide_to(7, 2.3s)", "steps of 0.5s")]
        [InlineData("glide_to(7, 20s)", "0 to 15.5s")]
        [InlineData("glide_to(300, 2s)", "0 to 255")]
        [InlineData("slide(100u, Z_PLUS)", "steps of 16u")]
        [InlineData("conceal(FADE_3S)", "unknown constant")]
        [InlineData("conceal(sound: 3, sound: 4)", "no 'sound:'")]
        [InlineData("conceal(ignored: 2)", "mean something")]
        [InlineData("stop(1)", "nothing more")]
        [InlineData("sound(3,)", "nothing more")]
        [InlineData("damage(5, WATER)", "unknown constant")]
        [InlineData("wear_armor(5)", "unknown action")]
        [InlineData("sound(300)", "0 to 255")]
        [InlineData("use(0)", "1 to")]
        [InlineData("fight_link(0)", "1 to")]
        [InlineData("face_link(0)", "1 to")]
        [InlineData("turn(90, time: 2s, ABSOLUTE)", "without a time")]
        public void MistakesAreNamed(string text, string says)
        {
            var r = C(Each + text);
            Assert.False(r.Ok);
            Assert.Contains(says, r.Diagnostics.First(d => !d.Warning).Message);
        }

        [Theory]
        [InlineData("pick(3, class == any)", false, "reaches nothing")]
        [InlineData("fire_missile(ARROW, aim: NEAREST, class == any)", false, "needs a class")]
        [InlineData("if (avatar.quantity(class == any) > 0) end", false, "a class is needed")]
        [InlineData("pick(3, class == 640)\nhere:\neach(class == 640).stop()", true, "uses up")]
        [InlineData("avatar.mana -= 5", true, "filled up")]
        [InlineData("if (avatar.mana < 5) end\navatar.mana -= 5", true, null)]
        [InlineData("once\nchange_map(9)", true, "no effect")]
        [InlineData("change_map(9, flags: KEEP_OFFSET)", true, "crashes")]
        [InlineData("each(class == 640, link + 1).turn(90)\neach(class == 640, link + 2).stop()", true, "script's link")]
        [InlineData("each(class == 640, link + 1).turn(90, time: 1s)\neach(class == 640, link + 2).stop()", true, null)]
        [InlineData("each(class == 640, link + 1).turn(90)\nlink = 5\neach(class == 640, link + 2).stop()", true, null)]
        [InlineData("each(class == 640, link).turn(90)\neach(class == 640, link).turn(90)", true, null)]
        [InlineData("each(class == 640).special(21)\neach(class == 640).stop()", true, null)]
        public void WhatTheGameDoesOtherwiseIsTold(string text, bool ok, string says)
        {
            var r = C(text);
            Assert.Equal(ok, r.Ok);
            if (says == null) Assert.Empty(r.Diagnostics);
            else Assert.Contains(r.Diagnostics, d => d.Warning == ok && d.Message.Contains(says));
        }

        /// <summary>The new words are not reserved: a script that has a label of such a name still compiles.</summary>
        [Fact]
        public void LabelsMayHaveTheNamesOfCommands()
        {
            var r = C("goto sound\nsound:\nsound(3)");
            Assert.True(r.Ok, string.Join("; ", r.Diagnostics));
            Assert.Equal(4, r.Ops.Length);
        }
    }
}
