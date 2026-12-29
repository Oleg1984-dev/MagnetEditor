using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Printing;
using System.Runtime.InteropServices;
using System.Threading;

internal static class CollagePrinting
{
    static readonly string Stamp = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "A6Studio", "last.txt");

    public static int Remaining()
    {
        if (!File.Exists(Stamp)) return 0;
        long ticks = Int64.Parse(File.ReadAllText(Stamp), CultureInfo.InvariantCulture);
        return Math.Max(0, (int)Math.Ceiling(60 - (DateTime.UtcNow.Ticks - ticks) / 10000000.0));
    }

    internal static int PaperUnits(float mm)
    {
        return (int)Math.Round(mm / 25.4 * 100);
    }

    internal static bool Matches(PaperSize size, TemplateConfig template, bool landscape = false)
    {
        return Math.Abs(size.Width - PaperUnits(landscape ? template.paperHeightMm : template.paperWidthMm)) <= 1 &&
            Math.Abs(size.Height - PaperUnits(landscape ? template.paperWidthMm : template.paperHeightMm)) <= 1;
    }

    internal static PaperSize SelectPaper(IEnumerable<PaperSize> forms, TemplateConfig template,
        out bool landscape, out bool custom)
    {
        landscape = template.paperWidthMm > template.paperHeightMm;
        foreach (var form in forms)
            if (Matches(form, template, landscape))
            {
                custom = false;
                return form;
            }
        foreach (var form in forms)
            if (Matches(form, template, !landscape))
            {
                landscape = !landscape;
                custom = false;
                return form;
            }
        custom = true;
        var paper = new PaperSize("Collage custom",
            PaperUnits(landscape ? template.paperHeightMm : template.paperWidthMm),
            PaperUnits(landscape ? template.paperWidthMm : template.paperHeightMm));
        paper.RawKind = 256; // DMPAPER_USER
        return paper;
    }

    public static string Print(Composition composition)
    {
        using (var gate = new Mutex(false, @"Local\A6StudioPrint"))
        {
            bool owns;
            try { owns = gate.WaitOne(0); }
            catch (AbandonedMutexException) { owns = true; }
            if (!owns) return "Другая печать уже выполняется.";
            try
            {
                if (Remaining() > 0) return "Подождите окончания паузы.";
                using (var doc = new PrintDocument())
                {
                    if (!doc.PrinterSettings.IsValid) return "Проверьте принтер по умолчанию.";
                    string name = doc.PrinterSettings.PrinterName;
                    if (name.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("XPS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("OneNote", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.Equals("Fax", StringComparison.OrdinalIgnoreCase))
                        return "Выберите физический принтер по умолчанию.";
                    using (var server = new LocalPrintServer())
                    using (var queue = server.DefaultPrintQueue)
                    {
                        if (queue == null || !String.Equals(queue.FullName, name, StringComparison.OrdinalIgnoreCase))
                            return "Проверьте принтер по умолчанию.";
                        queue.Refresh();
                        if (queue.NumberOfJobs > 0) return "Дождитесь освобождения очереди принтера.";
                        if (queue.IsOffline || queue.IsInError || queue.IsPaused || queue.IsOutOfPaper || queue.IsPaperJammed)
                            return "Проверьте состояние принтера.";
                    }

                    var template = composition.Template;
                    ConfigurePaper(doc, template);
                    doc.PrinterSettings.Copies = 1;
                    doc.PrintController = new StandardPrintController();
                    doc.DocumentName = "Collage — " + template.name;
                    doc.OriginAtMargins = false;
                    doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                    doc.PrintPage += (sender, e) =>
                    {
                        if (Math.Abs(e.PageBounds.Width - PaperUnits(template.paperWidthMm)) > 1 ||
                            Math.Abs(e.PageBounds.Height - PaperUnits(template.paperHeightMm)) > 1)
                        {
                            e.Cancel = true;
                            throw PaperError(template);
                        }
                        e.Graphics.PageUnit = GraphicsUnit.Display;
                        var physicalSheet = new RectangleF(
                            -e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY,
                            template.paperWidthMm * 100 / 25.4f, template.paperHeightMm * 100 / 25.4f);
                        composition.Draw(e.Graphics, physicalSheet, false, null);
                        e.HasMorePages = false;
                    };
                    Directory.CreateDirectory(Path.GetDirectoryName(Stamp));
                    File.WriteAllText(Stamp, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                    doc.Print();
                    return "Задание отправлено на принтер.";
                }
            }
            finally { gate.ReleaseMutex(); }
        }
    }

    static InvalidOperationException PaperError(TemplateConfig template)
    {
        return new InvalidOperationException(String.Format(CultureInfo.InvariantCulture,
            "Драйвер не подтвердил лист {0:g} × {1:g} мм. Проверьте формат бумаги в настройках принтера.",
            template.paperWidthMm, template.paperHeightMm));
    }

    // Request an existing driver form when possible; otherwise request custom dimensions.
    static void ConfigurePaper(PrintDocument doc, TemplateConfig template)
    {
        if (template.paperWidthMm > 3276.7f || template.paperHeightMm > 3276.7f)
            throw PaperError(template);
        var forms = new List<PaperSize>();
        foreach (PaperSize supported in doc.PrinterSettings.PaperSizes)
            forms.Add(supported);
        bool landscape, custom;
        PaperSize paper = SelectPaper(forms, template, out landscape, out custom);
        doc.DefaultPageSettings.PaperSize = paper;
        doc.DefaultPageSettings.Landscape = landscape;
        ValidateDriverMode(doc, template, paper, custom, landscape);
        var bounds = doc.DefaultPageSettings.Bounds;
        if (Math.Abs(bounds.Width - PaperUnits(template.paperWidthMm)) > 1 ||
            Math.Abs(bounds.Height - PaperUnits(template.paperHeightMm)) > 1)
            throw PaperError(template);
    }

    // DEVMODEW is the Windows printer driver's public settings structure.
    const int FieldsOffset = 72, OrientationOffset = 76, PaperSizeOffset = 78;
    const int PaperLengthOffset = 80, PaperWidthOffset = 82;
    const int DM_ORIENTATION = 1, DM_PAPERSIZE = 2, DM_PAPERLENGTH = 4, DM_PAPERWIDTH = 8;
    const int DM_OUT_BUFFER = 2, DM_IN_BUFFER = 8;

    static void ValidateDriverMode(PrintDocument doc, TemplateConfig template, PaperSize paper, bool custom, bool landscape)
    {
        float width = landscape ? template.paperHeightMm : template.paperWidthMm;
        float height = landscape ? template.paperWidthMm : template.paperHeightMm;
        short orientation = (short)(landscape ? 2 : 1);
        IntPtr printer;
        string name = doc.PrinterSettings.PrinterName;
        if (!OpenPrinter(name, out printer, IntPtr.Zero))
            throw new InvalidOperationException("Не удалось открыть драйвер принтера.");
        IntPtr input = IntPtr.Zero, inputPointer = IntPtr.Zero, output = IntPtr.Zero, outputPointer = IntPtr.Zero;
        try
        {
            int size = DocumentProperties(IntPtr.Zero, printer, name, IntPtr.Zero, IntPtr.Zero, 0);
            if (size < 84) throw PaperError(template);
            input = doc.PrinterSettings.GetHdevmode(doc.DefaultPageSettings);
            inputPointer = GlobalLock(input);
            if (inputPointer == IntPtr.Zero) throw PaperError(template);
            int fields = Marshal.ReadInt32(inputPointer, FieldsOffset);
            Marshal.WriteInt32(inputPointer, FieldsOffset, fields | DM_ORIENTATION);
            Marshal.WriteInt16(inputPointer, OrientationOffset, orientation);
            if (custom)
            {
                Marshal.WriteInt32(inputPointer, FieldsOffset, fields | DM_ORIENTATION | DM_PAPERSIZE | DM_PAPERLENGTH | DM_PAPERWIDTH);
                Marshal.WriteInt16(inputPointer, PaperSizeOffset, 256);
                Marshal.WriteInt16(inputPointer, PaperLengthOffset, (short)Math.Round(height * 10));
                Marshal.WriteInt16(inputPointer, PaperWidthOffset, (short)Math.Round(width * 10));
            }
            output = GlobalAlloc(2, (UIntPtr)size);
            if (output == IntPtr.Zero) throw new OutOfMemoryException();
            outputPointer = GlobalLock(output);
            if (outputPointer == IntPtr.Zero ||
                DocumentProperties(IntPtr.Zero, printer, name, outputPointer, inputPointer, DM_IN_BUFFER | DM_OUT_BUFFER) != 1)
                throw PaperError(template);
            int resultFields = Marshal.ReadInt32(outputPointer, FieldsOffset);
            int form = Marshal.ReadInt16(outputPointer, PaperSizeOffset);
            bool hasDimensions = (resultFields & (DM_PAPERLENGTH | DM_PAPERWIDTH)) == (DM_PAPERLENGTH | DM_PAPERWIDTH) &&
                Marshal.ReadInt16(outputPointer, PaperWidthOffset) > 0 && Marshal.ReadInt16(outputPointer, PaperLengthOffset) > 0;
            bool matches;
            if (hasDimensions)
            {
                matches = Math.Abs(Marshal.ReadInt16(outputPointer, PaperWidthOffset) / 10f - width) <= 0.3f &&
                    Math.Abs(Marshal.ReadInt16(outputPointer, PaperLengthOffset) / 10f - height) <= 0.3f;
            }
            else
            {
                matches = !custom && (resultFields & DM_PAPERSIZE) != 0 && form == paper.RawKind;
                if (!matches && (resultFields & DM_PAPERSIZE) != 0)
                    foreach (PaperSize supported in doc.PrinterSettings.PaperSizes)
                        if (supported.RawKind == form && Matches(supported, template, landscape)) { matches = true; break; }
            }
            bool orientationMatches = (resultFields & DM_ORIENTATION) != 0
                ? Marshal.ReadInt16(outputPointer, OrientationOffset) == orientation : !landscape;
            if (!matches || !orientationMatches)
                throw PaperError(template);

            GlobalUnlock(output);
            outputPointer = IntPtr.Zero;
            doc.PrinterSettings.SetHdevmode(output);
            doc.DefaultPageSettings.SetHdevmode(output);
            // Some drivers return DMPAPER_USER with dimensions but no named form.
            if (!Matches(doc.DefaultPageSettings.PaperSize, template, landscape))
                doc.DefaultPageSettings.PaperSize = paper;
            doc.DefaultPageSettings.Landscape = landscape;
        }
        finally
        {
            if (inputPointer != IntPtr.Zero) GlobalUnlock(input);
            if (outputPointer != IntPtr.Zero) GlobalUnlock(output);
            if (input != IntPtr.Zero) GlobalFree(input);
            if (output != IntPtr.Zero) GlobalFree(output);
            ClosePrinter(printer);
        }
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    static extern bool ClosePrinter(IntPtr printer);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int DocumentProperties(IntPtr window, IntPtr printer, string name, IntPtr output, IntPtr input, int mode);
    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]
    static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalFree(IntPtr memory);
}
