using System;
using System.IO;
using System.Drawing;
class Test:Studio {
    public override string Folder {get{return ".";}}
    int left,top,id,width,background;
    protected override float Ratio(int i){return .5f;}
    protected override void Box(int x,int y,int w,int h,int c){if(w==W)background=c;}
    protected override void Text(string s,int x,int y,int w,int h,int size,int c,bool center=false){}
    protected override void Sprite(int i,int x,int y,int w,int h){if(x<800){left=x;top=y;id=i;width=w;}}
    static void Check(bool ok){if(!ok)throw new Exception();}
    static void Main(){
        var t=new Test();t.Down(920,220);t.Down(1040,450);t.Down(1100,560);
        t.Down(405,404);t.Move(-900,999);t.Up();t.Paint();
        Check(t.left==X&&t.top==Y+H-ImageHeight(90)&&t.id==1&&t.background==Colors[1]&&t.width==ImageHeight(90)/2);
        using(var page=new Bitmap("A6.png")){
            Check(page.Width==1240&&page.Height==1748);
            for(int y=0;y<874;y++)for(int x=0;x<1240;x++)Check(page.GetPixel(x,y).ToArgb()==Color.White.ToArgb());
            Check((page.GetPixel(10,1000).ToArgb()&0xffffff)==Colors[0]);
        }
        File.WriteAllText(Stamp,DateTime.UtcNow.Ticks.ToString());Check(Remaining()>0);
        t.Tick();for(int i=0;i<50;i++)t.Down(930,640);
        Check(!t.called);File.Delete(Stamp);
        Console.WriteLine("OK");
    }
}

