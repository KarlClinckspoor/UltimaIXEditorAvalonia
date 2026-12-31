using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using U9.Formats.Books;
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
    public const int Map = 91, CaveMap = 92;
    /// <summary>The maps of the game that things are copied from: Britannia, and the caves under Buccaneer's Den.</summary>
    public static readonly IReadOnlyList<int> Quarries = new[] { 9, 89 };
    // link numbers; a marker that things glide to has one below 256
    const int Beacon = 200, Beam = 201, Shore = 210, Boulder = 220, Aside = 222, Outside = 225, Inside = 226, Stones = 230;
    const int Size = 128, Sea = 256;
    const int SeaFloor = 24, Grass = 8, Dirt = 11, Rock = 11;
    const int Lever = 1022, BoulderType = 5303, Stone = 679, CavePiece = 1545, Oil = 968;
    const int Orla = 261, Bram = 311, Pip = 275;
    // where things are, in points
    static readonly Vector2 Tower = new(62, 43), Mouth = new(45, 56), House = new(74, 62), Fire = new(47, 66), Start = new(61, 88);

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
        var scripts = new Scripts(Compile("beacon.txt"), Compile("light.txt"), Compile("clothes.txt"), Compile("lever.txt"), Compile("stones-1.txt"), Compile("stones-2.txt"));

        foreach (var f in NewMap.Create(game.Root, new NewMapOptions(Map, "Lantern Isle", Size) { Ground = 150, Water = Sea, Texture = SeaFloor })) say(f);
        var (ed, fixedPath, nonfixedPath) = MapFiles.Open(game, Map, say);
        var (britannia, _, _) = MapFiles.Open(game, Quarries[0], say);
        ed.Templates = new ObjectTemplates(game.Root);
        ed.Types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
        ed.Characters = NpcTable.Load(GamePaths.Find(game.Root, "runtime/npc.flx"));
        ed.Schedules = NpcScheduleFile.Load(GamePaths.Find(game.Root, "static/activity.flx"));

        Ground(ed);
        CopyHouse(britannia, ed, say);
        Plants(ed);
        Paths(ed);
        People(ed);
        var like = new ZoneLike(britannia);
        Lighthouse(britannia, ed, like, scripts, say);
        CaveMouth(ed, like, scripts);
        Landing(ed, like, scripts);
        ed.SetFlags(ed.Objects.All.Where(o => o.IsArrival).ToList(), 0x40000, true);
        foreach (var f in ed.Save(fixedPath, nonfixedPath)) say(f);
        Cave(game, like, say);          // after the isle is saved: both write the scripts

        NewGameStart.Set(game.Root, new StartPlace(Map, Start.X * 128, Start.Y * 128, ed.GroundZ(Start.X * 128, Start.Y * 128) + 16, 18 * 60));
        NewGameItems.Set(game.Root, NewGameItems.Parts.Select(p => new StartItem(p.Type)));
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
                float o = Out(x, y);
                float h = 150 + 148 * Smooth(1.5f, 0.6f, o) + 1.5f * MathF.Sin(x * 0.9f) * MathF.Cos(y * 0.7f);
                h += (358 - h) * Smooth(11.5f, 6.5f, Vector2.Distance(new(x, y), Tower + new Vector2(-0.6f, 1.4f)));       // level under the lighthouse
                h += (296 - h) * Smooth(6, 3.5f, Vector2.Distance(new(x, y), Mouth + new Vector2(0, 2)));                 // and before the cave
                if (y < Mouth.Y) h += 100 * Smooth(7.5f, 4.2f, Vector2.Distance(new(x, y), Mouth - new Vector2(0, 5)));     // the rock it goes into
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
        Paint(ed, Rock, (x, y) => y < Mouth.Y && Vector2.Distance(new(x, y), Mouth - new Vector2(0, 5)) < 6.6f);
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
        var taken = new List<Vector2> { House, new(House.X + 5, House.Y), new(House.X - 5, House.Y), Fire, Start };
        void Scatter(int count, float inner, float outer, float apart, params int[] types)
        {
            for (int tries = 0; count > 0 && tries < 4000; tries++)
            {
                var at = new Vector2(24 + 80 * free.NextSingle(), 24 + 80 * free.NextSingle());
                float o = Out(at.X, at.Y);
                if (o < inner || o > outer || taken.Any(t => Vector2.Distance(t, at) < apart + 3) || Vector2.Distance(at, Tower) < 9 || Vector2.Distance(at, Mouth) < 9 || OnPath(at.X, at.Y, 2)) continue;
                Put(types[free.Next(types.Length)], at.X, at.Y, 360 * free.NextSingle());
                taken.Add(at);
                count--;
            }
        }
        Scatter(22, 0, 0.75f, 2, 4274, 4272);                   // trees
        taken.RemoveRange(5, taken.Count - 5);
        Scatter(9, 0.8f, 0.95f, 2, 2008);                       // palms
        Scatter(14, 0.85f, 1.15f, 1, 2788, 645, 646, 647, 2789);// rocks at the water
        Scatter(60, 0, 0.8f, -1.5f, 849, 891, 846, 847, 1850);  // grass, flowers, fern
        Put(4774, 56, 95.5f, 60);                               // Bram's boat
        Put(1525, Fire.X, Fire.Y, 0, true);
        Put(1037, Fire.X + 1.6f, Fire.Y + 0.5f, 80);            // a log to sit by
        // Pip's fire burns already
        var fire = ed.Nonfixed.Objects.First(o => o.Type == 1525);
        ed.Remove(ed.Objects.Of(fire));
        Put(1681, Fire.X, Fire.Y, 0, true);
    }

    static readonly Vector2[][] Ways =
    {
        new Vector2[] { new(61, 89), new(62, 80), new(65, 73), new(66, 64), new(63, 56), new(60.3f, 50) },
        new Vector2[] { new(66, 67), new(72, 68.5f) },
        new Vector2[] { new(65, 70), new(56, 68), new(49, 66.5f) },
        new Vector2[] { new(49, 66.5f), new(44.5f, 63), new(45, 58) },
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
        Person(Bram, "Bram", 60.9f, 86.9f, (35, Shore, "5:00"), (13, 0, "21:00"));
        ed.MoveCharacter(Bram, Map, 7796, 11126, 1161);
        Person(Pip, "Pip", 48.5f, 67.5f, (3, 0, "7:00"), (33, 0, "18:00"));
        // the markers Bram walks between
        foreach (var (x, i) in new[] { 55f, 58, 64 }.Select((x, i) => (x, i)))
            ed.NewArrival(Shore + i, (int)(x * 128), 87 * 128, ed.GroundZ(x * 128, 87 * 128));
    }

    sealed record Scripts(TriggerOp[] Beacon, TriggerOp[] Light, TriggerOp[] Clothes, TriggerOp[] Lever, TriggerOp[] Stones1, TriggerOp[] Stones2);

    static TriggerOp[] Ended(TriggerOp[] ops) => ops.Append(new TriggerOp(0x1000 | TriggerOp.End, 0, 0)).ToArray();

    /// <summary>A trigger zone of the game: new ones are made in its likeness.</summary>
    sealed class ZoneLike
    {
        public readonly byte[] Record, Segment;
        public ZoneLike(MapEditor from)
        {
            var o = from.Nonfixed.Objects.First(o => !o.Removed && o.Type == 1111 && o.Map.PropertiesOf(o).Any(p => p.Id == PropertySegment.OoTrigger) && o.Map.PropertiesOf(o).Any(p => p.Id == PropertySegment.TriggerArea));
            Record = o.Raw;
            Segment = o.Map.Data.AsSpan(o.Map.DataStart + o.PropertyOffset, 16).ToArray();
        }
    }

    /// <summary>An object that runs scripts of the sample: a lever, a timer.</summary>
    static SceneObject Runs(MapEditor ed, SceneObject o, TriggerOp[] first, TriggerOp[] second = null)
    {
        int Slot(TriggerOp[] ops)
        {
            if (ops == null) return 0;
            int slot = ed.Scripts.FreeSlot();
            ed.SetScriptOps(slot, Ended(ops));
            return slot;
        }
        int one = Slot(first);
        ed.AddProperty(o, o.Source, PropertySegment.OoTrigger, one, Slot(second));
        return o;
    }

    static void Landing(MapEditor ed, ZoneLike like, Scripts scripts)
    {
        // the Avatar comes with nothing on: this start leaves out the usual first map, so the shore gives the clothes
        int sx = (int)(Start.X * 128), sy = (int)(Start.Y * 128);
        ed.SetZoneSize(ed.NewZone(like.Record, like.Segment, sx, sy, ed.GroundZ(sx, sy), Ended(scripts.Clothes)), 6 * 128, 6 * 128, 3 * 128);
    }

    /// <summary>
    /// A lighthouse of Britannia with what is in it, but without its ladder: stones that come and go lead up round the tower,
    /// into the open room at its top, where a zone lights the fire and starts the scene.
    /// </summary>
    static void Lighthouse(MapEditor from, MapEditor to, ZoneLike like, Scripts scripts, Action<string> say)
    {
        const int Lamp = 1510, Beam1 = 3740, Beam2 = 3751, Floor = 666;     // the floor of the lantern room over the tower's own height
        int[] not = { 2003, 2004, 3768, 3769, 1111, 1134, 5608, 1094, Oil };
        var tower = from.Objects.All.First(o => o.Source.Type == 2002 && Vector2.Distance(new((float)o.Source.PointX, (float)o.Source.PointRow), new(580.4f, 448)) < 1).Source;
        var parts = from.Objects.All.Where(o => o.Source.PointX is >= 576.5 and <= 583.5 && o.Source.PointRow is >= 444.5 and <= 454.5 && o.Source.Z >= tower.Z - 10
            && !not.Contains(o.Source.Type) && (o.Kind == ObjectFileKind.Fixed ? o.Source.Type is not (3077 or 3194 or 4791) : o.Source.Type >= 0x200)).ToList();
        var p = Prefab.Copy(from, parts, 1, false);
        // the beam is there from the start, but not seen before the fire burns
        bool IsBeam(int type, int z) => type is Beam1 or Beam2 || type == Lamp && z > tower.Z + Floor;
        foreach (var o in p.Objects.Where(o => IsBeam(o.Type, o.Z)))
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(o.Tree.Record.AsSpan(0x14), System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(o.Tree.Record.AsSpan(0x14)) | StandingGround.AbsentFlags);
        int tx = (int)(Tower.X * 128), ty = (int)(Tower.Y * 128), tz = to.GroundZ(tx, ty);
        var mine = p.Objects.First(o => o.Type == 2002);
        var r = to.PastePrefab(p, (int)Tower.X - mine.X / 128, (int)Tower.Y - mine.Y / 128, new PasteOptions { Ground = PrefabGround.None, ObjectsFollowGround = false });
        // the paste goes by whole points: the rest of the way, and to the height of the ground
        var at = r.Objects.First(o => o.Source.Type == 2002).Source;
        int dx = tx - at.MapX, dy = ty - at.MapY, dz = tz - at.Z;
        // the roof goes up a little: over the railing there are 94 units under it, and the Avatar is 102 tall
        foreach (var o in r.Objects) to.Move(o, o.Source.MapX + dx, o.Source.MapY + dy, o.Source.Z + dz + (o.Source.Type == 2168 ? 20 : 0));
        foreach (var o in r.Objects.Where(o => IsBeam(o.Source.Type, o.Source.Z - dz + tower.Z - at.Z + dz))) to.SetObjectLink(o, Beam);
        say($"the lighthouse: {r.Objects.Count} objects");

        // seven stones round the side without the house, the two halves in turn
        for (int i = 0; i < StoneCount; i++)
        {
            var (x, y, up) = StoneAt(i);
            to.SetObjectLink(to.Place(ObjectFileKind.Nonfixed, Stone, tx + x, ty + y, tz + up - 64), Stones + i % 2);
        }
        var timer = Runs(to, to.Place(ObjectFileKind.Nonfixed, 1094, tx, ty, tz + 300), scripts.Stones1, scripts.Stones2);
        to.AddProperty(timer, timer.Source, 0x3F, 0x51, 1000);      // again and again, ten seconds, the first script halfway
        to.SetObjectLink(timer, Stones);

        // four fires close together, not lit, with one link number for the script
        int fz = tz + Floor + 6;
        for (int i = 0; i < 4; i++)
        {
            int x = tx + (int)(i == 0 ? 0 : 30 * MathF.Cos(i * 2.1f)), y = ty + (int)(i == 0 ? 0 : 30 * MathF.Sin(i * 2.1f));
            to.SetObjectLink(to.Place(ObjectFileKind.Nonfixed, 1525, x, y, fz), Beacon);
        }
        // a view: from where, in points and object units above the fire, looking at it
        CameraPose View(int angle, float radius, int height) => to.OrbitPoses(Tower.X, Tower.Y, fz, radius, height, 360)[angle];
        var zone = to.NewScene(like.Record, like.Segment, tx, ty, fz, View(150, 5, 120));
        to.SetZoneSize(zone, 340, 340, 200);           // with the railing, which most jumps end on
        CameraPath Path() => Cutscenes.Find(to.Nonfixed, to.Scripts, to.Space).First(c => c.Starter == zone.Source);
        to.AddSceneMove(Path(), View(200, 7, 250), CameraMove.Make(10, glide: true, linear: false, back: false, runFirst: false, runSecond: false));
        to.AddSceneMove(Path(), View(215, 28, 1300), CameraMove.Make(12, glide: true, linear: false, back: false, runFirst: false, runSecond: false));
        var shots = Path().Shots;
        // the zone asks for the oil before the first view; the first point lights the fire as the second move starts
        to.SetScriptOps(shots[0].Slot, scripts.Beacon.Concat(to.Scripts[shots[0].Slot]).ToArray());
        var second = to.Scripts[shots[1].Slot];
        to.SetScriptOps(shots[1].Slot, second[..^1].Concat(scripts.Light).Append(second[^1]).ToArray());
    }

    public const int StoneCount = 7;

    /// <summary>Where the top of a stone is, from the foot of the tower: the Avatar jumps 360 units far and 160 high at most.</summary>
    public static (int X, int Y, int Up) StoneAt(int i)
    {
        float a = (180 + 40 * i) * MathF.PI / 180;
        int r = i < StoneCount - 1 ? 330 : 255;         // the last one close by: the middle of a jump, where it is highest, is over the railing
        return ((int)(r * MathF.Cos(a)), (int)(r * MathF.Sin(a)), 105 + 107 * i);
    }

    /// <summary>A cave in the rock south of the fire, two boulders before it and the lever that moves them.</summary>
    static void CaveMouth(MapEditor ed, ZoneLike like, Scripts scripts)
    {
        int mx = (int)Mouth.X * 128, my = (int)Mouth.Y * 128, z = ed.GroundZ(mx, my + 64);
        // the cliff is one square deep: without ground there the cave behind it can be seen
        ed.BeginStroke(new TerrainBrush { Tool = TerrainTool.Hole, Radius = 0.4f });
        foreach (int x in new[] { -1, 0 }) ed.Dab(Mouth.X + x, Mouth.Y - 1);
        ed.EndStroke();
        void Put(int type, int x, int y, int up, float turn) => ed.Rotate(ed.Place(ObjectFileKind.Fixed, type, mx + x, my + y, z + up), KitBuilding.Upright(turn));
        Put(CavePiece, 0, -243, -264, -2);      // it reaches down below the ground before it
        Put(647, -192, -25, -30, 20);           // rocks round the opening
        Put(647, 192, -38, -30, 200);
        foreach (int side in new[] { -1, 1 })   // and beside it, where the ground is cut away
        {
            Put(BoulderType, (int)(side * 1.9f * 128), (int)(-1.1f * 128), 0, 90 + side * 90);
            Put(BoulderType, (int)(side * 1.95f * 128), (int)(-2.6f * 128), 0, 270 + side * 90);
        }
        Put(BoulderType, -142, -64, 127, 0);    // the arch over it
        Put(BoulderType, 32, -85, 206, 0);
        Put(BoulderType, 142, -128, 116, 0);
        Put(2874, 9, 13, 216, -132);

        for (int i = 0; i < 2; i++)
        {
            int side = i == 0 ? -1 : 1;
            var b = ed.Place(ObjectFileKind.Nonfixed, BoulderType, mx + (i == 0 ? -122 : 72), my + (i == 0 ? 98 : 83), z);
            ed.Rotate(b, KitBuilding.Upright(i * 180));
            ed.SetObjectLink(b, Boulder + i);
            ed.NewArrival(Aside + i, mx + side * 340, my + 130, z);
        }
        var lever = ed.Place(ObjectFileKind.Nonfixed, Lever, mx + 4 * 128, my + 180, ed.GroundZ(mx + 4 * 128, my + 180));
        ed.Rotate(lever, KitBuilding.Upright(13));
        ed.SetObjectLink(Runs(ed, lever, scripts.Lever), Boulder);

        ed.SetZoneSize(ed.NewLink(like.Record, MapEditor.WithUsualZone(like.Segment), mx, my - 230, z, CaveMap, Inside), 240, 128, 200);
        ed.NewArrival(Outside, mx, my + 330, ed.GroundZ(mx, my + 330));
    }

    /// <summary>A map of its own: one round cave of those under Buccaneer's Den and the slope down to it, with Pip's things and the oil.</summary>
    static void Cave(GameFolder game, ZoneLike like, Action<string> say)
    {
        foreach (var f in NewMap.Create(game.Root, new NewMapOptions(CaveMap, "Pip's Cave", 64) { Ground = 300, Texture = Rock, Underground = true })) say(f);
        var (ed, fixedPath, nonfixedPath) = MapFiles.Open(game, CaveMap, say);
        var (caves, _, _) = MapFiles.Open(game, Quarries[1], say);
        ed.Templates = new ObjectTemplates(game.Root);
        ed.Types = TypeTable.Load(GamePaths.Find(game.Root, "static/types.dat"));
        ed.Books = BookTexts.Load(BookTexts.FilesIn(Path.GetDirectoryName(GamePaths.Find(game.Root, "static/types.dat"))).First());

        int[] not = { 1111, 1134, 3803, 1094, 908, 1525, 5608 };
        var parts = caves.Objects.All.Where(o => o.Source.PointX is >= 97 and <= 111.5 && o.Source.PointRow is >= 76 and <= 88 && o.Source.Z is > 1900 and < 2700
            && !not.Contains(o.Source.Type) && (o.Kind == ObjectFileKind.Fixed || o.Source.Type >= 0x200)).ToList();
        var middle = parts.First(o => o.Source.Type == 1318).Source;
        var p = Prefab.Copy(caves, parts, 0, false);
        var mine = p.Objects.First(o => o.Type == 1318);
        var r = ed.PastePrefab(p, 32 - mine.X / 128, 32 - mine.Y / 128, new PasteOptions { Ground = PrefabGround.None, ObjectsFollowGround = false });
        say($"the cave: {r.Objects.Count} objects");
        // places by where they were
        var there = r.Objects.First(o => o.Source.Type == 1318).Source;
        (int X, int Y) At(double x, double row) => (there.MapX + (int)((x - middle.PointX) * 128), there.MapY + (int)((row - middle.PointRow) * 128));
        const int Floor = 1973;
        SceneObject Put(ObjectFileKind kind, int type, double x, double row, int z, float turn = 0)
        {
            var (px, py) = At(x, row);
            var o = ed.Place(kind, type, px, py, z);
            ed.Rotate(o, KitBuilding.Upright(turn));
            return o;
        }
        Put(ObjectFileKind.Fixed, 5297, 112.6, 82, Floor - 20, 40);         // the way on
        Put(ObjectFileKind.Nonfixed, 1681, 106.9, 84.9, Floor);             // Pip's other fire
        var oil = Put(ObjectFileKind.Nonfixed, Oil, 108.958, 84.19, Floor + 2);
        ed.AddProperty(oil, oil.Source, PropertyNames.Quantity, 1, 0);      // the script at the beacon counts it (without this it would count 1 too)
        int note = ed.Books.FreeNumber();
        ed.SetBook(note, note + ": The oil", "You got the oil!\r\n\r\nEnough for one long night. Now to the lighthouse, on the hill in the south.");
        ed.AddProperty(oil, oil.Source, 0x5A, note, 0);                     // told when it is taken

        var (ax, ay) = At(102.3, 82);
        ed.NewArrival(Inside, ax, ay, 1971 + 110);
        var (zx, zy) = At(99.9, 82);
        ed.SetZoneSize(ed.NewLink(like.Record, MapEditor.WithUsualZone(like.Segment), zx, zy, 1971 + 200, Map, Outside), 128, 256, 250);
        ed.SetFlags(ed.Objects.All.Where(o => o.IsArrival).ToList(), 0x40000, true);
        foreach (var f in ed.Save(fixedPath, nonfixedPath)) say(f);
    }
}
