using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;
using U9Editor.Core;
using Xunit;

namespace U9Editor.Core.Tests
{
    /// <summary>Finding a scene among many, naming it, and saying what a selected object does, on Britannia as shipped.</summary>
    public class SceneListTests
    {
        const int Britannia = 9;
        sealed record World(ObjectMap Map, TriggerScripts Scripts, MapSpace Space, List<CameraPath> Scenes, TypeNames Names, TypeTable Types, MapLinks Links);

        static readonly Lazy<World> world = new(() =>
        {
            var g = GameFolder.FindNear(AppContext.BaseDirectory);
            if (g == null) return null;
            string F(string rel) => GamePaths.Find(g.Root, rel);
            var t = TerrainMap.Load(F($"static/terrain.{Britannia}"));
            var space = new MapSpace(t.Width, t.Height);
            var nf = ObjectMap.Load(F($"runtime/nonfixed.{Britannia}"), ObjectFileKind.Nonfixed);
            var scripts = TriggerScripts.Load(F("static/triggers.flx"));
            var links = new MapLinks(scripts, n => n == Britannia ? nf : F($"runtime/nonfixed.{n}") is string f ? ObjectMap.Load(f, ObjectFileKind.Nonfixed) : null);
            return new World(nf, scripts, space, Cutscenes.Find(nf, scripts, space), TypeNames.Load(F("static/typename.flx")), TypeTable.Load(F("static/types.dat")), links);
        });

        static World Game() { Assert.SkipWhen(world.Value == null, "Ultima IX game data not found"); return world.Value; }

        static List<SceneEntry> Entries(World w, Dictionary<CameraPath, string> names = null) =>
            SceneEntry.Of(w.Scenes, w.Scripts, names ?? new(), n => "Npc" + n, t => w.Names[t]);

