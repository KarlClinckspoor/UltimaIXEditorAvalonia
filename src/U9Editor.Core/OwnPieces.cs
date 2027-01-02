using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using U9.Formats.Bitmaps;
using U9.Formats.Models;
using U9.Formats.Objects;

namespace U9Editor.Core
{
    /// <summary>A texture of a file from Blender: one of the game's (its number), or a picture that becomes a new one.</summary>
    /// <param name="Size">The picture's own size, before it was brought to one the game draws.</param>
    public sealed record PieceTexture(string Name, int Number, Picture Picture, (int Width, int Height) Size);

    /// <summary>A piece made in Blender, read from a .glb: its triangles, its textures, and what stands out about it.</summary>
    public sealed class PieceFile
    {
        /// <summary>The triangles; a texture number below -1 is -2 minus the place in <see cref="New"/>.</summary>
        public IReadOnlyList<ModelTriangle> Triangles { get; private init; }
        /// <summary>The textures that are not the game's.</summary>
        public IReadOnlyList<PieceTexture> New { get; private init; }
        /// <summary>The game's own textures it uses.</summary>
        public IReadOnlyList<int> OfGame { get; private init; }
        public IReadOnlyList<PieceEnd> Ends { get; private init; }
        /// <summary>What was not taken over, or will look or work otherwise than meant.</summary>
        public IReadOnlyList<string> Warnings { get; private init; }
        public Vector3 Low { get; private init; }
        public Vector3 High { get; private init; }
        public Vector3 Size => High - Low;

        /// <summary>The largest of the game's own scenery have about so many.</summary>
        public const int ManyTriangles = 1500;
        const float Longest = 9100, Tiny = 8;

        /// <param name="otherPictures">Reads pictures that are not PNG (JPEG); null when there is no such reader.</param>
        public static PieceFile Read(byte[] glb, Func<byte[], Picture> otherPictures = null, Func<int, bool> hasTexture = null)
        {
            if (GltfModel.HasSkin(glb)) throw new InvalidDataException("The file has an armature. A piece of scenery has none: export it without, or replace a creature's model instead.");
            var notes = new List<string>();
            var found = new PicturesOfFile(otherPictures, notes) { Has = hasTexture };
            var tris = GltfModel.Import(glb, found);
            if (tris.Count == 0) throw new InvalidDataException("The file has no triangles.");
            if (tris.Count > 0x7FFF) throw new InvalidDataException($"{tris.Count:N0} triangles are too many for a model: 32,767 at most.");
            var corners = tris.SelectMany(t => new[] { t.P0, t.P1, t.P2 }).ToList();
            if (corners.Any(c => !float.IsFinite(c.X + c.Y + c.Z))) throw new InvalidDataException("The file has corners at no place.");
            Vector3 low = corners.Aggregate(Vector3.Min), high = corners.Aggregate(Vector3.Max), size = high - low;
            float wide = Math.Max(size.X, size.Y);
            if (wide > 65000 || size.Z > 65000) throw new InvalidDataException("It is larger than a map. One metre in Blender is one point of the ground.");
            if (Math.Max(wide, size.Z) < Tiny) notes.Add("It is smaller than a coin. One metre in Blender is one point of the ground, and people are 1 high");
            if (wide > Longest) notes.Add($"It is {wide / 128:0} points long, more than any piece of the game. Parts of it may vanish at the edge of the view");
            // the game draws nothing sensible from a place on the picture that is no number
            static Vector2 Place(Vector2 uv) => float.IsFinite(uv.X + uv.Y) ? uv : Vector2.Zero;
            tris = tris.Select(t => t with { T0 = Place(t.T0), T1 = Place(t.T1), T2 = Place(t.T2) }).ToList();
            if (tris.Count > ManyTriangles) notes.Add($"{tris.Count:N0} triangles: more than any scenery of the game, whose largest has {ManyTriangles:N0}. Many of these in view make the game slow");
            if (low.Z < -2) notes.Add($"It reaches {-low.Z / 128:0.##} below 0, which is the height it stands on: that much will be in the ground");
            else if (low.Z > 2) notes.Add($"Its lowest point is {low.Z / 128:0.##} above 0, which is the height it stands on: it will float");
            if (new Vector2((low.X + high.X) / 2, (low.Y + high.Y) / 2).Length() > Math.Max(256, 1.5f * wide)) notes.Add("It lies far from the middle of the file, about which it is placed and turned");
            var ends = PieceEnds.Read(tris.Where(t => !t.Invisible).Select(t => (t.P0, t.P1, t.P2, (t.Flags & 0x400) != 0)).ToList());
            return new PieceFile
            {
                Triangles = tris, New = found.New, OfGame = tris.Select(t => t.Texture).Where(t => t >= 0).Distinct().Order().ToList(), Ends = ends, Warnings = notes.Distinct().ToList(), Low = low, High = high,
            };
        }

