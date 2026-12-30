using System;
using System.Globalization;
using System.IO;
using System.Linq;
using U9.Formats.Combat;
using U9.Mods;
using U9Editor.Core;

/// <summary>What a new adventure needs: maps of its own, another start, characters with other names and homes.</summary>
static class AdventureCommands
{
    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static int Units(string points) => (int)MathF.Round(F(points) * 128);

    public static int NewMapFiles(string[] a)
    {
        var o = new NewMapOptions(int.Parse(a[2]), a[3]);
        for (int i = 4; i < a.Length; i++)
            o = a[i] switch
            {
                "--underground" => o with { Underground = true },
                "--size" when i + 1 < a.Length => o with { Size = int.Parse(a[++i]) },
                "--ground" when i + 1 < a.Length => o with { Ground = int.Parse(a[++i]) },
                "--texture" when i + 1 < a.Length => o with { Texture = int.Parse(a[++i]) },
                "--water" when i + 1 < a.Length => o with { Water = int.Parse(a[++i]) },
                _ => throw new InvalidOperationException("unknown option " + a[i]),
            };
        foreach (var f in NewMap.Create(a[1], o)) Console.WriteLine(f);
        return 0;
    }

    public static int Start(string[] a)
    {
        if (a.Length == 3 && a[2] != "own") throw new InvalidOperationException("Give own, or a map, x, row and z.");
        if (a.Length == 3) NewGameStart.Set(a[1], null);
        if (a.Length >= 6)
        {
            int minute = NewGameStart.Of(a[1])?.Place.Minute ?? 0;
            if (a.Length == 7 && (!ScheduleGuide.TryClock(a[6], out minute) || a[6].Length == 0)) throw new InvalidOperationException("The time must be one such as 6:30.");
            NewGameStart.Set(a[1], new StartPlace(int.Parse(a[2]), Units(a[3]), Units(a[4]), F(a[5]), minute));
        }
        var now = NewGameStart.Of(a[1]) ?? throw new InvalidOperationException("The folder has no u9.exe of version 1.19f.");
        Console.WriteLine(now.Place + (now.Changed ? "" : " (as the game came)"));
        return 0;
    }

    /// <summary>What a new game begins with: none, or types, each with its amount after an x (908x50).</summary>
    public static int Items(string[] a)
    {
        if (a.Length > 2)
            NewGameItems.Set(a[1], a.Length == 3 && a[2] == "none" ? Array.Empty<StartItem>() : a.Skip(2).Select(t => t.Split('x')).Select(t => new StartItem(int.Parse(t[0]), t.Length > 1 ? int.Parse(t[1]) : 0)));
        var now = NewGameItems.Of(a[1]) ?? throw new InvalidOperationException("The folder has no u9.exe of version 1.19f.");
        Console.WriteLine(now.Count == 0 ? "nothing (as the game came)" : string.Join("\n", now.Select(i => i.Type + (i.Count > 0 ? "x" + i.Count : ""))));
        return 0;
    }

    public static int Character(string[] a)
    {
        string path = GamePaths.Find(a[1], "runtime/npc.flx") ?? throw new FileNotFoundException("No runtime/NPC.FLX in " + a[1]);
        var ed = new MapEditor(0, null, null, null, null, null) { Characters = NpcTable.Load(path) };
        int npc = int.Parse(a[2]);
        if (a.Length == 5 && a[3] == "name") ed.RenameCharacter(npc, a[4]);
        else if (a.Length == 8 && a[3] == "home") ed.MoveCharacter(npc, int.Parse(a[4]), Units(a[5]), Units(a[6]), (int)F(a[7]));
        else if (a.Length != 3) throw new InvalidOperationException("Give name <text>, or home <map> <x> <row> <z>.");
        ed.Save(null, null);
        Console.WriteLine($"{npc} {ed.Characters[npc].Name}" + (ed.Characters.PlaceOf(npc) is { } p ? string.Create(CultureInfo.InvariantCulture, $": map {p.Map} at ({p.MapX / 128.0:0.0}, {p.MapY / 128.0:0.0}) z {p.Z}") : ": no single one in the world"));
        return 0;
    }
}
