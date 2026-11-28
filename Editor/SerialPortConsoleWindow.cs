using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// 串口调试控制台：直接驱动一条 SerialLink，实时显示收到的帧、拆包统计与发送结果。
    /// 用 UI Toolkit 手写界面（没有 UXML），不依赖 Odin 或任何第三方编辑器扩展。
    /// </summary>
    public sealed class SerialPortConsoleWindow : EditorWindow
    {
        private const int MaxEntries = 500;
        private const double RefreshInterval = 0.1;

        private enum LogKind
        {
            Info,
            Sent,
            Received,
            Fault
        }

        private sealed class LogEntry
        {
            public string Time;
            public LogKind Kind;
            public string Text;

            public string ToDisplay()
            {
                var tag = Kind == LogKind.Sent ? "发" : Kind == LogKind.Received ? "收" : Kind == LogKind.Fault ? "错" : "·";
                return Time + "  " + tag + "  " + Text;
            }
        }

        private readonly List<LogEntry> _entries = new List<LogEntry>();
        private readonly List<SerialFrame> _drainBuffer = new List<SerialFrame>(256);
        private readonly SerialPortSettings _settings = new SerialPortSettings();
        private readonly FrameConfig _frameConfig = new FrameConfig();

        private SerialLink _link;
        private string[] _ports = Array.Empty<string>();
        private bool _autoScroll = true;
        private double _nextRefresh;
        private double _nextPortScan;
        private string[] _lastPortNames = Array.Empty<string>();

        private DropdownField _portField;
        private IntegerField _baudField;
        private IntegerField _dataBitsField;
        private DropdownField _parityField;
        private DropdownField _stopBitsField;
        private DropdownField _modeField;
        private TextField _delimiterField;
        private TextField _headerField;
        private IntegerField _fixedLengthField;
        private IntegerField _lengthOffsetField;
        private IntegerField _lengthSizeField;
        private DropdownField _checksumField;
        private VisualElement _delimiterRow;
        private VisualElement _headerRow;
        private VisualElement _fixedLengthRow;
        private VisualElement _lengthRow;

        private Button _openButton;
        private Label _stateLabel;
        private Label _statsLabel;
        private Label _pendingLabel;
        private Label _previewLabel;
        private TextField _sendField;
        private DropdownField _sendChecksumField;
        private ListView _logList;

        [MenuItem("Tools/DreemurrStudio/串口控制台 (Serial Port Console)")]
        public static void OpenWindow()
        {
            var window = GetWindow<SerialPortConsoleWindow>();
            window.titleContent = new GUIContent("串口控制台");
            window.minSize = new Vector2(760f, 420f);
            window.Show();
        }

        private void CreateGUI()
        {
            rootVisualElement.style.paddingLeft = 8;
            rootVisualElement.style.paddingRight = 8;
            rootVisualElement.style.paddingTop = 6;
            rootVisualElement.style.paddingBottom = 6;

            RebuildPortList();
            _settings.portName = _ports.Length > 0 ? _ports[0] : _settings.portName;

            rootVisualElement.Add(BuildConnectionRow());
            rootVisualElement.Add(BuildFrameRow());
            rootVisualElement.Add(BuildActionRow());
            rootVisualElement.Add(BuildBody());

            SyncControlsFromConfig();
            RefreshAll();
        }

        private void OnEnable()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            CloseLink();
        }

        // ---------------------------------------------------------------- UI

        private VisualElement BuildConnectionRow()
        {
            _portField = new DropdownField("端口", new List<string>(_ports), 0);
            _portField.style.width = 130f;
            _portField.RegisterValueChangedCallback(e =>
            {
                if (!string.IsNullOrEmpty(e.newValue)) _settings.portName = e.newValue;
            });

            var refreshPorts = new Button(RefreshNow) { text = "刷新" };
            refreshPorts.tooltip = "重新枚举本机串口";

            _baudField = new IntegerField("波特率") { value = _settings.baudRate };
            _baudField.style.width = 110f;
            _baudField.RegisterValueChangedCallback(e => _settings.baudRate = Mathf.Max(1, e.newValue));

            _dataBitsField = new IntegerField("数据位") { value = _settings.dataBits };
            _dataBitsField.style.width = 100f;
            _dataBitsField.RegisterValueChangedCallback(e => _settings.dataBits = Mathf.Clamp(e.newValue, 5, 8));

            _parityField = new DropdownField("校验", EnumNames<SerialParity>(), (int)_settings.parity);
            _parityField.style.width = 110f;

            _stopBitsField = new DropdownField("停止位", EnumNames<SerialStopBits>(), (int)_settings.stopBits);
            _stopBitsField.style.width = 120f;

            _openButton = new Button(ToggleLink) { text = "打开" };
            _openButton.style.width = 72f;

            _stateLabel = new Label("未连接");
            _stateLabel.style.marginLeft = 8f;

            var row = Row(refreshPorts, _portField, _baudField, _dataBitsField, _parityField, _stopBitsField, _openButton, _stateLabel);
            row.style.marginBottom = 4f;
            return row;
        }

        private VisualElement BuildFrameRow()
        {
            _modeField = new DropdownField("拆包", EnumNames<FrameMode>(), (int)_frameConfig.mode);
            _modeField.style.width = 130f;

            _delimiterField = new TextField("分隔符(Hex)") { value = SerialConvert.BytesToHex(_frameConfig.delimiter) };
            _delimiterField.style.width = 160f;
            _delimiterField.RegisterValueChangedCallback(OnDelimiterChanged);

            _headerField = new TextField("包头(Hex)") { value = SerialConvert.BytesToHex(_frameConfig.header) };
            _headerField.style.width = 140f;
            _headerField.RegisterValueChangedCallback(OnHeaderChanged);

            _fixedLengthField = new IntegerField("固定长度") { value = _frameConfig.fixedLength };
            _fixedLengthField.style.width = 110f;
            _fixedLengthField.RegisterValueChangedCallback(e => _frameConfig.fixedLength = Mathf.Max(1, e.newValue));

            _lengthOffsetField = new IntegerField("长度偏移") { value = _frameConfig.lengthFieldOffset };
            _lengthOffsetField.style.width = 110f;
            _lengthOffsetField.RegisterValueChangedCallback(e => _frameConfig.lengthFieldOffset = Mathf.Max(0, e.newValue));

            _lengthSizeField = new IntegerField("长度字节数") { value = _frameConfig.lengthFieldSize };
            _lengthSizeField.style.width = 120f;
            _lengthSizeField.RegisterValueChangedCallback(e => _frameConfig.lengthFieldSize = Mathf.Clamp(e.newValue, 1, 4));

            _checksumField = new DropdownField("校验码", EnumNames<ChecksumKind>(), (int)_frameConfig.checksum);
            _checksumField.style.width = 150f;

            var apply = new Button(ApplyFrameConfig) { text = "应用配置" };
            apply.tooltip = "把拆包与校验设置写进当前链路（会清空半包缓存）";

            _delimiterRow = Row(_delimiterField);
            _headerRow = Row(_headerField);
            _fixedLengthRow = Row(_fixedLengthField);
            _lengthRow = Row(_lengthOffsetField, _lengthSizeField);

            var row = Row(_modeField, _delimiterRow, _headerRow, _fixedLengthRow, _lengthRow, _checksumField, apply);
            row.style.marginBottom = 4f;
            UpdateFrameFieldVisibility();
            return row;
        }

        private VisualElement BuildActionRow()
        {
            _sendField = new TextField { value = "A0 01 02 03" };
            _sendField.style.flexGrow = 1;
            _sendField.style.marginRight = 6f;

            _sendChecksumField = new DropdownField(EnumNames<ChecksumKind>(), 0);
            _sendChecksumField.style.width = 130f;

            var send = new Button(SendOnce) { text = "发送" };
            send.style.width = 72f;

            var clear = new Button(ClearLog) { text = "清空日志" };
            clear.style.width = 84f;

            var autoScroll = new UnityEngine.UIElements.Toggle("自动滚动") { value = true };
            autoScroll.RegisterValueChangedCallback(e => _autoScroll = e.newValue);

            var reset = new Button(ResetCounters) { text = "计数复位" };
            reset.style.width = 84f;

            var row = Row(_sendField, _sendChecksumField, send, clear, autoScroll, reset);
            row.style.marginBottom = 4f;
            return row;
        }

        private VisualElement BuildBody()
        {
            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1;

            _logList = new ListView(_entries, 18, MakeLogItem, BindLogItem);
            _logList.selectionType = SelectionType.None;
            _logList.style.flexGrow = 1;
            _logList.style.flexBasis = 0;
            _logList.style.marginRight = 8f;

            var side = new VisualElement();
            side.style.width = 280f;

            side.Add(SectionTitle("实时状态"));
            _statsLabel = TextBlock();
            side.Add(_statsLabel);

            _pendingLabel = TextBlock();
            side.Add(_pendingLabel);

            side.Add(SectionTitle("最近一帧"));
            _previewLabel = TextBlock();
            _previewLabel.style.whiteSpace = WhiteSpace.Normal;
            side.Add(_previewLabel);

            side.Add(SectionTitle("提示"));
            var hint = TextBlock();
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.text = "拆包器缓存持续增长说明长度字段或分隔符与设备不符；\n丢弃字节不为 0 说明数据里混有噪声或包头偏移不对。\n\n" +
                        "修改端口与波特率后需重新打开；改拆包参数点“应用配置”即时生效。";
            side.Add(hint);

            body.Add(_logList);
            body.Add(side);
            return body;
        }

        private static Label SectionTitle(string text)
        {
            var label = new Label(text);
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 8f;
            label.style.marginBottom = 2f;
            return label;
        }

        private static Label TextBlock()
        {
            var label = new Label(string.Empty);
            label.style.fontSize = 11;
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private static VisualElement Row(params VisualElement[] items)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;

            foreach (var item in items)
            {
                if (item == null) continue;
                item.style.marginRight = 6f;
                row.Add(item);
            }

            return row;
        }

        private VisualElement MakeLogItem()
        {
            var label = new Label();
            label.style.fontSize = 11;
            label.style.unityFontStyleAndWeight = FontStyle.Normal;
            label.style.paddingLeft = 4f;
            return label;
        }

        private void BindLogItem(VisualElement element, int index)
        {
            if (!(element is Label label)) return;
            if (index < 0 || index >= _entries.Count) return;

            var entry = _entries[index];
            label.text = entry.ToDisplay();
            label.style.color = entry.Kind switch
            {
                LogKind.Sent => new Color(0.42f, 0.72f, 1f),
                LogKind.Received => new Color(0.36f, 0.88f, 0.76f),
                LogKind.Fault => new Color(1f, 0.45f, 0.42f),
                _ => new Color(0.72f, 0.75f, 0.80f)
            };
        }

        // ------------------------------------------------------------ actions

        private void ToggleLink()
        {
            if (_link != null && _link.IsOpen)
            {
                CloseLink();
                RefreshAll();
                return;
            }

            ApplySettingsFromControls();

            if (!_settings.Validate(out var error))
            {
                EditorUtility.DisplayDialog("串口参数有误", error, "知道了");
                return;
            }

            if (!_frameConfig.Validate(out error))
            {
                EditorUtility.DisplayDialog("拆包参数有误", error, "知道了");
                return;
            }

            _link?.Dispose();
            _link = new SerialLink(_settings, _frameConfig);
            _link.Faulted += OnFault;

            if (_link.TryOpen(out error))
            {
                AddEntry(LogKind.Info, "已打开 " + _settings.FormatDescription());
            }
            else
            {
                AddEntry(LogKind.Fault, "打开失败：" + error);
                _link.Dispose();
                _link = null;
            }

            RefreshAll();
        }

        private void CloseLink()
        {
            if (_link == null) return;

            _link.Faulted -= OnFault;
            _link.Close();
            _link.Dispose();
            _link = null;
            AddEntry(LogKind.Info, "已关闭");
            RefreshAll();
        }

        private void ApplyFrameConfig()
        {
            if (_modeField != null) _frameConfig.mode = (FrameMode)Mathf.Clamp(_modeField.index, 0, 3);
            if (_checksumField != null) _frameConfig.checksum = (ChecksumKind)Mathf.Clamp(_checksumField.index, 0, 4);

            if (!_frameConfig.Validate(out var error))
            {
                EditorUtility.DisplayDialog("拆包参数有误", error, "知道了");
                return;
            }

            UpdateFrameFieldVisibility();
            _link?.Reconfigure(_frameConfig);
            AddEntry(LogKind.Info, "拆包配置已应用：" + DescribeFrameConfig());
            RefreshAll();
        }

        private void SendOnce()
        {
            if (_link == null || !_link.IsOpen)
            {
                AddEntry(LogKind.Fault, "串口未打开，无法发送");
                RefreshAll();
                return;
            }

            if (!SerialConvert.TryHexToBytes(_sendField.value, out var payload, out var error))
            {
                AddEntry(LogKind.Fault, "发送内容无法解析：" + error);
                RefreshAll();
                return;
            }

            var kind = (ChecksumKind)Mathf.Clamp(_sendChecksumField.index, 0, 4);
            try
            {
                _link.Send(payload, kind, _frameConfig.checksumLittleEndian);
                AddEntry(LogKind.Sent, SerialConvert.BytesToHex(payload) + (kind == ChecksumKind.None ? string.Empty : "  + " + kind));
            }
            catch (Exception e)
            {
                AddEntry(LogKind.Fault, "发送失败：" + e.Message);
            }

            RefreshAll();
        }

        private void ClearLog()
        {
            _entries.Clear();
            _logList?.Rebuild();
        }

        private void ResetCounters()
        {
            _link?.Statistics.Reset();
            RefreshAll();
        }

        private void RefreshNow()
        {
            RebuildPortList();
            if (_portField != null) _portField.choices = new List<string>(_ports);
            RefreshAll();
        }

        private void RebuildPortList()
        {
            _lastPortNames = _ports;
            _ports = SerialPortRegistry.GetPortNames();
            _nextPortScan = EditorApplication.timeSinceStartup + 2.0;
        }

        private void OnDelimiterChanged(ChangeEvent<string> evt)
        {
            if (SerialConvert.TryHexToBytes(evt.newValue, out var bytes, out var error) && bytes.Length > 0)
            {
                _frameConfig.delimiter = bytes;
            }
            else
            {
                AddEntry(LogKind.Fault, "分隔符无效：" + error);
            }
        }

        private void OnHeaderChanged(ChangeEvent<string> evt)
        {
            if (SerialConvert.TryHexToBytes(evt.newValue, out var bytes, out var error) && bytes.Length > 0)
            {
                _frameConfig.header = bytes;
            }
            else
            {
                AddEntry(LogKind.Fault, "包头无效：" + error);
            }
        }

        private void OnFault(SerialLink link, SerialLinkFault fault)
        {
            AddEntry(LogKind.Fault, fault.ToString());
        }

        // -------------------------------------------------------------- loop

        private void OnEditorUpdate()
        {
            if (_link != null && _link.IsOpen)
            {
                _drainBuffer.Clear();
                var count = _link.Drain(_drainBuffer, 512);
                if (count > 0)
                {
                    for (var i = 0; i < _drainBuffer.Count; i++) LogFrame(_drainBuffer[i]);
                    if (_autoScroll && _logList != null) _logList.ScrollToItem(_entries.Count - 1);
                }
            }

            if (EditorApplication.timeSinceStartup >= _nextPortScan)
            {
                var names = SerialPortRegistry.GetPortNames();
                if (!SamePorts(names, _lastPortNames))
                {
                    _ports = names;
                    _lastPortNames = names;
                    if (_portField != null) _portField.choices = new List<string>(_ports);
                }

                _nextPortScan = EditorApplication.timeSinceStartup + 2.0;
            }

            if (EditorApplication.timeSinceStartup < _nextRefresh) return;
            _nextRefresh = EditorApplication.timeSinceStartup + RefreshInterval;
            RefreshStatus();
        }

        private void LogFrame(SerialFrame frame)
        {
            AddEntry(LogKind.Received, "#" + frame.Sequence + "  " + frame.Length + "B  " + frame.ToHex());

            if (_previewLabel != null)
            {
                var hex = frame.ToHex();
                var compact = SerialConvert.BytesToHexCompact(frame.Data, 0, frame.Length);
                var text = frame.ToText(_settings.encoding);
                var builder = new StringBuilder();
                builder.AppendLine("#" + frame.Sequence + "  " + frame.Length + " 字节  " + frame.TimestampTicks + " ticks");
                builder.AppendLine();
                builder.AppendLine(hex);
                builder.AppendLine();
                builder.AppendLine("紧凑：" + compact);
                builder.AppendLine("文本：" + (string.IsNullOrEmpty(text) ? "（空）" : text));
                _previewLabel.text = builder.ToString();
            }
        }

        private void AddEntry(LogKind kind, string text)
        {
            _entries.Add(new LogEntry
            {
                Time = DateTime.Now.ToString("HH:mm:ss.fff"),
                Kind = kind,
                Text = text
            });

            while (_entries.Count > MaxEntries) _entries.RemoveAt(0);
            _logList?.Rebuild();
        }

        // ------------------------------------------------------------ status

        private void RefreshAll()
        {
            SyncControlsFromConfig();
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            var open = _link != null && _link.IsOpen;

            if (_stateLabel != null)
            {
                _stateLabel.text = open ? "已连接 · " + _settings.FormatDescription() : "未连接";
                _stateLabel.style.color = open ? new Color(0.36f, 0.88f, 0.76f) : new Color(0.72f, 0.75f, 0.80f);
            }

            if (_openButton != null) _openButton.text = open ? "关闭" : "打开";

            if (_statsLabel == null) return;

            var stats = _link != null ? _link.Statistics : null;
            if (stats == null)
            {
                _statsLabel.text = "收 0B / 0 帧\n发 0B\n丢弃 0B · 溢出 0 · 异常 0";
                _pendingLabel.text = "拆包缓存 0B";
                return;
            }

            _statsLabel.text =
                "收 " + stats.BytesReceived + "B / " + stats.FramesReceived + " 帧\n" +
                "发 " + stats.BytesSent + "B\n" +
                "丢弃 " + stats.DiscardedBytes + "B · 溢出 " + stats.DroppedFrames + " 帧\n" +
                "校验失败 " + stats.ChecksumFailures + " · 异常 " + stats.Faults;

            _pendingLabel.text = "拆包缓存 " + (_link != null ? _link.PendingBytes : 0) + "B · 队列 " +
                                 (_link != null ? _link.PendingFrames : 0) + " 帧";
        }

        private void SyncControlsFromConfig()
        {
            if (_modeField != null) _modeField.SetValueWithoutNotify(_frameConfig.mode.ToString());
            if (_checksumField != null) _checksumField.SetValueWithoutNotify(_frameConfig.checksum.ToString());
            if (_sendChecksumField != null && _sendChecksumField.index < 0) _sendChecksumField.index = 0;
            if (_portField != null && _portField.index < 0 && _ports.Length > 0) _portField.index = 0;
            UpdateFrameFieldVisibility();
        }

        private void UpdateFrameFieldVisibility()
        {
            if (_delimiterRow == null) return;

            var mode = _frameConfig.mode;
            _delimiterRow.style.display = mode == FrameMode.Delimiter ? DisplayStyle.Flex : DisplayStyle.None;
            _headerRow.style.display = mode == FrameMode.HeaderLength ? DisplayStyle.Flex : DisplayStyle.None;
            _fixedLengthRow.style.display = mode == FrameMode.FixedLength ? DisplayStyle.Flex : DisplayStyle.None;
            _lengthRow.style.display = mode == FrameMode.HeaderLength ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ApplySettingsFromControls()
        {
            _settings.baudRate = _baudField != null ? Mathf.Max(1, _baudField.value) : _settings.baudRate;
            _settings.dataBits = _dataBitsField != null ? Mathf.Clamp(_dataBitsField.value, 5, 8) : _settings.dataBits;
            _settings.parity = _parityField != null ? (SerialParity)Mathf.Clamp(_parityField.index, 0, 4) : _settings.parity;
            _settings.stopBits = _stopBitsField != null ? (SerialStopBits)Mathf.Clamp(_stopBitsField.index, 0, 2) : _settings.stopBits;

            if (_portField != null && !string.IsNullOrEmpty(_portField.value)) _settings.portName = _portField.value;
        }

        private string DescribeFrameConfig()
        {
            switch (_frameConfig.mode)
            {
                case FrameMode.Delimiter:
                    return "分隔符拆包 " + SerialConvert.BytesToHex(_frameConfig.delimiter);
                case FrameMode.FixedLength:
                    return "定长拆包 " + _frameConfig.fixedLength + " 字节";
                case FrameMode.HeaderLength:
                    return "包头+长度拆包 包头 " + SerialConvert.BytesToHex(_frameConfig.header) +
                           " 长度字段偏移 " + _frameConfig.lengthFieldOffset + " 长度 " + _frameConfig.lengthFieldSize + " 字节";
                default:
                    return "原始数据（每段读取即一帧）";
            }
        }

        // ------------------------------------------------------------- utils

        private static List<string> EnumNames<T>() where T : Enum
        {
            return new List<string>(Enum.GetNames(typeof(T)));
        }

        private static bool SamePorts(string[] a, string[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }
    }
}
