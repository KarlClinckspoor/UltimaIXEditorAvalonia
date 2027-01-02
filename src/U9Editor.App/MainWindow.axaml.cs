using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9.Formats.Models;
using U9.Formats.Objects;
using U9.Formats.Terrain;
using U9.Formats.Triggers;
using U9Editor.Core;
using U9Editor.Render;

namespace U9Editor.App
{
    public partial class MainWindow : Window
    {
        readonly Settings settings = Settings.Load();
        GameFolder game;
        ObjectTemplates templates;
        /// <summary>Britannia's transition textures, for maps that have none; read when first needed.</summary>
        Lazy<TerrainTransitions> britannia;
        TextureStore textureFile;
        OwnPieces ownPieces;
        ModelStore models;
        TypeTable typeTable;
        ModelScene modelScene;
        TypeNames typeNames;
        MapLinks mapLinks;
        ObjectMap currentNonfixed;
        /// <summary>Editing sessions of the maps opened, kept while they have changes or undo steps.</summary>
        readonly Dictionary<int, MapEditor> editors = new Dictionary<int, MapEditor>();
        MapEditor editor;
        SceneObject selected;
        bool closeAnyway;
        (double X, double Row)? lookAfterLoad;

        List<TypeItem> allTypes = new List<TypeItem>();
        TriggerScripts triggerScripts;

        sealed class LinkItem
        {
            public MapLink Link;
            public string Text;
            public override string ToString() => Text;
        }
        string objectStatus;
        List<MapEntry> maps = new List<MapEntry>();
        TerrainMap terrain;
        TerrainTextures textures;
        MapEntry current;
        bool screenshotTaken;

        public MainWindow()
        {
            InitializeComponent();
            if (Program.Width > 0 && Program.Height > 0) { Width = Program.Width; Height = Program.Height; }
            NorthItem.IsChecked = settings.NorthIsRowZero;
            // the hover readout has its own place, so messages about edits stay until the next one
            View.Hovered += h => HoverText.Text = objectStatus ?? Describe(h, "");
            View.Picked += h => HoverText.Text = objectStatus ?? Describe(h, "selected ");
            View.ObjectHovered += o => objectStatus = o == null ? null : o + StepsOn(o);
            View.ObjectPicked += o => { objectStatus = o != null ? "selected " + o : null; Select(o); keysWindow?.Refresh(); };
            View.ObjectDragging += (o, x, y, z) => StatusText.Text = $"moving {o.Called ?? "type " + o.Source.Type} to ({x / 128.0:F2}, {y / 128.0:F2}) z {z}   (Esc puts it back)";
            View.ObjectDragged += (o, x, y, z) => Edit(() => { editor.Move(o, x, y, z, View.DragRotation); StatusText.Text = Moved(o); });
            View.GroupDragged += (g, d) => Edit(() =>
            {
                editor.MoveRigid(g, d, null, default);
                StatusText.Text = $"Moved {g.Count} objects by ({d.X / 128.0:0.##}, {d.Y / 128.0:0.##}) points. Ctrl+Z undoes it.";
            });
            Deactivated += (_, _) => View.LetKeysGo();
            View.BoxChanged += ShowBox;
            View.SelectionChanged += () => { if (View.Selection.Count > 1) Select(selected); keysWindow?.Refresh(); };
            InitObjectPanel();
            View.PlaceAt += OnPlaceAt;
            View.PasteAt += OnPasteAt;
            InitLayout();
            InitTypeLists();
            InitSeeing();
            InitHighways();
            InitPeople();
            InitInside();
            InitProperties();
            View.MenuAsked += OnMenuAsked;
            InitKit();
            InitPlay();
            RefreshPrefabList();
            ApplyTheme(Program.ThemeAtStart ?? settings.Theme, remember: Program.ThemeAtStart == null);
            View.ModeChanged += ShowMode;
            View.FlyChanged += ShowCamera;
            View.ObjectsTurning += d => StatusText.Text = $"turning {d:0}°   (let go to keep it, Esc puts it back)";
            View.ObjectsTurned += OnObjectsTurned;
            View.StrokeEnded += OnStrokeEnded;
            View.StrokeRefused += m => StatusText.Text = m;
            View.BrushSample += OnBrushSample;
            View.BrushWheel += OnBrushWheel;
            InitAbout();
            View.CameraChanged += ScenesFollow;
            View.CameraChanged += () => Compass.RenderTransform = new Avalonia.Media.RotateTransform(-View.Camera.Yaw);
            View.FrameDrawn += OnFrameDrawn;
            Opened += (_, _) => Avalonia.Threading.DispatcherTimer.RunOnce(SayIfNoView, TimeSpan.FromSeconds(4));
            AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (s, e) => View.CameraKeyUp(e), RoutingStrategies.Tunnel);
            InitRecovery();
            Opened += async (s, e) => { OpenAtStart(); ShowBookmarks(); await OfferLeftBehind(); };
            Closing += OnClosing;
            Closed += (s, e) => { Dispatcher.UIThread.UnhandledException -= OnUnexpected; textureFile?.Dispose(); animationStore?.Dispose(); models?.Dispose(); pictures?.Dispose(); };
            Dispatcher.UIThread.UnhandledException += OnUnexpected;
        }

        void OpenAtStart()
        {
            var g = GameFolder.TryOpen(Program.GameDataAtStart)
                    ?? GameFolder.TryOpen(settings.GameFolder)
                    ?? GameFolder.FindNear(AppContext.BaseDirectory);
            if (g == null)
            {
                _ = FindGame(asked: false);
                return;
            }
            OpenGame(g, Program.GameDataAtStart != null ? Program.MapAtStart : settings.LastMap);
            if (Program.TopDownAtStart) { TopDownItem.IsChecked = true; View.SetTopDown(true); View.FrameMap(); }
            if (!float.IsNaN(Program.LookX) && View.Raster != null)
            {
                var r = View.Raster;
                View.Camera.Target = new System.Numerics.Vector3(Program.LookX, MapSpace.WorldY(r.HeightAt((int)Program.LookX, (int)Program.LookRow)), View.Space.WorldZ(Program.LookRow));
            }
            if (!float.IsNaN(Program.Distance)) View.Camera.Distance = Program.Distance;
            if (!float.IsNaN(Program.Pitch)) View.Camera.Pitch = Program.Pitch;
            if (!float.IsNaN(Program.Yaw)) View.Camera.Yaw = Program.Yaw;
            if (Program.SceneAtStart >= 0 && Program.SceneAtStart < scenes.Count)
            {
                ShowSection(ScenesSection);
                ScenesList.SelectedIndex = Program.SceneAtStart;
                SceneTime.Value = Program.SceneTimeAtStart;
                OnSceneScrub(null, null);      // shows that moment, camera points hidden (also at 0, where the slider does not change)
            }
            PrefabsAtStart();
            KitAtStart();
            View.Redraw();
        }

