using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace U9Editor.App
{
    /// <summary>What the editor remembers between runs, in %AppData%/U9Editor/settings.json.</summary>
    public sealed class Settings
    {
        public string GameFolder { get; set; }
        public int LastMap { get; set; } = 9;
        public bool NorthIsRowZero { get; set; }
        /// <summary>View > Describe the selected object.</summary>
        public bool DescribeSelection { get; set; } = true;
        /// <summary>View > Theme: "Light" (the default) or "Dark".</summary>
        public string Theme { get; set; } = "Light";
        /// <summary>Play from here: what it starts, the cheats it switches on, and where the programs are (null: not said yet).</summary>
        public U9Editor.Core.PlayWith PlayWith { get; set; } = U9Editor.Core.PlayWith.LinuxPort;
        public bool PlayInvulnerable { get; set; } = true;
        public bool PlayFlying { get; set; }
        public string LinuxPort { get; set; }
        public string U9glFolder { get; set; }
        /// <summary>The rebuilt program, when it is not beside the port.</summary>
        public string RebuiltProgram { get; set; }
        /// <summary>Points a second the fly camera moves.</summary>
        public float FlySpeed { get; set; } = 12;
        /// <summary>Whether what stands on the ground follows it when dragged.</summary>
        public bool FollowGround { get; set; } = true;
        /// <summary>Where new objects go: 0 on what is clicked, 1 on the ground, 2 at a height.</summary>
        public int PlaceHeight { get; set; }
        /// <summary>Whether the Linux port gets text mods, and from which folder (null: the game's own mods/).</summary>
        public bool PlayTextMods { get; set; } = true;
        public string TextModsFolder { get; set; }
        /// <summary>The text mod whose conversations were edited last.</summary>
        public string TalkMod { get; set; }
        /// <summary>File > Recovery copies: minutes between two copies of what is not saved (0: none), and how many are kept.</summary>
        public int RecoveryMinutes { get; set; } = U9Editor.Core.RecoveryCopies.DefaultMinutes;
        public int RecoveryKeep { get; set; } = U9Editor.Core.RecoveryCopies.DefaultKeep;
        /// <summary>Named places; null until first used, then filled with a few starting ones.</summary>
        public List<Bookmark> Bookmarks { get; set; }
        /// <summary>Object types kept above the lists of Place and the Building kit, and those used last, the newest first.</summary>
        public List<int> FavouriteTypes { get; set; }
        public List<int> RecentTypes { get; set; }
        /// <summary>Where the main window's sections are; null for the arrangement the editor comes with.</summary>
        public WindowLayout Layout { get; set; }

        public static List<Bookmark> StartingBookmarks() => new List<Bookmark>
        {
            new Bookmark { Name = "Castle British", Map = 9, X = 502, Row = 554 },
            new Bookmark { Name = "Moonglow", Map = 9, X = 715, Row = 420 },
            new Bookmark { Name = "Bridge west of Britain (test spot)", Map = 9, X = 467, Row = 505 },
            new Bookmark { Name = "Cave to New Magincia", Map = 9, X = 573, Row = 262 },
        };

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "U9Editor");
        static string FilePath => Path.Combine(Folder, "settings.json");

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException) { }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                U9Editor.Core.SafeFiles.WriteText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }

    /// <summary>A named place: map, point looked at, and how the camera looked.</summary>
    public sealed class Bookmark
    {
        public string Name { get; set; }
        public int Map { get; set; }
        public float X { get; set; }
        public float Row { get; set; }
        public float Distance { get; set; } = 40;
        public float Pitch { get; set; } = 50;
        public float Yaw { get; set; }
        public string MapName { get; set; }
        public override string ToString() => $"{Name}   (map {Map}{(string.IsNullOrEmpty(MapName) ? "" : " " + MapName)}, {X:0}, {Row:0})";
    }
}
