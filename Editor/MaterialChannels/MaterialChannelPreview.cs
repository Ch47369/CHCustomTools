using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ASEShaderConverter.Editor
{
    [InitializeOnLoad]
    internal static class MaterialChannelPreview
    {
        internal struct Mapping
        {
            public Texture2D texture;
            public TextureComponent component;
            public bool invert;
            public int uv;
        }

        [System.Serializable]
        internal struct ShaderMapping
        {
            public string property;
            public TextureComponent component;
            public bool invert;
            public int uv;
        }

        sealed class PreviewRenderer
        {
            public Renderer source;
            public MeshFilter filter;
            public MeshRenderer renderer;
            public Transform[] sourceTransforms;
            public Transform[] previewTransforms;
            public Mesh baked;
            public Material[] originals;
            public Material[] materials;
        }

        const string ShaderPath = "Packages/com.aseshader.handwritten-converter/Editor/MaterialChannels/MaterialChannelPreview.shader";
        static readonly List<PreviewRenderer> Previews = new List<PreviewRenderer>();
        static readonly Dictionary<Renderer, bool> Hidden = new Dictionary<Renderer, bool>();
        static readonly Dictionary<(Material, MaterialChannel), Mapping> Mappings = new Dictionary<(Material, MaterialChannel), Mapping>();
        static readonly Dictionary<(Shader, MaterialChannel), ShaderMapping> ShaderMappings = new Dictionary<(Shader, MaterialChannel), ShaderMapping>();
        static Camera cameraInProgress;
        static bool refresh;
        const double StatusDuration = 1.6;
        static double statusUntil;
        static Shader shader;
        internal static bool Active { get; private set; }
        internal static bool Effect { get; private set; }
        internal static MaterialChannel Channel { get; private set; }
        internal static bool RawNormals { get; private set; }

        internal static void SetRawNormals(bool raw)
        {
            RawNormals = raw;
            if (Active) ShowStatus();
            SceneView.RepaintAll();
        }

        internal static string NormalViewName => RawNormals
            ? CHToolLanguage.Pick("仅法线贴图", "Normal map only")
            : CHToolLanguage.Pick("法线 + 高度 + 网格", "Normal + Height + Mesh");

        static MaterialChannelPreview()
        {
            Selection.selectionChanged += MarkDirty;
            Undo.undoRedoPerformed += MarkDirty;
            EditorApplication.projectChanged += MarkDirty;
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += _ => RestoreOriginal();
            EditorSceneManager.activeSceneChangedInEditMode += (_, __) => RestoreOriginal();
            EditorSceneManager.sceneClosing += (_, __) => RestoreOriginal();
            AssemblyReloadEvents.beforeAssemblyReload += () => RestoreOriginal();
            EditorApplication.quitting += () => RestoreOriginal();
            Camera.onPreCull += BeforeBuiltin;
            Camera.onPostRender += End;
            RenderPipelineManager.beginCameraRendering += BeginSrp;
            RenderPipelineManager.endCameraRendering += EndSrp;
            SceneView.duringSceneGui += DrawStatus;
        }

        internal static IEnumerable<Renderer> SelectedRenderers()
        {
            var stage = StageUtility.GetCurrentStageHandle();
            return Selection.gameObjects.Where(go => go != null && !EditorUtility.IsPersistent(go) && stage.Contains(go))
                .SelectMany(go => go.GetComponentsInChildren<Renderer>(false))
                .Where(renderer => renderer is SkinnedMeshRenderer skin ? skin.sharedMesh != null :
                    renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                .Where(renderer => (renderer.hideFlags & HideFlags.DontSave) == 0)
                .Distinct();
        }

        internal static bool Cycle()
        {
            if (!Active && !SelectedRenderers().Any()) return false;
            Select(Active ? (MaterialChannel)(((int)Channel + 1) % MaterialChannelInputs.Names.Length) : MaterialChannel.BaseColor);
            return true;
        }

        internal static bool ToggleEffect()
        {
            if (!Active && !SelectedRenderers().Any()) return false;
            Effect = !Effect;
            Select(Channel);
            return true;
        }

        internal static void Select(MaterialChannel channel)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            DrawCallHeatmap.Stop();
            Channel = channel;
            Active = true;
            ShowStatus();
            MarkDirty();
        }

        internal static bool RestoreOriginal()
        {
            if (!Active) return false;
            Active = false;
            Channel = MaterialChannel.BaseColor;
            Effect = false;
            MaterialDiagnostics.Clear();
            refresh = false;
            Clear();
            ShowStatus();
            SceneView.RepaintAll();
            return true;
        }

        internal static Mapping GetMapping(Material material, MaterialChannel channel)
        {
            return material != null && Mappings.TryGetValue((material, channel), out var mapping) ? mapping : default;
        }

        internal static void SetMapping(Material material, MaterialChannel channel, Mapping mapping)
        {
            if (mapping.texture == null) Mappings.Remove((material, channel));
            else Mappings[(material, channel)] = mapping;
            MarkDirty();
        }

        static string MappingKey(Shader source, MaterialChannel channel)
        {
            string path = AssetDatabase.GetAssetPath(source);
            string identity = string.IsNullOrEmpty(path) ? source.name : AssetDatabase.AssetPathToGUID(path);
            return "CH.CustomTools.MaterialChannel." + Hash128.Compute(Application.dataPath + "|" + identity) + "." + channel;
        }

        internal static ShaderMapping GetShaderMapping(Shader source, MaterialChannel channel)
        {
            if (source == null) return default;
            if (ShaderMappings.TryGetValue((source, channel), out var mapping)) return mapping;
            string json = EditorPrefs.GetString(MappingKey(source, channel), "");
            if (!string.IsNullOrEmpty(json))
            {
                try { mapping = JsonUtility.FromJson<ShaderMapping>(json); }
                catch (System.ArgumentException) { mapping = default; }
            }
            ShaderMappings[(source, channel)] = mapping;
            return mapping;
        }

        internal static void SetShaderMapping(Shader source, MaterialChannel channel, ShaderMapping mapping)
        {
            if (source == null) return;
            string key = MappingKey(source, channel);
            if (string.IsNullOrEmpty(mapping.property)) EditorPrefs.DeleteKey(key);
            else EditorPrefs.SetString(key, JsonUtility.ToJson(mapping));
            ShaderMappings[(source, channel)] = mapping;
            MarkDirty();
            SceneView.RepaintAll();
        }

        static void MarkDirty() { refresh = Active; }

        static void Update()
        {
            RestoreRenderers();
            MaterialDiagnostics.Restore();
            if (statusUntil > 0 && EditorApplication.timeSinceStartup >= statusUntil)
            {
                statusUntil = 0;
                SceneView.RepaintAll();
            }
            if (!refresh) return;
            refresh = false;
            Clear();
            if (Effect) { SceneView.RepaintAll(); return; }
            if (shader == null) shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null || !shader.isSupported) return;
            foreach (var source in SelectedRenderers().ToArray()) Create(source);
            SceneView.RepaintAll();
        }

        static void Create(Renderer source)
        {
            var originals = source.sharedMaterials;
            if (originals.Length == 0 || originals.All(material => material == null)) return;
            var sourceTransforms = new List<Transform>();
            for (var transform = source.transform; transform != null; transform = transform.parent) sourceTransforms.Add(transform);
            sourceTransforms.Reverse();

            var item = new PreviewRenderer
            {
                source = source,
                sourceTransforms = sourceTransforms.ToArray(),
                previewTransforms = new Transform[sourceTransforms.Count],
                originals = originals,
                materials = new Material[originals.Length]
            };
            Previews.Add(item);
            for (int index = 0; index < sourceTransforms.Count; index++)
            {
                bool leaf = index == sourceTransforms.Count - 1;
                var helper = leaf
                    ? EditorUtility.CreateGameObjectWithHideFlags("CH Material Channel Preview", HideFlags.HideAndDontSave, typeof(MeshFilter), typeof(MeshRenderer))
                    : EditorUtility.CreateGameObjectWithHideFlags("CH Preview Transform", HideFlags.HideAndDontSave);
                item.previewTransforms[index] = helper.transform;
                SceneManager.MoveGameObjectToScene(helper, source.gameObject.scene);
                if (index > 0) helper.transform.SetParent(item.previewTransforms[index - 1], false);
                if (!leaf) continue;
                helper.layer = source.gameObject.layer;
                item.renderer = helper.GetComponent<MeshRenderer>();
                item.renderer.forceRenderingOff = true;
                item.renderer.shadowCastingMode = ShadowCastingMode.Off;
                item.renderer.receiveShadows = false;
                item.renderer.lightProbeUsage = LightProbeUsage.Off;
                item.renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                item.filter = helper.GetComponent<MeshFilter>();
            }
            if (source is SkinnedMeshRenderer)
                item.baked = new Mesh { name = "CH Preview Pose", hideFlags = HideFlags.HideAndDontSave };
            for (int slot = 0; slot < originals.Length; slot++)
                if (originals[slot] != null) item.materials[slot] = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            item.renderer.sharedMaterials = item.materials;
        }

        static void BeforeBuiltin(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline == null) Begin(camera);
        }

        static void BeginSrp(ScriptableRenderContext _, Camera camera) { Begin(camera); }
        static void EndSrp(ScriptableRenderContext _, Camera camera) { End(camera); }

        static void Begin(Camera camera)
        {
            RestoreRenderers();
            MaterialDiagnostics.Restore();
            if (!Active || camera.cameraType != CameraType.SceneView) return;
            cameraInProgress = camera;
            try
            {
                if (Effect)
                {
                    MaterialDiagnostics.Begin(camera);
                    return;
                }
                if (Previews.Count == 0) return;
                var currentStage = StageUtility.GetCurrentStageHandle();
                foreach (var item in Previews)
                {
                    var source = item.source;
                    if (source == null || item.renderer == null || !source.enabled || !source.gameObject.activeInHierarchy ||
                        source.forceRenderingOff || SceneVisibilityManager.instance.IsHidden(source.gameObject) ||
                        !currentStage.Contains(source.gameObject)) continue;
                    if ((camera.cullingMask & (1 << source.gameObject.layer)) == 0) continue;
                    if (!source.sharedMaterials.SequenceEqual(item.originals) || item.sourceTransforms.Any(t => t == null) ||
                        item.sourceTransforms[0].parent != null ||
                        item.sourceTransforms.Skip(1).Where((transform, index) => transform.parent != item.sourceTransforms[index]).Any())
                    {
                        MarkDirty();
                        continue;
                    }

                    for (int index = 0; index < item.sourceTransforms.Length; index++)
                    {
                        var original = item.sourceTransforms[index];
                        var copy = item.previewTransforms[index];
                        copy.localPosition = original.localPosition;
                        copy.localRotation = original.localRotation;
                        copy.localScale = original.localScale;
                    }
                    if (source is SkinnedMeshRenderer skin)
                    {
                        if (skin.sharedMesh == null) continue;
                        skin.BakeMesh(item.baked);
                        item.filter.sharedMesh = item.baked;
                    }
                    else item.filter.sharedMesh = source.GetComponent<MeshFilter>()?.sharedMesh;
                    if (item.filter.sharedMesh == null) continue;
                    item.renderer.gameObject.layer = source.gameObject.layer;
                    for (int slot = 0; slot < item.materials.Length; slot++)
                    {
                        var original = item.originals[slot];
                        if (original == null) continue;
                        var material = item.materials[slot];
                        var input = ResolveInput(original, Channel, out int uv);
                        input.Apply(material, original, Channel, Effect, uv);
                        bool composite = Channel == MaterialChannel.Normal && !Effect && !RawNormals;
                        material.SetFloat("_CompositeNormal", composite ? 1 : 0);
                        if (composite)
                        {
                            var height = ResolveInput(original, MaterialChannel.Height, out int heightUv);
                            height.ApplyHeight(material, original, heightUv);
                        }
                    }
                    Hidden.Add(source, source.forceRenderingOff);
                    source.forceRenderingOff = true;
                    item.renderer.forceRenderingOff = false;
                }
            }
            catch (System.Exception error)
            {
                RestoreOriginal();
                Debug.LogException(error);
            }
        }

        internal static MaterialChannelInputs.Input ResolveInput(Material original, MaterialChannel channel, out int uv)
        {
            var input = MaterialChannelInputs.Resolve(original, channel);
            var mapping = GetMapping(original, channel);
            uv = mapping.uv;
            if (mapping.texture != null)
            {
                input.texture = mapping.texture;
                input.property = null;
                input.component = mapping.component;
                input.scale = mapping.invert ? -1 : 1;
                input.bias = mapping.invert ? 1 : 0;
                return input;
            }
            var saved = GetShaderMapping(original.shader, channel);
            if (!string.IsNullOrEmpty(saved.property) && MaterialChannelInputs.TextureProperties(original).Contains(saved.property))
            {
                input.texture = original.GetTexture(saved.property) as Texture2D;
                input.property = saved.property;
                input.component = saved.component;
                input.scale = saved.invert ? -1 : 1;
                input.bias = saved.invert ? 1 : 0;
                uv = Mathf.Clamp(saved.uv, 0, 1);
            }
            return input;
        }

        static void End(Camera camera)
        {
            if (camera == cameraInProgress)
            {
                MaterialDiagnostics.Restore();
                RestoreRenderers();
            }
        }

        static void RestoreRenderers()
        {
            if (Hidden.Count == 0) { cameraInProgress = null; return; }
            foreach (var entry in Hidden)
                if (entry.Key != null) entry.Key.forceRenderingOff = entry.Value;
            Hidden.Clear();
            foreach (var item in Previews)
                if (item.renderer != null) item.renderer.forceRenderingOff = true;
            cameraInProgress = null;
        }

        static void Clear()
        {
            RestoreRenderers();
            foreach (var item in Previews)
            {
                if (item.previewTransforms[0] != null) Object.DestroyImmediate(item.previewTransforms[0].gameObject);
                if (item.baked != null) Object.DestroyImmediate(item.baked);
                foreach (var material in item.materials)
                    if (material != null) Object.DestroyImmediate(material);
            }
            Previews.Clear();
        }

        static void ShowStatus()
        {
            statusUntil = EditorApplication.timeSinceStartup + StatusDuration;
            SceneView.RepaintAll();
        }

        static string StatusText()
        {
            if (statusUntil <= EditorApplication.timeSinceStartup) return null;
            if (!Active) return CHToolLanguage.Pick("正常材质", "Original materials");
            string mode = Effect
                ? CHToolLanguage.Pick(MaterialDiagnostics.CompareOriginal ? "原材质" : "材质诊断", MaterialDiagnostics.CompareOriginal ? "Original" : "Material diagnostics")
                : CHToolLanguage.Pick("贴图通道", "Texture channel");
            string channel = Channel == MaterialChannel.Normal && !Effect ? NormalViewName : MaterialChannelInputs.DisplayNames[(int)Channel];
            return channel + "  /  " + mode;
        }

        static Rect StatusRect(float width, float height, float textWidth)
        {
            float boxWidth = Mathf.Min(textWidth + 36, Mathf.Max(0, width - 24));
            return new Rect((width - boxWidth) * .5f, Mathf.Max(0, height - 76), boxWidth, 32);
        }

        static void DrawStatus(SceneView view)
        {
            if (Event.current.type != EventType.Repaint) return;
            string text = StatusText();
            if (text == null) return;
            var style = new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, fontSize = 13, fontStyle = FontStyle.Bold };
            var content = new GUIContent(text);
            var area = StatusRect(view.position.width, view.position.height, style.CalcSize(content).x);
            Handles.BeginGUI();
            try { GUI.Box(area, content, style); }
            finally { Handles.EndGUI(); }
        }
    }
}
