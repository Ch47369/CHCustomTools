using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ASEShaderConverter.Editor
{
    internal static class SceneResourcePanel
    {
        sealed class Row
        {
            internal Renderer renderer;
            internal long triangles;
            internal int slots;
        }

        static Row[] rows = Array.Empty<Row>();
        static Vector2 scroll;
        static bool scanned;
        static int sort;
        static int renderers, meshes, materials, textures, particles, particleSystems;
        static long triangles, meshBytes, textureBytes;
        static string T(string zh, string en) => CHToolLanguage.Pick(zh, en);

        static void Scan()
        {
            var stage = StageUtility.GetCurrentStageHandle();
            var uniqueMeshes = new HashSet<Mesh>();
            var uniqueMaterials = new HashSet<Material>();
            var uniqueTextures = new HashSet<Texture>();
            var result = new List<Row>();
            triangles = 0;
            var found = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            renderers = 0;
            foreach (var renderer in found)
            {
                if (!renderer.enabled || !stage.Contains(renderer.gameObject) || (renderer.hideFlags & HideFlags.DontSave) != 0) continue;
                renderers++;
                var mesh = renderer is SkinnedMeshRenderer skin ? skin.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                long count = 0;
                if (mesh != null)
                {
                    uniqueMeshes.Add(mesh);
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                        if (mesh.GetTopology(sub) == MeshTopology.Triangles) count += mesh.GetIndexCount(sub) / 3;
                    triangles += count;
                }
                var assigned = renderer.sharedMaterials;
                foreach (var material in assigned)
                    if (material != null) uniqueMaterials.Add(material);
                result.Add(new Row { renderer = renderer, triangles = count, slots = assigned.Count(m => m != null) });
            }
            foreach (var material in uniqueMaterials)
                foreach (string name in material.GetTexturePropertyNames())
                    if (material.GetTexture(name) is Texture texture) uniqueTextures.Add(texture);
            meshes = uniqueMeshes.Count;
            materials = uniqueMaterials.Count;
            textures = uniqueTextures.Count;
            meshBytes = uniqueMeshes.Sum(m => Profiler.GetRuntimeMemorySizeLong(m));
            textureBytes = uniqueTextures.Sum(t => Profiler.GetRuntimeMemorySizeLong(t));
            var systems = Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(p => stage.Contains(p.gameObject) && (p.hideFlags & HideFlags.DontSave) == 0).ToArray();
            particleSystems = systems.Length;
            particles = systems.Sum(p => p.particleCount);
            rows = result.ToArray();
            scanned = true;
        }

        internal static void Draw()
        {
            bool refresh = GUILayout.Button(T("刷新场景统计", "Refresh scene statistics"));
            if (!scanned || refresh) Scan();
            EditorGUILayout.HelpBox(T("统计当前 Stage 的活动 Renderer 和引用资源。三角面为网格实例总和，内存为引用资源的 Unity 运行时大小估算。",
                "Counts active renderers and referenced assets in the current Stage. Triangles sum mesh instances; memory is Unity's estimated runtime resource size."), MessageType.None);
            EditorGUILayout.LabelField("Renderer", renderers.ToString("N0"));
            EditorGUILayout.LabelField(T("网格三角面", "Mesh triangles"), triangles.ToString("N0"));
            EditorGUILayout.LabelField(T("去重网格", "Unique meshes"), meshes + $"  /  {meshBytes / 1048576.0:F1} MiB");
            EditorGUILayout.LabelField(T("去重材质", "Unique materials"), materials.ToString("N0"));
            EditorGUILayout.LabelField(T("去重纹理", "Unique textures"), textures + $"  /  {textureBytes / 1048576.0:F1} MiB");
            EditorGUILayout.LabelField(T("粒子系统 / 当前粒子数", "Particle systems / alive particles"), particleSystems + "  /  " + particles);
            sort = GUILayout.Toolbar(sort, new[] { T("三角面排行", "Triangles"), T("材质槽排行", "Material slots") });
            using (var scope = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = scope.scrollPosition;
                var ordered = sort == 0 ? rows.OrderByDescending(r => r.triangles) : rows.OrderByDescending(r => r.slots);
                foreach (var row in ordered.Take(100))
                {
                    if (row.renderer == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(row.renderer.name, EditorStyles.miniButton))
                        {
                            Selection.activeGameObject = row.renderer.gameObject;
                            SceneView.lastActiveSceneView?.FrameSelected();
                        }
                        GUILayout.Label(row.triangles.ToString("N0"), GUILayout.Width(85));
                        GUILayout.Label(row.slots.ToString(), GUILayout.Width(32));
                    }
                }
            }
        }
    }
}
