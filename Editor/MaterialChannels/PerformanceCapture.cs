using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CH.CustomTools.Performance;
using UnityEditor;
using UnityEngine;

namespace ASEShaderConverter.Editor
{
    [InitializeOnLoad]
    internal static class PerformanceCapture
    {
        internal sealed class Metric
        {
            internal readonly string name, unit;
            internal Metric(string name, string unit) { this.name = name; this.unit = unit; }
        }

        internal sealed class Frame
        {
            internal double time;
            internal double[] values;
        }

        internal static readonly Metric[] Metrics = PerformanceMetrics.Names
            .Select((name, index) => new Metric(name, PerformanceMetrics.Units[index])).ToArray();

        const int Capacity = 3600;
        static readonly Frame[] History = new Frame[Capacity];
        static PerformanceSampler sampler;
        static double remoteStart = -1;
        internal static int PlayerId { get; private set; } = -1;
        internal static bool IsRemote => PlayerId >= 0;
        static int head, count, lastFrame = -1;
        static double nextSample, started;
        static bool wasPlaying;
        internal static bool Active { get; private set; }
        internal static bool DebugViewActive => !IsRemote && (DrawCallHeatmap.Active || MaterialChannelPreview.Active);
        internal static bool PlayMode => IsRemote || EditorApplication.isPlaying;
        internal static int Count => count;

        static PerformanceCapture()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += _ =>
            {
                if (Active && !IsRemote) Reset();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
        }

        internal static void Start()
        {
            if (Active) return;
            if (!IsRemote) sampler = new PerformanceSampler();
            for (int i = 0; i < Capacity; i++)
                if (History[i] == null) History[i] = new Frame { values = new double[Metrics.Length] };
            Active = true;
            if (count == 0 || PlayMode != wasPlaying) Reset();
        }

        internal static void Stop()
        {
            Active = false;
            sampler?.Dispose();
            sampler = null;
        }

        internal static void SelectSource(int player)
        {
            if (PlayerId == player) return;
            bool running = Active;
            Stop();
            PlayerId = player;
            Reset();
            if (running) Start();
        }

        internal static void AcceptRemote(int player, PerformancePacket packet)
        {
            if (!Active || PlayerId != player) return;
            if (remoteStart < 0 || (count > 0 && packet.time - remoteStart < History[(head - 1 + Capacity) % Capacity].time))
            {
                Reset();
                remoteStart = packet.time;
            }
            var frame = History[head];
            frame.time = packet.time - remoteStart;
            for (int i = 0; i < Metrics.Length; i++)
                frame.values[i] = packet.values[i] < 0 ? double.NaN : packet.values[i];
            Advance();
        }

        internal static void Reset()
        {
            head = count = 0;
            remoteStart = -1;
            started = EditorApplication.timeSinceStartup;
            nextSample = started;
            lastFrame = -1;
            wasPlaying = PlayMode;
        }

        internal static Frame[] Samples()
        {
            var result = new Frame[count];
            int first = (head - count + Capacity) % Capacity;
            for (int index = 0; index < count; index++) result[index] = History[(first + index) % Capacity];
            return result;
        }

        static void Update()
        {
            if (!Active || IsRemote || DebugViewActive || EditorApplication.isCompiling || sampler == null) return;
            if (PlayMode != wasPlaying) Reset();
            double now = EditorApplication.timeSinceStartup;
            if (PlayMode)
            {
                int frame = Time.frameCount;
                if (frame == lastFrame || EditorApplication.isPaused) return;
                lastFrame = frame;
            }
            else
            {
                if (now < nextSample) return;
                nextSample = now + .2;
            }
            var frameSample = History[head];
            var values = frameSample.values;
            sampler.Read(values, PlayMode);
            for (int i = 0; i < Metrics.Length; i++)
                if (values[i] < 0) values[i] = double.NaN;
            // Unity's Game-view statistics supply the latest rendered-frame counters in Edit mode.
            // ProfilerRecorder's Render counters may be zero between editor frames.
            if (!PlayMode || double.IsNaN(values[5]) || values[5] == 0)
            {
                if (UnityStats.drawCalls > 0)
                {
                    values[5] = UnityStats.drawCalls;
                    values[6] = UnityStats.batches;
                    values[7] = UnityStats.setPassCalls;
                    values[8] = UnityStats.triangles;
                    values[9] = UnityStats.vertices;
                }
                else if (!PlayMode)
                    for (int index = 5; index <= 9; index++) values[index] = double.NaN;
            }
            frameSample.time = now - started;
            Advance();
        }

        static void Advance()
        {
            head = (head + 1) % Capacity;
            count = Math.Min(count + 1, Capacity);
        }

        internal static void Export(string path)
        {
            var frames = Samples();
            using (var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(true)))
            {
                writer.WriteLine("Time (s),Mode," + string.Join(",", Metrics.Select(m => m.name + (m.unit.Length > 0 ? " (" + m.unit + ")" : ""))));
                foreach (var frame in frames)
                    writer.WriteLine(frame.time.ToString("F3", CultureInfo.InvariantCulture) + "," + (IsRemote ? "Player " + PlayerId : wasPlaying ? "Play" : "Editor") + "," +
                        string.Join(",", frame.values.Select(v => double.IsNaN(v) ? "" : v.ToString("G9", CultureInfo.InvariantCulture))));
            }
        }
    }
}