        /// <summary>The model's record, with these numbers for the new textures.</summary>
        public byte[] Model(IReadOnlyList<int> numbers, byte[] template = null)
        {
            var list = Triangles.Select(t => t.Texture < -1 ? t with { Texture = numbers[-2 - t.Texture] } : t).ToList();
            try { return SappearWriter.Build(list, template); }
            catch (ArgumentException e) { throw new InvalidDataException(e.Message, e); }
        }

        /// <summary>Gathers the pictures a file's materials show.</summary>
        internal sealed class PicturesOfFile
        {
            readonly Func<byte[], Picture> other;
            readonly List<string> notes;
            readonly Dictionary<(int Image, bool Clear), int> known = new();
            public List<PieceTexture> New { get; } = new();

            public PicturesOfFile(Func<byte[], Picture> other, List<string> notes) { this.other = other; this.notes = notes; }

            /// <summary>Whether the game has a texture; null when that is not known.</summary>
            public Func<int, bool> Has { get; init; }

            public void Note(string text) => notes.Add(text);

            /// <summary>The number the faces get for an image of the file, or -1 when it cannot be read.</summary>
            /// <param name="clear">Whether the material lets its clear parts be clear.</param>
            public int Of(int image, string name, byte[] bytes, bool clear)
            {
                if (known.TryGetValue((image, clear), out int number)) return number;
                Picture p = null;
                try { p = PngReader.IsPng(bytes) ? PngReader.Read(bytes) ?? other?.Invoke(bytes) : other?.Invoke(bytes); }
                catch (InvalidDataException) { }
                if (p == null) { notes.Add($"The picture {name} cannot be read: save it as PNG. Its faces have a plain colour"); return known[(image, clear)] = -1; }
                var (w, h) = TextureWriter.SizeFor(p.Width, p.Height);
                var px = TextureWriter.Resize(p.Rgba, p.Width, p.Height, w, h);
                bool any = false;
                for (int i = 3; i < px.Length; i += 4) { if (!clear) px[i] = 255; any |= px[i] >= 128; }
                if (!any) { notes.Add($"The picture {name} is clear all over. Its faces have a plain colour"); return known[(image, clear)] = -1; }
                New.Add(new PieceTexture(name, 0, new Picture(w, h, px), (p.Width, p.Height)));
                return known[(image, clear)] = -1 - New.Count;
            }
        }
    }

    /// <summary>A piece of the user's own in this game: its numbers, and the file it came from.</summary>
    /// <param name="Was">The values the type had before, and <paramref name="WasName"/> its name's record, for taking the piece out again.</param>
    public sealed record OwnPiece(int Type, int Model, int[] Textures, string Name, int Like, string Source, int[] Was = null, byte[] WasName = null);

    /// <summary>The pieces of the user's own, kept in a file of the editor's in the game's folder. Shared by every map's editor.</summary>
    public sealed class OwnPieces
    {
        public const string FileName = "u9editor-pieces.json";
        readonly string path;
        public ImmutableList<OwnPiece> All { get; internal set; } = ImmutableList<OwnPiece>.Empty;

        public OwnPieces(string gameRoot)
        {
            path = System.IO.Path.Combine(gameRoot, FileName);
            try
            {
                if (File.Exists(path) && JsonSerializer.Deserialize<OwnPiece[]>(File.ReadAllText(path)) is { } kept)
                    All = kept.Where(p => p is { Type: > 0, Model: > 0, Textures: not null }).ToImmutableList();
            }
            catch (JsonException) { }
        }

        public OwnPiece Of(int type) => All.Find(p => p.Type == type);

