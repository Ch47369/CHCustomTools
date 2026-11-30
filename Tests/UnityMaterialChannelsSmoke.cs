using System;
using System.IO;
using System.Reflection;
using ASEShaderConverter.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public static class UnityMaterialChannelsSmoke
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Host = typeof(ASEShaderConverterWindow).Assembly;
    static readonly Type Preview = Host.GetType("ASEShaderConverter.Editor.MaterialChannelPreview");
    static readonly Type Settings = Host.GetType("ASEShaderConverter.Editor.CHSceneToolSettings");
    static readonly Type Channel = Host.GetType("ASEShaderConverter.Editor.MaterialChannel");
    static readonly Type Mapping = Preview.GetNestedType("Mapping", BindingFlags.NonPublic);
    static SceneView view;
    static GameObject model;
    static Material original;
    static Texture2D texture;
    static int checks, step;
    static double start;
    static string errors;
    static object Call(Type type, string name, params object[] args) => type.GetMethod(name, Static).Invoke(null, args);
    static T State<T>(string name) => (T)Preview.GetProperty(name, Static).GetValue(null);
    static void Check(bool check, string name)
    {
        if (!check) throw new InvalidOperationException(name);
        checks++;
        Debug.Log("Material channel smoke: " + name);
    }

    public static void Run()
    {
        try
        {
            CHValidationInput.Install();
            Application.logMessageReceived += Log;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.aseshader.handwritten-converter/Editor/MaterialChannels/MaterialChannelPreview.shader");
            Check(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "Preview shader is supported");
            model = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            model.layer = 29;
            original = new Material(shader);
            original.SetColor("_Tint", Color.red);
            model.GetComponent<Renderer>().sharedMaterial = original;
            Selection.activeGameObject = model;
            view = EditorWindow.GetWindow<SceneView>();
            view.position = new Rect(30, 30, 820, 620);
            view.Focus();
            Call(Settings, "SetMaterialBinding", 0, KeyCode.C, EventModifiers.None);
            Call(Settings, "SetMaterialBinding", 1, KeyCode.C, EventModifiers.Shift);
            Call(Settings, "SetMaterialBinding", 2, KeyCode.M, EventModifiers.None);
            Check(!(bool)Call(Settings, "SetMaterialBinding", 0, KeyCode.M, EventModifiers.None), "Duplicate shortcut rejected");
            start = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }
        catch (Exception e) { Finish(e); }
    }

    static void Log(string message, string stack, LogType kind)
    {
        if (kind == LogType.Error || kind == LogType.Exception || kind == LogType.Assert) errors = message + "\n" + stack;
    }

    static void Press(KeyCode key, EventModifiers mods = 0)
    {
        CHValidationInput.Send(view, new Event { type = EventType.KeyDown, keyCode = key, modifiers = mods });
        CHValidationInput.Send(view, new Event { type = EventType.KeyUp, keyCode = key, modifiers = mods });
    }

    static void Tick()
    {
        double elapsed = EditorApplication.timeSinceStartup - start;
        if (elapsed < 2.0) return;
        if (step == 0 && EditorWindow.focusedWindow != view && elapsed < 10.0)
        {
            view.Focus();
            return;
        }
        try
        {
            if (errors != null) throw new Exception(errors);
            switch (step++)
            {
                case 0:
                    Press(KeyCode.C);
                    Check(State<bool>("Active") && Preview.GetProperty("Channel", Static).GetValue(null).ToString() == "BaseColor", "Scene C starts with Base Color");
                    Press(KeyCode.C);
                    Check(Preview.GetProperty("Channel", Static).GetValue(null).ToString() == "Normal", "Scene C cycles to Normal");
                    Press(KeyCode.C, EventModifiers.Shift);
                    Check(State<bool>("Effect"), "Scene Shift+C switches to isolated lighting");
                    Press(KeyCode.M);
                    Check(!State<bool>("Active"), "Scene M restores original materials");
                    Check((bool)Call(Settings, "SetMaterialBinding", 0, KeyCode.K, EventModifiers.Control), "Cycle shortcut can be reassigned");
                    Press(KeyCode.C);
                    Check(!State<bool>("Active"), "Old shortcut no longer cycles");
                    Press(KeyCode.K, EventModifiers.Control);
                    Check(State<bool>("Active"), "Reassigned key takes effect in Scene");
                    texture = new Texture2D(32, 32, TextureFormat.RGBA32, false, true);
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                        {
                            float west = Mathf.Sin(x / 32f * Mathf.PI * 8) * .5f + .5f;
                            float north = Mathf.Cos(y / 32f * Mathf.PI * 6) * .5f + .5f;
                            texture.SetPixel(x, y, new Color(west, north, .82f, west));
                        }
                    texture.Apply();
                    foreach (var value in Enum.GetValues(Channel))
                    {
                        var map = Activator.CreateInstance(Mapping);
                        Mapping.GetField("texture").SetValue(map, texture);
                        Call(Preview, "SetMapping", original, value, map);
                    }
                    break;
                case 1:
                    VerifyRendering();
                    Check(errors == null, "No Scene rendering or shader errors");
                    Finish(null);
                    break;
            }
        }
        catch (Exception e) { Finish(e); }
    }

    static void VerifyRendering()
    {
        var source = model.GetComponent<Renderer>();
        bool sceneDirty = model.scene.isDirty;
        var camera = new GameObject("Material channel render test").AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 1 << model.layer;
        camera.transform.position = new Vector3(0, 0, -2.6f);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var target = RenderTexture.GetTemporary(256, 256, 24);
        var tex = new Texture2D(256, 256, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            Color32[] Render(CameraType type, string name)
            {
                camera.cameraType = type;
                camera.Render();
                RenderTexture.active = target;
                tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                tex.Apply();
                if (name != null) File.WriteAllBytes("Artifacts/" + name + ".png", tex.EncodeToPNG());
                return tex.GetPixels32();
            }
            Directory.CreateDirectory("Artifacts");
            var normalBefore = Render(CameraType.Game, "normal-material");
            Call(Preview, "RestoreOriginal");
            var sceneBefore = Render(CameraType.SceneView, "normal-scene");
            foreach (var value in Enum.GetValues(Channel))
            {
                if (State<bool>("Effect")) Call(Preview, "ToggleEffect");
                Call(Preview, "Select", value);
                Call(Preview, "Update");
                var raw = Render(CameraType.SceneView, value + "-texture");
                Call(Preview, "ToggleEffect");
                Call(Preview, "Update");
                var lit = Render(CameraType.SceneView, value + "-lighting");
                Check(Error(raw, sceneBefore) > 5, value + " Scene camera displays channel instead of source material");
                Check(Error(lit, raw) > 2, value + " isolated lighting differs from texture colors");
                Check(!source.forceRenderingOff && source.sharedMaterial == original, value + " source renderer restored after Scene rendering");
            }
            var normal = Enum.Parse(Channel, "Normal");
            var height = Enum.Parse(Channel, "Height");
            var empty = Activator.CreateInstance(Mapping);
            var assigned = Activator.CreateInstance(Mapping);
            Mapping.GetField("texture").SetValue(assigned, texture);
            if (State<bool>("Effect")) Call(Preview, "ToggleEffect");
            Call(Preview, "Select", normal);
            Call(Preview, "Update");
            Call(Preview, "SetMapping", original, normal, empty);
            Call(Preview, "SetMapping", original, height, empty);
            Call(Preview, "SetRawNormals", false);
            var meshOnly = Render(CameraType.SceneView, "Normal-mesh-only");
            Call(Preview, "SetRawNormals", true);
            var flat = Render(CameraType.SceneView, "Normal-unassigned-raw");
            Check(Error(meshOnly, flat) > 5, "Combined preview retains geometric normals without any maps");
            Call(Preview, "SetMapping", original, normal, assigned);
            var rawNormal = Render(CameraType.SceneView, "Normal-raw-map");
            Check(Error(rawNormal, flat) > 3, "Raw mode shows the assigned tangent-space map");
            Call(Preview, "SetRawNormals", false);
            var withNormal = Render(CameraType.SceneView, "Normal-and-mesh");
            Check(Error(withNormal, meshOnly) > 3, "Normal map contributes without a Height map");
            Call(Preview, "SetMapping", original, height, assigned);
            var withHeight = Render(CameraType.SceneView, "Normal-height-and-mesh");
            Check(Error(withHeight, withNormal) > 2, "Height changes the combined normal visualization");
            Check(Error(Render(CameraType.Game, null), normalBefore) < 1, "Game camera always renders original material");
            Press(KeyCode.M);
            Check(!State<bool>("Active"), "Scene M exits persistent channel mode");
            var restored = Render(CameraType.SceneView, "restored-scene");
            double sceneError = Error(restored, sceneBefore);
            Check(sceneError < 1, "Restored Scene camera renders original material, mean RGB byte error " + sceneError.ToString("F3"));
            Check(model.scene.isDirty == sceneDirty, "Preview does not alter scene dirty state");
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camera.gameObject);
        }
    }

    static double Error(Color32[] a, Color32[] b)
    {
        double sum = 0;
        for (int y = 80; y < 176; y++)
            for (int x = 80; x < 176; x++)
            {
                int i = y * 256 + x;
                sum += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
            }
        return sum / (96 * 96 * 3);
    }

    [Serializable]
    sealed class Report { public string unity, version, pipeline, status, failure; public int count; }

    static void Finish(Exception error)
    {
        Application.logMessageReceived -= Log;
        EditorApplication.update -= Tick;
        Call(Preview, "RestoreOriginal");
        if (texture != null) Object.DestroyImmediate(texture);
        if (original != null) Object.DestroyImmediate(original);
        Call(Settings, "SetMaterialBinding", 0, KeyCode.C, EventModifiers.None);
        Directory.CreateDirectory("Artifacts");
        File.WriteAllText("Artifacts/material-channels.json", JsonUtility.ToJson(new Report
        {
            unity = Application.unityVersion,
            version = UnityEditor.PackageManager.PackageInfo.FindForAssembly(Host)?.version,
            pipeline = GraphicsSettings.currentRenderPipeline?.GetType().Name ?? "Built-in",
            status = error == null ? "Passed" : "Failed",
            failure = error?.ToString(),
            count = checks
        }, true));
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
