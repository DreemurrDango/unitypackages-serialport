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
    /// 左边选端口与参数、开关串口；中间是接收区（十六进制 / 文本、自动断帧、时间戳）；右边是发送区（十六进制、校验码、定时发送）。
    /// 场景由 Tests/Editor/SerialPortDemoSceneBuilder.cs 生成。
    /// </summary>
    public class SerialPortDemoPresenter : MonoBehaviour
    {
        private const int MaxLogLines = 200;
        private const int MaxSendLines = 4;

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
        public TMP_Text receiveText;
        public TMP_Text receiveCounterText;
        public Toggle hexViewToggle;
        public Toggle timestampToggle;
        public TMP_InputField breakInput;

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
        public Button simPushButton;
        public Button simToggleButton;

        private readonly StringBuilder _log = new StringBuilder();
        private readonly List<string> _lines = new List<string>();
        private float _nextRefresh;
        private float _nextAutoSend;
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
            if (simPushButton != null) simPushButton.onClick.AddListener(PushSampleFrame);
            if (simToggleButton != null) simToggleButton.onClick.AddListener(ToggleSimulator);

            if (sendInput != null) sendInput.onSubmit.AddListener(_ => SendOnce());
            if (portDropdown != null) portDropdown.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (autoNameToggle != null) autoNameToggle.onValueChanged.AddListener(_ => ApplyPortSettings());
            if (breakInput != null) breakInput.onEndEdit.AddListener(_ => ApplyFrameSettings());
        }

        private void OnEnable()
        {
            if (device != null) device.FrameReceived += OnFrame;
        }

        private void OnDisable()
        {
            if (device != null) device.FrameReceived -= OnFrame;
        }

        private void Start()
        {
            RefreshPortChoices();
            SyncControlsFromSettings();
            Refresh(true);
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

        /// <summary>启动 / 关闭模拟远端设备。</summary>
        public void ToggleSimulator()
        {
            if (simulator == null)
            {
                Push("场景里没有挂 RemoteDeviceSimulator", new Color(1f, 0.71f, 0.28f));
                return;
            }

            if (simulator.IsOpen)
            {
                simulator.Close();
                Push("模拟设备 " + simulator.portName + " 已关闭", new Color(1f, 0.71f, 0.28f));
            }
            else
            {
                simulator.Open();
                Push(simulator.IsOpen
                        ? "模拟设备 " + simulator.portName + " 已上线"
                        : "模拟设备 " + simulator.portName + " 打不开（端口可能被占用）",
                    simulator.IsOpen ? new Color(0.30f, 0.88f, 0.76f) : new Color(1f, 0.45f, 0.45f));
            }

            Refresh(true);
        }

        /// <summary>让模拟设备主动发一帧，用来验证「只收不发」的链路。</summary>
        public void PushSampleFrame()
        {
            if (simulator == null || !simulator.IsOpen)
            {
                Push("先启动模拟设备再让它发帧", new Color(1f, 0.71f, 0.28f));
                return;
            }

            simulator.PushSampleReport();
            Push("模拟设备主动发帧：" + simulator.LastReply, new Color(0.45f, 0.72f, 1f));
        }

        private void TogglePort()
        {
            if (device == null) return;

            ApplyFrameSettings();

            if (device.IsOpen)
            {
                device.Close();
                Push("关闭 " + device.Settings.portName, new Color(1f, 0.71f, 0.28f));
            }
            else
            {
                ApplyPortSettings();
                device.Rebuild();
                if (device.Open())
                {
                    Push("打开 " + device.Settings.FormatDescription(), new Color(0.30f, 0.88f, 0.76f));
                }
                else
                {
                    Push("打开 " + device.Settings.portName + " 失败：" +
                         (device.Link != null ? device.Link.LastError : "未知错误"), new Color(1f, 0.45f, 0.45f));
                }
            }

            Refresh(true);
        }

        private void SendOnce()
        {
            if (device == null)
            {
                Push("没有绑定串口设备", new Color(1f, 0.45f, 0.45f));
                return;
            }

            if (!device.IsOpen)
            {
                Push("串口未打开，点左侧「打开串口」后再发", new Color(1f, 0.71f, 0.28f));
                return;
            }

            byte[] payload;
            try
            {
                payload = BuildPayload(out var error);
                if (error != null)
                {
                    Push(error, new Color(1f, 0.45f, 0.45f));
                    return;
                }
            }
            catch (FormatException ex)
            {
                Push(ex.Message, new Color(1f, 0.45f, 0.45f));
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
                Push("发送失败：" + ex.Message, new Color(1f, 0.45f, 0.45f));
                return;
            }

            var full = Checksums.Append(payload, kind, device.FrameConfig.checksumLittleEndian);
            _sentCount++;
            _sentBytes += full.Length;
            Push("发 " + full.Length + "B  " + SerialConvert.BytesToHex(full), new Color(0.45f, 0.72f, 1f));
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

            var stamp = string.Empty;
            if (timestampToggle != null && timestampToggle.isOn)
            {
                stamp = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] ";
            }

            Push(stamp + "收 " + frame.Length + "B  " + body, new Color(0.30f, 0.88f, 0.76f));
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
                statusText.color = open ? new Color(0.30f, 0.88f, 0.76f) : new Color(0.55f, 0.60f, 0.68f);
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
                receiveCounterText.text = "收 " + _receivedBytes + " B  ·  发 " + _sentBytes + " B";
            }

            if (simText != null && simulator != null)
            {
                simText.text = simulator.IsOpen
                    ? "模拟设备 " + simulator.portName + " 在线 · 已回包 " + simulator.ReplyCount + " 次"
                    : "模拟设备 " + simulator.portName + " 未启动";
                simText.color = simulator.IsOpen ? new Color(0.30f, 0.88f, 0.76f) : new Color(0.55f, 0.60f, 0.68f);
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
                    ? "已连接。在右侧输入 A0 01 02 03 后回车或点「发送」，模拟设备会回 A0 01 4F 4B；把拆包模式改成「包头+长度」再发 AA 55 03 2A 01 02 可看到分帧。"
                    : "1. 不确定串口号就勾选「自动匹配」；\n2. 点「打开串口」；\n3. 右侧输入要发的内容后回车。\n设备端接 COM7，模拟设备占 COM8。";
            }

            if (immediate) RepaintLog();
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
            _lines.Clear();
            _log.Clear();
            RepaintLog();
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

        private void Push(string line, Color color)
        {
            _lines.Add(line);
            while (_lines.Count > MaxLogLines) _lines.RemoveAt(0);
            RepaintLog();
        }

        private void RepaintLog()
        {
            if (receiveText == null) return;

            _log.Clear();
            var start = Math.Max(0, _lines.Count - 30);
            for (var i = start; i < _lines.Count; i++)
            {
                _log.Append(_lines[i]);
                if (i < _lines.Count - 1) _log.Append('\n');
            }
            receiveText.text = _log.ToString();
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