        [Fact]
        public void A_name_stays_with_its_scene_where_others_have_the_same_link_number()
        {
            var w = Game();
            var alike = w.Scenes.Where(p => p.Starter.Type == 1094 && p.Starter.Link == 401 && p.StarterScript == 0).ToList();
            Assert.True(alike.Count > 1);
            string dir = Directory.CreateTempSubdirectory("u9names").FullName;
            try
            {
                string file = Path.Combine(dir, "sub", "names.json");
                var labels = SceneLabels.Load(file);
                labels.Set(Britannia, w.Scenes, alike[1], "  The altar  ");
                labels = SceneLabels.Load(file);
                var found = labels.Of(Britannia, w.Scenes);
                Assert.Equal("The altar", Assert.Single(found).Value);
                Assert.Same(alike[1], found.Keys.Single());
                Assert.Empty(labels.Of(14, w.Scenes));                  // another map
                labels.Set(Britannia, w.Scenes, alike[1], "Another");     // instead of the first name
                Assert.Equal("Another", Assert.Single(labels.All).Name);
                labels.Set(Britannia, w.Scenes, alike[1], "");
                Assert.Empty(SceneLabels.Load(file).All);
                File.WriteAllText(file, "[{");
                Assert.Throws<InvalidDataException>(() => SceneLabels.Load(file));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Scenes_are_found_by_name_number_link_and_who_takes_part()
        {
            var w = Game();
            var named = w.Scenes[7];
            var all = Entries(w, new() { [named] = "Lever of Doom" });
            int[] Find(string text) => all.Where(e => e.Matches(text)).Select(e => e.Number).ToArray();
            Assert.Equal(w.Scenes.Count, Find("").Length);
            Assert.Equal(new[] { 7 }, Find("doom lever"));
            Assert.Equal(new[] { 12 }, Find("#12"));
            Assert.Empty(Find("doom #12"));
            int link = w.Scenes[3].Starter.Link;
            Assert.Contains(3, Find(link.ToString()));
            Assert.All(Find(link.ToString()), n => Assert.True(n == link || w.Scenes[n].Starter.Link == link || w.Scenes[n].StarterSlot == link || w.Scenes[n].Shots.Any(s => s.Point.Link == link || s.Slot == link)));
            // the scene of Sergeant Lambert (333) and Sir Eris (63)
            var talk = all.Single(e => e.Path.Starter.Type == 1111 && e.Path.Starter.Link == 3 && Math.Abs(e.Path.Starter.PointX - 289.2) < 0.1);
            Assert.Contains("Npc333", talk.About);
            Assert.Contains("Npc63", talk.About);
            Assert.Contains(talk.Number, Find("npc333 npc63"));
        }

        [Fact]
        public void Scenes_near_a_place_are_those_that_start_or_look_there()
        {
            var w = Game();
            var e = Entries(w)[3];
            var s = e.Path.Starter;
            Assert.Equal(0, e.DistanceFrom(s.PointX, s.PointRow, w.Space), 3);
            var target = e.Path.Shots[0].Point.Object;
            Assert.True(Math.Abs(target.PointX - s.PointX) > 40);         // its camera looks at a place far from the timer
            Assert.Equal(0, e.DistanceFrom(target.PointX, target.PointRow, w.Space), 1);
            Assert.InRange(Entries(w).Count(x => x.DistanceFrom(653, 104, w.Space) <= 20), 2, 20);
        }

        static ObjectAbout About(World w) => new()
        {
            Nonfixed = w.Map, Names = w.Names, Types = w.Types, Scripts = w.Scripts, Words = TriggerNames.Build(w.Names, w.Types), Scenes = Entries(w),
            Links = w.Links.From(Britannia), MapName = n => "Map" + n,
        };

        static string Text(World w, MapObject o) { var (t, l) = About(w).Of(o, ObjectFileKind.Nonfixed); return t + "\n" + string.Join("\n", l); }

        [Fact]
        public void The_unseen_helpers_say_what_they_do()
        {
            var w = Game();
            MapObject At(int type, double x, double row) => w.Map.Objects.Where(o => !o.Removed && o.Type == type).MinBy(o => Math.Abs(o.PointX - x) + Math.Abs(o.PointRow - row));
            var said = new Dictionary<int, string>();
            foreach (int type in new[] { 1094, 1111, 1134, 1255, 2218, 3803, 5113, 5269, 5608, 5609 }) said[type] = Text(w, type == 2218 ? w.Scenes[7].Shots[0].Point.Object : w.Map.Objects.First(o => !o.Removed && o.Type == type));
            string zone = Text(w, At(1111, 289.2, 171.1));
            Assert.Contains("the Avatar", zone);
            Assert.Contains("On coming in, script 1664: ", zone);
            Assert.Contains("Starts scene #10 (", zone);
            Assert.StartsWith("Camera point", said[2218]);
            Assert.Contains("Used by scene", said[2218]);
            Assert.Contains("Starts ", said[1094]);
            Assert.Contains("It makes a creature", said[3803]);
            Assert.Matches(@"Nearer than [\d.]+ points", said[5113]);
            string detector = Text(w, w.Map.Objects.First(o => o.Type == 5608 && o.Link == 30006));
            Assert.Matches(@"It shows \d+ objects with link 30006 while the Avatar is inside", detector);
            Assert.Contains("when the Avatar comes in", detector);
            string crate = Text(w, w.Map.Objects.First(o => o.Link == 30006 && (o.Flags & 0x40100) == 0x40100));
            Assert.Contains("Hidden in the game until the Avatar enters the building", crate);
            var link = w.Links.From(Britannia).First();
            Assert.Contains($"Leads to map {link.DestinationMap}", Text(w, link.Zone));
            // every object can be described
            var about = About(w);
            foreach (var o in w.Map.Objects.Where(o => !o.Removed).GroupBy(o => o.Type).Select(g => g.First())) Assert.NotEmpty(about.Of(o, ObjectFileKind.Nonfixed).Title);
        }
    }
}
