using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using U9.Formats.Objects;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>
    /// The Room tool: squares are painted or erased, and the pieces of a family follow. A click on a wall offers its doorways and
    /// windows; an open end offers rooms to start behind it; a corridor that comes to a wall opens it.
    /// </summary>
    public partial class MainWindow
    {
        const string FromPattern = "the wall pattern (three clicks)";

        /// <summary>A stroke under way: the room, and from which square to which.</summary>
        sealed class RoomStroke
        {
            public Room Room;
            public bool IsNew, Erase, Free;
            /// <summary>Of a new room: on the ground, which it has to clear.</summary>
            public bool OnGround;
            public (int X, int Y) From, To;
            public HashSet<(int X, int Y)> Passed = new();
            public IEnumerable<(int X, int Y)> Squares => Free ? Passed : Room.Rectangle(From, To);
        }

        RoomStroke roomStroke;
        bool roomFamilyPicked, quiet, fitting;

        RoomFamily FamilyPicked => RoomFamily.Named(KitFamily.SelectedItem as string);
        bool RoomPainting => kitTool == KitTool.Room && FamilyPicked != null;

        void InitRooms()
        {
            KitFamily.ItemsSource = RoomFamily.All.Select(f => f.Name).Append(FromPattern).ToList();
            KitFamily.SelectedIndex = 0;
            KitFamily.SelectionChanged += (s, e) => { KitFloorRow.IsVisible = FamilyPicked == null; if (kitTool == KitTool.Room) StopKit("Room stopped: press Room again for the other pieces."); };
            KitFamily.DropDownOpened += (s, e) => roomFamilyPicked = true;
            View.ToolPress = RoomPress;
            View.ToolMove = RoomMove;
            View.ToolRelease = RoomRelease;
        }

        /// <summary>Until one is picked, rooms are of the family the kit has most of.</summary>
        void SuggestFamily()
        {
            if (roomFamilyPicked || kit == null || kitTool == KitTool.Room) return;
            int Used(RoomFamily f) => f.Pieces.Sum(p => kit.Pieces.TryGetValue(p.Type, out var k) ? k.Count : 0);
            if (RoomFamily.All.MaxBy(Used) is { } most && Used(most) > 0) KitFamily.SelectedItem = most.Name;
        }

        void StartRoomTool()
        {
            StopKit(null);
            LeaveEnds();
            kitTool = KitTool.Room;
            View.KitMode = true;
            View.Placing = true;
            ShowMode();
            // one looks into a room from above only without the backs of its ceiling
            if (!View.State.AsGame) { AsGameItem.IsChecked = View.State.AsGame = true; View.Redraw(); }
            StatusText.Text = $"Room of {FamilyPicked.Name}: drag over its squares, Ctrl+drag takes squares away. [ and ] turn a new room, Esc stops.";
            View.Focus();
        }

        // ---- painting

        (Room Room, (int X, int Y) Square, bool Painted)? RoomAt(Point p)
        {
            (Room Room, (int, int) Square, bool Painted, float Far)? best = null;
            foreach (var r in editor.Rooms())
            {
                if (KitFixedHeight is { } h && Math.Abs(r.Origin.Z - h) > 16) continue;
                if (View.LevelPointAt(p, r.Origin.Z) is not { } at) continue;
                var s = r.SquareAt(at);
                bool painted = r.Squares.Contains(s);
                // the squares round a room go on with it, unless another kind of room is to be made
                if (!painted && (r.Family != FamilyPicked || !Room.Rectangle((s.X - 1, s.Y - 1), (s.X + 1, s.Y + 1)).Any(r.Squares.Contains))) continue;
                float far = Vector3.Distance(View.EyeOnMap, MapView.OnMap(new Vector3(at, r.Origin.Z)));
                if (best is { } b && (b.Painted, -b.Far).CompareTo((painted, -far)) >= 0) continue;
                best = (r, s, painted, far);
            }
            return best is { } x ? (x.Room, x.Square, x.Painted) : null;
        }

        Room NewRoomAt(MapView.KitPoint p) => Room.At(FamilyPicked, new Vector3(MathF.Round(p.MapX), MathF.Round(p.MapY), KitFixedHeight ?? MathF.Round(p.Z)), kitYaw);

        bool RoomPress(Point p, KeyModifiers keys)
        {
            if (!RoomPainting || editor?.Fixed == null || EndsOn && EndArrows.At(p) != null) return false;
            LeaveEnds();
            bool erase = keys.HasFlag(KeyModifiers.Control);
            if (RoomAt(p) is { } r) roomStroke = new RoomStroke { Room = r.Room, Erase = erase, From = r.Square, To = r.Square };
            else if (!erase && View.KitPointAt(p) is { } k) roomStroke = new RoomStroke { Room = NewRoomAt(k), IsNew = true, OnGround = k.On == null && KitFixedHeight == null };
            else
            {
                StatusText.Text = erase ? "There is no square of a room here to take away." : "Nothing under the mouse to build on: set a build height to build in empty space.";
                roomStroke = null;
                return true;        // the view does not turn in the middle of painting
            }
            roomStroke.Free = KitFree.IsChecked == true;
            roomStroke.Passed.Add(roomStroke.From);
            ShowStroke();
            return true;
        }

        void RoomMove(Point p)
        {
            if (roomStroke is not { } s || View.LevelPointAt(p, s.Room.Origin.Z) is not { } at) return;
            var to = s.Room.SquareAt(at);
            if (to == s.To) return;
            // a slip towards the horizon is no room
            if (Math.Abs(to.X - s.From.X) > 40 || Math.Abs(to.Y - s.From.Y) > 40) return;
            // every square on the way, also of a quick stroke
            int steps = Math.Max(Math.Abs(to.X - s.To.X), Math.Abs(to.Y - s.To.Y));
            for (int i = 1; i <= steps; i++) s.Passed.Add(((int)MathF.Round(s.To.X + (to.X - s.To.X) * (float)i / steps), (int)MathF.Round(s.To.Y + (to.Y - s.To.Y) * (float)i / steps)));
            s.To = to;
            ShowStroke();
        }

        void ShowStroke()
        {
            var s = roomStroke;
            EndArrows.Floor = s.Room;
            EndArrows.Stroke = s.Squares.ToList();
            EndArrows.Erasing = s.Erase;
            EndArrows.InvalidateVisual();
            var (w, h) = (Math.Abs(s.To.X - s.From.X) + 1, Math.Abs(s.To.Y - s.From.Y) + 1);
            HoverText.Text = $"{(s.Erase ? "take away" : s.IsNew ? "new room" : "paint")}: {(s.Free ? $"{s.Passed.Count} squares" : $"{w} × {h} squares, {w * s.Room.Family.Square / 128.0:0.#} × {h * s.Room.Family.Square / 128.0:0.#} points")}";
        }

        void RoomRelease(Point p, bool dragged)
        {
            if (roomStroke is not { } s) return;
            EndRoomStroke();
            var squares = s.Squares.ToList();
            // a click on what is painted already: the wall or floor there is to become another
            if (!dragged && !s.Erase && s.Room.Squares.Contains(s.From)) { if (View.KitPointAt(p)?.On is { } on) { View.SelectObject(on); OpenWallPanel(on); } return; }
            var room = s.Room;
            if (s.OnGround)
            {
                // the floor lies just over the highest ground under it
                float top = squares.SelectMany(q => new[] { (0f, 0f), (0.5f, 0.5f), (1, 0), (0, 1), (1, 1) }.Select(d => room.OnMap(q.X + d.Item1, q.Y + d.Item2))).Max(c => editor.GroundZ(c.X, c.Y));
                room = room with { Origin = room.Origin with { Z = top + 4 } };
            }
            var next = room.Painted(squares, s.Erase);
            if (next.Squares.SetEquals(room.Squares)) return;
            Room made = null;
            int before = room.Loose.Count;
            if (!Edit(() => made = editor.ChangeRoom(next, s.Erase ? "erase squares" : s.IsNew ? $"room of {squares.Count} squares" : "paint squares"))) return;
            FitDoorways();
            UpdateTitle();
            string said = made.Squares.Count == 0 ? "The room is gone." : $"The room has {made.Squares.Count} square{(made.Squares.Count == 1 ? "" : "s")} and {made.Pieces.Count} pieces.";
            if (made.Loose.Count > 0) said += $" {made.Loose.Count} place{(made.Loose.Count == 1 ? " was" : "s were")} changed by hand and left alone.";
            if (made.Squares.Count > 0 && Stands(made)) said += " It stands in other pieces.";
            StatusText.Text = said + (made.Squares.Count > 0 ? " Click a wall for doorways and windows; Ctrl+Z takes the stroke back." : " Ctrl+Z brings it back.");
        }

        /// <summary>Whether pieces of a room stand in pieces that are not of it.</summary>
        bool Stands(Room r)
        {
            if (library == null) return false;
            var own = r.Pieces.Values.ToHashSet();
            var others = new EndMap(library, editor.Fixed.Objects.Where(o => !own.Contains(o)));
            return (r.Plan() ?? new()).Values.Any(p => others.Overlap(p) > 0.1f);
        }

        void EndRoomStroke()
        {
            roomStroke = null;
            EndArrows.Stroke = Array.Empty<(int, int)>();
            EndArrows.Floor = null;
            EndArrows.InvalidateVisual();
        }

        /// <summary>The square under the mouse, of the room that is there or of a new one.</summary>
        void RoomHover(MapView.KitPoint p)
        {
            if (roomStroke != null || View.MouseAt is not { } at) return;
            var r = RoomAt(at);
            EndArrows.Floor = r?.Room ?? NewRoomAt(p);
            EndArrows.Stroke = new[] { r?.Square ?? (0, 0) };
            EndArrows.Erasing = false;
            EndArrows.InvalidateVisual();
            HoverText.Text = r is { } x ? $"room of {x.Room.Squares.Count} squares, {x.Room.Family.Name}{(x.Painted ? ": a click changes its wall" : ": paint on")}"
                : FormattableString.Invariant($"new room of {FamilyPicked.Name} at ({p.MapX / 128:F2}, {p.MapY / 128:F2}) z {KitFixedHeight ?? (int)p.Z}, turned {kitYaw:0.#}°");
        }

        // ---- corridors and walls

        /// <summary>Runs an undo or a redo: what it brings back is as it was, and nothing is opened or closed for it.</summary>
        void Quietly(Action a)
        {
            bool was = quiet;
            quiet = true;
            try { a(); }
            finally { quiet = was; }
        }

        /// <summary>After an edit by hand, once it is done: opens and closes walls where corridors came and went.</summary>
        void FitSoon()
        {
            if (quiet || ghosting || fitting || editor?.Fixed == null || editor.UndoDescription is GhostStep or WallPreviewStep || editor.Rooms().Count == 0) return;
            if (library == null) { StartLibrary(); return; }
            fitting = true;
            var ed = editor;
            Dispatcher.UIThread.Post(() =>
            {
                fitting = false;
                if (editor != ed || kitGhost != null || roomGhost || editor.UndoDescription is null or GhostStep or WallPreviewStep) return;
                if (FitDoorways() is { } said) { StatusText.Text += " " + said; UpdateTitle(); }
            });
        }

        string FitDoorways()
        {
            if (library == null || editor.Rooms().Count == 0) return null;
            string said = null;
            var map = new EndMap(library, editor.Fixed.Objects);
            Quietly(() => Edit(() => said = editor.FitDoorways(map, library)));
            return said;
        }

        bool roomGhost;

        /// <summary>Shows a change as an edit that is taken out again.</summary>
        void ShowGhost(Action change) { editor?.HoldRedo(); if (Edit(change)) roomGhost = true; }

        void DropRoomGhost()
        {
            if (!roomGhost) return;
            roomGhost = false;
            if (editor?.UndoDescription == GhostStep) Quietly(() => { editor.Undo(); editor.ForgetRedo(); });
        }

        SceneObject wallPicked;

        /// <summary>A click on a wall, a doorway or a floor of a room's kind, of a painted room or any other.</summary>
        void WallClicked()
        {
            if (EndsOn && kitTool == KitTool.None && View.Selection.Count == 1 && !EndPanel.IsVisible) OpenWallPanel(View.Selection[0]);
        }

        static string RoleInWords(RoomPiece p) => p.Role switch { RoomRole.Opening => p.Door != null || p.Rims.Any(r => r > 0) ? "doorway" : "window", RoomRole.Wall => "plain wall", _ => "floor" };

        void OpenWallPanel(SceneObject o)
        {
            CloseEndPanel();
            if (o == null || o.Source.Map != editor.Fixed || library == null || RoomFamily.With(o.Source.Type) is not { } family || family.Piece(o.Source.Type) is not { Role: RoomRole.Tile or RoomRole.Wall or RoomRole.Opening } is_) return;
            var of = editor.RoomOf(o.Source);
            var role = is_.Role == RoomRole.Tile ? RoomRole.Tile : RoomRole.Wall;
            var choices = new List<(RoomPiece Piece, Func<string, SceneObject> Do)>();
            foreach (var p in family.Pieces.Where(p => p.Role == role || role == RoomRole.Wall && p.Role == RoomRole.Opening))
            {
                if (of is { } at)
                {
                    // the plain walls of a cave differ in thickness only, which the room sees to
                    if (p.Role == RoomRole.Wall && p != family.Of(RoomRole.Wall).First()) continue;
                    var next = at.Room.With(at.Key, p.Type);
                    if (next.Types() != null) choices.Add((p, step =>
                    {
                        // the room as it is now: an undo may have changed it while the cards were there
                        if (editor.RoomOf(o.Source) is not { } now) throw new InvalidOperationException("That wall is no longer part of the room. Click it again.");
                        return editor.Objects.Of(editor.ChangeRoom(now.Room.With(now.Key, p.Type), step).Pieces.GetValueOrDefault(now.Key));
                    }));
                }
                else if (p == is_ || MapEditor.Exchanged(o.Source, p.Type) != null) choices.Add((p, step => editor.ExchangePiece(o.Source, p.Type, step)));
            }
            if (choices.Count < 2) return;
            wallPicked = o;
            EndPanelTitle.Text = $"{(role == RoomRole.Tile ? "Floor" : "Wall")} of {family.Name}: {choices.Count} to pick from";
            EndPanelNote.Text = "Point to try, click to put it there. Esc closes." + (of == null ? " This piece belongs to no painted room." : "");
            EndCards.Children.Clear();
            EndRoomsButton.IsVisible = false;
            EndScroll.Offset = default;
            OfferLevels(of);
            cards = new();
            var todo = new List<CardPicture>();
            foreach (var (p, act) in choices)
            {
                bool now = p == is_ || of != null && p.Role == RoomRole.Wall && is_.Role == RoomRole.Wall;
                AddCard(p.Type, WallPicture(p, todo), $"{p.Type}{(now ? "  now" : "")}", $"{Called(p.Type)}\n{RoleInWords(p)}{(now ? ", stands here now" : "")}", false,
                        () => { if (!now) ShowGhost(() => act(GhostStep)); }, () =>
                        {
                            CloseEndPanel();
                            if (now) return;
                            SceneObject there = null;
                            if (!Edit(() => there = act("exchange " + RoleInWords(p)))) return;
                            FitDoorways();
                            if (there != null) View.SelectObject(there);
                            RefreshEnds();
                            UpdateTitle();
                            StatusText.Text = $"Put {Called(p.Type)} there. {(Room.DoorOf(library, p.Type) != null ? "Click its arrow to go on with a corridor. " : "")}Ctrl+Z takes it back.";
                            if (p.Down + p.Up > 0) OpenWallPanel(there);        // with the offer of the room it leads to
                        });
            }
            DrawCards(todo);
            EndPanel.IsVisible = true;
            PlaceEndPanel();
        }

        /// <summary>A wall as it is seen from inside the room, a floor from above.</summary>
        Control WallPicture(RoomPiece p, List<CardPicture> todo)
        {
            bool tile = p.Role == RoomRole.Tile;
            return CardImage(new CardPicture(p.Type, tile ? 30 : p.Corners == 3 ? 180 : 90, tile ? 50 : 12), todo);
        }

        /// <summary>The cards for rooms behind an open end, one for each doorway that fits.</summary>
        void AddRoomCards(PlacedEnd end, List<CardPicture> todo)
        {
            EndRoomsButton.IsVisible = false;
            if (end.End.IsDoor) return;
            var rooms = RoomFamily.All.SelectMany(f => f.Of(RoomRole.Opening).Select(p => (Piece: p, Room: Room.BehindEnd(library, f, p.Type, end)))).Where(r => r.Room != null)
                                      .OrderByDescending(r => joinUse?.Used(r.Piece.Type) ?? 0).ToList();
            if (rooms.Count == 0) return;
            EndRoomsButton.IsVisible = true;
            EndCards.Children.Add(roomsHeading = new TextBlock { Text = "Start a room behind", FontSize = 12, FontWeight = FontWeight.SemiBold, Width = 284, Margin = new Thickness(2, 6, 0, 2) });
            foreach (var (p, room) in rooms)
                AddCard(p.Type, WallPicture(p, todo), $"{p.Type}", $"A room of {room.Family.Name}, two squares wide, with\n{Called(p.Type)}", room.Plan().Values.Any(q => endMap.Overlap(q) > 0.1f),
                        () => ShowGhost(() => editor.ChangeRoom(room, GhostStep)), () =>
                        {
                            LeaveEnds();
                            Room made = null;
                            if (!Edit(() => made = editor.ChangeRoom(room, "start a room"))) return;
                            FitDoorways();
                            RefreshEnds();
                            UpdateTitle();
                            roomFamilyPicked = true;
                            if (KitFamily.SelectedItem as string != room.Family.Name) KitFamily.SelectedItem = room.Family.Name;
                            StartRoomTool();
                            StatusText.Text = $"A room of {made.Squares.Count} squares behind {Called(p.Type)}: drag from it to paint on, Ctrl+drag takes squares away, Esc stops.";
                        });
        }

        TextBlock roomsHeading;
        void OnEndRooms(object sender, RoutedEventArgs e) => EndScroll.Offset = new Avalonia.Vector(0, roomsHeading.Bounds.Y);

        /// <summary>By how much an open end misses what is near it, and the offer to bring that here.</summary>
        void ShowMiss(PlacedEnd end)
        {
            EndMiss.IsVisible = false;
            if (editor.NearlyMet(endMap, library, end) is not { } other) return;
            var miss = other.Place - end.Place;
            float along = Vector2.Dot(new Vector2(miss.X, miss.Y), end.Out), across = end.Out.X * miss.Y - end.Out.Y * miss.X;
            var with = editor.JoinedTo(endMap, other.Piece);
            bool room = editor.RoomOf(other.Piece) != null, one = with.Contains(end.Object);
            var ways = new List<string>();
            if (MathF.Abs(along) >= 0.5f) ways.Add(FormattableString.Invariant($"{MathF.Abs(along):0} {(along > 0 ? "too short" : "too long")}"));
            if (MathF.Abs(across) >= 0.5f) ways.Add(FormattableString.Invariant($"{MathF.Abs(across):0} to the {(across > 0 ? "right" : "left")} of it"));
            if (MathF.Abs(miss.Z) >= 0.5f) ways.Add(FormattableString.Invariant($"{MathF.Abs(miss.Z):0} {(miss.Z > 0 ? "below" : "above")} it"));
            if (ways.Count == 0) return;
            EndMissText.Text = $"This end nearly meets {(room ? "a room" : Called(other.Piece.Type))}: {string.Join(", ", ways)}." + (one ? " The two are joined another way, so neither can be moved alone." : "");
            EndMissButton.IsVisible = !one;
            RoomBelowButton.IsVisible = RoomAboveButton.IsVisible = false;
            EndMissButton.Content = room ? "Bring that room here" : "Bring it here";
            EndMiss.IsVisible = true;
        }

        void OnBringHere(object sender, RoutedEventArgs e)
        {
            if (endPicked is not { } end) return;
            LeaveEnds();
            int moved = 0;
            if (!Edit(() => Quietly(() => moved = editor.BringTo(endMap, library, end)))) return;
            FitDoorways();
            RefreshEnds();
            UpdateTitle();
            StatusText.Text = $"Moved {moved} object{(moved == 1 ? "" : "s")}: the two are joined. Ctrl+Z takes it back.";
        }

        /// <summary>At a hole in a room's floor or ceiling: the offer to make the room it leads to, unless one is there.</summary>
        void OfferLevels((Room Room, RoomKey Key)? of)
        {
            bool Free(bool below) => of is { } at && at.Room.Beyond(at.Key, below) is { } r && !editor.Rooms().Any(x => x.Family == r.Family && Vector3.Distance(x.Origin, r.Origin) < 3);
            RoomBelowButton.IsVisible = Free(true);
            RoomAboveButton.IsVisible = Free(false);
            EndMissButton.IsVisible = false;
            EndMiss.IsVisible = RoomBelowButton.IsVisible || RoomAboveButton.IsVisible;
            EndMissText.Text = "The hole leads nowhere yet.";
        }

        void OnRoomBelow(object sender, RoutedEventArgs e) => MakeLevel(true);
        void OnRoomAbove(object sender, RoutedEventArgs e) => MakeLevel(false);

        void MakeLevel(bool below)
        {
            if (wallPicked == null || editor.RoomOf(wallPicked.Source) is not { } at || at.Room.Beyond(at.Key, below) is not { } room) return;
            CloseEndPanel();
            Room made = null;
            if (!Edit(() => made = editor.ChangeRoom(room, below ? "room below" : "room above"))) return;
            RefreshEnds();
            UpdateTitle();
            StatusText.Text = $"Made a room {MathF.Abs(room.Origin.Z - at.Room.Origin.Z):0} {(below ? "lower" : "higher")}, its floor at object height {room.Origin.Z:0}: take that as the build height to paint on there. Ctrl+Z takes it back.";
        }

        void SelectRoom(Room r)
        {
            var its = r.Pieces.Values.Select(editor.Objects.Of).Where(o => o != null).ToList();
            View.SetSelection(its, its.FirstOrDefault());
            StatusText.Text = $"Selected the {its.Count} pieces of the room: they move and turn together, and it stays a room.";
        }
    }
}
