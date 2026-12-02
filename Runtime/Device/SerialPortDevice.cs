using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Events;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>端口名的解析方式。</summary>
    public enum SerialPortNameMode
    {
        /// <summary>始终使用 Settings 里填写的端口名。</summary>
        Fixed = 0,
        /// <summary>从本机可用串口里按正则挑第一个匹配的口，适合换机器后串口号变化的情况。</summary>
        AutoByPattern = 1
    }

    /// <summary>
    /// 串口设备门面：挂到场景物体上、填好端口参数即可收发。
    ///
    /// 数据流：后台读线程 → FrameFramer 拆包 → 帧队列 → Update() 里 Drain 并派发事件。
    /// 所有 UnityEvent 都在主线程触发，可以直接改 UI / 调 Unity API。
    /// </summary>
    [AddComponentMenu("DreemurrStudio/串口设备 (Serial Port Device)")]
    public class SerialPortDevice : MonoBehaviour
    {
        private const string DefaultConfigFolder = "Configs/ComConfigs";
        private const string DefaultPortPattern = "COM[2-9]";
        private const string FallbackConfigName = "SerialPortDevice";

        [Header("连接参数")]
        [Tooltip("串口参数：端口名、波特率、数据位、校验位、停止位、流控与超时。端口名填 COM7 这样的名字。")]
        [SerializeField] private SerialPortSettings settings = new SerialPortSettings();

        [Header("端口名解析")]
        [Tooltip("固定：始终使用上面填的端口名。\n自动：从本机可用串口里按下面的规则挑一个（默认 COM2~COM9），适合把配置拷到另一台机器、串口号变化的情况。")]
        [SerializeField] private SerialPortNameMode nameMode = SerialPortNameMode.Fixed;

        [Tooltip("端口名自动模式的匹配规则，.NET 正则、忽略大小写。\n默认 COM[2-9] 匹配 COM2~COM9；要匹配到 COM10 及以上可以写 COM\\d+。")]
        [SerializeField] private string namePattern = DefaultPortPattern;

        [Header("拆包与校验")]
        [Tooltip("怎么把字节流切成帧：原始（读到什么就是什么）/ 分隔符 / 固定长度 / 包头+长度字段。\n高频量表设备选「包头+长度字段」，事件型设备（A0、FF）选原始即可。")]
        [SerializeField] private FrameConfig frameConfig = new FrameConfig();

        [Header("配置文件")]
        [Tooltip("勾选后，OnEnable 时先读取 StreamingAssets/Configs/ComConfigs 下的配置文件；文件存在时以文件里的参数为准。\n换机器、串口号变了，只要改 JSON 即可，不必重新打包。")]
        [SerializeField] private bool loadConfigOnEnable = true;

        [Tooltip("配置文件名（不含路径与 .json 扩展名）。\n留空 = 用本 GameObject 的名字，跟着物体改名走，换端口号不会读错配置。\n填了就固定用这个名字。")]
        [SerializeField] private string configFileName = "";

        [Header("运行行为")]
        [Tooltip("OnEnable 时自动打开串口。")]
        [SerializeField] private bool autoOpen = true;

        [Tooltip("每帧最多从队列里取走多少帧。高频量表设备（每秒 100 帧以上）可以适当调大。")]
        [SerializeField] private int maxFramesPerUpdate = 512;

        [Tooltip("帧队列上限。主线程卡顿时溢出的最旧帧会被丢弃，并计入统计的「溢出」。")]
        [SerializeField] private int queueCapacity = 4096;

        [Header("事件规则")]
        [Tooltip("事件规则：先按「帧前缀 / 逐字节掩码 / 任意帧」筛选，再可选地从帧里取某个字节作为取值。\n短事件码（A0、A1）用帧前缀；带包头和校验码的设备用掩码或前缀 + 取值偏移。")]
        [SerializeField] private List<SerialEventRule> eventRules = new List<SerialEventRule>();

        [Header("日志")]
        [Tooltip("打开/关闭串口时打一条 Log。")]
        [SerializeField] private bool logConnection = true;

        [Tooltip("每收到一帧打一条 Log。高频设备打开会刷屏，只在调试时勾选。")]
        [SerializeField] private bool logFrames = false;

        [Tooltip("命中事件规则时打一条 Log。")]
        [SerializeField] private bool logEvents = false;

        [Tooltip("读写异常、打开失败时打 LogError。建议保持勾选，否则串口打不开时只能看到「没有数据」。")]
        [SerializeField] private bool logErrors = true;

        [Header("UnityEvent")]
        [Tooltip("(事件名, 整帧十六进制)。命中事件规则时事件名是规则名，没命中时是空字符串。")]
        [SerializeField] private UnityEvent<string, string> onFrameEvent = new UnityEvent<string, string>();

        [Tooltip("(事件名, 文本内容)，按 Settings 里的 Encoding 解码。")]
        [SerializeField] private UnityEvent<string, string> onFrameText = new UnityEvent<string, string>();

        [Tooltip("(事件名, 取值标签, 整帧十六进制)。\n取值标签来自规则的映射表，例如「上」「下」；没有配取值时是空字符串。\n这是接业务逻辑最常用的一个事件。")]
        [SerializeField] private UnityEvent<string, string, string> onEventValue = new UnityEvent<string, string, string>();

        [Tooltip("串口出错时触发，参数是错误描述，可以直接接到 UI 上提示玩家。")]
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

        public SerialPortNameMode NameMode => nameMode;

        public string NamePattern => namePattern;

        /// <summary>配置文件名（不含扩展名）；留空表示跟随 GameObject 名字。</summary>
        public string ConfigFileName => configFileName;

        /// <summary>配置文件在 StreamingAssets 下的完整路径。</summary>
        public string ConfigPath => ResolveConfigPath(null);

        /// <summary>收到任意一帧（在 Update 中触发，主线程）。</summary>
        public event Action<SerialFrame> FrameReceived;
        /// <summary>命中事件规则（事件名, 帧）。</summary>
        public event Action<string, SerialFrame> EventReceived;
        /// <summary>命中事件规则（事件名, 取值描述, 帧）。取值描述可能是映射标签、文本或数字。</summary>
        public event Action<string, string, SerialFrame> EventFired;

        private void OnEnable()
        {
            if (loadConfigOnEnable) LoadConfig(null, true);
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

        /// <summary>
        /// 按当前模式确定要用的端口名：固定模式直接返回 Settings 里的名字，
        /// 自动模式从本机串口列表里按正则挑第一个没被占用的口，并写回 Settings。
        /// </summary>
        public bool ResolvePortName(out string error)
        {
            error = null;

            if (nameMode == SerialPortNameMode.Fixed)
            {
                if (string.IsNullOrWhiteSpace(settings.portName))
                {
                    error = "端口名为空：请在 Settings 里填写，或把「端口名解析」改成自动并给一条匹配规则";
                    return false;
                }
                return true;
            }

            var ports = SerialPortRegistry.GetPortNames();
            if (ports.Length == 0)
            {
                error = "本机没有枚举到任何串口";
                return false;
            }

            Regex regex;
            try
            {
                regex = new Regex(string.IsNullOrEmpty(namePattern) ? DefaultPortPattern : namePattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            catch (Exception ex)
            {
                error = "端口名匹配规则无效：" + ex.Message;
                return false;
            }

            for (var i = 0; i < ports.Length; i++)
            {
                var port = ports[i];
                if (!regex.IsMatch(port)) continue;
                if (SerialPortRegistry.IsPortBusy(port) && !string.Equals(port, settings.portName, StringComparison.OrdinalIgnoreCase)) continue;

                if (!string.Equals(settings.portName, port, StringComparison.Ordinal))
                {
                    settings.portName = port;
                    if (logConnection) Debug.Log($"[SerialPort] 自动匹配到端口 {port}（规则 {namePattern}）");
                }
                return true;
            }

            error = $"没有端口匹配规则 {namePattern}（本机：{string.Join(", ", ports)}）";
            return false;
        }

        /// <summary>打开串口。失败只记日志，不抛异常（避免 OnEnable 里崩溃）。</summary>
        public bool Open()
        {
            if (!ResolvePortName(out var resolveError))
            {
                if (logErrors) Debug.LogError($"[SerialPort] {resolveError}");
                return false;
            }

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
        public void SendWithChecksum(byte[] payload) => SendWithChecksum(payload, frameConfig.checksum);

        /// <summary>发送「载荷 + 指定类型的校验码」，校验码按 FrameConfig 的字节序追加。</summary>
        public void SendWithChecksum(byte[] payload, ChecksumKind kind)
        {
            if (payload == null || payload.Length == 0) return;
            var full = Checksums.Append(payload, kind, frameConfig.checksumLittleEndian);
            SendBytes(full);
        }

        public void ClearQueue() => _link?.ClearQueue();

        /// <summary>
        /// 把一段合成的十六进制数据当成「刚收到的一帧」走完整的事件分发，不经过串口与拆包器。
        /// 用于在编辑器里对着协议文档验证事件规则，以及在没有硬件时调试事件逻辑。
        /// </summary>
        public bool InjectFrameHex(string hex, out string error)
        {
            byte[] data;
            if (!SerialConvert.TryHexToBytes(hex, out data, out error)) return false;
            if (data.Length == 0)
            {
                error = "十六进制内容为空";
                return false;
            }

            Dispatch(new SerialFrame(data, System.Diagnostics.Stopwatch.GetTimestamp(), 0L));
            return true;
        }

        /// <summary>同上，直接给字节数组。</summary>
        public void InjectFrame(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            Dispatch(new SerialFrame(data, System.Diagnostics.Stopwatch.GetTimestamp(), 0L));
        }

        /// <summary>把当前参数存成 JSON（默认落在 StreamingAssets/Configs/ComConfigs）。</summary>
        public void SaveConfig(string fileName = null)
        {
            var path = ResolveConfigPath(fileName);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var payload = new DeviceConfigPayload(settings.Clone(), frameConfig.Clone(), eventRules, nameMode, namePattern);
            File.WriteAllText(path, JsonUtility.ToJson(payload, true));
            if (logConnection) Debug.Log($"[SerialPort] 配置已保存到 {path}");
        }

        /// <summary>
        /// 从 JSON 载入参数。文件不存在时返回 false 且不改动当前参数。
        /// quiet 为 true 时不打「文件不存在」的警告（OnEnable 里用）。
        /// </summary>
        public bool LoadConfig(string fileName = null, bool quiet = false)
        {
            var path = ResolveConfigPath(fileName);
            if (!File.Exists(path))
            {
                if (!quiet && logErrors) Debug.LogWarning($"[SerialPort] 配置文件不存在：{path}");
                return false;
            }

            DeviceConfigPayload payload;
            try
            {
                payload = JsonUtility.FromJson<DeviceConfigPayload>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                if (logErrors) Debug.LogError($"[SerialPort] 配置文件读取失败（{path}）：{ex.Message}");
                return false;
            }

            if (payload == null) return false;

            // 用 FromJsonOverwrite 就地覆盖，保持 Inspector 里持有的对象引用不变。
            if (payload.settings != null) JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(payload.settings), settings);
            if (payload.frameConfig != null) JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(payload.frameConfig), frameConfig);
            if (payload.eventRules != null) eventRules = new List<SerialEventRule>(payload.eventRules);
            if (payload.nameMode.HasValue) nameMode = payload.nameMode.Value;
            if (!string.IsNullOrEmpty(payload.namePattern)) namePattern = payload.namePattern;

            var invalid = payload.settings == null ? "配置文件缺少串口参数" : null;
            if (invalid == null && !settings.Validate(out var error)) invalid = error;
            if (invalid != null && logErrors)
            {
                Debug.LogError($"[SerialPort] 配置文件里的参数不合法：{invalid}");
            }

            Rebuild();
            if (logConnection) Debug.Log($"[SerialPort] 已载入配置 {path}");
            return true;
        }

        /// <summary>把当前 Inspector 里的参数写回场景（运行时改了 NameMode 之类需要保存时用）。</summary>
        public void SetPortNameMode(SerialPortNameMode mode, string pattern)
        {
            nameMode = mode;
            if (!string.IsNullOrEmpty(pattern)) namePattern = pattern;
        }

        /// <summary>
        /// 配置文件路径。
        /// 优先级：显式传入的 fileName &gt; Inspector 里的 Config File Name &gt; GameObject 名字。
        /// 之所以默认用物体名而不是端口名：换一个端口号不该让整个配置读不到。
        /// </summary>
        public string ResolveConfigPath(string fileName)
        {
            var name = !string.IsNullOrWhiteSpace(fileName) ? fileName : configFileName;
            if (string.IsNullOrWhiteSpace(name)) name = gameObject != null ? gameObject.name : null;
            if (string.IsNullOrWhiteSpace(name)) name = settings.portName;
            if (string.IsNullOrWhiteSpace(name)) name = FallbackConfigName;
            return BuildConfigPath(name);
        }

        private static string BuildConfigPath(string name)
        {
            name = SanitizeFileName(name);
            if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name += ".json";
            // Path.Combine 会把 "Configs/ComConfigs" 原样拼进去，显示出来是混用分隔符的路径，
            // 统一成正斜杠便于阅读，也避免日志里看起来像 bug。
            var directory = Path.Combine(Application.streamingAssetsPath, DefaultConfigFolder);
            return Path.Combine(directory, name).Replace('\\', '/');
        }

        /// <summary>去掉文件名里不能用的字符，避免物体叫 "Device A" 或含冒号时写文件失败。</summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return FallbackConfigName;
            var invalid = Path.GetInvalidFileNameChars();
            var chars = name.ToCharArray();
            var changed = false;
            for (var i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) < 0 && chars[i] != ':') continue;
                chars[i] = '_';
                changed = true;
            }
            var result = changed ? new string(chars) : name;
            result = result.Trim();
            return string.IsNullOrEmpty(result) ? FallbackConfigName : result;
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
                    if (!SerialEventMatcher.TryMatch(rule, frame.Data, 0, frame.Length, out var match)) continue;

                    matched = true;
                    var value = match.DescribeValue();
                    if (logEvents)
                    {
                        Debug.Log(string.IsNullOrEmpty(value)
                            ? $"[SerialPort] 事件 {match.Name} <- {hex}"
                            : $"[SerialPort] 事件 {match.Name} = {value} <- {hex}");
                    }

                    EventReceived?.Invoke(match.Name, frame);
                    EventFired?.Invoke(match.Name, value, frame);
                    onFrameEvent?.Invoke(match.Name, rule.includePayload ? hex : string.Empty);
                    onFrameText?.Invoke(match.Name, rule.includePayload ? text : string.Empty);
                    onEventValue?.Invoke(match.Name, value, rule.includePayload ? hex : string.Empty);
                }
            }

            if (!matched)
            {
                onFrameEvent?.Invoke(string.Empty, hex);
                onFrameText?.Invoke(string.Empty, text);
            }
        }

        private void OnValidate()
        {
            maxFramesPerUpdate = Mathf.Clamp(maxFramesPerUpdate, 1, 65536);
            queueCapacity = Mathf.Clamp(queueCapacity, 1, 1 << 20);
            if (settings == null) settings = new SerialPortSettings();
            if (frameConfig == null) frameConfig = new FrameConfig();
            if (string.IsNullOrEmpty(namePattern)) namePattern = DefaultPortPattern;

#if UNITY_EDITOR
            MigrateConfigIfRenamed();
#endif
        }

