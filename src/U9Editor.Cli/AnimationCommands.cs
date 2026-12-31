using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;

/// <summary>u9 anim-export and anim-import: the game's animations through Blender.</summary>
static class AnimationCommands
{
    static string File(string game, string name)
    {
        var g = GameFolder.TryOpen(game) ?? throw new IOException($"{game} is not an Ultima IX folder");
        return GamePaths.Find(g.Root, "static/" + name) ?? throw new IOException($"There is no static/{name}.");
    }

    static byte[] Record(FlxArchive a, int n, string what) => n >= 0 && n < a.Count && a.Has(n) ? a.Read(n) : throw new InvalidDataException($"There is no {what} {n}.");

    public static int Export(string[] args)
    {
        int model = int.Parse(args[2], CultureInfo.InvariantCulture), number = int.Parse(args[3], CultureInfo.InvariantCulture);
        using var sap = FlxArchive.Open(File(args[1], "sappear.flx"));
        using var bmp = FlxArchive.Open(File(args[1], "bitmap16.flx"));
        using var anim = FlxArchive.Open(File(args[1], "anim.flx"));
        var r = Record(sap, model, "model");
        if (!SappearModel.IsModel(r)) throw new InvalidDataException($"sappear record {model} is not a model");
        var a = ModelAnimation.Read(Record(anim, number, "animation"));
        System.IO.File.WriteAllBytes(args[4], GltfModel.ExportAnimated(r, model, a, t => t >= 0 && t < bmp.Count && bmp.Has(t) ? bmp.Read(t) : null));
        Console.WriteLine($"{args[4]}: model {model} with animation {number} {a.Name}, {a.FrameCount} frames. Set the scene to 30 frames a second in Blender before opening it.");
        return 0;
    }

    public static int Import(string[] args)
    {
        int number = int.Parse(args[2], CultureInfo.InvariantCulture), from = number;
        string name = null;
        for (int i = 4; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length) throw new FormatException($"{args[i]} needs a value.");
            if (args[i] == "--name") name = args[i + 1];
            else if (args[i] == "--like") from = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
            else throw new FormatException($"Unknown: {args[i]}");
        }
        var glb = System.IO.File.ReadAllBytes(args[3]);
        int model = GltfModel.ModelOf(glb) ?? throw new InvalidDataException("The file does not tell which model it is of: its mesh or armature must keep the name u9_model_ with the number.");
        using var sap = FlxArchive.Open(File(args[1], "sappear.flx"));
        string path = File(args[1], "anim.flx");
        var notes = new List<string>();
        ModelAnimation made;
        using (var anim = FlxArchive.Open(path))
        {
            Record(anim, number, "animation");         // a new number would be played by nothing
            var like = ModelAnimation.Read(Record(anim, from, "animation"));
            made = GltfModel.ImportAnimation(glb, Record(sap, model, "model"), like, name, notes).As(number);
            anim.Write(number, made.Write());
            SafeFiles.KeepCopy(path);
            anim.Save(path + ".new");
        }
        System.IO.File.Move(path + ".new", path, true);
        foreach (var n in notes) Console.WriteLine("  " + n);
        Console.WriteLine($"animation {number}: {made.FrameCount} frames from {args[3]} (original kept as anim.flx.orig)");
        return 0;
    }
}
