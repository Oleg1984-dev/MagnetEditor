using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class CollageEditor : Form
{
    internal const int CanvasWidth = 1200, CanvasHeight = 675;
    static readonly Color Ink = Color.FromArgb(25, 38, 63);
    static readonly Color Muted = Color.FromArgb(83, 99, 125);
    static readonly Color Accent = Color.FromArgb(87, 65, 204);
    static readonly Color Surface = Color.FromArgb(245, 244, 251);
    static readonly Color Border = Color.FromArgb(218, 222, 234);
    static readonly Color[] CaptionColors = { Color.Black, Color.White, Color.FromArgb(196, 39, 49),
        Color.FromArgb(240, 130, 32), Color.FromArgb(255, 206, 47), Color.FromArgb(34, 139, 86),
        Color.FromArgb(32, 90, 177), Color.FromArgb(120, 55, 168) };
    internal static readonly RectangleF PaperSpace = new RectangleF(33, 33, 729, 609);
    static readonly RectangleF Panel = new RectangleF(795, 27, 380, 636);
    static readonly RectangleF Catalog = new RectangleF(815, 42, 328, 480);
    static readonly RectangleF ScrollTrack = new RectangleF(1153, 42, 13, 480);
    static readonly RectangleF DeleteButton = new RectangleF(815, 535, 327, 38);
    static readonly RectangleF PrintButton = new RectangleF(815, 580, 327, 42);
    readonly EditorConfig config;
    readonly ImageLibrary library;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
    Composition composition;
    Sticker selected, dragging;
    bool movingPhoto;
    static readonly RectangleF PhotoMinus = new RectangleF(104,621,42,42);
    static readonly RectangleF PhotoPlus = new RectangleF(155,621,42,42);
    static readonly RectangleF PhotoReset = new RectangleF(564,621,198,42);
    readonly TextBox captionInput = new TextBox { AutoSize = false, BorderStyle = BorderStyle.FixedSingle,
        TabStop = false, Visible = false, ForeColor = Ink, BackColor = Color.White };
    Font captionInputFont;
    PointF mouse, grabOffset;
    int remaining;
    int photoTick;
    float scrollOffset, scrollGrabOffset;
    bool exit, cooldownError, scrolling;
    float scale = 1, ox, oy;
    Task<string> printTask;
    string status = "";

    public CollageEditor(EditorConfig config, ImageLibrary library)
    {
        this.config = config;
        this.library = library;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        WindowState = FormWindowState.Maximized;
        BackColor = Surface;
        Text = "Мастерская коллажа";
        composition = new Composition(config.templates[0], library.Backgrounds.Count == 0 ? null : library.Backgrounds[0]);
        Controls.Add(captionInput);
        captionInput.TextChanged += (s, e) => { composition.Caption = captionInput.Text; Invalidate(); };
        captionInput.MouseWheel += (s, e) =>
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            HandleWheel(ToCanvas(PointToClient(captionInput.PointToScreen(e.Location))), e.Delta);
            Invalidate();
        };
        if (library.Errors.Count > 0) status = "Некоторые изображения не удалось загрузить.";
        timer.Tick += (s, e) => {
            PollPhone();
            PollCut();
            UpdatePrintState();
            if ((!DialogOpen || phoneDialog) && ++photoTick == 10)
            {
                photoTick = 0;
                int count = library.Photos.Count;
                library.RefreshPhotos();
                if (library.Photos.Count > count && !scrolling && dragging == null && !movingPhoto && !captionInput.Focused)
                {
                    var last = PhotoCell(library.Photos.Count-1);
                    if (last.Bottom > Catalog.Bottom + scrollOffset || last.Top < Catalog.Top + scrollOffset)
                        SetScroll(last.Top - Catalog.Top - 40);
                }
                UpdateCaptionInputBounds();
            }
            Invalidate();
        };
        UpdatePrintState();
        timer.Start();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.Q))
        {
            exit = true;
            Close();
        }
        if (DialogOpen && keyData == Keys.Escape) { CloseDialog(); return true; }
        return captionInput.Focused ? base.ProcessCmdKey(ref msg, keyData) : true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !exit) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            StopPhone();
            StopCut();
            ClearCuts();
            if (captionInputFont != null) captionInputFont.Dispose();
        }
        base.Dispose(disposing);
    }

    static void Fill(Graphics g, RectangleF r, Color color)
    {
        using (var brush = new SolidBrush(color)) g.FillRectangle(brush, r);
    }

    static void Frame(Graphics g, RectangleF r, Color color, float width = 1)
    {
        using (var pen = new Pen(color, width)) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
    }

    static void Label(Graphics g, string value, RectangleF r, float size, Color color, bool bold = false, bool center = false)
    {
        using (var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(color))
        using (var format = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center })
            g.DrawString(value, font, brush, r, format);
    }

    static void Button(Graphics g, RectangleF r, string label, bool active = true, bool primary = false)
    {
        Fill(g, r, !active ? Border : primary ? Accent : Color.FromArgb(232, 228, 253));
        Label(g, label, r, 20, !active ? Muted : primary ? Color.White : Accent, true, true);
    }

    static RectangleF Fit(float width, float height, RectangleF bounds)
    {
        float factor = Math.Min(bounds.Width / width, bounds.Height / height);
        float w = width * factor, h = height * factor;
        return new RectangleF(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    RectangleF PaperArea
    {
        get { return Fit(composition.Template.paperWidthMm, composition.Template.paperHeightMm, PaperSpace); }
    }

    PointF ToPaper(PointF point)
    {
        RectangleF paper = PaperArea;
        return new PointF((point.X - paper.X) * composition.Template.paperWidthMm / paper.Width,
            (point.Y - paper.Y) * composition.Template.paperHeightMm / paper.Height);
    }

    PointF ToCanvas(Point point)
    {
        return new PointF((point.X - ox) / scale, (point.Y - oy) / scale);
    }

    static RectangleF TemplateCard(int i)
    {
        return new RectangleF(Catalog.X + i * 111, Catalog.Y + 36, 105, 66);
    }

    static int Rows(int count, int columns)
    {
        return Math.Max(1, (count + columns - 1) / columns);
    }

    float BackgroundTop { get { return Catalog.Y + 145; } }
    float PhotoTop { get { return BackgroundTop + Rows(library.Backgrounds.Count,4)*55 + 40; } }
    float CutTop { get { return PhotoTop + (library.Photos.Count == 0 ? 0 : Rows(library.Photos.Count,4)*55 + 36); } }
    float CaptionHeading { get { return CutTop - 36 + (cutouts.Count == 0 ? 0 : Rows(cutouts.Count,3)*94 + 36); } }
    RectangleF CaptionField { get { return new RectangleF(Catalog.X, CaptionHeading + 32, Catalog.Width, 32); } }
    float StickerHeading { get { return CaptionHeading + 98; } }
    float StickerTop { get { return StickerHeading + 36; } }
    float ContentHeight { get { return StickerCell(Math.Max(0,library.Stickers.Count-1)).Bottom + 2 - Catalog.Y; } }
    float MaxScroll { get { return Math.Max(0, ContentHeight - Catalog.Height); } }
    float ThumbHeight { get { return Math.Min(ScrollTrack.Height, Math.Max(32, ScrollTrack.Height * Catalog.Height / ContentHeight)); } }

    RectangleF ScrollThumb
    {
        get
        {
            float top = ScrollTrack.Y;
            if (MaxScroll > 0) top += scrollOffset / MaxScroll * (ScrollTrack.Height - ThumbHeight);
            return new RectangleF(ScrollTrack.X + 2, top, ScrollTrack.Width - 4, ThumbHeight);
        }
    }

    void SetScroll(float offset)
    {
        float next = Math.Max(0, Math.Min(MaxScroll, offset));
        if (scrollOffset == next) return;
        scrollOffset = next;
        UpdateCaptionInputBounds();
    }

    RectangleF CaptionColorCell(int i)
    {
        return new RectangleF(Catalog.X + i * 41, CaptionHeading + 68, 35, 27);
    }

    void UpdateCaptionInputBounds()
    {
        if (scale <= 0 || !IsHandleCreated) return;
        var field = CaptionField;
        field.Offset(0, -scrollOffset);
        bool visible = !DialogOpen && Catalog.Contains(field);
        if (!visible)
        {
            if (captionInput.Visible) captionInput.Hide();
            return;
        }
        var bounds = Rectangle.Round(new RectangleF(ox + field.X * scale, oy + field.Y * scale,
            field.Width * scale, field.Height * scale));
        if (captionInput.Bounds != bounds) captionInput.Bounds = bounds;
        float fontSize = Math.Max(1, 18 * scale);
        if (captionInputFont == null || Math.Abs(captionInputFont.Size - fontSize) > .1f)
        {
            var previous = captionInputFont;
            captionInputFont = new Font("Segoe UI", fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            captionInput.Font = captionInputFont;
            if (previous != null) previous.Dispose();
        }
        if (!captionInput.Visible) captionInput.Show();
    }

    RectangleF BackgroundCell(int i)
    {
        return new RectangleF(Catalog.X + i % 4 * 83, BackgroundTop + i / 4 * 55, 77, 49);
    }

    internal RectangleF PhotoCell(int i)
    {
        var cell = BackgroundCell(i);
        cell.Y += PhotoTop - BackgroundTop;
        return cell;
    }

    RectangleF StickerCell(int i)
    {
        float top = StickerTop;
        int start = 0;
        foreach (var group in library.Categories)
        {
            if (group.Key > i) break;
            if (group.Key > 0) top += Rows(group.Key-start,3)*94 + 36;
            start = group.Key;
        }
        i -= start;
        return new RectangleF(Catalog.X + i % 3 * 111, top + i / 3 * 94, 105, 85);
    }

    void DrawTemplateCard(Graphics g, int index, PointF catalogMouse)
    {
        var template = config.templates[index];
        var card = TemplateCard(index);
        Fill(g, card, Surface);
        var preview = card;
        preview.Inflate(-9, -9);
        var sheet = Fit(template.paperWidthMm, template.paperHeightMm, preview);
        Fill(g, sheet, Color.FromArgb(156, 168, 188));
        var state = g.Save();
        g.TranslateTransform(sheet.X, sheet.Y);
        g.ScaleTransform(sheet.Width / template.paperWidthMm, sheet.Height / template.paperHeightMm);
        using (var cut = template.CutPath()) g.FillPath(Brushes.White, cut);
        g.Restore(state);
        bool current = composition.Template == template;
        bool hovered = Catalog.Contains(mouse) && card.Contains(catalogMouse);
        Frame(g, card, current || hovered ? Accent : Border, current ? 3 : 1);
    }

    void DrawCatalog(Graphics g)
    {
        SetScroll(scrollOffset);
        var state = g.Save();
        g.SetClip(Catalog, CombineMode.Intersect);
        g.TranslateTransform(0, -scrollOffset);
        var catalogMouse = new PointF(mouse.X, mouse.Y + scrollOffset);
        var visible = new RectangleF(Catalog.X, Catalog.Y + scrollOffset, Catalog.Width, Catalog.Height);
        Label(g, "Шаблоны", new RectangleF(Catalog.X, Catalog.Y, Catalog.Width, 32), 22, Ink, true);
        for (int i = 0; i < config.templates.Length; i++)
            if (TemplateCard(i).IntersectsWith(visible)) DrawTemplateCard(g, i, catalogMouse);

        if (library.Photos.Count > 0)
            Label(g, "Фотографии", new RectangleF(Catalog.X, PhotoTop - 36, Catalog.Width, 32), 22, Ink, true);
        for (int i = 0; i < library.Photos.Count; i++)
        {
            var cell = PhotoCell(i);
            if (!cell.IntersectsWith(visible)) continue;
            var image = library.Photos[i];
            var saved = g.Save();
            g.SetClip(cell, CombineMode.Intersect);
            Composition.DrawBackground(g, image, cell);
            g.Restore(saved);
            bool current = composition.Background == image;
            Frame(g, cell, current ? Accent : Border, current ? 4 : 1);
        }
        Label(g, "Фоны", new RectangleF(Catalog.X, BackgroundTop - 36, Catalog.Width, 32), 22, Ink, true);
        for (int i = 0; i < library.Backgrounds.Count; i++)
        {
            var cell = BackgroundCell(i);
            if (!cell.IntersectsWith(visible)) continue;
            var image = library.Backgrounds[i];
            var saved = g.Save();
            g.SetClip(cell, CombineMode.Intersect);
            Composition.DrawBackground(g, image, cell);
            g.Restore(saved);
            bool current = composition.Background == image;
            Frame(g, cell, current ? Accent : Border, current ? 4 : 1);
        }
        if (library.Backgrounds.Count == 0)
            Label(g, "Добавьте изображения в Backgrounds", new RectangleF(Catalog.X, BackgroundTop, Catalog.Width, 49), 16, Muted);

        DrawCutouts(g,visible);
        Label(g, "Надпись", new RectangleF(Catalog.X, CaptionHeading, Catalog.Width, 32), 22, Ink, true);
        Fill(g, CaptionField, Color.White);
        Frame(g, CaptionField, Border);
        if (!String.IsNullOrEmpty(composition.Caption))
        {
            var inputText = CaptionField;
            inputText.Inflate(-5, 0);
            Label(g, composition.Caption, inputText, 18, Ink);
        }
        for (int i = 0; i < CaptionColors.Length; i++)
        {
            var cell = CaptionColorCell(i);
            Fill(g, cell, CaptionColors[i]);
            bool current = composition.CaptionColor.ToArgb() == CaptionColors[i].ToArgb();
            Frame(g, cell, current ? Accent : Border, current ? 3 : 1);
        }

        Label(g, library.Categories.Count == 0 ? "Стикеры" : library.Categories[0], new RectangleF(Catalog.X, StickerHeading, Catalog.Width, 32), 22, Ink, true);
        for (int i = 0; i < library.Stickers.Count; i++)
        {
            var cell = StickerCell(i);
            if (i > 0 && library.Categories.ContainsKey(i))
                Label(g, library.Categories[i], new RectangleF(Catalog.X, cell.Y-36, Catalog.Width, 32), 22, Ink, true);
            if (!cell.IntersectsWith(visible)) continue;
            Fill(g, cell, Surface);
            Frame(g, cell, Catalog.Contains(mouse) && cell.Contains(catalogMouse) ? Accent : Border);
            cell.Inflate(-7, -7);
            var image = library.Stickers[i];
            g.DrawImage(image, Fit(image.Width, image.Height, cell));
        }
        if (library.Stickers.Count == 0)
            Label(g, "Добавьте изображения в Stickers", new RectangleF(Catalog.X, StickerTop, Catalog.Width, 85), 16, Muted);
        g.Restore(state);

        Fill(g, ScrollTrack, Color.FromArgb(237, 238, 245));
        Fill(g, ScrollThumb, MaxScroll > 0 ? Color.FromArgb(170, 177, 195) : Color.FromArgb(218, 222, 234));
    }

    internal RectangleF ZoomButton(bool plus)
    {
        var p = PaperArea;
        var b = selected.Bounds;
        float x = p.X + b.X * p.Width / composition.Template.paperWidthMm;
        float y = p.Y + b.Y * p.Height / composition.Template.paperHeightMm;
        if (y < 43 || (config.phoneUploadEnabled && y < PhoneButton.Bottom+43 && x+82 > PhoneButton.Left && x<PhoneButton.Right)) y += b.Height * p.Height / composition.Template.paperHeightMm + 86;
        return new RectangleF(Math.Max(5,Math.Min(704,x)) + (plus ? 43 : 0), Math.Max(5, Math.Min(632,y-43)),39,38);
    }

    void DrawEditor(Graphics g)
    {
        RectangleF paper = PaperArea;
        Fill(g, new RectangleF(paper.X + 5, paper.Y + 6, paper.Width, paper.Height), Border);
        composition.Draw(g, paper, true, selected);
        Frame(g, paper, Border, 1);
        if (selected != null)
        {
            Button(g, ZoomButton(false), "−", true, true);
            Button(g, ZoomButton(true), "+", true, true);
        }
        Fill(g, Panel, Color.White);
        DrawCatalog(g);
        Fill(g, new RectangleF(Catalog.X, 531, Catalog.Width, 1), Border);
        Button(g, DeleteButton, "Удалить выбранный", selected != null);
        bool ready = printTask == null && remaining == 0 && !cooldownError;
        string title = printTask != null ? "Отправляем…" : remaining > 0 ? "Подождите " + remaining + " с" : "Печать";
        Button(g, PrintButton, title, ready, true);
        Label(g, status, new RectangleF(815, 623, 327, 40), 13, Muted, false, true);

    }

    internal void Render(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        Fill(g, new RectangleF(0, 0, CanvasWidth, CanvasHeight), Surface);
        DrawEditor(g);
        if (composition.IsPhoto)
        {
            Label(g,"Фото",new RectangleF(33,621,70,42),20,Ink,true);
            Button(g,PhotoMinus,"−",composition.PhotoScale>1,true);
            Button(g,PhotoPlus,"+",composition.PhotoScale<6,true);
            Button(g,PhotoReset,"Сбросить фото");
        }
        if (config.phoneUploadEnabled) Button(g,PhoneButton,receiver==null ? "Подключить телефон" : "Приём фото · QR-код",true,true);
        Button(g,Visitor,"Новый посетитель");
        if (DialogOpen) DrawDialog(g);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        scale = Math.Min(ClientSize.Width / (float)CanvasWidth, ClientSize.Height / (float)CanvasHeight);
        if (scale <= 0) return;
        ox = (ClientSize.Width - CanvasWidth * scale) / 2;
        oy = (ClientSize.Height - CanvasHeight * scale) / 2;
        UpdateCaptionInputBounds();
        e.Graphics.TranslateTransform(ox, oy);
        e.Graphics.ScaleTransform(scale, scale);
        Render(e.Graphics);
    }

    internal void ChooseTemplate(int index)
    {
        EndDrag();
        composition.ChangeTemplate(config.templates[index]);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        HandleDown(ToCanvas(e.Location), e.Button);
        Invalidate();
    }

    internal void HandleDown(PointF point, MouseButtons button)
    {
        mouse = point;
        if (captionInput.Focused) ActiveControl = null;
        if (DialogOpen) { if (button == MouseButtons.Left) DialogClick(point); return; }
        if (config.phoneUploadEnabled && button==MouseButtons.Left && PhoneButton.Contains(point)) { OpenPhone(); return; }
        if (button == MouseButtons.Left && Visitor.Contains(point))
        {
            EndDrag();
            resetting = true;
            captionInput.Hide();
            return;
        }
        if (button == MouseButtons.Right)
        {
            if (PaperArea.Contains(point))
            {
                var hit = composition.Hit(ToPaper(point));
                if (hit != null) Remove(hit);
            }
            return;
        }
        if (button != MouseButtons.Left) return;
        if (selected != null && (ZoomButton(true).Contains(point) || ZoomButton(false).Contains(point)))
        {
            composition.Resize(selected, ZoomButton(true).Contains(point) ? 120 : -120);
            return;
        }
        if (composition.IsPhoto)
        {
            if (PhotoMinus.Contains(point)) { composition.ZoomPhoto(-120); return; }
            if (PhotoPlus.Contains(point)) { composition.ZoomPhoto(120); return; }
            if (PhotoReset.Contains(point)) { composition.SetBackground(composition.Background,true); return; }
        }
        if (ScrollTrack.Contains(point))
        {
            if (MaxScroll > 0)
            {
                var thumb = ScrollThumb;
                if (point.Y >= thumb.Top && point.Y < thumb.Bottom)
                {
                    scrolling = true;
                    scrollGrabOffset = point.Y - thumb.Top;
                    Capture = true;
                }
                else SetScroll(scrollOffset + (point.Y < thumb.Top ? -Catalog.Height : Catalog.Height));
            }
            return;
        }
        if (DeleteButton.Contains(point)) { if (selected != null) Remove(selected); return; }
        if (PrintButton.Contains(point)) { StartPrint(); return; }
        if (Catalog.Contains(point))
        {
            SetScroll(scrollOffset);
            var catalogPoint = new PointF(point.X, point.Y + scrollOffset);
            for (int i = 0; i < config.templates.Length; i++)
                if (TemplateCard(i).Contains(catalogPoint))
                {
                    ChooseTemplate(i);
                    return;
                }
            for (int i = 0; i < library.Photos.Count; i++)
                if (PhotoCell(i).Contains(catalogPoint)) { EndDrag(); photo = library.Photos[i]; captionInput.Hide(); return; }
            for (int i=0; i<cutouts.Count; i++)
                if (CutCell(i).Contains(catalogPoint)) { selected = composition.AddAtCenter(cutouts[i]); return; }
            for (int i = 0; i < library.Backgrounds.Count; i++)
            {
                if (BackgroundCell(i).Contains(catalogPoint))
                {
                    composition.SetBackground(library.Backgrounds[i],false);
                    return;
                }
            }
            if (CaptionField.Contains(catalogPoint))
            {
                if (CaptionField.Top < Catalog.Top + scrollOffset) SetScroll(CaptionField.Top - Catalog.Top);
                else if (CaptionField.Bottom > Catalog.Bottom + scrollOffset) SetScroll(CaptionField.Bottom - Catalog.Bottom);
                UpdateCaptionInputBounds();
                captionInput.Focus();
                return;
            }
            for (int i = 0; i < CaptionColors.Length; i++)
                if (CaptionColorCell(i).Contains(catalogPoint))
                {
                    composition.CaptionColor = CaptionColors[i];
                    return;
                }
            for (int i = 0; i < library.Stickers.Count; i++)
            {
                if (StickerCell(i).Contains(catalogPoint))
                {
                    selected = composition.AddAtCenter(library.Stickers[i]);
                    return;
                }
            }
            return;
        }
        if (PaperArea.Contains(point))
        {
            PointF mm = ToPaper(point);
            selected = composition.Hit(mm);
            if (selected == null && composition.IsPhoto && composition.PhotoBounds.Contains(mm))
            {
                var b = composition.PhotoBounds;
                grabOffset = new PointF(mm.X-b.X-b.Width/2,mm.Y-b.Y-b.Height/2);
                movingPhoto = true;
                Capture = true;
                return;
            }
            if (selected != null)
            {
                dragging = selected;
                grabOffset = new PointF(mm.X - dragging.Center.X, mm.Y - dragging.Center.Y);
                Capture = true;
            }
        }
    }

    void Remove(Sticker sticker)
    {
        composition.Stickers.Remove(sticker);
        if (selected == sticker) selected = null;
        if (dragging == sticker) dragging = null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        HandleMove(ToCanvas(e.Location));
        Cursor = scrolling ? Cursors.SizeNS : (movingPhoto || dragging != null) ? Cursors.SizeAll : Cursors.Default;
        Invalidate();
    }

    internal void HandleMove(PointF point)
    {
        mouse = point;
        if (scrolling)
        {
            float travel = ScrollTrack.Height - ThumbHeight;
            if (travel > 0)
                SetScroll((point.Y - ScrollTrack.Top - scrollGrabOffset) * MaxScroll / travel);
            return;
        }
        if (movingPhoto)
        {
            var pos = ToPaper(point);
            composition.MovePhoto(pos.X-grabOffset.X-composition.Template.centerXMm,
                pos.Y-grabOffset.Y-composition.Template.centerYMm);
            return;
        }
        if (dragging != null)
        {
            PointF mm = ToPaper(point);
            composition.Move(dragging, new PointF(mm.X - grabOffset.X, mm.Y - grabOffset.Y));
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            HandleMove(ToCanvas(e.Location));
            EndDrag();
        }
        Invalidate();
    }

    internal void EndDrag()
    {
        movingPhoto = false;
        dragging = null;
        scrolling = false;
        Capture = false;
        Cursor = Cursors.Default;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) { dragging = null; scrolling = false; }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        HandleWheel(ToCanvas(e.Location), e.Delta);
        Invalidate();
    }

    internal void HandleWheel(PointF point, int delta)
    {
        if (DialogOpen || delta == 0) return;
        if (Panel.Contains(point))
            SetScroll(scrollOffset - delta / 120f * 88);
        else if (PaperArea.Contains(point))
        {
            var hit = composition.Hit(ToPaper(point));
            if (hit == null && selected != null && selected.Bounds.Contains(ToPaper(point))) hit = selected;
            if (hit != null)
            {
                selected = hit;
                composition.Resize(hit, delta);
            }
            else if (composition.IsPhoto && composition.PhotoBounds.Contains(ToPaper(point)))
                composition.ZoomPhoto(delta);
        }
    }

    void UpdatePrintState()
    {
        if (printTask != null && printTask.IsCompleted)
        {
            status = printTask.IsFaulted ? "Ошибка печати." : printTask.Result;
            printTask = null;
        }
        try { remaining = CollagePrinting.Remaining(); cooldownError = false; }
        catch { cooldownError = true; status = "Нет доступа к таймеру печати."; }
    }

    void StartPrint()
    {
        UpdatePrintState();
        if (printTask != null || remaining > 0 || cooldownError) return;
        try
        {
            var snapshot = new PrintSnapshot(composition);
            var completion = new TaskCompletionSource<string>();
            var worker = new Thread(() =>
            {
                using (snapshot)
                {
                    try { completion.SetResult(CollagePrinting.Print(snapshot.Document)); }
                    catch (Exception ex) { completion.SetResult(ex.Message); }
                }
            });
            worker.SetApartmentState(ApartmentState.STA);
            try { worker.Start(); }
            catch { snapshot.Dispose(); throw; }
            printTask = completion.Task;
            status = "Проверяем принтер…";
        }
        catch (Exception ex) { status = ex.Message; }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            var config = EditorConfig.Load(folder);
            using (var images = new ImageLibrary(folder))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var editor = new CollageEditor(config, images))
                    Application.Run(editor);
            }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Мастерская коллажа", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

