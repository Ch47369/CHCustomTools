using System;
using CH.CustomTools.Measurement;
using CH.CustomTools.Paths.Editor;
using UnityEditor;
using UnityEngine;

namespace ASEShaderConverter.Editor
{
    [InitializeOnLoad]
    internal static class CHSceneToolSettings
    {
        const string Prefix = "CH.CustomTools.SceneShortcut.";
        const EventModifiers Mask = EventModifiers.Alt | EventModifiers.Control | EventModifiers.Shift | EventModifiers.Command;
        static KeyCode held;
        static bool loaded;
        static KeyCode measureKey = KeyCode.D, pathKey = KeyCode.S;
        static EventModifiers measureMods = EventModifiers.Alt, pathMods = EventModifiers.Alt;
        static readonly string[] MaterialActions = { "materialCycle", "materialEffect", "materialOriginal", "drawCallHeatmap" };
        static readonly KeyCode[] MaterialDefaults = { KeyCode.C, KeyCode.C, KeyCode.M, KeyCode.D };
        static readonly EventModifiers[] MaterialDefaultModifiers = { 0, EventModifiers.Shift, 0, EventModifiers.Shift };
        static readonly KeyCode[] materialKeys = new KeyCode[4];
        static readonly EventModifiers[] materialMods = new EventModifiers[4];
        static string message;
        static CHSceneToolSettings()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.update += () => { if (!(EditorWindow.focusedWindow is SceneView)) held = KeyCode.None; };
        }
        static void Load()
        {
            if (loaded) return; loaded = true;
            measureKey = (KeyCode)EditorPrefs.GetInt(Prefix + "measurement.key", (int)KeyCode.D);
            pathKey = (KeyCode)EditorPrefs.GetInt(Prefix + "path.key", (int)KeyCode.S);
            measureMods = (EventModifiers)EditorPrefs.GetInt(Prefix + "measurement.mods", (int)EventModifiers.Alt) & Mask;
            pathMods = (EventModifiers)EditorPrefs.GetInt(Prefix + "path.mods", (int)EventModifiers.Alt) & Mask;
            for (int i = 0; i < MaterialActions.Length; i++)
            {
                materialKeys[i] = (KeyCode)EditorPrefs.GetInt(Prefix + MaterialActions[i] + ".key", (int)MaterialDefaults[i]);
                materialMods[i] = (EventModifiers)EditorPrefs.GetInt(Prefix + MaterialActions[i] + ".mods", (int)MaterialDefaultModifiers[i]) & Mask;
            }
        }
        static void OnSceneGUI(SceneView view)
        {
            Load(); var e = Event.current;
            if (e.type == EventType.KeyUp && e.keyCode == held) { held = KeyCode.None; return; }
            if (e.type != EventType.KeyDown || EditorWindow.focusedWindow != view || EditorGUIUtility.editingTextField || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var mods = e.modifiers & Mask;
            bool measurement = e.keyCode == measureKey && mods == measureMods;
            bool path = e.keyCode == pathKey && mods == pathMods;
            int materialAction = FindMaterialBinding(e.keyCode, mods);
            if (!measurement && !path && materialAction < 0) return;
            if (held == e.keyCode) { e.Use(); return; }
            if (materialAction >= 0)
            {
                if (GUIUtility.hotControl != 0) return;
                bool handled = materialAction == 0 ? MaterialChannelPreview.Cycle() :
                    materialAction == 1 ? MaterialChannelPreview.ToggleEffect() :
                    materialAction == 2 ? (MaterialChannelPreview.RestoreOriginal() | DrawCallHeatmap.Stop()) : DrawCallHeatmap.Toggle();
                if (handled)
                {
                    held = e.keyCode;
                    if (materialAction == 1 && MaterialChannelPreview.Effect)
                    {
                        ASEShaderConverterWindow.OpenMaterialChannels();
                        view.Focus();
                    }
                    else if (materialAction == 3 && DrawCallHeatmap.Active)
                    {
                        ASEShaderConverterWindow.OpenDrawCalls();
                        view.Focus();
                    }
                    e.Use();
                }
                return;
            }
            held = e.keyCode;
            if (measurement)
            {
                bool enabled = !DmSceneTool.Active;
                if (enabled) ASEShaderConverterWindow.OpenMeasurement();
                DmSceneTool.Active = enabled;
            }
            else
            {
                ASEShaderConverterWindow.TogglePathDrawing(view);
            }
            view.Focus(); e.Use();
        }
        internal static bool SetBinding(bool measurement, KeyCode key, EventModifiers modifiers)
        {
            Load(); modifiers &= Mask;
            if (key < KeyCode.A || key > KeyCode.Z || modifiers == 0)
            { message = CHToolLanguage.Pick("请选择 A–Z 和至少一个修饰键。", "Choose A–Z and at least one modifier."); return false; }
            if ((key == (measurement ? pathKey : measureKey) && modifiers == (measurement ? pathMods : measureMods)) || FindMaterialBinding(key, modifiers) >= 0)
            { message = CHToolLanguage.Pick("场景工具不能使用相同快捷键。", "Scene tools cannot use the same shortcut."); return false; }
            if (measurement) { measureKey = key; measureMods = modifiers; } else { pathKey = key; pathMods = modifiers; }
            string name = measurement ? "measurement" : "path";
            EditorPrefs.SetInt(Prefix + name + ".key", (int)key); EditorPrefs.SetInt(Prefix + name + ".mods", (int)modifiers);
            held = KeyCode.None; message = null; return true;
        }
        internal static void Reset()
        {
            foreach (var name in new[] { "measurement", "path" }) DeleteBinding(name);
            foreach (var name in MaterialActions) DeleteBinding(name);
            loaded = false; Load(); held = KeyCode.None; message = null;
        }
        internal static void Draw()
        {
            Load(); EditorGUILayout.Space();
            EditorGUILayout.LabelField(CHToolLanguage.Pick("场景工具快捷键", "Scene tool shortcuts"), EditorStyles.boldLabel);
            DrawBinding(true, CHToolLanguage.Pick("距离 / 角度测量", "Distance / angle measurement"), measureKey, measureMods);
            DrawBinding(false, CHToolLanguage.Pick("路径绘制", "Path drawing"), pathKey, pathMods);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(CHToolLanguage.Pick("材质通道快捷键", "Material channel shortcuts"), EditorStyles.boldLabel);
            DrawMaterialBinding(0, CHToolLanguage.Pick("切换通道", "Cycle channels"));
            DrawMaterialBinding(1, CHToolLanguage.Pick("切换贴图 / 材质诊断", "Toggle texture / diagnostics"));
            DrawMaterialBinding(2, CHToolLanguage.Pick("恢复正常材质", "Restore materials"));
            DrawMaterialBinding(3, CHToolLanguage.Pick("DrawCall 可视化", "DrawCall heatmap"));
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Warning);
            EditorGUILayout.HelpBox(CHToolLanguage.Pick("快捷键在 Scene 视图获得焦点且未输入文字时生效，设置保存在本机。", "Shortcuts work in a focused Scene view outside text input. Bindings are saved on this computer."), MessageType.None);
            if (GUILayout.Button(CHToolLanguage.Pick("恢复默认快捷键", "Reset shortcuts"))) Reset();
        }
        static int FindMaterialBinding(KeyCode key, EventModifiers modifiers)
        {
            for (int i = 0; i < MaterialActions.Length; i++)
                if (materialKeys[i] == key && materialMods[i] == modifiers) return i;
            return -1;
        }

