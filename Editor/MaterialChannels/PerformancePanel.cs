using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Networking.PlayerConnection;
using UnityEngine.Networking.PlayerConnection;
using UnityEngine;

namespace ASEShaderConverter.Editor
{
    internal static class PerformancePanel
    {
        static bool opened;
        static IConnectionState connectionState;
        static int tab, metric = 2, targetFps = 60;
        static Vector2 scroll;
        static PerformanceCapture.Frame[] frames = Array.Empty<PerformanceCapture.Frame>();
        static readonly Color Accent = new Color(1, .47f, .067f);
        static readonly Color Green = new Color(.29f, .79f, .49f);
        static readonly Color Blue = new Color(.37f, .66f, 1f);
        static string T(string zh, string en) => CHToolLanguage.Pick(zh, en);

        internal static void Activate()
        {
            if (opened) return;
            opened = true;
            PerformanceCapture.Start();
        }

        internal static void ShowHeatmap()
        {
            tab = 1;
        }

        internal static void Deactivate()
        {
            if (!opened) return;
            opened = false;
            connectionState?.Dispose();
            connectionState = null;
            PerformanceCapture.Stop();
        }

        internal static void Draw()
        {
            Activate();
            tab = GUILayout.Toolbar(tab, new[] { T("实时性能", "Live performance"), T("场景热度", "Scene heatmap"), T("场景资源", "Scene resources") });
            if (tab == 1)
            {
                DrawCallPanel.Draw();
                return;
            }
            if (tab == 2)
            {
                SceneResourcePanel.Draw();
                return;
            }
            if (Event.current.type == EventType.Layout) frames = PerformanceCapture.Samples();
            using (var panel = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = panel.scrollPosition;
                DrawSource();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(PerformanceCapture.Active ? T("暂停记录", "Pause recording") : T("开始记录", "Record")))
                    {
                        if (PerformanceCapture.Active) PerformanceCapture.Stop();
                        else PerformanceCapture.Start();
                    }
                    if (GUILayout.Button(T("清空", "Clear"))) PerformanceCapture.Reset();
                    using (new EditorGUI.DisabledScope(frames.Length == 0))
                        if (GUILayout.Button(T("导出 CSV", "Export CSV")))
                        {
                            string path = EditorUtility.SaveFilePanel(T("导出性能采样", "Export performance samples"), "", "CH-Performance", "csv");
                            if (!string.IsNullOrEmpty(path)) PerformanceCapture.Export(path);
                        }
                    if (GUILayout.Button("Profiler"))
                        EditorApplication.ExecuteMenuItem("Window/Analysis/Profiler");
                }
                EditorGUILayout.LabelField(PerformanceCapture.IsRemote
                    ? T("Player · 真机 Development Build 数据", "Player · Development Build telemetry")
                    : PerformanceCapture.PlayMode
                        ? T("Play · 编辑器中的游戏及渲染进程", "Play · game and editor process")
                        : T("Edit · 编辑器进程（Scene、Game 和 UI）", "Edit · editor process (Scene, Game and UI)"), EditorStyles.miniLabel);

