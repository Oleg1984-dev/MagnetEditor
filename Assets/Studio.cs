using System;
using System.IO;
using System.Diagnostics;

public abstract class Studio {
    public const int Width=1200, Height=760;
    public const int W=700,H=493,X=55,Y=157;
    public static readonly int[] Colors={0xA7E5D8,0xFFC288,0xFFD4DE,0xBBD8FF,0xCEBFFA,0xFFEA88,0x24426B,0xFFFFFF};
    const int Ink=0x172843,Accent=0x5841CC;
    int bg,person,zoom=80,x=350,y=247,dx,dy;
    bool dragging;
    Process worker;
    string message="Одно нажатие — одна копия";
#if STUDIO_TEST
    public static string Stamp=Path.GetTempFileName();
    public bool called;
#else
    public static string Stamp { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"A6Studio","last.txt");} }
#endif
    public static int Remaining(){
        long t;
        if(!File.Exists(Stamp)) return 0;
        if(!long.TryParse(File.ReadAllText(Stamp),out t)) throw new IOException();
        return Math.Max(0,(int)Math.Ceiling(60-(DateTime.UtcNow.Ticks-t)/10000000.0));
    }
    public abstract string Folder {get;}
    protected abstract void Box(int x,int y,int w,int h,int color);
    protected abstract void Text(string s,int x,int y,int w,int h,int size,int color,bool center=false);
    protected abstract void Sprite(int id,int x,int y,int w,int h);
    protected abstract float Ratio(int id);
    public static int ImageHeight(int zoom){return H*zoom/100;}
    int ih { get{return ImageHeight(zoom);} }
    int iw { get{return (int)(ih*Ratio(person));} }
    void Clamp(){
        x=Math.Max(iw/2,Math.Min(W-(iw+1)/2,x));
        y=Math.Max(ih/2,Math.Min(H-(ih+1)/2,y));
    }
    static bool Hit(int a,int b,int l,int t,int w,int h){return a>=l&&b>=t&&a<l+w&&b<t+h;}
    public void Down(int a,int b){
        if(Hit(a,b,X+x-iw/2,Y+y-ih/2,iw,ih)){dragging=true;dx=a-x;dy=b-y;}
        for(int i=0;i<8;i++) if(Hit(a,b,818+i%4*81,202+i/4*64,70,54)) bg=i;
        for(int i=0;i<2;i++) if(Hit(a,b,818+i*162,383,151,134)){person=i;Clamp();}
        if(Hit(a,b,818,539,54,46))zoom=Math.Max(30,zoom-10);
        if(Hit(a,b,1077,539,54,46))zoom=Math.Min(100,zoom+10);
        Clamp();
        if(Hit(a,b,818,610,313,66)&&worker==null&&delay==0){
            try {
#if STUDIO_TEST
                called=true;
#else
                worker=Process.Start(new ProcessStartInfo(Path.Combine(Folder,"Collage.exe"),
                    "print "+bg+" "+person+" "+x+" "+y+" "+zoom){UseShellExecute=false,CreateNoWindow=true});
                message="Проверяем принтер…";
#endif
            } catch {message="Модуль печати недоступен";}
        }
    }
    public void Move(int a,int b){if(dragging){x=a-dx;y=b-dy;Clamp();}}
    public void Up(){dragging=false;}
    int delay;
    public void Tick(){
        if(worker!=null&&worker.HasExited){
            int code=worker.ExitCode;
            worker.Dispose();worker=null;
            message=code==0?"Отправлено на принтер":code==2?"Дождитесь окончания печати":code==3?"Проверьте принтер по умолчанию":code==4?"Принтер не поддерживает A6":"Ошибка печати. Проверьте очередь";
        }
        try{delay=Remaining();}catch{delay=-1;message="Нет доступа к таймеру печати";}
    }
    public void Paint(){
        Box(0,0,1200,760,0xF5F4FB);
        Text("Моя открытка",55,26,700,62,41,Ink);
        Text("Перетащите героя мышкой",56,91,700,37,21,0x56647F);
        Box(X,Y,W,H,Colors[bg]);
        Sprite(person,X+x-iw/2,Y+y-ih/2,iw,ih);
        Box(55,671,44,64,Ink);Box(57,673,40,60,0xffffff);Box(57,703,40,30,Colors[bg]);
        Text("A6   /   105 × 148 мм   /   коллаж в нижней половине",116,675,650,55,18,Ink);
        Box(790,135,369,596,0xFFFFFF);
        Text("01    Цвет фона",818,149,313,43,23,Ink);
        for(int i=0;i<8;i++){
            int a=818+i%4*81,b=202+i/4*64;
            Box(a,b,70,54,i==bg?Ink:0xDFE2EB);
            int k=i==bg?4:1;Box(a+k,b+k,70-2*k,54-2*k,Colors[i]);
        }
        Text("02    Герой",818,331,313,43,23,Ink);
        for(int i=0;i<2;i++){
            int a=818+i*162;
            Box(a,383,151,134,i==person?Accent:0xEAEAF3);Box(a+3,386,145,128,0xF5F4FB);
            int w=(int)(120*Ratio(i)); Sprite(i,a+(151-w)/2,390,w,120);
        }
        for(int i=0;i<2;i++){
            int a=818+i*259;Box(a,539,54,46,0xEDE9FF);Text(i==0?"−":"+",a,538,54,46,28,Accent,true);
        }
        Text("Размер  "+zoom+"%",872,539,205,46,19,Ink,true);
        bool ready=worker==null&&delay==0;
        Box(818,610,313,66,ready?Accent:0x56647F);
        Text(ready?"Печать":worker!=null?"Отправляем…":delay>0?"Подождите "+delay+" с":"Недоступно",818,610,313,66,23,0xffffff,true);
        Text(message,800,680,350,44,16,Ink,true);
    }
}

