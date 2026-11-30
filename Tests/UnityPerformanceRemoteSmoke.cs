using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEngine;
using ASEShaderConverter.Editor;
public static class UnityPerformanceRemoteSmoke
{
 static Process player;
 static double end;
 public static void Run()
 {
   EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
   Directory.CreateDirectory("Artifacts");
   var c=new GameObject("Camera").AddComponent<Camera>();
   c.transform.position=new Vector3(0,0,-5);
   GameObject.CreatePrimitive(PrimitiveType.Cube);
   string scene=AssetDatabase.GenerateUniqueAssetPath("Assets/RemoteFixture.unity");
   EditorSceneManager.SaveScene(c.gameObject.scene,scene);
   PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone,ScriptingImplementation.Mono2x);
   PlayerSettings.runInBackground=true;
   var result=BuildPipeline.BuildPlayer(new[]{scene},"Build/RemoteFixture.exe",BuildTarget.StandaloneWindows64,BuildOptions.Development|BuildOptions.ConnectWithProfiler);
   if(result.summary.result!=BuildResult.Succeeded){EditorApplication.Exit(1);return;}
   player=Process.Start(new ProcessStartInfo(Path.GetFullPath("Build/RemoteFixture.exe"),"-screen-width 320 -screen-height 240 -screen-fullscreen 0 -logFile "+Path.GetFullPath("Artifacts/player.log")){WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false});
   end=EditorApplication.timeSinceStartup+90;
   EditorApplication.update+=Tick;
 }
 static void Tick()
 {
   try{
     var info=ShaderConverterApi.Execute(new ShaderAgentRequest{operation="performanceSnapshot"});
     var ids=info.performance.connectedPlayerIds;
     if(ids.Length>0){
       var remote=ShaderConverterApi.Execute(new ShaderAgentRequest{operation="performanceSnapshot",performancePlayerId=ids[0]});
       if(remote.performance.samples.Length>=3 && remote.performance.samples.Last().values[0]>0 && remote.performance.samples.Last().values[5]>0){
         Directory.CreateDirectory("Artifacts");
         var sample = remote.performance.samples.Last();
         File.WriteAllText("Artifacts/remote-performance.json",JsonUtility.ToJson(new Report {
           version = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ShaderConverterApi).Assembly)?.version,
           unity = Application.unityVersion, pipeline = "Built-in", status = "Passed", count = 4,
           fps = sample.values[0], drawCalls = sample.values[5], playerId = remote.performance.playerId
         }, true));
         Finish(0);return;
       }
     }
     if(EditorApplication.timeSinceStartup>end)Finish(2);
   }catch(Exception e){UnityEngine.Debug.LogException(e);Finish(3);}
 }
 [Serializable] sealed class Report { public string version, unity, pipeline, status; public int count, playerId; public double fps, drawCalls; }
 static void Finish(int code){EditorApplication.update-=Tick;if(player!=null&&!player.HasExited)player.Kill();EditorApplication.Exit(code);}
}
