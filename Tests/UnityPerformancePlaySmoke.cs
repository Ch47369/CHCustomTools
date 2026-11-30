using System;
using System.IO;
using System.Reflection;
using System.Linq;
using ASEShaderConverter.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class UnityPerformancePlaySmoke
{
    const string Key = "CH.PerformancePlay081";
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static Type Capture => typeof(ASEShaderConverterWindow).Assembly.GetType("ASEShaderConverter.Editor.PerformanceCapture");
    static double deadline;
    static bool started;
    static string requestName;

    static UnityPerformancePlaySmoke()
    {
        if (SessionState.GetBool(Key, false))
        {
            deadline = EditorApplication.timeSinceStartup + 45;
            EditorApplication.update += Tick;
        }
    }

    public static void Run()
    {
        try
        {
            SessionState.SetBool(Key, true);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Performance Camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(0, 0, -6);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            for (int index = 0; index < 5; index++)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.transform.position = new Vector3(index - 2, 0, 0);
            }
            EditorSceneManager.SaveScene(camera.gameObject.scene, AssetDatabase.GenerateUniqueAssetPath("Assets/PerformancePlayScene.unity"));
            deadline = EditorApplication.timeSinceStartup + 45;
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }
        catch (Exception error) { Finish(error, null); }
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("No actual Play rendering counters received");
            if (!EditorApplication.isPlaying) return;
            if (!started)
            {
                started = true;
                var gameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                EditorWindow.GetWindow(gameView).Focus();
                Capture.GetMethod("Start", Static).Invoke(null, null);
                Capture.GetMethod("Reset", Static).Invoke(null, null);
            }
            var frames = (Array)Capture.GetMethod("Samples", Static).Invoke(null, null);
            if (frames.Length < 20) return;
            var values = frames.Cast<object>().Select(frame => (double[])frame.GetType()
                .GetField("values", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(frame)).ToArray();
            var valid = values.LastOrDefault(v => v[0] > 0 && v[1] > 0 && v[5] > 0 && v[10] > 0 &&
                v[6] > 0 && v[7] > 0 && v[8] > 0);
            if (valid == null) return;
            if (requestName == null)
            {
                requestName = "performance-play-" + Guid.NewGuid().ToString("N") + ".json";
                string folder = Path.Combine(ShaderAgentInbox.Root, "requests");
                Directory.CreateDirectory(folder);
                string requestPath = Path.Combine(folder, requestName);
                File.WriteAllText(requestPath + ".tmp", JsonUtility.ToJson(new ShaderAgentRequest { operation = "performanceSnapshot" }));
                File.Move(requestPath + ".tmp", requestPath);
                return;
            }
            string responsePath = Path.Combine(ShaderAgentInbox.Root, "responses", requestName);
            if (!File.Exists(responsePath)) return;
            var response = JsonUtility.FromJson<ShaderAgentResponse>(File.ReadAllText(responsePath));
            if (!response.success || response.performance == null || response.performance.source != "Play" ||
                response.performance.samples.Length == 0) throw new InvalidOperationException("Play-time Agent file response invalid");
            Directory.CreateDirectory("Artifacts");
            Capture.GetMethod("Export", Static).Invoke(null, new object[] { Path.GetFullPath("Artifacts/performance-play.csv") });
            Finish(null, valid);
        }
        catch (Exception error) { Finish(error, null); }
    }

    [Serializable]
    sealed class Report
    {
        public string unity, version, pipeline, status, failure;
        public int count;
        public double fps, frameMs, drawCalls, batches, setPass, triangles, memoryMiB;
    }

    static void Finish(Exception error, double[] values)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseBool(Key);
        Capture.GetMethod("Stop", Static).Invoke(null, null);
        Directory.CreateDirectory("Artifacts");
        File.WriteAllText("Artifacts/performance-play.json", JsonUtility.ToJson(new Report
        {
            unity = Application.unityVersion,
            version = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ASEShaderConverterWindow).Assembly)?.version,
            pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.GetType().Name ?? "Built-in",
            status = error == null ? "Passed" : "Failed",
            failure = error?.ToString(),
            count = error == null ? 9 : 0,
            fps = values?[0] ?? 0, frameMs = values?[1] ?? 0, drawCalls = values?[5] ?? 0, batches = values?[6] ?? 0,
            setPass = values?[7] ?? 0, triangles = values?[8] ?? 0, memoryMiB = values?[10] ?? 0
        }, true));
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
