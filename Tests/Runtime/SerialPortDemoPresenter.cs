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
    /// 但不含配置文件路径这类固定项），中间是接收区，右边是发送区与模拟接收。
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
        public RectTransform namePatternRow;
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
        public TMP_InputField headerLengthOffsetInput;
        public TMP_InputField headerLengthSizeInput;
        public Toggle headerLengthIncludesHeaderToggle;
        public TMP_InputField headerFixedTotalInput;
        public TMP_Dropdown checksumDropdown;
        public TMP_InputField idleFlushInput;

        [Header("拆包行容器（按模式显示/隐藏）")]
        public RectTransform delimiterRow;
        public RectTransform headerRow;
        public RectTransform fixedLengthRow;
        public RectTransform headerLengthRow;

        [Header("事件表")]
        public TMP_InputField eventStartInput;
        public TMP_InputField eventLengthInput;
        public RectTransform eventListContent;
        public GameObject eventRuleRowTemplate;
        public Button eventAddButton;
        public Button eventClearButton;
        public TMP_Text eventHintText;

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
        public Toggle simulateChecksumToggle;
        public Button simulateButton;
        public Toggle simulateAutoToggle;
        public TMP_InputField simulateAutoIntervalInput;
        public TMP_Text simulateHintText;
        public Button regenerateSamplesButton;
        public TMP_Text[] sampleTexts = new TMP_Text[3];
        public Button[] sampleCopyButtons = new Button[3];
        public Button[] sampleRegenButtons = new Button[3];

        private readonly List<LogEntry> _entries = new List<LogEntry>(MaxLogLines);
        private readonly List<TMP_Text> _lines = new List<TMP_Text>();
        private readonly List<GameObject> _ruleRows = new List<GameObject>();
        // 三个位置是固定的：0 触发事件、1 只接收不触发、2 被丢弃。造不出来时槽位里带原因，
        // 不换一条别的效果顶上去——位置和标题固定，用户才能一眼比对三次结果。
        private readonly FrameSampleSlot[] _slots = new FrameSampleSlot[3];

        private bool _suppressCallbacks;
        private bool _suppressRuleCallbacks;
        private bool _simulateEdited;

        private float _nextRefresh;
        private float _nextAutoSend;
        private float _nextSimulate;
        private int _sentCount;
        private long _sentBytes;
        private int _eventCount;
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
            if (eventAddButton != null) eventAddButton.onClick.AddListener(AddRule);
            if (eventClearButton != null) eventClearButton.onClick.AddListener(ClearRules);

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
            if (Time.unscaledTime >= _nextSimulate) SimulateTick();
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
            if (portDropdown != null) portDropdown.onValueChanged.AddListener(_ =>
            {
                RefreshNamePatternRow();
                ApplyPortSettings();
            });
            if (namePatternInput != null) namePatternInput.onEndEdit.AddListener(_ => ApplyPortSettings());
        }

        private void BindFrameControls()
        {
            if (frameModeDropdown != null) frameModeDropdown.onValueChanged.AddListener(_ => ApplyFrameSettings());
            if (checksumDropdown != null) checksumDropdown.onValueChanged.AddListener(_ => ApplyFrameSettings());
            if (delimiterInput != null) delimiterInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerInput != null) headerInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (fixedLengthInput != null) fixedLengthInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerLengthOffsetInput != null) headerLengthOffsetInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerLengthSizeInput != null) headerLengthSizeInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerFixedTotalInput != null) headerFixedTotalInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
            if (headerLengthIncludesHeaderToggle != null) headerLengthIncludesHeaderToggle.onValueChanged.AddListener(_ => ApplyFrameSettings());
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
                if (portDropdown != null)
                {
                    var autoMode = device.NameMode == SerialPortNameMode.AutoByPattern;
                    var index = autoMode ? 0 : IndexOf(portDropdown.options, settings.portName);
                    portDropdown.SetValueWithoutNotify(index);
                }

                if (namePatternInput != null) namePatternInput.SetTextWithoutNotify(device.NamePattern ?? string.Empty);
                if (baudDropdown != null) baudDropdown.SetValueWithoutNotify(IndexOf(baudDropdown.options, settings.baudRate.ToString()));
                if (dataBitsDropdown != null) dataBitsDropdown.SetValueWithoutNotify(Mathf.Clamp(settings.dataBits - 5, 0, 3));
                if (parityDropdown != null) parityDropdown.SetValueWithoutNotify((int)settings.parity);
                if (stopBitsDropdown != null) stopBitsDropdown.SetValueWithoutNotify((int)settings.stopBits);

                var frame = device.FrameConfig;
                if (frameModeDropdown != null) frameModeDropdown.SetValueWithoutNotify((int)frame.mode);
                if (delimiterInput != null) delimiterInput.SetTextWithoutNotify(SerialConvert.BytesToHex(frame.delimiter, 0, frame.delimiter != null ? frame.delimiter.Length : 0));
                if (headerInput != null) headerInput.SetTextWithoutNotify(SerialConvert.BytesToHex(frame.header, 0, frame.header != null ? frame.header.Length : 0));
                if (fixedLengthInput != null) fixedLengthInput.SetTextWithoutNotify(frame.fixedLength.ToString());
                if (headerLengthOffsetInput != null) headerLengthOffsetInput.SetTextWithoutNotify(frame.lengthFieldOffset.ToString());
                if (headerLengthSizeInput != null) headerLengthSizeInput.SetTextWithoutNotify(frame.lengthFieldSize.ToString());
                if (headerLengthIncludesHeaderToggle != null) headerLengthIncludesHeaderToggle.SetIsOnWithoutNotify(frame.lengthIncludesHeader);
                if (headerFixedTotalInput != null) headerFixedTotalInput.SetTextWithoutNotify(frame.fixedTotalLength.ToString());
                if (checksumDropdown != null) checksumDropdown.SetValueWithoutNotify((int)frame.checksum);
                if (idleFlushInput != null) idleFlushInput.SetTextWithoutNotify(frame.idleFlushMs.ToString());

                var table = device.EventTable;
                if (eventStartInput != null) eventStartInput.SetTextWithoutNotify(table.startIndex.ToString());
                if (eventLengthInput != null) eventLengthInput.SetTextWithoutNotify(table.codeLength.ToString());
            }
            finally
            {
                _suppressCallbacks = false;
            }

            RefreshNamePatternRow();
            UpdateFrameFieldVisibility();
            RebuildRuleRows();
            RefreshStatus();
        }

        /// <summary>只有选到「自动匹配」时正则才有意义，别的选项下灰掉，避免让人以为填了就生效。</summary>
        private void RefreshNamePatternRow()
        {
            var auto = portDropdown != null && portDropdown.value == 0;
            if (namePatternRow != null) namePatternRow.gameObject.SetActive(true);
            if (namePatternInput != null)
            {
                namePatternInput.interactable = auto && !(device != null && device.IsOpen);
                var text = namePatternInput.textComponent;
                if (text != null) text.color = auto ? new Color(0.91f, 0.93f, 0.97f) : new Color(0.47f, 0.51f, 0.60f);
            }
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
                    ? "丢弃 0 帧"
                    : "丢弃 " + stats.DiscardedFrames + " 帧 / " + stats.DiscardedBytes + " B"
                      + "   ·   校验失败 " + stats.ChecksumFailures + " 帧"
                      + "   ·   队列溢出 " + stats.DroppedFrames + " 帧"
                      + "   ·   故障 " + stats.Faults;
            }
        }

        private void SetPortControlsInteractable(bool interactable)
        {
            if (portDropdown != null) portDropdown.interactable = interactable;
            if (baudDropdown != null) baudDropdown.interactable = interactable;
            if (dataBitsDropdown != null) dataBitsDropdown.interactable = interactable;
            if (parityDropdown != null) parityDropdown.interactable = interactable;
            if (stopBitsDropdown != null) stopBitsDropdown.interactable = interactable;
            if (namePatternInput != null) namePatternInput.interactable = interactable && portDropdown != null && portDropdown.value == 0;
        }

        // ------------------------------------------------------------ 配置应用

        private void RefreshPortChoices()
        {
            if (portDropdown == null) return;
            var ports = SerialPortRegistry.GetPortNames();
            var options = new List<string>(ports.Length + 2) { "（自动匹配）" };
            options.AddRange(ports);
            options.Add("（手动输入）");

            var previous = portDropdown.value;
            _suppressCallbacks = true;
            portDropdown.ClearOptions();
            portDropdown.AddOptions(options);
            if (previous >= 0 && previous < options.Count) portDropdown.SetValueWithoutNotify(previous);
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
            var auto = portDropdown != null && portDropdown.value == 0;
            var pattern = namePatternInput != null && !string.IsNullOrWhiteSpace(namePatternInput.text)
                ? namePatternInput.text
                : device.NamePattern;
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
            RefreshNamePatternRow();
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
            if (headerLengthOffsetInput != null && int.TryParse(headerLengthOffsetInput.text, out var lengthOffset)) frame.lengthFieldOffset = Mathf.Clamp(lengthOffset, 0, 65535);
            if (headerLengthSizeInput != null && int.TryParse(headerLengthSizeInput.text, out var lengthSize)) frame.lengthFieldSize = Mathf.Clamp(lengthSize, 1, 4);
            if (headerLengthIncludesHeaderToggle != null) frame.lengthIncludesHeader = headerLengthIncludesHeaderToggle.isOn;
            if (headerFixedTotalInput != null && int.TryParse(headerFixedTotalInput.text, out var fixedTotal)) frame.fixedTotalLength = Mathf.Clamp(fixedTotal, 0, 65536);
            if (idleFlushInput != null && int.TryParse(idleFlushInput.text, out var idleFlush)) frame.idleFlushMs = Mathf.Clamp(idleFlush, 0, 600000);

            var table = device.EventTable;
            if (eventStartInput != null && int.TryParse(eventStartInput.text, out var startIndex)) table.startIndex = startIndex;
            if (eventLengthInput != null && int.TryParse(eventLengthInput.text, out var codeLength)) table.codeLength = Mathf.Clamp(codeLength, 1, 64);

            var error = string.Empty;
            if (!frame.Validate(out error)) Push(LogKind.Error, "拆包配置不合法：" + error);
            else device.ApplyFrameConfig();

            // 事件表改了长度之后，旧的事件码可能立刻变成非法，列表要重建一遍才能把提示刷新出来。
            RebuildRuleRows();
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
            if (headerLengthRow != null) headerLengthRow.gameObject.SetActive(mode == FrameMode.HeaderLength);
        }

        private void ToggleOpen()
        {
            if (device == null) return;
            if (device.IsOpen)
            {
                device.Close();
                Push(LogKind.Connection, "已关闭 " + device.Settings.portName);
                RefreshStatus();
                return;
            }

            ApplyPortSettings();
            if (device.Open())
            {
                Push(LogKind.Connection, "已连接 " + device.Settings.FormatDescription());
            }
            else
            {
                var error = string.Empty;
                if (device.NameMode == SerialPortNameMode.AutoByPattern)
                {
                    device.ResolvePortName(out error);
                }

                Push(LogKind.Error, "打开 " + device.Settings.portName + " 失败" + (string.IsNullOrEmpty(error) ? "，检查端口是否被占用" : "：" + error));
            }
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

        // ------------------------------------------------------------ 事件表编辑

        private void RebuildRuleRows()
        {
            for (var i = 0; i < _ruleRows.Count; i++)
            {
                if (_ruleRows[i] != null) Destroy(_ruleRows[i]);
            }
            _ruleRows.Clear();

            var table = device != null ? device.EventTable : null;
            if (eventRuleRowTemplate != null && eventListContent != null && table != null && table.rules != null)
            {
                for (var i = 0; i < table.rules.Count; i++)
                {
                    var rule = table.rules[i];
                    if (rule == null) continue;

                    var index = i;
                    var row = Instantiate(eventRuleRowTemplate, eventListContent);
                    row.SetActive(true);

                    var label = row.transform.Find("Index")?.GetComponent<TMP_Text>();
                    if (label != null) label.text = (i + 1).ToString();

                    var nameField = row.transform.Find("Name")?.GetComponent<TMP_InputField>();
                    if (nameField != null)
                    {
                        nameField.SetTextWithoutNotify(rule.name);
                        nameField.onEndEdit.AddListener(value => OnRuleNameChanged(index, value));
                    }

                    var codeField = row.transform.Find("Code")?.GetComponent<TMP_InputField>();
                    if (codeField != null)
                    {
                        codeField.SetTextWithoutNotify(rule.code);
                        codeField.onEndEdit.AddListener(value => OnRuleCodeChanged(index, value));
                    }

                    var delete = row.transform.Find("Delete")?.GetComponent<Button>();
                    if (delete != null) delete.onClick.AddListener(() => RemoveRule(index));

                    UpdateRuleRowHint(row.transform.Find("Hint")?.GetComponent<TMP_Text>(), rule, table.codeLength);
                    _ruleRows.Add(row);
                }
            }

            RefreshEventHint();
        }

        private void OnRuleNameChanged(int index, string value)
        {
            if (_suppressRuleCallbacks) return;
            var table = device != null ? device.EventTable : null;
            if (table == null || index < 0 || index >= table.rules.Count) return;
            table.rules[index].name = value;
            RefreshEventHint();
            GenerateSamples();
        }

        private void OnRuleCodeChanged(int index, string value)
        {
            if (_suppressRuleCallbacks) return;
            var table = device != null ? device.EventTable : null;
            if (table == null || index < 0 || index >= table.rules.Count) return;
            table.rules[index].code = value;

            var row = index < _ruleRows.Count ? _ruleRows[index] : null;
            if (row != null) UpdateRuleRowHint(row.transform.Find("Hint")?.GetComponent<TMP_Text>(), table.rules[index], table.codeLength);
            RefreshEventHint();
            GenerateSamples();
        }

        private static void UpdateRuleRowHint(TMP_Text hint, SerialEventRule rule, int codeLength)
        {
            if (hint == null) return;
            if (!SerialEventRule.TryGetCodeStatic(rule.code, out var bytes, out var error))
            {
                hint.text = "非法十六进制";
                hint.color = new Color(0.95f, 0.45f, 0.37f);
                return;
            }

            if (bytes.Length != codeLength)
            {
                hint.text = "需要 " + codeLength + " 字节";
                hint.color = new Color(0.98f, 0.71f, 0.28f);
                return;
            }

            hint.text = SerialConvert.BytesToHex(bytes, 0, bytes.Length);
            hint.color = new Color(0.47f, 0.51f, 0.60f);
        }

        private void RefreshEventHint()
        {
            if (eventHintText == null) return;
            var table = device != null ? device.EventTable : null;
            if (table == null)
            {
                eventHintText.text = "（未配置事件表）";
                eventHintText.color = new Color(0.47f, 0.51f, 0.60f);
                return;
            }

            if (!table.Validate(out var error))
            {
                eventHintText.text = error;
                eventHintText.color = new Color(0.95f, 0.45f, 0.37f);
                return;
            }

            var window = table.startIndex >= 0 ? "第 " + table.startIndex + " 位" : "倒数第 " + -table.startIndex + " 位";
            eventHintText.text = "共 " + table.rules.Count + " 条 · 取值窗口 " + window + " · " + table.codeLength + " 字节";
            eventHintText.color = new Color(0.47f, 0.51f, 0.60f);
        }

        /// <summary>
        /// 新增事件的事件码 = 当前最后一条的事件码 +1（按字节大端进位：AE → AF，AF → B0，FF → 00）。
        /// 事件表为空、末条事件码非法或长度不符时，从 A0 0…0 起步。
        /// </summary>
        private static string BuildNextEventCode(SerialEventTable table)
        {
            var length = Mathf.Max(1, table.codeLength);
            var bytes = new byte[length];
            bytes[0] = 0xA0;

            var rules = table.rules;
            var last = rules != null && rules.Count > 0 ? rules[rules.Count - 1] : null;
            if (last != null && last.TryGetCode(out var parsed, out _) && parsed != null && parsed.Length == length)
            {
                Array.Copy(parsed, bytes, length);
                for (var i = length - 1; i >= 0; i--)
                {
                    if (bytes[i] == 0xFF)
                    {
                        bytes[i] = 0x00;
                        continue;
                    }

                    bytes[i]++;
                    break;
                }
            }

            return SerialConvert.BytesToHex(bytes, 0, length);
        }

        private void AddRule()
        {
            var table = device != null ? device.EventTable : null;
            if (table == null) return;
            if (table.rules == null) table.rules = new List<SerialEventRule>();

            table.rules.Add(new SerialEventRule("事件 " + (table.rules.Count + 1), BuildNextEventCode(table)));
            RebuildRuleRows();
            GenerateSamples();
            Push(LogKind.Connection, "已添加事件，改完事件名和事件码即可生效（不需要重新打开串口）");
        }

        private void RemoveRule(int index)
        {
            var table = device != null ? device.EventTable : null;
            if (table == null || index < 0 || index >= table.rules.Count) return;
            table.rules.RemoveAt(index);
            RebuildRuleRows();
            GenerateSamples();
        }

        private void ClearRules()
        {
            var table = device != null ? device.EventTable : null;
            if (table == null || table.rules == null) return;
            table.rules.Clear();
            RebuildRuleRows();
            GenerateSamples();
        }

        // ------------------------------------------------------------ 接收

        private void OnFrame(SerialFrame frame) => Push(LogKind.Frame, "收到" + frame.Length + "B HEX数据:" + frame.ToHex());

        private void OnEvent(string name, SerialFrame frame)
        {
            _eventCount++;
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

            // 先记下「加这行之前用户是不是贴着底」，贴在底才继续跟着滚，
            // 否则翻历史的时候会被新消息一把拽回底部。
            var follow = IsLogAtBottom();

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

            Canvas.ForceUpdateCanvases();
            if (follow && logScroll != null) logScroll.verticalNormalizedPosition = 0f;
        }

        /// <summary>日志视窗是否已经贴着底部（新建的空视窗也算贴底）。</summary>
        private bool IsLogAtBottom()
        {
            return logScroll == null || logScroll.verticalNormalizedPosition <= 0.02f;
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
            _eventCount = 0;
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

        private void SimulateTick()
        {
            if (simulateAutoToggle == null || !simulateAutoToggle.isOn) return;

            var interval = 1f;
            if (simulateAutoIntervalInput != null) float.TryParse(simulateAutoIntervalInput.text, out interval);
            interval = Mathf.Clamp(interval, 0.05f, 60f);

            _nextSimulate = Time.unscaledTime + interval;
            SimulateOnce();
        }

        private void SimulateOnce()
        {
            if (device == null || simulateInput == null) return;

            // 不开串口也要有统计可看：Statistics 在链路建立之前是 null，先建一次再取基准。
            device.DiscardPendingInput();
            var stats = device.Statistics;
            var framesBefore = stats != null ? stats.FramesReceived : 0L;
            var discardedFramesBefore = stats != null ? stats.DiscardedFrames : 0L;
            var discardedBytesBefore = stats != null ? stats.DiscardedBytes : 0L;
            var checksumBefore = stats != null ? stats.ChecksumFailures : 0L;
            var eventsBefore = _eventCount;

            var withChecksum = simulateChecksumToggle != null && simulateChecksumToggle.isOn;
            var ok = withChecksum
                ? device.InjectHexWithChecksum(simulateInput.text, out var error)
                : device.InjectHex(simulateInput.text, out error);

            if (!ok)
            {
                Push(LogKind.Error, "模拟数据注入失败：" + error);
                if (simulateHintText != null) simulateHintText.text = "注入失败：" + error;
                return;
            }

            // 帧还在队列里，立刻泵一次才能看到回调；真机由 Update 定期泵，走的是同一条路。
            device.Pump();

            stats = device.Statistics;
            var frames = (stats != null ? stats.FramesReceived : 0L) - framesBefore;
            var discardedFrames = (stats != null ? stats.DiscardedFrames : 0L) - discardedFramesBefore;
            var discardedBytes = (stats != null ? stats.DiscardedBytes : 0L) - discardedBytesBefore;
            var checksumFailures = (stats != null ? stats.ChecksumFailures : 0L) - checksumBefore;
            var events = _eventCount - eventsBefore;
            var injected = simulateInput.text.Trim();

            BuildSimulateResult(injected, withChecksum, frames, discardedFrames, discardedBytes, checksumFailures, events);
        }

        private void BuildSimulateResult(string injected, bool withChecksum, long frames, long discardedFrames,
            long discardedBytes, long checksumFailures, int events)
        {
            string verdict;
            // 校验失败的帧会被直接丢掉、不进 FramesReceived，所以先判断校验失败，
            // 否则会误报成「没有拆出整帧，包头不对」。
            if (checksumFailures > 0)
            {
                verdict = "拆出 " + (frames + checksumFailures) + " 帧，其中 " + checksumFailures + " 帧校验失败被丢弃（校验码不对）";
            }
            else if (frames <= 0)
            {
                verdict = "没有拆出整帧：" + DescribeNoFrameReason(injected, discardedFrames + discardedBytes);
            }
            else if (events > 0)
            {
                verdict = "拆出 " + frames + " 帧，触发 " + events + " 条事件";
            }
            else
            {
                verdict = "拆出 " + frames + " 帧，不触发事件（只当数据帧）";
            }

            var detail = withChecksum ? "（已按当前配置追加校验码后再注入）" : string.Empty;
            Push(discardedFrames > 0 || frames <= 0 ? LogKind.Error : LogKind.Connection, "模拟接收 " + injected + " → " + verdict + detail);

            if (simulateHintText != null)
            {
                simulateHintText.text = verdict + (discardedFrames > 0 ? "\n丢弃 " + discardedFrames + " 帧" : string.Empty)
                                          + "\n实际注入：" + injected + detail;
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
            var slots = SerialFrameFactory.GenerateSlots(device.FrameConfig, device.EventTable);
            for (var i = 0; i < _slots.Length; i++)
            {
                _slots[i] = i < slots.Count ? slots[i] : default;
                RefreshSampleSlot(i);
            }

            // 用户没动过输入框时，默认填第一条造得出来的数据，
            // 这样点「模拟接收」立刻就有结果，不会被默认的 A0 01 02 03 打回。
            if (!_simulateEdited && simulateInput != null)
            {
                for (var i = 0; i < _slots.Length; i++)
                {
                    if (!_slots[i].IsAvailable) continue;
                    simulateInput.SetTextWithoutNotify(_slots[i].Sample.Hex);
                    break;
                }
            }
        }

        private void RegenerateSample(int index)
        {
            if (device == null || index < 0 || index >= _slots.Length) return;
            // 三个位置的语义固定，重掷只换数据不换效果。
            var role = (FrameSampleRole)index;
            _slots[index] = SerialFrameFactory.GenerateSlot(device.FrameConfig, device.EventTable, role,
                Environment.TickCount + index);
            RefreshSampleSlot(index);
        }

        private void RefreshSampleSlot(int index)
        {
            if (index < 0 || index >= _slots.Length) return;

            var slot = _slots[index];
            var text = sampleTexts != null && index < sampleTexts.Length ? sampleTexts[index] : null;
            if (text != null)
            {
                text.text = slot.IsAvailable
                    ? slot.Title + slot.Suffix + "\n" + slot.Sample.Hex
                    : slot.Title + "\n不存在示例：" + slot.Reason;
                // 造不出示例时用琥珀色，和事件表「需要 N 字节」的提示同一个色，一眼能看出这是提示不是数据。
                text.color = slot.IsAvailable
                    ? new Color(0.88f, 0.92f, 0.97f)
                    : new Color(0.98f, 0.71f, 0.28f);
            }

            if (sampleCopyButtons != null && index < sampleCopyButtons.Length && sampleCopyButtons[index] != null)
            {
                sampleCopyButtons[index].interactable = slot.IsAvailable;
            }
            if (sampleRegenButtons != null && index < sampleRegenButtons.Length && sampleRegenButtons[index] != null)
            {
                sampleRegenButtons[index].interactable = true;
            }
        }

        private void CopySample(int index)
        {
            if (index < 0 || index >= _slots.Length) return;
            var slot = _slots[index];
            if (!slot.IsAvailable)
            {
                Push(LogKind.Error, "推荐用例 " + (index + 1) + " 不存在：" + slot.Reason);
                return;
            }

            GUIUtility.systemCopyBuffer = slot.Sample.Hex;
            Push(LogKind.Connection, "已复制到剪贴板：" + slot.Sample.Hex);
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
