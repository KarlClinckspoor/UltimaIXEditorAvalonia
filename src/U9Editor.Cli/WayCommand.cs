using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;

/// <summary>u9 way: whether the Avatar can jump from one place to another, and how long running there takes.</summary>
static class WayCommand
{
    public static int Run(string[] args)
    {
        var game = GameFolder.TryOpen(args[1]) ?? throw new IOException($"{args[1]} is not a game folder.");
        var (editor, _, _) = MapFiles.Open(game, int.Parse(args[2], CultureInfo.InvariantCulture), m => Console.Error.WriteLine(m));
        var types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat") ?? throw new IOException("There is no static/types.dat."));
        using var models = new ModelStore(GamePaths.Find(game.Root, "static/sappear.flx") ?? throw new IOException("There is no static/sappear.flx."));
        var moves = AvatarMoves.Of(editor, new SceneFiles(game.Root), types, models.Read);
        Vector3 a = Point(args[3]), b = Point(args[4]);
        Console.WriteLine(MoveReport.Needs(a, b));
        foreach (bool legs in new[] { false, true })
        {
            var (reach, rise) = moves.Limits(legs);
            var j = moves.Jump(a, b, legs);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"jump{(legs ? " with the Legs of Sentri" : "")} (up to {reach:0} across, {rise:0} up): {MoveReport.Of(j)}; ends at {j.Path[^1].X / 128:0.00},{j.Path[^1].Y / 128:0.00},{j.Path[^1].Z:0}"));
        }
        var run = moves.Run(a, b);
        Console.WriteLine($"run: {MoveReport.Of(run)}");
        foreach (var line in MoveReport.Troubles(run, int.MaxValue)) Console.WriteLine("  in the way: " + line);
        return 0;

        Vector3 Point(string s)
        {
            var n = s.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (n.Length is not (2 or 3)) throw new FormatException($"\"{s}\" is not x,row or x,row,z.");
            return new Vector3(n[0] * 128, n[1] * 128, n.Length == 3 ? n[2] : editor.GroundZ(n[0] * 128, n[1] * 128));
        }
    }
}
