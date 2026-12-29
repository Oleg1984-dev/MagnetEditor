using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

public sealed class TemplateConfig
{
    public string name { get; set; }
    public float paperWidthMm { get; set; }
    public float paperHeightMm { get; set; }
    public string shape { get; set; }
    public float cutWidthMm { get; set; }
    public float cutHeightMm { get; set; }
    public float cornerRadiusMm { get; set; }
    public float guideInsetMm { get; set; }
    public float captionGapMm { get; set; }
    public float centerXMm { get; set; }
    public float centerYMm { get; set; }

    public TemplateConfig()
    {
        guideInsetMm = 3;
        captionGapMm = 2;
    }

    public RectangleF Paper
    {
        get { return new RectangleF(0, 0, paperWidthMm, paperHeightMm); }
    }

    public RectangleF Cut
    {
        get { return new RectangleF(centerXMm - cutWidthMm / 2, centerYMm - cutHeightMm / 2, cutWidthMm, cutHeightMm); }
    }

    public RectangleF Guide
    {
        get { return RectangleF.Inflate(Cut, -guideInsetMm, -guideInsetMm); }
    }

    public GraphicsPath CutPath(float inset = 0)
    {
        var path = new GraphicsPath();
        var r = RectangleF.Inflate(Cut, -inset, -inset);
        float radius = Math.Max(0, cornerRadiusMm - inset);
        if (r.Width <= 0 || r.Height <= 0) return path;
        if (shape == "circle") path.AddEllipse(r);
        else if (radius > 0)
        {
            float d = 2 * radius;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
        }
        else path.AddRectangle(r);
        return path;
    }

    internal void Validate()
    {
        if (String.IsNullOrWhiteSpace(name) ||
            !Positive(paperWidthMm) || !Positive(paperHeightMm) ||
            !Positive(cutWidthMm) || !Positive(cutHeightMm) ||
            !Positive(centerXMm) || !Positive(centerYMm) ||
            (shape != "rectangle" && shape != "circle") ||
            (shape == "circle" && Math.Abs(cutWidthMm - cutHeightMm) > 0.001f) ||
            (shape == "rectangle" && (Single.IsNaN(cornerRadiusMm) || cornerRadiusMm < 0 ||
                cornerRadiusMm > Math.Min(cutWidthMm, cutHeightMm) / 2)) ||
            Single.IsNaN(guideInsetMm) || guideInsetMm < 0 ||
            guideInsetMm >= Math.Min(cutWidthMm, cutHeightMm) / 2 ||
            Single.IsNaN(captionGapMm) || Single.IsInfinity(captionGapMm) || captionGapMm < 0 ||
            !Paper.Contains(Cut))
            throw new InvalidDataException("Проверьте размеры и форму в config.json: " + name);
    }

    static bool Positive(float value)
    {
        return value > 0 && !Single.IsInfinity(value) && !Single.IsNaN(value);
    }
}

public sealed class EditorConfig
{
    public bool phoneUploadEnabled { get; set; }
    public string[] stickerCategories { get; set; }
    public TemplateConfig[] templates { get; set; }

    internal static EditorConfig Load(string folder)
    {
        var config = new JavaScriptSerializer().Deserialize<EditorConfig>(
            File.ReadAllText(Path.Combine(folder, "config.json")));
        if (config == null || config.templates == null || config.templates.Length != 3)
            throw new InvalidDataException("В config.json должно быть ровно три шаблона.");
        foreach (var template in config.templates)
        {
            if (template == null) throw new InvalidDataException("Пустой шаблон в config.json.");
            template.Validate();
        }
        return config;
    }
}

internal sealed class ImageLibrary : IDisposable
{
    public readonly List<Bitmap> Backgrounds = new List<Bitmap>();
    public readonly List<Bitmap> Stickers = new List<Bitmap>();
    public readonly List<string> Errors = new List<string>();

    public readonly List<Bitmap> Photos = new List<Bitmap>();
    public readonly SortedDictionary<int,string> Categories = new SortedDictionary<int,string>();
    readonly Dictionary<string,long> seen = new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    readonly string photos;
    public readonly string AiFolder;

    static readonly string[] extensions = { ".png", ".jpg", ".jpeg" };

