using System;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Mods;
using U9Editor.Core;

/// <summary>u9 characters: every character and creature with its body and what in the game's files leads to it.</summary>
static class CharacterCommands
{
    public static int List(string root)
    {
        var game = GameFolder.TryOpen(root) ?? throw new IOException($"{root} is not an Ultima IX folder");
        string Find(string n) => GamePaths.Find(game.Root, n) ?? throw new IOException($"There is no {n}.");
        var use = CharacterUse.Of(game);
        Console.WriteLine($"# start map {use.Start}; reached {use.Reached.Count}: {string.Join(" ", use.Reached.Keys.Order())}");
        Console.WriteLine($"# not reached {use.Unreached.Count}: {string.Join(" ", use.Unreached)}");
        var people = NpcTable.Load(Find("runtime/npc.flx"));
        var types = TypeTable.Load(Find("static/types.dat"));
        var animations = AnimationList.Read(Find("static/anim.flx"));
        using var sap = FlxArchive.Open(Find("static/sappear.flx"));
        var uses = use.Uses.ToLookup(u => u.Npc);
        var skeletons = new System.Collections.Generic.Dictionary<int, string>();
        Console.WriteLine("number\tname\ttemplate\tkind\tmoves\tmodel\tparts\tskeleton\tplayer can meet\tby");
        for (int i = 0; i < people.Count; i++)
        {
            var p = people[i];
            int model = types[i].DefaultModel;
            var r = model > 0 && model < sap.Count && sap.Has(model) ? sap.Read(model) : null;
            if (!skeletons.TryGetValue(model, out var s)) skeletons[model] = s = r == null || !SappearModel.IsModel(r) ? "no model" : CharacterUse.Skeleton(r, animations);
            var by = uses[i].GroupBy(u => (u.By, u.Reached)).Select(g => $"{(g.Key.Reached ? "" : "(not reached) ")}{g.Key.By}{(g.First().Map > 0 ? " map " + string.Join(",", g.Select(u => u.Map).Distinct().Order().Take(6)) : "")}").ToList();
            Console.WriteLine($"{i}\t{p.Name}\t{(p.IsTemplate ? "yes" : "")}\t{p.Kind}\t{people.ControllerOf(i)}\t{model}\t{SappearModel.Parts(r)}\t{s}\t{(uses[i].Any(u => u.Reached) ? "yes" : "")}\t{string.Join("; ", by.Take(12))}");
        }
        return 0;
    }
}
