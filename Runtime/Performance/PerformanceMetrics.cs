using System;
using System.Collections.Generic;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace CH.CustomTools.Performance
{
    public static class PerformanceMetrics
    {
        public static readonly Guid MessageId = new Guid("f9359ad5-a2c9-435e-b0b1-17c72abe845d");
        public const int Missing = -1;
        public const int Count = 16;
        public static readonly string[] Names =
        {
            "FPS", "Frame time", "Main Thread", "Render Thread", "GPU Frame",
            "Draw Calls", "Batches", "SetPass", "Triangles", "Vertices",
            "Total Used Memory", "GC Used Memory", "GC Alloc / Frame", "Graphics Memory", "Texture Memory", "Mesh Memory"
        };
        public static readonly string[] Units = { "fps", "ms", "ms", "ms", "ms", "", "", "", "", "", "MiB", "MiB", "KiB", "MiB", "MiB", "MiB" };
        public static readonly string[] Counters =
        {
            null, null, "Main Thread", "Render Thread", "GPU Frame Time",
            "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count", "Vertices Count",
            "Total Used Memory", "GC Used Memory", "GC Allocated In Frame", "Gfx Used Memory", "Texture Memory", "Mesh Memory"
        };
        public static readonly double[] Divisors =
        {
            1,1,1000000,1000000,1000000,1,1,1,1,1,1048576,1048576,1024,1048576,1048576,1048576
        };
    }

    [Serializable]
    public sealed class PerformancePacket
    {
        public int schemaVersion = 1;
        public string device, platform, unityVersion, applicationVersion;
        public float time;
        public double[] values;
    }

    public sealed class PerformanceSampler : IDisposable
    {
        readonly ProfilerRecorder[] recorders = new ProfilerRecorder[PerformanceMetrics.Count];
        readonly FrameTiming[] timings = new FrameTiming[1];

        public PerformanceSampler()
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var handle in handles)
            {
                string name = ProfilerRecorderHandle.GetDescription(handle).Name;
                int index = Array.IndexOf(PerformanceMetrics.Counters, name);
                if (index < 0 || recorders[index].Valid) continue;
                try
                {
                    recorders[index] = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.Default);
                    if (recorders[index].Valid) recorders[index].Start();
                }
                catch (ArgumentException) { recorders[index] = default; }
            }
        }

        public void Read(double[] values, bool playing)
        {
            for (int index = 0; index < recorders.Length; index++)
            {
                var recorder = recorders[index];
                values[index] = recorder.Valid && recorder.Count > 0
                    ? recorder.LastValueAsDouble / PerformanceMetrics.Divisors[index] : PerformanceMetrics.Missing;
            }
            if (playing)
            {
                if (Time.unscaledDeltaTime > 0)
                {
                    values[0] = 1.0 / Time.unscaledDeltaTime;
                    values[1] = Time.unscaledDeltaTime * 1000;
                }
                if (FrameTimingManager.IsFeatureEnabled())
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                        values[4] = timings[0].gpuFrameTime;
                }
            }
            if (values[4] <= 0) values[4] = PerformanceMetrics.Missing;
        }

        public void Dispose()
        {
            for (int index = 0; index < recorders.Length; index++)
            {
                if (recorders[index].Valid) recorders[index].Dispose();
                recorders[index] = default;
            }
        }
    }
}