    public ImageLibrary(string folder, string photoDirectory = null)
    {
        AiFolder = Path.GetFullPath(Path.Combine(folder,"AI"));
        photos = Path.GetFullPath(photoDirectory ?? Path.Combine(folder, "Photos"));
        RefreshPhotos();
        Load(Path.Combine(folder, "Backgrounds"), Backgrounds);
        string root = Path.Combine(folder, "Stickers");
        if (!Directory.Exists(root)) { Errors.Add("Нет папки Stickers"); return; }
        var order = EditorConfig.Load(folder).stickerCategories ?? new string[0];
        foreach (var dir in Directory.GetDirectories(root).OrderBy(d => {
            int rank = Array.FindIndex(order, n => String.Equals(n, Path.GetFileName(d), StringComparison.OrdinalIgnoreCase));
            return rank < 0 ? Int32.MaxValue : rank;
        }).ThenBy(d => d, StringComparer.CurrentCultureIgnoreCase))
            AddGroup(dir, Path.GetFileName(dir));
        AddGroup(root, "Другие");
    }

    void AddGroup(string dir, string name)
    {
        int start = Stickers.Count;
        Load(dir, Stickers);
        if (Stickers.Count > start) Categories.Add(start, name);
    }

    public void RefreshPhotos()
    {
        if (!Directory.Exists(photos)) return;
        try { Load(photos, Photos); }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
    }

