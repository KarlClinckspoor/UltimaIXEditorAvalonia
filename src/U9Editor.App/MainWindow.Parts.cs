using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using U9Editor.Core;

namespace U9Editor.App
{
    // Joining by open ends with several pieces at once: the selected group, what was copied, and the prefabs of the library.
    public partial class MainWindow
    {
        /// <summary>The library's prefabs as last read, by file and its time.</summary>
        readonly Dictionary<string, (DateTime Time, Prefab Prefab)> savedParts = new();
        TextBlock partsHeading;

        void Heading(ref TextBlock heading, string text) =>
            EndCards.Children.Add(heading = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Width = 284, Margin = new Thickness(2, 6, 0, 2) });

        /// <summary>First in the panel: the selected objects, which move here, and what Ctrl+C took.</summary>
        void AddOwnParts(PlacedEnd end)
        {
            var group = View.Selection.Where(o => !o.Source.Removed).ToList();
            var own = group.Select(o => o.Source).ToHashSet();
            TextBlock heading = null;
            if (group.Count > 1 && !own.Contains(end.Object))
            {
                var part = JoinedPart.Of(library, group);
                var ways = part.WaysTo(end);
                if (ways.Count > 0) Heading(ref heading, $"Move the {group.Count} selected objects here");
                foreach (var way in ways)
                    AddPartCard(part, way, "selected", $"The {group.Count} selected objects, by this end", part.Overlap(endMap, way, own) > EndMap.MostOverlap,
                                () => editor.JoinGroup(group, part, way, GhostStep), () =>
                                {
                                    LeaveEnds();
                                    if (!Joined(() => editor.JoinGroup(group, part, way))) return;
                                    StatusText.Text = $"Joined the {group.Count} objects there. Ctrl+Z takes them back.";
                                });
            }
            if (prefabClip is { Objects.Count: > 1 } && JoinedPart.Of(library, prefabClip) is { } copied && copied.WaysTo(end).Count > 0)
            {
                Heading(ref heading, "What was copied");
                AddPrefabCards(end, prefabClip, copied, "copied");
            }
            if (heading != null) Heading(ref heading, "Single pieces");
        }

        /// <summary>After the pieces: the prefabs of the library that fit.</summary>
        void AddSavedParts(PlacedEnd end)
        {
            EndPartsButton.IsVisible = false;
            if (!Directory.Exists(PrefabFolder)) return;
            foreach (var f in Directory.EnumerateFiles(PrefabFolder, "*" + Prefab.Extension).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var time = File.GetLastWriteTimeUtc(f);
                if (!savedParts.TryGetValue(f, out var saved) || saved.Time != time)
                {
                    try { saved = (time, Prefab.Load(f)); }
                    catch (Exception) { saved = (time, null); }         // the section Prefabs says what is wrong with it
                    savedParts[f] = saved;
                }
                if (saved.Prefab is not { } p || p.Objects.Count == 0) continue;
                var part = JoinedPart.Of(library, p);
                if (part.WaysTo(end).Count == 0) continue;
                if (!EndPartsButton.IsVisible) Heading(ref partsHeading, "From the prefab library");
                EndPartsButton.IsVisible = true;
                AddPrefabCards(end, p, part, string.IsNullOrWhiteSpace(p.Name) ? Path.GetFileNameWithoutExtension(f) : p.Name);
            }
        }

        void OnEndParts(object sender, RoutedEventArgs e) => EndScroll.Offset = new Avalonia.Vector(0, partsHeading.Bounds.Y);

        void AddPrefabCards(PlacedEnd end, Prefab p, JoinedPart part, string name)
        {
            foreach (var way in part.WaysTo(end))
                AddPartCard(part, way, name, $"{name}: {p.Describe()}", part.Overlap(endMap, way) > EndMap.MostOverlap,
                            // to look at: the objects only
                            () => editor.PastePrefab(new Prefab { Name = p.Name, Width = p.Width, Height = p.Height, Objects = p.Objects }, 0, 0,
                                                     new PasteOptions { Exact = (way.Position, way.Yaw), NewLinks = false, Description = GhostStep }),
                            () => PutPrefab(end, p, way, name));
        }

