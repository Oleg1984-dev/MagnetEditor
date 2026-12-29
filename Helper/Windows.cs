using System;
using System.IO;
using System.Drawing;
using System.Drawing.Printing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Threading;
using System.Printing;

class WindowsStudio:Studio {
    public override string Folder {get{return AppDomain.CurrentDomain.BaseDirectory;}}
    Bitmap sheet;
    public Graphics g;
    public WindowsStudio(){
#if PORTABLE
        sheet=new Bitmap(typeof(WindowsStudio).Assembly.GetManifestResourceStream("People.png"));
#else
        sheet=new Bitmap(Path.Combine(Folder,"People.png"));
#endif
    }
    static Color C(int c){return Color.FromArgb(c|unchecked((int)0xff000000));}
    protected override void Box(int x,int y,int w,int h,int c){
        using(var brush=new SolidBrush(C(c))) g.FillRectangle(brush,x,y,w,h);
    }
    protected override void Text(string s,int x,int y,int w,int h,int size,int c,bool center=false){
        using(var f=new Font("Segoe UI",size,size>=23?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(C(c)))
        using(var fmt=new StringFormat{LineAlignment=StringAlignment.Center,Alignment=center?StringAlignment.Center:StringAlignment.Near})
            g.DrawString(s,f,b,new Rectangle(x,y,w,h),fmt);
    }
    protected override float Ratio(int id){return sheet.Width*0.5f/sheet.Height;}
    protected override void Sprite(int id,int x,int y,int w,int h){
        g.DrawImage(sheet,new Rectangle(x,y,w,h),new Rectangle(id*sheet.Width/2,0,sheet.Width/2,sheet.Height),GraphicsUnit.Pixel);
    }
    void Card(Graphics target,RectangleF area,int[] v){
        g=target;
        var state=g.Save();
        g.TranslateTransform(area.X,area.Y);
        g.ScaleTransform(area.Width/W,area.Height/H);
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        Box(0,0,W,H,Colors[v[0]]);
        int h=ImageHeight(v[4]), w=(int)(h*Ratio(v[1]));
        Sprite(v[1],v[2]-w/2,v[3]-h/2,w,h);
        g.Restore(state);
    }
    static RectangleF Fit(float w,float h,RectangleF printable){
        var r=RectangleF.Intersect(printable,new RectangleF(0,h/2,w,h/2));
        if(r.Width<=0||r.Height<=0)throw new InvalidOperationException();
        float k=Math.Min(r.Width/105,r.Height/74);
        return new RectangleF(r.X+(r.Width-k*105)/2,r.Y+(r.Height-k*74)/2,k*105,k*74);
    }
    int Print(int[] v){
        bool owns;
        using(var gate=new Mutex(true,@"Local\A6StudioPrint",out owns)){
            if(!owns||Remaining()>0)return 2;
            using(var doc=new PrintDocument()){
                if(!doc.PrinterSettings.IsValid)return 3;
                string name=doc.PrinterSettings.PrinterName;
                if(name.IndexOf("PDF",StringComparison.OrdinalIgnoreCase)>=0||name.Contains("XPS")||name.Contains("OneNote")||name=="Fax")return 3;
                using(var server=new LocalPrintServer())
                using(var q=server.DefaultPrintQueue){
                    if(q==null||!String.Equals(q.FullName,name,StringComparison.OrdinalIgnoreCase))return 3;
                    q.Refresh();
                    if(q.NumberOfJobs>0)return 2;
                    if(q.IsOffline||q.IsInError||q.IsPaused||q.IsOutOfPaper||q.IsPaperJammed)return 3;
                }
                PaperSize paper=null;
                foreach(PaperSize s in doc.PrinterSettings.PaperSizes)
                    if(Math.Abs(s.Width-413)<=3&&Math.Abs(s.Height-583)<=3){paper=s;break;}
                if(paper==null)return 4;
                doc.DefaultPageSettings.PaperSize=paper;
                doc.DefaultPageSettings.Landscape=false;
                doc.PrinterSettings.Copies=1;
                doc.PrintController=new StandardPrintController();
                doc.DocumentName="A6 Studio";
                doc.PrintPage+=(sender,e)=>{
                    if(Math.Abs(e.PageBounds.Width-413)>3||Math.Abs(e.PageBounds.Height-583)>3)throw new InvalidOperationException();
                    var r=Fit(e.PageBounds.Width,e.PageBounds.Height,e.PageSettings.PrintableArea);
                    r.Offset(-e.PageSettings.HardMarginX,-e.PageSettings.HardMarginY);
                    Card(e.Graphics,r,v);
                    e.HasMorePages=false;
                };
                Directory.CreateDirectory(Path.GetDirectoryName(Stamp));
                File.WriteAllText(Stamp,DateTime.UtcNow.Ticks.ToString());
                doc.Print();
                return 0;
            }
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            var app=new WindowsStudio();
            if(args.Length==6&&args[0]=="print")return app.Print(Array.ConvertAll(Array.FindAll(args,a=>a!="print"),int.Parse));
            if(args.Length==1&&args[0]=="preview"){
                using(var img=new Bitmap(1240,1748))
                using(var gr=Graphics.FromImage(img)){
                    gr.Clear(Color.White);
                    app.Card(gr,Fit(1240,1748,new RectangleF(0,0,1240,1748)),new[]{0,0,350,247,80});
                    img.SetResolution(300,300);img.Save("A6.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                using(var img=new Bitmap(1200,760))
                using(app.g=Graphics.FromImage(img)){app.Paint();img.Save("Studio.png",System.Drawing.Imaging.ImageFormat.Png);}
                return 0;
            }
            Application.EnableVisualStyles();
            Application.Run(new Kiosk(app));return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 5;}
    }
}
class Kiosk:Form{
    WindowsStudio ui;
    bool exit;
    float scale=1,ox,oy;
    System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=250};
    public Kiosk(WindowsStudio studio){
        ui=studio;DoubleBuffered=true;FormBorderStyle=FormBorderStyle.None;WindowState=FormWindowState.Maximized;
        BackColor=Color.FromArgb(245,244,251);Text="Моя открытка";
        KeyDown+=(s,e)=>{if(e.Control&&e.Shift&&e.KeyCode==Keys.Q){exit=true;Close();}};
        FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing&&!exit)e.Cancel=true;};
        MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left)ui.Down((int)((e.X-ox)/scale),(int)((e.Y-oy)/scale));Invalidate();};
        MouseMove+=(s,e)=>{if(e.Button==MouseButtons.Left){ui.Move((int)((e.X-ox)/scale),(int)((e.Y-oy)/scale));Invalidate();}};
        MouseUp+=(s,e)=>ui.Up();
        timer.Tick+=(s,e)=>{ui.Tick();Invalidate();};ui.Tick();timer.Start();
    }
    protected override void OnPaint(PaintEventArgs e){
        scale=Math.Min(ClientSize.Width/1200f,ClientSize.Height/760f);
        if(scale<=0)return;
        ox=(ClientSize.Width-1200*scale)/2;oy=(ClientSize.Height-760*scale)/2;
        ui.g=e.Graphics;ui.g.TranslateTransform(ox,oy);ui.g.ScaleTransform(scale,scale);
        ui.g.InterpolationMode=InterpolationMode.HighQualityBicubic;ui.Paint();
    }
}