        internal static bool SetMaterialBinding(int action, KeyCode key, EventModifiers modifiers)
        {
            Load();
            modifiers &= Mask;
            if (key < KeyCode.A || key > KeyCode.Z || action < 0 || action >= MaterialActions.Length) return false;
            int conflict = FindMaterialBinding(key, modifiers);
            if ((key == measureKey && modifiers == measureMods) || (key == pathKey && modifiers == pathMods) ||
                (conflict >= 0 && conflict != action))
            {
                message = CHToolLanguage.Pick("这个快捷键已被场景工具使用。", "This shortcut is already assigned to a Scene tool.");
                return false;
            }
            materialKeys[action] = key;
            materialMods[action] = modifiers;
            EditorPrefs.SetInt(Prefix + MaterialActions[action] + ".key", (int)key);
            EditorPrefs.SetInt(Prefix + MaterialActions[action] + ".mods", (int)modifiers);
            held = KeyCode.None;
            message = null;
            return true;
        }

        static void DeleteBinding(string name)
        {
            EditorPrefs.DeleteKey(Prefix + name + ".key");
            EditorPrefs.DeleteKey(Prefix + name + ".mods");
        }

        static string BindingLabel(int index)
        {
            Load();
            var mods = materialMods[index];
            return ((mods & EventModifiers.Alt) != 0 ? "Alt+" : "") +
                ((mods & EventModifiers.Control) != 0 ? "Ctrl+" : "") +
                ((mods & EventModifiers.Shift) != 0 ? "Shift+" : "") +
                ((mods & EventModifiers.Command) != 0 ? "Cmd+" : "") + materialKeys[index];
        }

        internal static string MaterialOriginalLabel => BindingLabel(2) + " " + CHToolLanguage.Pick("恢复", "restore");

        internal static string MaterialShortcutSummary => BindingLabel(0) + " " +
            CHToolLanguage.Pick("切换通道", "cycle channels") + "  ·  " + BindingLabel(1) + " " +
            CHToolLanguage.Pick("贴图 / 诊断", "texture / diagnostics") + "  ·  " + MaterialOriginalLabel;

        static void DrawBinding(bool measurement, string label, KeyCode key, EventModifiers mods)
        {
            if (DrawBindingFields(label, ref key, ref mods)) SetBinding(measurement, key, mods);
        }

        static void DrawMaterialBinding(int index, string label)
        {
            var key = materialKeys[index];
            var mods = materialMods[index];
            if (DrawBindingFields(label, ref key, ref mods)) SetMaterialBinding(index, key, mods);
        }

        static readonly string[] Letters = Array.ConvertAll("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray(), letter => letter.ToString());

        static bool DrawBindingFields(string label, ref KeyCode key, ref EventModifiers modifiers)
        {
            EditorGUILayout.LabelField(label);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                bool alt = GUILayout.Toggle((modifiers & EventModifiers.Alt) != 0, "Alt", "Button");
                bool ctrl = GUILayout.Toggle((modifiers & EventModifiers.Control) != 0, "Ctrl", "Button");
                bool shift = GUILayout.Toggle((modifiers & EventModifiers.Shift) != 0, "Shift", "Button");
                bool cmd = GUILayout.Toggle((modifiers & EventModifiers.Command) != 0, "Cmd", "Button");
                int next = EditorGUILayout.Popup(Mathf.Clamp((int)key - (int)KeyCode.A, 0, 25), Letters, GUILayout.Width(70));
                key = (KeyCode)((int)KeyCode.A + next);
                modifiers = (alt ? EventModifiers.Alt : 0) | (ctrl ? EventModifiers.Control : 0) |
                    (shift ? EventModifiers.Shift : 0) | (cmd ? EventModifiers.Command : 0);
                return EditorGUI.EndChangeCheck();
            }
        }
    }
}