    public bool DeleteVisitorPhotos()
    {
        try
        {
            if (Directory.Exists(photos))
            {
                if ((File.GetAttributes(photos) & FileAttributes.ReparsePoint) != 0) return false;
                // The phone holds this file open while receiving and publishing a photo.
                using (File.Open(Path.Combine(photos, ".upload.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None))
                {
                    foreach (string file in Directory.GetFiles(photos))
                    {
                        if (!extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
                        File.Delete(file);
                    }
                }
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        foreach (var image in Photos) image.Dispose();
        Photos.Clear();
        seen.Clear();
        return true;
    }

    Bitmap Decode(string file)
    {
        using (var source = Image.FromFile(file))
        {
            double scale = Math.Min(1, 2400.0 / Math.Max(source.Width, source.Height));
            return new Bitmap(source, Math.Max(1,(int)(source.Width*scale)), Math.Max(1,(int)(source.Height*scale)));
        }
    }

    void Load(string folder, List<Bitmap> target)
    {
        if (!Directory.Exists(folder))
        {
            Errors.Add("Нет папки " + Path.GetFileName(folder));
            return;
        }
        foreach (string file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (!extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;
            try
            {
                long stamp = File.GetLastWriteTimeUtc(file).Ticks;
                long prior;
                if (target == Photos && seen.TryGetValue(file, out prior) && (prior == -1 || prior == stamp)) continue;
                if (target == Photos) seen[file] = stamp;
                target.Add(Decode(file));
                if (target == Photos) seen[file] = -1;
            }
            catch (Exception ex)
            {
                Errors.Add(Path.GetFileName(file) + ": " + ex.Message);
            }
        }
    }

    public void Dispose()
    {
        foreach (var image in Photos.Concat(Backgrounds).Concat(Stickers)) image.Dispose();
    }
}

internal sealed class Sticker
{
    public Bitmap Image;
    public PointF Center;
    public float Height;

    public RectangleF Bounds
    {
        get
        {
            float width = Height * Image.Width / Image.Height;
            return new RectangleF(Center.X - width / 2, Center.Y - Height / 2, width, Height);
        }
    }
}

internal sealed class Composition
{
    public TemplateConfig Template { get; private set; }
    public Bitmap Background { get; private set; }
    public bool IsPhoto { get; private set; }
    public float PhotoScale { get; private set; }
    PointF photoOffset;

    public void SetBackground(Bitmap image, bool isPhoto)
    {
        Background = image;
        IsPhoto = isPhoto;
        PhotoScale = 1;
        photoOffset = PointF.Empty;
    }

    public RectangleF PhotoBounds
    {
        get
        {
            var fit = Cover(Background, Template.Cut);
            float w = fit.Width * PhotoScale, h = fit.Height * PhotoScale;
            return new RectangleF(Template.centerXMm + photoOffset.X - w/2,
                Template.centerYMm + photoOffset.Y - h/2, w, h);
        }
    }

    public void MovePhoto(float x, float y)
    {
        var bounds = PhotoBounds;
        float dx = Math.Max(0,(bounds.Width - Template.cutWidthMm)/2);
        float dy = Math.Max(0,(bounds.Height - Template.cutHeightMm)/2);
        photoOffset = new PointF(Math.Max(-dx,Math.Min(dx,x)), Math.Max(-dy,Math.Min(dy,y)));
    }

    public void ZoomPhoto(int delta)
    {
        float old = PhotoScale;
        PhotoScale = Math.Max(1,Math.Min(6,old*(float)Math.Pow(1.12,delta/120f)));
        MovePhoto(photoOffset.X*PhotoScale/old,photoOffset.Y*PhotoScale/old);
    }

    public void CopyFraming(Composition other)
    {
        IsPhoto = other.IsPhoto;
        PhotoScale = other.PhotoScale;
        photoOffset = other.photoOffset;
    }
    public string Caption = "";
    public Color CaptionColor = Color.Black;
    public readonly List<Sticker> Stickers = new List<Sticker>();

    public Composition(TemplateConfig template, Bitmap background)
    {
        Template = template;
        SetBackground(background,false);
    }

    public void ChangeTemplate(TemplateConfig template)
    {
        float dx = template.centerXMm - Template.centerXMm;
        float dy = template.centerYMm - Template.centerYMm;
        foreach (var sticker in Stickers)
            sticker.Center = new PointF(sticker.Center.X + dx, sticker.Center.Y + dy);
        float oldWidth = IsPhoto ? PhotoBounds.Width : 1;
        Template = template;
        if (IsPhoto)
        {
            float ratio = PhotoBounds.Width / oldWidth;
            MovePhoto(photoOffset.X*ratio,photoOffset.Y*ratio);
        }
    }

    public Sticker Add(Bitmap image, PointF center)
    {
        var sticker = new Sticker { Image = image, Center = center };
        float widthAsHeight = Template.cutWidthMm * image.Height / image.Width;
        sticker.Height = Math.Min(Template.cutHeightMm, widthAsHeight) * 0.65f;
        Move(sticker, center);
        Stickers.Add(sticker);
        return sticker;
    }

    public Sticker AddAtCenter(Bitmap image)
    {
        return Add(image, new PointF(Template.centerXMm, Template.centerYMm));
    }

    public void Move(Sticker sticker, PointF center)
    {
        sticker.Center = new PointF(
            Math.Max(0, Math.Min(Template.paperWidthMm, center.X)),
            Math.Max(0, Math.Min(Template.paperHeightMm, center.Y)));
    }

    public void Resize(Sticker sticker, int wheelDelta)
    {
        float maximum = Math.Max(Template.paperWidthMm, Template.paperHeightMm) * 2;
        float minimum = Math.Min(3, maximum);
        sticker.Height = Math.Max(minimum, Math.Min(maximum,
            sticker.Height * (float)Math.Pow(1.12, wheelDelta / 120.0)));
    }

    public Sticker Hit(PointF mm)
    {
        for (int i = Stickers.Count - 1; i >= 0; i--)
        {
            var sticker = Stickers[i];
            var b = sticker.Bounds;
            if (!b.Contains(mm)) continue;
            int x = Math.Min(sticker.Image.Width - 1, (int)((mm.X - b.X) / b.Width * sticker.Image.Width));
            int y = Math.Min(sticker.Image.Height - 1, (int)((mm.Y - b.Y) / b.Height * sticker.Image.Height));
            if (sticker.Image.GetPixel(x, y).A > 16) return sticker;
        }
        return null;
    }

    public static RectangleF Cover(Image image, RectangleF area)
    {
        float scale = Math.Max(area.Width / image.Width, area.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        return new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    public static void DrawBackground(Graphics g, Image image, RectangleF area)
    {
        DrawImageAt(g,image,Cover(image,area));
    }

    static void DrawImageAt(Graphics g, Image image, RectangleF target)
    {
        var corners = new[] { new PointF(target.Left, target.Top), new PointF(target.Right, target.Top),
            new PointF(target.Left, target.Bottom) };
        using (var attributes = new ImageAttributes())
        {
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image, corners, new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, attributes);
        }
    }

    // Both screen and printer use the same physical sheet coordinates.
    public void Draw(Graphics g, RectangleF area, bool showCut, Sticker selected)
    {
        var state = g.Save();
        g.TranslateTransform(area.X, area.Y);
        g.ScaleTransform(area.Width / Template.paperWidthMm, area.Height / Template.paperHeightMm);
        g.SetClip(Template.Paper, CombineMode.Intersect);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillRectangle(Brushes.White, Template.Paper);
        if (IsPhoto) DrawImageAt(g,Background,PhotoBounds);
        else if (Background != null) DrawBackground(g, Background, Template.Paper);
        foreach (var sticker in Stickers) g.DrawImage(sticker.Image, sticker.Bounds);
        CaptionLayout.Draw(g, Template, Caption, CaptionColor);
        if (showCut)
        {
            using (var cut = Template.CutPath())
            using (var outside = new Region(Template.Paper))
            using (var shade = new SolidBrush(Color.FromArgb(150, 25, 30, 45)))
            using (var outline = new Pen(Color.White, 0.35f))
            {
                outside.Exclude(cut);
                g.FillRegion(shade, outside);
                g.DrawPath(outline, cut);
            }
            using (var guide = Template.CutPath(Template.guideInsetMm))
            using (var shadow = new Pen(Color.FromArgb(180, 0, 0, 0), 0.65f))
            using (var dash = new Pen(Color.White, 0.35f))
            {
                shadow.DashPattern = new[] { 3f, 3f };
                dash.DashPattern = new[] { 5.57f, 5.57f };
                g.DrawPath(shadow, guide);
                g.DrawPath(dash, guide);
            }
            if (selected != null)
            {
                using (var pen = new Pen(Color.FromArgb(255, 150, 35), 0.6f))
                {
                    pen.DashStyle = DashStyle.Dash;
                    g.DrawRectangle(pen, selected.Bounds.X, selected.Bounds.Y,
                        selected.Bounds.Width, selected.Bounds.Height);
                }
            }
        }
        g.Restore(state);
    }
}

internal static class CaptionLayout
{
    const float ReferenceEm = 100;
    const float MaxEmMm = 5.2f;

    public static void Draw(Graphics g, TemplateConfig template, string text, Color color)
    {
        if (String.IsNullOrWhiteSpace(text)) return;
        using (var path = Create(template, text.Trim()))
        using (var brush = new SolidBrush(color))
            if (path.PointCount > 0) g.FillPath(brush, path);
    }

    internal static GraphicsPath Create(TemplateConfig template, string text)
    {
        var result = new GraphicsPath();
        if (String.IsNullOrWhiteSpace(text)) return result;
        using (var preferred = new Font("Segoe UI Semibold", ReferenceEm, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var fallback = new Font("Segoe UI", ReferenceEm, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            var font = preferred.Name.Equals("Segoe UI Semibold", StringComparison.OrdinalIgnoreCase) ? preferred : fallback;
            using (var family = font.FontFamily)
            using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                if (template.shape == "circle") AddArc(result, template, text, family, font.Style, format);
                else AddLine(result, template, text, family, font.Style, format);
            }
        }
        return result;
    }

    static void AddLine(GraphicsPath result, TemplateConfig template, string text, FontFamily family,
        FontStyle style, StringFormat format)
    {
        var guide = template.Guide;
        float gap = template.captionGapMm;
        float radius = Math.Max(0, template.cornerRadiusMm - template.guideInsetMm);
        var area = RectangleF.Inflate(guide, -Math.Max(radius, gap), -gap);
        if (area.Width <= 0 || area.Height <= 0) return;
        result.AddString(text, family, (int)style, ReferenceEm, PointF.Empty, format);
        if (result.PointCount == 0) return;
        var bounds = result.GetBounds();
        float scale = Math.Min(MaxEmMm / ReferenceEm,
            Math.Min(area.Width / bounds.Width, area.Height / bounds.Height));
        using (var transform = new Matrix())
        {
            transform.Translate(-bounds.Left - bounds.Width / 2, -bounds.Bottom, MatrixOrder.Append);
            transform.Scale(scale, scale, MatrixOrder.Append);
            transform.Translate(template.centerXMm, area.Bottom, MatrixOrder.Append);
            result.Transform(transform);
        }
    }

    // At the bottom of the circle the baseline follows the arc left to right,
    // with letter tops pointing toward the center of the badge.
    static void AddArc(GraphicsPath result, TemplateConfig template, string text, FontFamily family,
        FontStyle style, StringFormat format)
    {
        float innerRadius = template.Guide.Width / 2;
        float radius = innerRadius - template.captionGapMm;
        if (radius <= 0) return;
        const float tracking = ReferenceEm * .07f;
        const float halfSweep = 65f * (float)Math.PI / 180;
        var glyphs = new List<GraphicsPath>();
        var widths = new List<float>();
        try
        {
            float totalWidth = 0, bottom = 0, maxWidth = 0;
            var elements = StringInfo.GetTextElementEnumerator(text);
            while (elements.MoveNext())
            {
                string element = elements.GetTextElement();
                var glyph = new GraphicsPath();
                glyphs.Add(glyph);
                if (!String.IsNullOrWhiteSpace(element))
                    glyph.AddString(element, family, (int)style, ReferenceEm, PointF.Empty, format);
                var bounds = glyph.GetBounds();
                float width = glyph.PointCount == 0 ? ReferenceEm * .32f : bounds.Width + tracking;
                widths.Add(width);
                totalWidth += width;
                bottom = Math.Max(bottom, bounds.Bottom);
                maxWidth = Math.Max(maxWidth, width);
            }
            if (totalWidth <= 0) return;
            float scale = Math.Min(MaxEmMm / ReferenceEm, radius * 2 * halfSweep / totalWidth);
            scale = Math.Min(scale, radius * .3f / Math.Max(ReferenceEm, maxWidth));
            // The outside corners of a tangent glyph also stay inside the text margin.
            float halfGlyphWidth = maxWidth * scale / 2;
            radius = (float)Math.Sqrt(radius * radius - halfGlyphWidth * halfGlyphWidth);
            scale = Math.Min(scale, radius * 2 * halfSweep / totalWidth);
            float advance = -totalWidth / 2;
            for (int i = 0; i < glyphs.Count; i++)
            {
                var glyph = glyphs[i];
                float width = widths[i];
                if (glyph.PointCount > 0)
                {
                    float angle = (advance + width / 2) * scale / radius;
                    var bounds = glyph.GetBounds();
                    using (var transform = new Matrix())
                    {
                        transform.Translate(-bounds.Left - bounds.Width / 2, -bottom, MatrixOrder.Append);
                        transform.Scale(scale, scale, MatrixOrder.Append);
                        transform.Rotate(-angle * 180 / (float)Math.PI, MatrixOrder.Append);
                        transform.Translate(template.centerXMm + radius * (float)Math.Sin(angle),
                            template.centerYMm + radius * (float)Math.Cos(angle), MatrixOrder.Append);
                        glyph.Transform(transform);
                    }
                    result.AddPath(glyph, false);
                }
                advance += width;
            }
        }
        finally
        {
            foreach (var glyph in glyphs) glyph.Dispose();
        }
    }
}

// Printing owns independent image copies so the editor can be repainted safely.
internal sealed class PrintSnapshot : IDisposable
{
    readonly Dictionary<Bitmap, Bitmap> images = new Dictionary<Bitmap, Bitmap>();
    public readonly Composition Document;

    public PrintSnapshot(Composition original)
    {
        try
        {
            Document = new Composition(original.Template, Copy(original.Background));
            Document.CopyFraming(original);
            Document.Caption = original.Caption;
            Document.CaptionColor = original.CaptionColor;
            foreach (var sticker in original.Stickers)
                Document.Stickers.Add(new Sticker { Image = Copy(sticker.Image), Center = sticker.Center, Height = sticker.Height });
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    Bitmap Copy(Bitmap image)
    {
        if (image == null) return null;
        Bitmap result;
        if (!images.TryGetValue(image, out result))
        {
            result = new Bitmap(image);
            images.Add(image, result);
        }
        return result;
    }

    public void Dispose()
    {
        foreach (var image in images.Values) image.Dispose();
    }
}
