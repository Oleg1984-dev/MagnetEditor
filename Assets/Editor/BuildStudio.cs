using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class BuildStudio {
    [MenuItem("Studio/Build Windows")]
    public static void Build(){
        const string path="Assets/Studio.unity";
        if(!System.IO.File.Exists(path)){
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            if(!EditorSceneManager.SaveScene(scene,path))throw new System.IO.IOException(path);
            EditorSceneManager.CloseScene(scene,true);
        }
        PlayerSettings.productName="A6 Studio";
        PlayerSettings.fullScreenMode=FullScreenMode.FullScreenWindow;
        PlayerSettings.allowFullscreenSwitch=false;
        var report=BuildPipeline.BuildPlayer(new[]{path},"Build/Studio.exe",BuildTarget.StandaloneWindows64,BuildOptions.None);
        if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new System.Exception("Build failed");
    }
}
