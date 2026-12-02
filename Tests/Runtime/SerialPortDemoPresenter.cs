using System;
using System.Collections.Generic;
using System.Text;
using DreemurrStudio.SerialPortSystem.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreemurrStudio.SerialPortSystem.DEMO
{
    /// <summary>
    /// 串口演示场景的界面驱动，模仿串口调试助手的布局：
    /// 左边选端口与参数、开关串口；中间是接收区（十六进制 / 文本、自动断帧、时间戳、可滚动）；右边是发送区。
    /// 事件调试区把合成帧直接喂给 SerialPortDevice 的规则匹配，不需要真实硬件就能验证事件。
    /// 场景由 Tests/Editor/SerialPortDemoSceneBuilder.cs 生成。
    /// </summary>
    public class SerialPortDemoPresenter : MonoBehaviour
    {
        /// <summary>接收区最多保留的行数，超出后销毁最旧的一行，避免长时间运行把内存吃掉。</summary>
        private const int MaxLogLines = 300;
        private const int MaxEventLines = 6;

        [Header("设备")]
        [Tooltip("真正连接目标硬件的串口设备。")]
        public SerialPortDevice device;

        [Tooltip("模拟远端设备：占用另一个串口（默认 COM8），收到数据后自动回包。")]
        public RemoteDeviceSimulator simulator;

        [Header("端口参数")]
        public TMP_Dropdown portDropdown;
        public TMP_Dropdown baudDropdown;
        public TMP_Dropdown dataBitsDropdown;
        public TMP_Dropdown parityDropdown;
        public TMP_Dropdown stopBitsDropdown;
        public Toggle autoNameToggle;
        public TMP_InputField namePatternInput;

        [Header("状态与统计")]
        public TMP_Text statusText;
        public TMP_Text configText;
        public TMP_Text statsText;
        public TMP_Text simText;
        public TMP_Text hintText;

        [Header("接收区")]
        [Tooltip("接收区里的单行模板，运行时按行克隆；模板本身在场景里是隐藏的。")]
        public TMP_Text logLineTemplate;
        [Tooltip("滚动视窗的内容节点，新的日志行会挂到这里。")]
        public RectTransform logContent;
        public ScrollRect logScroll;
        public TMP_Text receiveCounterText;
        public Toggle hexViewToggle;
        public Toggle timestampToggle;
        public TMP_InputField breakInput;

        [Header("事件调试")]
        public Button eventShortButton;
        public Button eventDirectionButton;
        public Button eventJoystickButton;
        public TMP_Text eventLogText;

        [Header("发送区")]
        public TMP_InputField sendInput;
        public TMP_Dropdown sendChecksumDropdown;
        public Toggle sendHexToggle;
        public Toggle autoSendToggle;
        public TMP_InputField autoSendIntervalInput;
        public TMP_Text sendPreviewText;

        [Header("按钮")]
        public Button openButton;
        public Button sendButton;
        public Button clearButton;
        public Button resetCountersButton;

        private static readonly Color ReceivedColor = new Color(0.30f, 0.88f, 0.76f);
        private static readonly Color SentColor = new Color(0.45f, 0.72f, 1f);
        private static readonly Color WarnColor = new Color(1f, 0.71f, 0.28f);
        private static readonly Color ErrorColor = new Color(1f, 0.45f, 0.45f);

        private readonly List<TMP_Text> _lines = new List<TMP_Text>();
        private readonly List<string> _eventLines = new List<string>();
        private float _nextRefresh;
        private float _nextAutoSend;
        private bool _scrollPending;
        private int _sentCount;
        private int _receivedCount;
        private long _sentBytes;
        private long _receivedBytes;

        /// <summary>模拟远端设备，Inspector 里可空。</summary>
        public RemoteDeviceSimulator Simulator => simulator;

        private void Awake()
        {
            if (openButton != null) openButton.onClick.AddListener(TogglePort);
            if (sendButton != null) sendButton.onClick.AddListener(SendOnce);
            if (clearButton != null) clearButton.onClick.AddListener(ClearLog);
            if (resetCountersButton != null) resetCountersButton.onClick.AddListener(ResetCounters);

            if (eventShortButton != null) eventShortButton.onClick.AddListener(() => InjectEvent("A0"));
            if (eventDirectionButton != null) eventDirectionButton.onClick.AddListener(() => InjectEvent("01 02 00 03 AA FF"));
            if (eventJoystickButton != null) eventJoystickButton.onClick.AddListener(() => InjectEvent("01 04 00 03 00 05 AA FF"));

            if (sendInput != null) sendInput.onSubmit.AddListener(_ => SendOnce());
            if (portDropdown != null) portDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (autoNameToggle != null) autoNameToggle.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (breakInput != null) breakInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
        }

        private void OnEnable()
        {
            if (device != null)
            {
                device.FrameReceived += OnFrame;
                device.EventFired += OnEvent;
            }
        }

        private void OnDisable()
        {
            if (device != null)
            {
                device.FrameReceived -= OnFrame;
                device.EventFired -= OnEvent;
            }
        }

        private void Start()
        {
            RefreshPortChoices();
            SyncControlsFromSettings();
            Refresh(true);
        }

        private void LateUpdate()
        {
            if (!_scrollPending || logScroll == null) return;
            _scrollPending = false;
            // 先把布局算完再滚，否则新行还没占到高度，滚到底会差一行。
            Canvas.ForceUpdateCanvases();
            // 用户往上翻着看历史时不要把他拽回底部。
            logScroll.verticalNormalizedPosition = 0f;
        }

        /// <summary>视窗是否已经滚到底部（用户默认停在底部，新行才自动跟随）。</summary>
        private bool IsLogAtBottom()
        {
            return logScroll == null || logScroll.verticalNormalizedPosition <= 0.02f;
        }

        /// <summary>把设备上的参数回填到界面控件，避免界面显示与真实配置不一致。</summary>
        private void SyncControlsFromSettings()
        {
            if (device == null) return;
            var settings = device.Settings;

            if (baudDropdown != null)
            {
                var idx = baudDropdown.options.FindIndex(o => o.text == settings.baudRate.ToString());
                if (idx >= 0) baudDropdown.SetValueWithoutNotify(idx);
            }
            if (dataBitsDropdown != null)
            {
                var idx = dataBitsDropdown.options.FindIndex(o => o.text == settings.dataBits.ToString());
                if (idx >= 0) dataBitsDropdown.SetValueWithoutNotify(idx);
            }
            if (parityDropdown != null) parityDropdown.SetValueWithoutNotify((int)settings.parity);
            if (stopBitsDropdown != null) stopBitsDropdown.SetValueWithoutNotify((int)settings.stopBits);
            if (breakInput != null) breakInput.SetTextWithoutNotify(device.FrameConfig.idleFlushMs.ToString());
            if (autoNameToggle != null) autoNameToggle.SetIsOnWithoutNotify(device.NameMode == SerialPortNameMode.AutoByPattern);
            if (namePatternInput != null && !string.IsNullOrEmpty(device.NamePattern)) namePatternInput.SetTextWithoutNotify(device.NamePattern);
            if (sendChecksumDropdown != null) sendChecksumDropdown.SetValueWithoutNotify((int)device.FrameConfig.checksum);
        }

        private void Update()
        {
            if (autoSendToggle != null && autoSendToggle.isOn && Time.unscaledTime >= _nextAutoSend)
            {
                var interval = Mathf.Max(0.05f, ParseFloat(autoSendIntervalInput, 1f));
                _nextAutoSend = Time.unscaledTime + interval;
                SendOnce();
            }

            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.1f;
            Refresh(false);
        }

        // ------------------------------------------------------------ 端口

        public void RefreshPortChoices()
        {
            if (portDropdown == null) return;

            var ports = SerialPortRegistry.GetPortNames();
            var options = new List<string>(ports);
            if (options.Count == 0) options.Add("（未枚举到串口）");

            var current = device != null ? device.Settings.portName : string.Empty;
            portDropdown.ClearOptions();
            portDropdown.AddOptions(options);

            var index = options.IndexOf(current);
            portDropdown.SetValueWithoutNotify(index >= 0 ? index : 0);
        }

        private void ApplyPortSettings()
        {
            if (device == null) return;

            var settings = device.Settings;

            if (autoNameToggle != null && autoNameToggle.isOn)
            {
                device.SetPortNameMode(SerialPortNameMode.AutoByPattern,
                    namePatternInput != null && !string.IsNullOrEmpty(namePatternInput.text)
                        ? namePatternInput.text
                        : "COM[2-9]");
            }
            else
            {
                if (portDropdown != null && portDropdown.options.Count > 0)
                {
                    var picked = portDropdown.options[portDropdown.value].text;
                    if (!picked.StartsWith("（", StringComparison.Ordinal)) settings.portName = picked;
                }
                device.SetPortNameMode(SerialPortNameMode.Fixed, null);
            }

            if (baudDropdown != null) settings.baudRate = ParseInt(baudDropdown, 9600);
            if (dataBitsDropdown != null) settings.dataBits = ParseInt(dataBitsDropdown, 8);
            if (parityDropdown != null) settings.parity = (SerialParity)Mathf.Clamp(parityDropdown.value, 0, 4);
            if (stopBitsDropdown != null) settings.stopBits = (SerialStopBits)Mathf.Clamp(stopBitsDropdown.value, 0, 2);
        }

        /// <summary>把界面上「自动断帧」的毫秒数写回拆包配置，0 表示关闭。</summary>
        private void ApplyFrameSettings()
        {
            if (device == null) return;
            var ms = Mathf.Clamp(ParseInt(breakInput, 6000), 0, 600000);
            if (device.FrameConfig.idleFlushMs == ms) return;
            device.FrameConfig.idleFlushMs = ms;
            device.Rebuild();
        }

        // ------------------------------------------------------------ 收发

        private void TogglePort()
        {
            if (device == null) return;

            ApplyFrameSettings();

            if (device.IsOpen)
            {
                device.Close();
                AddLine("关闭 " + device.Settings.portName, WarnColor);
            }
            else
            {
                ApplyPortSettings();
                device.Rebuild();
                if (device.Open())
                {
                    AddLine("打开 " + device.Settings.FormatDescription(), ReceivedColor);
                }
                else
                {
                    AddLine("打开 " + device.Settings.portName + " 失败：" +
                            (device.Link != null ? device.Link.LastError : "未知错误"), ErrorColor);
                }
            }

            Refresh(true);
        }

        private void SendOnce()
        {
            if (device == null)
            {
                AddLine("没有绑定串口设备", ErrorColor);
                return;
            }

            if (!device.IsOpen)
            {
                AddLine("串口未打开，点左侧「打开串口」后再发", WarnColor);
                return;
            }

            byte[] payload;
            var hexMode = sendHexToggle == null || sendHexToggle.isOn;
            try
            {
                payload = BuildPayload(out var error);
                if (error != null)
                {
                    AddLine(error, ErrorColor);
                    return;
                }
            }
            catch (FormatException ex)
            {
                AddLine(ex.Message, ErrorColor);
                return;
            }

            var kind = sendChecksumDropdown != null
                ? (ChecksumKind)Mathf.Clamp(sendChecksumDropdown.value, 0, 4)
                : ChecksumKind.None;

            try
            {
                device.SendWithChecksum(payload, kind);
            }
            catch (Exception ex)
            {
                AddLine("发送失败：" + ex.Message, ErrorColor);
                return;
            }

            var full = Checksums.Append(payload, kind, device.FrameConfig.checksumLittleEndian);
            _sentCount++;
            _sentBytes += full.Length;

            var body = hexMode
                ? SerialConvert.BytesToHex(full)
                : Encoding.UTF8.GetString(full).Replace("\r", "\\r").Replace("\n", "\\n");
            AddLine(FormatLine(false, full.Length, hexMode ? "HEX" : "UTF-8", body), SentColor);
        }

        private byte[] BuildPayload(out string error)
        {
            error = null;
            var text = sendInput != null ? sendInput.text : string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                error = "发送内容为空";
                return Array.Empty<byte>();
            }

            var hex = sendHexToggle == null || sendHexToggle.isOn;
            if (hex)
            {
                if (!SerialConvert.TryHexToBytes(text, out var bytes, out var hexError))
                {
                    error = "十六进制格式有误：" + hexError;
                    return Array.Empty<byte>();
                }
                return bytes;
            }

            return Encoding.UTF8.GetBytes(text);
        }

        private void OnFrame(SerialFrame frame)
        {
            _receivedCount++;
            _receivedBytes += frame.Length;

            var hexMode = hexViewToggle == null || hexViewToggle.isOn;
            var body = hexMode
                ? SerialConvert.BytesToHex(frame.Data)
                : Encoding.UTF8.GetString(frame.Data).Replace("\r", "\\r").Replace("\n", "\\n");

            AddLine(FormatLine(true, frame.Length, hexMode ? "HEX" : "UTF-8", body), ReceivedColor);
        }

        /// <summary>统一日志格式：[时间戳] 收到/发送 12B HEX数据:A0 FF …</summary>
        private string FormatLine(bool received, int length, string kind, string body)
        {
            var builder = new StringBuilder();
            if (timestampToggle != null && timestampToggle.isOn)
            {
                builder.Append('[').Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("] ");
            }
            builder.Append(received ? "收到 " : "发送 ");
            builder.Append(length).Append("B ");
            builder.Append(kind).Append("数据:");
            builder.Append(body);
            return builder.ToString();
        }

        // ------------------------------------------------------------ 事件调试

        /// <summary>把一条合成帧直接喂给设备的规则匹配，不经过串口。</summary>
        private void InjectEvent(string hex)
        {
            if (device == null)
            {
                AddEventLine("没有绑定串口设备", ErrorColor);
                return;
            }

            if (!device.InjectFrameHex(hex, out var error))
            {
                AddEventLine("注入失败：" + error, ErrorColor);
                return;
            }

            AddLine("注入合成帧 " + hex, new Color(0.66f, 0.72f, 0.85f));
        }

        private void OnEvent(string name, string value, SerialFrame frame)
        {
            var text = string.IsNullOrEmpty(value) ? name : name + " = " + value;
            AddEventLine(text + "   <- " + frame.ToHex(), ReceivedColor);
        }

        private void AddEventLine(string text, Color color)
        {
            _eventLines.Add(text);
            while (_eventLines.Count > MaxEventLines) _eventLines.RemoveAt(0);
            if (eventLogText == null) return;
            eventLogText.color = color;
            eventLogText.text = string.Join("\n", _eventLines);
        }

        // ------------------------------------------------------------ 界面刷新

        private void Refresh(bool immediate)
        {
            if (device == null) return;

            var settings = device.Settings;
            var open = device.IsOpen;

            if (statusText != null)
            {
                statusText.text = open ? "● 已连接 " + settings.FormatDescription() : "○ 未连接";
                statusText.color = open ? ReceivedColor : new Color(0.55f, 0.60f, 0.68f);
            }

            if (configText != null)
            {
                var frame = device.FrameConfig;
                configText.text = "拆包 " + DescribeMode(frame) + " · 校验 " + frame.checksum +
                                  " · 断帧 " + (frame.idleFlushMs > 0 ? frame.idleFlushMs + " ms" : "关闭");
            }

            if (statsText != null)
            {
                var s = device.Statistics;
                statsText.text = "接收  " + _receivedBytes + " B / " + _receivedCount + " 帧\n" +
                                 "发送  " + _sentBytes + " B / " + _sentCount + " 次\n" +
                                 "丢弃  " + (s != null ? s.DiscardedBytes : 0) + " B · 校验失败 " +
                                 (s != null ? s.ChecksumFailures : 0) + " · 故障 " + (s != null ? s.Faults : 0);
            }

            if (receiveCounterText != null)
            {
                receiveCounterText.text = "收 " + _receivedBytes + " B  ·  发 " + _sentBytes + " B  ·  共 " + _lines.Count + " 行";
            }

            if (simText != null && simulator != null)
            {
                simText.text = simulator.IsOpen
                    ? "模拟设备 " + simulator.portName + " 在线 · 已回包 " + simulator.ReplyCount + " 次"
                    : "模拟设备 " + simulator.portName + " 未启动";
                simText.color = simulator.IsOpen ? ReceivedColor : new Color(0.55f, 0.60f, 0.68f);
            }

            if (openButton != null)
            {
                var label = openButton.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = open ? "关闭串口" : "打开串口";
            }

            if (sendPreviewText != null)
            {
                sendPreviewText.text = BuildSendPreview();
            }

            if (hintText != null)
            {
                hintText.text = open
                    ? "已连接。右侧输入 A0 01 02 03 后回车或点「发送」，模拟设备会回 A0 01 4F 4B。\n下半部分的事件调试可以直接验证规则，不需要硬件。"
                    : "1. 不确定串口号就勾选「自动匹配」；\n2. 点「打开串口」；\n3. 右侧输入要发的内容后回车。\n设备端接 COM7，模拟设备占 COM8。";
            }
        }

        private string BuildSendPreview()
        {
            try
            {
                var payload = BuildPayload(out var error);
                if (error != null) return error;
                var kind = sendChecksumDropdown != null
                    ? (ChecksumKind)Mathf.Clamp(sendChecksumDropdown.value, 0, 4)
                    : ChecksumKind.None;
                var full = Checksums.Append(payload, kind, device != null && device.FrameConfig.checksumLittleEndian);
                return "实际发出 " + full.Length + " 字节：" + SerialConvert.BytesToHex(full);
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private void ClearLog()
        {
            for (var i = 0; i < _lines.Count; i++)
            {
                if (_lines[i] != null) Destroy(_lines[i].gameObject);
            }
            _lines.Clear();
            _eventLines.Clear();
            if (eventLogText != null) eventLogText.text = string.Empty;
            Refresh(true);
        }

        private void ResetCounters()
        {
            _sentCount = 0;
            _receivedCount = 0;
            _sentBytes = 0;
            _receivedBytes = 0;
            device?.Statistics?.Reset();
            Refresh(true);
        }

        /// <summary>追加一行日志：克隆模板行、放到最下面、超出上限就销毁最旧的一行。</summary>
        private void AddLine(string text, Color color)
        {
            if (logLineTemplate == null || logContent == null) return;

            var followTail = IsLogAtBottom();
            var line = Instantiate(logLineTemplate, logContent);
            line.gameObject.SetActive(true);
            line.text = text;
            line.color = color;
            line.rectTransform.SetAsLastSibling();

            _lines.Add(line);
            while (_lines.Count > MaxLogLines)
            {
                var oldest = _lines[0];
                _lines.RemoveAt(0);
                if (oldest != null) Destroy(oldest.gameObject);
            }

            if (followTail) _scrollPending = true;
        }

        private static string DescribeMode(FrameConfig frame)
        {
            if (frame == null) return "原始";
            switch (frame.mode)
            {
                case FrameMode.Delimiter: return "分隔符";
                case FrameMode.FixedLength: return "定长 " + frame.fixedLength;
                case FrameMode.HeaderLength: return "包头+长度";
                default: return "原始";
            }
        }

        private static int ParseInt(TMP_Dropdown dropdown, int fallback)
        {
            if (dropdown == null || dropdown.options.Count == 0) return fallback;
            return int.TryParse(dropdown.options[dropdown.value].text, out var value) ? value : fallback;
        }

        private static int ParseInt(TMP_InputField field, int fallback)
        {
            if (field == null || string.IsNullOrEmpty(field.text)) return fallback;
            return int.TryParse(field.text, out var value) ? value : fallback;
        }

        private static float ParseFloat(TMP_InputField field, float fallback)
        {
            if (field == null || string.IsNullOrEmpty(field.text)) return fallback;
            return float.TryParse(field.text, out var value) ? value : fallback;
        }
    }
}
