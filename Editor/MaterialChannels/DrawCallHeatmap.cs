using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ASEShaderConverter.Editor
{
    [InitializeOnLoad]
    internal static class DrawCallHeatmap
    {
        internal struct Entry
        {
            public Renderer renderer;
            public int cost;
        }

        sealed class SavedRenderer
        {
            public Renderer renderer;
            public Material[] materials;
            public Material trail;
        }

        static readonly List<SavedRenderer> Saved = new List<SavedRenderer>();
        static readonly Dictionary<(int cost, bool blend, int cull), Material> Colors = new Dictionary<(int, bool, int), Material>();
        static readonly List<Entry> Visible = new List<Entry>();
        static readonly Dictionary<Material, int> PassCounts = new Dictionary<Material, int>();
        static readonly ShaderTagId LightMode = new ShaderTagId("LightMode");
        static Renderer[] renderers = Array.Empty<Renderer>();
        static double nextScan;
        static Camera renderingCamera;
        static Shader shader;
        static CameraClearFlags originalClear;
        static Color originalBackground;
        static bool backgroundChanged;
        internal static bool Overdraw { get; private set; } = true;
        internal static bool Active { get; private set; }
        internal static int WhiteAt { get; private set; } = 8;
        internal static IReadOnlyList<Entry> Entries => Visible;

        static DrawCallHeatmap()
        {
            Camera.onPreCull += camera => { if (GraphicsSettings.currentRenderPipeline == null) Begin(camera); };
            Camera.onPostRender += End;
            RenderPipelineManager.beginCameraRendering += (_, camera) => Begin(camera);
            RenderPipelineManager.endCameraRendering += (_, camera) => End(camera);
            EditorApplication.update += Update;
            EditorApplication.hierarchyChanged += () => nextScan = 0;
            EditorSceneManager.activeSceneChangedInEditMode += (_, __) => Stop();
            EditorSceneManager.sceneClosing += (_, __) => Stop();
            EditorApplication.playModeStateChanged += _ => Stop();
            AssemblyReloadEvents.beforeAssemblyReload += () => Stop();
            EditorApplication.quitting += () => Stop();
            SceneView.duringSceneGui += Legend;
        }

        internal static bool Toggle()
        {
            if (Active) return Stop();
            if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
            MaterialChannelPreview.RestoreOriginal();
            Active = true;
            Scan();
            SceneView.RepaintAll();
            return true;
        }

        internal static bool Stop()
        {
            if (!Active) return false;
            Active = false;
            Restore();
            ClearColors();
            Visible.Clear();
            PassCounts.Clear();
            renderers = Array.Empty<Renderer>();
            SceneView.RepaintAll();
            return true;
        }

        internal static void SetWhiteAt(int value)
        {
            WhiteAt = Mathf.Clamp(value, 2, 32);
            ClearColors();
            SceneView.RepaintAll();
        }

        internal static void SetOverdraw(bool value)
        {
            if (Overdraw == value) return;
            Restore();
            Overdraw = value;
            ClearColors();
            SceneView.RepaintAll();
        }

        static void ClearColors()
        {
            foreach (var material in Colors.Values)
                if (material != null) Object.DestroyImmediate(material);
            Colors.Clear();
        }

        internal static Color HeatColor(int cost)
        {
            Color low = new Color(.055f, .26f, .115f);
            Color middle = new Color(.37f, .83f, .43f);
            float t = Mathf.Clamp01((cost - 1f) / (WhiteAt - 1f));
            return t < .5f ? Color.Lerp(low, middle, t * 2) : Color.Lerp(middle, Color.white, (t - .5f) * 2);
        }

        static void Update()
        {
            Restore();
            if (!Active || EditorApplication.timeSinceStartup < nextScan) return;
            Scan();
            SceneView.RepaintAll();
        }

        static void Scan()
        {
            nextScan = EditorApplication.timeSinceStartup + .5;
            var stage = StageUtility.GetCurrentStageHandle();
            renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(r => (r.hideFlags & HideFlags.DontSave) == 0 && stage.Contains(r.gameObject)).ToArray();
        }

        // Count camera-color submissions before batching. Shadow/depth and additional light passes
        // are camera/pipeline dependent, so do not charge them as guaranteed submissions.
        static int SurfacePasses(Material material, bool srp)
        {
            if (material == null || material.shader == null || !material.shader.isSupported) return 0;
            int unlit = 0, forward = 0;
            for (int pass = 0; pass < material.passCount; pass++)
            {
                string name = material.GetPassName(pass);
                if (!string.IsNullOrEmpty(name) && !material.GetShaderPassEnabled(name)) continue;
                string tag = material.shader.FindPassTagValue(pass, LightMode).name;
                if (string.IsNullOrEmpty(tag) || tag == "Always" || tag == "SRPDefaultUnlit") unlit++;
                else if (tag == "ForwardBase" || tag == "Vertex" || tag == "VertexLM" ||
                    tag == "UniversalForward" || tag == "UniversalForwardOnly" || tag == "UniversalGBuffer" ||
                    tag == "Forward" || tag == "ForwardOnly" || tag == "GBuffer" || tag == "Universal2D") forward++;
            }
            return srp ? (unlit > 0 ? 1 : 0) + (forward > 0 ? 1 : 0) : unlit + forward;
        }

        internal static int Estimate(Renderer renderer)
        {
            if (renderer == null) return 0;
            PassCounts.Clear();
            return EstimateSlots(renderer, renderer.sharedMaterials, GraphicsSettings.currentRenderPipeline != null);
        }

        static int EstimateSlots(Renderer renderer, Material[] materials, bool srp)
        {
            int count = materials.Sum(m => CachedSurfacePasses(m, srp));
            if (renderer is ParticleSystemRenderer particle && particle.trailMaterial != null &&
                particle.TryGetComponent<ParticleSystem>(out var system) && system.trails.enabled &&
                !materials.Contains(particle.trailMaterial))
                count += CachedSurfacePasses(particle.trailMaterial, srp);
            return count;
        }

        static int CachedSurfacePasses(Material material, bool srp)
        {
            if (material == null) return 0;
            if (!PassCounts.TryGetValue(material, out var count))
                PassCounts[material] = count = SurfacePasses(material, srp);
            return count;
        }

        static int Cull(Material source, Renderer renderer)
        {
            if (source.HasFloat("_Cull")) return Mathf.Clamp(Mathf.RoundToInt(source.GetFloat("_Cull")), 0, 2);
            if (source.HasFloat("_CullMode")) return Mathf.Clamp(Mathf.RoundToInt(source.GetFloat("_CullMode")), 0, 2);
            return renderer is MeshRenderer || renderer is SkinnedMeshRenderer ? (int)CullMode.Back : (int)CullMode.Off;
        }

        static Material ColorMaterial(int cost, bool blend = false, int cull = 0)
        {
            cost = Mathf.Clamp(cost, 1, WhiteAt);
            var key = (cost, blend, cull);
            if (Colors.TryGetValue(key, out var material)) return material;
            if (shader == null) shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Packages/com.aseshader.handwritten-converter/Editor/MaterialChannels/DrawCallHeatmap.shader");
            if (shader == null || !shader.isSupported) return null;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (Overdraw)
            {
                float weight = cost / (float)WhiteAt;
                material.SetVector("_CHHeatColor", new Vector4(weight, weight * 2.5f, weight, 1));
            }
            else
            {
                var color = HeatColor(cost);
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) color = color.linear;
                material.SetVector("_CHHeatColor", color);
            }
            material.SetFloat("_CHHeatBlend", (int)(blend ? BlendMode.One : BlendMode.Zero));
            material.SetFloat("_CHHeatDepthWrite", blend ? 0 : 1);
            material.SetFloat("_CHHeatCull", cull);
            material.renderQueue = (int)(blend ? RenderQueue.Transparent : RenderQueue.Geometry);
            Colors.Add(key, material);
            return material;
        }

        static Material SlotColor(Material source, Renderer renderer, int cost, bool srp)
        {
            if (source == null) return null;
            if (!Overdraw) return ColorMaterial(cost);
            int passes = CachedSurfacePasses(source, srp);
            if (passes == 0) return source;
            return ColorMaterial(passes, source.renderQueue > (int)RenderQueue.GeometryLast, Cull(source, renderer));
        }

        static void Begin(Camera camera)
        {
            Restore();
            if (!Active || camera.cameraType != CameraType.SceneView) return;
            renderingCamera = camera;
            if (Overdraw)
            {
                originalClear = camera.clearFlags;
                originalBackground = camera.backgroundColor;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                backgroundChanged = true;
            }
            Visible.Clear();
            PassCounts.Clear();
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            var stage = StageUtility.GetCurrentStageHandle();
            bool srp = GraphicsSettings.currentRenderPipeline != null;
            try
            {
                foreach (var renderer in renderers)
                {
                    if (renderer == null || !renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeInHierarchy ||
                        renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly || !stage.Contains(renderer.gameObject) ||
                        SceneVisibilityManager.instance.IsHidden(renderer.gameObject) ||
                        (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                        !GeometryUtility.TestPlanesAABB(planes, renderer.bounds)) continue;
                    var materials = renderer.sharedMaterials;
                    int cost = EstimateSlots(renderer, materials, srp);
                    if (cost <= 0) continue;
                    if (ColorMaterial(cost) == null) continue;
                    Visible.Add(new Entry { renderer = renderer, cost = cost });
                    var record = new SavedRenderer { renderer = renderer, materials = materials };
                    if (renderer is ParticleSystemRenderer particle) record.trail = particle.trailMaterial;
                    Saved.Add(record);
                    renderer.sharedMaterials = materials.Select(m => SlotColor(m, renderer, cost, srp)).ToArray();
                    if (renderer is ParticleSystemRenderer trails && record.trail != null)
                        trails.trailMaterial = SlotColor(record.trail, renderer, cost, srp);
                }
                Visible.Sort((a, b) => b.cost.CompareTo(a.cost));
            }
            catch (Exception error)
            {
                Restore();
                Stop();
                Debug.LogException(error);
            }
        }

        static void End(Camera camera)
        {
            if (renderingCamera == camera) Restore();
        }

        static void Restore()
        {
            foreach (var record in Saved)
            {
                if (record.renderer == null) continue;
                record.renderer.sharedMaterials = record.materials;
                if (record.renderer is ParticleSystemRenderer particle && particle.trailMaterial != record.trail)
                    particle.trailMaterial = record.trail;
            }
            Saved.Clear();
            if (backgroundChanged && renderingCamera != null)
            {
                renderingCamera.clearFlags = originalClear;
                renderingCamera.backgroundColor = originalBackground;
            }
            backgroundChanged = false;
            renderingCamera = null;
        }

        static void Legend(SceneView view)
        {
            if (!Active) return;
            Handles.BeginGUI();
            float width = Mathf.Min(310, view.position.width - 28);
            var area = new Rect(14, view.position.height - 88, width, 57);
            GUI.Box(area, GUIContent.none, EditorStyles.helpBox);
            GUI.Label(new Rect(area.x + 8, area.y + 3, width - 16, 19),
                (Overdraw ? CHToolLanguage.Pick("透明叠加热度 · ", "Transparency overdraw · ") :
                    CHToolLanguage.Pick("DrawCall 估算 · ", "Estimated DrawCalls · ")) + CHSceneToolSettings.MaterialOriginalLabel);
            DrawGradient(new Rect(area.x + 8, area.y + 25, width - 16, 12));
            GUI.Label(new Rect(area.x + 8, area.y + 38, width - 16, 17), "1");
            GUI.Label(new Rect(area.xMax - 45, area.y + 38, 40, 17), WhiteAt + "+");
            Handles.EndGUI();
        }

        internal static void DrawGradient(Rect area)
        {
            const int steps = 32;
            for (int i = 0; i < steps; i++)
            {
                int cost = Mathf.RoundToInt(Mathf.Lerp(1, WhiteAt, i / (float)(steps - 1)));
                Color color = HeatColor(cost);
                if (Overdraw)
                {
                    float weight = cost / (float)WhiteAt;
                    color = new Color(weight, Mathf.Clamp01(weight * 2.5f), weight);
                    if (QualitySettings.activeColorSpace == ColorSpace.Linear) color = color.gamma;
                }
                EditorGUI.DrawRect(new Rect(area.x + area.width * i / steps, area.y, area.width / steps + 1, area.height), color);
            }
        }
    }

    internal static class DrawCallPanel
    {
        static Vector2 scroll;
        static DrawCallHeatmap.Entry[] rows = Array.Empty<DrawCallHeatmap.Entry>();
        static int rendererCount, total;
        static string T(string zh, string en) => CHToolLanguage.Pick(zh, en);
        internal static void Draw()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(DrawCallHeatmap.Active ? T("关闭 DrawCall 视图", "Close DrawCall view") : T("启用 DrawCall 视图", "Enable DrawCall view"),
                    GUILayout.Height(28))) DrawCallHeatmap.Toggle();
            }
            int mode = GUILayout.Toolbar(DrawCallHeatmap.Overdraw ? 0 : 1,
                new[] { T("透明叠加热度", "Transparency overdraw"), T("逐物体 DrawCall", "DrawCall per renderer") });
            DrawCallHeatmap.SetOverdraw(mode == 0);
            EditorGUILayout.HelpBox(DrawCallHeatmap.Overdraw
                ? T("绿色代表较少的像素覆盖，透明几何逐层累加至白色，按颜色 Pass 加权。可见不透明表面提供深度遮挡。此视图统计几何覆盖，Shader 指令、透明贴图裁剪与真实 GPU 耗时需另行评估。",
                    "Transparent geometric layers accumulate toward white, weighted by color passes. Opaque surfaces occlude hidden layers. Shader instructions, texture clipping and GPU timing require separate inspection.")
                : T("按材质槽及可用颜色 Pass 估算逐物体绘制负担。批处理、实例化、LOD、阴影、深度、地形与全屏 Pass 的实际提交次数需以 Frame Debugger 为准。",
                    "Estimates per-renderer color-pass submissions before batching. Actual counts depend on batching, LOD, shadows, depth, terrain and fullscreen passes; inspect them in Frame Debugger."), MessageType.Info);
            int white = EditorGUILayout.IntSlider(T("白色阈值", "White threshold"), DrawCallHeatmap.WhiteAt, 2, 32);
            if (white != DrawCallHeatmap.WhiteAt) DrawCallHeatmap.SetWhiteAt(white);
            DrawCallHeatmap.DrawGradient(GUILayoutUtility.GetRect(50, 16, GUILayout.ExpandWidth(true)));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("1"); GUILayout.FlexibleSpace(); GUILayout.Label(white + "+");
            }
            if (!DrawCallHeatmap.Active) return;
            if (Event.current.type == EventType.Layout)
            {
                var entries = DrawCallHeatmap.Entries;
                rows = entries.Take(100).ToArray();
                rendererCount = entries.Count;
                total = entries.Sum(e => e.cost);
            }
            EditorGUILayout.LabelField(T("视野内 Renderer", "Renderers in view"), rendererCount.ToString());
            EditorGUILayout.LabelField(T("估算提交合计", "Estimated submissions"), total.ToString());
            if (GUILayout.Button(T("恢复材质并打开 Frame Debugger", "Restore and open Frame Debugger")))
            {
                DrawCallHeatmap.Stop();
                EditorApplication.ExecuteMenuItem("Window/Analysis/Frame Debugger");
            }
            using (var scope = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = scope.scrollPosition;
                foreach (var entry in rows)
                {
                    if (entry.renderer == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.DrawRect(GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18)), DrawCallHeatmap.HeatColor(entry.cost));
                        if (GUILayout.Button(entry.renderer.name, EditorStyles.miniButton))
                        {
                            Selection.activeGameObject = entry.renderer.gameObject;
                            SceneView.lastActiveSceneView?.FrameSelected();
                        }
                        GUILayout.Label(entry.cost.ToString(), GUILayout.Width(35));
                    }
                }
            }
        }
    }
}
