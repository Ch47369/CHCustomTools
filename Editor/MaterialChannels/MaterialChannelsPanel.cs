using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ASEShaderConverter.Editor
{
    internal static class MaterialChannelsPanel
    {
        static Vector2 scroll;
        static Material selectedMaterial;
        static bool allParameters;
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
                var channels = MaterialChannelInputs.DisplayNames;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(T("贴图通道", "Texture channel")))
                    {
                        if (MaterialChannelPreview.Effect) MaterialChannelPreview.ToggleEffect();
                        else MaterialChannelPreview.Select(MaterialChannelPreview.Channel);
                    }
                    if (GUILayout.Button(T("材质诊断", "Material diagnostics")))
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
                if (MaterialChannelPreview.Effect)
                {
                    DrawDiagnostics(selectedMaterial, channel);
                    return;
                }
                var input = MaterialChannelInputs.Resolve(selectedMaterial, channel);
                DrawShaderMapping(selectedMaterial, channel, input);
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
                    var resolved = MaterialChannelPreview.ResolveInput(selectedMaterial, channel, out _);
                    string description = resolved.property ?? T("材质数值或默认值", "Material value or default");
                    if (resolved.texture != null)
                    {
                        if (channel != MaterialChannel.BaseColor && channel != MaterialChannel.Normal)
                            description += " (" + resolved.component + ")";
                        EditorGUILayout.LabelField(T("当前来源", "Resolved source"), description);
                        EditorGUILayout.LabelField(T("贴图", "Texture"), resolved.texture.name);
                    }
                    else
                        EditorGUILayout.HelpBox(T("未找到该通道贴图。当前显示材质数值或默认值，可在上方指定 Shader 贴图属性。",
                            "No texture detected. Showing the material value or default. Choose a shader texture property above."), MessageType.Info);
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

            }
        }
        static void DrawShaderMapping(Material material, MaterialChannel channel, MaterialChannelInputs.Input automatic)
        {
            var properties = MaterialChannelInputs.TextureProperties(material);
            var shader = material.shader;
            var saved = MaterialChannelPreview.GetShaderMapping(shader, channel);
            var labels = new[] { T("自动识别", "Automatic") }.Concat(properties.Select(property =>
            {
                var tex = material.GetTexture(property);
                string name = shader.GetPropertyDescription(shader.FindPropertyIndex(property));
                return name + " (" + property + ")" + (tex != null ? " — " + tex.name : "");
            })).ToArray();
            int index = System.Array.IndexOf(properties, saved.property) + 1;
            EditorGUI.BeginChangeCheck();
            int next = EditorGUILayout.Popup(T("Shader 贴图属性", "Shader texture property"), index, labels);
            if (next != index)
            {
                saved.property = next == 0 ? null : properties[next - 1];
                saved.component = saved.property == automatic.property ? automatic.component : TextureComponent.Red;
                saved.invert = saved.property == automatic.property && automatic.scale < 0;
                saved.uv = 0;
            }
            if (next > 0)
            {
                if (channel != MaterialChannel.BaseColor && channel != MaterialChannel.Normal)
                {
                    saved.component = (TextureComponent)EditorGUILayout.EnumPopup(T("采样分量", "Component"), saved.component);
                    saved.invert = EditorGUILayout.Toggle(T("反相", "Invert"), saved.invert);
                }
                saved.uv = EditorGUILayout.Popup(T("网格 UV", "Mesh UV"), Mathf.Clamp(saved.uv, 0, 1), new[] { "UV0", "UV1" });
                EditorGUILayout.LabelField(T("同一 Shader 的材质共用此设置", "Shared by materials using this shader"), EditorStyles.miniLabel);
            }
            if (EditorGUI.EndChangeCheck())
            {
                MaterialChannelPreview.SetShaderMapping(shader, channel, saved);
                // Selecting a property returns to reading each material's own texture.
                MaterialChannelPreview.SetMapping(material, channel, default);
                MaterialChannelPreview.Select(channel);
            }
        }
        static void DrawDiagnostics(Material material, MaterialChannel channel)
        {
            EditorGUILayout.LabelField(material.shader.name, EditorStyles.miniLabel);
            EditorGUILayout.HelpBox(T("使用原 Shader 和场景光照。调整仅预览在选中模型上，应用后修改共享材质资产。M 退出并丢弃未应用的值。",
                "Uses the original shader and scene lighting. Adjustments preview on selected models. Apply changes the shared material asset. M discards unapplied values."), MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool original = GUILayout.Toggle(MaterialDiagnostics.CompareOriginal, T("A 原始", "A Original"), "Button");
                bool edited = GUILayout.Toggle(!MaterialDiagnostics.CompareOriginal, T("B 调整后", "B Adjusted"), "Button");
                if (original && !MaterialDiagnostics.CompareOriginal) MaterialDiagnostics.Compare(true);
                else if (edited && MaterialDiagnostics.CompareOriginal) MaterialDiagnostics.Compare(false);
            }
            allParameters = EditorGUILayout.ToggleLeft(T("显示所有可调整参数", "Show all adjustable parameters"), allParameters);
            var parameters = MaterialDiagnostics.Parameters(material, channel, allParameters);
            if (parameters.Length == 0)
                EditorGUILayout.HelpBox(T("当前 Shader 未发现该通道的连续参数。可展开所有参数查看自定义属性。", "No continuous parameters detected for this channel. Show all parameters to inspect custom properties."), MessageType.Info);
            foreach (var parameter in parameters)
            {
                var value = MaterialDiagnostics.Get(material, parameter);
                var initial = MaterialDiagnostics.Value.Read(material, parameter);
                EditorGUI.BeginChangeCheck();
                var label = new GUIContent(string.IsNullOrEmpty(parameter.label) ? parameter.name : parameter.label, parameter.name);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (parameter.color) value.tint = EditorGUILayout.ColorField(label, value.tint, true, true, parameter.hdr);
                    else if (parameter.range) value.number = EditorGUILayout.Slider(label, value.number, parameter.limits.x, parameter.limits.y);
                    else value.number = EditorGUILayout.FloatField(label, value.number);
                    using (new EditorGUI.DisabledScope(value.Matches(initial)))
                        if (GUILayout.Button("↶", GUILayout.Width(26))) value = initial;
                }
                if (EditorGUI.EndChangeCheck() || !value.Matches(MaterialDiagnostics.Get(material, parameter)))
                    MaterialDiagnostics.Change(material, parameter, value);
            }
            int count = MaterialDiagnostics.Count(material);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(count == 0))
                    if (GUILayout.Button(T("重置调整", "Reset adjustments"))) MaterialDiagnostics.Reset(material);
                using (new EditorGUI.DisabledScope(!MaterialDiagnostics.CanApply(material)))
                    if (GUILayout.Button(T("应用到材质", "Apply to material") + (count > 0 ? " (" + count + ")" : "")))
                        MaterialDiagnostics.Apply(material);
            }
            if (count > 0 && !MaterialDiagnostics.CanApply(material))
                EditorGUILayout.HelpBox(T("当前材质只能预览。请选择可编辑的材质资产以应用。", "Preview only. Select an editable material asset to apply."), MessageType.Info);
        }
    }
}
