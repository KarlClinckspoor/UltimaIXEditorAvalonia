using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Combat;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Triggers;
using U9.Formats.Triggers.Language;
using U9.Mods;

namespace U9Editor.Core;

/// <summary>
/// Builds the sample adventure (samples/lantern-isle) into a copy of the game, each step with what the editor's windows use:
/// a new map, its ground, a house copied from Britannia, characters with days of their own, a scene, the start of the game
/// and the conversations as a text mod. Nothing of the game is in the sample's own files, which this library carries along.
/// </summary>
public static class SampleAdventure
{
    public const int Map = 91;
    const int Size = 128, Sea = 256, Beacon = 200, Shore = 210;
    const int SeaFloor = 24, Grass = 8, Dirt = 11;
    const int Orla = 261, Bram = 311, Pip = 275;
    // where things are, in points
    static readonly Vector2 Hill = new(62, 44), House = new(74, 62), Fire = new(47, 66), Start = new(61, 88);

    /// <summary>The sample's scripts and conversations by their path in its folder: those built in, or a folder's.</summary>
    static Dictionary<string, byte[]> Files(string sample)
    {
        if (sample != null)
            return new[] { "scripts", "dialogue" }.Select(d => Path.Combine(sample, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.txt"))
                .ToDictionary(f => Path.GetRelativePath(sample, f).Replace('\\', '/'), File.ReadAllBytes);
        const string Built = "lantern-isle/";
        var here = typeof(SampleAdventure).Assembly;
        return here.GetManifestResourceNames().Select(n => (Name: n, Path: n.Replace('\\', '/'))).Where(n => n.Path.StartsWith(Built, StringComparison.Ordinal)).ToDictionary(n => n.Path[Built.Length..], n =>
        {
            using var from = here.GetManifestResourceStream(n.Name);
            using var all = new MemoryStream();
            from.CopyTo(all);
            return all.ToArray();
        });
    }

    /// <param name="gameRoot">A copy of the game: its files are changed.</param>
    /// <param name="shippedNames">The names file that comes with the editor (names/trigger-names.txt), for the scripts.</param>
    /// <param name="say">Told what was written.</param>
    /// <param name="sample">A folder with other scripts and conversations; null for those built in.</param>
    public static void Build(string gameRoot, string shippedNames, Action<string> say = null, string sample = null)
    {
        say ??= _ => { };
        var game = GameFolder.TryOpen(gameRoot) ?? throw new IOException("not a game folder: " + gameRoot);
        var files = Files(sample);
        if (!files.ContainsKey("scripts/beacon.txt")) throw new IOException("not the sample's folder: " + sample);
        if (NewGameStart.Of(game.Root) == null) throw new InvalidOperationException("The folder has no u9.exe of version 1.19f.");
        var names = TriggerNames.Build(TypeNames.Load(GamePaths.Find(game.Root, "static/typename.flx")), TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat")), shippedNames);
        // the scripts first: a mistake in them must not leave half an adventure behind
        TriggerOp[] Compile(string file)
        {
            var r = TriggerCompiler.Compile(System.Text.Encoding.UTF8.GetString(files["scripts/" + file]), names, 0);
            if (!r.Ok) throw new InvalidDataException(file + ": " + string.Join("; ", r.Diagnostics));
            return r.Ops[..^1];             // without the end, for what follows
        }
        TriggerOp[] beacon = Compile("beacon.txt"), light = Compile("light.txt"), clothes = Compile("clothes.txt");

        foreach (var f in NewMap.Create(game.Root, new NewMapOptions(Map, "Lantern Isle", Size) { Ground = 150, Water = Sea, Texture = SeaFloor })) say(f);
        var (ed, fixedPath, nonfixedPath) = MapFiles.Open(game, Map, say);
        var (britannia, _, _) = MapFiles.Open(game, 9, say);
        ed.Templates = new ObjectTemplates(game.Root);
        ed.Types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
        ed.Characters = NpcTable.Load(GamePaths.Find(game.Root, "runtime/npc.flx"));
        ed.Schedules = NpcScheduleFile.Load(GamePaths.Find(game.Root, "static/activity.flx"));

        Ground(ed);
        CopyHouse(britannia, ed, say);
        Plants(ed);
        Paths(ed);
        People(ed);
        Scene(ed, britannia, beacon, light, clothes);
        foreach (var f in ed.Save(fixedPath, nonfixedPath)) say(f);

        NewGameStart.Set(game.Root, new StartPlace(Map, Start.X * 128, Start.Y * 128, ed.GroundZ(Start.X * 128, Start.Y * 128) + 16, 18 * 60));
        string mod = Path.Combine(game.Root, "mods", "lantern-isle", "dialogue");
        Directory.CreateDirectory(mod);
        foreach (var (name, text) in files.Where(f => f.Key.StartsWith("dialogue/", StringComparison.Ordinal))) File.WriteAllBytes(Path.Combine(mod, Path.GetFileName(name)), text);
        say(mod);
    }

    static float Smooth(float from, float to, float v) { float t = Math.Clamp((v - from) / (to - from), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>How far a point is from the middle of the isle: 1 at the water's edge, whose line is not quite round.</summary>
    static float Out(float x, float y)
    {
        float dx = x - 64, dy = y - 64, a = MathF.Atan2(dy, dx);
        return MathF.Sqrt(dx * dx + dy * dy) / (31 + 2.5f * MathF.Sin(3 * a + 1) + 1.5f * MathF.Sin(5 * a));
    }

    static void Ground(MapEditor ed)
    {
        var points = new List<(int X, int Y, int Height)>();
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float o = Out(x, y), d = Vector2.Distance(new(x, y), Hill);
                float h = 150 + 148 * Smooth(1.5f, 0.6f, o) + 62 * Smooth(12, 3, d) + 1.5f * MathF.Sin(x * 0.9f) * MathF.Cos(y * 0.7f);
                points.Add((x, y, (int)MathF.Round(h)));
            }
        // with the flatten brush, a stroke for each height
        foreach (var level in points.GroupBy(p => p.Height))
        {
            ed.BeginStroke(new TerrainBrush { Tool = TerrainTool.Flatten, FlattenTo = level.Key, Radius = 0.5f, Strength = 1, ObjectsFollow = false });
            foreach (var p in level) ed.Dab(p.X, p.Y);
            ed.EndStroke();
        }
        // the game has no edge from sand to grass: a strip of dirt goes between
        Paint(ed, Dirt, (x, y) => Out(x, y) < 0.92f);
        Paint(ed, Grass, (x, y) => Out(x, y) < 0.84f);
    }

    static void Paint(MapEditor ed, int texture, Func<float, float, bool> where)
    {
        ed.BeginStroke(new TerrainBrush { Tool = TerrainTool.Paint, Texture = texture, Radius = 0.6f, Blend = true });
        for (int y = 1; y < Size - 1; y++)
            for (int x = 1; x < Size - 1; x++)
                if (where(x, y)) ed.Dab(x, y);
        ed.EndStroke();
    }

    /// <summary>A house of Britannia with what is in it, but without its people, zones, markers, shop signs and oil.</summary>
    static void CopyHouse(MapEditor from, MapEditor to, Action<string> say)
    {
        int[] not = { 1111, 1134, 5608, 968, 1251, 2465, 2466, 3542, 1094, 1220 };
        var house = from.Objects.All.Where(o => o.Source.PointX is >= 505 and <= 514 && o.Source.PointRow is >= 458.2 and <= 465
            && !not.Contains(o.Source.Type) && (o.Kind == ObjectFileKind.Fixed || o.Source.Type >= 0x200)).ToList();
        var p = Prefab.Copy(from, house, 2, true);
        var r = to.PastePrefab(p, (int)House.X - p.Width / 2, (int)House.Y - p.Height / 2, new PasteOptions { Ground = PrefabGround.Heights });
        say($"the house: {r.Objects.Count} objects");
    }

    static void Plants(MapEditor ed)
    {
        void Put(int type, float x, float y, float turn = 0, bool nonfixed = false)
        {
            var o = ed.Place(nonfixed ? ObjectFileKind.Nonfixed : ed.KindFor(type), type, (int)(x * 128), (int)(y * 128), ed.GroundZ(x * 128, y * 128));
            ed.Rotate(o, KitBuilding.Upright(turn));
        }
        var free = new Random(7);
        var taken = new List<Vector2> { House, new(House.X + 5, House.Y), new(House.X - 5, House.Y), Hill, Fire, Start };
        void Scatter(int count, float inner, float outer, float apart, params int[] types)
        {
            for (int tries = 0; count > 0 && tries < 4000; tries++)
            {
                var at = new Vector2(24 + 80 * free.NextSingle(), 24 + 80 * free.NextSingle());
                float o = Out(at.X, at.Y);
                if (o < inner || o > outer || taken.Any(t => Vector2.Distance(t, at) < apart + 3) || OnPath(at.X, at.Y, 2)) continue;
                Put(types[free.Next(types.Length)], at.X, at.Y, 360 * free.NextSingle());
                taken.Add(at);
                count--;
            }
        }
        Scatter(22, 0, 0.75f, 2, 4274, 4272);                   // trees
        taken.RemoveRange(6, taken.Count - 6);
        Scatter(9, 0.8f, 0.95f, 2, 2008);                       // palms
        Scatter(14, 0.85f, 1.15f, 1, 2788, 645, 646, 647, 2789);// rocks at the water
        Scatter(60, 0, 0.8f, -1.5f, 849, 891, 846, 847, 1850);  // grass, flowers, fern
        Put(4774, 56, 95.5f, 60);                               // Bram's boat
        Put(1525, Fire.X, Fire.Y, 0, true);
        Put(1037, Fire.X + 1.6f, Fire.Y + 0.5f, 80);            // a log to sit by
        for (int i = 0; i < 6; i++)                             // stones round the beacon
            Put(2789, Hill.X + 1.7f * MathF.Cos(i * MathF.PI / 3), Hill.Y + 1.7f * MathF.Sin(i * MathF.PI / 3), i * 60);
        // Pip's fire burns already
        var fire = ed.Nonfixed.Objects.First(o => o.Type == 1525);
        ed.Remove(ed.Objects.Of(fire));
        Put(1681, Fire.X, Fire.Y, 0, true);
    }

    static readonly Vector2[][] Ways =
    {
        new Vector2[] { new(61, 89), new(62, 80), new(65, 73), new(66, 64), new(64, 55), new(62, 48) },
        new Vector2[] { new(66, 67), new(72, 68.5f) },
        new Vector2[] { new(65, 70), new(56, 68), new(49, 66.5f) },
    };

    static bool OnPath(float x, float y, float width) => Ways.Any(w => Enumerable.Range(1, w.Length - 1).Any(i =>
    {
        Vector2 a = w[i - 1], d = w[i] - a, p = new(x, y);
        return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)) < width;
    }));

    static void Paths(MapEditor ed) => Paint(ed, Dirt, (x, y) => OnPath(x, y, 0.9f));

    static void People(MapEditor ed)
    {
        void Person(int npc, string name, float x, float y, params (int Activity, int Target, string From)[] day)
        {
            ed.RenameCharacter(npc, name);
            ed.MoveCharacter(npc, Map, (int)(x * 128), (int)(y * 128), ed.GroundZ(x * 128, y * 128) + 16);
            var entries = day.Select(d => new ScheduleEntry(4, d.Activity, d.Target, ScheduleGuide.TryClock(d.From, out int m) ? m : 0, 0)).ToList();
            ed.SetSchedules(npc, new[] { new NpcSchedule(1, "Isle", entries) }, "the day of " + name);
        }
        Person(Orla, "Orla", 71, 69, (2, 0, "6:00"), (13, 0, "20:00"));
        Person(Bram, "Bram", 56, 87, (35, Shore, "5:00"), (13, 0, "21:00"));
        Person(Pip, "Pip", 48.5f, 67.5f, (3, 0, "7:00"), (33, 0, "18:00"));
        // the markers Bram walks between
        foreach (var (x, i) in new[] { 55f, 58, 64 }.Select((x, i) => (x, i)))
            ed.NewArrival(Shore + i, (int)(x * 128), 87 * 128, ed.GroundZ(x * 128, 87 * 128));
    }

    static void Scene(MapEditor ed, MapEditor britannia, TriggerOp[] beacon, TriggerOp[] light, TriggerOp[] clothes)
    {
        int hx = (int)(Hill.X * 128), hy = (int)(Hill.Y * 128), hz = ed.GroundZ(hx, hy);
        // four fires close together, not lit, with one link number for the script
        for (int i = 0; i < 4; i++)
        {
            int x = hx + (int)(i == 0 ? 0 : 55 * MathF.Cos(i * 2.1f)), y = hy + (int)(i == 0 ? 0 : 55 * MathF.Sin(i * 2.1f));
            ed.SetObjectLink(ed.Place(ObjectFileKind.Nonfixed, 1525, x, y, ed.GroundZ(x, y)), Beacon);
        }

        bool Zone(MapObject o) => !o.Removed && o.Type == 1111 && o.Map.PropertiesOf(o).Any(p => p.Id == PropertySegment.OoTrigger) && o.Map.PropertiesOf(o).Any(p => p.Id == PropertySegment.TriggerArea);
        var like = britannia.Nonfixed.Objects.First(Zone);
        var segment = like.Map.Data.AsSpan(like.Map.DataStart + like.PropertyOffset, 16).ToArray();

        // the Avatar comes with nothing on: this start leaves out the usual first map, so the shore gives the clothes
        int sx = (int)(Start.X * 128), sy = (int)(Start.Y * 128);
        var shore = ed.NewZone(like.Raw, segment, sx, sy, ed.GroundZ(sx, sy), clothes.Append(new TriggerOp(0x1000 | TriggerOp.End, 0, 0)).ToArray());
        ed.SetZoneSize(shore, 6 * 128, 6 * 128, 3 * 128);

        // a view: from where, in points and object units above the hill, looking at the beacon
        CameraPose View(int angle, float radius, int height) => ed.OrbitPoses(Hill.X, Hill.Y, hz, radius, height, 360)[angle];
        var zone = ed.NewScene(like.Raw, segment, hx, hy + 3 * 128, ed.GroundZ(hx, hy + 3 * 128), View(150, 4, 250));
        CameraPath Path() => Cutscenes.Find(ed.Nonfixed, ed.Scripts, ed.Space).First(p => p.Starter == zone.Source);
        ed.AddSceneMove(Path(), View(200, 6, 420), CameraMove.Make(10, glide: true, linear: false, back: false, runFirst: false, runSecond: false));
        ed.AddSceneMove(Path(), View(215, 26, 1500), CameraMove.Make(12, glide: true, linear: false, back: false, runFirst: false, runSecond: false));
        var shots = Path().Shots;

        // the zone asks for the flag Pip sets before the first view; the first point lights the fire as the second move starts
        ed.SetScriptOps(shots[0].Slot, beacon.Concat(ed.Scripts[shots[0].Slot]).ToArray());
        var second = ed.Scripts[shots[1].Slot];
        ed.SetScriptOps(shots[1].Slot, second[..^1].Concat(light).Append(second[^1]).ToArray());
    }
}