#if UNITY_EDITOR
        private string _editorLastName;

        /// <summary>
        /// GameObject 改名时，把「按物体名解析出来的」配置文件同步改名。
        /// 只跟着改名走：Inspector 里显式填了 Config File Name 的不动。
        /// </summary>
        private void MigrateConfigIfRenamed()
        {
            if (gameObject == null) return;
            var current = gameObject.name;
            if (string.IsNullOrEmpty(_editorLastName))
            {
                _editorLastName = current;
                return;
            }
            if (string.Equals(_editorLastName, current, StringComparison.Ordinal)) return;

            var previous = _editorLastName;
            _editorLastName = current;

            if (!string.IsNullOrEmpty(configFileName)) return;

            var oldPath = BuildConfigPath(previous);
            var newPath = BuildConfigPath(current);
            if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase)) return;
            if (!File.Exists(oldPath)) return;

            try
            {
                var directory = Path.GetDirectoryName(newPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(newPath)) File.Delete(newPath);
                File.Move(oldPath, newPath);
                Debug.Log($"[SerialPort] 物体改名，配置文件已同步改名：{oldPath} → {newPath}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SerialPort] 配置文件改名失败（{oldPath} → {newPath}）：{ex.Message}");
            }
        }
#endif

        [Serializable]
        private sealed class DeviceConfigPayload
        {
            public SerialPortSettings settings;
            public FrameConfig frameConfig;
            public List<SerialEventRule> eventRules;
            public SerialPortNameMode? nameMode;
            public string namePattern;

            public DeviceConfigPayload() { }

            public DeviceConfigPayload(SerialPortSettings settings, FrameConfig frameConfig,
                List<SerialEventRule> rules, SerialPortNameMode mode, string pattern)
            {
                this.settings = settings;
                this.frameConfig = frameConfig;
                eventRules = rules != null ? new List<SerialEventRule>(rules) : new List<SerialEventRule>();
                nameMode = mode;
                namePattern = pattern;
            }
        }
    }
}