        void OpenGame(GameFolder g, int mapNumber)
        {
            // the list of maps first and the box empty: whatever goes wrong below, no map of the folder before can be picked
            MapBox.ItemsSource = null;
            maps = g.Maps();
            game = g;
            notOpened.Clear();
            stamps = new FileStamps();
            templates = new ObjectTemplates(g.Root);
            FindGroundTextures(g.Root);
            britannia = new Lazy<TerrainTransitions>(() => TerrainTransitions.OfBritannia(g.Root));
            characterObjects = null;
            itemPictures.Clear();
            search = null;
            books = null;
            var booksPath = U9.Formats.Books.BookTexts.FilesIn(g.StaticFolder).FirstOrDefault();
            stamps.Note(booksPath);
            foreach (var n in new[] { "activity.flx", "highway.dat", "anim.flx", "texture8.9", "texture16.9" }) stamps.Note(U9.Mods.GamePaths.Find(g.Root, "static/" + n));
            if (booksPath != null)
                try { books = U9.Formats.Books.BookTexts.Load(booksPath); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { books = null; }
            settings.GameFolder = g.Root;
            ShowExamples();
            textureFile?.Dispose();
            textureFile = FromGame(g, "bitmap16.flx", _ => new TextureStore(g.StaticFolder));
            animationStore?.Dispose();
            animationStore = null;
            if (U9.Mods.GamePaths.Find(g.Root, "static/anim.flx") is { } animPath && File.Exists(animPath))
                try { animationStore = new AnimationStore(animPath); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { }     // the viewer says that they cannot be read
            ownPieces = new OwnPieces(g.Root);
            models?.Dispose();
            models = FromGame(g, "sappear.flx", p => new ModelStore(p));
            typeTable = FromGame(g, "types.dat", TypeTable.Load);
            typeNames = FromGame(g, "typename.flx", TypeNames.Load);
            triggerScripts = FromGame(g, "triggers.flx", TriggerScripts.Load);
            LoadTriggerNames();
            // the editors' own copies come first, so links see unsaved edits in other maps
            mapLinks = triggerScripts != null ? new MapLinks(triggerScripts, n => editors.TryGetValue(n, out var ed) ? ed.Nonfixed : LoadObjectFile("runtime", "nonfixed", n, ObjectFileKind.Nonfixed)) : null;
            viewerWindow?.Close();
            ListTypes();
            LoadSchedules();
            LoadHighways();
            KitGameOpened();
            MapBox.ItemsSource = maps;
            var pick = maps.FirstOrDefault(m => m.Number == mapNumber) ?? maps.FirstOrDefault(m => m.Number == 9) ?? maps.FirstOrDefault();
            MapBox.SelectedItem = pick;
            Title = $"U9 Editor — {g.Root}";
            RecoveryForGame();
            if (notOpened.Count > 0 && !Program.Scripted)
                Dispatcher.UIThread.Post(async () => await Ask("Some files of the game cannot be read", string.Join("\n\n", notOpened) + "\n\nThe maps open without them. Nothing is written into a file that could not be read.", ("OK", null)));
        }

        readonly List<string> notOpened = new();
        FileStamps stamps = new();

        /// <summary>A file of static/ that all maps share; null when there is none, or when it is damaged or in use, which is noted by name.</summary>
        T FromGame<T>(GameFolder g, string name, Func<string, T> open) where T : class
        {
            if (U9.Mods.GamePaths.Find(g.Root, "static/" + name) is not { } path) return null;
            stamps.Note(path);
            try { return open(path); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { notOpened.Add($"{path}: {ex.Message}"); return null; }
        }

        void OnMapChanged(object sender, SelectionChangedEventArgs e)
        {
            if (MapBox.SelectedItem is MapEntry m && m != current) LoadMap(m);
        }

        void LoadMap(MapEntry m)
        {
            KitMapLeaving();
            StopHighwayPick(null);
            CloseMeasure();
            StopFitting();
            // everything of the new map first, then the switch: a file that cannot be read leaves the map before as it was
            TerrainMap land;
            TerrainRaster raster;
            MapSpace space;
            MapEditor next;
            string repaired = null, problem = null;
            try
            {
                // a map with edits keeps them while other maps are looked at
                editors.TryGetValue(m.Number, out next);
                land = next?.Terrain ?? TerrainMap.Load(m.TerrainPath);
                raster = new TerrainRaster(land);
                space = new MapSpace(land.Width, land.Height) { NorthIsRowZero = settings.NorthIsRowZero };
                if (next != null) next.Rebind(space, raster); else next = ReadMap(m, space, raster, out repaired, out problem);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                lookAfterLoad = null;
                StatusText.Text = $"Map {m.Number} cannot be opened: {ex.Message}";
                // later: the box is still telling of its change
                Dispatcher.UIThread.Post(() => { MapBox.SelectedItem = current; StatusText.Text = $"Map {m.Number} cannot be opened: {ex.Message}"; });
                return;
            }
            terrain = land;
            (repairedOnLoad, repairProblem) = (repaired, problem);
            current = m;
            settings.LastMap = m.Number;
            View.SetMap(raster, space, MapSpace.WorldY(0) + terrain.WaterHeight / MapSpace.HeightUnitsPerPoint);
            var objects = Show(next);
            afterShown.Clear();
            LinksEdited();
            View.SetObjects(objects);
            ShowLinks(m, objects);
            if (sceneTimer != null || viewBeforeScene != null) StopScene(restore: false);
            modelScene = null;
            if (models != null && textureFile != null && typeTable != null)
            {
                var sap = models;
                modelScene = ModelScene.Build(objects, space, typeTable, sap.Read, ReadBitmap);
                View.SetModels(modelScene);
            }
            else View.SetModels(null);
            textures = null;
            if (textureFile != null)
            {
                textures = TerrainTextures.Build(raster, ReadBitmap);
                View.SetTextures(textures);
            }
            else View.SetTextures(null);
            editor.Models = modelScene;
            FillPalette();
            ShowPeople();
            Select(null);
            UpdateTitle();
            RefreshTypeList();
            View.FrameMap();
            ShowScenes();
            if (lookAfterLoad is { } look) { View.LookAt(look.X, look.Row, 30); lookAfterLoad = null; }
            ShowSlides();
            ShowHighways();
            scheduleWindow?.Changed(-1);
            ShowMapInfo();
            StatusText.Text = "A click selects, a drag turns the view, the wheel zooms, W/A/S/D move. Keys 1 to 5 pick a tool.";
            if (repairedOnLoad != null) StatusText.Text = $"Repaired damage left by an older version of the editor ({repairedOnLoad}). Ctrl+S writes it and keeps the old file as .before-repair.";
            if (editor?.RoomsLetGo > 0) StatusText.Text = $"{editor.RoomsLetGo} painted room{(editor.RoomsLetGo == 1 ? " is" : "s are")} just objects now: another program changed their pieces. Nothing was taken away.";
            if (editor?.MarksProblem is { } marks) StatusText.Text = marks;
            if (repairProblem != null) StatusText.Text = "Not checked for damage left by older versions of the editor: " + repairProblem;
        }

        void ShowMapInfo()
        {
            crowds = editor == null ? Array.Empty<string>() : Crowding.Of(new[] { editor.Fixed, editor.Nonfixed }.Where(m => m != null).SelectMany(m => m.Objects), characters);
            MapInfo.Text = $"{terrain.Width}x{terrain.Height} points, {terrain.Chunks.Count} chunks, water at height {terrain.WaterHeight}, " +
                           $"waves {terrain.WaveAmplitude}, flags 0x{terrain.Flags:X}, " +
                           $"{textures?.Layers.Count ?? 0} texture frames, " +
                           $"{View.Objects?.All.Count(o => o.Kind == ObjectFileKind.Fixed) ?? 0} fixed and {View.Objects?.All.Count(o => o.Kind == ObjectFileKind.Nonfixed) ?? 0} nonfixed objects, " +
                           $"{modelScene?.Batches.Count ?? 0} models ({modelScene?.Triangles ?? 0} triangles)" + (textures?.Missing.Count > 0 ? $" ({textures.Missing.Count} missing)" : "") + string.Concat(crowds.Select(c => "\nToo much in one place: " + c));
        }

        /// <summary>An object file of a map; null when there is none or it cannot be read.</summary>
        ObjectMap LoadObjectFile(string folder, string name, int number, ObjectFileKind kind)
        {
            try { return ReadObjectFile(folder, name, number, kind); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>The same for a map that is to be edited: one that cannot be read throws, with its name.</summary>
        ObjectMap ReadObjectFile(string folder, string name, int number, ObjectFileKind kind)
        {
            if (ObjectPath(folder, name, number) is not { } f) return null;
            try { return ObjectMap.Load(f, kind); }
            catch (InvalidDataException ex) { throw new InvalidDataException($"{f} is damaged. {ex.Message}", ex); }
        }

        void NoteFiles(MapEntry m)
        {
            stamps.Note(m.TerrainPath);
            stamps.Note(ObjectPath("static", "fixed", m.Number));
            stamps.Note(ObjectPath("runtime", "nonfixed", m.Number));
        }

        MapEditor ReadMap(MapEntry m, MapSpace space, TerrainRaster raster, out string repaired, out string problem)
        {
            repaired = problem = null;
            NoteFiles(m);
            var fx = ReadObjectFile("static", "fixed", m.Number, ObjectFileKind.Fixed);
            var nf = ReadObjectFile("runtime", "nonfixed", m.Number, ObjectFileKind.Nonfixed);
            var ed = new MapEditor(m.Number, fx, nf, SceneObjects.Build(fx, nf, space, typeNames), space, raster);
            if (m.Number != 9 && britannia is { } known) ed.OtherTransitions = () => known.Value;
            try { repaired = ed.PrepareFiles(game.Root); ed.LoadGroups(game.Root); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { problem = ex.Message; }
            return ed;
        }

        /// <summary>Makes an editor the one that is shown.</summary>
        SceneObjects Show(MapEditor next)
        {
            if (editor != null) Listen(editor, false);
            editor = next;
            Equip(editor);
            editor.Terrain = terrain;
            editor.TerrainPath = current?.TerrainPath;
            Listen(editor, true);
            WaterHeight.Text = (terrain.WaterLevel / 4f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            View.Editor = editor;       // without it the view cannot start a drag
            currentNonfixed = editor.Nonfixed;
            return editor.Objects;
        }

        /// <summary>Gives an editor what all maps share.</summary>
        void Equip(MapEditor ed)
        {
            ed.Stamps = stamps;
            ed.Scripts = triggerScripts;
            ed.Types = typeTable;
            ed.Templates = templates;
            ed.Books = books;
            ed.ModelFile = models;
            ed.TextureFile = textureFile;
            ed.Animations = animationStore;
            ed.Pieces = ownPieces;
            ed.TypesInUse = TypesOnMaps;
            ed.Highways = highways;
            ed.Schedules = npcSchedules;
            ed.Characters = characters;
            ed.TypeNames = typeNames;
            ed.HighwayPlaces = highwayPlaces;
        }

        /// <summary>The editor of a map, open or not: one that is not is read without showing it. Put it into <see cref="editors"/> once something changed.</summary>
        MapEditor EditorOf(MapEntry m)
        {
            if (editors.TryGetValue(m.Number, out var have)) return have;
            if (editor?.MapNumber == m.Number) return editor;
            NoteFiles(m);
            var land = TerrainMap.Load(m.TerrainPath);
            var space = new MapSpace(land.Width, land.Height) { NorthIsRowZero = settings.NorthIsRowZero };
            var fx = ReadObjectFile("static", "fixed", m.Number, ObjectFileKind.Fixed);
            var nf = ReadObjectFile("runtime", "nonfixed", m.Number, ObjectFileKind.Nonfixed);
            var ed = new MapEditor(m.Number, fx, nf, SceneObjects.Build(fx, nf, space, typeNames), space, new TerrainRaster(land)) { Terrain = land, TerrainPath = m.TerrainPath };
            ed.PrepareFiles(game.Root);
            ed.LoadGroups(game.Root);
            Equip(ed);
            return ed;
        }

        /// <summary>What was put right in the files of the map just opened (saved with the next Ctrl+S); null for nothing.</summary>
        string repairedOnLoad;
        /// <summary>Why the files of the map just opened could not be checked for such damage; null when they were.</summary>
        string repairProblem;

        void Listen(MapEditor ed, bool on)
        {
            ed.Changed -= OnObjectsChanged; ed.TerrainEdited -= OnTerrainEdited; ed.WaterEdited -= OnWaterEdited; ed.BookEdited -= OnBookEdited;
            ed.HighwaysEdited -= OnHighwaysEdited; ed.SchedulesEdited -= OnSchedulesEdited; ed.CharacterEdited -= OnCharacterEdited; ed.TypeRenamed -= OnTypeRenamed; ed.ScriptsEdited -= OnScriptsEdited; ed.TypeEdited -= OnTypeEdited; ed.ModelReplaced -= OnModelReplaced; ed.PiecesEdited -= OnPiecesEdited; ed.AnimationEdited -= OnAnimationEdited;
            if (!on) return;
            ed.Changed += OnObjectsChanged; ed.TerrainEdited += OnTerrainEdited; ed.WaterEdited += OnWaterEdited; ed.BookEdited += OnBookEdited;
            ed.HighwaysEdited += OnHighwaysEdited; ed.SchedulesEdited += OnSchedulesEdited; ed.CharacterEdited += OnCharacterEdited; ed.TypeRenamed += OnTypeRenamed; ed.ScriptsEdited += OnScriptsEdited; ed.TypeEdited += OnTypeEdited; ed.ModelReplaced += OnModelReplaced; ed.PiecesEdited += OnPiecesEdited; ed.AnimationEdited += OnAnimationEdited;
        }

        // ---- editing

        void OnObjectsChanged(IReadOnlyList<SceneObject> touched, bool structural)
        {
            editors[editor.MapNumber] = editor;
            EndSceneForEdit();
            View.RefreshEdited(touched, structural);
            EndsEdited();
            FitSoon();
            // zones, arrivals and scripts make the link list: rebuild it when one of them changed (undo included)
            if (current != null && (structural || touched.Any(o => o.IsLinkZone || o.IsArrival || !o.Source.Removed && o.Source.Type == 1111)))
            {
                var keep = LinksList.SelectedItem as LinkItem;
                ShowLinks(current, View.Objects);
                if (keep != null && LinksList.ItemsSource is List<LinkItem> items)
                    LinksList.SelectedItem = items.FirstOrDefault(i => i.Link.Zone == keep.Link.Zone);
            }
            // camera points make the scenes
            if (current != null && touched.Any(o => o.Kind == ObjectFileKind.Nonfixed && !o.Source.Removed && o.Source.Type == CameraPoint.Type) && sceneTimer == null) ShowScenes();
            if (HighwayLines.IsVisible && (structural || touched.Any(o => o.IsArrival))) ShowHighwayLines();
            if (structural) WarnOfCrowds();
            View.PruneSelection();
            if (selected != null && selected.Source.Removed) { View.SelectObject(null); }
            else Select(selected);
            UpdateTitle();
        }

        IReadOnlyList<string> crowds = Array.Empty<string>();

        /// <summary>Says once, behind what the edit itself says, where the map now holds more than the game has room for.</summary>
        void WarnOfCrowds()
        {
            if (editor == null) return;
            var now = Crowding.Of(new[] { editor.Fixed, editor.Nonfixed }.Where(m => m != null).SelectMany(m => m.Objects), characters);
            bool more = now.Count > crowds.Count;
            crowds = now;
            if (more) Dispatcher.UIThread.Post(() => StatusText.Text = $"{StatusText.Text} Too much in one place: {now[^1]}.");
        }

        /// <summary>Runs an edit; false, with the reason in the status bar, when it could not be done.</summary>
        bool Edit(Action a)
        {
            if (editor == null) return false;
            if (cardShown >= 0 && !ghosting) ShowCard(-1);          // what a card only shows is taken out first, while it is the newest step
            try { a(); return true; }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is InvalidDataException)
            {
                StatusText.Text = "Not done: " + ex.Message;
                if (View.Selection.Count > 0) View.RefreshEdited(View.Selection, false);
                else if (selected != null) View.RefreshEdited(new[] { selected }, false);
                return false;
            }
        }

        void Select(SceneObject o)
        {
            if (o != selected) stepped = null;
            selected = o;
            ShowLinks();
            bool on = o != null && editor != null;
            ObjectFields.IsEnabled = ObjectButtons.IsEnabled = on;
            ShowContents(on ? o : null, sameObject: propOwner == o);
            NearFollows();
            ShowHighwayOf(on ? o : null);
            ShowAbout(on ? o : null);
            PanelForObjects();
            if (!on && View.SelectedPerson is { } person) { ShowPerson(person); return; }
            if (!on)
            {
                ObjectTitle.Text = "Click an object to select it; the Move tool (2) drags it.";
                foreach (var b in ObjectBoxes) b.Show(null);
                GroupButtons.IsVisible = false;
                ObjectDetails.Text = "";
                return;
            }
            var s = o.Source;
            // a zone picked in the view picks its link in the list too
            if (o.IsLinkZone && LinksList.ItemsSource is List<LinkItem> links && links.FirstOrDefault(l => l.Link.Zone == s) is LinkItem li && LinksList.SelectedItem != li)
            {
                LinksList.SelectedItem = li;
                LinksList.ScrollIntoView(li);
            }
            ObjectTitle.Text = $"{(o.Kind == ObjectFileKind.Fixed ? "Fixed" : "Nonfixed")} #{o.Id}: {o.Called ?? "(no name)"}, type {s.Type}";
            if (View.Selection.Count > 1)
                ObjectTitle.Text = $"{View.Selection.Count} objects selected ({View.Selection.Count(x => x.Kind == ObjectFileKind.Fixed)} fixed). " +
                                   (editor.GroupOf(o)?.Count == View.Selection.Count ? "They are a group; click one again to pick it alone. " : "") +
                                   "Fields, buttons, keys and tools act on all of them as one; the numbers are those of " + ObjectTitle.Text;
            ShowPlace(s.MapX, s.MapY, s.Z);
            ShowTurns(MapEditor.Angles(s.Rotation));
            bool grouped = editor.GroupOf(o) != null;
            GroupButtons.IsVisible = View.Selection.Count > 1 || grouped;
            GroupButton.IsEnabled = View.Selection.Count > 1 && editor.GroupOf(o)?.Count != View.Selection.Count;
            UngroupButton.IsEnabled = grouped;
            ShowFlags(o);
            ObjectDetails.Text = $"flags 0x{s.Flags:X}" + (o.Kind == ObjectFileKind.Nonfixed ? $", link {s.Link}, model {s.Model}" : "") +
                                 (o.Model >= 0 ? $", draws model {o.Model}" : ", no model") + (o.IsLinkZone ? ", map link zone" : "") +
                                 $"\nchunk ({s.ChunkX / 4096}, {s.ChunkY / 4096}), file offset 0x{s.FileOffset:X}" +
                                 (s.Map.CanLeaveChunk(s) ? "" : "\nNPC.FLX points at its record, so it stays in its chunk");
        }

        void UpdateTitle()
        {
            string dirty = OpenEditors.Any(e => e.HasChanges) ? " *" : "";
            Title = $"U9 Editor — {game?.Root}{dirty}";
            UndoItem.Header = editor?.UndoDescription != null ? $"_Undo {editor.UndoDescription}" : "_Undo";
            RedoItem.Header = editor?.RedoDescription != null ? $"_Redo {editor.RedoDescription}" : "_Redo";
            MeasureAgain();
            FitAfterEdit();
            SlidesAgain();
        }

        void OnObjectPanelKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.Source is TextBox) { OnApplyObject(null, null); e.Handled = true; }
        }

        static string Moved(SceneObject o) =>
            $"Moved {o.Called ?? "type " + o.Source.Type} to ({o.Source.MapX / 128.0:F2}, {o.Source.MapY / 128.0:F2}) z {o.Source.Z}. Ctrl+Z undoes it.";

        // with several objects selected, the edit buttons and keys act on all of them
        List<SceneObject> Many => View.Selection.Count > 1 ? View.Selection.ToList() : null;

        void OnDropToGround(object sender, RoutedEventArgs e)
        {
            if (Many is { } g) { Edit(() => editor.DropGroupToGround(g)); return; }
            if (selected == null) return;
            var o = selected;
            Edit(() => editor.Move(o, o.Source.MapX, o.Source.MapY, editor.GroundZ(o.Source.MapX, o.Source.MapY)));
        }

        void OnDuplicate(object sender, RoutedEventArgs e)
        {
            if (Many is { } g)
            {
                List<SceneObject> copies = null;
                Edit(() => copies = editor.DuplicateGroup(g, 128, 0));
                if (copies != null && copies.Count > 0)
                {
                    View.SetSelection(copies, copies[^1]);
                    StatusText.Text = $"Copied {copies.Count} objects: the copies are selected, one point east.";
                }
                return;
            }
            if (selected == null) return;
            var o = selected;
            SceneObject copy = null;
            // one point east, so the copy can be seen and dragged
            Edit(() => copy = editor.Duplicate(o, o.Source.MapX + 128, o.Source.MapY, o.Source.Z));
            if (copy != null) { View.SelectObject(copy); StatusText.Text = "Copied: the copy is selected, one point east."; }
        }

        void OnDelete(object sender, RoutedEventArgs e)
        {
            if (Many is { } all)
            {
                // a click takes a whole group, with what was locked or hidden in it
                var g = all.Where(x => !x.Locked && !x.PutAway).ToList();
                int kept = all.Count - g.Count;
                string left = kept == 0 ? "" : $" {kept} locked or hidden {(kept == 1 ? "one is" : "ones are")} still there.";
                if (g.Count == 0) { StatusText.Text = "All of these are locked or hidden: nothing was deleted."; return; }
                Edit(() => { editor.RemoveGroup(g); StatusText.Text = $"Deleted {g.Count} object{(g.Count == 1 ? "" : "s")}. Ctrl+Z brings them back.{left}"; });
                return;
            }
            if (selected == null) return;
            var o = selected;
            string name = o.Called ?? "type " + o.Source.Type;       // a deleted record has the type of a free one
            Edit(() => { editor.Remove(o); StatusText.Text = $"Deleted {name}. Ctrl+Z brings it back."; });
        }

        void Turn(float degrees)
        {
            if (Many is { } g) { Edit(() => { editor.MoveRigid(g, default, About(Gizmo.Axes[2], degrees), MapEditor.TurningPoint(g)); StatusText.Text = $"Turned {g.Count} objects {degrees:0.#}° about their middle. Ctrl+Z undoes it."; }); return; }
            if (selected == null) return;
            var o = selected;
            Edit(() => editor.Rotate(o, MapEditor.Turned(o.Source.Rotation, degrees)));
        }

        void Raise(int units)
        {
            if (Many is { } g) { Edit(() => editor.MoveGroup(g, 0, 0, units, false)); return; }
            if (selected == null) return;
            var o = selected;
            Edit(() => editor.Move(o, o.Source.MapX, o.Source.MapY, o.Source.Z + units));
        }

        static bool Fine => (lastModifiers & KeyModifiers.Shift) != 0;
        static KeyModifiers lastModifiers;
        void OnTurnLeft(object sender, RoutedEventArgs e) => Turn(Fine ? 1 : 15);
        void OnTurnRight(object sender, RoutedEventArgs e) => Turn(Fine ? -1 : -15);
        void OnRaise(object sender, RoutedEventArgs e) => Raise(Fine ? 2 : 16);
        void OnLower(object sender, RoutedEventArgs e) => Raise(Fine ? -2 : -16);

        void OnUndo(object sender, RoutedEventArgs e)
        {
            DropKitTemporaries();
            try
            {
                string d = null;
                Quietly(() => d = editor?.Undo());
                StatusText.Text = d != null ? $"Undid {d}." : "Nothing to undo.";
            }
            catch (InvalidOperationException ex) { StatusText.Text = "Not undone: " + ex.Message; }
            UpdateTitle();
        }

        void OnRedo(object sender, RoutedEventArgs e)
        {
            DropKitTemporaries();
            try
            {
                string d = null;
                Quietly(() => d = editor?.Redo());
                StatusText.Text = d != null ? $"Redid {d}." : "Nothing to redo.";
            }
            catch (InvalidOperationException ex) { StatusText.Text = "Not redone: " + ex.Message; }
            UpdateTitle();
        }

        string ObjectPath(string folder, string name, int number)
        {
            string dir = GameFolder.Sub(game.Root, folder);
            return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, $"{name}.{number}", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault() : null;
        }

        void OnSave(object sender, RoutedEventArgs e)
        {
            DropKitTemporaries();
            var saving = OpenEditors.Where(x => x.HasChanges || x.RepairPending).ToList();
            // what another program has written since it was read is not written over without asking
            var others = stamps.Changed(saving.SelectMany(ed => ed.FilesToSave(ObjectPath("static", "fixed", ed.MapNumber), ObjectPath("runtime", "nonfixed", ed.MapNumber))));
            if (others.Count > 0 && !Program.Scripted)
            {
                StatusText.Text = $"Not saved: {string.Join(", ", others.Select(Path.GetFileName))} changed since it was read.";
                Dispatcher.UIThread.Post(async () =>
                {
                    string answer = await Ask("Changed by another program", $"These files were written by another program since the editor read them, such as the mod manager or a second editor:\n\n{string.Join("\n", others)}\n\nSaving now replaces them, and what the other program changed in them is lost. To keep it, cancel, make a recovery copy (File > Recovery copies) if you need your own changes, and open the game folder again.",
                        ("Cancel", null), ("Replace them", "replace"));
                    if (answer != "replace") return;
                    foreach (var p in others) stamps.Note(p);
                    OnSave(null, null);
                });
                return;
            }
            var written = new List<string>();
            string wrong = null;
            foreach (var ed in saving)
                try { written.AddRange(ed.Save(ObjectPath("static", "fixed", ed.MapNumber), ObjectPath("runtime", "nonfixed", ed.MapNumber))); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is InvalidOperationException)
                {
                    if (ex is NotAllSavedException some) written.AddRange(some.Written);
                    if (wrong == null || !wrong.Contains(ex.Message)) wrong = wrong == null ? ex.Message : wrong + " " + ex.Message;
                }
            if (wrong != null)
            {
                UpdateTitle();
                StatusText.Text = "Could not save everything: " + wrong + (written.Count > 0 ? $" (Written: {string.Join(", ", written.Select(Path.GetFileName))}.)" : "");
                return;
            }
            UpdateTitle();
            StatusText.Text = written.Count == 0 ? "No changes to save." :
                $"Saved {string.Join(", ", written.Select(Path.GetFileName))} (the first save keeps the original as .orig). Start a new game to see nonfixed changes.";
            MarkRun();
        }

        void ShowLinks(MapEntry m, SceneObjects objects)
        {
            var items = new List<LinkItem>();
            if (mapLinks != null && currentNonfixed != null)
            {
                mapLinks.Remember(m.Number, currentNonfixed);
                var zones = new HashSet<MapObject>();
                foreach (var l in mapLinks.From(m.Number).OrderBy(l => l.DestinationMap).ThenBy(l => l.Zone.PointX))
                {
                    zones.Add(l.Zone);
                    string dest = maps.FirstOrDefault(e => e.Number == l.DestinationMap)?.Name ?? "?";
                    string where = l.Resolved ? $"({l.Arrival.PointX:F1}, {l.Arrival.PointRow:F1})" : $"link {l.DestinationLink} not found";
                    items.Add(new LinkItem
                    {
                        Link = l,
                        Text = $"({l.Zone.PointX:F1}, {l.Zone.PointRow:F1})  ->  map {l.DestinationMap} {dest}  {where}" +
                               (l.DestinationMap == m.Number ? "  [same map]" : ""),
                    });
                }
                foreach (var o in objects.All) o.IsLinkZone = o.Kind == ObjectFileKind.Nonfixed && zones.Contains(o.Source);
                View.RefreshObjects();
            }
            LinksList.ItemsSource = items;
            LinksHeader.Text = $"Map links ({items.Count}, {items.Count(i => i.Link.Resolved)} resolved)";
        }

        void OnLinkSelected(object sender, SelectionChangedEventArgs e)
        {
            if (LinksList.SelectedItem is not LinkItem li) return;
            LinkMap.Text = li.Link.DestinationMap.ToString();
            LinkNumber.Text = li.Link.DestinationLink.ToString();
            View.LookAt(li.Link.Zone.PointX, li.Link.Zone.PointRow, 30);
            View.SelectObject(View.Objects?.All.FirstOrDefault(o => o.Source.FileOffset == li.Link.Zone.FileOffset && o.Kind == ObjectFileKind.Nonfixed));
            StatusText.Text = $"Script {li.Link.TriggerSlot}: {li.Link.Ops}   destination link {li.Link.DestinationLink}, flags 0x{li.Link.Flags:X2}";
        }

        void OnLinkGo(object sender, Avalonia.Input.TappedEventArgs e)
        {
            if (LinksList.SelectedItem is not LinkItem li || !li.Link.Resolved) return;
            var a = li.Link.Arrival;
            if (li.Link.DestinationMap != current?.Number)
            {
                var target = maps.FirstOrDefault(x => x.Number == li.Link.DestinationMap);
                if (target == null) { StatusText.Text = $"Map {li.Link.DestinationMap} has no terrain to show."; return; }
                lookAfterLoad = (a.PointX, a.PointRow);
                MapBox.SelectedItem = target;      // loads it (OnMapChanged)
            }
            else View.LookAt(a.PointX, a.PointRow, 30);
            View.State.SelectedX = (int)a.PointX; View.State.SelectedRow = (int)a.PointRow;
            View.Redraw();
            StatusText.Text = $"The link from map {li.Link.SourceMap} arrives at ({a.PointX:F2}, {a.PointRow:F2}), height {a.TerrainHeight:F1}.";
        }

        // ---- what objects carry: properties, contents, books

        U9.Formats.Books.BookTexts books;
        SceneObject propOwner;          // the selected object
        MapObject propTarget;           // it, or the thing inside it whose properties are shown

        sealed class PropItem
        {
            public ObjectProperty Property;
            public string Text;
            public override string ToString() => $"{Property.Name}: {Text}";
        }

        sealed class ContentItem
        {
            public MapObject Item;
            public string Text;
            public override string ToString() => Text;
        }

        void ShowContents(SceneObject o, bool sameObject)
        {
            if (!sameObject) { insideOf = null; squarePicked = null; }
            if (!sameObject || propTarget == null || propTarget.Removed) propTarget = o?.Source;
            propOwner = o;
            PropOwnerButton.IsVisible = o != null && propTarget != o.Source;
            PropEdit.IsVisible = false;
            PropHelpText.Text = "";
            if (o != null && editor != null && propTarget != o.Source && !Same(propTarget, o.Source) && !StillInside(o.Source, propTarget)) propTarget = o.Source;
            ShowLinkAndZone(o);
            ShowTypeAndAddRow(o);
            if (o == null || editor == null || o.Kind != ObjectFileKind.Nonfixed)
            {
                PropHeader.Text = o == null ? "Select a nonfixed object to see its properties and what is inside it." : "Fixed objects (scenery) have no properties.";
                PropList.ItemsSource = null;
                HideInside();
                BookPanel.IsVisible = false;
                return;
            }
            var props = editor.PropertiesOf(propTarget);
            string name = propTarget == o.Source ? (o.Called ?? $"type {o.Source.Type}") : (typeNames?[propTarget.Type] ?? $"type {propTarget.Type}");
            PropHeader.Text = props.Count == 0 ? $"{name}: no properties." : $"{name}{(propTarget == o.Source ? "" : $" (inside {o.Name ?? "the object"})")}: {(props.Count == 1 ? "1 property" : props.Count + " properties")}. Pick one to change it.";
            if (AllOf(propTarget) is { } every) PropHeader.Text += $" Changes go to all {every.Count(x => x.Kind == ObjectFileKind.Nonfixed)} nonfixed objects selected.";
            PropList.ItemsSource = props.Where(p => p.Id != PropertyNames.Contents).Select(p => new PropItem { Property = p, Text = PropertyInWords(p) }).ToList();
            ShowInside(o);
            var book = props.FirstOrDefault(p => p.Id == PropertyNames.BookNumber);
            BookPanel.IsVisible = book != null && books != null;
            if (BookPanel.IsVisible)
            {
                var text = books.Get(book.A);
                BookHeader.Text = text != null ? $"Book {book.A}" : $"Book {book.A} (no text yet: Set text makes one)";
                BookTitle.Text = text?.Title ?? $"{book.A}: ";
                BookText.Text = text?.Text ?? "";
                bookShown = book.A;
            }
        }

        int bookShown;

        void OnBookEdited(int number)
        {
            if (editor != null) editors[editor.MapNumber] = editor;
            shopWindow?.BookChanged(number);
            if (number == bookShown && propOwner != null) ShowContents(propOwner, sameObject: true);
            UpdateTitle();
        }

        void OnPropSelected(object sender, SelectionChangedEventArgs e)
        {
            if (PropList.SelectedItem is not PropItem pi) { if (PropAddId.SelectedItem == null) PropEdit.IsVisible = false; return; }
            PropAddId.SelectedItem = null;
            ShowProperty(pi.Property.Id, pi.Property.Value(), isNew: false);
        }

        void OnPropSet(object sender, RoutedEventArgs e)
        {
            if (PropList.SelectedItem is not PropItem pi || propOwner == null || propTarget == null) return;
            if (PropFields.Read(out string why) is not uint value) { StatusText.Text = "Not done: " + why; return; }
            int a = (int)(value & 0xFFFF), b = (int)(value >> 16);
            var owner = propOwner;
            var target = propTarget;
            Edit(() =>
            {
                int n = 1;
                if (AllOf(target) is { } all) n = editor.PutProperty(all, pi.Property.Id, a, b); else editor.SetProperty(owner, target, pi.Property, a, b);
                StatusText.Text = $"{pi.Property.Name} set to {a}, {b}{(n > 1 ? $" for {n} objects" : "")}. Ctrl+Z undoes it.";
            });
            ShowContents(owner, sameObject: true);
        }

        void OnContentSelected(object sender, SelectionChangedEventArgs e)
        {
            if (ContentsList.SelectedItem is not ContentItem ci || propOwner == null) return;
            propTarget = ci.Item;
            ShowContents(propOwner, sameObject: true);
        }

        void OnPropOwner(object sender, RoutedEventArgs e)
        {
            propTarget = insideOf = propOwner?.Source;
            ShowContents(propOwner, sameObject: true);
        }

        void OnBookSet(object sender, RoutedEventArgs e)
        {
            if (editor == null || books == null || bookShown <= 0) return;
            int n = bookShown;
            editors[editor.MapNumber] = editor;
            Edit(() =>
            {
                string text = (BookText.Text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                var odd = ((BookTitle.Text ?? "") + text).Where(c => c > 0xFF).Distinct().ToArray();
                if (odd.Length > 0) throw new InvalidOperationException($"The game's books cannot hold {string.Join(" ", odd)}. They take only Latin-1 characters, so use plain quotes and hyphens.");
                editor.SetBook(n, BookTitle.Text ?? "", text);
                StatusText.Text = $"Changed the text of book {n}. Ctrl+S writes it, Ctrl+Z undoes it.";
            });
            UpdateTitle();
        }

        // ---- finding objects, going places, bookmarks

        ObjectSearch search;

        void OnFindKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OnFind(null, null); e.Handled = true; }
        }

        void OnFind(object sender, RoutedEventArgs e)
        {
            if (editor == null || game == null) return;
            var q = ObjectQuery.Parse(FindText.Text);
            if (q.Error != null) { FindResults.ItemsSource = null; FindHeader.Text = q.Error; return; }
            if (FindWhere.SelectedIndex == Near) { ListNear(q); return; }
            if (q.IsEmpty) { FindResults.ItemsSource = null; FindHeader.Text = "Type a name or a type number, or pick a term from the By menu, then press Enter."; return; }
            List<FoundObject> found;
            if (FindWhere.SelectedIndex == AllMaps)
            {
                found = Searcher.AllMaps(q, maps, n => OpenFiles(n));
                // the open map's results know their scene objects, so they can be selected
                var here = ObjectSearch.InMap(editor.Objects, q, Lookup);
                found = found.Where(f => f.Map != editor.MapNumber).ToList();
                found.InsertRange(0, here.Select(o => Found(o)));
            }
            else found = ObjectSearch.InMap(editor.Objects, q, Lookup).Select(o => Found(o)).ToList();
            FindResults.ItemsSource = found;
            int hereCount = found.Count(f => f.Object != null);
            FindHeader.Text = found.Count == 0 ? "Nothing found." :
                $"{found.Count} found{(found.Count >= 2000 ? " (the first 2000)" : "")}, {hereCount} on this map. Double-click one to go there.";
        }

        FoundObject Found(SceneObject o, float? distance = null) => new FoundObject
        {
            Distance = distance, Map = editor.MapNumber, Kind = o.Kind, Type = o.Source.Type, Name = o.Name, Object = o,
            X = o.Source.MapX / MapSpace.ObjectUnitsPerPoint, Row = o.Source.MapY / MapSpace.ObjectUnitsPerPoint, Z = o.Source.Z,
        };

        void OnFindGo(object sender, Avalonia.Input.TappedEventArgs e)
        {
            if (FindResults.SelectedItem is not FoundObject f) return;
            if (f.Object != null && f.Map == editor?.MapNumber)
            {
                // the map may have been read anew since the search: then it is another object, in the same place
                var o = editor.Objects.Of(f.Object.Source) == f.Object && !f.Object.Source.Removed ? f.Object
                      : editor.Objects.All.FirstOrDefault(x => !x.Source.Removed && x.Kind == f.Kind && x.Source.Type == f.Type && x.Source.Z == f.Z && x.Source.MapX / MapSpace.ObjectUnitsPerPoint == f.X && x.Source.MapY / MapSpace.ObjectUnitsPerPoint == f.Row);
                if (o != null) f = Found(o, f.Distance);          // where it is now
                View.LookAt(f.X, f.Row, Math.Min(View.Camera.Distance, 30));
                View.SelectObject(o);
                if (o == null) { StatusText.Text = "It is not there any more."; return; }
                StatusText.Text = $"{TypeCatalog.Called(f.Type, f.Name) ?? "type " + f.Type} at ({f.X:0.##}, {f.Row:0.##}) z {f.Z}, selected.";
                return;
            }
            GoTo(f.Map, f.X, f.Row, null);
            StatusText.Text = $"{TypeCatalog.Called(f.Type, f.Name) ?? "type " + f.Type} on map {f.Map} at ({f.X:0.##}, {f.Row:0.##}) z {f.Z}.";
        }

        void OnSelectFound(object sender, RoutedEventArgs e)
        {
            if (FindResults.ItemsSource is not List<FoundObject> found) return;
            var here = found.Where(f => f.Object != null && f.Map == editor?.MapNumber && editor.Objects.Of(f.Object.Source) == f.Object && !f.Object.Source.Removed).Select(f => f.Object).ToList();
            if (here.Count == 0) { StatusText.Text = "None of the results is on this map."; return; }
            View.SetSelection(here, here[^1]);
            StatusText.Text = $"Selected {here.Count} object{(here.Count == 1 ? "" : "s")}.";
        }

        /// <summary>Looks at a point of a map, opening it first if needed; with a bookmark's camera when given.</summary>
        void GoTo(int map, float x, float row, Bookmark camera)
        {
            void Look()
            {
                View.LookAt(x, row, camera?.Distance ?? 30);
                if (camera != null) { View.Camera.Pitch = camera.Pitch; View.Camera.Yaw = camera.Yaw; View.Redraw(); }
                View.State.SelectedX = (int)x; View.State.SelectedRow = (int)row;
                View.Redraw();
            }
            if (map != current?.Number)
            {
                var target = maps?.FirstOrDefault(m => m.Number == map);
                if (target == null) { StatusText.Text = $"Map {map} has no terrain to show."; return; }
                lookAfterLoad = (x, row);
                MapBox.SelectedItem = target;      // loads it (OnMapChanged), then looks
                if (current?.Number == map && camera != null) Look();
            }
            else Look();
        }

        void OnGotoKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OnGoto(null, null); e.Handled = true; }
        }

        void OnGoto(object sender, RoutedEventArgs e)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var parts = (GotoText.Text ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            var v = parts.Select(p => float.TryParse(p, System.Globalization.NumberStyles.Float, ci, out float f) ? f : float.NaN).ToArray();
            if ((v.Length != 2 && v.Length != 3) || v.Any(float.IsNaN)) { StatusText.Text = "Go to: x, y (points), or map, x, y."; return; }
            int map = v.Length == 3 ? (int)v[0] : current?.Number ?? 9;
            float x = v[^2], row = v[^1];
            GoTo(map, x, row, null);
            StatusText.Text = $"Looking at ({x:0.##}, {row:0.##}) on map {map}.";
        }

        void ShowBookmarks()
        {
            settings.Bookmarks ??= Settings.StartingBookmarks();
            foreach (var b in settings.Bookmarks) b.MapName ??= maps?.FirstOrDefault(m => m.Number == b.Map)?.Name;
            BookmarkList.ItemsSource = null;
            BookmarkList.ItemsSource = settings.Bookmarks.ToList();
        }

        void OnBookmarkGo(object sender, Avalonia.Input.TappedEventArgs e)
        {
            if (BookmarkList.SelectedItem is not Bookmark b) return;
            GoTo(b.Map, b.X, b.Row, b);
            StatusText.Text = $"Bookmark: {b.Name}.";
        }

        void OnBookmarkKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OnBookmarkAdd(null, null); e.Handled = true; }
        }

        void OnBookmarkAdd(object sender, RoutedEventArgs e)
        {
            if (current == null || View.Space == null) return;
            var t = View.Camera.Target;
            string name = string.IsNullOrWhiteSpace(BookmarkName.Text) ? $"{current.Name} {t.X:0}, {View.Space.Row(t.Z):0}" : BookmarkName.Text.Trim();
            settings.Bookmarks ??= Settings.StartingBookmarks();
            settings.Bookmarks.Add(new Bookmark
            {
                Name = name, Map = current.Number, MapName = current.Name, X = t.X, Row = View.Space.Row(t.Z),
                Distance = View.Camera.Distance, Pitch = View.Camera.Pitch, Yaw = View.Camera.Yaw,
            });
            settings.Save();
            BookmarkName.Text = "";
            ShowBookmarks();
            StatusText.Text = $"Bookmarked \"{name}\".";
        }

        void OnBookmarkDelete(object sender, RoutedEventArgs e)
        {
            if (BookmarkList.SelectedItem is not Bookmark b || settings.Bookmarks == null) return;
            settings.Bookmarks.Remove(b);
            settings.Save();
            ShowBookmarks();
            StatusText.Text = $"Bookmark \"{b.Name}\" deleted.";
        }

        // ---- placing new objects

        void RefreshTypeList()
        {
            var here = new Dictionary<int, int>();
            if (editor != null)
                foreach (var o in editor.Objects.All)
                    if (!o.Source.Removed) here[o.Source.Type] = here.TryGetValue(o.Source.Type, out int n) ? n + 1 : 1;
            foreach (var t in allTypes) t.Here = here.TryGetValue(t.Type, out int n) ? n : 0;
            OnPlaceSearch(null, null);
        }

        void OnPlaceSearch(object sender, TextChangedEventArgs e)
        {
            // what the map already has first: those place with the flags the game gave them
            var keep = PlaceList.SelectedItem;
            PlaceList.ItemsSource = TypeItem.Filter(allTypes.Where(t => MapEditor.WhyOneBody(characters, t.Type) == null), PlaceSearch.Text, ModelPictures.KindAt(PlaceCategory.SelectedIndex));
            PlaceList.SelectedItem = keep;
        }

        void OnPlaceCategory(object sender, SelectionChangedEventArgs e) => OnPlaceSearch(null, null);

        void OnPlace(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            if (PlaceList.SelectedItem is not TypeItem t) { StatusText.Text = "Pick a type in the list first."; return; }
            View.Placing = true;
            StatusText.Text = $"Click in the view to place {t.Called ?? "type " + t.Type}. Esc cancels.";
            View.Focus();
        }

        // ---- the theme (Look.axaml holds both schemes)

        void ApplyTheme(string name, bool remember = true)
        {
            bool dark = string.Equals(name, "Dark", StringComparison.OrdinalIgnoreCase);
            if (Application.Current != null) Application.Current.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            ThemeLightItem.IsChecked = !dark;
            ThemeDarkItem.IsChecked = dark;
            if (remember) settings.Theme = dark ? "Dark" : "Light";      // --theme is for one run
        }

        void OnThemeLight(object sender, RoutedEventArgs e) { ApplyTheme("Light"); settings.Save(); }
        void OnThemeDark(object sender, RoutedEventArgs e) { ApplyTheme("Dark"); settings.Save(); }

        // ---- the view's modes (the tool bar left of it) and cameras

        void OnModeButton(object sender, RoutedEventArgs e)
        {
            if (sender is Control c && Enum.TryParse<ViewMode>(c.Tag as string, out var m)) SetMode(m);
            ShowMode();
            View.Focus();
        }

        void SetMode(ViewMode m)
        {
            if (m == ViewMode.Terrain)
            {
                StopMeasuring();
                StopFitting();
                if (View.Brush == null) { BrushToggle.IsChecked = true; OnBrushToggle(null, null); }
                return;
            }
            if (View.Brush != null) { BrushToggle.IsChecked = false; OnBrushToggle(null, null); }
            StopMeasuring();
            StopFitting();
            View.Mode = m;
            StatusText.Text = m switch
            {
                ViewMode.Select => "Select: click to select, Ctrl+drag to select a box. Other drags only move the camera.",
                ViewMode.Move => "Move: drag the selection to move it, or one of its arrows to move it along that line only (Shift: steps of 1/8 point).",
                ViewMode.Rotate => "Rotate: drag a ring to turn the selection about that line (Shift: steps of 15°), or sideways on the selection to turn it about the upright.",
                ViewMode.Place => PlaceList.SelectedItem is TypeItem t ? $"Place: click in the view to place {t.Called ?? "type " + t.Type}; again for another. Esc stops." : "Place: pick a type in the section Place, then click in the view.",
                _ => StatusText.Text,
            };
            if (m == ViewMode.Place && !KitSection.IsOpen) ShowSection(PlaceSection);
        }

        void ShowMode()
        {
            var m = View.Mode;
            ModeSelect.IsChecked = m == ViewMode.Select;
            ModeMove.IsChecked = m == ViewMode.Move;
            ModeRotate.IsChecked = m == ViewMode.Rotate;
            ModePlace.IsChecked = m == ViewMode.Place;
            ModeTerrain.IsChecked = m == ViewMode.Terrain;
        }

        void OnCameraOrbit(object sender, RoutedEventArgs e) { View.SetFlying(false); ShowCamera(); View.Focus(); }
        void OnCameraFly(object sender, RoutedEventArgs e)
        {
            if (TopDownItem.IsChecked) { TopDownItem.IsChecked = false; OnToggleTopDown(null, null); }
            View.SetFlying(true);
            ShowCamera();
            View.Focus();
        }
        void OnToggleFly(object sender, RoutedEventArgs e) { if (View.Flying) OnCameraOrbit(sender, e); else OnCameraFly(sender, e); }

        void ShowCamera()
        {
            CamOrbit.IsChecked = !View.Flying;
            CamFly.IsChecked = FlyItem.IsChecked = View.Flying;
            StatusText.Text = View.Flying ? "Fly camera: drag to look round, W/A/S/D fly where you look, R/F go up and down, + and - change the speed. V goes back to the orbit camera."
                                          : "Orbit camera: a drag turns round the point looked at, the wheel zooms.";
        }

        void OnObjectsTurned(IReadOnlyList<SceneObject> list, float degrees)
        {
            if (degrees == 0) { View.RefreshEdited(list, false); return; }
            Edit(() =>
            {
                if (list.Count > 1) editor.MoveRigid(list, default, About(Gizmo.Axes[2], degrees), MapEditor.TurningPoint(list));
                else editor.Rotate(list[0], MapEditor.Turned(list[0].Source.Rotation, degrees));
                StatusText.Text = $"Turned {(list.Count > 1 ? list.Count + " objects" : list[0].Called ?? "type " + list[0].Source.Type)} {degrees:0}°. Ctrl+Z undoes it.";
            });
        }

        void OnPlaceAt(Avalonia.Point where)
        {
            if (editor == null || PlaceList.SelectedItem is not TypeItem t) return;
            bool level = PlaceHeight.SelectedIndex == 2;
            if (level && PlaceZ.Value == null) { StatusText.Text = "Not done: type the height Z for new objects, in object units (128 to a point)."; return; }
            if (View.PlacePointAt(where, PlaceHeight.SelectedIndex == 1, level ? (float)PlaceZ.Value : null) is not { } at) { StatusText.Text = level ? "Not done: from here the view does not reach that height there." : "Not done: there is nothing to put it on."; return; }
            var kind = PlaceKind.SelectedIndex switch { 1 => ObjectFileKind.Fixed, 2 => ObjectFileKind.Nonfixed, _ => editor.KindFor(t.Type) };
            int mx = (int)Math.Round(at.MapX), my = (int)Math.Round(at.MapY);
            SceneObject placed = null;
            bool wall = PlaceOnWall(where, t, kind, out placed);
            if (!wall) Edit(() => placed = editor.Place(kind, t.Type, mx, my, (int)Math.Round(at.Z)));
            if (placed == null) return;
            View.SelectObject(placed);
            RefreshTypeList();
            UsedType(t.Type);
            StatusText.Text = $"Placed {t.Called ?? "type " + t.Type} ({(kind == ObjectFileKind.Fixed ? "fixed" : "nonfixed")}) at ({placed.Source.MapX / 128.0:F2}, {placed.Source.MapY / 128.0:F2}) z {placed.Source.Z}{(wall ? ", its back to the wall" : "")}. Ctrl+Z undoes it.";
        }

        // ---- editing map links

        bool LinkFields(out int map, out int link)
        {
            link = 0;
            bool ok = int.TryParse(LinkMap.Text, out map) & int.TryParse(LinkNumber.Text, out link);
            if (!ok || map < 0 || map > 255 || link < 0 || link > 0xFFFF)
            {
                StatusText.Text = "Not done: To map is 1-255, Link 0-65535.";
                return false;
            }
            int to = map;
            if (map == 0 || !maps.Any(m => m.Number == to))
            {
                StatusText.Text = map == 0 ? "Not done: in a script map 0 means the map the Avatar is on, so no link can lead to it." : $"Not done: there is no map {map}, and the game crashes on a way to it.";
                return false;
            }
            return true;
        }

        bool SelectedPoint(out int mx, out int my)
        {
            mx = my = 0;
            if (View.State.SelectedX < 0) { StatusText.Text = "Click a ground point first (the yellow square marks it)."; return false; }
            mx = View.State.SelectedX * 128 + 64;
            my = View.State.SelectedRow * 128 + 64;
            return true;
        }

        void AfterLinkEdit(SceneObject select)
        {
            if (current != null) ShowLinks(current, View.Objects);
            if (select != null) View.SelectObject(select);
        }

        void OnLinkFieldsKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.Source is TextBox) { OnRetarget(null, null); e.Handled = true; }
        }

        void OnRetarget(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            if (LinksList.SelectedItem is not LinkItem li) { StatusText.Text = "Select a link in the list first."; return; }
            if (!LinkFields(out int map, out int link)) return;
            var zone = View.Objects?.Of(li.Link.Zone);
            bool offset = (li.Link.Flags & MapLink.KeepOffset) != 0;
            Edit(() =>
            {
                editor.RetargetLink(li.Link, map, link);
                StatusText.Text = $"The link now goes to map {map}, link {link}, by a script of its own, which does the rest as before." + (offset ? " It leads to the arrival itself, no longer beside it." : "") + " Ctrl+Z undoes it.";
            });
            AfterLinkEdit(zone);
        }

        void OnFreeLink(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(LinkMap.Text, out int map)) { StatusText.Text = "Type the destination map first."; return; }
            var nf = editors.TryGetValue(map, out var ed) ? ed.Nonfixed : current?.Number == map ? editor?.Nonfixed : LoadObjectFile("runtime", "nonfixed", map, ObjectFileKind.Nonfixed);
            LinkNumber.Text = MapEditor.FreeLinkIn(nf).ToString();
            StatusText.Text = $"Link {LinkNumber.Text} is free on map {map}. Put an arrival with it there (New arrival at point).";
        }

        void OnNewLink(object sender, RoutedEventArgs e)
        {
            if (editor == null || mapLinks == null) return;
            if (!LinkFields(out int map, out int link) || !SelectedPoint(out int mx, out int my)) return;
            // the zone's size and kind come from a zone already in this map (the selected link's if any), else one of
            // Britannia in the usual size
            var template = (LinksList.SelectedItem as LinkItem)?.Link.Zone
                           ?? mapLinks.From(current.Number).Select(l => l.Zone).FirstOrDefault()
                           ?? mapLinks.From(9).Select(l => l.Zone).FirstOrDefault(z => z.Map.CanLeaveChunk(z));
            if (template == null) { StatusText.Text = "Not done: There is no map link zone to copy."; return; }
            var seg = template.Map.Data.AsSpan(template.Map.DataStart + template.PropertyOffset, 16).ToArray();
            if (template.Map != editor.Nonfixed && template.Map.PropertiesOf(template).Any(p => p.Id == PropertySegment.TriggerArea)) seg = MapEditor.WithUsualZone(seg);
            SceneObject zone = null;
            Edit(() => zone = editor.NewLink(template.Raw, seg, mx, my, editor.GroundZ(mx, my), map, link));
            if (zone == null) return;
            AfterLinkEdit(zone);
            StatusText.Text = $"New map link at ({mx / 128.0:F1}, {my / 128.0:F1}) to map {map}, link {link}. It needs an arrival with link {link} there.";
        }

        void OnNewArrival(object sender, RoutedEventArgs e)
        {
            if (editor == null) return;
            if (!int.TryParse(LinkNumber.Text, out int link)) { StatusText.Text = "Type the link number first."; return; }
            if (link < 1 || link > 0xFFFF) { StatusText.Text = "A link number is 1 to 65535."; return; }
            if (!SelectedPoint(out int mx, out int my)) return;
            SceneObject arrival = null;
            Edit(() => arrival = editor.NewArrival(link, mx, my, editor.GroundZ(mx, my)));
            if (arrival == null) return;
            AfterLinkEdit(arrival);
            StatusText.Text = $"New arrival (link {link}) at ({mx / 128.0:F1}, {my / 128.0:F1}). Links to this map with link {link} arrive here.";
        }


        string Describe(TerrainHit h, string prefix)
        {
            if (!h.Hit || terrain == null) return "";
            var p = View.Raster[h.X, h.Row];
            int tile = h.X / 16 + h.Row / 16 * terrain.TilesX;
            return $"{prefix}point ({h.X}, {h.Row})  height {p.Height}{SlopeOf(h)}  texture {p.Texture}{StepsOn(p.Texture)}  frame {p.Frame}" +
                   $"{(p.Hole ? "  hole" : "")}  turn {p.Rotation}{(p.Bit15 ? "  bit15" : "")}" +
                   $"   tile {h.X / 16},{h.Row / 16}  chunk {terrain.TileChunks[tile]}   raw 0x{p.Raw:X8}{(DeepSea.At(current?.Number ?? 0, terrain.WaterLevel, p.Height) is string deep ? "   " + deep : "")}";
        }

        void ShowBox(Avalonia.Rect? r)
        {
            if (r is not { } b) { SelectBox.IsVisible = false; return; }
            Avalonia.Controls.Canvas.SetLeft(SelectBox, b.X);
            Avalonia.Controls.Canvas.SetTop(SelectBox, b.Y);
            SelectBox.Width = b.Width;
            SelectBox.Height = b.Height;
            SelectBox.IsVisible = true;
        }

        bool drewOnce;

        /// <summary>Says over the empty view why it is empty. A frame that comes later takes it away.</summary>
        void SayIfNoView()
        {
            if (drewOnce) return;
            NoView.Text = "The 3D view could not start" + (View.GlError is string why ? $": {why}" : ".") +
                          "\n\nIt needs OpenGL 3.3, which a virtual machine, a remote desktop or an old graphics driver may not give. On Linux without a graphics card, start the editor with U9EDITOR_SOFTWARE_GL=1. The map can still be edited, but not seen.";
            NoView.IsVisible = true;
        }

        void OnFrameDrawn()
        {
            if (!drewOnce) { drewOnce = true; NoView.IsVisible = false; }
            GlText.Text = (View.GlError != null ? "GL error: " + View.GlError + "   " : "") + $"{View.LastFrameMs:F1} ms";
            ToolTip.SetTip(GlText, View.GlInfo);
            if (Program.ScriptsAtStart >= 0 && terrain != null && !scriptsAtStartDone) { scriptsAtStartDone = true; ScriptsAtStart(); }
            if (Program.CombatAtStart != null && game != null && !combatAtStartDone) { combatAtStartDone = true; CombatAtStart(); }
            if (Program.DialogueAtStart && game != null && !dialogueAtStartDone) { dialogueAtStartDone = true; DialogueAtStart(); }
            if (Program.WindowShotPath != null && !screenshotTaken && terrain != null)
            {
                screenshotTaken = true;
                View.TakePicture((w, h, px) => Dispatcher.UIThread.Post(() => { SaveWindowShot(Program.WindowShotPath, w, h, px); closeAnyway = true; Close(); }, DispatcherPriority.Background));
            }
            if (Program.ScreenshotPath != null && !screenshotTaken && terrain != null)
            {
                screenshotTaken = true;
                // one more frame, so the map uploaded in this one is surely drawn
                View.TakePicture((w, h, px) =>
                {
                    SavePng(Program.ScreenshotPath, w, h, px);
                    closeAnyway = true;
                    Close();
                });
            }
        }

        void OnManual(object sender, RoutedEventArgs e) => ManualWindow.ShowAt(this);

        /// <summary>The manual's section about the section the keyboard is in; null elsewhere.</summary>
        string ManualSection(object source) =>
            SectionOf(source) is { } s ? ManualWindow.Sections.GetValueOrDefault(s.Title) : null;

        void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            lastModifiers = e.KeyModifiers;
            // saving works from anywhere, a panel field included; other keys belong to the field while typing
            if (e.Key == Key.S && (e.KeyModifiers & KeyModifiers.Control) != 0) { OnSave(null, null); e.Handled = true; return; }
            if (e.Key == Key.F1) { ManualWindow.ShowAt(this, ManualSection(e.Source)); e.Handled = true; return; }
            // fields and lists keep their own keys (End, Delete, Page Up...); the edit and camera keys belong to the view
            if (e.Source is TextBox) return;
            if (MainMenu.IsOpen || MapView.MenuLetter(e)) return;         // an open menu's arrows and letters
            // undo and redo work in lists too, which have no use for those keys
            bool undoKey = (e.KeyModifiers & KeyModifiers.Control) != 0 && (e.Key == Key.Z || e.Key == Key.Y);
            // so do the tool keys and the function keys (a drop-down list is searched by typing, digits included)
            bool windowKey = (e.KeyModifiers & KeyModifiers.Control) != 0 && (e.Key is Key.T or Key.B or Key.G or Key.N);
            bool toolKey = e.KeyModifiers == KeyModifiers.None && (e.Key is >= Key.D1 and <= Key.D5 || e.Key is Key.F3 or Key.F5 or Key.F8 or Key.F9) && e.Source is not ComboBox;
            if (!undoKey && !toolKey && !windowKey && (e.Source is ComboBox || e.Source is ListBox || e.Source is ListBoxItem)) return;
            if (EditKey(e)) { e.Handled = true; return; }
            if (e.Key == Key.Tab) { TopDownItem.IsChecked = !TopDownItem.IsChecked; OnToggleTopDown(null, null); e.Handled = true; return; }
            View.CameraKey(e);
        }

        bool EditKey(KeyEventArgs e)
        {
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (ctrl)
            {
                switch (e.Key)
                {
                    case Key.Z: if (shift) OnRedo(null, null); else OnUndo(null, null); return true;
                    case Key.Y: OnRedo(null, null); return true;
                    case Key.S: OnSave(null, null); return true;
                    case Key.D: if (shift) OnRepeat(null, null); else OnDuplicate(null, null); return true;
                    case Key.X: OnCut(null, null); return true;
                    case Key.C: OnPrefabCopy(null, null); return true;
                    case Key.V: if (shift) OnPasteInPlace(null, null); else OnPrefabPaste(null, null); return true;
                    case Key.T: OpenScriptEditor(); return true;
                    case Key.B: OpenCombat(); return true;
                    case Key.G: if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) _ = OpenConversations(); else OpenDialogue(); return true;
                    case Key.N: OpenSchedules(); return true;
                    case Key.H: OnShowAll(null, null); return true;
                    case Key.R: OnReplaceType(null, null); return true;
                }
                return false;
            }
            if (FitKey(e.Key)) return true;
            if (MeasureKey(e.Key)) return true;
            if (HighwayKey(e.Key)) return true;
            if (EndKey(e.Key)) return true;
            if (KitKey(e.Key)) return true;
            if (ScatterKey(e.Key)) return true;
            switch (e.Key)
            {
                case Key.B:
                    BrushToggle.IsChecked = BrushToggle.IsChecked != true;
                    OnBrushToggle(null, null);
                    return true;
                case Key.I: SetEyedropper(!View.Eyedropper); return true;
                case Key.Escape:
                    if (placePicked >= 0) { placePicked = -1; StatusText.Text = "No place picked."; return true; }
                    if (pickingKeyPlace) { pickingKeyPlace = false; StatusText.Text = "No place picked."; keysWindow?.Refresh(); return true; }
                    if (View.Paste != null) StopPasting();
                    else if (View.Eyedropper) { SetEyedropper(false); StatusText.Text = "Eyedropper put away."; }
                    else if (View.Brush != null) { BrushToggle.IsChecked = false; OnBrushToggle(null, null); }
                    else if (View.Placing) { View.Placing = false; StatusText.Text = "Placing stopped."; }
                    else if (View.IsDraggingObject) { View.CancelDrag(); StatusText.Text = "Put back."; }
                    else View.SelectObject(null);
                    return true;
                case Key.D1: SetMode(ViewMode.Select); return true;
                case Key.D2: SetMode(ViewMode.Move); return true;
                case Key.D3: SetMode(ViewMode.Rotate); return true;
                case Key.D4: SetMode(ViewMode.Place); return true;
                case Key.D5: SetMode(ViewMode.Terrain); return true;
                case Key.V: View.SetFlying(!View.Flying); return true;
                case Key.G: if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) OnUngroup(null, null); else OnGroup(null, null); return true;
                case Key.F5: PlayAtMouse(); return true;
                case Key.F8: OnCheckProblems(null, null); return true;
                case Key.F9: OnWhatChanged(null, null); return true;
                case Key.M: OnMeasure(null, null); return true;
                case Key.T: OnFit(null, null); return true;
                case Key.H: if (shift) OnHideOthers(null, null); else OnHide(null, null); return true;
                case Key.L: if (shift) OnUnlockAll(null, null); else OnLock(null, null); return true;
                case Key.C: ToggleCut(); return true;
                case Key.J: OnToggleAfter(null, null); return true;
                case Key.K: OnToggleLinks(null, null); return true;
                case Key.F3: OnOpenViewer(null, null); return true;
                case Key.Delete: OnDelete(null, null); return true;
                case Key.End: OnDropToGround(null, null); return true;
                case Key.OemOpenBrackets when View.Paste != null: TurnPaste(+1); return true;
                case Key.OemCloseBrackets when View.Paste != null: TurnPaste(-1); return true;
                case Key.OemOpenBrackets when View.Brush != null: BrushRadius.Value = Math.Max(BrushRadius.Minimum, BrushRadius.Value / 1.25); return true;
                case Key.OemCloseBrackets when View.Brush != null: BrushRadius.Value = Math.Min(BrushRadius.Maximum, BrushRadius.Value * 1.25); return true;
                case Key.OemOpenBrackets: OnTurnLeft(null, null); return true;
                case Key.OemCloseBrackets: OnTurnRight(null, null); return true;
                case Key.PageUp: OnRaise(null, null); return true;
                case Key.PageDown: OnLower(null, null); return true;
            }
            return false;
        }

        // ---- terrain

        // objects drawn on the moving ground during a stroke, put back to their records when it ends
        readonly HashSet<SceneObject> followPreviewed = new HashSet<SceneObject>();

        void OnTerrainEdited(int x, int row, int w, int h)
        {
            EndSceneForEdit();
            View.InvalidatePoints(x, row, w, h);
            if (editor == null || !editor.InStroke) return;
            var now = new HashSet<SceneObject>();
            foreach (var (o, z) in editor.FollowPreview())
            {
                View.Preview(o, o.Source.MapX, o.Source.MapY, z, o.Source.Rotation);
                now.Add(o);
            }
            var back = followPreviewed.Where(o => !now.Contains(o)).ToList();
            if (back.Count > 0) View.RefreshEdited(back, false);
            followPreviewed.Clear();
            followPreviewed.UnionWith(now);
        }

        void OnWaterEdited(int stored)
        {
            View.SetWater(MapSpace.WorldY(0) + stored / 4f / MapSpace.HeightUnitsPerPoint);
            WaterHeight.Text = (stored / 4f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            ShowMapInfo();
            editors[editor.MapNumber] = editor;
            UpdateTitle();
        }

        void OnSetWater(object sender, RoutedEventArgs e)
        {
            if (editor?.Terrain == null) return;
            if (!float.TryParse(WaterHeight.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) || h < -1000 || h > 5000)
            {
                StatusText.Text = "Not done: Give the water height as a number, such as Britannia's 506.";
                return;
            }
            editor.SetWaterHeight(h);
            StatusText.Text = $"Water height set to {h:0.##}. Ctrl+Z undoes it.";
            View.Focus();       // so Ctrl+Z reaches the editor, not the field
        }

        void OnWaterMenu(object sender, RoutedEventArgs e) { ShowSection(TerrainSection); WaterHeight.Focus(); WaterHeight.SelectAll(); }

        void OnWaterKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OnSetWater(null, null); e.Handled = true; }
        }

        void OnBrushToggle(object sender, RoutedEventArgs e)
        {
            bool on = BrushToggle.IsChecked == true;
            if (on && editor?.Terrain == null) { BrushToggle.IsChecked = false; StatusText.Text = "No map open."; return; }
            if (on) { View.SelectObject(null); ShowSection(TerrainSection); }
            View.Brush = on ? MakeBrush() : null;
            if (on) HaveBrushTextures(); else { View.Eyedropper = false; EyedropperButton.IsChecked = false; }
            if (on) View.Mode = ViewMode.Terrain;
            else if (View.Mode == ViewMode.Terrain) View.Mode = ViewMode.Select;
            StatusText.Text = on ? $"Terrain brush on ({ToolName()}): drag on the ground. B or Esc turns it off." : "Terrain brush off.";
        }

        static readonly string[] BrushToolNames = { "Raise", "Lower", "Smooth", "Flatten", "Paint texture", "Cut holes", "Fill holes", "Roughen" };
        const int FlattenTool = 3, PaintTool = 4;
        int brushTool;
        /// <summary>The brush's tool, by its place in <see cref="BrushToolNames"/>.</summary>
        int BrushTool
        {
            get => brushTool;
            set
            {
                brushTool = value;
                BrushToolName.Text = BrushToolNames[value];
                foreach (var b in BrushTools.Children.OfType<ToggleButton>()) if (b.Tag is string t) b.IsChecked = t == value.ToString();
                OnBrushChanged(null, null);
            }
        }

        // a tool's button also turns the brush on, so one click is enough to start
        void OnBrushTool(object sender, RoutedEventArgs e)
        {
            BrushTool = int.Parse((string)((Control)sender).Tag);
            TurnBrushOn();
            View.Focus();
        }

        bool TurnBrushOn()
        {
            if (View.Brush != null) { StatusText.Text = $"{ToolName()}: drag on the ground."; return true; }
            BrushToggle.IsChecked = true;
            OnBrushToggle(null, null);
            return View.Brush != null;
        }

        void OnEyedropper(object sender, RoutedEventArgs e) => SetEyedropper(EyedropperButton.IsChecked == true);

        /// <summary>The next click on the ground takes its texture (or, with Flatten, its height).</summary>
        void SetEyedropper(bool on)
        {
            if (on && BrushTool != FlattenTool) BrushTool = PaintTool;
            on = on && TurnBrushOn();
            View.Eyedropper = on;
            EyedropperButton.IsChecked = on;
            if (on) StatusText.Text = BrushTool == FlattenTool ? "Eyedropper: click the ground to take its height." : "Eyedropper: click the ground to take its texture.";
            View.Focus();
        }

        void OnBrushWheel(bool radius, double by)
        {
            if (radius) BrushRadius.Value = Math.Clamp(BrushRadius.Value * Math.Pow(1.15, by), BrushRadius.Minimum, BrushRadius.Maximum);
            else BrushStrength.Value = Math.Clamp(Math.Round(BrushStrength.Value) + by * Math.Max(1, Math.Round(BrushStrength.Value / 10)), BrushStrength.Minimum, BrushStrength.Maximum);
            StatusText.Text = $"{ToolName()}: radius {BrushRadiusText.Text}, strength {BrushStrengthText.Text}.";
        }

        string ToolName() => BrushToolNames[brushTool];

        TerrainBrush MakeBrush()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            int tool = brushTool;
            var b = new TerrainBrush
            {
                Tool = tool switch { 0 => TerrainTool.Raise, 1 => TerrainTool.Lower, 2 => TerrainTool.Smooth, 3 => TerrainTool.Flatten, 4 => TerrainTool.Paint, 7 => TerrainTool.Roughen, _ => TerrainTool.Hole },
                CutHole = tool != 6,
                Radius = (float)BrushRadius.Value,
                RandomTurn = BrushTurn.IsChecked == true,
                Blend = BrushBlend.IsChecked == true,
                ObjectsFollow = BrushFollow.IsChecked == true,
            };
            b.Strength = b.Tool is TerrainTool.Smooth or TerrainTool.Flatten ? (float)BrushStrength.Value / 100f : (float)Math.Round(BrushStrength.Value);
            if (int.TryParse(BrushFlatten.Text, System.Globalization.NumberStyles.Integer, ci, out int f)) b.FlattenTo = Math.Clamp(f, 0, U9.Formats.Terrain.TerrainPoint.MaxHeight);
            if (int.TryParse(BrushTexture.Text, System.Globalization.NumberStyles.Integer, ci, out int t)) b.Texture = Math.Clamp(t, 0, 1023);
            if (int.TryParse(BrushFrame.Text, System.Globalization.NumberStyles.Integer, ci, out int fr)) b.Frame = Math.Clamp(fr, 0, U9.Formats.Terrain.TerrainPoint.MaxFrame);
            return b;
        }

        void OnBrushChanged(object sender, RoutedEventArgs e)
        {
            if (View == null || BrushRadius == null || BrushTurn == null || BrushBlend == null || BlendInfo == null) return;      // during InitializeComponent
            if (View.Brush != null) { View.Brush = MakeBrush(); HaveBrushTextures(); }
            ShowBlendInfo();
        }

        void OnBrushSlider(object sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
        {
            if (BrushRadiusText == null || BrushStrengthText == null) return;
            BrushRadiusText.Text = BrushRadius.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            BrushStrengthText.Text = Math.Round(BrushStrength.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            OnBrushChanged(null, null);
        }

        void OnBrushFieldKey(object sender, KeyEventArgs e) => OnBrushChanged(null, null);

        void OnBrushSample(TerrainHit h)
        {
            var p = editor.Raster[h.X, h.Row];
            int round = (int)MathF.Round(editor.Raster.HeightAt(h.World.X, View.Space.Row(h.World.Z)));
            // from any tool that needs nothing of the ground, the eyedropper goes on to painting
            if (BrushTool != FlattenTool) BrushTool = PaintTool;
            if (View.Eyedropper) { View.Eyedropper = false; EyedropperButton.IsChecked = false; }
            switch (BrushTool)
            {
                case FlattenTool: BrushFlatten.Text = round.ToString(); StatusText.Text = $"Flattening to height {round}."; break;
                case PaintTool:
                    // with blending, take the ground's material (a transition quad gives the side under the click)
                    int tex = p.Texture, frame = p.Frame;
                    if (BrushBlend.IsChecked == true && editor.Transitions.IsTransition(tex))
                    {
                        float fu = h.World.X - h.X, fv = View.Space.Row(h.World.Z) - h.Row;
                        tex = editor.Transitions.CornerMaterial(p, fu < 0.5f ? 0 : 1, fv < 0.5f ? 0 : 1);
                        frame = 0;
                    }
                    BrushTexture.Text = tex.ToString(); BrushFrame.Text = frame.ToString();
                    OnBrushChanged(null, null);
                    StatusText.Text = $"Painting texture {tex}, frame {frame}.";
                    break;
            }
        }

        bool fillingPalette;

        /// <summary>The game's ground textures; null until they have been read in the background.</summary>
        GroundTextures groundTextures;

        async void FindGroundTextures(string root)
        {
            groundTextures = null;
            GroundTextures all;
            try { all = await System.Threading.Tasks.Task.Run(() => GroundTextures.OfGame(root)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is AggregateException) { return; }
            if (game?.Root != root) return;
            groundTextures = all;
            FillPalette();
        }

        // textures painted with before the map had them; they stay in the texture array
        readonly HashSet<(int Texture, int Frame)> brushTextures = new();

        /// <summary>Has the pictures ready that the brush may lay down, so what is painted shows at once.</summary>
        void HaveBrushTextures()
        {
            if (View.Brush is not { Tool: TerrainTool.Paint } b || textures == null || textureFile == null || editor?.Raster == null) return;
            var need = b.Blend ? editor.Transitions.PaintedWith(b.Texture, b.Frame) : new[] { (b.Texture, b.Frame) };
            bool more = false;
            foreach (var (t, f) in need)
                if (textures.Lookup[t * TerrainTextures.Frames + f] == 0 && !textures.Missing.Contains((t, f))) more |= brushTextures.Add((t, f));
            if (more) BuildTextures();
        }

        void BuildTextures()
        {
            textures = TerrainTextures.Build(editor.Raster, ReadBitmap, brushTextures);
            View.SetTextures(textures);
        }

        static Avalonia.Media.Imaging.WriteableBitmap GroundPicture(byte[] layer, int size, int step)
        {
            var bmp = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(size / step, size / step), new Vector(96, 96), Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Unpremul);
            using var fb = bmp.Lock();
            var row = new byte[size / step * 4];
            for (int y = 0; y < size / step; y++)
            {
                for (int x = 0; x < size / step; x++) Buffer.BlockCopy(layer, (y * step * size + x * step) * 4, row, x * 4, 4);
                System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
            }
            return bmp;
        }

        /// <summary>Pictures of the ground textures: those on this map, most used first, then the game's others.</summary>
        void FillPalette()
        {
            fillingPalette = true;
            try
            {
                var items = new List<Control>();
                if (textures != null && editor?.Raster != null)
                {
                    var tr = editor.Transitions;
                    var uses = new Dictionary<int, int>();
                    foreach (uint raw in editor.Raster.Points) { int t = (int)(raw >> 22); uses[t] = uses.GetValueOrDefault(t) + 1; }
                    void Heading(string text) => items.Add(new ListBoxItem { Content = new TextBlock { Text = text, FontSize = 11, Opacity = 0.8 }, Width = 330, IsHitTestVisible = false, Focusable = false });
                    void Add(int t, int frame, byte[] rgba, int size, string where)
                    {
                        var tip = $"texture {t} ({where})";
                        var partners = tr.Sets.Values.Where(s => s.A == t || s.B == t).Select(s => s.A == t ? s.B : s.A).Distinct().OrderBy(x => x).ToList();
                        if (partners.Count > 0) tip += $", blends into {string.Join(", ", partners)}";
                        var img = new Avalonia.Controls.Image { Source = GroundPicture(rgba, size, Math.Max(1, size / 64)), Width = 34, Height = 34, Tag = t };
                        ToolTip.SetTip(img, tip);
                        items.Add(img);
                    }
                    Heading("On this map");
                    foreach (var t in uses.Where(kv => !tr.IsTransition(kv.Key)).OrderByDescending(kv => kv.Value).Select(kv => kv.Key))
                    {
                        int frame = tr.PlainFrames.TryGetValue(t, out var fr) && fr.Length > 0 ? fr[0] : 0;
                        int layer = textures.Lookup[t * TerrainTextures.Frames + frame];
                        if (layer > 0) Add(t, frame, textures.Layers[layer - 1], TerrainTextures.LayerSize, $"{uses[t]} squares here");
                    }
                    var others = groundTextures?.All.Where(g => !uses.ContainsKey(g.Texture) && !tr.IsTransition(g.Texture)).ToList();
                    if (others == null) Heading("Reading the game's other textures…");
                    else if (others.Count > 0 && textureFile != null)
                    {
                        Heading($"The game's others ({others.Count}), most used first");
                        foreach (var g in others)
                        {
                            BitmapFrame f;
                            try { f = ReadBitmap(g.Texture) is { } rec && g.Frame < Bitmap16.FrameCount(rec) ? Bitmap16.ReadFrame(rec, g.Frame) : null; }
                            catch (InvalidDataException) { f = null; }
                            if (f != null && f.Width == f.Height) Add(g.Texture, g.Frame, f.Rgba, f.Width, g.Maps == 1 ? "on one map of the game" : $"on {g.Maps} maps of the game");
                        }
                    }
                }
                TexturePalette.ItemsSource = items;
            }
            finally { fillingPalette = false; }
        }

        void OnPaletteSelected(object sender, SelectionChangedEventArgs e)
        {
            if (fillingPalette || TexturePalette.SelectedItem is not Avalonia.Controls.Image img || img.Tag is not int t) return;
            BrushTexture.Text = t.ToString();
            BrushFrame.Text = (editor?.Transitions.PlainFrames.TryGetValue(t, out var fr) == true && fr.Length > 0 ? fr[0] : groundTextures?.All.FirstOrDefault(g => g.Texture == t).Frame ?? 0).ToString();
            BrushTool = PaintTool;
            TurnBrushOn();
            StatusText.Text = $"Painting texture {t}.";
            View.Focus();
        }

        void ShowBlendInfo()
        {
            if (editor?.Raster == null || BrushTool != PaintTool || BrushBlend.IsChecked != true) { BlendInfo.Text = ""; return; }
            int t = MakeBrush().Texture;
            var tr = editor.Transitions;
            if (tr.IsTransition(t)) { BlendInfo.Text = $"Texture {t} is a transition set ({tr.Sets[t]}): paint one of the plain textures it blends."; return; }
            var partners = tr.Sets.Values.Where(s => s.A == t || s.B == t).Select(s => s.A == t ? s.B : s.A).Distinct().OrderBy(x => x).ToList();
            BlendInfo.Text = partners.Count == 0 ? $"There are no transitions for texture {t}: its edges stay hard." :
                $"Texture {t} blends into {string.Join(", ", partners)}. Its edges against other textures stay hard.";
        }

        (int Map, int Texture) paletteFor;

        void OnStrokeEnded()
        {
            if (editor == null) return;
            if (followPreviewed.Count > 0) { View.RefreshEdited(followPreviewed.ToList(), false); followPreviewed.Clear(); }
            editors[editor.MapNumber] = editor;
            // a texture the map did not use before moves up among those on this map
            if (View.Brush is { Tool: TerrainTool.Paint } b && editor.LastStrokeChanged && paletteFor != (editor.MapNumber, b.Texture)) { paletteFor = (editor.MapNumber, b.Texture); FillPalette(); }
            StatusText.Text = editor.LastStrokeChanged ? $"Terrain: {editor.UndoDescription}. Ctrl+Z undoes it." : "Nothing changed.";
            UpdateTitle();
        }

        // ---- menu

        async void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Choose the Ultima IX folder (the one holding static/ and runtime/)",
                AllowMultiple = false,
            });
            string path = picked.FirstOrDefault()?.TryGetLocalPath();
            if (path != null) await SwitchGame(path);
        }

        /// <summary>Opens another game folder, after asking about unsaved work in this one.</summary>
        async System.Threading.Tasks.Task SwitchGame(string path)
        {
            var g = GameFolder.TryOpen(path);
            if (g == null) { StatusText.Text = $"{path} has no static/terrain.* files."; return; }
            if (!await MayLeave("opening another game folder")) return;
            LeaveGame();
            OpenGame(g, settings.LastMap);
        }

        async void OnSavePicture(object sender, RoutedEventArgs e)
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save a picture of the view",
                DefaultExtension = "png",
                SuggestedFileName = current != null ? $"map{current.Number}.png" : "view.png",
                FileTypeChoices = new[] { new FilePickerFileType("PNG picture") { Patterns = new[] { "*.png" } } },
            });
            string path = f?.TryGetLocalPath();
            if (path != null) View.TakePicture((w, h, px) =>
            {
                try { SavePng(path, w, h, px); if (px != null) StatusText.Text = "Saved " + path; }
                catch (Exception ex) when (Expected(ex)) { StatusText.Text = "The picture was not saved: " + ex.Message; }
            });
        }

        /// <summary>The whole window as a PNG: its controls rendered off screen, the 3D frame drawn where the view is.</summary>
        void SaveWindowShot(string path, int w, int h, byte[] px)
        {
            double scale = RenderScaling;
            var size = new PixelSize((int)(Bounds.Width * scale), (int)(Bounds.Height * scale));
            using var rtb = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
            rtb.Render(this);
            if (px != null)
            {
                using var frame = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
                using (var fb = frame.Lock())
                {
                    var row = new byte[w * 4];
                    for (int y = 0; y < h; y++)
                    {
                        Array.Copy(px, (h - 1 - y) * w * 4, row, 0, row.Length);
                        for (int i = 3; i < row.Length; i += 4) row[i] = 255;
                        Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
                    }
                }
                var at = View.TranslatePoint(new Point(0, 0), this) ?? new Point(0, 0);
                using var ctx = rtb.CreateDrawingContext(false);
                ctx.DrawImage(frame, new Rect(0, 0, w, h), new Rect(at, View.Bounds.Size));
            }
            rtb.Save(path);
        }

        void SavePng(string path, int w, int h, byte[] px)
        {
            if (px == null) { StatusText.Text = "Could not take the picture: " + View.GlError; return; }
            using var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
            using (var fb = bmp.Lock())
            {
                // the frame comes bottom row first, and its alpha is whatever the scene left
                var row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Array.Copy(px, (h - 1 - y) * w * 4, row, 0, row.Length);
                    for (int i = 3; i < row.Length; i += 4) row[i] = 255;
                    Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
                }
            }
