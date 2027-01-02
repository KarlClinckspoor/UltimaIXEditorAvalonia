using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using U9Editor.Core;
using U9Editor.Render;

namespace U9Editor.App
{
    /// <summary>What a left drag in the view does (the tool bar beside it).</summary>
    public enum ViewMode
    {
        /// <summary>Click selects, drags only move the camera: nothing is edited.</summary>
        Select,
        /// <summary>A drag on the selection moves it.</summary>
        Move,
        /// <summary>A sideways drag on the selection turns it (a group about its middle).</summary>
        Rotate,
        /// <summary>Each click on the ground places the type picked in the section Place.</summary>
        Place,
        /// <summary>Drags paint with the terrain brush.</summary>
        Terrain,
    }

    /// <summary>
    /// The 3D view, after the UW editor's LevelView: hosts <see cref="TerrainRenderer"/> in Avalonia's OpenGL
    /// control and turns mouse and keys into camera moves and picks. It draws only when something changed.
    /// Mouse: left click selects, Ctrl+click adds or takes away an object, Ctrl+left drag selects the objects in a box;
    /// in Move mode a left drag on the selection moves it, in Rotate mode turns it, and the arrows and rings on it do so along one axis; other left or right drags orbit
    /// (or look round, flying), middle or Shift+left drag pans, wheel zooms (flying: moves forward).
    /// Keys: W/A/S/D or arrows move, Q/E turn, R/F raise and lower, +/- zoom, Home frames the map.
    /// </summary>
    public sealed partial class MapView : OpenGlControlBase, Avalonia.Rendering.ICustomHitTest
    {
        readonly TerrainRenderer renderer = new TerrainRenderer();
        public readonly OrbitCamera Camera = new OrbitCamera();
        public readonly ViewState State = new ViewState();
        TerrainRaster raster;
        MapSpace space;
        bool glReady;
        Point pressAt, lastAt;
        bool dragging, panning, leftDown, anyDown;
        readonly Stopwatch frameClock = new Stopwatch();

        public event Action<TerrainHit> Picked;
        /// <summary>The object under the mouse changed, or one was clicked (null: none).</summary>
        public event Action<SceneObject> ObjectHovered, ObjectPicked;
        SceneObjects objects;
        public SceneObjects Objects => objects;
        public event Action<TerrainHit> Hovered;
        public event Action CameraChanged;
        public event Action FrameDrawn;

        public double LastFrameMs { get; private set; }
        public string GlInfo => renderer.Info;
        public string GlError { get; private set; }

        public MapView()
        {
            Focusable = true;
            ClipToBounds = true;
            LostFocus += (s, e) => held.Clear();
        }

        /// <summary>The window is no longer the one with the keyboard: keys that are let go now are not heard of.</summary>
        public void LetKeysGo() => held.Clear();

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        public void Redraw() { RequestNextFrameRendering(); Drawing?.Invoke(); }

        // ---- GL

        protected override void OnOpenGlInit(GlInterface gl)
        {
            try
            {
                renderer.Init(gl.GetProcAddress, GlVersion.Type == GlProfileType.OpenGLES);
                glReady = true;
            }
            catch (Exception e) { GlError = e.Message; }
        }

        protected override void OnOpenGlDeinit(GlInterface gl)
        {
            renderer.Dispose();
            glReady = false;
        }

        /// <summary>The graphics driver was restarted or taken away: nothing of the old context is there to be deleted.</summary>
        protected override void OnOpenGlLost()
        {
            renderer.Forget();
            glReady = false;
            base.OnOpenGlLost();
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb)
        {
            if (!glReady) return;
            frameClock.Restart();
            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            int w = (int)Math.Max(1, Bounds.Width * scale), h = (int)Math.Max(1, Bounds.Height * scale);
            renderer.Render(fb, w, h, Camera, State);
            if (renderer.Error != null) GlError = renderer.Error;
            if (pictureWanted != null)
            {
                var done = pictureWanted;
                pictureWanted = null;
                var px = new byte[w * h * 4];
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    readPixels ??= System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<ReadPixelsFn>(gl.GetProcAddress("glReadPixels"));
                    readPixels(0, 0, w, h, 0x1908, 0x1401, pin.AddrOfPinnedObject());      // GL_RGBA, GL_UNSIGNED_BYTE
                }
                catch (Exception e) { px = null; GlError = e.Message; }
                finally { pin.Free(); }
                Dispatcher.UIThread.Post(() => done(w, h, px));
            }
            LastFrameMs = frameClock.Elapsed.TotalMilliseconds;
            Dispatcher.UIThread.Post(() => FrameDrawn?.Invoke());
        }

