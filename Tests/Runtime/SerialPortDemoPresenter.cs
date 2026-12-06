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
    /// 串口演示场景的界面驱动。
    ///
    /// 场景的定位是「拿真实设备来对齐协议」：左边是 SerialPortDevice 的配置面板（和检查器功能重合，
    /// 但不含配置文件路径这类固定项），中间是接收区，右边是发送区，右下角是不插硬件也能验证数据处理的模拟接收。
    /// 场景由 Tests/Editor/SerialPortDemoSceneBuilder.cs 生成。
    /// </summary>
    public class SerialPortDemoPresenter : MonoBehaviour
    {
        /// <summary>日志最多保留多少行；超出后销毁最旧的一行。</summary>
        private const int MaxLogLines = 400;

        private enum LogKind { Connection = 0, Frame = 1, Event = 2, Error = 3 }

        private readonly struct LogEntry
        {
            public readonly LogKind Kind;
            public readonly string Text;

            public LogEntry(LogKind kind, string text)
            {
                Kind = kind;
                Text = text;
            }
        }

        [Header("设备")]
        [Tooltip("真正连接目标硬件的串口设备。")]
        public SerialPortDevice device;

        // ------------------------------------------------------------ 01 配置面板

        [Header("端口")]
        public TMP_Dropdown portDropdown;
        public Button refreshPortsButton;
        public Toggle autoNameToggle;
        public TMP_InputField namePatternInput;
        public TMP_Dropdown baudDropdown;
        public TMP_Dropdown dataBitsDropdown;
        public TMP_Dropdown parityDropdown;
        public TMP_Dropdown stopBitsDropdown;
        public Button openButton;
        public TMP_Text statusText;
        public TMP_Text configPathText;

        [Header("拆包")]
        public TMP_Dropdown frameModeDropdown;
        public TMP_InputField delimiterInput;
        public TMP_InputField headerInput;
        public TMP_InputField fixedLengthInput;
        public TMP_Dropdown checksumDropdown;
        public TMP_InputField idleFlushInput;

        [Header("拆包行容器（按模式显示/隐藏）")]
        public RectTransform delimiterRow;
        public RectTransform headerRow;
        public RectTransform fixedLengthRow;

        [Header("事件表")]
        public TMP_InputField eventStartInput;
        public TMP_InputField eventLengthInput;
        public TMP_Text eventRulesText;

        [Header("配置存取")]
        public Button saveConfigButton;
        public Button loadConfigButton;

        // ------------------------------------------------------------ 02 接收区

        [Header("接收区")]
        public TMP_Text logLineTemplate;
        public RectTransform logContent;
        public ScrollRect logScroll;
        public TMP_Text counterText;
        public TMP_Text discardText;
        public Button clearButton;
        public Button resetCountersButton;

        [Header("日志筛选")]
        public Toggle filterConnection;
        public Toggle filterFrames;
        public Toggle filterEvents;
        public Toggle filterErrors;

        // ------------------------------------------------------------ 03 发送区

        [Header("发送区")]
        public TMP_InputField sendInput;
        public TMP_Dropdown sendChecksumDropdown;
        public Button sendButton;
        public TMP_Text sendPreviewText;
        public Toggle autoSendToggle;
        public TMP_InputField autoSendIntervalInput;

        // ------------------------------------------------------------ 04 模拟接收

        [Header("模拟接收")]
        public TMP_InputField simulateInput;
        public Button simulateButton;
        public TMP_Text simulateHintText;
        public Button regenerateSamplesButton;
        public TMP_Text[] sampleTexts = new TMP_Text[3];
        public Button[] sampleCopyButtons = new Button[3];
        public Button[] sampleRegenButtons = new Button[3];

        private readonly List<LogEntry> _entries = new List<LogEntry>(MaxLogLines);
        private readonly List<TMP_Text> _lines = new List<TMP_Text>();
        private readonly FrameSample[] _samples = new FrameSample[3];

        private bool _suppressCallbacks;
        private bool _simulateEdited;
        private bool _followTail = true;
        private float _nextRefresh;
        private float _nextAutoSend;
        private int _sentCount;
        private long _sentBytes;
        private string _lastSentHex = string.Empty;

        public SerialPortDevice Device => device;

        // ------------------------------------------------------------ 生命周期

        private void Awake()
        {
            BuildDropdownChoices();

            if (openButton != null) openButton.onClick.AddListener(ToggleOpen);
            if (refreshPortsButton != null) refreshPortsButton.onClick.AddListener(RefreshPortChoices);
            if (saveConfigButton != null) saveConfigButton.onClick.AddListener(SaveConfig);
            if (loadConfigButton != null) loadConfigButton.onClick.AddListener(LoadConfig);
            if (sendButton != null) sendButton.onClick.AddListener(SendOnce);
            if (clearButton != null) clearButton.onClick.AddListener(ClearLog);
            if (resetCountersButton != null) resetCountersButton.onClick.AddListener(ResetCounters);
            if (simulateButton != null) simulateButton.onClick.AddListener(SimulateOnce);
            if (simulateInput != null) simulateInput.onValueChanged.AddListener(_ => _simulateEdited = true);
            if (regenerateSamplesButton != null) regenerateSamplesButton.onClick.AddListener(GenerateSamples);

            BindPortControls();
            BindFrameControls();

            for (var i = 0; i < sampleCopyButtons.Length; i++)
            {
                var index = i;
                if (sampleCopyButtons[i] != null) sampleCopyButtons[i].onClick.AddListener(() => CopySample(index));
                if (sampleRegenButtons[i] != null) sampleRegenButtons[i].onClick.AddListener(() => RegenerateSample(index));
            }

            if (filterConnection != null) filterConnection.onValueChanged.AddListener(_ => RepaintLog());
            if (filterFrames != null) filterFrames.onValueChanged.AddListener(_ => RepaintLog());
            if (filterEvents != null) filterEvents.onValueChanged.AddListener(_ => RepaintLog());
            if (filterErrors != null) filterErrors.onValueChanged.AddListener(_ => RepaintLog());
        }

        private void OnEnable()
        {
            if (device != null)
            {
                device.FrameReceived += OnFrame;
                device.EventFired += OnEvent;
            }

            SyncControlsFromDevice();
            GenerateSamples();
        }

        private void OnDisable()
        {
            if (device == null) return;
            device.FrameReceived -= OnFrame;
            device.EventFired -= OnEvent;
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextAutoSend) AutoSendTick();
            if (Time.unscaledTime < _nextRefresh) return;

            _nextRefresh = Time.unscaledTime + 0.2f;
            RefreshStatus();
        }

        // ------------------------------------------------------------ 控件初始化

        private void BuildDropdownChoices()
        {
            SetChoices(baudDropdown, new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800" });
            SetChoices(dataBitsDropdown, new[] { "5", "6", "7", "8" });
            SetChoices(parityDropdown, new[] { "无 (None)", "奇 (Odd)", "偶 (Even)", "标记 (Mark)", "空格 (Space)" });
            SetChoices(stopBitsDropdown, new[] { "1", "1.5", "2" });
            SetChoices(frameModeDropdown, new[] { "原始", "分隔符", "固定长度", "包头 + 长度" });
            SetChoices(checksumDropdown, new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
            SetChoices(sendChecksumDropdown, new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
        }

        private static void SetChoices(TMP_Dropdown dropdown, string[] options)
        {
            if (dropdown == null) return;
            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string>(options));
        }

        private void BindPortControls()
        {
            if (baudDropdown != null) baudDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (dataBitsDropdown != null) dataBitsDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (parityDropdown != null) parityDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (stopBitsDropdown != null) stopBitsDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (portDropdown != null) portDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (autoNameToggle != null) autoNameToggle.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (namePatternInput != null) namePatternInput.onEndEdit.AddListener(_ => ApplyPortSettings());
        }

        private void BindFrameControls()
        {
            if (frameModeDropdown != null) frameModeDropdown.onValueChanged.AddListener(_ => ApplyFrameSettings());
            if (checksumDropdown != null) checksumDropdown.onValueChanged.AddListener(_ => ApplyFrameSettings());
            if (delimiterInput != null) delimiterInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerInput != null) headerInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (fixedLengthInput != null) fixedLengthInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (idleFlushInput != null) idleFlushInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (eventStartInput != null) eventStartInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (eventLengthInput != null) eventLengthInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
        }

        // ------------------------------------------------------------ 配置同步

        private void SyncControlsFromDevice()
        {
            if (device == null) return;

            _suppressCallbacks = true;
            try
            {
                var settings = device.Settings;
                RefreshPortChoices();
                if (portDropdown != null) portDropdown.SetValueWithoutNotify(IndexOf(portDropdown.options, settings.portName));
                if (baudDropdown != null) baudDropdown.SetValueWithoutNotify(IndexOf(baudDropdown.options, settings.baudRate.ToString()));
                if (dataBitsDropdown != null) dataBitsDropdown.SetValueWithoutNotify(Mathf.Clamp(settings.dataBits - 5, 0, 3));
                if (parityDropdown != null) parityDropdown.SetValueWithoutNotify((int)settings.parity);
                if (stopBitsDropdown != null) stopBitsDropdown.SetValueWithoutNotify((int)settings.stopBits);
                if (autoNameToggle != null) autoNameToggle.SetIsOnWithoutNotify(device.NameMode == SerialPortNameMode.AutoByPattern);
                if (namePatternInput != null) namePatternInput.SetTextWithoutNotify(device.NamePattern ?? string.Empty);

                var frame = device.FrameConfig;
                if (frameModeDropdown != null) frameModeDropdown.SetValueWithoutNotify((int)frame.mode);
                if (delimiterInput != null) delimiterInput.SetTextWithoutNotify(SerialConvert.BytesToHex(frame.delimiter, 0, frame.delimiter != null ? frame.delimiter.Length : 0));
                if (headerInput != null) headerInput.SetTextWithoutNotify(SerialConvert.BytesToHex(frame.header, 0, frame.header != null ? frame.header.Length : 0));
                if (fixedLengthInput != null) fixedLengthInput.SetTextWithoutNotify(frame.fixedLength.ToString());
                if (checksumDropdown != null) checksumDropdown.SetValueWithoutNotify((int)frame.checksum);
                if (idleFlushInput != null) idleFlushInput.SetTextWithoutNotify(frame.idleFlushMs.ToString());

                var table = device.EventTable;
                if (eventStartInput != null) eventStartInput.SetTextWithoutNotify(table.startIndex.ToString());
                if (eventLengthInput != null) eventLengthInput.SetTextWithoutNotify(table.codeLength.ToString());
                RefreshEventRulesText();
                UpdateFrameFieldVisibility();
            }
            finally
            {
                _suppressCallbacks = false;
            }

            RefreshStatus();
        }

        private void RefreshEventRulesText()
        {
            if (eventRulesText == null) return;
            if (device == null || device.EventTable == null)
            {
                eventRulesText.text = "（未配置事件表）";
                return;
            }

            var table = device.EventTable;
            var builder = new StringBuilder();
            builder.Append("窗口 ").Append(table.startIndex >= 0 ? "第 " + table.startIndex + " 位" : "倒数第 " + -table.startIndex + " 位")
                .Append(" · ").Append(table.codeLength).Append(" 字节\n");
            if (table.rules == null || table.rules.Count == 0)
            {
                builder.Append("还没有事件。在 SerialPortDevice 的检查器里添加。");
            }
            else
            {
                for (var i = 0; i < table.rules.Count; i++)
                {
                    var rule = table.rules[i];
                    if (rule == null) continue;
                    builder.Append(rule.name).Append("  <-  ").Append(rule.NormalizedCode).Append('\n');
                }
            }
            eventRulesText.text = builder.ToString().TrimEnd('\n');
        }

        private void RefreshStatus()
        {
            if (device == null) return;

            var open = device.IsOpen;
            var settings = device.Settings;

            if (statusText != null)
            {
                statusText.text = open
                    ? "已连接 " + settings.FormatDescription()
                    : "未连接 · " + settings.portName;
                statusText.color = open ? new Color(0.30f, 0.88f, 0.76f) : new Color(0.60f, 0.65f, 0.73f);
            }

            if (openButton != null)
            {
                var label = openButton.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = open ? "关闭串口" : "打开串口";
                var image = openButton.targetGraphic as Image;
                if (image != null) image.color = open ? new Color(0.98f, 0.66f, 0.36f) : new Color(0.30f, 0.88f, 0.76f);
            }

            if (configPathText != null) configPathText.text = device.ConfigPath;

            // 串口打开时端口参数不可调：改了也不会生效，反而让人误以为生效了。
            SetPortControlsInteractable(!open);

            var stats = device.Statistics;
            if (counterText != null)
            {
                counterText.text = stats == null
                    ? "收 0 B · 发 0 B"
                    : "收 " + stats.BytesReceived + " B / " + stats.FramesReceived + " 帧   ·   发 " + stats.BytesSent + " B / " + _sentCount + " 次";
            }

            if (discardText != null)
            {
                discardText.text = stats == null
                    ? "丢弃 0 B"
                    : "丢弃 " + stats.DiscardedBytes + " B · 溢出 " + stats.DroppedFrames + " 帧 · 校验失败 " + stats.ChecksumFailures + " · 故障 " + stats.Faults;
            }

            if (filterConnection != null) filterConnection.transform.parent.gameObject.SetActive(true);
        }

        private void SetPortControlsInteractable(bool interactable)
        {
            if (portDropdown != null) portDropdown.interactable = interactable;
            if (baudDropdown != null) baudDropdown.interactable = interactable;
            if (dataBitsDropdown != null) dataBitsDropdown.interactable = interactable;
            if (parityDropdown != null) parityDropdown.interactable = interactable;
            if (stopBitsDropdown != null) stopBitsDropdown.interactable = interactable;
            if (autoNameToggle != null) autoNameToggle.interactable = interactable;
            if (namePatternInput != null) namePatternInput.interactable = interactable;
        }

        // ------------------------------------------------------------ 配置应用

        private void RefreshPortChoices()
        {
            if (portDropdown == null) return;
            var ports = SerialPortRegistry.GetPortNames();
            var options = new List<string>(ports.Length + 2) { "（自动匹配）" };
            options.AddRange(ports);
            options.Add("（手动输入）");

            _suppressCallbacks = true;
            portDropdown.ClearOptions();
            portDropdown.AddOptions(options);
            _suppressCallbacks = false;
        }

        private void ApplyPortSettings()
        {
            if (_suppressCallbacks || device == null) return;
            if (device.IsOpen)
            {
                Push(LogKind.Error, "串口已打开，端口参数不可修改；先关闭再调。");
                SyncControlsFromDevice();
                return;
            }

            var settings = device.Settings;
            var auto = autoNameToggle != null && autoNameToggle.isOn;
            var pattern = namePatternInput != null ? namePatternInput.text : "COM[2-9]";
            device.SetPortNameMode(auto ? SerialPortNameMode.AutoByPattern : SerialPortNameMode.Fixed, pattern);

            if (!auto && portDropdown != null)
            {
                var picked = portDropdown.options[portDropdown.value].text;
                if (!picked.StartsWith("（", StringComparison.Ordinal)) settings.portName = picked;
            }

            if (baudDropdown != null && int.TryParse(baudDropdown.options[baudDropdown.value].text, out var baud)) settings.baudRate = baud;
            if (dataBitsDropdown != null) settings.dataBits = dataBitsDropdown.value + 5;
            if (parityDropdown != null) settings.parity = (SerialParity)parityDropdown.value;
            if (stopBitsDropdown != null) settings.stopBits = (SerialStopBits)stopBitsDropdown.value;

            device.Rebuild();
            RefreshStatus();
        }

        private void ApplyFrameSettings()
        {
            if (_suppressCallbacks || device == null) return;

            var frame = device.FrameConfig;
            if (frameModeDropdown != null) frame.mode = (FrameMode)frameModeDropdown.value;
            if (checksumDropdown != null) frame.checksum = (ChecksumKind)checksumDropdown.value;

            if (delimiterInput != null && SerialConvert.TryHexToBytes(delimiterInput.text, out var delimiter, out var delimiterError))
            {
                if (delimiter.Length > 0 || frame.mode != FrameMode.Delimiter) frame.delimiter = delimiter;
                else Push(LogKind.Error, "分隔符不能为空：" + delimiterError);
            }

            if (headerInput != null && SerialConvert.TryHexToBytes(headerInput.text, out var header, out var headerError))
            {
                if (header.Length > 0 || frame.mode != FrameMode.HeaderLength) frame.header = header;
                else Push(LogKind.Error, "包头不能为空：" + headerError);
            }

            if (fixedLengthInput != null && int.TryParse(fixedLengthInput.text, out var fixedLength)) frame.fixedLength = Mathf.Clamp(fixedLength, 1, 65536);
            if (idleFlushInput != null && int.TryParse(idleFlushInput.text, out var idleFlush)) frame.idleFlushMs = Mathf.Clamp(idleFlush, 0, 600000);

            var table = device.EventTable;
            if (eventStartInput != null && int.TryParse(eventStartInput.text, out var startIndex)) table.startIndex = startIndex;
            if (eventLengthInput != null && int.TryParse(eventLengthInput.text, out var codeLength)) table.codeLength = Mathf.Clamp(codeLength, 1, 64);

            var error = string.Empty;
            if (!frame.Validate(out error)) Push(LogKind.Error, "拆包配置不合法：" + error);
            else device.ApplyFrameConfig();

            if (!table.Validate(out error)) Push(LogKind.Error, "事件表不合法：" + error);

            RefreshEventRulesText();
            UpdateFrameFieldVisibility();
            GenerateSamples();
        }

        /// <summary>只显示当前拆包模式用得上的字段，跟检查器里的联动一致。</summary>
        private void UpdateFrameFieldVisibility()
        {
            if (device == null) return;
            var mode = device.FrameConfig.mode;
            if (delimiterRow != null) delimiterRow.gameObject.SetActive(mode == FrameMode.Delimiter);
            if (headerRow != null) headerRow.gameObject.SetActive(mode == FrameMode.HeaderLength);
            if (fixedLengthRow != null) fixedLengthRow.gameObject.SetActive(mode == FrameMode.FixedLength);
        }

        private void ToggleOpen()
        {
            if (device == null) return;
            if (device.IsOpen)
            {
                device.Close();
                Push(LogKind.Connection, "已关闭 " + device.Settings.portName);
                return;
            }

            ApplyPortSettings();
            if (device.Open()) Push(LogKind.Connection, "已连接 " + device.Settings.FormatDescription());
            else Push(LogKind.Error, "打开 " + device.Settings.portName + " 失败，检查端口是否被占用");
            RefreshStatus();
        }

        private void SaveConfig()
        {
            if (device == null) return;
            device.SaveConfig();
            Push(LogKind.Connection, "配置已保存：" + device.ConfigPath);
        }

        private void LoadConfig()
        {
            if (device == null) return;
            if (device.LoadConfig())
            {
                SyncControlsFromDevice();
                GenerateSamples();
                Push(LogKind.Connection, "配置已载入：" + device.ConfigPath);
            }
            else
            {
                Push(LogKind.Error, "配置文件不存在：" + device.ConfigPath);
            }
        }

        // ------------------------------------------------------------ 接收

        private void OnFrame(SerialFrame frame) => Push(LogKind.Frame, "收到" + frame.Length + "B HEX数据:" + frame.ToHex());

        private void OnEvent(string name, SerialFrame frame)
        {
            Push(LogKind.Event, "事件 " + name + " <- " + frame.ToHex());
        }

        private void Push(LogKind kind, string text)
        {
            var stamp = DateTime.Now.ToString("HH:mm:ss.fff");
            _entries.Add(new LogEntry(kind, "[" + stamp + "] " + text));
            if (_entries.Count > MaxLogLines) _entries.RemoveRange(0, _entries.Count - MaxLogLines);
            AppendLine(_entries[_entries.Count - 1]);
        }

        private bool IsVisible(LogKind kind)
        {
            switch (kind)
            {
                case LogKind.Connection: return filterConnection == null || filterConnection.isOn;
                case LogKind.Frame: return filterFrames == null || filterFrames.isOn;
                case LogKind.Event: return filterEvents == null || filterEvents.isOn;
                case LogKind.Error: return filterErrors == null || filterErrors.isOn;
                default: return true;
            }
        }

        private void AppendLine(LogEntry entry)
        {
            if (!IsVisible(entry.Kind)) return;
            if (logLineTemplate == null || logContent == null) return;

            if (_lines.Count >= MaxLogLines)
            {
                var oldest = _lines[0];
                _lines.RemoveAt(0);
                if (oldest != null) Destroy(oldest.gameObject);
            }

            var line = Instantiate(logLineTemplate, logContent);
            line.gameObject.SetActive(true);
            line.text = entry.Text;
            line.color = entry.Kind == LogKind.Error
                ? new Color(0.98f, 0.55f, 0.45f)
                : entry.Kind == LogKind.Event
                    ? new Color(0.98f, 0.72f, 0.36f)
                    : entry.Kind == LogKind.Connection
                        ? new Color(0.55f, 0.86f, 0.78f)
                        : new Color(0.88f, 0.92f, 0.97f);
            _lines.Add(line);

            if (_followTail) _followTail = true;
            Canvas.ForceUpdateCanvases();
            if (logScroll != null) logScroll.verticalNormalizedPosition = 0f;
        }

        private void RepaintLog()
        {
            for (var i = 0; i < _lines.Count; i++)
            {
                if (_lines[i] != null) Destroy(_lines[i].gameObject);
            }
            _lines.Clear();

            for (var i = 0; i < _entries.Count; i++) AppendLine(_entries[i]);
        }

        private void ClearLog()
        {
            _entries.Clear();
            RepaintLog();
        }

        private void ResetCounters()
        {
            device?.Statistics?.Reset();
            _sentCount = 0;
            _sentBytes = 0;
            RefreshStatus();
        }

        // ------------------------------------------------------------ 发送

        private void SendOnce()
        {
            if (device == null) return;
            if (!device.IsOpen)
            {
                Push(LogKind.Error, "串口未打开，无法发送。");
                return;
            }

            if (!BuildPayload(out var payload, out var error))
            {
                Push(LogKind.Error, "发送内容不是合法的十六进制：" + error);
                return;
            }

            var kind = sendChecksumDropdown == null ? ChecksumKind.None : (ChecksumKind)sendChecksumDropdown.value;
            if (kind == ChecksumKind.None) device.SendBytes(payload);
            else device.SendWithChecksum(payload, kind);

            var full = kind == ChecksumKind.None ? payload : Checksums.Append(payload, kind, device.FrameConfig.checksumLittleEndian);
            _sentCount++;
            _sentBytes += full.Length;
            _lastSentHex = SerialConvert.BytesToHex(full, 0, full.Length);
            Push(LogKind.Frame, "发送" + full.Length + "B HEX数据:" + _lastSentHex);
            if (sendPreviewText != null) sendPreviewText.text = "实际发出 " + full.Length + " 字节：" + _lastSentHex;
            RefreshStatus();
        }

        private bool BuildPayload(out byte[] payload, out string error)
        {
            payload = null;
            error = null;
            if (sendInput == null) return false;
            return SerialConvert.TryHexToBytes(sendInput.text, out payload, out error);
        }

        private void AutoSendTick()
        {
            if (autoSendToggle == null || !autoSendToggle.isOn) return;

            var interval = 1f;
            if (autoSendIntervalInput != null) float.TryParse(autoSendIntervalInput.text, out interval);
            interval = Mathf.Clamp(interval, 0.05f, 60f);

            _nextAutoSend = Time.unscaledTime + interval;
            SendOnce();
        }

        // ------------------------------------------------------------ 模拟接收

        private void SimulateOnce()
        {
            if (device == null || simulateInput == null) return;

            // 没开串口时 Statistics 还是 null（链路尚未建立），先让链路就位再取基准值。
            device.FlushPendingInput();
            var stats = device.Statistics;
            var framesBefore = stats != null ? stats.FramesReceived : 0L;
            var discardedBefore = stats != null ? stats.DiscardedBytes : 0L;

            // 走的是 InjectHex：拆包 → 校验 → 帧队列 → 事件派发，和真机完全同一条路径。
            if (!device.InjectHex(simulateInput.text, out var error))
            {
                Push(LogKind.Error, "模拟数据不是合法的十六进制：" + error);
                return;
            }

            // 不开串口时 Update 里没有链路在跑，这里手动把缓冲残留推一次。
            device.FlushPendingInput();

            var frames = (stats != null ? stats.FramesReceived : 0L) - framesBefore;
            var discarded = (stats != null ? stats.DiscardedBytes : 0L) - discardedBefore;
            var injected = simulateInput.text.Trim();

            if (frames <= 0)
            {
                var reason = DescribeNoFrameReason(injected, discarded);
                Push(LogKind.Error, "模拟数据没有拆出整帧：" + reason + "（" + injected + "）");
                if (simulateHintText != null)
                    simulateHintText.text = "未拆出整帧 · " + reason + "\n点「重新生成」可以拿一条符合当前配置的数据。";
                return;
            }

            if (simulateHintText != null)
            {
                simulateHintText.text = "已注入 " + injected + "，拆出 " + frames + " 帧" + (discarded > 0 ? "，丢弃 " + discarded + " B" : string.Empty);
            }
        }

        /// <summary>没拆出帧时给一句能照着改的解释，而不是静默失败。</summary>
        private string DescribeNoFrameReason(string hex, long discarded)
        {
            var config = device.FrameConfig;
            switch (config.mode)
            {
                case FrameMode.HeaderLength:
                {
                    var header = SerialConvert.BytesToHex(config.header, 0, config.header != null ? config.header.Length : 0);
                    if (string.IsNullOrEmpty(header)) return "包头为空，检查拆包配置";
                    return "数据里没有包头 " + header + "，被当成噪声丢弃";
                }
                case FrameMode.Delimiter:
                {
                    var delimiter = SerialConvert.BytesToHex(config.delimiter, 0, config.delimiter != null ? config.delimiter.Length : 0);
                    if (string.IsNullOrEmpty(delimiter)) return "分隔符为空，检查拆包配置";
                    return "数据末尾缺少分隔符 " + delimiter + "，还在等后续字节";
                }
                case FrameMode.FixedLength:
                    return "定长模式要求 " + config.fixedLength + " 字节，给的数据长度不够或不对";
                default:
                    return discarded > 0 ? "字节被丢弃" : "数据不合法";
            }
        }

        private void GenerateSamples()
        {
            if (device == null) return;
            var samples = SerialFrameFactory.GenerateSet(device.FrameConfig, device.EventTable, _samples.Length);
            for (var i = 0; i < _samples.Length; i++)
            {
                _samples[i] = i < samples.Count ? samples[i] : default;
                RefreshSampleSlot(i);
            }

            // 用户没动过输入框时，默认填一条「当前配置真的能拆出帧」的数据，
            // 这样点「模拟接收」立刻就有结果，不会被默认的 A0 01 02 03 打回。
            if (!_simulateEdited && simulateInput != null)
            {
                for (var i = 0; i < _samples.Length; i++)
                {
                    if (_samples[i].IsEmpty) continue;
                    if (_samples[i].Kind != FrameSampleKind.Event && i > 0) continue;
                    simulateInput.SetTextWithoutNotify(_samples[i].Hex);
                    if (_samples[i].Kind == FrameSampleKind.Event) break;
                }
            }
        }

        private void RegenerateSample(int index)
        {
            if (device == null || index < 0 || index >= _samples.Length) return;
            var kind = _samples[index].IsEmpty ? FrameSampleKind.Event : _samples[index].Kind;
            _samples[index] = SerialFrameFactory.Generate(device.FrameConfig, device.EventTable, kind, Environment.TickCount + index);
            RefreshSampleSlot(index);
        }

        private void RefreshSampleSlot(int index)
        {
            if (index < 0 || index >= _samples.Length) return;

            var sample = _samples[index];
            var text = sampleTexts != null && index < sampleTexts.Length ? sampleTexts[index] : null;
            if (text != null)
            {
                text.text = sample.IsEmpty
                    ? "（当前配置造不出这一类数据）"
                    : SerialFrameFactory.Describe(sample.Kind) + "  ·  " + sample.Hex;
            }

            if (sampleCopyButtons != null && index < sampleCopyButtons.Length && sampleCopyButtons[index] != null)
            {
                sampleCopyButtons[index].interactable = !sample.IsEmpty;
            }
            if (sampleRegenButtons != null && index < sampleRegenButtons.Length && sampleRegenButtons[index] != null)
            {
                sampleRegenButtons[index].interactable = true;
            }
        }

        private void CopySample(int index)
        {
            if (index < 0 || index >= _samples.Length) return;
            var sample = _samples[index];
            if (sample.IsEmpty) return;
            GUIUtility.systemCopyBuffer = sample.Hex;
            Push(LogKind.Connection, "已复制：" + sample.Hex);
        }

        private static int IndexOf(List<TMP_Dropdown.OptionData> options, string text)
        {
            if (options == null) return 0;
            for (var i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].text, text, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }
    }
}
