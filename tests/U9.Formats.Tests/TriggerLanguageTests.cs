using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using Xunit;

namespace U9.Formats.Tests
{
    public class TriggerLanguageTests
    {
        [Fact]
        public void AClassLosesOnlyTheUsersName()
        {
            var shipped = new TriggerNames();
            shipped.SetClass(5, "Door"); shipped.SetClass(6, "Lever");
            var n = new TriggerNames();
            n.SetClass(5, "Door"); n.SetClass(6, "Lever");
            Assert.False(n.ResetClass(5, shipped));         // the shipped name stays
            Assert.False(n.ResetClass(7, shipped));         // nothing to take away

            n.SetClass(7, "Bell");
            Assert.True(n.ResetClass(7, shipped));
            Assert.Null(n.ClassName(7));
            Assert.False(n.TryClass("Bell", out _));

            n.SetClass(5, "Lever");                         // taken from class 6
            Assert.Null(n.ClassName(6));
            Assert.True(n.ResetClass(5, shipped));
            Assert.Equal(("Door", "Lever"), (n.ClassName(5), n.ClassName(6)));
            Assert.Empty(n.Lines(shipped));

            n.SetClass(5, "Gate"); n.SetClass(6, "Door");   // the shipped name is in use: as when the file is read again
            Assert.True(n.ResetClass(5, shipped));
            Assert.Equal((null, "Door"), (n.ClassName(5), n.ClassName(6)));
            Assert.True(n.TryClass("Door", out int c) && c == 6);
        }

        readonly ITestOutputHelper output;
        public TriggerLanguageTests(ITestOutputHelper o) { output = o; }