        Action<int, int, byte[]> pictureWanted;
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)]
        delegate void ReadPixelsFn(int x, int y, int width, int height, int format, int type, IntPtr data);
        ReadPixelsFn readPixels;

        /// <summary>Hands over the next frame as RGBA bytes, bottom row first (null if it could not be read).</summary>
        public void TakePicture(Action<int, int, byte[]> done)
        {
            pictureWanted = done;
            Redraw();
        }

        // ---- what to draw

        public TerrainRaster Raster => raster;
        public MapSpace Space => space;

        public void SetMap(TerrainRaster r, MapSpace s, float waterWorldY)
        {
            raster = r;
            space = s;
            State.HoverX = State.HoverRow = State.SelectedX = State.SelectedRow = -1;
            renderer.SetMap(r, s, waterWorldY);
            Redraw();
        }

        public void SetWater(float waterWorldY)
        {
            renderer.SetWater(waterWorldY);
            Redraw();
        }

        public void SetObjects(SceneObjects o)
        {
            objects = o;
            selection.Clear();          // of the map before: Delete would take it too
            State.HoverObject = State.SelectedObject = -1;
            State.Group = Array.Empty<int>();
            State.GroupVersion++;
            afterPlaces.Clear();
            afterDraws.Clear();
            renderer.SetObjects(o);
            SeeingEdited();
        }

        bool KindShown(SceneObject o) => (o.Kind == U9.Formats.Objects.ObjectFileKind.Fixed ? State.ShowFixed : State.ShowNonfixed) && !o.PutAway && !IsAfter(o) && (o.Model >= 0 && ModelsDrawn ? o.Bottom : o.World.Y) <= State.Cut;
        bool ModelsDrawn => State.ShowModels && models != null;

        /// <summary>
        /// The object under a screen point, if any is in front of the terrain: the first model the ray meets, or a
        /// marker within a few pixels (markers are drawn for every object with models off, else for map-change zones).
        /// </summary>
        public SceneObject PickObjectAt(Point p) => PickObjectAt(p, out _);

        /// <summary>The locked object that is seen at a screen point; null for none.</summary>
        public SceneObject LockedAt(Point p) => PickAnyAt(p, out _) is { Locked: true } o ? o : null;

        /// <summary>A locked object is in the way, but is not picked.</summary>
        SceneObject PickObjectAt(Point p, out float nearest) => PickAnyAt(p, out nearest) is { Locked: false } o ? o : null;

        /// <summary>The ground as it is drawn under a screen point: through its holes, and from below where the eye is under it.</summary>
        TerrainHit GroundSeenAt(Point p)
        {
            if (raster == null || !State.ShowTerrain) return TerrainHit.None;
            return GroundOn(p, throughHoles: !State.ShowHoles);
        }

        /// <param name="nearest">How far along the ray it is, or the ground when there is none.</param>
        SceneObject PickAnyAt(Point p, out float nearest)
        {
            var terrainHit = GroundSeenAt(p);
            nearest = float.PositiveInfinity;
            if (objects == null || !SeenRay(p, out var origin, out var dir, out float most)) return null;
            float terrainT = terrainHit.Hit ? Vector3.Dot(terrainHit.World - origin, dir) : most;
            SceneObject model = null;
            float modelT = terrainT;
            if (ModelsDrawn) model = PickSeen(origin, dir, terrainT, KindShown, out modelT);
            float depth = terrainHit.Hit ? Vector3.Distance(Camera.Eye, terrainHit.World) : float.PositiveInfinity;
            var vp = Camera.View * Camera.Projection((float)(Bounds.Width / Math.Max(1, Bounds.Height)));
            var marker = objects.Pick(vp, Camera.Eye, (float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height, 7f, depth,
                o => KindShown(o) && o.World.Y <= State.Cut && (!ModelsDrawn || o.IsLinkZone || o.IsArrival));
            nearest = modelT;
            if (marker == null) return model;
            float markerT = Vector3.Dot(marker.World - origin, dir);
            if (model != null && markerT > modelT + 0.5f) return model;
            nearest = markerT;
            return marker;
        }

        /// <summary>The model a ray meets: as the game draws them what is seen from its front, and what is seen from behind only where there is no other.</summary>
        SceneObject PickSeen(Vector3 origin, Vector3 dir, float most, Func<SceneObject, bool> which, out float t)
        {
            if (State.AsGame && objects.PickModel(models, space, origin, dir, most, which, out t, fronts: true) is { } seen) return seen;
            return objects.PickModel(models, space, origin, dir, most, which, out t);
        }

        ModelScene models;

        public void SetModels(ModelScene m)
        {
            models = m;
            renderer.SetModels(m);
            Redraw();
        }

        // ---- editing

        /// <summary>The next click on the ground places an object (<see cref="PlaceAt"/>) instead of selecting.</summary>
        ViewMode mode;
        /// <summary>What a left drag does; Terrain needs <see cref="Brush"/> set as well.</summary>
        public ViewMode Mode
        {
            get => mode;
            set { if (mode == value) return; if (IsDraggingObject) CancelDrag(); mode = value; ModeChanged?.Invoke(); }
        }
        public event Action ModeChanged;
        /// <summary>Place mode: clicks on the ground place objects.</summary>
        public bool Placing { get => mode == ViewMode.Place; set => Mode = value ? ViewMode.Place : ViewMode.Select; }

        // ---- flying: the camera's eye moves, drags look round it

        /// <summary>The fly camera: W/A/S/D move the eye where it looks (R/F up and down), drags look round, the wheel steps forward.</summary>
        public bool Flying => Camera.Fly;
        public event Action FlyChanged;

        public void SetFlying(bool on)
        {
            if (on == Camera.Fly) return;
            if (on && Camera.Orthographic) return;
            Camera.SetFly(on);
            FlyChanged?.Invoke();
            CameraMoved();
        }
        /// <summary>Place mode: a click, at this place of the view.</summary>
        public event Action<Point> PlaceAt;

        /// <summary>Where a new object goes for a screen point: on a level plane at a height (object units) when one is given, else on what is seen there, or on the ground only.</summary>
        public (float MapX, float MapY, float Z)? PlacePointAt(Point p, bool groundOnly, float? height)
        {
            if (space == null) return null;
            if (height is { } h)
                return RayToHeight(p, MapSpace.WorldYFromObject(h), out var w) ? (w.X * MapSpace.ObjectUnitsPerPoint, space.Row(w.Z) * MapSpace.ObjectUnitsPerPoint, h) : null;
            if (!groundOnly && PointAt(p, null, _ => true) is { } on) return (on.MapX, on.MapY, on.Z);
            var g = PickAt(p);
            return g.Hit ? (g.World.X * MapSpace.ObjectUnitsPerPoint, space.Row(g.World.Z) * MapSpace.ObjectUnitsPerPoint, MapSpace.ObjectZFromWorld(g.World.Y)) : null;
        }
        /// <summary>Asked first about each click in the view; true when it took the click for itself.</summary>
        public Func<Point, bool> ClickTaken { get; set; }

        // ---- kit building: in Place mode with KitMode on, hovers and clicks report the point under the mouse

        /// <summary>A point under the mouse for kit building: map position and height (object units), and the object whose model it lies on.</summary>
        public readonly record struct KitPoint(float MapX, float MapY, float Z, SceneObject On);

        /// <summary>While on (in Place mode), hovers raise <see cref="KitHover"/> and clicks <see cref="KitClick"/> instead of <see cref="PlaceAt"/>.</summary>
        public bool KitMode { get; set; }
        /// <summary>A building height (object units): the mouse ray also meets a level plane there, so empty space can be built in; null: none.</summary>
        public float? WorkHeight { get; set; }
        /// <summary>An object the kit point ignores (the ghost of the piece being placed).</summary>
        public SceneObject KitIgnore { get; set; }
        public event Action<KitPoint?> KitHover;
        public event Action<KitPoint?> KitClick;

        /// <summary>
        /// What the mouse ray meets first: a model (shown kinds, not <see cref="KitIgnore"/>), the work-height plane, or
        /// the terrain (when shown); null for nothing.
        /// </summary>
        public KitPoint? KitPointAt(Point p) => PointAt(p, WorkHeight, o => o != KitIgnore);

        /// <summary>The place under a screen point where someone can stand: the ground or a solid object, not plants, light or water.</summary>
        public KitPoint? StandingPointAt(Point p)
        {
            if (objects == null) return null;
            var furnished = StandingGround.Furnished(objects.All.Select(o => o.Source));
            return PointAt(p, null, o => StandingGround.Solid(o.Source, furnished));
        }

        /// <summary>Where the mouse ray meets a level plane, whatever stands before it, in object units; null for nowhere.</summary>
        public Vector2? LevelPointAt(Point p, float z)
        {
            if (space == null || !RayToHeight(p, MapSpace.WorldYFromObject(z), out var w)) return null;
            return new Vector2(w.X, space.Row(w.Z)) * MapSpace.ObjectUnitsPerPoint;
        }

        /// <summary>A tool that takes the left mouse button for itself: asked at a press; then told of moves and of the release, with whether it was a drag.</summary>
        public Func<Point, KeyModifiers, bool> ToolPress { get; set; }
        public Action<Point> ToolMove { get; set; }
        public Action<Point, bool> ToolRelease { get; set; }
        bool toolHeld;

        KitPoint? PointAt(Point p, float? height, Func<SceneObject, bool> counts)
        {
            if (space == null || objects == null || !SeenRay(p, out var origin, out var dir, out float most)) return null;
            var th = GroundSeenAt(p);
            float best = th.Hit ? Vector3.Dot(th.World - origin, dir) : most;
            Vector3? at = th.Hit ? th.World : null;
            if (height is { } wh && RayToHeight(p, MapSpace.WorldYFromObject(wh), out var onPlane))
            {
                float t = Vector3.Dot(onPlane - origin, dir);
                if (t > 0 && t < best) { best = t; at = onPlane; }
            }
            SceneObject on = null;
            if (ModelsDrawn)
            {
                var m = PickSeen(origin, dir, best, o => KindShown(o) && counts(o), out float mt);
                if (m != null) { on = m; at = origin + dir * mt; }
            }
            if (at is not { } w) return null;
            return new KitPoint(w.X * MapSpace.ObjectUnitsPerPoint, space.Row(w.Z) * MapSpace.ObjectUnitsPerPoint, MapSpace.ObjectZFromWorld(w.Y), on);
        }

        /// <summary>The wall under the mouse: the point, and the way it looks (map space); null where the first thing there is no wall.</summary>
        public (Vector3 At, Vector3 Outward)? WallAt(Point p)
        {
            if (PointAt(p, null, _ => true) is not { On: { } on } at || !SeenRay(p, out var origin, out var dir, out _)) return null;
            if (models.NormalAt(on, ModelScene.Placement(on.Source, space), origin, dir) is not { } n) return null;
            var outward = ToMap(n);
            return WallSide.IsWall(outward) ? (new Vector3(at.MapX, at.MapY, at.Z), outward) : null;
        }

        /// <summary>The object whose model is under the mouse, where the ray meets it and which way it goes (map space); null where something else is in front.</summary>
        public (SceneObject Object, Vector3 At, Vector3 Ray)? ModelAt(Point p, Func<SceneObject, bool> counts)
        {
            if (PointAt(p, null, counts) is not { On: { } on } at || !SeenRay(p, out _, out var dir, out _)) return null;
            return (on, new Vector3(at.MapX, at.MapY, at.Z), Vector3.Normalize(ToMap(dir)));
        }

        /// <summary>A way in the world as one on the map: x east, y along the rows, z up, in object units.</summary>
        Vector3 ToMap(Vector3 v) => new Vector3(v.X, space.Row(v.Z) - space.Row(0), v.Y) * MapSpace.ObjectUnitsPerPoint;

        /// <summary>A model's box as the model has it; null for none.</summary>
        public (Vector3 Min, Vector3 Max)? ModelBox(int model) => models?.Geometry(model) is { } g ? (g.BoxMin, g.BoxMax) : null;

        /// <summary>The length, depth and height of an object along its own sides, or of several along the map's.</summary>
        public (Vector3 Along, Vector3 Deep, Vector3 Up) SizeOf(IReadOnlyList<SceneObject> list)
        {
            if (list.Count == 1 && ModelBox(list[0].Model) is { } b)
            {
                var m = ModelScene.Placement(list[0].Source, space);
                var s = b.Max - b.Min;
                return (ToMap(Vector3.TransformNormal(new(s.X, 0, 0), m)), ToMap(Vector3.TransformNormal(new(0, s.Y, 0), m)), ToMap(Vector3.TransformNormal(new(0, 0, s.Z), m)));
            }
            var (low, high) = BoxOf(list);
            var all = high - low;
            return (new(all.X, 0, 0), new(0, all.Y, 0), new(0, 0, all.Z));
        }

        /// <summary>The box round objects as they stand, in object units.</summary>
        public (Vector3 Low, Vector3 High) BoxOf(IReadOnlyList<SceneObject> list)
        {
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            foreach (var o in list)
            {
                if (ModelBox(o.Model) is not { } b) { var p = new Vector3(o.Source.MapX, o.Source.MapY, o.Source.Z); low = Vector3.Min(low, p); high = Vector3.Max(high, p); continue; }
                var m = ModelScene.Placement(o.Source, space);
                for (int i = 0; i < 8; i++)
                {
                    var w = Vector3.Transform(new((i & 1) == 0 ? b.Min.X : b.Max.X, (i & 2) == 0 ? b.Min.Y : b.Max.Y, (i & 4) == 0 ? b.Min.Z : b.Max.Z), m);
                    var p = new Vector3(w.X * MapSpace.ObjectUnitsPerPoint, space.Row(w.Z) * MapSpace.ObjectUnitsPerPoint, MapSpace.ObjectZFromWorld(w.Y));
                    low = Vector3.Min(low, p); high = Vector3.Max(high, p);
                }
            }
            return (low, high);
        }

        // ---- pasting a prefab: its footprint follows the mouse, a click pastes it there

        (int W, int H, int Margin, int North)? paste;
        int pasteX, pasteRow, hoverPointX = -1, hoverPointRow = -1;
        /// <summary>A prefab's footprint (points) while pasting: it follows the mouse and a click raises <see cref="PasteAt"/>; null stops.</summary>
        public (int W, int H, int Margin, int North)? Paste
        {
            get => paste;
            set { paste = value; UpdatePasteRegion(); }
        }
        /// <summary>A click while pasting: the first point (x, row) the prefab's patch goes to.</summary>
        public event Action<int, int> PasteAt;

        /// <summary>Puts the paste outline's middle on a point, as if the mouse were there.</summary>
        public void ShowPasteAt(int x, int row) { hoverPointX = x; hoverPointRow = row; UpdatePasteRegion(); }

        void UpdatePasteRegion()
        {
            if (paste is not { } p || hoverPointX < 0) { State.RegionX1 = -1; State.RegionX0 = 0; Redraw(); return; }
            pasteX = hoverPointX - (p.W - 1) / 2;
            pasteRow = hoverPointRow - (p.H - 1) / 2;
            State.RegionX0 = pasteX; State.RegionRow0 = pasteRow;
            State.RegionX1 = pasteX + p.W - 1; State.RegionRow1 = pasteRow + p.H - 1;
            State.RegionMargin = p.Margin;
            State.RegionNorth = p.North & 3;
            Redraw();
        }

        // ---- terrain brush

        TerrainBrush brush;
        /// <summary>While set, a left drag on the ground edits the terrain with it (through <see cref="Editor"/>).</summary>
        public TerrainBrush Brush
        {
            get => brush;
            set { brush = value; if (value == null) { EndStroke(); State.BrushRadius = 0; } else if (State.BrushRadius > 0) State.BrushRadius = value.Radius; Redraw(); }
        }
        /// <summary>A stroke ended (it is on the editor's undo stack).</summary>
        public event Action StrokeEnded;
        /// <summary>Ctrl+click with the brush on: the ground point to take a height or texture from.</summary>
        public event Action<TerrainHit> BrushSample;
        /// <summary>The next click takes a height or texture from the ground, as Ctrl+click does, instead of editing it.</summary>
        public bool Eyedropper
        {
            get => eyedropper;
            set { eyedropper = value; Cursor = value ? new Cursor(StandardCursorType.Cross) : Cursor.Default; }
        }
        bool eyedropper;
        /// <summary>The wheel with Shift (radius) or Ctrl (strength) held while the brush is on: which, and how far.</summary>
        public event Action<bool, double> BrushWheel;
        /// <summary>A stroke could not start; the message says why.</summary>
        public event Action<string> StrokeRefused;
        bool stroking;
        float lastDabX, lastDabRow;
        DispatcherTimer dabTimer;

        bool PointOf(Point p, out float x, out float row)
        {
            var hit = PickAt(p);
            x = row = 0;
            if (!hit.Hit) return false;
            x = hit.World.X;
            row = space.Row(hit.World.Z);
            return true;
        }

        /// <summary>The radius of a circle on the ground under the mouse, for a tool of the window's own (<see cref="ToolPress"/>); 0 for none.</summary>
        public float Circle
        {
            get => circle;
            set { circle = value; State.BrushRadius = value == 0 ? 0 : State.BrushRadius > 0 ? value : State.BrushRadius; Redraw(); }
        }
        float circle;
        /// <summary>The wheel with Shift or Ctrl held while the circle shows.</summary>
        public event Action<double> CircleWheel;
        public void ShowCircle(Vector2 at) { State.BrushRadius = circle; State.BrushX = at.X; State.BrushRow = at.Y; Redraw(); }
        /// <summary>The ground under a point of the view: point and row, with fractions.</summary>
        public Vector2? GroundAt(Point p) => PointOf(p, out float x, out float row) ? new Vector2(x, row) : null;

        void StartStroke(Point p)
        {
            if (Editor?.Terrain == null) { StrokeRefused?.Invoke("This map's terrain cannot be edited here."); return; }
            if (!PointOf(p, out float x, out float row)) return;
            try { Editor.BeginStroke(brush); }
            catch (InvalidOperationException ex) { StrokeRefused?.Invoke(ex.Message); return; }
            stroking = true;
            DabAt(x, row);
            // the height tools keep working while the mouse is held still
            if (brush.Tool is TerrainTool.Raise or TerrainTool.Lower or TerrainTool.Smooth or TerrainTool.Flatten or TerrainTool.Roughen)
            {
                dabTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Input, (s, e) => { if (stroking) DabAt(lastDabX, lastDabRow); });
                dabTimer.Start();
            }
        }

        void DabAt(float x, float row)
        {
            Editor.Dab(x, row);
            lastDabX = x; lastDabRow = row;
            State.BrushX = x; State.BrushRow = row;
        }

        void StrokeTo(Point p)
        {
            if (!PointOf(p, out float x, out float row)) return;
            State.BrushX = x; State.BrushRow = row;
            // dabs a quarter of the radius apart along the way
            float step = Math.Max(0.25f, brush.Radius * 0.25f);
            float dx = x - lastDabX, dr = row - lastDabRow, len = MathF.Sqrt(dx * dx + dr * dr);
            int n = (int)(len / step);
            for (int i = 1; i <= n; i++) DabAt(lastDabX + dx * step / len, lastDabRow + dr * step / len);
            Redraw();
        }

        void EndStroke()
        {
            dabTimer?.Stop();
            if (!stroking) return;
            stroking = false;
            Editor?.EndStroke();
            StrokeEnded?.Invoke();
        }

        /// <summary>The map's editing session (null: nothing can be moved).</summary>
        public MapEditor Editor { get; set; }
        /// <summary>A dragged object that stands on the ground stays on it; off, or when it does not stand there, it keeps its height.</summary>
        public bool FollowTerrain { get; set; } = true;
        /// <summary>An object was dragged and let go: object, new position across the map and height (object units).</summary>
        public event Action<SceneObject, int, int, int> ObjectDragged;
        /// <summary>While dragging: object, position and height it would get.</summary>
        public event Action<SceneObject, int, int, int> ObjectDragging;

        SceneObject dragObject;
        Vector3 dragGrab, dragStartWorld;
        int dragX, dragY, dragZ, dragGroundOffset;
        // a drag of a selection of several objects: all move by the grabbed one's offset
        List<SceneObject> dragGroup;
        Vector3 dragShift;
        /// <summary>A selection of several objects was dragged and let go: how far, in object units east, north and up.</summary>
        public event Action<IReadOnlyList<SceneObject>, Vector3> GroupDragged;

        /// <summary>Objects changed in the editor: move their markers and models, or send all again.</summary>
        public void RefreshEdited(IReadOnlyList<SceneObject> touched, bool structural)
        {
            if (structural)
            {
                renderer.SetObjects(objects);
                renderer.SetInstances(models);
            }
            else
                foreach (var o in touched)
                {
                    if (o.Source.Removed) continue;
                    renderer.UpdateMarker(o.Id, o.World);
                    if (models != null) renderer.UpdateInstance(models.SlotOf(o.Id), ModelScene.Placement(o.Source, space), o.Id);
                }
            Redraw();
        }

        /// <summary>Hides objects' models and markers (or shows them again where they are), e.g. camera points while a scene plays.</summary>
        public void HideObjects(IEnumerable<SceneObject> list, bool hide)
        {
            foreach (var o in list)
            {
                if (o.Source.Removed) continue;
                renderer.UpdateMarker(o.Id, hide ? new Vector3(-100000, -100000, -100000) : o.World);
                if (models != null && models.SlotOf(o.Id) >= 0)
                    renderer.UpdateInstance(models.SlotOf(o.Id), hide ? Matrix4x4.CreateScale(0) : ModelScene.Placement(o.Source, space), o.Id);
            }
            Redraw();
        }

        // ---- a scene being played

        SceneStage stage;

        /// <summary>Starts showing a scene: what the game does not show is hidden, characters come to life. <see cref="ShowScene"/> then draws a moment of it.</summary>
        public void BeginScene(SceneRun run, Func<int, U9.Formats.Models.ModelAnimation> animation)
        {
            EndScene();
            if (models == null || objects == null) return;
            stage = new SceneStage(run, objects, models, space, animation);
            renderer.SetInstances(models);          // the models of the actors, where the map does not have them
            HideObjects(stage.Unseen, true);
        }

        public SceneStage Stage => stage;

        /// <summary>The height and radius of the cylinder a model takes up, in object units.</summary>
        public (float Height, float Radius) ModelBody(int model) => models?.Body(model) ?? (96, 24);

        public void ShowScene(double ms)
        {
            if (stage == null) return;
            var (instances, alone) = stage.At(ms, Camera.Target);
            foreach (var (o, m) in instances)
            {
                renderer.UpdateMarker(o.Id, m == null ? new Vector3(-100000, -100000, -100000) : Vector3.Transform(Vector3.Zero, m.Value));
                int slot = models.SlotOf(o.Id);
                if (slot >= 0) renderer.UpdateInstance(slot, m ?? Matrix4x4.CreateScale(0), o.Id);
            }
            var (pieces, lights) = stage.EffectsAt(ms, Camera.Eye);
            renderer.SetPosed(alone.Concat(pieces).ToList());
            renderer.SetLights(lights.OrderBy(l => Vector3.DistanceSquared(l.Position, Camera.Target)).ToList());
            Redraw();
        }

        /// <summary>Puts everything back where the map has it.</summary>
        public void EndScene()
        {
            if (stage == null) return;
            var changed = stage.Changed.ToList();
            stage = null;
            renderer.SetLights(null);
            HideObjects(changed, false);
            DrawAfter();
        }

        /// <summary>Draws an object at a position it does not have yet (object units across the map), as a drag shows it.</summary>
        public void Preview(SceneObject o, float mapX, float mapY, float z, Quaternion rotation)
        {
            renderer.UpdateMarker(o.Id, new Vector3(mapX / MapSpace.ObjectUnitsPerPoint, MapSpace.WorldYFromObject(z), space.WorldZ(mapY / MapSpace.ObjectUnitsPerPoint)));
            if (models != null) renderer.UpdateInstance(models.SlotOf(o.Id), ModelScene.Placement(mapX, mapY, z, rotation, space, o.Source.Map.ScaleOf(o.Source)), o.Id);
            Redraw();
        }

        bool RayToHeight(Point p, float y, out Vector3 at)
        {
            Camera.Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height, out var o, out var d);
            at = default;
            if (Math.Abs(d.Y) < 1e-4f) return false;
            float t = (y - o.Y) / d.Y;
            if (t < 0) return false;
            at = o + d * t;
            return true;
        }

        void StartObjectDrag(Point p)
        {
            dragObject = null;
            if (Editor == null || objects == null || State.SelectedObject < 0) return;
            var ob = PickObjectAt(p);
            if (ob != null && selection.Count > 1 && selection.Contains(ob)) { }      // any of the selection can be grabbed
            else if (ob == null || ob.Id != State.SelectedObject)
            {
                // grabbing needs no exact hit: anywhere inside the selection's bounding sphere, or near its marker
                ob = State.SelectedObject < objects.All.Count ? objects.All[State.SelectedObject] : null;
                if (ob == null || ob.Source.Removed || !NearSelection(ob, p)) return;
            }
            if (!RayToHeight(p, ob.World.Y, out dragGrab)) return;
            dragObject = ob;
            dragGroup = selection.Count > 1 && selection.Contains(ob) ? new List<SceneObject>(selection) : null;
            dragStartWorld = ob.World;
            dragX = ob.Source.MapX; dragY = ob.Source.MapY; dragZ = ob.Source.Z;
            DragRotation = null;
        }

        bool NearSelection(SceneObject o, Point p)
        {
            Camera.Ray((float)p.X, (float)p.Y, (float)Bounds.Width, (float)Bounds.Height, out var origin, out var dir);
            if (o.Model >= 0 && ModelsDrawn)
            {
                var oc = o.BoundCentre - origin;
                float along = Vector3.Dot(oc, dir);
                if (along > 0 && (oc - dir * along).LengthSquared() <= o.BoundRadius * o.BoundRadius) return true;
            }
            var vp = Camera.View * Camera.Projection((float)(Bounds.Width / Math.Max(1, Bounds.Height)));
            var c = Vector4.Transform(new Vector4(o.World, 1), vp);
            if (c.W <= 0.01f) return false;
            float sx = (c.X / c.W * 0.5f + 0.5f) * (float)Bounds.Width, sy = (0.5f - c.Y / c.W * 0.5f) * (float)Bounds.Height;
            return (sx - p.X) * (sx - p.X) + (sy - p.Y) * (sy - p.Y) <= 12 * 12;
        }

        /// <summary>
        /// While set, dragging one object asks it where the object would go for a spot (map units and height); a
        /// non-null answer (position and rotation) replaces the spot. Kit building snaps pieces with it.
        /// </summary>
        public Func<SceneObject, int, int, int, (int X, int Y, int Z, Quaternion Rotation)?> DragSnap { get; set; }
        /// <summary>The rotation a snapped drag ended with (null: the object keeps its own).</summary>
        public Quaternion? DragRotation { get; private set; }

        void DragObjectTo(Point p)
        {
            if (!RayToHeight(p, dragStartWorld.Y, out var at)) return;
            var w = dragStartWorld + new Vector3(at.X - dragGrab.X, 0, at.Z - dragGrab.Z);
            int mx = Math.Clamp((int)MathF.Round(w.X * MapSpace.ObjectUnitsPerPoint), 0, space.Width * (int)MapSpace.ObjectUnitsPerPoint - 1);
            int my = Math.Clamp((int)MathF.Round(space.Row(w.Z) * MapSpace.ObjectUnitsPerPoint), 0, space.Height * (int)MapSpace.ObjectUnitsPerPoint - 1);
            var dragged = dragGroup ?? new List<SceneObject> { dragObject };
            int dx = mx - dragObject.Source.MapX, dy = my - dragObject.Source.MapY, dz = FollowTerrain ? Editor.GroundShift(dragged, dx, dy) : 0;
            int z = Math.Clamp(dragObject.Source.Z + dz, U9.Formats.Objects.MapObject.MinZ, U9.Formats.Objects.MapObject.MaxZ);
            var rotation = dragObject.Source.Rotation;
            DragRotation = null;
            if (dragGroup == null && DragSnap?.Invoke(dragObject, mx, my, z) is { } s)
            {
                (mx, my, z, rotation) = s;
                DragRotation = rotation;
            }
            dragX = mx; dragY = my; dragZ = z;
            if (dragGroup != null)
            {
                dragShift = new Vector3(dx, dy, dz);
                foreach (var (o, x, y, gz, q) in Editor.RigidTargets(dragGroup, dragShift, null, default)) Preview(o, x, y, gz, q);
            }
            else Preview(dragObject, mx, my, z, rotation);
            ObjectDragging?.Invoke(dragObject, mx, my, z);
        }

        /// <summary>Stops a drag and puts the object back where it was.</summary>
        public void CancelDrag()
        {
            if (EndAxisDrag(keep: false)) { anyDown = dragging = false; return; }
            if (dragObject == null) return;
            var o = dragObject;
            var g = dragGroup;
            dragObject = null;
            dragGroup = null;
            anyDown = dragging = false;
            RefreshEdited(g ?? (IReadOnlyList<SceneObject>)new[] { o }, false);
        }

        public bool IsDraggingObject => (dragObject != null || axisHeld >= 0) && dragging;

        /// <summary>Points a second the fly camera moves, everywhere the same; Shift makes it three times that.</summary>
        public float FlySpeed { get; set; } = 12;
        public const float SlowestFly = 1, FastestFly = 100;
        /// <summary>+ or - changed the speed of the fly camera.</summary>
        public event Action FlySpeedChanged;
        public void ChangeFlySpeed(bool faster)
        {
            FlySpeed = Math.Clamp(FlySpeed * (faster ? 1.5f : 1 / 1.5f), SlowestFly, FastestFly);
            FlySpeedChanged?.Invoke();
        }

        // ---- Rotate mode: a sideways drag turns the selection

        bool rotating;
        float turnDegrees;
        /// <summary>Rotate mode let go: the objects and the turn (degrees counter-clockwise seen from above).</summary>
        public event Action<IReadOnlyList<SceneObject>, float> ObjectsTurned;
        public event Action<float> ObjectsTurning;

        void TurnPreview(Point p)
        {
            turnDegrees = MathF.Round(-(float)(p.X - pressAt.X) * 0.5f);
            var list = dragGroup ?? new List<SceneObject> { dragObject };
            var (cx, cy) = MapEditor.GroupCentre(list);
            float a = turnDegrees * MathF.PI / 180f, c = MathF.Cos(a), s = MathF.Sin(a);
            foreach (var o in list)
            {
                float rx = o.Source.MapX - cx, ry = o.Source.MapY - cy;
                float x = list.Count == 1 ? o.Source.MapX : cx + rx * c - ry * s, y = list.Count == 1 ? o.Source.MapY : cy + rx * s + ry * c;
                Preview(o, x, y, o.Source.Z, MapEditor.Turned(o.Source.Rotation, turnDegrees));
            }
            ObjectsTurning?.Invoke(turnDegrees);
        }

        public void SetTextures(TerrainTextures t)
        {
            renderer.SetTextures(t);
            Redraw();
        }

        /// <summary>Points in a rectangle changed in the raster.</summary>
        public void InvalidatePoints(int x, int row, int w, int h)
        {
            renderer.Invalidate(x, row, w, h);
            Redraw();
        }

        /// <summary>Puts the camera over the middle of the map, looking north, far enough out to see all of it.</summary>
        public void FrameMap()
        {
            if (raster == null) return;
            SetFlying(false);
            Camera.Target = space.Centre(MapSpace.WorldY(raster.HeightAt(raster.Width / 2, raster.Height / 2)));
            Camera.Yaw = 0;
            float size = Math.Max(raster.Width, raster.Height);
            if (Camera.Orthographic) { Camera.Pitch = 89; Camera.Distance = size * 0.9f; }
            else { Camera.Pitch = 55; Camera.Distance = size * 1.1f; }
            CameraMoved();
        }

        /// <summary>Looks at a point of the map from the given distance, keeping the camera's angles.</summary>
        public void LookAt(double x, double row, float distance)
        {
            if (raster == null) return;
            SetFlying(false);
            Camera.Target = new System.Numerics.Vector3((float)x, MapSpace.WorldY(raster.HeightAt((int)x, (int)row)), space.WorldZ((float)row));
            Camera.Distance = distance;
            CameraMoved();
        }

        /// <summary>Selects an object as a click would (the selection becomes just it, or nothing).</summary>
        public void SelectObject(SceneObject o)
        {
            selection.Clear();
            SelectedPerson = null;
            if (o is { PutAway: true }) { o.PutAway = false; SeeingEdited(); }     // picked from a list
            if (o != null) selection.Add(o);
            SelectionUpdated(o);
            ObjectPicked?.Invoke(o);
        }

        readonly List<SceneObject> selection = new List<SceneObject>();
        /// <summary>Every selected object; the last one picked is <see cref="ViewState.SelectedObject"/> and shown in the panel.</summary>
        public IReadOnlyList<SceneObject> Selection => selection;
        /// <summary>The selection changed (also when it is one object picked by a click).</summary>
        public event Action SelectionChanged;
        /// <summary>The selection box while Ctrl+dragging (view coordinates), or null when it is gone.</summary>
        public event Action<Rect?> BoxChanged;

        /// <summary>Makes these the selection; <paramref name="primary"/> (one of them) is the one the panel shows.</summary>
        public void SetSelection(IEnumerable<SceneObject> objs, SceneObject primary)
        {
            selection.Clear();
            foreach (var o in objs) if (o != null && !selection.Contains(o)) selection.Add(o);
            if (primary != null && !selection.Contains(primary)) selection.Add(primary);
            primary ??= selection.Count > 0 ? selection[^1] : null;
            SelectionUpdated(primary);
            ObjectPicked?.Invoke(primary);
        }

        /// <summary>Drops deleted objects from the selection (after an edit or undo).</summary>
        public void PruneSelection()
        {
            if (selection.RemoveAll(o => o.Source.Removed) == 0) return;
            var primary = selection.Count == 0 ? null : selection.Find(o => o.Id == State.SelectedObject) ?? selection[^1];
            SelectionUpdated(primary);
            ObjectPicked?.Invoke(primary);
        }

        void SelectionUpdated(SceneObject primary)
        {
            if (primary != null) SelectedPerson = null;
            State.SelectedObject = primary?.Id ?? (SelectedPerson is { } who ? PersonId + who.Npc : -1);
            var ids = new List<int>(selection.Count);
            foreach (var o in selection) ids.Add(o.Id);
            State.Group = selection.Count > 1 ? ids : Array.Empty<int>();
            State.GroupVersion++;
            SelectionChanged?.Invoke();
            Redraw();
        }

        /// <summary>
        /// Selects an object as a click does: all of its group; when that is selected already, only the object itself, so that a second
        /// click reaches one piece.
        /// </summary>
        void PickWithGroup(SceneObject o)
        {
            var g = Editor?.GroupOf(o);
            if (g != null && !(selection.Count == g.Count && g.All(selection.Contains))) SetSelection(g, o); else SelectObject(o);
        }

        void ToggleInSelection(SceneObject o)
        {
            if (Editor?.GroupOf(o) is { } g)
            {
                bool off = selection.Contains(o);
                SetSelection(off ? selection.Except(g).ToList() : selection.Union(g).ToList(), off ? null : o);
                return;
            }
            if (selection.Remove(o))
            {
                var primary = o.Id == State.SelectedObject ? (selection.Count > 0 ? selection[^1] : null) : selection.Find(s => s.Id == State.SelectedObject);
                SelectionUpdated(primary);
                ObjectPicked?.Invoke(primary);
            }
            else
            {
                selection.Add(o);
                SelectionUpdated(o);
                ObjectPicked?.Invoke(o);
            }
        }

        // ---- box selection (Ctrl+left drag)

        bool boxing;

        Rect BoxRect(Point a, Point b) => new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        /// <summary>The objects drawn inside a rectangle of the view (their marker, or their model's centre).</summary>
        public List<SceneObject> ObjectsInBox(Rect box)
        {
            var found = new List<SceneObject>();
            if (objects == null) return found;
            var vp = Camera.View * Camera.Projection((float)(Bounds.Width / Math.Max(1, Bounds.Height)));
            bool models = ModelsDrawn;
            foreach (var o in objects.All)
            {
                if (o.Hidden || o.Source.Removed || o.Locked || !KindShown(o)) continue;
                var at = models && o.Model >= 0 ? o.BoundCentre : o.World;
                var c = Vector4.Transform(new Vector4(at, 1), vp);
                if (c.W <= 0.01f) continue;
                double sx = (c.X / c.W * 0.5f + 0.5f) * Bounds.Width, sy = (0.5f - c.Y / c.W * 0.5f) * Bounds.Height;
                if (box.Contains(new Point(sx, sy))) found.Add(o);
            }
            return found;
        }

        /// <summary>The objects changed how they are drawn (link zones found, say).</summary>
        public void RefreshObjects()
        {
            renderer.SetObjects(objects);
            Redraw();
        }

        public void SetTopDown(bool on)
        {
            SetFlying(false);
            Camera.Orthographic = on;
            if (on) { Camera.Pitch = 89; Camera.Yaw = 0; }
            else Camera.Pitch = 55;
            CameraMoved();
        }

        void CameraMoved()
        {
            CameraChanged?.Invoke();
            Redraw();
        }

        public TerrainHit PickAt(Point p)
        {
            return GroundOn(p, throughHoles: false);
        }

        // ---- mouse

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var pt = e.GetCurrentPoint(this);
            pressAt = lastAt = pt.Position;
            dragging = false;
            anyDown = true;
            leftDown = pt.Properties.IsLeftButtonPressed;
            panning = pt.Properties.IsMiddleButtonPressed || (leftDown && (e.KeyModifiers & KeyModifiers.Shift) != 0);
            dragObject = null;
            if (leftDown && !panning && brush != null && (eyedropper || (e.KeyModifiers & KeyModifiers.Control) != 0))
            {
                var h = PickAt(pressAt);
                if (h.Hit) BrushSample?.Invoke(h);
                anyDown = leftDown = false;
                e.Handled = true;
                return;
            }
            boxing = false;
            if (leftDown && !panning && ToolPress?.Invoke(pressAt, e.KeyModifiers) == true)
            {
                toolHeld = true;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
            if (leftDown && StartAxisDrag(pressAt))
            {
                panning = false;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
            if (leftDown && !panning && brush != null) StartStroke(pressAt);
            else if (leftDown && !panning && !Placing && (e.KeyModifiers & KeyModifiers.Control) != 0) boxing = true;
            else if (leftDown && !panning && paste != null) { }        // a click pastes; a drag orbits
            else if (leftDown && !panning && !Placing && mode == ViewMode.Move && StartPersonDrag(pressAt)) { }
            else if (leftDown && !panning && mode == ViewMode.Move) StartObjectDrag(pressAt);
            else if (leftDown && !panning && mode == ViewMode.Rotate) { StartObjectDrag(pressAt); rotating = dragObject != null; }
            e.Pointer.Capture(this);
            e.Handled = true;
        }

        /// <summary>Where the mouse is over the view; null when it is elsewhere.</summary>
        public Point? MouseAt { get; private set; }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            MouseAt = e.GetPosition(this) is var at && HitTest(at) ? at : null;
            var p = e.GetPosition(this);
            if (anyDown)
            {
                var d = p - lastAt;
                if (!dragging && Math.Abs(p.X - pressAt.X) + Math.Abs(p.Y - pressAt.Y) > 4) dragging = true;
                if (toolHeld) { ToolMove?.Invoke(p); return; }
                if (stroking)
                {
                    StrokeTo(p);
                    return;
                }
                if (axisHeld >= 0) { if (dragging) DragAxisTo(p, (e.KeyModifiers & KeyModifiers.Shift) != 0); return; }
                if (dragging && dragPerson != null) { DragPersonTo(p); return; }
                if (dragging && dragObject != null)
                {
                    if (rotating) TurnPreview(p); else DragObjectTo(p);
                    return;
                }
                if (boxing)
                {
                    if (dragging) BoxChanged?.Invoke(BoxRect(pressAt, p));
                    return;
                }
                if (dragging)
                {
                    if (panning && Camera.Fly) Camera.FlyMove(0, -(float)d.X * 0.04f, (float)d.Y * 0.04f);
                    else if (panning || Camera.Orthographic) Camera.Pan((float)d.X, (float)d.Y, (float)Bounds.Height);
                    else Camera.Orbit((float)d.X * 0.35f, (float)d.Y * 0.3f);
                    lastAt = p;
                    CameraMoved();
                }
                return;
            }
            LightAxis(p);
            var hit = PickAt(p);
            if (brush != null || circle > 0)
            {
                State.BrushRadius = hit.Hit ? brush?.Radius ?? circle : 0;
                if (hit.Hit) { State.BrushX = hit.World.X; State.BrushRow = space.Row(hit.World.Z); }
                Redraw();
                Hovered?.Invoke(hit);
                return;
            }
            if (paste != null)
            {
                hoverPointX = hit.Hit ? hit.X : -1; hoverPointRow = hit.Hit ? hit.Row : -1;
                if (hit.Hit) UpdatePasteRegion();
                Hovered?.Invoke(hit);
                return;
            }
            if (Placing && KitMode) KitHover?.Invoke(KitPointAt(p));
            var (ob, who) = PickEither(p);
            int hid = who != null ? PersonId + who.Npc : ob?.Id ?? -1;
            if (hid != State.HoverObject) { State.HoverObject = hid; Redraw(); }
            ObjectHovered?.Invoke(ob);
            PersonHovered?.Invoke(who);
            int hx = hit.Hit ? hit.X : -1, hr = hit.Hit ? hit.Row : -1;
            if (hx != State.HoverX || hr != State.HoverRow)
            {
                State.HoverX = hx; State.HoverRow = hr;
                Redraw();
            }
            Hovered?.Invoke(hit);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (toolHeld)
            {
                bool dragged = dragging;
                toolHeld = anyDown = dragging = leftDown = false;
                e.Pointer.Capture(null);
                ToolRelease?.Invoke(e.GetPosition(this), dragged);
                return;
            }
            if (stroking)
            {
                EndStroke();
                anyDown = dragging = panning = leftDown = false;
                e.Pointer.Capture(null);
                return;
            }
            if (axisHeld >= 0)
            {
                bool keep = dragging;
                anyDown = dragging = leftDown = false;
                EndAxisDrag(keep);
                e.Pointer.Capture(null);
                return;
            }
            bool click = anyDown && !dragging && leftDown && !panning;
            bool menu = anyDown && !dragging && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Right;
            bool draggedPerson = dragging && dragPerson != null;
            var at = e.GetPosition(this);
            var dropped = dragging ? dragObject : null;
            var droppedGroup = dragGroup;
            bool turned = rotating && dropped != null;
            rotating = false;
            bool boxed = boxing && dragging;
            bool ctrlClick = boxing && click;
            anyDown = dragging = panning = leftDown = boxing = false;
            dragObject = null;
            dragGroup = null;
            if (!draggedPerson) dragPerson = null;
            else EndPersonDrag(keep: true);
            e.Pointer.Capture(null);
            if (draggedPerson) return;
            if (menu) { AskMenu(at); return; }
            if (boxed)
            {
                BoxChanged?.Invoke(null);
                var inBox = ObjectsInBox(BoxRect(pressAt, at));
                var keepPrimary = selection.Find(s => s.Id == State.SelectedObject);
                foreach (var o in Editor?.WithGroups(inBox) ?? inBox) if (!selection.Contains(o)) selection.Add(o);
                var primary = keepPrimary ?? (selection.Count > 0 ? selection[^1] : null);
                SelectionUpdated(primary);
                ObjectPicked?.Invoke(primary);
                return;
            }
            if (ctrlClick)
            {
                var ob = PickObjectAt(at);
                if (ob != null) ToggleInSelection(ob);
                return;
            }
            if (turned)
            {
                ObjectsTurned?.Invoke(droppedGroup ?? new List<SceneObject> { dropped }, turnDegrees);
                return;
            }
            if (dropped != null)
            {
                if (droppedGroup != null) GroupDragged?.Invoke(droppedGroup, dragShift);
                else ObjectDragged?.Invoke(dropped, dragX, dragY, dragZ);
                return;
            }
            if (click && ClickTaken?.Invoke(at) == true) return;
            if (click && paste != null)
            {
                var ph = PickAt(at);
                if (ph.Hit) { hoverPointX = ph.X; hoverPointRow = ph.Row; UpdatePasteRegion(); PasteAt?.Invoke(pasteX, pasteRow); }
                return;
            }
            if (click && Placing && KitMode)
            {
                KitClick?.Invoke(KitPointAt(at));
                return;
            }
            if (click && Placing)
            {
                PlaceAt?.Invoke(at);       // the mode stays: click again to place another
                return;
            }
            if (click)
            {
                var hit = PickAt(at);
                var (ob, who) = PickEither(at);
                State.SelectedX = hit.Hit ? hit.X : -1;
                State.SelectedRow = hit.Hit ? hit.Row : -1;
                if (who != null) SelectPerson(who); else PickWithGroup(ob);
                Picked?.Invoke(hit);
            }
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            EndStroke();
            EndPersonDrag(keep: false);
            EndAxisDrag(keep: false);
            if (dragObject != null && dragging) CancelDrag();
            dragObject = null;
            dragGroup = null;
            rotating = false;
            if (boxing) { boxing = false; BoxChanged?.Invoke(null); }
            anyDown = dragging = panning = leftDown = false;
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            MouseAt = null;
            if (State.BrushRadius > 0 && !stroking) { State.BrushRadius = 0; Redraw(); }
            if (State.HoverX >= 0)
            {
                State.HoverX = State.HoverRow = -1;
                Hovered?.Invoke(TerrainHit.None);
                Redraw();
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            e.Handled = true;
            if ((e.KeyModifiers & KeyModifiers.Alt) != 0 && State.Cut < float.PositiveInfinity) { CutWheel?.Invoke(e.Delta.Y); return; }
            bool radius = (e.KeyModifiers & KeyModifiers.Shift) != 0, strength = (e.KeyModifiers & KeyModifiers.Control) != 0;
            if (circle > 0 && (radius || strength)) { CircleWheel?.Invoke(e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X); return; }
            if (brush != null && (radius || strength))
            {
                // some systems turn a wheel with Shift sideways; a stroke keeps the brush it began with
                if (!stroking) BrushWheel?.Invoke(!strength, e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X);
                return;
            }
            if (Camera.Fly) Camera.FlyMove((float)e.Delta.Y * FlySpeed * 0.25f, 0, 0);
            else Camera.Zoom((float)Math.Pow(0.88, e.Delta.Y));
            CameraMoved();
        }

        // ---- keys: held keys move smoothly, once per frame

        readonly HashSet<Key> held = new HashSet<Key>();
        bool shiftHeld;
        DispatcherTimer motionTimer;
        readonly Stopwatch motionClock = new Stopwatch();

        static bool IsMotionKey(Key k) =>
            k is Key.W or Key.A or Key.S or Key.D or Key.Up or Key.Down or Key.Left or Key.Right or Key.Q or Key.E or Key.R or Key.F;

        /// <summary>Handles a camera key; marks it handled. The window sends its keys here too.</summary>
        public void CameraKey(KeyEventArgs e)
        {
            if (IsMotionKey(e.Key))
            {
                held.Add(e.Key);
                shiftHeld = (e.KeyModifiers & KeyModifiers.Shift) != 0;
                StartMotion();
                e.Handled = true;
                return;
            }
            switch (e.Key)
            {
                // the fly camera has no distance to zoom, but a speed
                case Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus when Flying: ChangeFlySpeed(e.Key is Key.Add or Key.OemPlus); e.Handled = true; return;
                case Key.Add: case Key.OemPlus: Camera.Zoom(0.8f); break;
                case Key.Subtract: case Key.OemMinus: Camera.Zoom(1.25f); break;
                case Key.Home: FrameMap(); break;
                default: return;
            }
            CameraMoved();
            e.Handled = true;
        }

        public void CameraKeyUp(KeyEventArgs e)
        {
            if (held.Remove(e.Key)) e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled && !MenuLetter(e)) CameraKey(e); }

        /// <summary>Alt and a letter opens a menu; it is not a key of the camera or the tools.</summary>
        public static bool MenuLetter(KeyEventArgs e) => (e.KeyModifiers & KeyModifiers.Alt) != 0 && e.Key is >= Key.A and <= Key.Z;
        protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); CameraKeyUp(e); }

        void StartMotion()
        {
            if (motionTimer == null)
            {
                motionTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (s, a) => MotionTick());
            }
            if (!motionTimer.IsEnabled) { motionClock.Restart(); motionTimer.Start(); }
        }

        void MotionTick()
        {
            if (held.Count == 0) { motionTimer.Stop(); return; }
            float dt = (float)Math.Min(0.1, motionClock.Elapsed.TotalSeconds);
            motionClock.Restart();
            // speed grows with the distance, so crossing Britannia and nudging inside a house both feel right
            float speed = Math.Max(4f, Camera.Distance * 0.6f) * (shiftHeld ? 3f : 1f) * dt;
            float fwd = 0, right = 0, turn = 0, up = 0;
            if (held.Contains(Key.W) || held.Contains(Key.Up)) fwd += 1;
            if (held.Contains(Key.S) || held.Contains(Key.Down)) fwd -= 1;
            if (held.Contains(Key.D) || held.Contains(Key.Right)) right += 1;
            if (held.Contains(Key.A) || held.Contains(Key.Left)) right -= 1;
            if (held.Contains(Key.E)) turn += 1;
            if (held.Contains(Key.Q)) turn -= 1;
            if (held.Contains(Key.R)) up += 1;
            if (held.Contains(Key.F)) up -= 1;
            if (Camera.Fly)
            {
                float fs = FlySpeed * (shiftHeld ? 3f : 1f) * dt;
                Camera.FlyMove(fwd * fs, right * fs, up * fs);
                if (turn != 0) Camera.Orbit(turn * 110f * dt, 0);
                CameraMoved();
                return;
            }
            Camera.Move(fwd * speed, right * speed);
            Camera.Target += new Vector3(0, up * speed * 0.5f, 0);
            if (turn != 0) Camera.Orbit(turn * 110f * dt, 0);
            CameraMoved();
        }
    }
}
