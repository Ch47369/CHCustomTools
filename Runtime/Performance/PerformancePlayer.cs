#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System.Text;
using UnityEngine;
using UnityEngine.Networking.PlayerConnection;

namespace CH.CustomTools.Performance
{
    internal sealed class PerformancePlayer : MonoBehaviour
    {
        PerformanceSampler sampler;
        PerformancePacket packet;
        float nextSample;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartPlayer()
        {
            var target = new GameObject("CH Performance Telemetry");
            target.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(target);
            target.AddComponent<PerformancePlayer>();
        }

        void Awake()
        {
            packet = new PerformancePacket
            {
                device = SystemInfo.deviceModel,
                platform = Application.platform.ToString(),
                unityVersion = Application.unityVersion,
                applicationVersion = Application.version,
                values = new double[PerformanceMetrics.Count]
            };
        }

        void Update()
        {
            var connection = PlayerConnection.instance;
            if (!connection.isConnected)
            {
                sampler?.Dispose();
                sampler = null;
                return;
            }
            if (sampler == null) sampler = new PerformanceSampler();
            if (Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .2f;
            packet.time = Time.unscaledTime;
            sampler.Read(packet.values, true);
            connection.Send(PerformanceMetrics.MessageId, Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet)));
        }

        void OnDestroy() { sampler?.Dispose(); }
    }
}
#endif
