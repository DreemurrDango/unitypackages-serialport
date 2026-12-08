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
    /// 所有回调都在主线程触发，可以直接改 UI / 调 Unity API。
    /// 载荷一律按十六进制处理：本模块只解决「串口通不通」和「这一帧是不是某个事件」，
    /// 文本协议（AT 指令之类）请在上面再包一层。
    /// </summary>
    [AddComponentMenu("DreemurrStudio/串口设备 (Serial Port Device)")]
    public class SerialPortDevice : MonoBehaviour
    {
        private const string DefaultConfigFolder = "Configs/ComConfigs";
        private const string DefaultPortPattern = "COM[2-9]";
        private const string FallbackConfigName = "SerialPortDevice";

        [Tooltip("串口参数：端口名、波特率、数据位、校验位、停止位。端口名填 COM7 这样的名字。")]
        [SerializeField] private SerialPortSettings settings = new SerialPortSettings();

        [Tooltip("固定：始终使用上面填的端口名。\n自动：从本机可用串口里按下面的规则挑一个（默认 COM2~COM9），适合把配置拷到另一台机器、串口号变化的情况。")]
        [SerializeField] private SerialPortNameMode nameMode = SerialPortNameMode.Fixed;

        [Tooltip("端口名自动模式的匹配规则，.NET 正则、忽略大小写。\n默认 COM[2-9] 匹配 COM2~COM9；要匹配到 COM10 及以上可以写 COM\\d+。")]
        [SerializeField] private string namePattern = DefaultPortPattern;

        [Tooltip("怎么把字节流切成帧：原始（读到什么就是什么）/ 分隔符 / 固定长度 / 包头+长度字段。\n高频量表设备选「包头+长度字段」，事件型设备（A0、FF）选原始即可。")]
        [SerializeField] private FrameConfig frameConfig = new FrameConfig();

        [Tooltip("勾选后，OnEnable 时先读取 StreamingAssets/Configs/ComConfigs 下的配置文件；文件存在时以文件里的参数为准。\n换机器、串口号变了，只要改 JSON 即可，不必重新打包。")]
        [SerializeField] private bool loadConfigOnEnable = true;

        [Tooltip("配置文件名（不含路径与 .json 扩展名）。\n留空 = 用本 GameObject 的名字，跟着物体改名走，换端口号不会读错配置。\n填了就固定用这个名字。")]
        [SerializeField] private string configFileName = "";

        [Tooltip("OnEnable 时自动打开串口。")]
        [SerializeField] private bool autoOpen = true;

        [Tooltip("每帧最多从队列里取走多少帧。高频量表设备（每秒 100 帧以上）可以适当调大。")]
        [SerializeField] private int maxFramesPerUpdate = 512;

        [Tooltip("帧队列上限。主线程卡顿时溢出的最旧帧会被丢弃，并计入统计的「溢出」。")]
        [SerializeField] private int queueCapacity = 4096;

        [Tooltip("事件表：先按「开始位 + 长度」从帧里截出事件码窗口，再和每条事件的十六进制码比对。\n按钮类设备发 A0、A1：开始位 0、长度 1。读卡器把标记放在数据中间：开始位填那个字节的位置。")]
        [SerializeField] private SerialEventTable eventTable = new SerialEventTable();

        [Tooltip("打开/关闭串口时打一条 Log。")]
        [SerializeField] private bool logConnection = true;

        [Tooltip("每收到一帧打一条 Log。高频设备打开会刷屏，只在调试时勾选。")]
        [SerializeField] private bool logFrames = false;

        [Tooltip("命中事件时打一条 Log。")]
        [SerializeField] private bool logEvents = false;

        [Tooltip("读写异常、打开失败时打 LogError。建议保持勾选，否则串口打不开时只能看到「没有数据」。")]
        [SerializeField] private bool logErrors = true;

        [Tooltip("（十六进制帧内容）每收到一帧都会触发，不管有没有命中事件。\n灯控这类整帧交给下游自己解析的协议靠它。")]
        [SerializeField] private UnityEvent<string> onFrame = new UnityEvent<string>();

        [Tooltip("（事件名, 十六进制帧内容）命中事件表时触发。事件名来自事件表里的规则。")]
        [SerializeField] private UnityEvent<string, string> onEvent = new UnityEvent<string, string>();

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

        public SerialEventTable EventTable => eventTable;

        public SerialPortNameMode NameMode => nameMode;

        public string NamePattern => namePattern;

        /// <summary>配置文件名（不含扩展名）；留空表示跟随 GameObject 名字。</summary>
        public string ConfigFileName => configFileName;

        /// <summary>配置文件完整路径（StreamingAssets 下）。</summary>
        public string ConfigPath => ResolveConfigPath(null);

        // 运行期可改的日志开关（演示场景里的筛选按钮用）。
        public bool LogConnection { get => logConnection; set => logConnection = value; }
        public bool LogFrames { get => logFrames; set => logFrames = value; }
        public bool LogEvents { get => logEvents; set => logEvents = value; }
        public bool LogErrors { get => logErrors; set => logErrors = value; }

        /// <summary>收到任意一帧（在 Update 中触发，主线程）。</summary>
        public event Action<SerialFrame> FrameReceived;

        /// <summary>命中事件（事件名, 帧）。</summary>
        public event Action<string, SerialFrame> EventFired;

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

        private void Update() => Pump();

        /// <summary>
        /// 立刻把队列里的帧取出来派发，不等下一帧的 Update。
        /// 返回本次派发的帧数。
        ///
        /// 模拟接收需要它：往链路里灌字节之后帧还在队列里排队，
        /// 不主动泵一次就拿不到回调，界面上会看起来「什么都没发生」。
        /// 真实读取走的是同一条路，只是由 Update 定期泵。
        /// </summary>
        public int Pump()
        {
            if (_link == null) return 0;

            // 一次取一批（高频场景比逐帧取便宜），再逐帧做事件匹配与派发。
            var count = _link.Drain(_dispatchBuffer, maxFramesPerUpdate);
            if (count <= 0) return 0;

            for (var i = 0; i < _dispatchBuffer.Count; i++) Dispatch(_dispatchBuffer[i]);
            return count;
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
                // 字符类只能列单字符，写 COM[6-20] 会被当成 6/2/0 三个字符并报区间反了，
                // 顺手把正确写法提示出来，省得使用者去翻正则手册。
                error = "端口名匹配规则无效：" + ex.Message
                        + "。正则的方括号只匹配单个字符，表示数值区间要写成 COM([6-9]|1[0-9]|20) 这种形式";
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

        /// <summary>改完串口参数后重建链路（会关闭再打开，用于运行期换端口/波特率）。</summary>
        public bool Reopen()
        {
            Close();
            Rebuild();
            return Open();
        }

        /// <summary>改完参数后重建链路（不自动打开）。</summary>
        public void Rebuild()
        {
            _link?.Dispose();
            _link = new SerialLink(settings, frameConfig);
            _link.QueueCapacity = queueCapacity;
            _link.Faulted += OnFault;
        }

        /// <summary>
        /// 把当前 FrameConfig 应用到链路：已经打开时不关串口，只换拆包器。
        /// 运行期改拆包/校验参数后调用它，下一条数据即按新规则处理。
        /// </summary>
        public void ApplyFrameConfig()
        {
            if (_link == null)
            {
                Rebuild();
                return;
            }

            _link.QueueCapacity = queueCapacity;
            _link.Reconfigure(frameConfig);
            if (logConnection) Debug.Log("[SerialPort] 拆包配置已更新");
        }

        /// <summary>把队列上限等运行参数应用到已打开的链路。</summary>
        public void ApplyRuntimeLimits()
        {
            if (_link == null) return;
            _link.QueueCapacity = queueCapacity;
        }

        public void SendHex(string hex) => _link?.SendHex(hex);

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

        /// <summary>丢弃拆包缓存里尚未凑成整帧的字节。</summary>
        public void DiscardPendingInput() => _link?.DiscardPending();

        /// <summary>
        /// 模拟接收一段十六进制数据：字节走和真实串口完全相同的路径
        /// （拆包 → 校验 → 帧队列 → 事件派发），只是不经过端口。
        /// 不合拆包规则的数据会被丢弃并计入统计，行为和真机一致。
        /// </summary>
        public bool InjectHex(string hex, out string error)
        {
            if (!SerialConvert.TryHexToBytes(hex, out var data, out error)) return false;

            if (data.Length == 0)
            {
                error = "十六进制内容为空";
                return false;
            }

            InjectBytes(data);
            return true;
        }

        /// <summary>模拟接收一段字节（同上）。</summary>
        public void InjectBytes(byte[] data)
        {
            EnsureLink();
            _link.Inject(data);
        }

        /// <summary>
        /// 模拟接收：先按当前拆包配置给载荷补上校验码，再走 Inject 的同一条路径。
        /// 勾选「追加对应校验码」时用它，模拟出来的字节和真实设备发出来的完全一致。
        /// </summary>
        public bool InjectHexWithChecksum(string hex, out string error)
        {
            if (frameConfig.checksum == ChecksumKind.None)
            {
                error = "当前拆包配置没有选校验码，无法追加";
                return false;
            }

            if (!SerialConvert.TryHexToBytes(hex, out var payload, out error)) return false;
            if (payload.Length == 0)
            {
                error = "十六进制内容为空";
                return false;
            }

            EnsureLink();
            _link.InjectWithChecksum(payload, frameConfig.checksum, frameConfig.checksumLittleEndian);
            return true;
        }

        /// <summary>
        /// 把拆包缓存里的残留当成最后一帧交出去，模拟「设备发完就停、触发自动断帧」。
        /// 返回这次吐出的帧数。
        /// </summary>
        public int FlushPendingInput()
        {
            EnsureLink();
            return _link.FlushPending();
        }

        private void EnsureLink()
        {
            if (_link == null) Rebuild();
        }

        /// <summary>把当前参数存成 JSON（默认落在 StreamingAssets/Configs/ComConfigs）。</summary>
        public void SaveConfig(string fileName = null)
        {
            var path = ResolveConfigPath(fileName);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var payload = new DeviceConfigPayload(settings.Clone(), frameConfig.Clone(), eventTable, nameMode, namePattern);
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
            if (payload.eventTable != null)
            {
                eventTable = new SerialEventTable();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(payload.eventTable), eventTable);
            }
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

        /// <summary>切换端口名解析方式（演示场景在运行期调用）。</summary>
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
            var hex = frame.ToHex();
            if (logFrames) Debug.Log($"[SerialPort] 收 {frame.Length}B {hex}");

            FrameReceived?.Invoke(frame);

            SerialEventRule matched = null;
            if (eventTable != null && eventTable.TryMatch(frame.Data, 0, frame.Length, out var rule)) matched = rule;

            if (matched != null)
            {
                if (logEvents) Debug.Log($"[SerialPort] 事件 {matched.name} <- {hex}");
                EventFired?.Invoke(matched.name, frame);
                onEvent?.Invoke(matched.name, hex);
            }

            onFrame?.Invoke(hex);
        }

        private void OnValidate()
        {
            maxFramesPerUpdate = Mathf.Clamp(maxFramesPerUpdate, 1, 65536);
            queueCapacity = Mathf.Clamp(queueCapacity, 1, 1 << 20);
            if (settings == null) settings = new SerialPortSettings();
            if (frameConfig == null) frameConfig = new FrameConfig();
            if (eventTable == null) eventTable = new SerialEventTable();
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
            public SerialEventTable eventTable;
            public SerialPortNameMode? nameMode;
            public string namePattern;

            public DeviceConfigPayload() { }

            public DeviceConfigPayload(SerialPortSettings settings, FrameConfig frameConfig,
                SerialEventTable table, SerialPortNameMode mode, string pattern)
            {
                this.settings = settings;
                this.frameConfig = frameConfig;
                eventTable = table;
                nameMode = mode;
                namePattern = pattern;
            }
        }
    }
}
