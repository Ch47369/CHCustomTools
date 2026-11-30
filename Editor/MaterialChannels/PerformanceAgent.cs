using System;
using System.Linq;
using CH.CustomTools.Performance;
using UnityEditor;

namespace ASEShaderConverter.Editor
{
    [Serializable]
    public sealed class PerformanceAgentSnapshot
    {
        public int schemaVersion = 1, playerId = -1;
        public string source, device, updatedUtc;
        public bool recording, connected, debugViewPaused;
        public string[] metrics, units;
        public PerformanceAgentSample[] samples;
        public int[] connectedPlayerIds;
    }

    [Serializable]
    public sealed class PerformanceAgentSample
    {
        public double time;
        public double[] values;
    }

    internal static class PerformanceAgent
    {
        internal static PerformanceAgentSnapshot Read(int playerId)
        {
            var snapshot = new PerformanceAgentSnapshot
            {
                updatedUtc = DateTime.UtcNow.ToString("O"),
                metrics = PerformanceMetrics.Names,
                units = PerformanceMetrics.Units,
                connectedPlayerIds = RemotePerformance.Available.Where(d => d.Live).Select(d => d.id).ToArray()
            };
            int remote = playerId >= 0 ? playerId : PerformanceCapture.PlayerId;
            if (remote >= 0)
            {
                var device = RemotePerformance.Get(remote);
                snapshot.source = "Player";
                snapshot.playerId = remote;
                snapshot.device = device?.label ?? "";
                snapshot.connected = device != null && device.Live;
                snapshot.recording = snapshot.connected;
                snapshot.samples = device == null ? Array.Empty<PerformanceAgentSample>() :
                    device.samples.Select(p => new PerformanceAgentSample { time = p.time, values = (double[])p.values.Clone() }).ToArray();
                return snapshot;
            }
            if (!PerformanceCapture.Active) PerformanceCapture.Start();
            snapshot.source = EditorApplication.isPlaying ? "Play" : "Editor";
            snapshot.connected = true;
            snapshot.recording = PerformanceCapture.Active;
            snapshot.debugViewPaused = PerformanceCapture.DebugViewActive;
            var frames = PerformanceCapture.Samples();
            snapshot.samples = frames.Skip(Math.Max(0, frames.Length - 120)).Select(frame => new PerformanceAgentSample
            {
                time = frame.time,
                values = frame.values.Select(v => double.IsNaN(v) || double.IsInfinity(v) ? PerformanceMetrics.Missing : v).ToArray()
            }).ToArray();
            return snapshot;
        }
    }
}