                if (PerformanceCapture.DebugViewActive)
                {
                    EditorGUILayout.HelpBox(T("调试显示启用期间暂停性能采样。恢复材质后继续记录。",
                        "Recording pauses while a debug visualization is active. Restore materials to resume."), MessageType.Info);
                    if (GUILayout.Button(T("恢复正常渲染", "Restore normal rendering")))
                    {
                        MaterialChannelPreview.RestoreOriginal();
                        DrawCallHeatmap.Stop();
                    }
                }
                else if (!PerformanceCapture.PlayMode)
                    EditorGUILayout.HelpBox(T("进入 Play 查看游戏 FPS 和帧用时。Edit 的渲染数据显示最近 Game 视图统计，内存来自编辑器进程。",
                        "Enter Play for game FPS and frame time. Edit rendering counts use the latest Game view statistics; memory describes the editor process."), MessageType.None);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (PerformanceCapture.PlayMode)
                    {
                        Tile(0, "FPS", Green);
                        Tile(1, T("帧时间", "Frame time"), Accent);
                    }
                    else
                    {
                        Tile(2, "CPU", Accent);
                        Tile(4, "GPU", Green);
                    }
                    Tile(5, "Draw Calls", Blue);
                    Tile(10, T("内存", "Memory"), Green);
                }
                targetFps = new[] { 30, 60, 120 }[EditorGUILayout.Popup(T("目标帧率", "Target FPS"),
                    targetFps == 30 ? 0 : targetFps == 120 ? 2 : 1, new[] { "30 FPS", "60 FPS", "120 FPS" })];
                var metrics = PerformanceCapture.Metrics;
                metric = EditorGUILayout.Popup(T("趋势图", "History"), metric, metrics.Select(m => m.name).ToArray());
                DrawChart(metric, 132);