        internal string Save() { SafeFiles.WriteText(path, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true })); return path; }
    }

    public sealed partial class MapEditor
    {
        /// <summary>The game's textures, for adding to them; null when the game has none.</summary>
        public TextureStore TextureFile { get; set; }
        public OwnPieces Pieces { get; set; }
        /// <summary>The types on any map of the game: asked before undoing takes a piece away.</summary>
        public Func<IReadOnlySet<int>> TypesInUse { get; set; }

        /// <summary>The list of own pieces changed, by an edit, undo or redo.</summary>
        public event Action PiecesEdited;

        long texturesSavedAt, piecesSavedAt;
        long TexturesTop => TopTouching(s => s.Textures != null);
        long PiecesTop => TopTouching(s => s.Pieces != null);
        public bool TexturesChanged => TexturesTop != texturesSavedAt;
        public bool PiecesChanged => PiecesTop != piecesSavedAt;

        /// <summary>A number out of the free ones, by the piece's name: two mods made apart then seldom take the same.</summary>
        static IEnumerable<int> InTurn(IReadOnlyList<int> free, string name)
        {
            uint h = 2166136261;
            foreach (char c in name) h = (h ^ c) * 16777619;
            for (int i = 0; i < free.Count; i++) yield return free[(int)((h + i) % (uint)free.Count)];
        }

        /// <summary>The types the game leaves empty: no name, no model, and on no map.</summary>
        public List<int> FreeTypes(IReadOnlySet<int> onMaps) => Enumerable.Range(512, Math.Max(0, Types.Loaded - 512))
            .Where(t => Types[t].DefaultModel <= 0 && TypeCatalog.Called(t, TypeNames[t]) == null && !onMaps.Contains(t)).ToList();

        void NeedPieceFiles()
        {
            if (Types == null || TypeNames == null || ModelFile == null || TextureFile == null || Pieces == null) throw new InvalidOperationException("This game folder lacks the files of types, names, models or textures.");
        }

        /// <summary>Adds a piece as a new type with a model and textures of its own; one undo step, saved with the maps.</summary>
        /// <param name="like">The type it behaves like: a wall, a door, a thing to pick up.</param>
        /// <param name="onMaps">The types on any map of the game.</param>
        public OwnPiece AddPiece(PieceFile file, string name, int like, string source, IReadOnlySet<int> onMaps)
        {
            NeedPieceFiles();
            name = Checked(name, TypeNames.MaxName);
            if (name.Length == 0) throw new InvalidOperationException("The piece needs a name.");
            if (Pieces.All.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException($"There is a piece called {name} already.");
            if (like < 512 || like >= Types.Loaded || Types[like].DefaultModel <= 0) throw new InvalidOperationException($"It can behave like a type from 512 to {Types.Loaded - 1} that has a model.");
            int type = InTurn(FreeTypes(onMaps), name).Cast<int?>().FirstOrDefault() ?? throw new InvalidOperationException("The game has no free type left.");
            int model = InTurn(Enumerable.Range(1, Math.Min(ModelFile.Count, ModelBounds.Models) - 1).Where(m => !ModelFile.Has(m)).ToList(), name).Cast<int?>().FirstOrDefault() ?? throw new InvalidOperationException("The game has no free model left.");
            var (textures, step) = PlanTextures(file, name, Array.Empty<int>());
            textures = WithShared(textures, file, null);
            var fields = Enum.GetValues<TypeField>().Select(f => (type, f, Types.Get(type, f), f == TypeField.DefaultModel ? model : Types.Get(like, f))).Where(c => c.Item3 != c.Item4).ToList();
            var piece = new OwnPiece(type, model, textures, name, like, source, Enum.GetValues<TypeField>().Select(f => Types.Get(type, f)).ToArray(), TypeNames.Record(type));
            return Put(new Step
            {
                Description = $"add piece {name}", Textures = step, Model = (model, ModelFile.Read(model), file.Model(textures)), Types = fields,
                TypeName = (type, TypeNames.Record(type), TypeNames.Renamed(type, name)), Pieces = (Pieces.All, Pieces.All.Add(piece)),
            }, piece);
        }

        /// <summary>Takes a piece's file in again: every object of it changes. One undo step.</summary>
        public OwnPiece UpdatePiece(OwnPiece piece, PieceFile file, string source)
        {
            NeedPieceFiles();
            if (!Pieces.All.Contains(piece)) throw new InvalidOperationException("That piece is not in this game any more.");
            // what another piece shows as well stays as it is
            var others = Pieces.All.Where(p => p != piece).SelectMany(p => p.Textures).ToHashSet();
            var (textures, step) = PlanTextures(file, piece.Name, piece.Textures.Where(t => !others.Contains(t) && !file.OfGame.Contains(t)).ToArray());
            byte[] before = ModelFile.Read(piece.Model), after = file.Model(textures, before);
            var now = piece with { Textures = WithShared(textures, file, piece), Source = source };
            return Put(new Step { Description = $"update piece {piece.Name}", Textures = step, Model = (piece.Model, before, after), Pieces = (Pieces.All, Pieces.All.Replace(piece, now)) }, now);
        }

        /// <summary>Takes a piece out of the game and frees its numbers; no object of it may be left. One undo step.</summary>
        public void RemovePiece(OwnPiece piece, IReadOnlySet<int> onMaps)
        {
            NeedPieceFiles();
            if (!Pieces.All.Contains(piece)) throw new InvalidOperationException("That piece is not in this game any more.");
            if (onMaps.Contains(piece.Type)) throw new InvalidOperationException($"There are still objects of {piece.Name} on a map. Delete them first: Find lists type {piece.Type}.");
            var others = Pieces.All.Where(p => p != piece).SelectMany(p => p.Textures).ToHashSet();
            var fields = Enum.GetValues<TypeField>().Select((f, i) => (piece.Type, f, Types.Get(piece.Type, f), piece.Was is { } was && i < was.Length ? was[i] : f == TypeField.DefaultModel ? 0 : Types.Get(piece.Type, f))).Where(c => c.Item3 != c.Item4).ToList();
            Put(new Step
            {
                Description = $"take out piece {piece.Name}", Textures = piece.Textures.Where(t => !others.Contains(t)).Select(t => (t, TextureFile.Records(t), TextureRecords.None)).ToList(),
                Model = (piece.Model, ModelFile.Read(piece.Model), null), Types = fields, TypeName = (piece.Type, TypeNames.Record(piece.Type), piece.WasName), Pieces = (Pieces.All, Pieces.All.Remove(piece)),
            }, piece);
        }

        /// <summary>
        /// A piece's textures: its new ones first, then those of own pieces that its file names by number, as one exported from here
        /// does. Listed with each piece that shows them, they go only when the last of these does.
        /// </summary>
        int[] WithShared(int[] made, PieceFile file, OwnPiece piece)
        {
            var own = Pieces.All.SelectMany(p => p.Textures).Concat(piece?.Textures ?? Array.Empty<int>()).ToHashSet();
            return made.Concat(file.OfGame.Where(own.Contains)).Distinct().ToArray();
        }

        OwnPiece Put(Step step, OwnPiece piece)
        {
            CheckCurrent(step, undoing: false);
            if (step.Textures.Count == 0) step.Textures = null;
            undo.Add(step);
            redo.Clear();
            DoAgain(step);
            return piece;
        }

        /// <summary>The numbers of a file's new textures, and the changes that put them there; those it had before are used again first.</summary>
        (int[] Numbers, List<(int, TextureRecords, TextureRecords)> Changes) PlanTextures(PieceFile file, string name, int[] had)
        {
            var changes = new List<(int, TextureRecords, TextureRecords)>();
            if (file.New.Count == 0 && had.Length == 0) return (Array.Empty<int>(), changes);
            if (TextureFile.WhyNot is string no) throw new InvalidOperationException(no);
            var made = file.New.Select(t => TextureWriter.Build(t.Picture.Rgba, t.Picture.Width, t.Picture.Height, TextureFile.Palette)).ToList();
            var numbers = new int[made.Count];
            var left = had.Select(n => (Number: n, Records: TextureFile.Records(n))).ToList();
            for (int i = 0; i < made.Count; i++)
                if (left.FindIndex(l => l.Records.Same(made[i])) is >= 0 and int at) { numbers[i] = left[at].Number; left.RemoveAt(at); }
            IEnumerator<int> free = null;
            for (int i = 0; i < made.Count; i++)
            {
                if (numbers[i] != 0) continue;
                if (left.Count > 0) { numbers[i] = left[0].Number; changes.Add((left[0].Number, left[0].Records, made[i])); left.RemoveAt(0); continue; }
                free ??= InTurn(TextureFile.Free(), name).GetEnumerator();
                if (!free.MoveNext()) throw new InvalidOperationException("The game has no free textures left.");
                numbers[i] = free.Current;
                changes.Add((numbers[i], TextureFile.Records(numbers[i]), made[i]));
            }
            foreach (var l in left) changes.Add((l.Number, l.Records, TextureRecords.None));
            return (numbers, changes);
        }
    }
}