        static string NamesFile()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "names", "trigger-names.txt");
                if (File.Exists(f)) return f;
            }
            return null;
        }

        static TriggerNames Names(string root) =>
            TriggerNames.Build(TypeNames.Load(Path.Combine(root, "static", "TYPENAME.FLX")), TypeTable.Load(Path.Combine(root, "static", "TYPES.DAT")), NamesFile());

        [Fact]
        public void EveryShippedScriptPrintsAndCompilesBack()
        {
            string root = GameData.Require();
            var scripts = TriggerScripts.Load(Path.Combine(root, "static", "TRIGGERS.FLX"));
            var names = Names(root);
            Assert.Empty(names.Problems);
            var forms = new Dictionary<string, int>();
            var rawCmds = new Dictionary<int, int>();
            var failures = new List<string>();
            int count = 0;
            for (int slot = 1; slot < scripts.Count; slot++)
            {
                if (!scripts.IsUsed(slot)) continue;
                count++;
                var ops = scripts[slot];
                var lines = TriggerPrinter.Lines(ops, names, slot);
                foreach (var l in lines) forms[l.Form] = forms.GetValueOrDefault(l.Form) + 1;
                foreach (var (l, op) in lines.Zip(ops))
                    if (l.Form != "named") rawCmds[op.Command] = rawCmds.GetValueOrDefault(op.Command) + 1;
                string text = string.Join("\n", lines.Select(l => l.Text));
                var r = TriggerCompiler.Compile(text, names, slot);
                if (!r.Ok || !r.Ops.SequenceEqual(ops))
                    failures.Add($"script {slot}:\n{text}\n{string.Join("\n", r.Diagnostics)}\n" +
                                 (r.Ok ? $"got {string.Join(" ", r.Ops)}\nwas {string.Join(" ", ops)}" : ""));
            }
            output.WriteLine($"{count} scripts; forms: {string.Join(", ", forms.Select(k => $"{k.Key} {k.Value}"))}");
            output.WriteLine("commands not in a named form: " + string.Join(", ", rawCmds.OrderByDescending(k => k.Value).Select(k => $"0x{k.Key:X2} {k.Value}")));
            foreach (var f in failures.Take(5)) output.WriteLine(f);
            Assert.True(failures.Count == 0, $"{failures.Count} scripts do not round-trip; first:\n{failures.FirstOrDefault()}");
        }

        static TriggerCompileResult C(string text) => TriggerCompiler.Compile(text, new TriggerNames());

        [Fact]
        public void SemicolonsAndNewlinesBothEndStatements()
        {
            var a = C("range = 10\nlink = 5\n");
            var b = C("range = 10; link = 5;");
            Assert.True(a.Ok && b.Ok);
            Assert.Equal(a.Ops, b.Ops);
            Assert.Equal(3, a.Ops.Length);
        }

        [Fact]
        public void TestsEncodeTheirLabelAndComparison()
        {
            var r = C("if (any(class == 1111, link).variable > 3) goto done\neach(class == 1111, link).variable += 1\nend\ndone:\n");
            Assert.True(r.Ok, string.Join("\n", r.Diagnostics));
            // label 1 in bits 1-3, 3 in bits 4-11, '>' leaves bit 0 clear
            Assert.Equal(new TriggerOp(0x101A, 1111, (3 << 4) | (1 << 1)), r.Ops[0]);
            Assert.Equal(new TriggerOp(0x1016, 0, 1), r.Ops[3]);
            Assert.Equal("done", r.LabelNames[1]);
        }

        [Fact]
        public void ErrorsPointAtTheirPlace()
        {
            var r = C("range = 10\nif (any(class == 1111, link).variable == 3) end\n");
            Assert.False(r.Ok);
            var d = Assert.Single(r.Diagnostics, x => !x.Warning);
            Assert.Equal(2, d.Line);
            Assert.Contains("< or >", d.Message);
        }

        /// <summary>Whatever is typed, the live check of the script editor reports it: it runs on a timer, where an exception would end the program.</summary>
        [Theory]
        [InlineData("nop(0x)")]
        [InlineData("nop(0x11112222333344445)")]
        [InlineData("nop(0xFFFFFFFFFFFFFFFF)")]
        [InlineData("goto L99999999999")]
        [InlineData("goto L70000")]
        [InlineData("L99999999999:")]
        [InlineData("L\u0663:")]
        [InlineData("goto L\u0663")]
        [InlineData("if (clock > 99999999999:00) end")]
        [InlineData("if (clock > 35791395:00) end")]
        [InlineData("if (clock > 10:99999999999) end")]
        [InlineData("nop(1.2.3)")]
        [InlineData("Done:")]
        [InlineData("in\u00EDcio:")]
        public void NumbersAndLabelsThatCannotBeAreErrorsNotExceptions(string text)
        {
            var r = TriggerCompiler.Compile(text, new TriggerNames(), 7);
            Assert.False(r.Ok);
            Assert.Equal(1, r.Diagnostics.First(d => !d.Warning).Line);
        }

        /// <summary>Every label name the compiler takes can be stored: Apply does so after the script is in place.</summary>
        [Fact]
        public void EveryLabelTheCompilerTakesHasANameThatCanBeStored()
        {
            var names = new TriggerNames();
            var r = TriggerCompiler.Compile("done:\n_x9 #3:\nL5:\ngoto done", names, 7);
            Assert.True(r.Ok, string.Join("; ", r.Diagnostics));
            foreach (var kv in r.LabelNames) names.SetLabel(7, kv.Key, kv.Value);
            Assert.Equal(new[] { "_x9", "done" }, r.LabelNames.Values.OrderBy(v => v, StringComparer.Ordinal));
        }

        /// <summary>Cuts and garbles of shipped scripts: errors, never exceptions.</summary>
        [Fact]
        public void NoTextMakesTheCompilerThrow()
        {
            var names = new TriggerNames();
            var pieces = new[] { "if", "(", ")", "clock", ">", "0x", "0xG", "9999999999999", ":", "#", "L1", "L", "goto", "done", "link", "+", "-", "1.5", ".", "..", "3m", "12:", ":30", "25:99", "class", "==", "global", "[", "]", "any", "rgb", ",", "end", "nop", "op_11", "op_ZZ", "\"", "\u00ED", ";", "\n", "variable", "count", "tint", "!=", "//" };
            var rnd = new Random(11);
            for (int i = 0; i < 40000; i++)
            {
                string text = string.Join(rnd.Next(3) == 0 ? "" : " ", Enumerable.Range(0, rnd.Next(1, 14)).Select(_ => pieces[rnd.Next(pieces.Length)]));
                try { TriggerCompiler.Compile(text, names, 7); }
                catch (Exception ex) { Assert.Fail($"{ex.GetType().Name} on: {text}"); }
            }
        }

        [Theory]
        [InlineData("movie(12)", "movie(13)")]
        [InlineData("avatar.wear_armor(11)", "avatar.wear_armor(12)")]
        [InlineData("each(class == 5, link).conceal(sound: 8)", "each(class == 5, link).conceal(sound: 9)")]
        [InlineData("avatar.attribute[7] = 3", "avatar.attribute[8] = 3")]
        [InlineData("avatar.attribute[7] += 1", "avatar.attribute[7] = 4")]
        public void NumbersPastTheGamesTablesAreRefused(string good, string bad)
        {
            Assert.DoesNotContain(C(good).Diagnostics, d => !d.Warning);
            Assert.Contains(C(bad).Diagnostics, d => !d.Warning);
        }

        [Fact]
        public void TestsCannotReachLabelsAboveSeven()
        {
            var r = C("if (clock < 6:00) goto L9\nL9:\n");
            Assert.Contains(r.Diagnostics, d => !d.Warning && d.Message.Contains("1 to 7"));
        }

        [Fact]
        public void AMapTheGameLacksIsWarnedAbout()
        {
            var names = new TriggerNames { HasMap = n => n == 9 };
            Assert.DoesNotContain(TriggerCompiler.Compile("change_map(9)", names).Diagnostics, d => d.Message.Contains("there is no map"));
            Assert.DoesNotContain(TriggerCompiler.Compile("change_map(0)", names).Diagnostics, d => d.Message.Contains("there is no map"));
            var bad = TriggerCompiler.Compile("change_map(77)", names);
            Assert.True(bad.Ok);
            Assert.Contains(bad.Diagnostics, d => d.Warning && d.Message.Contains("there is no map 77"));
        }

        [Theory]
        [InlineData("cast(0)", "can crash it", false)]
        [InlineData("cast(48)", "can crash it", false)]
        [InlineData("trigger_casts(63)", "can crash it", false)]
        [InlineData("cast(44)", "does nothing", true)]
        [InlineData("cast(23)", "crosshair", true)]
        [InlineData("trigger_casts(11)", "needs a body", true)]
        [InlineData("cast(11)", null, true)]
        [InlineData("trigger_casts(47)", null, true)]
        [InlineData("stop_casting(0)", null, true)]
        [InlineData("trigger_stops_casting(63)", null, true)]
        public void SpellsOutsideTheGamesTableAreRefused(string call, string says, bool ok)
        {
            var r = C($"each(class == 640, link).{call}");
            Assert.Equal(ok, r.Ok);
            if (says == null) Assert.Empty(r.Diagnostics);
            else Assert.Contains(says, Assert.Single(r.Diagnostics).Message);
        }

        [Fact]
        public void AnyClassNeedsALink()
        {
            Assert.False(C("each(class == any).activate(1)").Ok);
            Assert.True(C("each(class == any, link - 2).activate(1)").Ok);
        }

        [Fact]
        public void CameraMovesPrintWithTheirParts()
        {
            var op = new TriggerOp(0x1001, 2218, 0x8000 | 0x0800 | 0x2000 | 4);
            var line = TriggerPrinter.Statement(op, new TriggerNames());
            Assert.Equal("each(class == 2218, link).move(2s, GLIDE | THEN_SCRIPT1 | STRAIGHT)", line.Text);
        }

        [Fact]
        public void IgnoredFieldsKeepTheirValues()
        {
            var op = new TriggerOp(0x1111, 1134, 21);      // link = 21, with A and a link offset the game ignores
            var line = TriggerPrinter.Statement(op, new TriggerNames());
            Assert.Equal("link = 21 [A=1134, L=+1]", line.Text);
            Assert.Equal(op, C(line.Text).Ops[0]);
        }
    }
}