                GUILayout.Space(6);
                EditorGUILayout.LabelField(T("渲染 / CPU / 内存数据", "Rendering / CPU / memory"), EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(T("指标", "Metric"), GUILayout.MinWidth(120));
                    GUILayout.Label(T("当前", "Current"), GUILayout.Width(86));
                    GUILayout.Label(T("均值", "Mean"), GUILayout.Width(86));
                    GUILayout.Label(T("峰值", "Peak"), GUILayout.Width(86));
                }
                for (int i = 0; i < metrics.Length; i++)
                {
                    int index = i;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(metrics[i].name, EditorStyles.miniButton, GUILayout.MinWidth(120))) metric = i;
                        var values = Values(index);
                        GUILayout.Label(Format(Latest(index), index), GUILayout.Width(86));
                        GUILayout.Label(Format(values.Length == 0 ? double.NaN : values.Average(), index), GUILayout.Width(86));
                        GUILayout.Label(Format(values.Length == 0 ? double.NaN : values.Max(), index), GUILayout.Width(86));
                    }
                }
            }
        }

        static void DrawSource()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (connectionState == null)
                {
                    var window = Resources.FindObjectsOfTypeAll<ASEShaderConverterWindow>().FirstOrDefault();
                    if (window != null) connectionState = PlayerConnectionGUIUtility.GetConnectionState(window);
                }
                if (connectionState != null)
                    PlayerConnectionGUILayout.ConnectionTargetSelectionDropdown(connectionState, EditorStyles.toolbarDropDown);
                if (GUILayout.Button(T("连接帮助", "Connection help"), GUILayout.Width(86)))
                    EditorUtility.DisplayDialog(T("设备联调", "Device connection"),
                        T("在目标平台构建 Development Build 并启用 Autoconnect Profiler。USB 设备或同一局域网设备通过 Unity 的连接下拉选择，收到采样后即可切换数据源。",
                          "Build a Development Build with Autoconnect Profiler. Select a USB or LAN player in Unity's connection dropdown, then select its telemetry source when samples arrive."), "OK");
            }
            var devices = RemotePerformance.Available.ToArray();
            var labels = new[] { T("本地 Editor / Play", "Local Editor / Play") }
                .Concat(devices.Select(d => d.label + (d.Live ? "" : T("（已断开）", " (disconnected)")))).ToArray();
            int index = Array.FindIndex(devices, d => d.id == PerformanceCapture.PlayerId) + 1;
            int next = EditorGUILayout.Popup(T("数据源", "Data source"), index, labels);
            if (next != index) PerformanceCapture.SelectSource(next == 0 ? -1 : devices[next - 1].id);
            if (PerformanceCapture.IsRemote)
            {
                var device = RemotePerformance.Get(PerformanceCapture.PlayerId);
                EditorGUILayout.HelpBox(device != null && device.Live
                    ? T("设备采样正在接收（5 Hz）。", "Receiving device samples (5 Hz).")
                    : T("等待设备采样或重新连接。图表保留最近数据。", "Waiting for device telemetry or reconnection. History is retained."), MessageType.None);
            }
        }

        static double Latest(int index) => frames.Length == 0 ? double.NaN : frames[frames.Length - 1].values[index];
        static double[] Values(int index) => frames.Select(f => f.values[index]).Where(v => !double.IsNaN(v)).ToArray();
        static string Format(double value, int index)
        {
            if (double.IsNaN(value)) return "—";
            string unit = PerformanceCapture.Metrics[index].unit;
            return value.ToString(unit.Length == 0 ? "N0" : "N1") + (unit.Length == 0 ? "" : " " + unit);
        }

        static void Tile(int index, string name, Color color)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.ExpandWidth(true)))
            {
                GUILayout.Label(name, EditorStyles.miniLabel);
                var style = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16 };
                style.normal.textColor = color;
                GUILayout.Label(Format(Latest(index), index), style);
            }
        }

        static void DrawChart(int index, float height)
        {
            Rect area = GUILayoutUtility.GetRect(100, height, GUILayout.ExpandWidth(true));
            var values = Values(index);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, new Color(.10f,.11f,.13f));
                var plot = new Rect(area.x + 43, area.y + 12, Mathf.Max(1, area.width - 58), area.height - 34);
                bool timing = index == 1 || index == 2 || index == 3 || index == 4;
                double budget = 1000.0 / targetFps;
                double scale = Math.Max(values.Length > 0 ? values.Max() * 1.1 : 1, timing ? budget * 1.2 : 1);
                for (int line = 0; line <= 4; line++)
                {
                    float y = plot.y + plot.height * line / 4f;
                    EditorGUI.DrawRect(new Rect(plot.x, y, plot.width, 1), new Color(.24f,.26f,.28f));
                    GUI.Label(new Rect(area.x + 3, y - 9, 40, 18), (scale * (1 - line / 4f)).ToString("G3"), EditorStyles.miniLabel);
                }
                if (timing)
                {
                    float y = plot.yMax - (float)(budget / scale) * plot.height;
                    EditorGUI.DrawRect(new Rect(plot.x, y, plot.width, 1), Accent);
                    GUI.Label(new Rect(plot.x + 4, y - 17, 100, 17), targetFps + " FPS", EditorStyles.miniLabel);
                }
                double span = frames.Length < 2 ? 1 : Math.Max(.001, frames[frames.Length-1].time - frames[0].time);
                var points = frames.Where(f => !double.IsNaN(f.values[index])).Where((_, i) => i % Math.Max(1, frames.Length / 320) == 0)
                    .Select(f => new Vector3(plot.x + (float)((f.time - frames[0].time) / span) * plot.width,
                        plot.yMax - Mathf.Clamp01((float)(f.values[index] / scale)) * plot.height, 0)).ToArray();
                if (points.Length > 1)
                {
                    var old = Handles.color;
                    Handles.BeginGUI();
                    Handles.color = Green;
                    Handles.DrawAAPolyLine(2, points);
                    Handles.color = old;
                    Handles.EndGUI();
                }
                GUI.Label(new Rect(plot.x, plot.yMax + 4, plot.width, 17),
                    span.ToString("F1") + " s  /  " + frames.Length + T(" 次采样", " samples"), EditorStyles.miniLabel);
            }
            if (values.Length > 0)
            {
                Array.Sort(values);
                double p95 = values[Mathf.Clamp(Mathf.CeilToInt(values.Length * .95f) - 1, 0, values.Length - 1)];
                EditorGUILayout.LabelField(T("均值 / P95 / 峰值", "Mean / P95 / Peak"),
                    Format(values.Average(), index) + "  /  " + Format(p95, index) + "  /  " + Format(values[values.Length - 1], index));
            }
        }
    }
}
