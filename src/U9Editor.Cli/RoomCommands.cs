using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>u9 rooms and u9 room --family: what the Room tool of the Building kit does, without the window.</summary>
    static class RoomCommands
    {
        static readonly EnumerationOptions Eo = new() { MatchCasing = MatchCasing.CaseInsensitive };

        static (MapEditor Editor, string File, PieceLibrary Library) Open(string gamedata, int map)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            string F(string name) => Directory.EnumerateFiles(game.StaticFolder, name, Eo).FirstOrDefault();
            string file = F("fixed." + map) ?? throw new IOException($"map {map} has no fixed file");
            var types = TypeTable.Load(F("types.dat"));
            var sap = FlxArchive.Open(F("sappear.flx"));        // for as long as the program runs
            var terrain = TerrainMap.Load(F("terrain." + map));
            var space = new MapSpace(terrain.Width, terrain.Height);
            var fx = ObjectMap.Load(file, ObjectFileKind.Fixed);
            var ed = new MapEditor(map, fx, null, SceneObjects.Build(fx, null, space, null), space, new TerrainRaster(terrain)) { Terrain = terrain, Types = types, Templates = new ObjectTemplates(game.Root) };
            ed.LoadGroups(game.Root);
            return (ed, file, new PieceLibrary(types, m => m < sap.Count ? sap.Read(m) : null));
        }

        /// <summary>u9 rooms gamedata map: the painted rooms of a map.</summary>
        public static int List(string gamedata, int map)
        {
            var (ed, _, lib) = Open(gamedata, map);
            var ends = new EndMap(lib, ed.Fixed.Objects).Ends;
            var rooms = ed.Rooms();
            Console.WriteLine($"map {map}: {rooms.Count} rooms{(ed.RoomsLetGo > 0 ? $", {ed.RoomsLetGo} whose pieces another program changed" : "")}");
            foreach (var r in rooms)
            {
                Console.WriteLine(FormattableString.Invariant($"  {r.Family.Name} at {r.Origin.X:0},{r.Origin.Y:0},{r.Origin.Z:0} turned {r.Turn:0.#}: {r.Squares.Count} squares, {r.Pieces.Count} pieces{(r.Loose.Count > 0 ? $", {r.Loose.Count} places changed by hand" : "")}"));
                for (int y = r.Squares.Max(s => s.Y); y >= r.Squares.Min(s => s.Y); y--)
                    Console.WriteLine("    " + string.Concat(Enumerable.Range(r.Squares.Min(s => s.X), r.Squares.Max(s => s.X) - r.Squares.Min(s => s.X) + 1).Select(x => r.Squares.Contains((x, y)) ? "#" : ".")));
                foreach (var (key, type) in r.Chosen.OrderBy(c => (c.Key.Y, c.Key.X)))
                    Console.WriteLine($"    {key}: {type} {TypeCatalog.Called(type, null)}{(r.ByCorridor.Contains(key) ? ", opened by its corridor" : "")}{(ends.Any(e => e.Object == r.Pieces.GetValueOrDefault(key) && !e.Open) ? ", joined" : "")}");
            }
            return 0;
        }

        /// <summary>
        /// u9 room gamedata map --family F (--at x,y,z[,turn] | --behind T) [--squares "0,0:3,2 4,0"] [--put "2,0:659"]: paints a room. Squares are
        /// counted from the one whose middle is at --at; with --behind, from the one right behind the doorway T put to the map's last open end.
        /// </summary>
        public static int Paint(string gamedata, int map, string[] args)
        {
            string Opt(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            var family = RoomFamily.Named(Opt("--family")) ?? throw new ArgumentException("--family is one of: " + string.Join("; ", RoomFamily.All.Select(f => f.Name)));
            var (ed, file, lib) = Open(gamedata, map);
            Room room;
            if (Opt("--behind") is { } door)
            {
                var end = new EndMap(lib, ed.Fixed.Objects).Ends.LastOrDefault(e => e.Open && !e.End.IsDoor) ?? throw new ArgumentException("the map has no open end");
                room = Room.BehindEnd(lib, family, int.Parse(door, CultureInfo.InvariantCulture), end) ?? throw new ArgumentException($"{door} does not fit an end of {end.End.Width:0} x {end.End.Height:0}");
            }
            else
            {
                var at = (Opt("--at") ?? throw new ArgumentException("--at x,y,z or --behind T is needed")).Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                room = Room.At(family, new Vector3(at[0], at[1], at[2]), at.Length > 3 ? at[3] : 0);
            }
            foreach (string s in (Opt("--squares") ?? (Opt("--behind") == null ? "0,0:1,1" : "")).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var c = s.Split(':').Select(RoomKey.Read).Select(k => (k.X, k.Y)).ToArray();
                room = room.Painted(Room.Rectangle(c[0], c[^1]), false);
            }
            foreach (string s in (Opt("--put") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = s.Split(':');
                var key = RoomKey.Read(p[0]);
                int type = int.Parse(p[1], CultureInfo.InvariantCulture);
                if (!room.Places().TryGetValue(key, out int corners) || !Room.CanStand(family.Piece(type), corners)) throw new ArgumentException($"{type} cannot stand at {key}");
                room = room.With(key, type);
            }
            var made = ed.ChangeRoom(room, "room");
            if (ed.FitDoorways(new EndMap(lib, ed.Fixed.Objects), lib) is { } said) Console.WriteLine(said);
            Console.WriteLine($"{made.Squares.Count} squares, {made.Pieces.Count} pieces: " + string.Join(", ", made.Pieces.Values.GroupBy(o => o.Type).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} of {g.Key}")));
            foreach (var (name, below) in new[] { ("--below", true), ("--above", false) })
                if (args.Contains(name))
                    foreach (var key in made.Chosen.Keys)
                        if (made.Beyond(key, below) is { } other) { var m = ed.ChangeRoom(other, "room"); Console.WriteLine($"{(below ? "below" : "above")} {key}: a room at height {m.Origin.Z:0}"); }
            if (args.Contains("--dry-run")) { Console.WriteLine("dry run: nothing written"); return 0; }
            ed.Save(file, null);
            return 0;
        }
    }
}
