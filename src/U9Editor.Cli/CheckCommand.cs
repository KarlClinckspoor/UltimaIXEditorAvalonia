using System;
using System.IO;
using System.Linq;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>u9 check: Map > Check for problems, without the window.</summary>
    static class CheckCommand
    {
        public static int Run(string gamedata, string[] args)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            int at = Array.IndexOf(args, "--map"), map = at >= 0 && at + 1 < args.Length ? int.Parse(args[at + 1]) : -1;
            bool shipped = args.Contains("--original");
            var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            var names = GamePaths.Find(game.Root, "static/typename.flx") is { } tn ? TypeNames.Load(tn) : null;
            using var sap = FlxArchive.Open(GamePaths.Find(game.Root, "static/sappear.flx"));
            var (now, original) = ProblemCheck.Read(game);
            var found = ProblemCheck.New(now, shipped ? new CheckedGame { Objects = (_, _) => null } : original, shipped ? null : new PieceLibrary(types, m => m < sap.Count ? sap.Read(m) : null), names)
                .Where(p => map < 0 || p.Map == map).ToList();
            foreach (var p in found) Console.WriteLine(p);
            Console.WriteLine(shipped ? $"{found.Count} found, those of the original game too, without open ends"
                : found.Count == 0 ? "nothing found. That is no proof: only the faults this knows are looked for" : $"{found.Count} found; what the original game has too is left out");
            return 0;
        }
    }
}