#pragma warning disable CS0618 // the UW editor saves the same way; the replacement needs encoder options we do not use
            bmp.Save(path);
#pragma warning restore CS0618
        }

        // ---- models to and from Blender (glTF)

        async void OnExportModel(object sender, RoutedEventArgs e)
        {
            if (selected == null || selected.Model < 0 || models == null) { StatusText.Text = "Select an object that shows a model first."; return; }
            int model = selected.Model;
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"Export model {model} as glTF",
                DefaultExtension = "glb",
                SuggestedFileName = $"sappear{model}.glb",
                FileTypeChoices = new[] { new FilePickerFileType("Binary glTF") { Patterns = new[] { "*.glb" } } },
            });
            string path = f?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                var glb = GltfModel.Export(models.Read(model), ReadBitmap, 0,
                                           $"sappear {model} ({selected.Called ?? "type " + selected.Source.Type})");
                File.WriteAllBytes(path, glb);
                StatusText.Text = $"Model {model} exported to {path}. In Blender: File > Import > glTF. Export it with Include > Custom Properties on.";
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                StatusText.Text = "Could not export: " + ex.Message;
            }
        }

        async void OnReplaceModel(object sender, RoutedEventArgs e)
        {
            if (selected == null || selected.Model < 0 || models == null || editor == null) { StatusText.Text = "Select an object that shows a model first."; return; }
            int model = selected.Model;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Replace model {model} with a glTF file",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Binary glTF") { Patterns = new[] { "*.glb" } } },
            });
            string src = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (src == null) return;
            Edit(() =>
            {
                try
                {
                    var notes = new List<string>();
                    var built = GltfModel.Build(File.ReadAllBytes(src), models.Read(model), models.Read, notes);
                    editors[editor.MapNumber] = editor;
                    editor.ReplaceModel(model, built);
                    StatusText.Text = $"Replaced model {model} ({SappearModel.Triangles(built).Count} triangles{(SappearModel.Parts(built) > 1 ? $", {SappearModel.Parts(built)} limbs" : "")}) on every object that shows it. Ctrl+S writes sappear.flx, Ctrl+Z undoes it." + string.Concat(notes.Select(n => " " + n + "."));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) { StatusText.Text = "Could not replace the model: " + ex.Message; }
            });
            UpdateTitle();
        }

        /// <summary>A model changed (replaced, undone, redone): the map is shown again the way it is opened (its edits are kept), the camera where it was.</summary>
        void OnModelReplaced(int model)
        {
            EndSceneForEdit();
            kitThumbs.Remove(model);
            kitCache.Clear();
            EndsGameOpened();           // its open ends are others now
            RefreshEnds();
            editors[editor.MapNumber] = editor;
            if (modelScene?.Knows(model) == false) return;      // nothing shows it
            // once the edit or undo that raised this is through
            Dispatcher.UIThread.Post(() =>
            {
                if (current == null) return;
                var (target, distance, pitch, yaw) = (View.Camera.Target, View.Camera.Distance, View.Camera.Pitch, View.Camera.Yaw);
                string status = StatusText.Text;
                var was = selected?.Source;
                var m = current;
                current = null;
                LoadMap(m);
                View.Camera.Target = target; View.Camera.Distance = distance; View.Camera.Pitch = pitch; View.Camera.Yaw = yaw;
                if (was != null && !was.Removed) View.SelectObject(View.Objects?.All.FirstOrDefault(o => o.Source == was));
                View.Redraw();
                StatusText.Text = status;
            });
        }

        void OnExit(object sender, RoutedEventArgs e) => Close();

        void SetColour(ViewState.Colouring c) { View.State.Colour = c; ShowGroundLegend(); View.Redraw(); }
        void OnColourTextures(object sender, RoutedEventArgs e) => SetColour(ViewState.Colouring.Textures);
        void OnUvRotate(object sender, RoutedEventArgs e) { View.State.UvRotate = (View.State.UvRotate + 1) & 3; StatusText.Text = $"Texture quarter turns: {View.State.UvRotate}"; View.Redraw(); }
        void OnUvFlip(object sender, RoutedEventArgs e) { View.State.UvFlipV = FlipVItem.IsChecked; View.Redraw(); }
        void OnColourHeight(object sender, RoutedEventArgs e) => SetColour(ViewState.Colouring.Height);
        void OnColourTexture(object sender, RoutedEventArgs e) => SetColour(ViewState.Colouring.TextureNumber);
        void OnColourFlags(object sender, RoutedEventArgs e) => SetColour(ViewState.Colouring.Flags);
        void OnToggleTerrain(object sender, RoutedEventArgs e) { View.State.ShowTerrain = TerrainItem.IsChecked; View.Redraw(); }
        void OnToggleAsGame(object sender, RoutedEventArgs e)
        {
            View.State.AsGame = AsGameItem.IsChecked;
            StatusText.Text = AsGameItem.IsChecked ? "As the game draws it: walls and floors are seen from their front only." : "Walls and floors are shown from both sides.";
            View.Redraw();
        }

        void OnToggleUnseen(object sender, RoutedEventArgs e) { View.State.HideUnseen = UnseenItem.IsChecked; View.Redraw(); }
        void OnToggleModels(object sender, RoutedEventArgs e) { View.State.ShowModels = ModelsItem.IsChecked; View.PeopleShown = PeopleItem.IsChecked; View.Redraw(); }
        void OnToggleFixed(object sender, RoutedEventArgs e) { View.State.ShowFixed = FixedItem.IsChecked; View.Redraw(); }
        void OnToggleNonfixed(object sender, RoutedEventArgs e) { View.State.ShowNonfixed = NonfixedItem.IsChecked; View.Redraw(); }
        void OnToggleWater(object sender, RoutedEventArgs e) { View.State.ShowWater = WaterItem.IsChecked; View.Redraw(); }
        void OnToggleHoles(object sender, RoutedEventArgs e) { View.State.ShowHoles = HolesItem.IsChecked; View.Redraw(); }
        void OnToggleGrid(object sender, RoutedEventArgs e) { View.State.TileGrid = GridItem.IsChecked; View.Redraw(); }
        void OnToggleTopDown(object sender, RoutedEventArgs e) => View.SetTopDown(TopDownItem.IsChecked);
        void OnFrame(object sender, RoutedEventArgs e) => View.FrameMap();

        void OnToggleNorth(object sender, RoutedEventArgs e)
        {
            settings.NorthIsRowZero = NorthItem.IsChecked;
            if (current != null) { var m = current; current = null; LoadMap(m); }
        }
    }
}
