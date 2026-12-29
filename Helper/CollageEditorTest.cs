using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class CollageEditorTest
{
    static void Check(bool success, string description)
    {
        if (!success) throw new Exception(description);
    }

    static Composition Current(CollageEditor editor)
    {
        return (Composition)typeof(CollageEditor).GetField("composition",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(editor);
    }

    static void SavePreview(CollageEditor editor, string path)
    {
        using (var bitmap = new Bitmap(CollageEditor.CanvasWidth, CollageEditor.CanvasHeight))
        using (var graphics = Graphics.FromImage(bitmap))
        {
            editor.Render(graphics);
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    static PointF CanvasPoint(PointF mm, TemplateConfig t)
    {
        var space = CollageEditor.PaperSpace;
        float factor = Math.Min(space.Width / t.paperWidthMm, space.Height / t.paperHeightMm);
        return new PointF(space.X + (space.Width - t.paperWidthMm * factor) / 2 + mm.X * factor,
            space.Y + (space.Height - t.paperHeightMm * factor) / 2 + mm.Y * factor);
    }

    static PointF OpaquePoint(Sticker sticker, TemplateConfig t)
    {
        var image = sticker.Image;
        var bounds = sticker.Bounds;
        for (int y = image.Height / 4; y < image.Height * 3 / 4; y += 3)
            for (int x = image.Width / 4; x < image.Width * 3 / 4; x += 3)
            {
                var mm = new PointF(bounds.X + (x + .5f) * bounds.Width / image.Width,
                    bounds.Y + (y + .5f) * bounds.Height / image.Height);
                if (image.GetPixel(x, y).A > 200 && t.Paper.Contains(mm)) return CanvasPoint(mm, t);
            }
        throw new Exception("No opaque sticker pixels found");
    }

    [STAThread]
    static int Main(string[] args)
    {
        string folder = Path.GetFullPath(args[0]);
        string previews = args.Length > 1 ? args[1] : Path.GetTempPath();
        var config = EditorConfig.Load(folder);
        Application.EnableVisualStyles();
        string testPhotos = Path.Combine(Path.GetTempPath(),"MagnetPhotos-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testPhotos);
        using (var library = new ImageLibrary(folder,testPhotos))
        {
            using (var editor = new CollageEditor(config, library))
            {
            Check(library.Backgrounds.Count >= 8 && library.Stickers.Count >= 2, "Old assets are external");
            Check(library.Errors.Count == 0, "All images load");
            var composition = Current(editor);
            Check(composition.Template == config.templates[0], "Editor starts with first template");
            SavePreview(editor, Path.Combine(previews, "collage-start.png"));
            bool enabled = config.phoneUploadEnabled;
            config.phoneUploadEnabled = false;
            editor.HandleDown(new PointF(400,30),MouseButtons.Left);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(CollageEditor);
            Check(!(bool)type.GetField("phoneDialog",flags).GetValue(editor) &&
                type.GetField("receiver",flags).GetValue(editor)==null,"Phone disabled");
            if (Environment.GetEnvironmentVariable("COLLAGE_TEST_PHONE")=="1")
            {
                config.phoneUploadEnabled = true;
                type.GetField("networks",flags).SetValue(editor,new[]{"127.0.0.1"});
                type.GetField("phoneDialog",flags).SetValue(editor,true);
                type.GetMethod("StartPhone",flags).Invoke(editor,null);
                for (int attempt=0;attempt<150;attempt++)
                {
                    System.Threading.Thread.Sleep(100);
                    type.GetMethod("PollPhone",flags).Invoke(editor,null);
                    if (type.GetField("qrCode",flags).GetValue(editor)!=null ||
                        type.GetField("receiver",flags).GetValue(editor)==null) break;
                }
                Check(type.GetField("qrCode",flags).GetValue(editor)!=null,"Phone QR generated");
                SavePreview(editor,Path.Combine(previews,"collage-qr.png"));
                editor.HandleDown(new PointF(730,580),MouseButtons.Left);
                Check(type.GetField("receiver",flags).GetValue(editor)!=null,"Close keeps receiver");
                editor.HandleDown(new PointF(400,30),MouseButtons.Left);
                editor.HandleDown(new PointF(440,580),MouseButtons.Left);
                Check(type.GetField("receiver",flags).GetValue(editor)==null,"Disconnect phone");
            }
            config.phoneUploadEnabled = enabled;
            var t = composition.Template;
            editor.HandleDown(new PointF(1015, 260), MouseButtons.Left);
            Check(composition.Background == library.Backgrounds[6], "Select background");
            ((TextBox)editor.Controls[0]).Text = "ЦАРЬ МАКЕТ";
            editor.HandleDown(new PointF(870, 380), MouseButtons.Left);
            Check(composition.Caption == "ЦАРЬ МАКЕТ" && composition.CaptionColor.ToArgb() == Color.White.ToArgb(),
                "Text input and color update composition");
            editor.HandleDown(new PointF(850, 475), MouseButtons.Left);
            Check(composition.Stickers.Count == 1 && composition.Stickers[0].Center == new PointF(t.centerXMm, t.centerYMm),
                "Catalog click adds sticker at cut center");
            var first = composition.Stickers[0];
            var firstPoint = OpaquePoint(first, t);
            editor.HandleDown(firstPoint, MouseButtons.Left);
            editor.HandleMove(new PointF(firstPoint.X - 80, firstPoint.Y));
            editor.EndDrag();
            editor.HandleDown(new PointF(960, 475), MouseButtons.Left);
            Check(composition.Stickers.Count == 2 && composition.Stickers[1].Center == new PointF(t.centerXMm, t.centerYMm),
                "Second click adds another sticker");
            var secondPoint = OpaquePoint(composition.Stickers[1], t);
            editor.HandleDown(secondPoint, MouseButtons.Left);
            editor.HandleMove(new PointF(secondPoint.X + 80, secondPoint.Y));
            editor.EndDrag();
            var second = composition.Stickers[1];
            var point = OpaquePoint(second, t);
            float height = second.Height, x = second.Center.X;
            var plus = editor.ZoomButton(true);
            editor.HandleDown(new PointF(plus.X+10, plus.Y+10), MouseButtons.Left);
            Check(second.Height > height, "Plus");
            var minus = editor.ZoomButton(false);
            float larger = second.Height;
            editor.HandleDown(new PointF(minus.X+10, minus.Y+10), MouseButtons.Left);
            Check(second.Height < larger, "Minus");
            height = second.Height;
            editor.HandleWheel(point, 120);
            Check(second.Height > height, "Wheel scales sticker");
            point = OpaquePoint(second, t);
            editor.HandleDown(point, MouseButtons.Left);
            editor.HandleMove(new PointF(point.X + 20, point.Y));
            editor.EndDrag();
            Check(second.Center.X > x, "Move placed sticker");
            float offsetX = second.Center.X - t.centerXMm, offsetY = second.Center.Y - t.centerYMm;
            height = second.Height;

            for (int i = 1; i < 3; i++)
            {
                editor.HandleDown(new PointF(865 + i * 111, 120), MouseButtons.Left);
                Check(composition.Template == config.templates[i], "Template selection");
                Check(Current(editor) == composition && composition.Stickers.Count == 2 &&
                    composition.Background == library.Backgrounds[6] && composition.Caption == "ЦАРЬ МАКЕТ" &&
                    composition.CaptionColor.ToArgb() == Color.White.ToArgb(), "Switch preserves composition and caption");
                t = composition.Template;
                Check(second.Height == height && Math.Abs(second.Center.X - t.centerXMm - offsetX) < 0.001f &&
                    Math.Abs(second.Center.Y - t.centerYMm - offsetY) < 0.001f, "Sticker offsets and scale survive switch");
                SavePreview(editor, Path.Combine(previews, "collage-editor-" + i + ".png"));
            }

            // Moving to a different paper with a different cut center preserves physical offsets,
            // even if some of the image is outside the smaller sheet.
            var shifted = new TemplateConfig { name = "Shift", paperWidthMm = 70, paperHeightMm = 60,
                shape = "rectangle", cutWidthMm = 35, cutHeightMm = 35, cornerRadiusMm = 3, centerXMm = 20, centerYMm = 25 };
            shifted.Validate();
            var previous = composition.Template;
            using (var snapshot = new PrintSnapshot(composition))
            {
                composition.ChangeTemplate(shifted);
                Check(Math.Abs(second.Center.X - shifted.centerXMm - offsetX) < 0.001f &&
                    Math.Abs(second.Center.Y - shifted.centerYMm - offsetY) < 0.001f, "Different center preserves physical offsets");
                Check(snapshot.Document.Template == previous, "Pending print retains original template");
                Check(snapshot.Document.Caption == composition.Caption &&
                    snapshot.Document.CaptionColor == composition.CaptionColor, "Print snapshot retains caption");
                composition.ChangeTemplate(previous);
            }
            using (var path = shifted.CutPath())
            {
                Check(!path.IsVisible(shifted.Cut.Left + .1f, shifted.Cut.Top + .1f), "Rounded corner is outside");
                Check(path.IsVisible(shifted.centerXMm, shifted.centerYMm), "Rounded rectangle center is inside");
            }
            editor.HandleDown(OpaquePoint(second, composition.Template), MouseButtons.Right);
            Check(composition.Stickers.Count == 1, "Right click deletes sticker");

            // A single catalog scrolls templates, background images, and stickers.
            while (library.Backgrounds.Count < 13) library.Backgrounds.Add(new Bitmap(library.Backgrounds[0]));
            while (library.Stickers.Count < 16) library.Stickers.Add(new Bitmap(library.Stickers[0]));
            editor.HandleWheel(new PointF(900, 220), -120);
            editor.HandleDown(new PointF(850, 230), MouseButtons.Left);
            Check(composition.Background == library.Backgrounds[8], "Scroll background list");
            editor.HandleWheel(new PointF(900, 550), -12000);
            editor.HandleDown(new PointF(850, 440), MouseButtons.Left);
            editor.EndDrag();
            Check(composition.Stickers.Count == 2 && composition.Stickers[1].Image == library.Stickers[library.Stickers.Count-2], "Scroll sticker list");
            editor.HandleDown(new PointF(1159, 500), MouseButtons.Left);
            editor.HandleMove(new PointF(1159, 42));
            editor.EndDrag();
            editor.HandleDown(new PointF(865, 120), MouseButtons.Left);
            Check(composition.Template == config.templates[0], "Drag scrollbar to templates");
            SavePreview(editor, Path.Combine(previews, "collage-editor-scroll.png"));

            library.Photos.Add(new Bitmap(300,600));
            editor.HandleDown(new PointF(850,210), MouseButtons.Left);
            Check(composition.Background == library.Backgrounds[0], "Backgrounds first");
            var photoPoint = new PointF(850,editor.PhotoCell(0).Y+15);
            editor.HandleDown(photoPoint, MouseButtons.Left);
            Check(composition.Background == library.Backgrounds[0], "Preview preserves background");
            editor.HandleDown(new PointF(600,485), MouseButtons.Left);
            Check(composition.Background == library.Photos[0], "Use photo below backgrounds");
            var initial = composition.PhotoBounds;
            Check(Math.Abs(initial.Width-composition.Template.cutWidthMm)<.001f && initial.Height==2*initial.Width,"Portrait fits cut");
            editor.HandleDown(new PointF(175,640),MouseButtons.Left);
            var enlarged = composition.PhotoBounds;
            Check(enlarged.Width>initial.Width,"Zoom photo");
            var start = CanvasPoint(new PointF(35,28),composition.Template);
            editor.HandleDown(start,MouseButtons.Left);
            editor.HandleMove(new PointF(start.X+35,start.Y+40));
            editor.EndDrag();
            Check(composition.PhotoBounds.Y>enlarged.Y,"Drag photo");
            using (var print = new PrintSnapshot(composition))
                Check(print.Document.IsPhoto && print.Document.PhotoBounds==composition.PhotoBounds,"Print framing");
            editor.HandleDown(new PointF(125,640),MouseButtons.Left);
            Check(composition.PhotoBounds.Width<enlarged.Width,"Reduce photo");
            editor.ChooseTemplate(1);
            composition.MovePhoto(999,-999);
            Check(composition.PhotoBounds.Contains(composition.Template.Cut),"Circle remains filled");
            editor.ChooseTemplate(0);
            editor.HandleDown(new PointF(650,640),MouseButtons.Left);
            Check(composition.PhotoBounds==initial,"Reset photo");
            string sample = Environment.GetEnvironmentVariable("COLLAGE_TEST_PHOTO");
            if (!String.IsNullOrEmpty(sample))
            {
                library.Photos.Add(new Bitmap(sample));
                var samplePoint = new PointF(925,photoPoint.Y);
                int before = composition.Stickers.Count;
                editor.HandleDown(samplePoint,MouseButtons.Left);
                editor.HandleDown(new PointF(600,540),MouseButtons.Left);
                for (int i=0;i<900 && composition.Stickers.Count==before;i++)
                {
                    System.Threading.Thread.Sleep(100);
                    editor.PollCut();
                    if (!(bool)typeof(CollageEditor).GetProperty("DialogOpen",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(editor,null)) break;
                    string error = (string)typeof(CollageEditor).GetField("warning",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(editor);
                    Check(error.Length==0,error);
                }
                Check(composition.Stickers.Count==before+1,"AI sticker");
                var generated = composition.Stickers[before].Image;
                editor.HandleDown(samplePoint,MouseButtons.Left);
                editor.HandleDown(new PointF(600,540),MouseButtons.Left);
                Check(composition.Stickers[before+1].Image==generated,"Cached sticker");
                editor.HandleWheel(new PointF(900,220),-240);
                editor.HandleDown(new PointF(850,editor.CutCell(0).Y+15-176),MouseButtons.Left);
                Check(composition.Stickers[before+2].Image==generated,"My stickers");
            }
            string jpg = Path.Combine(testPhotos,"visitor.JPG");
            string keep = Path.Combine(testPhotos,".gitkeep");
            File.WriteAllText(keep,"");
            library.Backgrounds[0].Save(jpg,ImageFormat.Jpeg);
            library.Backgrounds[0].Save(Path.Combine(testPhotos,"visitor.jpeg"),ImageFormat.Jpeg);
            library.Backgrounds[0].Save(Path.Combine(testPhotos,"visitor.png"),ImageFormat.Png);
            library.RefreshPhotos();
            using (var snapshot = new PrintSnapshot(composition))
            {
                editor.HandleDown(new PointF(350,640),MouseButtons.Left);
                editor.HandleDown(new PointF(700,390),MouseButtons.Left);
                Check(Current(editor)==composition && File.Exists(jpg),"Cancel visitor reset");
                editor.HandleDown(new PointF(350,640),MouseButtons.Left);
                string uploadLock = Path.Combine(testPhotos,".upload.lock");
                using (File.Open(uploadLock,FileMode.Create,FileAccess.Write,FileShare.ReadWrite))
                {
                    editor.HandleDown(new PointF(450,390),MouseButtons.Left);
                    Check(Current(editor)==composition && File.Exists(jpg),"Wait for phone upload");
                }
                editor.HandleDown(new PointF(450,390),MouseButtons.Left);
                Check(Current(editor).Stickers.Count==0 && Current(editor).Caption=="" &&
                    Current(editor).Background==library.Backgrounds[0] && library.Photos.Count==0,"Visitor reset");
                Check(File.Exists(keep) && Directory.GetFiles(testPhotos).Length==2,"Only photos deleted");
                library.Backgrounds[0].Save(jpg,ImageFormat.Jpeg);
                library.RefreshPhotos();
                Check(library.Photos.Count==1,"Same filename for next visitor");
                File.Delete(jpg);
                File.Delete(keep);
                File.Delete(uploadLock);
                Directory.Delete(testPhotos);
                Check(snapshot.Document.Stickers.Count>0 && snapshot.Document.Stickers[0].Image.Width>0,"Print survives reset");
            }
            bool landscape, isCustom;
            var a6 = new PaperSize("A6", 413, 583);
            var form = CollagePrinting.SelectPaper(new[] { a6 }, config.templates[0], out landscape, out isCustom);
            Check(ReferenceEquals(form, a6) && landscape && !isCustom, "Landscape A6 uses standard printer form");
            form = CollagePrinting.SelectPaper(new PaperSize[0], config.templates[0], out landscape, out isCustom);
            Check(isCustom && landscape && CollagePrinting.Matches(form, config.templates[0], landscape), "Custom landscape page dimensions");

            var custom = new TemplateConfig { name = "Test", paperWidthMm = 112.3f, paperHeightMm = 157.8f,
                shape = "circle", cutWidthMm = 60, cutHeightMm = 60, centerXMm = 50, centerYMm = 100 };
            custom.Validate();
            var customPaper = new PaperSize("Custom", CollagePrinting.PaperUnits(custom.paperWidthMm),
                CollagePrinting.PaperUnits(custom.paperHeightMm));
            Check(CollagePrinting.Matches(customPaper, custom), "Custom dimensions accepted");
            Check(!CollagePrinting.Matches(new PaperSize("A6", 413, 583), custom), "A6 cannot replace custom dimensions");
            var wideCustom = new TemplateConfig { paperWidthMm = 174.2f, paperHeightMm = 111.3f };
            form = CollagePrinting.SelectPaper(new[] { a6 }, wideCustom, out landscape, out isCustom);
            Check(isCustom && landscape && CollagePrinting.Matches(form, wideCustom, landscape),
                "Nonstandard landscape dimensions cannot be substituted with A6");
            using (var onScreen = new Bitmap(1123, 1578))
            using (var onPaper = new Bitmap(1123, 1578))
            using (var screenGraphics = Graphics.FromImage(onScreen))
            using (var paperGraphics = Graphics.FromImage(onPaper))
            {
                var customComposition = new Composition(custom, library.Backgrounds[0]);
                customComposition.Caption = "ЦАРЬ МАКЕТ";
                customComposition.CaptionColor = Color.Black;
                var area = new RectangleF(0, 0, 1123, 1578);
                customComposition.Draw(screenGraphics, area, true, null);
                customComposition.Draw(paperGraphics, area, false, null);
                Check(onScreen.GetPixel(10, 10) != onPaper.GetPixel(10, 10), "Outside darkened only on screen");
                Check(onScreen.GetPixel(500, 1000) == onPaper.GetPixel(500, 1000), "Cut center uses configured mm");
                Check(onPaper.GetPixel(10, 10) == onPaper.GetPixel(500, 1000), "Background fills printed sheet");
                var guide = custom.Guide;
                Check(guide.Width == custom.cutWidthMm - 6, "Guide exactly three millimeters inward");
                Check(onPaper.GetPixel(500, (int)Math.Round(guide.Bottom * 10)) == onPaper.GetPixel(500, 1000),
                    "Guide is absent from printed image");
                using (var curved = CaptionLayout.Create(custom, customComposition.Caption))
                {
                    Check(curved.PointCount > 0, "Circular caption has visible outlines");
                    foreach (var vertex in curved.PathPoints)
                    {
                        float dx = vertex.X - custom.centerXMm, dy = vertex.Y - custom.centerYMm;
                        Check(dx * dx + dy * dy <= Math.Pow(guide.Width / 2 - 2 + .05, 2),
                            "Curved caption is inside the two millimeter margin");
                    }
                }
                using (var straight = CaptionLayout.Create(config.templates[0], customComposition.Caption))
                {
                    var bounds = straight.GetBounds();
                    var rect = config.templates[0];
                    Check(Math.Abs(bounds.Left + bounds.Width / 2 - rect.centerXMm) < .02f,
                        "Rectangular caption is horizontally centered");
                    Check(Math.Abs(bounds.Bottom - (rect.Guide.Bottom - 2)) < .02f,
                        "Rectangular caption is two millimeters above the guide");
                }
                onPaper.Save(Path.Combine(previews, "collage-custom-output.png"), ImageFormat.Png);
            }
        }
        }
        Console.WriteLine("Collage editor tests OK");
        return 0;
    }
}
