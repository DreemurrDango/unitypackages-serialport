#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using DreemurrStudio.Core;

namespace DreemurrStudio.SerialPortSystem.UsbHid
{
    /// <summary>
    /// 把 HidDevice 包成 MonoBehaviour：自动打开、自动切回主线程派发。
    /// 适用于读卡器、灯带控制器这类「报告式」USB 设备；需要热插拔检测时轮询 <see cref="Rescan"/>。
    /// </summary>
    [AddComponentMenu("DreemurrStudio/USB HID 设备 (HID Device)")]
    public class HidDeviceBehaviour : MonoBehaviour
    {
        [Header("设备匹配（全填 0 表示按序号取第一个）")]
        [SerializeField] private ushort vendorId;
        [SerializeField] private ushort productId;
        [SerializeField] private string productKeyword = string.Empty;
        [Tooltip("按上面条件筛出多个设备时取第几个")]
        [SerializeField] private int deviceIndex;

        [Header("行为")]
        [SerializeField] private bool autoOpen = true;
        [SerializeField] private bool logReports = false;
        [SerializeField] private bool logErrors = true;

        [Header("UnityEvent")]
        [Tooltip("(十六进制报告内容)")]
        [SerializeField] private UnityEvent<string> onReport = new UnityEvent<string>();
        [SerializeField] private UnityEvent<string> onFault = new UnityEvent<string>();

        private readonly Queue<byte[]> _pending = new Queue<byte[]>();
        private HidDevice _device;

        public HidDevice Device => _device;
        public bool IsOpen => _device != null && _device.IsOpen;
        public HidDeviceInfo Info => _device?.Info;

        /// <summary>收到一个输入报告（主线程）。</summary>
        public event Action<byte[]> ReportReceived;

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
            Close();
        }

        private void Update()
        {
            if (_pending.Count == 0) return;

            while (_pending.Count > 0)
            {
                var report = _pending.Dequeue();
                if (logReports) Debug.Log($"[HID] 收 {SerialPortSystem.Core.SerialConvert.BytesToHex(report)}");
                ReportReceived?.Invoke(report);
                onReport?.Invoke(SerialPortSystem.Core.SerialConvert.BytesToHex(report));
            }
        }

        public bool Open()
        {
            if (IsOpen) return true;

            var candidates = HidManager.Enumerate();
            var matches = new List<HidDeviceInfo>();
            foreach (var candidate in candidates)
            {
                if (vendorId != 0 && candidate.VendorId != vendorId) continue;
                if (productId != 0 && candidate.ProductId != productId) continue;
                if (!string.IsNullOrEmpty(productKeyword) &&
                    candidate.DisplayName.IndexOf(productKeyword, StringComparison.OrdinalIgnoreCase) < 0) continue;
                matches.Add(candidate);
            }

            if (matches.Count == 0)
            {
                Fail($"没有匹配到 HID 设备（VID {vendorId:X4} PID {productId:X4}）");
                return false;
            }

            var index = Mathf.Clamp(deviceIndex, 0, matches.Count - 1);
            var device = HidDevice.Open(matches[index], out var error);
            if (device == null)
            {
                Fail(error);
                return false;
            }

            device.ReportReceived += OnReportFromThread;
            device.Faulted += OnFaultFromThread;
            device.StartReading();
            _device = device;
            Debug.Log($"[HID] 已打开 {device.Info}");
            return true;
        }

        public void Close()
        {
            var device = _device;
            _device = null;
            if (device == null) return;

            device.ReportReceived -= OnReportFromThread;
            device.Faulted -= OnFaultFromThread;
            device.Dispose();
            _pending.Clear();
        }

        /// <summary>重新枚举并打开（插拔后调用）。</summary>
        public void Rescan()
        {
            Close();
            Open();
        }

        /// <summary>写输出报告，首字节为 Report ID（无编号设备填 0）。</summary>
        public bool Write(byte[] report)
        {
            if (_device == null) return false;
            return _device.Write(report);
        }

        public bool WriteHex(string hex)
        {
            try
            {
                return Write(SerialPortSystem.Core.SerialConvert.HexToBytes(hex));
            }
            catch (FormatException ex)
            {
                Fail(ex.Message);
                return false;
            }
        }

        /// <summary>列出当前所有 HID 设备，便于在 Inspector 里核对 VID/PID。</summary>
        public static string DescribeAll()
        {
            var all = HidManager.Enumerate();
            var builder = new System.Text.StringBuilder();
            foreach (var device in all) builder.AppendLine(device.ToString());
            return builder.ToString();
        }

        private void OnReportFromThread(byte[] report)
        {
            var dispatcher = UnityMainThreadDispatcher.Instance(false, true);
            if (dispatcher != null)
            {
                dispatcher.Enqueue(() => Enqueue(report));
                return;
            }

            // 没有调度器（例如纯逻辑测试）时直接入队，由 Update 在主线程消费。
            Enqueue(report);
        }

        private void Enqueue(byte[] report)
        {
            // 积压过多说明主线程卡住，丢掉最旧的报告避免内存增长。
            while (_pending.Count >= 256) _pending.Dequeue();
            _pending.Enqueue(report);
        }

        private void OnFaultFromThread(string message, Exception exception)
        {
            var dispatcher = UnityMainThreadDispatcher.Instance(false, true);
            if (dispatcher != null) dispatcher.Enqueue(() => Fail(message));
            else Fail(message);
        }

        private void Fail(string message)
        {
            if (logErrors) Debug.LogError($"[HID] {message}");
            onFault?.Invoke(message ?? string.Empty);
        }
    }
}

#endif