        void AddPartCard(JoinedPart part, JoinedPart.Way way, string name, string tip, bool stands, Action attempt, Action put) =>
            AddCard(-1 - System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(part), PartPicture(part, way), name.Length > 13 ? name[..12] + "…" : name, tip, stands, () => ShowGhost(attempt), put);

        bool Joined(Action act)
        {
            bool done = false;
            ghosting = true;            // the ends are read once, after it
            try { done = Edit(act); }
            finally { ghosting = false; }
            if (done) { FitDoorways(); RefreshEnds(); UpdateTitle(); }
            return done;
        }

        void PutPrefab(PlacedEnd at, Prefab p, JoinedPart.Way way, string name)
        {
            CloseEndPanel();
            var o = PasteOptionsFromPanel();
            (o.Exact, o.Description) = ((way.Position, way.Yaw), JoinStep);
            PasteResult r = null;
            if (!Joined(() => r = editor.PastePrefab(p, 0, 0, o)) || r == null) return;
            joinedAt.Add((at.Place, at.Direction));
            if (r.Objects.Count > 0) View.SetSelection(r.Objects, r.Objects[^1]);
            if (endMap.NextOf(r.Objects.Select(x => x.Source).ToHashSet(), at.Direction) is { Blocked: false } next) OpenEndPanel(next);
            StatusText.Text = $"Joined {name}, {r.Objects.Count} objects{(r.Notes.Count > 0 ? "; " + string.Join("; ", r.Notes) : "")}. Ctrl+Z takes it back.";
        }

        /// <summary>A part seen from above, as it would lie on the map: lighter is higher, green is the end that meets, red the others.</summary>
        Control PartPicture(JoinedPart part, JoinedPart.Way way)
        {
            float turn = way.Yaw - View.UpOnMap() + 90;
            var floor = part.Floor(turn).ToList();
            var face = new Grid { Width = CardSize, Height = CardSize };
            if (floor.Count == 0) return face;
            Vector2 min = floor.Select(f => f.At).Aggregate(Vector2.Min), max = floor.Select(f => f.At).Aggregate(Vector2.Max), middle = (min + max) / 2;
            float scale = (CardSize - 22) / Math.Max(FloorPlan.Cell, Math.Max(max.X - min.X, max.Y - min.Y)), low = floor.Min(f => f.Height), high = floor.Max(f => f.Height);
            var px = new byte[CardSize * CardSize * 4];
            int r = (int)MathF.Ceiling(FloorPlan.Cell * scale * 0.7f);
            foreach (var (at, height) in floor.OrderBy(f => f.Height))
            {
                int x0 = (int)(CardSize / 2f + (at.X - middle.X) * scale), y0 = (int)(CardSize / 2f - (at.Y - middle.Y) * scale);
                byte light = (byte)(110 + 110 * (high > low ? (height - low) / (high - low) : 0.5f));
                for (int y = Math.Max(0, y0 - r / 2); y < Math.Min(CardSize, y0 + r / 2 + 1); y++)
                    for (int x = Math.Max(0, x0 - r / 2); x < Math.Min(CardSize, x0 + r / 2 + 1); x++)
                    {
                        int i = (y * CardSize + x) * 4;
                        (px[i], px[i + 1], px[i + 2], px[i + 3]) = (light, (byte)(light * 0.9), (byte)(light * 0.75), 255);
                    }
            }
            face.Children.Add(new Image { Width = CardSize, Height = CardSize, Source = ToBitmap(px, CardSize) });
            face.Children.Add(Marks(part.Ends, way.Number, p =>
            {
                var q = KitCatalog.ToMap(p, turn);
                return new Vector2(CardSize / 2f + (q.X - middle.X) * scale, CardSize / 2f - (q.Y - middle.Y) * scale);
            }, scale));
            return face;
        }
    }
}
