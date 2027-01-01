using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Objects;
using U9.Mods;
using U9Editor.Core;

namespace U9Editor.Cli
{
    /// <summary>Pieces of the user's own: .glb files as new types of a game folder.</summary>
    static class PieceCommands
    {
        public static int List(string root)
        {
            var all = new OwnPieces(root).All;
            foreach (var p in all) Console.WriteLine($"{p.Type,5}  {p.Name}  (model {p.Model}{(p.Textures.Length > 0 ? ", textures " + string.Join(" ", p.Textures) : "")}, like {p.Like}){(p.Source != null ? "  " + p.Source : "")}");
            if (all.Count == 0) Console.WriteLine("no pieces of your own in this game folder");
            return 0;
        }

        /// <summary>Adds files, or all in a folder; one whose name is there already is read again.</summary>
        public static int Add(string[] a)
        {
            var files = new List<string>();
            int like = 3931;
            string name = null, at = null;
            for (int i = 2; i < a.Length; i++)
                if (a[i] is "--like" or "--name" or "--at")
                {
                    if (i + 1 == a.Length) return Wrong($"{a[i]} needs a value");
                    string v = a[++i];
                    if (a[i - 1] == "--like") like = int.Parse(v, CultureInfo.InvariantCulture); else if (a[i - 1] == "--name") name = v; else at = v;
                }
                else if (Directory.Exists(a[i])) files.AddRange(Directory.EnumerateFiles(a[i], "*.glb").Order(StringComparer.OrdinalIgnoreCase));
                else files.Add(a[i]);
            if (files.Count == 0) return Wrong("no .glb file named");
            if (name != null && files.Count > 1) return Wrong("--name is for one file");
            var place = at?.Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            if (place != null && place.Length is not (3 or 4)) return Wrong("--at takes MAP,X,Y or MAP,X,Y,TURN");

            var game = GameFolder.TryOpen(a[1]) ?? throw new InvalidDataException("not a game folder: " + a[1]);
            var on = new HashSet<int>();
            foreach (var m in game.Maps())
                foreach (var (kind, path) in new[] { (ObjectFileKind.Fixed, $"static/fixed.{m.Number}"), (ObjectFileKind.Nonfixed, $"runtime/nonfixed.{m.Number}") })
                    if (GamePaths.Find(game.Root, path) is { } p && File.Exists(p)) on.UnionWith(ObjectMap.Load(p, kind).Objects.Select(o => o.Type));
            var (ed, fixedPath, nonfixedPath) = MapFiles.Open(game, place != null ? (int)place[0] : game.Maps()[0].Number, Console.WriteLine);
            ed.Types ??= U9.Formats.Models.TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
            ed.TypeNames ??= TypeNames.Load(GamePaths.Find(game.Root, "static/typename.flx"));
            using var models = new ModelStore(GamePaths.Find(game.Root, "static/sappear.flx"));
            using var textures = new TextureStore(game.StaticFolder);
            (ed.ModelFile, ed.TextureFile, ed.Pieces) = (models, textures, new OwnPieces(game.Root));
            foreach (string f in files)
            {
                string called = name ?? Path.GetFileNameWithoutExtension(f);
                var read = PieceFile.Read(File.ReadAllBytes(f));
                var had = ed.Pieces.All.Find(p => p.Name.Equals(called, StringComparison.OrdinalIgnoreCase));
                var piece = had != null ? ed.UpdatePiece(had, read, Path.GetFullPath(f)) : ed.AddPiece(read, called, like, Path.GetFullPath(f), on);
                Console.WriteLine($"{piece.Name}: type {piece.Type}{(had != null ? " (was there, read again)" : "")}, model {piece.Model}{(piece.Textures.Length > 0 ? ", textures " + string.Join(" ", piece.Textures) : "")}");
                foreach (string w in read.Warnings) Console.WriteLine("  note: " + w + ".");
                if (place == null) continue;
                float x = place[1] * 128, y = place[2] * 128;
                var o = ed.Place(ObjectFileKind.Fixed, piece.Type, new Vector3(x, y, ed.GroundZ(x, y)), place.Length > 3 ? place[3] : 0);
                Console.WriteLine(FormattableString.Invariant($"  placed on map {(int)place[0]} at {place[1]}, {place[2]}, height {o.Source.Z}"));
                place[1] += MathF.Ceiling(read.Size.X / 128) + 2;
            }
            foreach (string w in ed.Save(fixedPath, nonfixedPath)) Console.WriteLine("wrote " + w);
            return 0;
        }

        static int Wrong(string text) { Console.Error.WriteLine("error: " + text); return 2; }
    }
}
