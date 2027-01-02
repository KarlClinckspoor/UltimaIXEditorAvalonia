using U9.Formats.Saves;
using U9Editor.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Terrain;

namespace U9Editor.Cli
{
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 0) return Usage();
            try
            {
                switch (args[0])
                {
                    case "flx-info" when args.Length == 2: return FlxInfo(args[1]);
                    case "flx-unpack" when args.Length == 3: return FlxUnpack(args[1], args[2]);
                    case "terrain-info" when args.Length == 2: return TerrainInfo(args[1]);
                    case "terrain-heightmap" when args.Length == 3: return TerrainHeightmap(args[1], args[2]);
                    case "terrain-textures" when args.Length == 3: return TerrainTextures(args[1], args[2]);
                    case "bitmap-frames" when args.Length == 4: return BitmapFrames(args[1], int.Parse(args[2]), args[3]);
                    case "export-web" when args.Length >= 3: return ExportWeb(args);
                    case "model-export" when args.Length >= 4: return ModelExport(args);
                    case "anim-export" when args.Length >= 5: return AnimationCommands.Export(args);
                    case "anim-import" when args.Length >= 4: return AnimationCommands.Import(args);
                    case "characters" when args.Length == 2: return CharacterCommands.List(args[1]);
                    case "model-info" when args.Length == 2: return ModelInfo(args[1]);
                    case "model-import" when args.Length == 4: return ModelImport(args[1], int.Parse(args[2]), args[3]);
                    case "pieces" when args.Length == 2: return PieceCommands.List(args[1]);
                    case "piece-add" when args.Length >= 3: return PieceCommands.Add(args);
                    case "orbit-scene" when args.Length == 12 || args.Length == 13: return OrbitScene(args);
                    case "prefab-copy" when args.Length >= 8: return PrefabCopy(args);
                    case "prefab-paste" when args.Length >= 6: return PrefabPaste(args);
                    case "camera-point" when args.Length >= 9: return CameraPointSet(args);
                    case "scene-sound" when args.Length == 5: return SceneSound(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4]);
                    case "scene-do" when args.Length >= 7: return SceneDo(args);
                    case "scenes" when args.Length == 3: return Scenes(args[1], int.Parse(args[2]));
                    case "script" when args.Length == 3: return ScriptPrint(args[1], int.Parse(args[2]));
                    case "new-map" when args.Length >= 4: return AdventureCommands.NewMapFiles(args);
                    case "start-items" when args.Length >= 2: return AdventureCommands.Items(args);
                    case "start" when args.Length is 2 or 3 or 6 or 7: return AdventureCommands.Start(args);
                    case "way" when args.Length == 5: return WayCommand.Run(args);
                    case "sample" when args.Length is 2 or 3: return Sample(args);
                    case "conversation" when args.Length >= 2: return ConversationCommands.Check(args);
                    case "character" when args.Length is 3 or 5 or 8: return AdventureCommands.Character(args);
                    case "wall" when args.Length >= 3: return KitCommands.Wall(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "floor" when args.Length >= 3: return KitCommands.Floor(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "room" when args.Length >= 3 && args.Contains("--family"): return RoomCommands.Paint(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "replace" when args.Length >= 5: return ReplaceCommand.Run(args[1], args[2], int.Parse(args[3]), int.Parse(args[4]), args.Skip(5).ToArray());
                    case "changes" when args.Length >= 2: return CheckCommand.Changes(args[1], args.Skip(2).ToArray());
                    case "check" when args.Length >= 2: return CheckCommand.Run(args[1], args.Skip(2).ToArray());
                    case "flags" when args.Length >= 2: return KeyCommand.Flags(args[1], args.Length > 2 ? int.Parse(args[2]) : -1);
                    case "shops" when args.Length >= 2: return KeyCommand.Shops(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);
                    case "keys" when args.Length >= 2: return KeyCommand.Run(args[1], args.Skip(2).ToArray());
                    case "rooms" when args.Length >= 3: return RoomCommands.List(args[1], int.Parse(args[2]));
                    case "room" when args.Length >= 3: return KitCommands.Room(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "kit" when args.Length >= 3: return KitCommands.Print(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "ends" when args.Length >= 2: return EndCommands.Print(args[1], args.Skip(2).ToArray());
                    case "join" when args.Length >= 4: return EndCommands.Join(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "script-places" when args.Length >= 3: return ScriptPlaces.Run(args[1], args.Skip(2).ToArray());
                    case "script-uses" when args.Length >= 3: return ScriptUses.Run(args[1], args[2], args.Skip(3).ToArray());
                    case "script-compile" when args.Length == 4: return ScriptCompile(args[1], int.Parse(args[2]), args[3]);
                    case "objects" when args.Length >= 3: return Objects(args[1], int.Parse(args[2]), args.Skip(3).ToArray());
                    case "links" when args.Length == 3: return Links(args[1], int.Parse(args[2]));
                    case "speech-wav" when args.Length == 4: return SpeechWav(args[1], int.Parse(args[2]), args[3]);
                    case "save-info" when args.Length == 2 || args.Length == 4 && args[2] == "--game": return SaveCommands.Info(args[1], args.ElementAtOrDefault(3));
                    case "save-repair" when args.Length >= 5 && args[^2] == "--game": return SaveCommands.Repair(args[1], args[2], args[3..^2], args[^1]);
                    case "save-repair" when args.Length >= 3: return SaveCommands.Repair(args[1], args[2], args[3..], null);
                    case "save-set" when args.Length >= 4: return SaveCommands.Set(args[1], args[2], args.Skip(3).ToArray());
                    case "save-move" when args.Length is 7 or 8: return SaveCommands.Move(args[1], args[2], args[3], args.Skip(4).ToArray());
                    case "line" when args.Length == 3: return LinePrint(args[1], int.Parse(args[2]));
                    case "combat" when args.Length == 2: return CombatCommands.Print(args[1]);
                    case "combat-set" when args.Length >= 3: return CombatCommands.Set(args[1], args.Skip(2));
                    case "combat-exe" when args.Length == 3: return CombatCommands.WriteExe(args[1], args[2]);
                    case "combat-balance" when args.Length >= 2: return CombatCommands.Balance(args[1], args.Skip(2).ToArray());
                    case "find-games" when args.Length == 1: return FindGames();
                    case "clang-build" when args.Length >= 2: return ClangCommands.Run(args);
                    default: return Usage();
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 1;
            }
            catch (Exception e) when (e is FormatException || e is OverflowException || e is ArgumentException || e is InvalidOperationException)
            {
                Console.Error.WriteLine($"error: {e.Message} (u9 without arguments lists the commands and their options)");
                return 2;
            }
        }

        /// <summary>A conversation line's voice clip (sound/Speech.flx), shipped or replaced, as a 16-bit WAV.</summary>
        static int SpeechWav(string gamedata, int line, string output)
        {
            string path = U9.Mods.GamePaths.Find(gamedata, "sound/speech.flx") ?? throw new IOException("no sound/Speech.flx in " + gamedata);
            var rec = U9.Formats.Text.SpeechTable.ReadRecord(path, line) ?? throw new IOException($"line {line} has no voice clip");
            var clip = SceneFiles.Decode(rec, line) ?? throw new InvalidDataException($"line {line}'s voice clip is in a format that cannot be decoded");
            File.WriteAllBytes(output, U9.Formats.Text.MicroTalk.Wav(clip.Samples, clip.Rate, clip.Channels));
            Console.WriteLine($"{clip.Name}: {clip.Frames} samples, {clip.Frames / (double)clip.Rate:0.00} s -> {output}");
            return 0;
        }

        /// <summary>A line of text.flx.</summary>
        static int LinePrint(string gamedata, int line)
        {
            var t = U9.Formats.Text.TextTable.Load(U9.Mods.GamePaths.Find(gamedata, "static/text.flx") ?? throw new IOException("no static/text.flx"));
            Console.WriteLine($"{line}: {t[line]}");
            return 0;
        }

        static int FindGames()
        {
            var all = U9.Mods.GameFinder.Here().Find();
            foreach (var g in all) Console.WriteLine($"{g.Folder}\n    {g.About}");
            if (all.Count == 0) Console.WriteLine("No installed game was found in the usual places. That is no fault: name the folder yourself.");
            return 0;
        }

        static int Usage()
        {
            Console.Error.WriteLine(@"usage:
  u9 find-games                              the installed games found on this computer, and which u9.exe each has
  u9 clang-build <gamedata> [state|install|remove] [--windows|--linux] [--set-u9gl-aside] [--changed-too]
                                             the clang build of u9.exe: what is there and the newest release, download and
                                             install it, or take it away (--changed-too: also its files changed since)
  u9 save-info <u9gameN.sav> [--game <gamedata>]
                                             a saved game: place, health, skills, spells, story flags, known faults
  u9 save-repair <in.sav> <out.sav> [fault ...] [--game <gamedata>]
                                             takes out what makes the original game crash when it loads the saved game, all of
                                             it or only the faults named as save-info names them
  u9 save-set <in.sav> <out.sav> name=number ...
                                             health maxhealth mana maxmana strength dexterity intelligence barehands
                                             onehanded twohanded staff bow flag:N spell:N (a new file; the first is kept)
  u9 save-move <gamedata> <in.sav> <out.sav> <map> <x> <row> [z]
                                             puts the Avatar elsewhere; z a little above the ground (another map: at the nearest
                                             arrival of a door, without z)
  u9 flx-info <file.flx>                     list the records of an FLX archive
  u9 flx-unpack <file.flx> <out-dir>         write each record to <out-dir>/NNNNN.bin
  u9 terrain-info <terrain.N>                header, tile and chunk summary
  u9 terrain-heightmap <terrain.N> <out.png> greyscale height picture (point row 0 at the top, 1 pixel per point)
  u9 terrain-textures <terrain.N> <out.png>  false-colour picture of the texture numbers
  u9 bitmap-frames <bitmap16.flx> <record> <out.png>  every frame of a bitmap record, side by side (row 0 at the top)
  u9 export-web <gamedata> <out> [--maps 9,10,...] [--texture-max 128] [--no-models]
                                             bake maps for the U9 web viewer (UltimaCartographer/u9viewer/EXPORT.md)
  u9 model-export <gamedata> <sappear record> <out.glb> [--lod n]
                                             a model as binary glTF for Blender (textures embedded; x east, y north, z up)
  u9 model-info <file.glb>                   what the editor reads from a .glb: triangles per texture, size
  u9 model-import <gamedata> <sappear record> <in.glb>
                                             replace a model with a .glb's triangles (static/sappear.flx; the first
                                             time the original is kept as sappear.flx.orig)
  u9 piece-add <gamedata> <file.glb or folder>... [--like TYPE] [--name NAME] [--at MAP,X,Y[,TURN]]
                              each file as a new type with a model and textures of its own (PNG pictures); one whose name is
                              there already is read again. --at also puts it on a map, several side by side
  u9 pieces <gamedata>        the pieces added so far
  u9 characters <gamedata>    every character and creature: skeleton, and what in the files leads to it (tab-separated)
  u9 anim-export <gamedata> <sappear record> <animation> <out.glb>
                              the model with its limbs as bones and the animation, for Blender
  u9 anim-import <gamedata> <animation> <in.glb> [--name ACTION] [--like N]
                              puts an animation from Blender in place of one of the game's (keep a copy: anim.flx.orig).
                              --name: which, when the file has several; --like: take events and limbs of animation N
  u9 objects <gamedata> <map> [fixed|nonfixed] [--type n] [--props] [--contents]
                                             list a map's objects: file, type, name, point x / row, z, link, model,
                                             with --props their property segments and with --contents what is inside
  u9 links <gamedata> <map>                  the map's links to other maps:
                                             zone, target map, link and marker type, trigger slot, where it arrives
  u9 kit <gamedata> <map> [--type N] [--max N] [--grid-only] [nonfixed]
                                             the pieces a map is built from (its fixed objects by default): use
                                             counts, model bounds, and the joins that recur between them (offset
                                             in the first piece's frame, quarter turns); --grid-only stops after
                                             the counts, the grid and the turns
  u9 wall <gamedata> <map> --types a,b,.. --z Z [--kit N] [--angle 90] [--corner T] [--flip] [--dry-run] [--file F] x,y x,y ...
                                             pieces of map N's kit (default: this map's) strung along the points
                                             (object units), turned along each leg, cycling the types; written to
                                             static/fixed.<map> (the first time keeping .orig), or into fixed file F
  u9 floor <gamedata> <map> --type T --z Z [--kit N] [--angle 90] [--dry-run] [--file F] x,y x,y x,y ...
                                             tiles of type T filling the polygon, on a grid along its first edge
                                             (the tile's joins to itself, else its size); written like u9 wall
  u9 room <gamedata> <map> --types W --z Z [--corner C] [--floor F] [--kit N] [--flip] [--dry-run] [--file F] a b c
                                             a rectangular room: first side from a towards b, depth towards c,
                                             both made whole wall steps so the walls close; corner pieces on the
                                             corners, floor tiles inside (Shame: --types 666 --corner 664 --floor 663)
  u9 ends <gamedata> [type ...]              the open ends of tunnel and corridor pieces: place, direction, size
  u9 ends <gamedata> --map N [--all]         a map's ends: how many meet, and the open ones (--all: every end)
  u9 room <gamedata> <map> --family F (--at x,y,z[,turn] | --behind T) [--squares ""0,0:3,2 4,0""] [--put ""2,0:659""] [--below] [--above] [--dry-run]
                                             paints a room of squares as the Room tool does; --put exchanges the piece at a corner of
                                             squares; --behind puts doorway T to the map's last open end and the room behind it;
                                             --below and --above make the room that a hole put so leads to
  u9 rooms <gamedata> <map>                  the painted rooms of a map
  u9 check <gamedata> [--map N] [--original]  what will not work in the game and was not in the original
  u9 keys <gamedata> [--map N]               what is locked and which keys there are, in chests and on people too, and what fits what
  u9 flags <gamedata> [flag]                 the story flags that scripts on the maps set and ask, or where one is used
  u9 shops <gamedata> [list]                 the merchants' lists, or the goods and prices of one
  u9 changes <gamedata> [--map N]            what differs from the original game: objects new, moved, changed and gone,
                                             the ground, scripts, other files
  u9 replace <gamedata> <map|all> <old> <new> [--dry-run]
                                             makes all objects of a type another type, each in its place
  u9 join <gamedata> <map> [--at x,y,z[,turn]] [--dry-run] type[:end] ...
                                             pieces joined end to end: the first at a place, or at the map's last open end;
                                             'back' goes on at the newest other open end
  u9 kit ... --thumbs DIR                    also writes a picture of each listed piece's model (and sheet.png)
  u9 scenes <gamedata> <map>                the map's in-engine scenes: camera points (type 2218) and the moves
                                             the trigger scripts chain between them, what is said, heard and done
  u9 scene-sound <gamedata> <map> <scene> <wav>
                                             writes what is heard in a scene (counted from 0) to a file
  u9 scene-do <gamedata> <map> <scene> <second> <npc> gesture N | walk X ROW | turn LINK | say N | pray
                                             a character (type below 512, 0 the Avatar) does something in a scene
                                             (counted from 0); writes the map's nonfixed file and triggers.flx
  u9 line <gamedata> <line>                  a conversation line's text (static/text.flx)
  u9 speech-wav <gamedata> <line> <out.wav>  its voice clip, shipped or replaced, as a WAV file
  u9 combat <gamedata>                       u9.exe's combat tables (weapons, armour, natural attacks, damage
                                             multipliers) with the pending patches, and those patches
  u9 combat-set <gamedata> <what:which.field=value>...
                                             change combat stats and save: weapon:TYPE.min|max|reach|radius,
                                             armour:TYPE.min|max, natural:ROW.min|max|types, mult:KIND.fire (or a bit
                                             number), npc:RECORD.hp|defence|kind|mana. u9.exe changes go to
                                             u9.exe.patches.json (never into u9.exe); NPC.FLX keeps NPC.FLX.orig
  u9 combat-exe <gamedata> <out.exe>         u9.exe with the pending patches, written elsewhere
  u9 combat-balance <gamedata> [--weapon TYPE] [--armour 0-6] [--str 0-3] [--hp N] [--shield TYPE]
                                             mean hits for the Avatar to kill each fighter, and for each to kill
                                             the Avatar
  u9 script <gamedata> <slot>               a trigger script in the trigger language (docs/trigger-language.md)
  u9 script-uses <gamedata> <op> [--map N] [--max N]
                                             the scripts that use a command (op in hex, e.g. 3E), shortest first,
                                             with the objects that run them: map, file offset, type, position,
                                             link and which of their four scripts it is, and the tp and run
                                             commands that go there and run it with tools/u9mon.py
  u9 script-places <gamedata> <op> [<op>...] [--map N] [--max N] [--b-mask HEX]
                                             where those commands run without anybody using anything: from trigger
                                             zones, proximity objects and puzzle timers, through 0x28 calls,
                                             with the global values to set first and the other tests on the way
  u9 script-compile <gamedata> <slot> <file> compile the file into that script slot and write static/TRIGGERS.FLX
                                             (the first time keeping .orig); errors and warnings go to stderr
  u9 camera-point <gamedata> <map> <link> <x> <row> <z> <heading> <pitch> [distance]
                                             put a camera point (type 2218, by link) where a camera should be: the
                                             point looked at (point x, row; z in object units), heading clockwise
                                             from north, pitch down, distance in object units; writes
                                             runtime/nonfixed.N (the first time keeping .orig)
  u9 prefab-copy <gamedata> <map> <x0> <row0> <x1> <row1> <out.u9prefab> [--margin n] [--no-ground]
                                             every object in that rectangle of points and the
                                             ground under it (n points round, default 3) as a
                                             prefab file
  u9 prefab-paste <gamedata> <map> <x> <row> <in.u9prefab> [--turn k] [--ground none|heights|textures]
                  [--keep-heights] [--no-blend] [--keep-links] [--share-scripts] [--clear] [--together]
                                             paste it with its first point at (x, row), k
                                             quarter turns counter-clockwise; writes the map's
                                             files and TRIGGERS.FLX (the first time keeping .orig)
  u9 orbit-scene <gamedata> <map> <x> <row> <z> <radius> <height> <points> <seconds> <zone x> <zone row> [<zone z>]
                                             a scene circling the point (x, row; z object units) at radius points
                                             and height units above it, started by a new trigger zone; writes
                                             runtime/nonfixed.N and static/TRIGGERS.FLX (the first time keeping .orig)
  new-map <game> <number> <name> [--size 256] [--ground 256] [--texture 8] [--water 0] [--underground]
                                             a flat, empty map with a number the game does not use
  start-items <game> [none | <type>[x<amount>]...]
                     what the Avatar has when a new game begins (kept in u9.exe.patches.json): 5259 backpack, 5300 toolbelt,
                     5299 compass, 946 journal, 945 spellbook, 908x50 gold, or any other type
  start <game> [own | <map> <x> <row> <z> [h:mm]]
                                             where a new game starts (terrain points, z in object units), kept in
                                             u9.exe.patches.json; own: as the game came; nothing: prints it
  character <game> <npc> [name <text> | home <map> <x> <row> <z>]
                                             an NPC's name, or where a new game puts them (runtime/NPC.FLX)
  way <game> <map> <x,row[,z]> <x,row[,z]>    whether the Avatar can jump there, with and without the Legs of Sentri,
                                             and how long running there takes (terrain points; z in object units)
  sample <copy of the game> [folder]         builds the sample adventure (samples/lantern-isle) into the copy
  conversation <file.txt>...                 checks conversations written for the Linux port and tells every mistake");
            return 2;
        }

        static int ModelExport(string[] args)
        {
            var g = GameFolder.TryOpen(args[1]) ?? throw new IOException($"{args[1]} is not an Ultima IX folder");
            int record = int.Parse(args[2]);
            int lod = 0;
            for (int i = 4; i < args.Length; i++) if (args[i] == "--lod" && i + 1 < args.Length) lod = int.Parse(args[++i]);
            using var sap = FlxArchive.Open(Path.Combine(g.StaticFolder, "sappear.flx"));
            using var bmp = FlxArchive.Open(Path.Combine(g.StaticFolder, "bitmap16.flx"));
            var r = sap.Read(record);
            if (!U9.Formats.Models.SappearModel.IsModel(r)) throw new InvalidDataException($"sappear record {record} is not a model");
            var glb = GltfModel.Export(r, t => t >= 0 && t < bmp.Count && bmp.Has(t) ? bmp.Read(t) : null, lod, $"sappear {record}");
            File.WriteAllBytes(args[3], glb);
            Console.WriteLine($"{args[3]}: {glb.Length} bytes, {U9.Formats.Models.SappearModel.Triangles(r, lod).Count} triangles");
            return 0;
        }

        static int ModelImport(string gamedata, int record, string glbPath)
        {
            var g = GameFolder.TryOpen(gamedata) ?? throw new IOException($"{gamedata} is not an Ultima IX folder");
            string path = Path.Combine(g.StaticFolder, "sappear.flx");
            if (record is < 1 or > 7999) throw new InvalidDataException("A model number is 1 to 7999: the game has no room for more.");
            var notes = new List<string>();
            byte[] built;
            using (var sap = FlxArchive.Open(path))
            {
                var template = record < sap.Count && sap.Has(record) ? sap.Read(record) : null;
                built = GltfModel.Build(File.ReadAllBytes(glbPath), template, n => n >= 0 && n < sap.Count && sap.Has(n) ? sap.Read(n) : null, notes);
                if (record >= sap.Count) sap.Resize(record + 1);
                sap.Write(record, built);
                SafeFiles.KeepCopy(path);
                sap.Save(path + ".new");
            }
            File.Move(path + ".new", path, true);
            ModelBounds.Update(path, new Dictionary<int, byte[]> { [record] = built });
            foreach (var n in notes) Console.WriteLine("  " + n);
            Console.WriteLine($"sappear record {record}: {U9.Formats.Models.SappearModel.Parts(built)} limbs, {U9.Formats.Models.SappearModel.Triangles(built).Count} triangles, {built.Length} bytes (original kept as sappear.flx.orig)");
            return 0;
        }

        static int ModelInfo(string path)
        {
            var tris = GltfModel.Import(File.ReadAllBytes(path));
            Console.WriteLine($"{path}: {tris.Count} triangles");
            if (tris.Count == 0) return 0;
            var all = tris.SelectMany(t => new[] { t.P0, t.P1, t.P2 }).ToList();
            Console.WriteLine($"  box ({all.Min(p => p.X):0.#}, {all.Min(p => p.Y):0.#}, {all.Min(p => p.Z):0.#}) to ({all.Max(p => p.X):0.#}, {all.Max(p => p.Y):0.#}, {all.Max(p => p.Z):0.#}) object units");
            foreach (var grp in tris.GroupBy(t => (t.Texture, t.Frame, t.Flags)).OrderBy(x => x.Key.Texture))
                Console.WriteLine($"  texture {grp.Key.Texture} frame {grp.Key.Frame} flags 0x{grp.Key.Flags:X}: {grp.Count()} triangles");
            return 0;
        }

        static int Objects(string gamedata, int map, string[] opts)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            NeedMap(game, map);
            bool props = opts.Contains("--props");
            int type = -1;
            int ti = Array.IndexOf(opts, "--type");
            if (ti >= 0 && ti + 1 < opts.Length) type = int.Parse(opts[ti + 1]);
            var kinds = new List<U9.Formats.Objects.ObjectFileKind>();
            if (!opts.Contains("nonfixed")) kinds.Add(U9.Formats.Objects.ObjectFileKind.Fixed);
            if (!opts.Contains("fixed")) kinds.Add(U9.Formats.Objects.ObjectFileKind.Nonfixed);
            string typenames = Directory.EnumerateFiles(game.StaticFolder, "typename.flx", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault();
            var names = typenames != null ? U9.Formats.Objects.TypeNames.Load(typenames) : null;
            foreach (var kind in kinds)
            {
                bool fixd = kind == U9.Formats.Objects.ObjectFileKind.Fixed;
                string folder = fixd ? game.StaticFolder : Path.Combine(game.Root, "runtime");
                string file = Directory.EnumerateFiles(folder, (fixd ? "fixed." : "nonfixed.") + map, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault();
                if (file == null) continue;
                var m = U9.Formats.Objects.ObjectMap.Load(file, kind);
                foreach (var o in m.Objects)
                {
                    if (o.Removed || (type >= 0 && o.Type != type)) continue;
                    string line = $"{(fixd ? "fixed" : "nonfixed")} @{o.FileOffset:X6} type {o.Type,5} at {o.PointX,8:F2} {o.PointRow,8:F2} z {o.Z,5}";
                    if (!fixd) line += $" link {o.Link,5} model {o.Model,5}";
                    var q = o.Rotation;
                    if (q.W < 0.99999f) line += $" rot ({q.X:0.###}, {q.Y:0.###}, {q.Z:0.###}, {q.W:0.###})";
                    string n = names?[o.Type];
                    if (n != null) line += "  " + n;
                    Console.WriteLine(line);
                    if (props && !fixd && o.PropertyOffset != 0)
                        foreach (var p in m.PropertiesOf(o))
                            Console.WriteLine($"      {p}");
                    if (opts.Contains("--contents") && !fixd)
                        foreach (var c in m.ContentsOf(o))
                            Console.WriteLine($"      inside: type {c.Type} {names?[c.Type]}");
                }
            }
            return 0;
        }

        /// <summary>A wrong number must not pass for an empty map.</summary>
        static void NeedMap(GameFolder game, int map)
        {
            if (new[] { $"static/terrain.{map}", $"static/fixed.{map}", $"runtime/nonfixed.{map}" }.All(f => U9.Mods.GamePaths.Find(game.Root, f) == null)) throw new IOException($"no map {map} in {game.Root}");
        }

        /// <summary>A file of the game that a command cannot do without.</summary>
        internal static string Need(GameFolder game, string file) => U9.Mods.GamePaths.Find(game.Root, file) ?? throw new IOException($"no {file} in {game.Root}");

        static int Links(string gamedata, int map)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            NeedMap(game, map);
            var any = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string triggers = Directory.EnumerateFiles(game.StaticFolder, "triggers.flx", any).FirstOrDefault() ?? throw new IOException("no static/TRIGGERS.FLX");
            var links = new MapLinks(U9.Formats.Triggers.TriggerScripts.Load(triggers), n =>
                Directory.EnumerateFiles(Path.Combine(game.Root, "runtime"), "nonfixed." + n, any).Select(f => U9.Formats.Objects.ObjectMap.Load(f, U9.Formats.Objects.ObjectFileKind.Nonfixed)).FirstOrDefault());
            foreach (var l in links.From(map))
                Console.WriteLine($"zone type {l.Zone.Type} at {l.Zone.PointX:F2} {l.Zone.PointRow:F2} z {l.Zone.Z} to map {l.DestinationMap} link {l.DestinationLink} script {l.TriggerSlot}" +
                                  (l.Arrival is { } a ? $" arrives {a.PointX:F2} {a.PointRow:F2} z {a.Object.Z}" : " arrives nowhere"));
            return 0;
        }

        /// <summary>The trigger language's names: the game's, the shipped names file, the editor user's names file.</summary>
        internal static (U9.Formats.Triggers.TriggerScripts Scripts, U9.Formats.Triggers.Language.TriggerNames Names) ScriptSetup(string gamedata)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            var opt = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string F(string n) => Directory.EnumerateFiles(game.StaticFolder, n, opt).FirstOrDefault() ?? throw new IOException($"no {n} in {game.StaticFolder}");
            var names = U9.Formats.Triggers.Language.TriggerNames.Build(
                U9.Formats.Objects.TypeNames.Load(F("typename.flx")), U9.Formats.Models.TypeTable.Load(F("types.dat")),
                U9.Formats.Saves.StoryFlagNames.Load(U9.Mods.GamePaths.FindExe(game.Root)),
                Path.Combine(AppContext.BaseDirectory, "names", "trigger-names.txt"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "U9Editor", "trigger-names.txt"));
            foreach (var p in names.Problems) Console.Error.WriteLine("names: " + p);
            var maps = game.Maps().Select(m => m.Number).ToHashSet();
            names.HasMap = maps.Contains;
            return (U9.Formats.Triggers.TriggerScripts.Load(F("triggers.flx")), names);
        }

        static int ScriptPrint(string gamedata, int slot)
        {
            var (scripts, names) = ScriptSetup(gamedata);
            if (!scripts.IsUsed(slot)) { Console.Error.WriteLine($"script {slot} is not used"); return 1; }
            Console.Write(U9.Formats.Triggers.Language.TriggerPrinter.Print(scripts[slot], names, slot));
            return 0;
        }

        static int ScriptCompile(string gamedata, int slot, string file)
        {
            var (scripts, names) = ScriptSetup(gamedata);
            var r = U9.Formats.Triggers.Language.TriggerCompiler.Compile(File.ReadAllText(file), names, slot);
            foreach (var d in r.Diagnostics) Console.Error.WriteLine($"{file}:{d}");
            if (!r.Ok) return 1;
            scripts.Set(slot, r.Ops);
            SafeFiles.KeepCopy(scripts.Path);
            scripts.Save();
            Console.WriteLine($"script {slot}: {r.Ops.Length - 1} ops written to {scripts.Path}");
            return 0;
        }

        static int OrbitScene(string[] a)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var game = GameFolder.TryOpen(a[1]) ?? throw new IOException("not a game folder: " + a[1]);
            int map = int.Parse(a[2]);
            float x = float.Parse(a[3], ci), row = float.Parse(a[4], ci), radius = float.Parse(a[6], ci), seconds = float.Parse(a[9], ci);
            int z = int.Parse(a[5]), height = int.Parse(a[7]), count = int.Parse(a[8]);
            int zx = (int)Math.Round(double.Parse(a[10], ci) * 128), zy = (int)Math.Round(double.Parse(a[11], ci) * 128);
            var opt = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string fxPath = Directory.EnumerateFiles(game.StaticFolder, "fixed." + map, opt).First();
            string nfPath = Directory.EnumerateFiles(Path.Combine(game.Root, "runtime"), "nonfixed." + map, opt).First();
            var t = U9.Formats.Terrain.TerrainMap.Load(Directory.EnumerateFiles(game.StaticFolder, "terrain." + map, opt).First());
            var space = new MapSpace(t.Width, t.Height);
            var fx = U9.Formats.Objects.ObjectMap.Load(fxPath, U9.Formats.Objects.ObjectFileKind.Fixed);
            var nf = U9.Formats.Objects.ObjectMap.Load(nfPath, U9.Formats.Objects.ObjectFileKind.Nonfixed);
            var ed = new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, null), space, new TerrainRaster(t)) { Terrain = t };
            if (ed.PrepareFiles(game.Root) is string repaired) Console.WriteLine("repaired what an older version had saved: " + repaired);
            ed.Scripts = U9.Formats.Triggers.TriggerScripts.Load(Directory.EnumerateFiles(game.StaticFolder, "triggers.flx", opt).First());
            // a trigger zone to copy: a map change zone of this map or of Britannia
            bool ok(U9.Formats.Objects.MapObject o) => o.Type == 1111 && o.Map.PropertiesOf(o).Any(p => p.Id == U9.Formats.Objects.PropertySegment.OoTrigger)
                                                       && o.Map.PropertiesOf(o).Any(p => p.Id == U9.Formats.Objects.PropertySegment.TriggerArea);
            var zone = nf.Objects.FirstOrDefault(ok) ?? throw new IOException("no trigger zone on this map to copy");
            var seg = nf.Data.AsSpan(nf.DataStart + zone.PropertyOffset, 16).ToArray();
            int gz = a.Length > 12 ? int.Parse(a[12]) : ed.GroundZ(zx, zy);     // default: on the terrain
            var made = ed.NewOrbitScene(zone.Raw, seg, zx, zy, gz, x, row, z, radius, height, count, seconds);
            var scene = Cutscenes.Find(ed.Nonfixed, ed.Scripts, space).First(p => p.Starter == made.Source);
            Console.WriteLine($"zone at ({zx / 128.0:0.##}, {zy / 128.0:0.##}) z {gz}: {scene}");
            foreach (var s in scene.Shots) Console.WriteLine($"   {s}   {s.Point.Pose}");
            foreach (var w in ed.Save(fxPath, nfPath)) Console.WriteLine("wrote " + w);
            return 0;
        }

        /// <summary>A map's editor from the game folder, for the commands that edit and save: editor, fixed and nonfixed paths.</summary>
        static (MapEditor Editor, string Fixed, string Nonfixed) OpenMap(GameFolder game, int map) => MapFiles.Open(game, map, Console.WriteLine);

        static int Sample(string[] a)
        {
            SampleAdventure.Build(a[1], Path.Combine(AppContext.BaseDirectory, "names", "trigger-names.txt"), Console.WriteLine, a.Length > 2 ? a[2] : null);
            return 0;
        }

        static int PrefabCopy(string[] a)
        {
            var game = GameFolder.TryOpen(a[1]) ?? throw new IOException("not a game folder: " + a[1]);
            int map = int.Parse(a[2]), x0 = int.Parse(a[3]), y0 = int.Parse(a[4]), x1 = int.Parse(a[5]), y1 = int.Parse(a[6]);
            int margin = 3; bool ground = true;
            for (int i = 8; i < a.Length; i++)
            {
                if (a[i] == "--margin" && i + 1 < a.Length) margin = int.Parse(a[++i]);
                else if (a[i] == "--no-ground") ground = false;
                else throw new ArgumentException("unknown option " + a[i]);
            }
            var (ed, _, _) = OpenMap(game, map);
            var inside = ed.Objects.All.Where(o => o.Source.MapX >= x0 * 128 && o.Source.MapX <= x1 * 128 && o.Source.MapY >= y0 * 128 && o.Source.MapY <= y1 * 128).ToList();
            var p = Prefab.Copy(ed, inside, margin, ground);
            p.Save(a[7]);
            Console.WriteLine($"{p.Name}: {p.Describe()} -> {a[7]}");
            return 0;
        }

        static int PrefabPaste(string[] a)
        {
            var game = GameFolder.TryOpen(a[1]) ?? throw new IOException("not a game folder: " + a[1]);
            int map = int.Parse(a[2]), x = int.Parse(a[3]), row = int.Parse(a[4]), turns = 0;
            var opt = new PasteOptions();
            for (int i = 6; i < a.Length; i++)
            {
                switch (a[i])
                {
                    case "--turn" when i + 1 < a.Length: turns = int.Parse(a[++i]); break;
                    case "--ground" when i + 1 < a.Length:
                        opt.Ground = a[++i] switch { "none" => PrefabGround.None, "heights" => PrefabGround.Heights, "textures" => PrefabGround.HeightsAndTextures, var v => throw new ArgumentException("--ground none|heights|textures, not " + v) };
                        break;
                    case "--keep-heights": opt.FitHeights = false; break;
                    case "--no-blend": opt.BlendEdge = false; break;
                    case "--keep-links": opt.NewLinks = false; break;
                    case "--share-scripts": opt.CopyScripts = false; break;
                    case "--clear": opt.ClearArea = true; break;
                    case "--together": opt.ObjectsFollowGround = false; break;
                    default: throw new ArgumentException("unknown option " + a[i]);
                }
            }
            var p = Prefab.Load(a[5]).Turned(turns);
            var (ed, fxPath, nfPath) = OpenMap(game, map);
            var r = ed.PastePrefab(p, x, row, opt);
            Console.WriteLine($"pasted {r.Objects.Count} objects of {p.Name} at ({x}, {row}), turned {turns * 90}°" +
                              (r.GroundPasted ? $", ground fitted by {r.HeightOffset}" : "") + (r.LinkShift != 0 ? $", links +{r.LinkShift}" : "") +
                              (r.Slots.Count > 0 ? ", scripts " + string.Join(", ", r.Slots.Select(kv => $"{kv.Key}->{kv.Value}")) : "") +
                              (r.Skipped > 0 ? $", {r.Skipped} left out" : "") + (r.People > 0 ? $", {r.People} unique characters left out" : "") + (r.Cleared > 0 ? $", {r.Cleared} cleared" : ""));
            foreach (var n in r.Notes) Console.WriteLine("  " + n);
            foreach (var w in ed.Save(fxPath, nfPath)) Console.WriteLine("wrote " + w);
            return 0;
        }

        static int CameraPointSet(string[] a)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var game = GameFolder.TryOpen(a[1]) ?? throw new IOException("not a game folder: " + a[1]);
            int map = int.Parse(a[2]), link = int.Parse(a[3]);
            double x = double.Parse(a[4], ci), row = double.Parse(a[5], ci);
            int z = int.Parse(a[6]);
            float heading = float.Parse(a[7], ci), pitch = float.Parse(a[8], ci);
            int distance = a.Length > 9 ? int.Parse(a[9]) : -1;
            string file = Directory.EnumerateFiles(Path.Combine(game.Root, "runtime"), "nonfixed." + map, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault()
                          ?? throw new IOException($"map {map} has no nonfixed file");
            var m = U9.Formats.Objects.ObjectMap.Load(file, U9.Formats.Objects.ObjectFileKind.Nonfixed);
            var points = m.Objects.Where(o => !o.Removed && o.Type == CameraPoint.Type && o.Link == link).ToList();
            if (points.Count == 0) { Console.Error.WriteLine($"no camera point with link {link} on map {map}"); return 1; }
            foreach (var o in points)
            {
                o.MoveTo((int)Math.Round(x * 128), (int)Math.Round(row * 128), z + CameraPoint.PivotDrop);
                o.SetRotation(CameraPoint.RotationFor(heading, pitch));
                var d = m.PropertiesOf(o).FirstOrDefault(p => p.Id == U9.Formats.Objects.PropertySegment.MiscUsecode1);
                if (distance >= 0 && d != null) m.SetProperty(o, d, distance, d.B);
                Console.WriteLine($"camera point {link}: {new CameraPoint(o, new MapSpace(1024, 1024)).Pose}");
            }
            SafeFiles.KeepCopy(file);
            SafeFiles.Write(file, m.Data);
            return 0;
        }

        static (U9.Formats.Objects.ObjectMap, U9.Formats.Triggers.TriggerScripts, MapSpace, SceneFiles, SceneWorld) SceneWorldOf(string gamedata, int map)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            var opt = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive };
            string file = Directory.EnumerateFiles(Path.Combine(game.Root, "runtime"), "nonfixed." + map, opt).FirstOrDefault()
                          ?? throw new IOException($"map {map} has no nonfixed file");
            var nonfixed = U9.Formats.Objects.ObjectMap.Load(file, U9.Formats.Objects.ObjectFileKind.Nonfixed);
            var scripts = U9.Formats.Triggers.TriggerScripts.Load(Directory.EnumerateFiles(game.StaticFolder, "triggers.flx", opt).First());
            var entry = game.Maps().FirstOrDefault(m => m.Number == map);
            var space = new MapSpace(entry?.Width ?? 1024, entry?.Height ?? 1024);
            var files = new SceneFiles(game.Root);
            var world = files.World(map, nonfixed, scripts, space, U9.Formats.Models.TypeTable.Load(Directory.EnumerateFiles(game.StaticFolder, "types.dat", opt).First()));
            return (nonfixed, scripts, space, files, world);
        }

        static int SceneSound(string gamedata, int map, int number, string wav)
        {
            var (nonfixed, scripts, space, files, world) = SceneWorldOf(gamedata, map);
            var paths = Cutscenes.Find(nonfixed, scripts, space);
            if (number < 0 || number >= paths.Count) throw new ArgumentException($"map {map} has {paths.Count} scenes");
            var run = SceneRun.Of(paths[number], world);
            var path = new CameraPath { Starter = paths[number].Starter, StarterScript = paths[number].StarterScript, StarterSlot = paths[number].StarterSlot };
            path.Shots.AddRange(run.Shots);
            var track = new SceneSoundtrack(run, path, world, files, Math.Max(path.TotalMs, run.EndMs));
            foreach (var (ms, name, volume) in track.Heard.OrderBy(h => h.Ms)) Console.WriteLine($"{ms / 1000,6:0.0} s  {name}  (volume {volume * 100:0}%)");
            File.WriteAllBytes(wav, track.Wav(0));
            return 0;
        }

        static int SceneDo(string[] a)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var game = GameFolder.TryOpen(a[1]) ?? throw new IOException("not a game folder: " + a[1]);
            int map = int.Parse(a[2]), number = int.Parse(a[3]), ms = (int)Math.Round(double.Parse(a[4], ci) * 1000), who = int.Parse(a[5]);
            var (ed, fxPath, nfPath) = OpenMap(game, map);
            var paths = Cutscenes.Find(ed.Nonfixed, ed.Scripts, ed.Space);
            if (number < 0 || number >= paths.Count) throw new ArgumentException($"map {map} has {paths.Count} scenes");
            var types = U9.Formats.Models.TypeTable.Load(Directory.EnumerateFiles(game.StaticFolder, "types.dat", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).First());
            var run = SceneRun.Of(paths[number], new SceneFiles(game.Root).World(map, ed.Nonfixed, ed.Scripts, ed.Space, types, (x, y) => ed.GroundZ(x, y)));
            if (ms < 0 || ms > Math.Max(paths[number].TotalMs, run.EndMs)) throw new ArgumentException($"the scene lasts {Math.Max(paths[number].TotalMs, run.EndMs) / 1000.0:0.0} s");
            var ask = a[6] switch
            {
                "gesture" when a.Length == 8 => SceneAsk.Do(who, SceneAction.Gesture, int.Parse(a[7])),
                "turn" when a.Length == 8 => SceneAsk.Do(who, SceneAction.Turn, int.Parse(a[7])),
                "pray" when a.Length == 7 => SceneAsk.Do(who, SceneAction.Pray),
                "say" when a.Length == 8 => SceneAsk.Say(who, int.Parse(a[7])),
                "walk" when a.Length == 9 => ed.AskToPlace(run, who, SceneAction.Walk, (int)(double.Parse(a[7], ci) * 128), (int)(double.Parse(a[8], ci) * 128), ms),
                _ => throw new ArgumentException("gesture N, walk X ROW, turn LINK, say N or pray"),
            };
            ed.AddSceneAction(paths[number], ask, ms);
            foreach (var w in ed.Save(fxPath, nfPath)) Console.WriteLine("wrote " + w);
            return 0;
        }

        static int Scenes(string gamedata, int map)
        {
            var (nonfixed, scripts, space, files, world) = SceneWorldOf(gamedata, map);
            var paths = Cutscenes.Find(nonfixed, scripts, space);
            Console.WriteLine($"map {map}: {nonfixed.Objects.Count(o => o.Type == CameraPoint.Type)} camera points, {paths.Count} scenes");
            foreach (var p in paths)
            {
                Console.WriteLine(p);
                foreach (var s in p.Shots)
                    Console.WriteLine($"   {s}   {s.Point.Pose}   (script {s.Slot} op {s.OpIndex}{(s.Also.Length > 0 ? "; also " + s.Also : "")})");
                var run = SceneRun.Of(p, world);
                if (!run.CameraAgrees(p)) Console.WriteLine($"   played, the camera takes {run.Shots.Count} of these moves: the scripts' tests leave out the rest");
                foreach (var x in run.Actions.Where(x => x.Command != SceneAction.Talk))
                    Console.WriteLine($"   {x.Ms / 1000.0,5:0.0} s  {(x.Who == 0 ? "The Avatar" : files.SpeakerName(x.Who))} {SceneAction.Describe(x.Command, x.Op.B, files.Animation)} (script {x.Slot} op {x.OpIndex})");
                foreach (var l in run.Lines)
                    Console.WriteLine($"   {l.StartMs / 1000.0,5:0.0} s  {files.SpeakerName(l.Speaker)} says line {l.Line} ({(l.EndMs - l.StartMs) / 1000.0:0.0} s): {files.Line(l.Line)}");
                foreach (var e in run.Events.Where(e => e.Kind != SceneEventKind.Talk))
                    Console.WriteLine($"   {e.Ms / 1000.0,5:0.0} s  {(e.Kind == SceneEventKind.Other ? e.Text : e.Kind.ToString().ToLowerInvariant())} {e.Value}{(e.Actor?.Source is { } o ? $" from type {o.Type} link {o.Link}" : "")}");
                foreach (var a in run.Actors.Where(a => a.Touched && a.Source != null))
                    Console.WriteLine($"   takes part: type {a.Source.Type} link {a.Source.Link}");
            }
            return 0;
        }

        static int FlxInfo(string path)
        {
            using var a = FlxArchive.Open(path);
            var used = a.UsedIndices().ToList();
            long total = used.Sum(i => (long)a.LengthOf(i));
            Console.WriteLine($"{Path.GetFileName(path)}: {a.Count} slots, {used.Count} used, {total} bytes of records, version {a.Version}");
            foreach (int i in used) Console.WriteLine($"{i,6} {a.LengthOf(i),10}");
            return 0;
        }

        static int FlxUnpack(string path, string outDir)
        {
            Directory.CreateDirectory(outDir);
            using var a = FlxArchive.Open(path);
            int n = 0;
            foreach (int i in a.UsedIndices())
            {
                File.WriteAllBytes(Path.Combine(outDir, $"{i:D5}.bin"), a.Read(i));
                n++;
            }
            Console.WriteLine($"wrote {n} records to {outDir}");
            return 0;
        }

        static int TerrainInfo(string path)
        {
            var t = TerrainMap.Load(path);
            Console.WriteLine($"name:        {t.Name}");
            Console.WriteLine($"size:        {t.Width} x {t.Height} points, {t.TilesX} x {t.TilesY} tiles");
            Console.WriteLine($"water level: {t.WaterLevel} (point height {t.WaterHeight})");
            Console.WriteLine($"waves:       {t.WaveAmplitude}");
            Console.WriteLine($"flags:       0x{t.Flags:X}");
            Console.WriteLine($"chunks:      {t.Chunks.Count} ({t.TileChunks.Distinct().Count()} used by tiles)" +
                              (t.DeclaredChunkCount.HasValue ? $", header says {t.DeclaredChunkCount}" : ""));
            if (t.TrailingData.Length > 0) Console.WriteLine($"trailing:    {t.TrailingData.Length} bytes after the last chunk");
            if (t.Width > 0)
            {
                int min = int.MaxValue, max = int.MinValue, holes = 0;
                var textures = new Dictionary<int, int>();
                for (int y = 0; y < t.Height; y++)
                    for (int x = 0; x < t.Width; x++)
                    {
                        var p = t.GetPoint(x, y);
                        min = Math.Min(min, p.Height); max = Math.Max(max, p.Height);
                        if (p.Hole) holes++;
                        textures[p.Texture] = textures.TryGetValue(p.Texture, out int c) ? c + 1 : 1;
                    }
                Console.WriteLine($"heights:     {min}..{max}, {holes} hole points, {textures.Count} textures used");
                Console.WriteLine("top textures: " + string.Join(", ", textures.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}x{kv.Value}")));
            }
            return 0;
        }

        static int TerrainHeightmap(string path, string outPng)
        {
            var t = TerrainMap.Load(path);
            if (t.Width == 0) { Console.Error.WriteLine("map has no terrain"); return 1; }
            int min = int.MaxValue, max = int.MinValue;
            for (int y = 0; y < t.Height; y++)
                for (int x = 0; x < t.Width; x++) { int h = t.GetPoint(x, y).Height; min = Math.Min(min, h); max = Math.Max(max, h); }
            var px = new byte[t.Width * t.Height];
            float range = Math.Max(1, max - min);
            for (int y = 0; y < t.Height; y++)
                for (int x = 0; x < t.Width; x++)
                    px[x + y * t.Width] = (byte)((t.GetPoint(x, y).Height - min) * 255 / range);
            PngWriter.WriteGray(outPng, t.Width, t.Height, px);
            Console.WriteLine($"wrote {outPng} ({t.Width}x{t.Height}, heights {min}..{max})");
            return 0;
        }

        static int ExportWeb(string[] args)
        {
            var game = GameFolder.TryOpen(args[1]);
            if (game == null) { Console.Error.WriteLine($"{args[1]} is not an Ultima IX folder (no static/terrain.*)"); return 1; }
            var o = new WebExportOptions();
            for (int i = 3; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--maps" when i + 1 < args.Length: o.Maps = args[++i].Split(',').Select(int.Parse).ToArray(); break;
                    case "--texture-max" when i + 1 < args.Length: o.TextureMax = int.Parse(args[++i]); break;
                    case "--no-models": o.Models = false; break;
                    default: return Usage();
                }
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var report = WebExport.Run(game, args[2], o, Console.WriteLine);
            Console.WriteLine();
            Console.Write(report);
            Console.WriteLine($"{sw.Elapsed.TotalSeconds:F1} s");
            return report.Problems.Count == 0 ? 0 : 3;
        }

        static int BitmapFrames(string flx, int record, string outPng)
        {
            using var a = U9.Formats.Flx.FlxArchive.Open(flx);
            var rec = a.Read(record);
            int n = U9.Formats.Bitmaps.Bitmap16.FrameCount(rec);
            var frames = new List<U9.Formats.Bitmaps.BitmapFrame>();
            for (int i = 0; i < n; i++) frames.Add(U9.Formats.Bitmaps.Bitmap16.ReadFrame(rec, i));
            int gap = 4, w = 0, h = 0;
            foreach (var f in frames) { w += f.Width + gap; h = Math.Max(h, f.Height); }
            var px = new byte[w * h * 3];
            int x0 = 0;
            foreach (var f in frames)
            {
                for (int y = 0; y < f.Height; y++)
                    for (int x = 0; x < f.Width; x++)
                        for (int c = 0; c < 3; c++) px[(x0 + x + y * w) * 3 + c] = f.Rgba[(x + y * f.Width) * 4 + c];
                x0 += f.Width + gap;
            }
            PngWriter.WriteRgb(outPng, w, h, px);
            Console.WriteLine($"wrote {outPng}: {n} frames");
            return 0;
        }

        static int TerrainTextures(string path, string outPng)
        {
            var t = TerrainMap.Load(path);
            if (t.Width == 0) { Console.Error.WriteLine("map has no terrain"); return 1; }
            var px = new byte[t.Width * t.Height * 3];
            for (int y = 0; y < t.Height; y++)
                for (int x = 0; x < t.Width; x++)
                {
                    var p = t.GetPoint(x, y);
                    uint h = (uint)p.Texture * 2654435761u;
                    int shade = 128 + p.Height * 127 / TerrainPoint.MaxHeight;
                    int o = (x + y * t.Width) * 3;
                    px[o] = (byte)(((h >> 24) & 0xFF) * shade / 255);
                    px[o + 1] = (byte)(((h >> 16) & 0xFF) * shade / 255);
                    px[o + 2] = (byte)(((h >> 8) & 0xFF) * shade / 255);
                    if (p.Hole) { px[o] = 255; px[o + 1] = 0; px[o + 2] = 255; }
                }
            PngWriter.WriteRgb(outPng, t.Width, t.Height, px);
            Console.WriteLine($"wrote {outPng}");
            return 0;
        }
    }
}
