using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>
    /// docs/MANUAL.md and the manual window (Help > Manual, F1): the manual is built into the editor, the sections the windows
    /// open exist in it, and no link of it or of the README leads nowhere. The editor itself has no test project, so this
    /// reads its sources.
    /// </summary>
    public class ManualTests
    {
        static readonly string Repo = FindRepo();
        static readonly string App = Path.Combine(Repo, "src", "U9Editor.App");

        static string FindRepo()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "U9Editor.sln"))) return d.FullName;
            throw new DirectoryNotFoundException("The repository was not found above " + AppContext.BaseDirectory);
        }

        /// <summary>The Markdown without its code blocks.</summary>
        static string Prose(string file) => Regex.Replace(File.ReadAllText(file).Replace("\r\n", "\n"), "^```.*?^```", "", RegexOptions.Singleline | RegexOptions.Multiline);

        static List<string> Headings(string file, int from = 1) =>
            Regex.Matches(Prose(file), "^(#+) +(.+)$", RegexOptions.Multiline).Where(m => m.Groups[1].Length >= from).Select(m => m.Groups[2].Value.Trim()).ToList();

        static string Anchor(string title) => Regex.Replace(title.ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

        static readonly string Manual = Path.Combine(Repo, "docs", "MANUAL.md");

        [Fact]
        public void TheManualIsBuiltIntoTheEditor()
        {
            string project = File.ReadAllText(Path.Combine(App, "U9Editor.App.csproj"));
            var m = Regex.Match(project, "<EmbeddedResource Include=\"([^\"]+)\" LogicalName=\"([^\"]+)\"");
            Assert.True(m.Success, "U9Editor.App.csproj embeds nothing");
            Assert.Equal(Manual, Path.GetFullPath(Path.Combine(App, m.Groups[1].Value)));
            Assert.Contains($"GetManifestResourceStream(\"{m.Groups[2].Value}\")", File.ReadAllText(Path.Combine(App, "ManualWindow.cs")));
        }

        [Fact]
        public void TheSectionsTheWindowsOpenAreInTheManual()
        {
            var sections = Headings(Manual, 2);
            Assert.Equal(sections.Count, sections.Distinct().Count());
            var asked = Directory.EnumerateFiles(App, "*.cs").SelectMany(f =>
                Regex.Matches(File.ReadAllText(f), "ManualWindow\\.(?:Attach|ShowAt)\\(\\w+, \"([^\"]+)\"\\)").Select(m => m.Groups[1].Value)).ToList();
            Assert.True(asked.Count >= 3, "the tool windows ask for no section");
            var titles = Regex.Matches(File.ReadAllText(Path.Combine(App, "ManualWindow.cs")), "\\{ \"([^\"]+)\", \"([^\"]+)\" \\}")
                .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
            foreach (string s in asked.Concat(titles.Values)) Assert.Contains(s, sections);

            var headers = Regex.Matches(File.ReadAllText(Path.Combine(App, "MainWindow.axaml")), "<local:Section [^>]*?Title=\"([^\"]+)\"").Select(m => m.Groups[1].Value);
            Assert.Equal(headers.Order(), titles.Keys.Order());
        }

        /// <summary>Alt and a letter picks from the main window's menus only while no two entries of one menu share it.</summary>
        [Fact]
        public void NoMenuUsesALetterTwice()
        {
            var menus = XDocument.Load(Path.Combine(App, "MainWindow.axaml")).Descendants().Where(e => e.Name.LocalName is "Menu" or "MenuItem" && e.HasElements).ToList();
            Assert.True(menus.Count > 8);
            foreach (var m in menus)
            {
                var letters = m.Elements().Select(e => (string)e.Attribute("Header")).Where(h => h != null)
                    .Select(h => { int i = h.IndexOf('_'); Assert.True(i >= 0, $"\"{h}\" has no letter"); return char.ToLowerInvariant(h[i + 1]); }).ToList();
                Assert.True(letters.Count == letters.Distinct().Count(), $"{(string)m.Attribute("Header") ?? "the menu bar"}: {string.Concat(letters.Order())}");
            }
        }

        [Theory]
        [InlineData("README.md")]
        [InlineData("docs/MANUAL.md")]
        public void EveryLinkLeadsSomewhere(string name)
        {
            string file = Path.Combine(Repo, name);
            var links = Regex.Matches(Prose(file), @"\]\(([^)\s]+)\)").Select(m => m.Groups[1].Value).Where(l => !l.Contains("://")).ToList();
            Assert.NotEmpty(links);
            foreach (string link in links)
            {
                var parts = link.Split('#');
                string to = parts[0].Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), parts[0]));
                Assert.True(File.Exists(to) || Directory.Exists(to), $"{name}: {link}: no such file");
                if (parts.Length > 1) Assert.True(Headings(to).Any(h => Anchor(h) == parts[1]), $"{name}: {link}: no such heading");
            }
        }
    }
}
