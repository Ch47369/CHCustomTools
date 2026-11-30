using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ASEShaderConverter.Editor
{
    internal static class MaterialChannelsPanel
    {
        static Vector2 scroll;
        static Material selectedMaterial;
        static string T(string chinese, string english) => CHToolLanguage.Pick(chinese, english);

        internal static void Draw()
        {
            using (var scope = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = scope.scrollPosition;
                EditorGUILayout.HelpBox(T("在层级选择模型，在 Scene 视图使用快捷键。", "Select a model in the Hierarchy and use the shortcuts in the Scene view.") +
                    "\n" + CHSceneToolSettings.MaterialShortcutSummary, MessageType.None);
                var renderers = MaterialChannelPreview.SelectedRenderers().ToArray();
                if (renderers.Length == 0)
                {
                    EditorGUILayout.HelpBox(T("请选择带网格的场景模型。", "Select a scene mesh or skinned mesh."), MessageType.Info);
                    return;
                }
                var channels = MaterialChannelInputs.Names;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(T("贴图通道", "Texture channel")))
                    {
                        if (MaterialChannelPreview.Effect) MaterialChannelPreview.ToggleEffect();
                        else MaterialChannelPreview.Select(MaterialChannelPreview.Channel);
                    }
                    if (GUILayout.Button(T("单通道受光", "Isolated lighting")))
                    {
                        if (!MaterialChannelPreview.Effect) MaterialChannelPreview.ToggleEffect();
                    }
                    using (new EditorGUI.DisabledScope(!MaterialChannelPreview.Active))
                        if (GUILayout.Button(T("恢复正常材质", "Restore materials"))) MaterialChannelPreview.RestoreOriginal();
                }
                EditorGUI.BeginChangeCheck();
                var channel = (MaterialChannel)EditorGUILayout.Popup(T("查看通道", "Channel"), (int)MaterialChannelPreview.Channel, channels);
                if (EditorGUI.EndChangeCheck()) MaterialChannelPreview.Select(channel);
                if (channel == MaterialChannel.Normal && !MaterialChannelPreview.Effect)
                {
                    int view = EditorGUILayout.Popup(T("法线显示", "Normal view"), MaterialChannelPreview.RawNormals ? 1 : 0,
                        new[] { T("法线 + 高度 + 网格", "Normal + Height + Mesh"), T("仅法线贴图", "Normal map only") });
                    if ((view == 1) != MaterialChannelPreview.RawNormals)
                    {
                        MaterialChannelPreview.SetRawNormals(view == 1);
                        MaterialChannelPreview.Select(channel);
                    }
                }


                var materials = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
                if (materials.Length == 0) return;
                var names = materials.Select(m => m.name).ToArray();
                int slot = Mathf.Max(0, System.Array.IndexOf(materials, selectedMaterial));
                selectedMaterial = materials[EditorGUILayout.Popup(T("材质", "Material"), slot, names)];
                var input = MaterialChannelInputs.Resolve(selectedMaterial, channel);
                var mapping = MaterialChannelPreview.GetMapping(selectedMaterial, channel);
                EditorGUI.BeginChangeCheck();
                mapping.texture = (Texture2D)EditorGUILayout.ObjectField(T("指定通道贴图", "Override texture"), mapping.texture, typeof(Texture2D), false);
                if (mapping.texture != null)
                {
                    if (channel != MaterialChannel.BaseColor && channel != MaterialChannel.Normal)
                    {
                        mapping.component = (TextureComponent)EditorGUILayout.EnumPopup(T("采样分量", "Component"), mapping.component);
                        mapping.invert = EditorGUILayout.Toggle(T("反相", "Invert"), mapping.invert);
                    }
                    mapping.uv = EditorGUILayout.Popup(T("网格 UV", "Mesh UV"), mapping.uv, new[] { "UV0", "UV1" });
                }
                else
                {
                    mapping.uv = 0;
                    EditorGUILayout.LabelField(T("自动来源", "Automatic source"),
                        input.property ?? (channel == MaterialChannel.Normal
                            ? T("未检测到法线贴图", "No normal texture detected")
                            : T("材质数值或默认值", "Material value or default")));
                }
                if (EditorGUI.EndChangeCheck())
                {
                    MaterialChannelPreview.SetMapping(selectedMaterial, channel, mapping);
                    MaterialChannelPreview.Select(channel);
                }
                if (channel == MaterialChannel.Normal && !MaterialChannelPreview.Effect && !MaterialChannelPreview.RawNormals)
                {
                    var height = MaterialChannelPreview.ResolveInput(selectedMaterial, MaterialChannel.Height, out _);
                    if (height.texture == null)
                        EditorGUILayout.LabelField(T("合成法线来源", "Combined normal inputs"),
                            input.texture != null || mapping.texture != null ? T("法线贴图 + 网格", "Normal map + mesh") : T("网格法线", "Mesh normals"));
                }
                if (MaterialChannelPreview.Effect)
                    EditorGUILayout.HelpBox(T("使用固定预览光照。高度以表面凹凸显示，曲率以凸凹明暗显示。", "Uses fixed preview lighting. Height perturbs surface shading and curvature highlights convex and concave areas."), MessageType.None);
            }
        }
    }
}
