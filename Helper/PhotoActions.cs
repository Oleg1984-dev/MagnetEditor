using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class CollageEditor
{
    static readonly RectangleF Visitor = new RectangleF(258, 621, 280, 42);
    static readonly RectangleF UsePhoto = new RectangleF(367, 465, 466, 48);
    static readonly RectangleF MakeSticker = new RectangleF(367, 523, 466, 48);
    static readonly RectangleF CancelPhoto = new RectangleF(367, 580, 466, 41);
    static readonly RectangleF Confirm = new RectangleF(366, 366, 226, 48);
    static readonly RectangleF CancelReset = new RectangleF(608, 366, 226, 48);
    readonly List<Bitmap> cutouts = new List<Bitmap>();
    readonly Dictionary<Bitmap,Bitmap> cache = new Dictionary<Bitmap,Bitmap>();
    Bitmap photo;
    bool resetting;
    string warning = "";
    Task<Bitmap> pending;
    CancellationTokenSource cancellation;
    bool DialogOpen { get { return phoneDialog || photo != null || resetting; } }

    internal RectangleF CutCell(int index)
    {
        return new RectangleF(Catalog.X + index%3*111, CutTop + index/3*94, 105, 85);
    }

    void DrawCutouts(Graphics g, RectangleF visible)
    {
        if (cutouts.Count == 0) return;
        Label(g,"Мои стикеры",new RectangleF(Catalog.X,CutTop-36,Catalog.Width,32),22,Ink,true);
        for (int i=0; i<cutouts.Count; i++)
        {
            var cell = CutCell(i);
            if (!cell.IntersectsWith(visible)) continue;
            Fill(g,cell,Surface);
            Frame(g,cell,Border);
            cell.Inflate(-5,-5);
            var image = cutouts[i];
            g.DrawImage(image,Fit(image.Width,image.Height,cell));
        }
    }

    void DrawDialog(Graphics g)
    {
        Fill(g,new RectangleF(0,0,1200,675),Color.FromArgb(155,15,24,44));
        if (phoneDialog) { DrawPhone(g); return; }
        if (resetting)
        {
            Fill(g,new RectangleF(330,226,540,222),Color.White);
            Label(g,"Новый посетитель?",new RectangleF(345,243,510,40),25,Ink,true,true);
            Label(g,warning.Length==0 ?
                "Все JPG, JPEG и PNG в Photos удалятся с диска.\nМакет, надпись и мои стикеры будут очищены." : warning,
                new RectangleF(340,284,520,68),17,warning.Length==0 ? Muted : Color.Firebrick,false,true);
            Button(g,Confirm,warning.Length==0 ? "Удалить и начать" : "Повторить",true,true);
            Button(g,CancelReset,"Отмена");
            return;
        }
        Fill(g,new RectangleF(337,32,526,610),Color.White);
        Label(g,"Фотография",new RectangleF(367,43,466,40),24,Ink,true,true);
        g.DrawImage(photo,Fit(photo.Width,photo.Height,new RectangleF(367,90,466,321)));
        Label(g,warning,new RectangleF(355,412,490,50),16,Color.Firebrick,false,true);
        Button(g,UsePhoto,"Использовать как фон",pending==null);
        Button(g,MakeSticker,pending==null ? "Сделать стикер" : "Создаём стикер…",pending==null,true);
        Button(g,CancelPhoto,"Отмена");
    }

    void ClearCuts()
    {
        foreach (var image in cutouts) image.Dispose();
        cutouts.Clear();
        cache.Clear();
    }

    void StopCut()
    {
        if (pending == null) return;
        cancellation.Cancel();
        var source = cancellation;
        pending.ContinueWith(t => {
            if (t.Status == TaskStatus.RanToCompletion && t.Result != null) t.Result.Dispose();
            if (t.IsFaulted) GC.KeepAlive(t.Exception);
            source.Dispose();
        },TaskScheduler.Default);
        pending = null;
        cancellation = null;
    }

    void CloseDialog()
    {
        StopCut();
        photo = null;
        phoneDialog = false;
        resetting = false;
        warning = "";
        UpdateCaptionInputBounds();
        Invalidate();
    }

    void DialogClick(PointF p)
    {
        if (phoneDialog) { PhoneClick(p); return; }
        if (resetting)
        {
            if (Confirm.Contains(p))
            {
                if (!library.DeleteVisitorPhotos())
                {
                    warning = "Не все фото удалены. Дождитесь передачи,\nзакройте открытые файлы и проверьте доступ к Photos.";
                    return;
                }
                selected = dragging = null;
                composition = new Composition(config.templates[0],library.Backgrounds.Count==0 ? null : library.Backgrounds[0]);
                captionInput.Clear();
                ClearCuts();
                SetScroll(0);
                if (printTask == null) status = "";
                CloseDialog();
            }
            else if (CancelReset.Contains(p)) CloseDialog();
            return;
        }
        if (CancelPhoto.Contains(p)) { CloseDialog(); return; }
        if (pending != null) return;
        if (UsePhoto.Contains(p)) { composition.SetBackground(photo,true); selected = null; CloseDialog(); return; }
        if (!MakeSticker.Contains(p)) return;
        Bitmap cached;
        if (cache.TryGetValue(photo,out cached))
        {
            selected = composition.AddAtCenter(cached);
            CloseDialog();
            return;
        }
        warning = "";
        var copy = (Bitmap)photo.Clone();
        cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = cancellation.Token;
        pending = Task.Run(() => { using (copy) return Cut(copy,token); });
    }

    internal void PollCut()
    {
        if (pending == null || !pending.IsCompleted) return;
        var task = pending;
        pending = null;
        cancellation.Dispose();
        cancellation = null;
        try
        {
            var result = task.GetAwaiter().GetResult();
            if (result == null) { warning = "Человек не найден. Попробуйте другое фото."; return; }
            cache.Add(photo,result);
            cutouts.Add(result);
            selected = composition.AddAtCenter(result);
            CloseDialog();
        }
        catch (Exception) { warning = "Не удалось создать стикер. Проверьте папку AI."; }
    }

    Bitmap Cut(Bitmap input, CancellationToken token)
    {
        string folder = library.AiFolder;
        var info = new ProcessStartInfo(Path.Combine(folder,@"python\python.exe"),"-B cut.py") {
            WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true
        };
        token.ThrowIfCancellationRequested();
        using (var proc = Process.Start(info))
        using (token.Register(() => { try { proc.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} }))
        using (var output = new MemoryStream())
        {
            using (var bytes = new MemoryStream())
            {
                input.Save(bytes,ImageFormat.Png);
                bytes.Position = 0;
                using (var pipe = proc.StandardInput.BaseStream) bytes.CopyTo(pipe);
            }
            proc.StandardOutput.BaseStream.CopyTo(output);
            proc.WaitForExit();
            token.ThrowIfCancellationRequested();
            if (proc.ExitCode == 2) return null;
            if (proc.ExitCode != 0) throw new InvalidDataException();
            output.Position = 0;
            using (var image = new Bitmap(output)) return new Bitmap(image);
        }
    }
}
