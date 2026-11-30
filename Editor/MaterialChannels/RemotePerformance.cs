using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CH.CustomTools.Performance;
using UnityEditor;
using UnityEditor.Networking.PlayerConnection;
using UnityEngine;
using UnityEngine.Networking.PlayerConnection;

namespace ASEShaderConverter.Editor
{
    [InitializeOnLoad]
    internal static class RemotePerformance
    {
        internal sealed class Device
        {
            internal int id;
            internal string label;
            internal PerformancePacket latest;
            internal double received;
            internal readonly Queue<PerformancePacket> samples = new Queue<PerformancePacket>();
            internal bool Live => EditorApplication.timeSinceStartup - received < 3;
        }

        static readonly Dictionary<int, Device> Devices = new Dictionary<int, Device>();
        static bool registered;
        internal static IEnumerable<Device> Available => Devices.Values.OrderBy(d => d.id);

        static RemotePerformance()
        {
            EditorApplication.delayCall += Register;
            AssemblyReloadEvents.beforeAssemblyReload += Unregister;
            EditorApplication.quitting += Unregister;
        }

        static void Register()
        {
            if (registered) return;
            EditorConnection.instance.Register(PerformanceMetrics.MessageId, Receive);
            EditorConnection.instance.RegisterDisconnection(Disconnected);
            registered = true;
        }

        static void Unregister()
        {
            if (!registered) return;
            EditorConnection.instance.Unregister(PerformanceMetrics.MessageId, Receive);
            EditorConnection.instance.UnregisterDisconnection(Disconnected);
            registered = false;
        }

        static void Disconnected(int id)
        {
            if (Devices.TryGetValue(id, out var device)) device.received = double.NegativeInfinity;
        }

        internal static Device Get(int id) => Devices.TryGetValue(id, out var device) ? device : null;

        static void Receive(MessageEventArgs message)
        {
            if (message.data == null || message.data.Length > 8192) return;
            PerformancePacket packet;
            try { packet = JsonUtility.FromJson<PerformancePacket>(Encoding.UTF8.GetString(message.data)); }
            catch (ArgumentException) { return; }
            if (packet == null || packet.schemaVersion != 1 || packet.values?.Length != PerformanceMetrics.Count ||
                !float.IsFinite(packet.time) || packet.time < 0) return;
            for (int i = 0; i < packet.values.Length; i++)
                if (double.IsNaN(packet.values[i]) || double.IsInfinity(packet.values[i]) || packet.values[i] < 0)
                    packet.values[i] = PerformanceMetrics.Missing;
            if (!Devices.TryGetValue(message.playerId, out var device))
                Devices.Add(message.playerId, device = new Device { id = message.playerId });
            if (device.latest != null && packet.time < device.latest.time) device.samples.Clear();
            device.latest = packet;
            string label = (packet.device ?? "Player") + " · " + (packet.platform ?? "");
            device.label = label.Length > 100 ? label.Substring(0, 100) : label;
            device.received = EditorApplication.timeSinceStartup;
            device.samples.Enqueue(packet);
            while (device.samples.Count > 120) device.samples.Dequeue();
            PerformanceCapture.AcceptRemote(device.id, packet);
        }
    }
}
