using System;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    public class TypeCatalogTests
    {
        static readonly GameFolder game = GameFolder.FindNear(AppContext.BaseDirectory);
        static string File(string name) => Directory.EnumerateFiles(game.StaticFolder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First();
        static SearchData Data() => new(TypeNames.Load(File("typename.flx")), TypeTable.Load(File("types.dat")), TriggerScripts.Load(File("triggers.flx")));

        [Fact]
        public void TypesFallIntoTheirKinds()
        {
            var d = Data();
            TypeCategory Of(int t) => TypeCatalog.Of(t, d.Names[t], d.Types[t]);
            Assert.Equal(TypeCategory.People, Of(1));             // Lord British
            Assert.Equal(TypeCategory.Weapons, Of(1042));         // broadsword
            Assert.Equal(TypeCategory.Armour, Of(4616));          // plate helm
            Assert.Equal(TypeCategory.Containers, Of(1221));      // chest
            Assert.Equal(TypeCategory.Doors, Of(3645));           // a door without a name: its behaviour class tells
            Assert.Equal(TypeCategory.Switches, Of(1022));        // lever
            Assert.Equal(TypeCategory.Food, Of(743));             // apple
            Assert.Equal(TypeCategory.Reading, Of(826));          // book
            Assert.Equal(TypeCategory.Magic, Of(836));            // orange potion
            Assert.Equal(TypeCategory.Helpers, Of(1134));
            Assert.Equal(TypeCategory.Named, Of(3310));           // a broken barrel holds nothing
            Assert.Equal("marker", TypeCatalog.HelperName(1134));
            // every kind is listed once
            Assert.Equal(Enum.GetValues<TypeCategory>().OrderBy(c => c), TypeCatalog.Categories.Select(c => c.Category).OrderBy(c => c));
        }

        static ObjectMap Load(int map) => ObjectMap.Load(Path.Combine(game.Root, "runtime", "nonfixed." + map), ObjectFileKind.Nonfixed);

        [Fact]
        public void QueriesLookAtWhatObjectsCarry()
        {
            var d = Data();
            var nf = Load(9);
            var all = nf.Objects;
            int Count(string text, Func<MapObject, bool> expected)
            {
                var q = ObjectQuery.Parse(text);
                Assert.Null(q.Error);
                var hits = all.Where(o => q.Matches(o, -1, d.Names[o.Type], d)).ToHashSet();
                Assert.Equal(all.Where(expected).ToHashSet(), hits);
                return hits.Count;
            }
            bool Has(MapObject o, int id, Func<ObjectProperty, bool> f = null) => nf.PropertiesOf(o).Any(p => p.Id == id && (f == null || f(p)));
            Assert.True(Count("prop:quantity", o => Has(o, 0x11)) > 0);
            Assert.True(Count("prop:quantity>5", o => Has(o, 0x11, p => p.A > 5)) > 0);
            Assert.True(Count("prop:\"book number\"=12", o => Has(o, 0x4D, p => p.A == 12 || p.B == 12)) >= 0);
            Assert.Equal(Count("prop:0x4d", o => Has(o, 0x4D)), Count("prop:\"book number\"", o => Has(o, 0x4D)));
            Assert.True(Count("holds:gold", o => ObjectQuery.AllInside(o).Any(c => (d.Names[c.Type] ?? "").Contains("gold", StringComparison.OrdinalIgnoreCase))) > 0);
            Assert.True(Count("model:566", o => ObjectQuery.ModelOf(o, d.Types) == 566) > 100);        // markers
            int slot = all.SelectMany(Cutscenes.ScriptSlots).First(s => s > 0);
            Assert.True(Count("script:" + slot, o => Cutscenes.ScriptSlots(o).Contains(slot)) > 0);
            Assert.True(Count("command:1f", o => Cutscenes.ScriptSlots(o).Any(s => s > 0 && d.Scripts[s].Any(x => x.Command == 0x1F))) > 5);      // change map
        }

        [Fact]
        public void AQueryThatIsWrittenWrongSaysSoAndFindsNothing()
        {
            foreach (string bad in new[] { "prop:nosuchthing", "model:x", "script:", "holds:", "prop:quantity>lots", "command:zz" })
            {
                var q = ObjectQuery.Parse(bad);
                Assert.NotNull(q.Error);
                Assert.True(q.IsEmpty);
            }
            // a colon in a name is not a term
            Assert.True(ObjectQuery.Parse("scroll: light").Matches(1, ObjectFileKind.Nonfixed, 5342, 0, "Scroll: Light"));
        }

        [Fact]
        public void WhatIsNearComesNearestFirst()
        {
            var nf = Load(9);
            var space = new MapSpace(1024, 1024);
            var objects = SceneObjects.Build(null, nf, space, null);
            var one = objects.All.First(o => o.Source.Type == 5525 || o.Source.Type == 3183);
            float x = one.Source.MapX / 128f, row = one.Source.MapY / 128f;
            var near = ObjectSearch.Near(objects, ObjectQuery.Parse(""), x, row, 12);
            Assert.Equal(0, near[0].Distance);
            Assert.Contains(near, n => n.Object == one);
            Assert.Equal(near.Select(n => n.Distance).OrderBy(v => v), near.Select(n => n.Distance));
            Assert.All(near, n => Assert.InRange(n.Distance, 0, 12));
            int within = nf.Objects.Count(o => MathF.Sqrt(MathF.Pow(o.MapX / 128f - x, 2) + MathF.Pow(o.MapY / 128f - row, 2)) <= 12);
            Assert.Equal(within, near.Count);
            Assert.All(ObjectSearch.Near(objects, ObjectQuery.Parse("1134"), x, row, 60), n => Assert.Equal(1134, n.Object.Source.Type));
        }

        [Fact]
        public void TheUsesOfATypeAreCountedOnEveryMap()
        {
            var d = Data();
            var search = new ObjectSearch(game.Root, d);
            var maps = game.Maps();
            var uses = search.UsesOf(3803, maps, null);           // monster generators
            Assert.Contains(uses.Maps, m => m.Map == 9 && m.Nonfixed == Load(9).Objects.Count(o => o.Type == 3803));
            Assert.Contains(uses.Properties.Take(4), p => p.Id == 0x80);
            var coins = search.UsesOf(1519, maps, null);
            Assert.True(coins.Inside > 0);
            Assert.Equal(PropertyNames.Quantity, coins.Properties[0].Id);
            var gate = search.UsesOf(1033, maps, null);
            Assert.NotEmpty(gate.Scripts);
            Assert.All(gate.Scripts, s => Assert.Contains(d.Scripts[s], x => x.TargetType == 1033));
        }

        [Fact]
        public void AModelIsDrawnFromEverySideAtItsSizeAndByFrame()
        {
            var t = TypeTable.Load(File("types.dat"));
            using var sap = FlxArchive.Open(File("sappear.flx"));
            using var bmp = FlxArchive.Open(File("bitmap16.flx"));
            byte[] Bits(int i) => i < bmp.Count ? bmp.Read(i) : null;
            var chest = sap.Read(t[1221].DefaultModel);
            int Cover(byte[] px) => Enumerable.Range(0, px.Length / 4).Count(i => px[4 * i + 3] > 0);
            var front = ModelThumbnail.Render(chest, Bits, 64, zoom: 1);
            var back = ModelThumbnail.Render(chest, Bits, 64, azimuth: 210, zoom: 1);
            Assert.NotEqual(front, back);
            Assert.InRange(Cover(ModelThumbnail.Render(chest, Bits, 64, zoom: 0.5f)) / (double)Cover(front), 0.15, 0.4);      // half as wide: a quarter
            Assert.True(ModelThumbnail.Render(chest, Bits, 64, zoom: 1, samples: 1).Length == front.Length);
            Assert.Null(ModelThumbnail.Render(chest, Bits, 64, zoom: 1, pan: new Vector2(3, 0))?.FirstOrDefault(b => b != 0) is > 0 ? new object() : null);   // moved out of sight
            // another frame of a texture that has several
            int animated = Enumerable.Range(1, sap.Count - 1).First(m => sap.Has(m) && SappearModel.IsModel(sap.Read(m)) &&
                SappearModel.Triangles(sap.Read(m)).Any(x => !x.Invisible && x.Texture >= 0 && Bits(x.Texture) is { } r && Bitmap16.FrameCount(r) > 2));
            Assert.NotEqual(ModelThumbnail.Render(sap.Read(animated), Bits, 64, frame: 0), ModelThumbnail.Render(sap.Read(animated), Bits, 64, frame: 1));
        }

        [Fact]
        public void TypesWithoutANameHaveOneOfTheEditorsAndTheirGroups()
        {
            Assert.Equal("Oil Flask", TypeCatalog.Called(968, "Oil Flask"));
            Assert.Equal("camera point", TypeCatalog.Called(2218, null));
            Assert.Contains("cave", TypeCatalog.Called(4330, null));
            Assert.Equal("Cave parts", TypeCatalog.GroupsOf(4330, null)[0]);
            Assert.Contains("Flowers", TypeCatalog.GroupsOf(900, "Red Poppies"));
            Assert.Equal(TypeCategory.Named, TypeCatalog.OfGroup(4330));
            foreach (var g in new[] { "Hythloth parts", "Cave parts", "Prison parts", "Statues", "Flowers" }) Assert.Contains(g, TypeCatalog.Groups);
            Assert.Equal(TypeCatalog.Groups.Count, TypeCatalog.Groups.Distinct().Count());
        }

        [Fact]
        public void EveryGestureHasAnAnimation()
        {
            foreach (var w in TalkWords.Gestures.Keys) Assert.NotEmpty(TalkWords.AnimationsOf(w));
            Assert.Equal(new[] { 279, 280 }, TalkWords.AnimationsOf("greet"));
            Assert.Equal("lying down", TalkWords.PostureOf("squirm"));
            Assert.Equal("standing", TalkWords.PostureOf("cringe"));
        }

        [Theory]
        [InlineData("    Pip: \"Hm.\"", "    Pip [nod]: \"Hm.\"")]
        [InlineData("    Pip [squirm]: \"Hm: [so].\"", "    Pip [nod]: \"Hm: [so].\"")]
        [InlineData("    Pip [greet 1500]: \"Hm.\"", "    Pip [nod 1500]: \"Hm.\"")]
        [InlineData("    Pip [first bow] [greet]: \"Hm.\"", "    Pip [first bow] [nod]: \"Hm.\"")]
        [InlineData("    reply \"I will.\" -> 2", "    reply [nod] \"I will.\" -> 2")]
        [InlineData("    reply [bow] \"I will.\" -> 2", "    reply [nod] \"I will.\" -> 2")]
        [InlineData("    journal: \"I promised.\"", null)]
        [InlineData("    set flag 7", null)]
        [InlineData("", null)]
        public void AGestureIsPutOnALine(string line, string with) => Assert.Equal(with, TalkWords.WithGesture(line, "nod"));
    }
}
