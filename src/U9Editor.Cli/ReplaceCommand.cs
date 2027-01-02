using System;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>u9 replace: Edit > Replace its type, without the window.</summary>
    static class ReplaceCommand
    {
        static readonly EnumerationOptions Eo = new() { MatchCasing = MatchCasing.CaseInsensitive };

        public static int Run(string gamedata, string where, int from, int to, string[] args)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            string F(string folder, string name) => Directory.EnumerateFiles(folder, name, Eo).FirstOrDefault();
            var types = TypeTable.Load(Program.Need(game, "static/types.dat"));
            string npc = F(Path.Combine(game.Root, "runtime"), "npc.flx");
            NpcTable people = npc == null ? null : NpcTable.Load(npc);
            using var sap = FlxArchive.Open(Program.Need(game, "static/sappear.flx"));
            if (MapEditor.ReplaceWarning(new PieceLibrary(types, m => m < sap.Count ? sap.Read(m) : null), from, to) is string warning) Console.WriteLine("note: " + warning);
            var templates = new ObjectTemplates(game.Root);
            bool dry = args.Contains("--dry-run");
            int all = 0;
            foreach (var m in game.Maps().Where(m => where == "all" || m.Number == int.Parse(where)))
            {
                string fx = F(game.StaticFolder, "fixed." + m.Number), nf = F(Path.Combine(game.Root, "runtime"), "nonfixed." + m.Number);
                var (fixedMap, nonfixed) = (Open(fx, ObjectFileKind.Fixed), Open(nf, ObjectFileKind.Nonfixed));
                var these = new[] { fixedMap, nonfixed }.Where(f => f != null).SelectMany(f => f.Objects).Where(o => o.Type == from).ToList();
                if (these.Count == 0) continue;
                var land = TerrainMap.Load(m.TerrainPath);
                var space = new MapSpace(land.Width, land.Height);
                var ed = new MapEditor(m.Number, fixedMap, nonfixed, SceneObjects.Build(fixedMap, nonfixed, space, null), space, new TerrainRaster(land)) { Terrain = land, Types = types, Templates = templates, Characters = people };
                ed.PrepareFiles(game.Root);
                ed.LoadGroups(game.Root);
                int n = ed.ReplaceType(these, to);
                all += n;
                Console.WriteLine($"map {m.Number}: {n} replaced{(n < these.Count ? $", {these.Count - n} left as they are: the game keeps them itself" : "")}");
                if (!dry && n > 0) foreach (string w in ed.Save(fx, nf)) Console.WriteLine("  wrote " + w);
            }
            Console.WriteLine($"{all} objects of type {from} are type {to} now{(dry ? " (nothing was written)" : "")}");
            return 0;
        }

        static ObjectMap Open(string file, ObjectFileKind kind) => file == null ? null : ObjectMap.Load(file, kind);
    }
}
