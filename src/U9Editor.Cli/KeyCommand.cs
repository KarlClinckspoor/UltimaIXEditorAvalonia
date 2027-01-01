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
