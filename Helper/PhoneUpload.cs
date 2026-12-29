using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class CollageEditor
{
    static readonly RectangleF PhoneButton = new RectangleF(258,12,280,42);
    static readonly RectangleF PhoneClose = new RectangleF(611,555,219,48);
    static readonly RectangleF PhoneStop = new RectangleF(370,555,219,48);
    static readonly RectangleF PhoneNetwork = new RectangleF(370,495,460,43);
    bool phoneDialog;
    int photosBeforeDialog;
    string[] networks = new string[0];
    int networkIndex;
    Process receiver;
    Task<string> qrLine;
    Bitmap qrCode;
    string phoneError = "";
    DateTime phoneDeadline;

    static bool PrivateAddress(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return b.Length == 4 && (b[0]==10 || (b[0]==192 && b[1]==168) ||
            (b[0]==172 && b[1]>=16 && b[1]<=31));
    }

    void OpenPhone()
    {
        EndDrag();
        phoneDialog = true;
        photosBeforeDialog = library.Photos.Count;
        captionInput.Hide();
        if (receiver != null) return;
        networks = new string[0];
        try
        {
            networks = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=>n.OperationalStatus==OperationalStatus.Up)
                .OrderBy(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 ? 0 : 1)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Where(u=>PrivateAddress(u.Address)).Select(u=>u.Address.ToString()).Distinct().ToArray();
        }
        catch (NetworkInformationException) {}
        networkIndex = 0;
        StartPhone();
    }

    void StartPhone()
    {
        StopPhone();
        if (!config.phoneUploadEnabled) return;
        if (networks.Length==0)
        {
            phoneError = "Подключите компьютер к локальной сети Wi-Fi.";
            return;
        }
        try
        {
            var info = new ProcessStartInfo(Path.Combine(library.AiFolder,@"python\python.exe"),
                "-B receive.py " + networks[networkIndex]) {
                WorkingDirectory=Path.Combine(Path.GetDirectoryName(library.AiFolder),"Phone"),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            };
            receiver = Process.Start(info);
            qrLine = receiver.StandardOutput.ReadLineAsync();
            phoneDeadline = DateTime.UtcNow.AddSeconds(25);
            phoneError = "";
        }
        catch (Exception) { PhoneFailed(); }
    }

    void PhoneFailed()
    {
        StopPhone();
        phoneError = "Не удалось запустить приём. Проверьте сеть и папки Phone и AI.";
        if (!phoneDialog) status = "Приём фото остановлен. Подключите телефон заново.";
    }

    void PollPhone()
    {
        if (receiver==null) return;
        try
        {
            if (receiver.HasExited) { PhoneFailed(); return; }
            if (qrLine==null) return;
            if (!qrLine.IsCompleted)
            {
                if (DateTime.UtcNow>phoneDeadline) PhoneFailed();
                return;
            }
            using (var stream = new MemoryStream(Convert.FromBase64String(qrLine.GetAwaiter().GetResult())))
            using (var image = new Bitmap(stream)) qrCode = new Bitmap(image);
            qrLine = null;
        }
        catch (Exception) { PhoneFailed(); }
    }

    void StopPhone()
    {
        if (qrCode!=null) { qrCode.Dispose(); qrCode=null; }
        qrLine=null;
        if (receiver==null) return;
        try
        {
            receiver.StandardInput.Close();
            if (!receiver.WaitForExit(700)) receiver.Kill();
        }
        catch (InvalidOperationException) {}
        catch (System.ComponentModel.Win32Exception) {}
        finally { receiver.Dispose(); receiver=null; }
    }

    void PhoneClick(PointF p)
    {
        if (PhoneClose.Contains(p)) CloseDialog();
        else if (PhoneStop.Contains(p))
        {
            if (receiver==null) OpenPhone();
            else { StopPhone(); CloseDialog(); }
        }
        else if (networks.Length>1 && PhoneNetwork.Contains(p))
        {
            networkIndex=(networkIndex+1)%networks.Length;
            StartPhone();
        }
    }

    void DrawPhone(Graphics g)
    {
        Fill(g,new RectangleF(308,38,584,598),Color.White);
        Label(g,"Подключить телефон",new RectangleF(320,56,560,38),26,Ink,true,true);
        Label(g,"Подключите телефон к той же сети Wi-Fi.\nНаведите камеру на QR-код и откройте ссылку.",
            new RectangleF(320,99,560,58),18,Muted,false,true);
        if (qrCode!=null)
        {
            var state=g.Save();
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(qrCode,new Rectangle(456,156,288,288));
            g.Restore(state);
        }
        else Label(g,receiver==null ? phoneError : "Готовим QR-код…",new RectangleF(370,180,460,240),20,Ink,true,true);
        if (receiver!=null)
        {
            int received = library.Photos.Count - photosBeforeDialog;
            string note = received>0 ? "Фото получено · В каталоге новых снимков " + received
                : "После закрытия окна приём продолжится.";
            Label(g,note,new RectangleF(320,443,560,40),17,received>0 ? Color.SeaGreen : Muted,false,true);
        }
        if (networks.Length>1) Button(g,PhoneNetwork,networks[networkIndex]+"    ·    Сменить сеть");
        else if (networks.Length==1) Label(g,networks[0],PhoneNetwork,17,Muted,false,true);
        Button(g,PhoneStop,receiver==null ? "Повторить" : "Отключить");
        Button(g,PhoneClose,"Закрыть",true,true);
    }
}
