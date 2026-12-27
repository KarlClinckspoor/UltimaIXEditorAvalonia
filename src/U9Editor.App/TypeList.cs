using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using U9.Formats.Bitmaps;
using U9.Formats.Flx;
using U9Editor.Core;

namespace U9Editor.App
{
    /// <summary>An object type in the lists of types.</summary>
    public sealed class TypeItem
    {
        public int Type, Model;
        public string Name;
        public TypeCategory Category;
        /// <summary>How many the open map has.</summary>
        public int Here;
        /// <summary>The type's name, that of an invisible helper, or null.</summary>
        public string Called => Name ?? TypeCatalog.HelperName(Type);
        public override string ToString() => $"{Type,5}  {Called ?? "(no name)"}" + (Here > 0 ? $"  ({Here} here)" : "");

        /// <summary>The items of a kind (null: all) whose name or number fits a text, those on the open map first.</summary>
        public static List<TypeItem> Filter(IEnumerable<TypeItem> all, string text, TypeCategory? kind)
        {
            string q = text?.Trim() ?? "";
            var list = all.Where(t => kind == null || t.Category == kind);
            if (q.Length > 0)
                list = int.TryParse(q, out _)
                    ? list.Where(t => t.Type.ToString().StartsWith(q, StringComparison.Ordinal))
                    : list.Where(t => t.Called != null && t.Called.Contains(q, StringComparison.OrdinalIgnoreCase));
            return list.OrderByDescending(t => t.Here > 0).ThenBy(t => t.Type).ToList();
        }
    }

    /// <summary>
    /// Small pictures of models for lists. They are drawn in the background, with file handles of their own, when a row comes into
    /// view, and kept.
    /// </summary>
    public sealed class ModelPictures : IDisposable
    {
        public const int Size = 40;
        readonly string sappear, bitmap16;
        readonly Dictionary<int, WriteableBitmap> done = new();     // null: the model has no picture
        readonly List<(int Model, Image Picture)> wanted = new();
        bool busy, disposed;

        public ModelPictures(string staticFolder)
        {
            string Find(string name) => Directory.EnumerateFiles(staticFolder, name, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault();
            sappear = Find("sappear.flx");
            bitmap16 = Find("bitmap16.flx");
        }

        /// <summary>Puts the model's picture into an image, now or when it is drawn.</summary>
        public void Show(int model, Image picture)
        {
            if (model <= 0 || sappear == null || disposed) return;
            if (done.TryGetValue(model, out var ready)) { picture.Source = ready; return; }
            lock (wanted) wanted.Add((model, picture));
            // a row scrolled away before its turn does not need one
            picture.DetachedFromVisualTree += (s, e) => { lock (wanted) wanted.RemoveAll(w => w.Picture == picture); };
            if (!busy) { busy = true; Task.Run(Draw); }
        }

        void Draw()
        {
            try
            {
                using var sap = FlxArchive.Open(sappear);
                using var bmps = bitmap16 != null ? FlxArchive.Open(bitmap16) : null;
                var textures = new Dictionary<(int, int), BitmapFrame>();
                while (!disposed)
                {
                    int model;
                    lock (wanted)
                    {
                        if (wanted.Count == 0) break;
                        model = wanted[0].Model;
                    }
                    byte[] px = null;
                    try { px = ModelThumbnail.Render(model < sap.Count ? sap.Read(model) : null, b => bmps != null && b < bmps.Count ? bmps.Read(b) : null, Size, textures); }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException) { }
                    if (textures.Count > 400) textures.Clear();
                    List<Image> rows;
                    lock (wanted)
                    {
                        rows = wanted.Where(w => w.Model == model).Select(w => w.Picture).ToList();
                        wanted.RemoveAll(w => w.Model == model);
                    }
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!done.TryGetValue(model, out var bmp)) done[model] = bmp = px == null ? null : MainWindow.ToBitmap(px, Size);
                        foreach (var r in rows) r.Source = bmp;
                    });
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { }
            Dispatcher.UIThread.Post(() =>
            {
                busy = false;
                bool more;
                lock (wanted) more = wanted.Count > 0;
                if (more && !disposed) { busy = true; Task.Run(Draw); }
            });
        }

        public void Dispose() { disposed = true; lock (wanted) wanted.Clear(); }

        /// <summary>A row of a type list: its picture, number and name.</summary>
        public static FuncDataTemplate<TypeItem> Rows(Func<ModelPictures> pictures) => new((t, _) =>
        {
            if (t == null) return new TextBlock();
            var picture = new Image { Width = 32, Height = 32 };
            pictures()?.Show(t.Model, picture);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(picture);
            row.Children.Add(new TextBlock { Text = t.ToString(), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            return row;
        });

        /// <summary>The choices of a box that picks a kind of type: everything first.</summary>
        public static List<string> KindNames() => new[] { "Every kind" }.Concat(TypeCatalog.Categories.Select(c => c.Name)).ToList();
        public static TypeCategory? KindAt(int index) => index > 0 ? TypeCatalog.Categories[index - 1].Category : null;
    }
}
