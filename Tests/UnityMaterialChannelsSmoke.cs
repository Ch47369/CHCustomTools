using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections;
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
    static readonly Type ShaderMapping = Preview.GetNestedType("ShaderMapping", BindingFlags.NonPublic);
    static readonly Type Inputs = Host.GetType("ASEShaderConverter.Editor.MaterialChannelInputs");
    static readonly Type Diagnostics = Host.GetType("ASEShaderConverter.Editor.MaterialDiagnostics");
    static readonly Type Heatmap = Host.GetType("ASEShaderConverter.Editor.DrawCallHeatmap");
    static readonly Type Capture = Host.GetType("ASEShaderConverter.Editor.PerformanceCapture");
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
        if (elapsed < 2.0)
        {
            if (step == 2) { view.Repaint(); EditorApplication.QueuePlayerLoopUpdate(); }
            return;
        }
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
                    Check(!string.IsNullOrEmpty((string)Call(Preview, "StatusText")), "Channel switch shows a transient status");
                    var statusRect = (Rect)Call(Preview, "StatusRect", 820f, 620f, 170f);
                    Check(Mathf.Abs(statusRect.center.x - 410f) < .01f && statusRect.y > 520, "Status is horizontally centered near the bottom");
                    Press(KeyCode.C);
                    Check(Preview.GetProperty("Channel", Static).GetValue(null).ToString() == "Normal", "Scene C cycles to Normal");
                    Press(KeyCode.C, EventModifiers.Shift);
                    Check(State<bool>("Effect"), "Scene Shift+C switches to actual-material diagnosis");
                    Press(KeyCode.M);
                    Check(!State<bool>("Active"), "Scene M restores original materials");
                    Check(!string.IsNullOrEmpty((string)Call(Preview, "StatusText")), "Restoring material shows status");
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
                    start = EditorApplication.timeSinceStartup;
                    break;
                case 1:
                    Check(Call(Preview, "StatusText") == null, "Status disappears after its timeout while channel remains active");
                    VerifyRendering();
                    ASEShaderConverterWindow.OpenDrawCalls();
                    Host.GetType("ASEShaderConverter.Editor.PerformancePanel").GetField("tab", Static).SetValue(null, 0);
                    Call(Capture, "Start");
                    Call(Capture, "Reset");
                    start = EditorApplication.timeSinceStartup;
                    break;
                case 2:
                    VerifyPerformance();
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
                var lit = Render(CameraType.SceneView, value + "-diagnostics");
                Check(Error(raw, sceneBefore) > 5, value + " Scene camera displays channel instead of source material");
                Check(Error(lit, sceneBefore) < 1, value + " diagnosis starts with actual original material");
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
            view.Focus();
            Press(KeyCode.M);
            Check(!State<bool>("Active"), "Scene M exits persistent channel mode");
            var restored = Render(CameraType.SceneView, "restored-scene");
            double sceneError = Error(restored, sceneBefore);
            Check(sceneError < 1, "Restored Scene camera renders original material, mean RGB byte error " + sceneError.ToString("F3"));
            Check(model.scene.isDirty == sceneDirty, "Preview does not alter scene dirty state");
            VerifyDiagnostics(source, camera, Render);
            VerifyAutomaticInputs(source, Render);
            VerifyDrawCalls(source, camera, Render);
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

    static object Resolve(Material material, string channel) => Call(Inputs, "Resolve", material, Enum.Parse(Channel, channel));
    static T InputField<T>(object input, string name) => (T)input.GetType().GetField(name).GetValue(input);

    static void CheckInput(Material material, string channel, string property, string component = null)
    {
        var input = Resolve(material, channel);
        Check(InputField<string>(input, "property") == property && InputField<Texture>(input, "texture") == material.GetTexture(property),
            channel + " resolves the assigned " + property + " texture");
        if (component != null)
            Check(input.GetType().GetField("component").GetValue(input).ToString() == component, channel + " resolves packed " + component);
    }

    static void VerifyAutomaticInputs(Renderer source, Func<CameraType, string, Color32[]> render)
    {
        const string shaderPath = "Assets/CustomChannelFixture.shader";
        File.WriteAllText(shaderPath, @"Shader ""Hidden/CH/CustomChannelFixture"" {
Properties {
_BaseTex (""Base Tex"", 2D) = ""white"" {}
_NormalTex (""Normal Tex"", 2D) = ""bump"" {}
_ORMTex (""ORM Tex"", 2D) = ""white"" {}
_CustomA (""Curvature"", 2D) = ""white"" {}
_CustomB (""Unknown"", 2D) = ""white"" {}
_MinSmoothness (""Minimum"", Float) = 0.2
_MaxSmoothness (""Maximum"", Float) = 0.8
_OcclusionStrength (""AO strength"", Float) = 0.75
}
SubShader { Pass {} }
}");
        AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        var material = new Material(shader);
        var height = new Texture2D(2, 2) { name = "Artifact_Height" };
        try
        {
            material.SetTexture("_BaseTex", texture);
            material.SetTexture("_NormalTex", texture);
            material.SetTexture("_ORMTex", texture);
            material.SetTexture("_CustomA", texture);
            material.SetTexture("_CustomB", height);
            CheckInput(material, "BaseColor", "_BaseTex");
            CheckInput(material, "Normal", "_NormalTex");
            CheckInput(material, "AO", "_ORMTex", "Red");
            CheckInput(material, "Roughness", "_ORMTex", "Green");
            CheckInput(material, "Metallic", "_ORMTex", "Blue");
            CheckInput(material, "Curvature", "_CustomA");
            CheckInput(material, "Height", "_CustomB");
            var roughness = Resolve(material, "Roughness");
            Check(Mathf.Abs(InputField<float>(roughness, "scale") - .6f) < .0001f &&
                Mathf.Abs(InputField<float>(roughness, "bias") - .2f) < .0001f, "Packed roughness handles smoothness bounds");
            source.sharedMaterial = material;
            Call(Preview, "Select", Enum.Parse(Channel, "BaseColor"));
            Call(Preview, "Update");
            var automatic = render(CameraType.SceneView, "custom-base-color");
            var manual = Activator.CreateInstance(Mapping);
            Mapping.GetField("texture").SetValue(manual, texture);
            Call(Preview, "SetMapping", material, Enum.Parse(Channel, "BaseColor"), manual);
            Check(Error(automatic, render(CameraType.SceneView, null)) < 1, "Automatic custom BaseTex renders the assigned texture");
            Call(Preview, "SetMapping", material, Enum.Parse(Channel, "BaseColor"), Activator.CreateInstance(Mapping));
            var saved = Activator.CreateInstance(ShaderMapping);
            ShaderMapping.GetField("property").SetValue(saved, "_CustomA");
            ShaderMapping.GetField("uv").SetValue(saved, 1);
            Call(Preview, "SetShaderMapping", shader, Enum.Parse(Channel, "BaseColor"), saved);
            var cache = Preview.GetField("ShaderMappings", Static).GetValue(null);
            cache.GetType().GetMethod("Clear").Invoke(cache, null);
            var second = new Material(shader);
            try
            {
                second.SetTexture("_CustomA", height);
                object[] arguments = { second, Enum.Parse(Channel, "BaseColor"), 0 };
                var input = Call(Preview, "ResolveInput", arguments);
                Check(InputField<Texture>(input, "texture") == height && (int)arguments[2] == 1,
                    "Saved shader mapping reloads and uses each material's own texture and UV");
            }
            finally { Object.DestroyImmediate(second); }
            Call(Preview, "SetShaderMapping", shader, Enum.Parse(Channel, "BaseColor"), Activator.CreateInstance(ShaderMapping));
            Call(Preview, "RestoreOriginal");
            source.sharedMaterial = original;

            // Optional local-only fixture uses the actual user's material, never included in the package.
            var artifact = AssetDatabase.LoadAssetAtPath<Material>("Assets/PrivateChannelFixture/Artifact.mat");
            if (artifact != null)
            {
                CheckInput(artifact, "BaseColor", "_BaseTex");
                CheckInput(artifact, "Normal", "_NormalTex");
                CheckInput(artifact, "AO", "_ORMTex", "Red");
                CheckInput(artifact, "Roughness", "_ORMTex", "Green");
                CheckInput(artifact, "Metallic", "_ORMTex", "Blue");
                source.sharedMaterial = artifact;
                Call(Preview, "Select", Enum.Parse(Channel, "BaseColor"));
                Call(Preview, "Update");
                var actual = render(CameraType.SceneView, "artifact-base-color");
                var map = Activator.CreateInstance(Mapping);
                Mapping.GetField("texture").SetValue(map, artifact.GetTexture("_BaseTex"));
                Call(Preview, "SetMapping", artifact, Enum.Parse(Channel, "BaseColor"), map);
                Check(Error(actual, render(CameraType.SceneView, null)) < 1, "Actual artifact Base Color matches explicitly assigned texture");
                Call(Preview, "RestoreOriginal");
                source.sharedMaterial = original;
            }
        }
        finally
        {
            Call(Preview, "SetShaderMapping", shader, Enum.Parse(Channel, "BaseColor"), Activator.CreateInstance(ShaderMapping));
            Call(Preview, "RestoreOriginal");
            source.sharedMaterial = original;
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(height);
        }
    }

    static void VerifyDiagnostics(Renderer source, Camera camera, Func<CameraType, string, Color32[]> render)
    {
        var material = new Material(original);
        string asset = AssetDatabase.GenerateUniqueAssetPath("Assets/DiagnosticMaterial.mat");
        AssetDatabase.CreateAsset(material, asset);
        source.sharedMaterial = material;
        var block = new MaterialPropertyBlock();
        block.SetFloat("_Strength", .42f);
        source.SetPropertyBlock(block);
        var gameBefore = render(CameraType.Game, null);
        var before = render(CameraType.SceneView, "diagnostics-A");
        Call(Preview, "Select", Enum.Parse(Channel, "BaseColor"));
        Call(Preview, "ToggleEffect");
        Call(Preview, "Update");
        var parameters = (Array)Call(Diagnostics, "Parameters", material, Enum.Parse(Channel, "BaseColor"), false);
        var parameter = parameters.Cast<object>().First(p => (string)p.GetType().GetField("name").GetValue(p) == "_Tint");
        var value = Call(Diagnostics, "Get", material, parameter);
        value.GetType().GetField("tint").SetValue(value, Color.green);
        Call(Diagnostics, "Change", material, parameter, value);
        var adjusted = render(CameraType.SceneView, "diagnostics-B");
        Check(Error(before, adjusted) > 5, "Actual shader parameter changes Scene appearance");
        Check(material.GetColor("_Tint") == Color.red, "Draft keeps source material unchanged");
        var readBack = new MaterialPropertyBlock();
        source.GetPropertyBlock(readBack);
        Check(Mathf.Abs(readBack.GetFloat("_Strength") - .42f) < .0001f, "Global property block survives diagnostic override");
        source.GetPropertyBlock(readBack, 0);
        Check(readBack.isEmpty, "Temporary per-slot property block is restored");
        Check(Error(render(CameraType.Game, null), gameBefore) < 1, "Diagnostic override is Scene-only");
        Call(Diagnostics, "Compare", true);
        Check(Error(render(CameraType.SceneView, null), before) < 1, "A shows original actual material");
        Call(Diagnostics, "Compare", false);
        Check(Error(render(CameraType.SceneView, null), adjusted) < 1, "B shows adjusted actual material");
        Call(Diagnostics, "Apply", material);
        Check(material.GetColor("_Tint") == Color.green, "Apply changes the original material");
        Undo.FlushUndoRecordObjects();
        Undo.PerformUndo();
        Check(material.GetColor("_Tint") == Color.red, "Apply supports Undo");
        Call(Preview, "RestoreOriginal");
        source.sharedMaterial = original;
        source.SetPropertyBlock(null);
    }

    static void VerifyDrawCalls(Renderer source, Camera camera, Func<CameraType, string, Color32[]> render)
    {
        var mesh = new Mesh { name = "Heatmap fixture" };
        var vertices = new Vector3[16];
        var triangles = new int[8][];
        for (int part = 0; part < 4; part++)
        {
            float left = -.5f + (part % 2) * .5f, bottom = -.5f + (part / 2) * .5f;
            int first = part * 4;
            vertices[first] = new Vector3(left, bottom, 0);
            vertices[first + 1] = new Vector3(left, bottom + .5f, 0);
            vertices[first + 2] = new Vector3(left + .5f, bottom + .5f, 0);
            vertices[first + 3] = new Vector3(left + .5f, bottom, 0);
            triangles[part * 2] = new[] { first, first + 1, first + 2 };
            triangles[part * 2 + 1] = new[] { first, first + 2, first + 3 };
        }
        mesh.vertices = vertices;
        mesh.subMeshCount = 8;
        for (int part = 0; part < 8; part++) mesh.SetTriangles(triangles[part], part);
        mesh.RecalculateBounds();
        var obj = new GameObject("8 DrawCalls", typeof(MeshFilter), typeof(MeshRenderer));
        obj.layer = model.layer;
        obj.transform.position = new Vector3(.64f, 0, 0);
        model.transform.position = new Vector3(-.64f, 0, 0);
        obj.GetComponent<MeshFilter>().sharedMesh = mesh;
        var high = obj.GetComponent<MeshRenderer>();
        high.sharedMaterials = Enumerable.Repeat(original, 8).ToArray();
        Selection.activeGameObject = model;
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.aseshader.handwritten-converter/Editor/MaterialChannels/DrawCallHeatmap.shader");
        Check(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "DrawCall color shader supported");
        Check((int)Call(Heatmap, "Estimate", source) == 1 && (int)Call(Heatmap, "Estimate", high) == 8, "Estimated submissions match one and eight material slots");
        Call(Heatmap, "SetWhiteAt", 8);
        Call(Heatmap, "SetOverdraw", false);
        string fixturePath = AssetDatabase.GenerateUniqueAssetPath("Assets/DrawCallFixture.unity");
        string meshPath = AssetDatabase.GenerateUniqueAssetPath("Assets/DrawCallFixture.asset");
        AssetDatabase.CreateAsset(mesh, meshPath);
        var fixtureMaterial = new Material(original);
        AssetDatabase.CreateAsset(fixtureMaterial, AssetDatabase.GenerateUniqueAssetPath("Assets/DrawCallFixture.mat"));
        source.sharedMaterial = fixtureMaterial;
        high.sharedMaterials = Enumerable.Repeat(fixtureMaterial, 8).ToArray();
        EditorSceneManager.SaveScene(model.scene, fixturePath);
        Check(!model.scene.isDirty, "DrawCall fixture is clean before preview");
        var baseline = render(CameraType.Game, "drawcall-original");
        var sceneBaseline = render(CameraType.SceneView, null);
        view.Focus();
        Call(Settings, "SetMaterialBinding", 3, KeyCode.D, EventModifiers.Shift);
        Press(KeyCode.D, EventModifiers.Shift);
        Check((bool)Heatmap.GetProperty("Active", Static).GetValue(null), "Shift+D starts DrawCall view");
        var heat = render(CameraType.SceneView, "drawcall-heatmap");
        var leftColor = heat[128 * 256 + 73];
        var rightColor = heat[128 * 256 + 183];
        Check(leftColor.g > leftColor.r + 10 && leftColor.g > leftColor.b + 10, "One-slot mesh is dark green");
        Check(rightColor.r > leftColor.r + 50 && rightColor.g > leftColor.g + 40 && rightColor.b > leftColor.b + 50,
            "Eight-slot mesh is visibly brighter");
        var entries = (IEnumerable)Heatmap.GetProperty("Entries", Static).GetValue(null);
        Check(entries.Cast<object>().Count() >= 2, "Unselected high-cost renderer appears in whole-Scene heatmap");
        Check(source.sharedMaterial == fixtureMaterial && high.sharedMaterials.All(m => m == fixtureMaterial), "Heatmap restores original renderer slots");
        Check(Error(render(CameraType.Game, null), baseline) < 1, "Game camera ignores heatmap");
        view.Focus();
        Press(KeyCode.M);
        Check(!(bool)Heatmap.GetProperty("Active", Static).GetValue(null), "M exits DrawCall view");
        Check(Error(render(CameraType.SceneView, "drawcall-restored"), sceneBaseline) < 1, "Heatmap exits to normal materials");
        Check(!model.scene.isDirty, "Heatmap leaves saved scene clean");
        Object.DestroyImmediate(obj);
        model.transform.position = Vector3.zero;
        source.sharedMaterial = original;
        VerifyTransparencyOverdraw(source, camera, render);
    }

    static void VerifyTransparencyOverdraw(Renderer source, Camera camera, Func<CameraType, string, Color32[]> render)
    {
        source.enabled = false;
        var transparent = new Material(original) { renderQueue = (int)RenderQueue.Transparent };
        AssetDatabase.CreateAsset(transparent, AssetDatabase.GenerateUniqueAssetPath("Assets/OverdrawFixture.mat"));
        var stacks = new System.Collections.Generic.List<GameObject>();
        int[] layers = { 1, 4, 8 };
        for (int column = 0; column < layers.Length; column++)
        {
            for (int layer = 0; layer < layers[column]; layer++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = layers[column] + " overlapping draws";
                quad.layer = model.layer;
                quad.transform.position = new Vector3((column - 1) * .85f, 0, layer * .015f);
                quad.transform.localScale = Vector3.one * .65f;
                quad.GetComponent<Renderer>().sharedMaterial = transparent;
                stacks.Add(quad);
            }
        }
        EditorSceneManager.SaveScene(model.scene);
        var baseline = render(CameraType.Game, null);
        Call(Heatmap, "SetWhiteAt", 8);
        Call(Heatmap, "SetOverdraw", true);
        Call(Heatmap, "Toggle");
        var heat = render(CameraType.SceneView, "transparent-overdraw");
        var one = heat[128 * 256 + 56];
        var four = heat[128 * 256 + 128];
        var eight = heat[128 * 256 + 200];
        Check(one.g > one.r + 10 && one.g > one.b + 10, "Single translucent layer is green");
        Check(four.r > one.r + 25 && eight.r > four.r + 20 && eight.b > four.b + 20,
            "Transparent pixel overlap increases toward white for one, four and eight layers");
        Check(eight.r > 180 && eight.g > 180 && eight.b > 180, "Eight overlapping layers reach the bright end");
        Check(stacks.All(q => q.GetComponent<Renderer>().sharedMaterial == transparent), "Overdraw restores transparent material references");
        Check(Error(render(CameraType.Game, null), baseline) < 1, "Overdraw leaves Game camera unchanged");
        Call(Heatmap, "Stop");
        Check(!model.scene.isDirty, "Overdraw leaves saved scene clean");
        foreach (var quad in stacks) Object.DestroyImmediate(quad);
        source.enabled = true;
    }

    static void VerifyPerformance()
    {
        var frames = (Array)Call(Capture, "Samples");
        Check(frames.Length >= 2, "ProfilerRecorder history captures real editor samples");
        var last = frames.GetValue(frames.Length - 1);
        var values = (double[])last.GetType().GetField("values", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(last);
        Check(double.IsNaN(values[5]) || values[5] >= 0, "Editor draw calls are available or explicitly unavailable");
        Check(!double.IsNaN(values[10]) && values[10] > 0, "Actual process memory counter is available");
        Check(double.IsNaN(values[0]) && double.IsNaN(values[1]), "Edit mode does not report artificial game FPS");
        Call(Heatmap, "Toggle");
        int count = frames.Length;
        Call(Capture, "Update");
        Check((int)Capture.GetProperty("Count", Static).GetValue(null) == count, "Telemetry pauses during visual debugging");
        Call(Heatmap, "Stop");
        Call(Capture, "Export", Path.GetFullPath("Artifacts/performance.csv"));
        var lines = File.ReadAllLines("Artifacts/performance.csv");
        Check(lines.Length == count + 1 && lines[0].Contains("Draw Calls"), "Recorded performance samples export as CSV");
        Call(Capture, "Stop");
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
        Call(Heatmap, "Stop");
        Call(Capture, "Stop");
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
