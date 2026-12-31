using System;
using System.Linq;
using Avalonia;
using Avalonia.Interactivity;

namespace U9Editor.App
{
    /// <summary>Game > Saved games: what <see cref="SaveWindow"/> needs of the open game. It also opens without one, to repair a file.</summary>
    public partial class MainWindow : ISaveHost
    {
        SaveWindow saveWindow;

        void OnOpenSaves(object sender, RoutedEventArgs e)
        {
            if (saveWindow != null) { saveWindow.Activate(); return; }
            saveWindow = new SaveWindow(this);
            saveWindow.Closed += (s, a) => saveWindow = null;
            saveWindow.Show(this);
        }

        /// <summary>Whether the window holds unsaved changes (the main window asks before closing).</summary>
        bool SavesUnsaved => saveWindow?.HasChanges == true;

        string ISaveHost.GameRoot => game?.Root;
        string ISaveHost.MapName(int map) => maps.FirstOrDefault(m => m.Number == map)?.Name;
        string ISaveHost.FlagName(int flag) => triggerNames?.GlobalName(flag);

        (int Map, double X, double Row, int Z)? ISaveHost.Middle() =>
            current != null && View.KitPointAt(new Point(View.Bounds.Width / 2, View.Bounds.Height / 2)) is { } k
                ? (current.Number, k.MapX / 128, k.MapY / 128, (int)MathF.Round(k.Z)) : null;
    }
}
