using System.Collections.Generic;
using DreemurrStudio.SerialPortSystem.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DreemurrStudio.SerialPortSystem.DEMO
{
    /// <summary>
    /// 串口演示场景的界面驱动：A 口与 B 口各一条链路，A 发 B 收、B 发 A 收，
    /// 用来验证拆包、收发与统计。场景由 Tests/Editor/SerialPortDemoSceneBuilder.cs 生成。
    /// </summary>
    public class SerialPortDemoPresenter : MonoBehaviour
    {
        private const int MaxLogLines = 11;
        private const string SamplePayload = "A0 01 02 03";

        [Header("设备")]
        public SerialPortDevice deviceA;
        public SerialPortDevice deviceB;

        [Header("A 口文本")]
        public TMP_Text stateA;
        public TMP_Text portA;
        public TMP_Text statsA;
        public TMP_Text configA;
        public TMP_Text lastA;

        [Header("B 口文本")]
        public TMP_Text stateB;
        public TMP_Text portB;
        public TMP_Text statsB;
        public TMP_Text configB;
        public TMP_Text lastB;

        [Header("公共文本")]
        public TMP_Text logText;
        public TMP_Text hintText;

        [Header("按钮")]
        public Button openAButton;
        public Button openBButton;
        public Button sendAButton;
        public Button sendBButton;
        public Button clearButton;

        private readonly Queue<string> _log = new Queue<string>();
        private float _nextRefresh;
        private int _sentA;
        private int _sentB;

        private void Awake()
        {
            if (openAButton != null) openAButton.onClick.AddListener(() => Toggle(deviceA));
            if (openBButton != null) openBButton.onClick.AddListener(() => Toggle(deviceB));
            if (sendAButton != null) sendAButton.onClick.AddListener(() => Send(deviceA, "A"));
            if (sendBButton != null) sendBButton.onClick.AddListener(() => Send(deviceB, "B"));
            if (clearButton != null) clearButton.onClick.AddListener(ClearLog);
        }

        private void OnEnable()
        {
            if (deviceA != null) deviceA.FrameReceived += OnFrameA;
            if (deviceB != null) deviceB.FrameReceived += OnFrameB;
        }

        private void OnDisable()
        {
            if (deviceA != null) deviceA.FrameReceived -= OnFrameA;
            if (deviceB != null) deviceB.FrameReceived -= OnFrameB;
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.1f;
            Refresh();
        }

        private void Toggle(SerialPortDevice device)
        {
            if (device == null) return;

            if (device.IsOpen)
            {
                device.Close();
                Push("关闭 " + device.Settings.portName);
            }
            else if (device.Open())
            {
                Push("打开 " + device.Settings.FormatDescription());
            }
            else
            {
                Push("打开 " + device.Settings.portName + " 失败：" +
                     (device.Link != null ? device.Link.LastError : "未知错误"));
            }

            Refresh();
        }

        private void Send(SerialPortDevice device, string tag)
        {
            if (device == null) return;

            if (!device.IsOpen)
            {
                Push(tag + " 未打开，无法发送");
                return;
            }

            device.SendHex(SamplePayload);
            if (tag == "A") _sentA++; else _sentB++;
            Push(tag + " 发送 " + SamplePayload);
            Refresh();
        }

        private void OnFrameA(SerialFrame frame) => Push("A 收到 " + Describe(frame));
        private void OnFrameB(SerialFrame frame) => Push("B 收到 " + Describe(frame));

        private void ClearLog()
        {
            _log.Clear();
            if (logText != null) logText.text = string.Empty;
        }

        private void Push(string line)
        {
            _log.Enqueue(line);
            while (_log.Count > MaxLogLines) _log.Dequeue();
            if (logText != null) logText.text = string.Join("\n", _log);
        }

        private void Refresh()
        {
            RefreshSide(deviceA, stateA, portA, statsA, configA, lastA, openAButton, "A", _sentA, "打开 A", "关闭 A");
            RefreshSide(deviceB, stateB, portB, statsB, configB, lastB, openBButton, "B", _sentB, "打开 B", "关闭 B");

            if (hintText != null)
            {
                var ready = deviceA != null && deviceA.IsOpen && deviceB != null && deviceB.IsOpen;
                hintText.text = ready
                    ? "两个口都已打开，点任意一侧的「发送」即可看到对端收包；两个串口需是互通的一对（虚拟串口对或硬件回环）"
                    : "点「打开 A / 打开 B」连接串口；端口名在场景里两个 SerialPortDevice 的 Settings 中修改";
                hintText.color = ready ? new Color(0.30f, 0.88f, 0.76f) : new Color(0.55f, 0.60f, 0.68f);
            }
        }

        private static void RefreshSide(SerialPortDevice device, TMP_Text stateText, TMP_Text portText,
            TMP_Text statsText, TMP_Text configText, TMP_Text lastText, Button openButton, string tag, int sent,
            string openLabel, string closeLabel)
        {
            if (device == null) return;

            var settings = device.Settings;
            var open = device.IsOpen;

            if (stateText != null)
            {
                stateText.text = open ? "已连接" : "未连接";
                stateText.color = open ? new Color(0.30f, 0.88f, 0.76f) : new Color(0.55f, 0.60f, 0.68f);
            }

            if (portText != null) portText.text = settings.FormatDescription();

            if (statsText != null)
            {
                var s = device.Statistics;
                if (s == null)
                {
                    statsText.text = "收 0B / 0 帧\n发 0B（0 次）\n丢弃 0B · 溢出 0 · 异常 0";
                }
                else
                {
                    statsText.text = "收 " + s.BytesReceived + "B / " + s.FramesReceived + " 帧\n" +
                                     "发 " + s.BytesSent + "B（" + sent + " 次）\n" +
                                     "丢弃 " + s.DiscardedBytes + "B · 溢出 " + s.DroppedFrames + " · 异常 " + s.Faults;
                }
            }

            if (configText != null)
            {
                var frame = device.FrameConfig;
                var mode = frame != null ? frame.mode.ToString() : "Raw";
                var checksum = frame != null ? frame.checksum.ToString() : "None";
                configText.text = "拆包 " + mode + " · 校验 " + checksum + " · 读超时 " + settings.readTimeout + " ms";
            }

            if (lastText != null)
            {
                var pending = device.Link != null ? device.Link.PendingBytes : 0;
                lastText.text = "拆包缓存 " + pending + "B · 队列 " + (device.Link != null ? device.Link.PendingFrames : 0) + " 帧";
            }

            if (openButton != null)
            {
                var label = openButton.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = open ? closeLabel : openLabel;
            }
        }

        private static string Describe(SerialFrame frame)
        {
            var hex = frame.ToHex();
            if (hex.Length > 44) hex = hex.Substring(0, 44) + " …";
            return "#" + frame.Sequence + "  " + frame.Length + "B  " + hex;
        }
    }
}
