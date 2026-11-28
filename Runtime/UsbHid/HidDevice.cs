#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN

using System;
using System.Threading;

namespace DreemurrStudio.SerialPortSystem.UsbHid
{
    /// <summary>
    /// 一个已打开的 HID 设备。读取用后台线程阻塞 ReadFile，回调通过 ReadLoop 里直接触发，
    /// 上层（HidDeviceBehaviour）负责切回主线程。
    /// </summary>
    public sealed class HidDevice : IDisposable
    {
        private readonly object _sync = new object();
        private IntPtr _handle;
        private Thread _readThread;
        private volatile bool _running;
        private bool _disposed;

        public HidDeviceInfo Info { get; }

        /// <summary>输入报告长度（含 Report ID），缓冲区按这个长度分配。</summary>
        public int InputReportLength { get; }

        public int OutputReportLength { get; }

        public bool IsOpen => _running && !HidNative.IsInvalidHandle(_handle);

        /// <summary>读到一个完整输入报告（在后台线程触发）。</summary>
        public event Action<byte[]> ReportReceived;

        public event Action<string, Exception> Faulted;

        public long ReportsReceived { get; private set; }

        private HidDevice(HidDeviceInfo info)
        {
            Info = info;
            InputReportLength = Math.Max(1, info.InputReportLength);
            OutputReportLength = Math.Max(1, info.OutputReportLength);
        }

        /// <summary>按枚举结果打开设备；失败返回 null 并输出错误。</summary>
        public static HidDevice Open(HidDeviceInfo info, out string error)
        {
            error = null;
            if (info == null || !info.IsValid)
            {
                error = "设备信息无效";
                return null;
            }

            var handle = HidNative.CreateFile(
                info.Path,
                HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
                IntPtr.Zero,
                HidNative.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (HidNative.IsInvalidHandle(handle))
            {
                error = $"打开 HID 设备失败（Win32 错误 {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}）";
                return null;
            }

            // 默认只缓存 32 个输入报告，高频设备容易丢包，这里放大到 256。
            HidNative.HidD_SetNumInputBuffers(handle, 256);

            var device = new HidDevice(info) { _handle = handle };
            return device;
        }

        /// <summary>启动后台读取线程。</summary>
        public void StartReading()
        {
            if (_running) return;
            _running = true;
            _readThread = new Thread(ReadLoop) { IsBackground = true, Name = "HidDevice " + Info.DisplayName };
            _readThread.Start();
        }

        public void StopReading()
        {
            _running = false;
            var thread = _readThread;
            _readThread = null;
            if (thread != null && thread.IsAlive)
            {
                try { HidNative.CancelIo(_handle); } catch (Exception) { /* 取消挂起读，让线程退出 */ }
                thread.Join(300);
            }
        }

        /// <summary>
        /// 写一个输出报告。buffer 的第一个字节是 Report ID（没有编号的设备填 0）。
        /// </summary>
        public bool Write(byte[] report)
        {
            if (report == null || report.Length == 0) return false;
            if (!IsOpen)
            {
                Faulted?.Invoke("设备未打开", null);
                return false;
            }

            var buffer = report;
            if (report.Length != OutputReportLength)
            {
                // Windows 要求 WriteFile 的长度与报告长度严格一致，不足补 0，超出截断。
                buffer = new byte[OutputReportLength];
                Array.Copy(report, buffer, Math.Min(report.Length, OutputReportLength));
            }

            lock (_sync)
            {
                if (!HidNative.WriteFile(_handle, buffer, buffer.Length, out var written, IntPtr.Zero) || written != buffer.Length)
                {
                    Faulted?.Invoke($"写 HID 报告失败（Win32 错误 {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}）", null);
                    return false;
                }
            }
            return true;
        }

        /// <summary>读一次特性报告（同步）。</summary>
        public byte[] GetFeature(byte[] request)
        {
            if (!IsOpen || request == null) return null;
            var buffer = new byte[Math.Max(request.Length, Info.FeatureReportLength)];
            Array.Copy(request, buffer, request.Length);
            lock (_sync)
            {
                return HidNative.HidD_GetFeature(_handle, buffer, buffer.Length) ? buffer : null;
            }
        }

        /// <summary>写特性报告（同步）。</summary>
        public bool SetFeature(byte[] report)
        {
            if (!IsOpen || report == null) return false;
            var buffer = new byte[Math.Max(report.Length, Info.FeatureReportLength)];
            Array.Copy(report, buffer, report.Length);
            lock (_sync) return HidNative.HidD_SetFeature(_handle, buffer, buffer.Length);
        }

        private void ReadLoop()
        {
            var buffer = new byte[InputReportLength];
            while (_running)
            {
                if (!HidNative.ReadFile(_handle, buffer, buffer.Length, out var read, IntPtr.Zero))
                {
                    if (!_running) break;
                    var code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                    // 995 = ERROR_OPERATION_ABORTED（我们主动取消），属于正常退出。
                    if (code == 995) break;
                    Faulted?.Invoke($"读 HID 报告失败（Win32 错误 {code}）", null);
                    Thread.Sleep(50);
                    continue;
                }

                if (read <= 0) continue;

                var copy = new byte[read];
                Array.Copy(buffer, copy, read);
                ReportsReceived++;
                ReportReceived?.Invoke(copy);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopReading();
            if (!HidNative.IsInvalidHandle(_handle))
            {
                HidNative.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
            ReportReceived = null;
            Faulted = null;
        }
    }
}

#endif
