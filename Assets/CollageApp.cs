using UnityEngine;
using System.IO;

public sealed class CollageApp:MonoBehaviour {
    sealed class CanvasUI:Studio {
        Texture2D sheet=new Texture2D(2,2);
        public override string Folder {get{return Application.streamingAssetsPath;}}
        public CanvasUI(){
            if(!sheet.LoadImage(File.ReadAllBytes(Path.Combine(Folder,"People.png"))))throw new IOException();
            sheet.wrapMode=TextureWrapMode.Clamp;
        }
        static Color C(int c){return new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,255);}
        protected override void Box(int x,int y,int w,int h,int c){
            GUI.color=C(c);GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);GUI.color=Color.white;
        }
        protected override void Text(string s,int x,int y,int w,int h,int size,int c,bool center=false){
            var style=new GUIStyle(GUI.skin.label);
            style.fontSize=size;style.fontStyle=size>=23?FontStyle.Bold:FontStyle.Normal;
            style.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
            style.normal.textColor=C(c);
            GUI.Label(new Rect(x,y,w,h),s,style);
        }
        protected override float Ratio(int id){return sheet.width*0.5f/sheet.height;}
        protected override void Sprite(int id,int x,int y,int w,int h){
            GUI.DrawTextureWithTexCoords(new Rect(x,y,w,h),sheet,new Rect(id*.5f,0,.5f,1));
        }
    }
    CanvasUI ui;
    bool exit;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot(){new GameObject("A6 Studio").AddComponent<CollageApp>();}
    bool CanQuit(){return exit;}
    void Awake(){
        var cam=gameObject.AddComponent<Camera>();
        cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color32(245,244,251,255);
        ui=new CanvasUI();ui.Tick();InvokeRepeating(nameof(Check),.25f,.25f);
        if(!Application.isEditor){
            Screen.fullScreenMode=FullScreenMode.FullScreenWindow;
            Application.wantsToQuit+=CanQuit;
        }
    }
    void Check(){ui.Tick();}
    void OnDestroy(){Application.wantsToQuit-=CanQuit;}
    void OnGUI(){
        float scale=Mathf.Min(Screen.width/1200f,Screen.height/760f);
        if(scale<=0||ui==null)return;
        var origin=new Vector3((Screen.width-1200*scale)/2,(Screen.height-760*scale)/2,0);
        var e=Event.current;
        int x=(int)((e.mousePosition.x-origin.x)/scale),y=(int)((e.mousePosition.y-origin.y)/scale);
        if(e.type==EventType.KeyDown&&e.control&&e.shift&&e.keyCode==KeyCode.Q){exit=true;Application.Quit();}
        if(e.button==0){
            if(e.type==EventType.MouseDown)ui.Down(x,y);
            if(e.type==EventType.MouseDrag)ui.Move(x,y);
            if(e.type==EventType.MouseUp)ui.Up();
        }
        if(e.type==EventType.Repaint){
            var old=GUI.matrix;GUI.matrix=Matrix4x4.TRS(origin,Quaternion.identity,Vector3.one*scale);
            ui.Paint();GUI.matrix=old;
        }
    }
}
