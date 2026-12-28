using System;
using System.IO;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9.Mods;

namespace U9Editor.Core
{
    /// <summary>A map opened for editing without a window.</summary>
    public static class MapFiles
    {
        /// <summary>The map's editor, with its scripts, and the paths of its object files (null for one it does not have).</summary>
        /// <param name="say">Told when damage left by an older version was repaired.</param>
        public static (MapEditor Editor, string Fixed, string Nonfixed) Open(GameFolder game, int map, Action<string> say = null)
        {
            string fixedPath = GamePaths.Find(game.Root, "static/fixed." + map), nonfixedPath = GamePaths.Find(game.Root, "runtime/nonfixed." + map);
            string terrainPath = GamePaths.Find(game.Root, "static/terrain." + map) ?? throw new IOException($"map {map} has no terrain file");
            var t = TerrainMap.Load(terrainPath);
            var space = new MapSpace(t.Width, t.Height);
            var fx = fixedPath != null ? ObjectMap.Load(fixedPath, ObjectFileKind.Fixed) : null;
            var nf = nonfixedPath != null ? ObjectMap.Load(nonfixedPath, ObjectFileKind.Nonfixed) : null;
            var names = GamePaths.Find(game.Root, "static/typename.flx") is string n ? TypeNames.Load(n) : null;
            var ed = new MapEditor(map, fx, nf, SceneObjects.Build(fx, nf, space, names), space, new TerrainRaster(t)) { Terrain = t, TerrainPath = terrainPath };
            if (ed.PrepareFiles(game.Root) is string repaired) say?.Invoke("repaired what an older version had saved: " + repaired);
            if (GamePaths.Find(game.Root, "static/triggers.flx") is string scripts) ed.Scripts = TriggerScripts.Load(scripts);
            if (map != 9) ed.OtherTransitions = () => TerrainTransitions.OfBritannia(game.Root);
            return (ed, fixedPath, nonfixedPath);
        }
    }
}
