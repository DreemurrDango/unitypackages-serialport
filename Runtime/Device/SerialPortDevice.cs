using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 串口设备门面：把 5.x 里的 SerialPort / SerialPortController / SerialPortManager 三套几乎相同的
    /// MonoBehaviour 合并成一个。挂到场景物体上、填好端口参数即可收发。
    ///
    /// 数据流：后台读线程 → FrameFramer 拆包 → 帧队列 → Update() 里 Drain 并派发事件。
    /// 所有 UnityEvent 都在主线程触发，可以直接改 UI / 调 Unity API。
    /// </summary>
    [AddComponentMenu("DreemurrStudio/串口设备 (Serial Port Device)")]
    public class SerialPortDevice : MonoBehaviour
    {
        private const string DefaultConfigFolder = "Configs/ComConfigs";

        [Header("连接参数")]
        [SerializeField] private SerialPortSettings settings = new SerialPortSettings();

        [Header("拆包与校验")]
        [SerializeField] private FrameConfig frameConfig = new FrameConfig();

        [Header("运行行为")]
        [Tooltip("OnEnable 时自动打开串口")]
        [SerializeField] private bool autoOpen = true;

        [Tooltip("每帧最多从队列里取走多少帧；高频量表设备可以适当调大")]
        [SerializeField] private int maxFramesPerUpdate = 512;

        [Tooltip("帧队列上限，超出时丢弃最旧的帧并计入统计")]
        [SerializeField] private int queueCapacity = 4096;

        [Header("事件规则")]
        [Tooltip("帧内容以 key 开头时，派发名为 name 的事件")]
        [SerializeField] private List<SerialEventRule> eventRules = new List<SerialEventRule>();

        [Header("日志")]
        [SerializeField] private bool logConnection = true;
        [SerializeField] private bool logFrames = false;
        [SerializeField] private bool logEvents = false;
        [SerializeField] private bool logErrors = true;

        [Header("UnityEvent")]
        [Tooltip("(事件名, 完整帧十六进制)。没有命中任何规则时事件名为空字符串")]
        [SerializeField] private UnityEvent<string, string> onFrameEvent = new UnityEvent<string, string>();
        [Tooltip("(事件名, 文本内容)，按当前 PayloadEncoding 解码")]
        [SerializeField] private UnityEvent<string, string> onFrameText = new UnityEvent<string, string>();
        [SerializeField] private UnityEvent<string> onLinkFault = new UnityEvent<string>();

        private readonly List<SerialFrame> _dispatchBuffer = new List<SerialFrame>();
        private SerialLink _link;

        /// <summary>底层链路，需要订阅 C# 事件或读取统计时使用。</summary>
        public SerialLink Link => _link;

        public SerialStatistics Statistics => _link?.Statistics;

        public bool IsOpen => _link != null && _link.IsOpen;

        public SerialPortSettings Settings => settings;

        public FrameConfig FrameConfig => frameConfig;

        public IReadOnlyList<SerialEventRule> EventRules => eventRules;

        /// <summary>收到任意一帧（在 Update 中触发，主线程）。</summary>
        public event Action<SerialFrame> FrameReceived;
        /// <summary>命中事件规则。</summary>
        public event Action<string, SerialFrame> EventReceived;

        private void OnEnable()
        {
            if (autoOpen) Open();
        }

        private void OnDisable()
        {
            Close();
        }

        private void OnDestroy()
        {
            _link?.Dispose();
            _link = null;
        }

        private void Update()
        {
            if (_link == null) return;

            // 一次取一批（高频场景比逐帧取便宜），再逐帧做规则匹配与派发。
            var count = _link.Drain(_dispatchBuffer, maxFramesPerUpdate);
            if (count <= 0) return;

            for (var i = 0; i < _dispatchBuffer.Count; i++) Dispatch(_dispatchBuffer[i]);
        }

        /// <summary>打开串口。失败只记日志，不抛异常（避免 OnEnable 里崩溃）。</summary>
        public bool Open()
        {
            if (_link == null) Rebuild();

            if (_link.TryOpen(out var error))
            {
                if (logConnection) Debug.Log($"[SerialPort] 已打开 {settings.FormatDescription()}");
                return true;
            }

            if (logErrors) Debug.LogError($"[SerialPort] 打开 {settings.portName} 失败：{error}");
            return false;
        }

        public void Close()
        {
            if (_link == null || !_link.IsOpen) return;
            _link.Close();
            if (logConnection) Debug.Log($"[SerialPort] 已关闭 {settings.portName}");
        }

        /// <summary>改完参数后重建链路（会关闭再打开）。</summary>
        public void Rebuild()
        {
            _link?.Dispose();
            _link = new SerialLink(settings, frameConfig);
            _link.QueueCapacity = queueCapacity;
            _link.Faulted += OnFault;
        }

        public void SendHex(string hex) => _link?.SendHex(hex);

        public void SendText(string text) => _link?.SendText(text);

        public void SendBytes(byte[] data) => _link?.Send(data);

        /// <summary>发送「载荷 + 校验码」，校验类型取自 FrameConfig。</summary>
        public void SendWithChecksum(byte[] payload)
        {
            if (_link == null) return;
            SendBytes(Checksums.Append(payload, frameConfig.checksum, frameConfig.checksumLittleEndian));
        }

        public void ClearQueue() => _link?.ClearQueue();

        /// <summary>把当前参数存成 JSON（默认落在 StreamingAssets/Configs/ComConfigs）。</summary>
        public void SaveConfig(string fileName = null)
        {
            var path = ResolveConfigPath(fileName);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var payload = new DeviceConfigPayload(settings.Clone(), frameConfig.Clone(), eventRules);
            File.WriteAllText(path, JsonUtility.ToJson(payload, true));
            if (logConnection) Debug.Log($"[SerialPort] 配置已保存到 {path}");
        }

        /// <summary>从 JSON 载入参数（文件不存在时返回 false，不改动当前参数）。</summary>
        public bool LoadConfig(string fileName = null)
        {
            var path = ResolveConfigPath(fileName);
            if (!File.Exists(path))
            {
                if (logErrors) Debug.LogWarning($"[SerialPort] 配置文件不存在：{path}");
                return false;
            }

            var payload = JsonUtility.FromJson<DeviceConfigPayload>(File.ReadAllText(path));
            if (payload == null) return false;

            if (payload.settings != null) settings = payload.settings;
            if (payload.frameConfig != null) frameConfig = payload.frameConfig;
            if (payload.eventRules != null) eventRules = payload.eventRules;
            Rebuild();
            if (logConnection) Debug.Log($"[SerialPort] 已载入配置 {path}");
            return true;
        }

        public string ResolveConfigPath(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) fileName = settings.portName + ".json";
            if (!fileName.EndsWith(".json")) fileName += ".json";
            return Path.Combine(Application.streamingAssetsPath, DefaultConfigFolder, fileName);
        }

        private void OnFault(SerialLink link, SerialLinkFault fault)
        {
            if (logErrors) Debug.LogError($"[SerialPort] {fault}");
            onLinkFault?.Invoke(fault.ToString());
        }

        private void Dispatch(SerialFrame frame)
        {
            if (logFrames) Debug.Log($"[SerialPort] 收 {frame.ToHex()}");

            FrameReceived?.Invoke(frame);

            var hex = frame.ToHex();
            var text = frame.ToText(settings.encoding);

            var matched = false;
            if (eventRules != null)
            {
                for (var i = 0; i < eventRules.Count; i++)
                {
                    var rule = eventRules[i];
                    if (rule == null || !rule.IsValid) continue;
                    if (!Matches(rule, frame)) continue;

                    matched = true;
                    if (logEvents) Debug.Log($"[SerialPort] 事件 {rule.name} <- {hex}");
                    EventReceived?.Invoke(rule.name, frame);
                    onFrameEvent?.Invoke(rule.name, rule.includePayload ? hex : string.Empty);
                    onFrameText?.Invoke(rule.name, text);
                }
            }

            if (!matched)
            {
                onFrameEvent?.Invoke(string.Empty, hex);
                onFrameText?.Invoke(string.Empty, text);
            }
        }

        private bool Matches(SerialEventRule rule, SerialFrame frame)
        {
            if (rule.keyIsText)
            {
                var text = frame.ToText(settings.encoding);
                return text.StartsWith(rule.key,
                    rule.ignoreCase ? System.StringComparison.OrdinalIgnoreCase : System.StringComparison.Ordinal);
            }

            byte[] key;
            try
            {
                key = SerialConvert.HexToBytes(rule.key);
            }
            catch (System.FormatException)
            {
                return false;
            }

            if (key.Length == 0 || key.Length > frame.Length) return false;
            for (var i = 0; i < key.Length; i++)
            {
                if (frame.Data[i] != key[i]) return false;
            }
            return true;
        }

        private void OnValidate()
        {
            maxFramesPerUpdate = Mathf.Clamp(maxFramesPerUpdate, 1, 65536);
            queueCapacity = Mathf.Clamp(queueCapacity, 1, 1 << 20);
            if (settings == null) settings = new SerialPortSettings();
            if (frameConfig == null) frameConfig = new FrameConfig();
        }

        [System.Serializable]
        private sealed class DeviceConfigPayload
        {
            public SerialPortSettings settings;
            public FrameConfig frameConfig;
            public List<SerialEventRule> eventRules;

            public DeviceConfigPayload() { }

            public DeviceConfigPayload(SerialPortSettings settings, FrameConfig frameConfig, List<SerialEventRule> rules)
            {
                this.settings = settings;
                this.frameConfig = frameConfig;
                eventRules = rules != null ? new List<SerialEventRule>(rules) : new List<SerialEventRule>();
            }
        }
    }
}
