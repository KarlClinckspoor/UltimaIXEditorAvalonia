using System;
using System.IO;
using System.Linq;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>u9 keys: Map > Keys and locks, without the window.</summary>
    static class KeyCommand
    {
        /// <summary>u9 flags: Game > Quests and story flags, without the window and without conversations.</summary>
        public static int Flags(string gamedata, int flag)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            var names = U9.Formats.Saves.StoryFlagNames.Load(GamePaths.FindExe(game.Root));
            var found = new FlagUses(game.Maps().Select(m => (m.Number, GamePaths.Find(game.Root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)),
                TriggerScripts.Load(GamePaths.Find(game.Root, "static/triggers.flx")), Array.Empty<(string, int, TalkFile)>());
            if (flag < 0)
                foreach (int f in found.Flags) Console.WriteLine($"{f} {(names.TryGetValue(f, out var n) ? n : "")}: set in {found.Of(f).Count(u => u.Kind != FlagUseKind.Asks)}, asked in {found.Of(f).Count(u => u.Kind == FlagUseKind.Asks)}; together with {string.Join(" ", found.Beside(f))}");
            else
                foreach (var u in found.Of(flag)) Console.WriteLine(FormattableString.Invariant($"{u.Kind.ToString().ToLowerInvariant()}: script {u.Script}{(u.Object != null ? $", map {u.Map} type {u.Object.Type} at ({u.Object.PointX:0.#}, {u.Object.PointRow:0.#}) link {u.Object.Link}" : ", no object")}"));
            return 0;
        }

        /// <summary>u9 shops: Game > Shops, without the window.</summary>
        public static int Shops(string gamedata, int list)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            var books = U9.Formats.Books.BookTexts.Load(U9.Formats.Books.BookTexts.FilesIn(game.StaticFolder).First());
            foreach (var l in ShopList.All(books).Where(l => list == 0 || l.Number == list))
            {
                var who = Merchant.All.Where(m => m.List == l.Number).ToList();
                Console.WriteLine($"{l.Number}: {(who.Count > 0 ? string.Join("; ", who) : "nobody, " + l.Title)}; {l.Items.Count} things");
                if (list != 0) foreach (var i in l.Items) Console.WriteLine("  " + i);
            }
            return 0;
        }

        public static int Run(string gamedata, string[] args)
        {
            var game = GameFolder.TryOpen(gamedata) ?? throw new IOException("not a game folder: " + gamedata);
            int at = Array.IndexOf(args, "--map"), map = at >= 0 && at + 1 < args.Length ? int.Parse(args[at + 1]) : -1;
            var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            var names = GamePaths.Find(game.Root, "static/typename.flx") is { } tn ? TypeNames.Load(tn) : null;
            var all = new KeysAndLocks(game.Maps().Select(m => (m.Number, GamePaths.Find(game.Root, $"runtime/nonfixed.{m.Number}") is { } p ? ObjectMap.Load(p, ObjectFileKind.Nonfixed) : null)), types,
                TriggerScripts.Load(GamePaths.Find(game.Root, "static/triggers.flx")));
            string Name(MapObject o) => $"{names?[o.Type] ?? "type"} ({o.Type})";
            foreach (var x in all.Locks.Concat(all.Keys).Where(x => map < 0 || x.Map == map))
                Console.WriteLine(FormattableString.Invariant($"{(x.IsKey ? "key " : "lock")} map {x.Map} at ({x.Owner.PointX:0.#}, {x.Owner.PointRow:0.#}) link {x.Link}: {Name(x.Object)}{(x.Inside ? " in " + Name(x.Owner) : "")}; fits {all.Fitting(x).Count}{(all.ByScript(x) ? ", or a script opens it" : "")}"));
            Console.WriteLine($"{all.Locks.Count} locked, {all.Locks.Count(l => all.Fitting(l).Count == 0)} of them without a key ({all.Locks.Count(l => all.Fitting(l).Count == 0 && all.ByScript(l))} opened by a script); {all.Keys.Count} keys, {all.Keys.Count(k => all.Fitting(k).Count == 0)} that fit nothing");
            return 0;
        }
    }
}
