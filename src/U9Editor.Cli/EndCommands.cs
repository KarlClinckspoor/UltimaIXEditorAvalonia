using System;
using System.Globalization;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>u9 ends: the open ends of tunnel and corridor pieces (U9Editor.Core.PieceEnds).</summary>
    static class EndCommands
    {
        static readonly EnumerationOptions Eo = new() { MatchCasing = MatchCasing.CaseInsensitive };

        public static int Print(string gamedata, string[] args)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            string F(string name) => Directory.EnumerateFiles(game.StaticFolder, name, Eo).First();
            var types = TypeTable.Load(Program.Need(game, "static/types.dat"));
            using var sap = FlxArchive.Open(Program.Need(game, "static/sappear.flx"));
            if (Array.IndexOf(args, "--map") is >= 0 and int mi) return PrintMap(game, types, m => m < sap.Count ? sap.Read(m) : null, int.Parse(args[mi + 1], CultureInfo.InvariantCulture), args.Contains("--all"));
            var asked = args.Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToList();
            foreach (int type in asked.Count > 0 ? asked : Enumerable.Range(0, types.Count))
            {
                int model = types[type].DefaultModel;
                foreach (var e in PieceEnds.Of(model, m => m < sap.Count ? sap.Read(m) : null))
                    Console.WriteLine(FormattableString.Invariant($"{type} model {model} at {e.Place.X:0} {e.Place.Y:0} {e.Place.Z:0} facing {e.Direction:0.#} {e.Width:0} x {e.Height:0}  {TypeCatalog.Called(type, null)}"));
            }
            return 0;
        }

        static string File(GameFolder game, int map) => Directory.EnumerateFiles(game.StaticFolder, "fixed." + map, Eo).FirstOrDefault() ?? throw new IOException($"map {map} has no fixed file");
        static string Say(PlacedEnd e) => FormattableString.Invariant($"type {e.Object.Type} end {e.Number + 1} at {e.Place.X:0},{e.Place.Y:0},{e.Place.Z:0} facing {e.Direction:0.#} {e.End.Width:0} x {e.End.Height:0}");

        static int PrintMap(GameFolder game, TypeTable types, Func<int, byte[]> read, int map, bool all)
        {
            var ends = new EndMap(new PieceLibrary(types, read), ObjectMap.Load(File(game, map), ObjectFileKind.Fixed).Objects).Ends;
            Console.WriteLine($"map {map}: {ends.Count} ends, {ends.Count(e => e.Joined != null)} joined, {ends.Count(e => e.Open && e.Blocked)} at something else, {ends.Count(e => e.Open && !e.Blocked)} open");
            foreach (var e in ends.Where(e => all || e.Open))
                Console.WriteLine($"  {Say(e)}{(e.Joined != null ? " meets " + Say(e.Joined) : e.Blocked ? " at something else" : " open")}");
            return 0;
        }

        /// <summary>u9 join: what the arrows of the Building kit do, without the window.</summary>
        public static int Join(string gamedata, int map, string[] args)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            string F(string name) => Directory.EnumerateFiles(game.StaticFolder, name, Eo).First();
            var types = TypeTable.Load(Program.Need(game, "static/types.dat"));
            using var sap = FlxArchive.Open(Program.Need(game, "static/sappear.flx"));
            var library = new PieceLibrary(types, m => m < sap.Count ? sap.Read(m) : null);
            string file = File(game, map);
            var target = ObjectMap.Load(file, ObjectFileKind.Fixed);
            int ai = Array.IndexOf(args, "--at");
            var start = ai >= 0 ? args[ai + 1].Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray() : null;
            var templates = new ObjectTemplates(game.Root);
            MapObject last = null;
            float direction = 0;
            PlacedEnd at = start == null ? new EndMap(library, target.Objects).Ends.LastOrDefault(e => e.Open) ?? throw new ArgumentException("the map has no open end: give --at x,y,z") : null;
            int made = 0;
            foreach (string a in args.Where((a, i) => !a.StartsWith("--") && (ai < 0 || i != ai + 1)))
            {
                if (a == "back")
                {
                    at = new EndMap(library, target.Objects).Ends.LastOrDefault(e => e.Open && e.Object != last && !e.Blocked) ?? throw new ArgumentException("no other end is open");
                    last = null;
                    continue;
                }
                var p = a.Split(':');
                int type = int.Parse(p[0], CultureInfo.InvariantCulture), number = p.Length > 1 ? int.Parse(p[1], CultureInfo.InvariantCulture) - 1 : -1;
                KitPlacement where;
                if (last == null && at == null) where = new KitPlacement(type, new(start[0], start[1], start[2]), start.Length > 3 ? start[3] : 0);
                else
                {
                    var map1 = new EndMap(library, target.Objects);
                    at = last != null ? map1.NextOf(last, direction) : at;
                    if (at == null) throw new ArgumentException($"{a}: the piece before it has no open end");
                    var choices = EndMap.Choices(library, at, new[] { type }, null);
                    var c = number < 0 ? choices.FirstOrDefault() : EndMap.ByEnd(library, at, type, number);
                    if (c == null) throw new ArgumentException($"{a} does not fit {Say(at)}");
                    where = c.Placement;
                    direction = at.Direction;
                    float over = map1.Overlap(where);
                    if (over > EndMap.MostOverlap) Console.WriteLine($"  {a} stands {over:P0} in other pieces");
                }
                target.BeginEdit("join");
                last = target.Add(templates.Find(ObjectFileKind.Fixed, type) ?? KitBuilding.Template(target, null, type), null, where.MapX, where.MapY, where.Z);
                last.SetRotation(where.Rotation);
                target.EndEdit();
                made++;
                Console.WriteLine(FormattableString.Invariant($"  {TypeCatalog.Called(type, null)} ({type}) at {where.MapX},{where.MapY},{where.Z} turned {where.Yaw:0.#}°"));
            }
            var now = new EndMap(library, target.Objects);
            Console.WriteLine($"{made} pieces; on the map {now.Ends.Count(e => e.Joined != null)} ends joined, {now.Ends.Count(e => e.Open)} open");
            if (args.Contains("--dry-run")) { Console.WriteLine("dry run: nothing written"); return 0; }
            SafeFiles.KeepCopy(file);
            SafeFiles.Write(file, target.Data);
            return 0;
        }
    }
}
