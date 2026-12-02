using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Text;
using System.Threading;
using DreemurrStudio.SerialPortSystem.Core;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem.DEMO
{
    /// <summary>
    /// 远端设备模拟器：直接打开另一个串口（默认 COM8），像真实设备一样回数据。
    /// 演示场景里本机设备接 COM7，这台「假设备」接 COM8，两个口在 VSPE 里是一对，互相收发。
    ///
    /// 它的回包逻辑是脚本化的（收到什么回什么、收到 A0 回 A0 01 OK），
    /// 目的是让演示场景不需要插真硬件也能看到完整的收发链路。
    /// </summary>
    public sealed class RemoteDeviceSimulator : MonoBehaviour
    {
        [Tooltip("模拟器占用的串口，要和本机串口是一对（虚拟串口对或硬件回环）。")]
        public string portName = "COM8";

        [Tooltip("波特率，必须与另一端一致。")]
        public int baudRate = 9600;

        [Tooltip("自动应答：收到数据后按下面的规则回包。关闭后只记录收到的数据，不回任何东西。")]
        public bool autoReply = true;

        [Tooltip("每秒额外主动上报几条量表数据（0 表示不主动上报）。用来演示高频数据流。")]
        public int streamHz = 0;

        [Tooltip("启动场景时自动占用端口。演示场景没有「启动模拟设备」按钮，靠它让 COM8 一进 Play 就在线；\n现场没有这一对虚拟串口时关掉即可，不影响事件调试。")]
        public bool autoOpen = true;

        private readonly object _sync = new object();
        private readonly List<byte> _received = new List<byte>();
        private SerialPort _port;
        private Thread _thread;
        private volatile bool _running;
        private long _replyCount;
        private long _streamCount;

        /// <summary>模拟器是否已经占用端口。</summary>
        public bool IsOpen => _port != null && _port.IsOpen;

        /// <summary>累计收到的字节数（用于界面显示）。</summary>
        public long ReceivedBytes
        {
            get { lock (_sync) return _received.Count; }
        }

        /// <summary>累计回包次数。</summary>
        public long ReplyCount => Interlocked.Read(ref _replyCount);

        /// <summary>累计主动上报的帧数。</summary>
        public long StreamCount => Interlocked.Read(ref _streamCount);

        /// <summary>最近一条回包（十六进制），给界面显示。</summary>
        public string LastReply { get; private set; } = string.Empty;

        public bool Open()
        {
            if (IsOpen) return true;
            if (!SerialPortRegistry.TryReserve(portName, this, out var reserveError))
            {
                Debug.LogWarning("[RemoteSim] " + reserveError);
                return false;
            }

            try
            {
                _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 50,
                    WriteTimeout = 500
                };
                _port.Open();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[RemoteSim] 打开 " + portName + " 失败：" + ex.Message);
                Close();
                return false;
            }

            lock (_sync) _received.Clear();
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "RemoteSim " + portName };
            _thread.Start();
            return true;
        }

        public void Close()
        {
            _running = false;
            var thread = _thread;
            _thread = null;
            if (thread != null && thread.IsAlive) thread.Join(400);

            var port = _port;
            _port = null;
            if (port != null)
            {
                try { if (port.IsOpen) port.Close(); } catch (Exception) { }
                try { port.Dispose(); } catch (Exception) { }
            }

            SerialPortRegistry.Release(portName, this);
        }

        private void Start()
        {
            if (autoOpen) Open();
        }

        private void OnDestroy() => Close();

        private void Loop()
        {
            var buffer = new byte[256];
            var lastStream = DateTime.UtcNow;
            var counter = (byte)0;

            while (_running)
            {
                var port = _port;
                if (port == null) break;

                try
                {
                    if (port.BytesToRead > 0)
                    {
                        var n = port.Read(buffer, 0, buffer.Length);
                        if (n > 0)
                        {
                            lock (_sync)
                            {
                                for (var i = 0; i < n; i++) _received.Add(buffer[i]);
                            }
                            if (autoReply) ReplyTo(buffer, n, port);
                        }
                    }
                }
                catch (TimeoutException) { }
                catch (Exception ex)
                {
                    Debug.LogWarning("[RemoteSim] 读写出错，模拟器停止：" + ex.Message);
                    break;
                }

                if (streamHz > 0)
                {
                    var now = DateTime.UtcNow;
                    if ((now - lastStream).TotalMilliseconds >= 1000.0 / Math.Max(1, streamHz))
                    {
                        lastStream = now;
                        counter++;
                        // 模拟一包量表数据：AA 55 + 长度 3 + 载荷 2 字节 + 校验
                        var payload = new byte[] { 0xAA, 0x55, 0x03, counter, 0x01, 0x02 };
                        Write(payload);
                        Interlocked.Increment(ref _streamCount);
                    }
                }

                Thread.Sleep(5);
            }
        }

        private void ReplyTo(byte[] buffer, int count, SerialPort port)
        {
            // 演示用的应答规则：
            // A0 -> 回 A0 01 4F 4B（A0 01 OK）
            // B1 -> 回 B1 05
            // 其它 -> 原样回显
            var head = buffer[0];
            byte[] reply;
            if (head == 0xA0)
            {
                reply = new byte[] { 0xA0, 0x01, 0x4F, 0x4B };
            }
            else if (head == 0xB1)
            {
                reply = new byte[] { 0xB1, 0x05 };
            }
            else
            {
                reply = new byte[count];
                Array.Copy(buffer, reply, count);
            }

            Write(reply);
            Interlocked.Increment(ref _replyCount);
        }

        /// <summary>写出一段原始字节。</summary>
        public void Write(byte[] data)
        {
            var port = _port;
            if (port == null || !port.IsOpen || data == null || data.Length == 0) return;
            try
            {
                port.Write(data, 0, data.Length);
                LastReply = SerialConvert.BytesToHex(data);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[RemoteSim] 写入失败：" + ex.Message);
            }
        }

        /// <summary>按十六进制字符串写出，例如 A0 01。</summary>
        public void WriteHex(string hex)
        {
            try { Write(SerialConvert.HexToBytes(hex)); }
            catch (FormatException ex) { Debug.LogWarning("[RemoteSim] " + ex.Message); }
        }

        /// <summary>主动上报一帧示例数据（界面上「伪造一条上报」按钮用）。</summary>
        public void PushSampleReport()
        {
            Write(new byte[] { 0xAA, 0x55, 0x03, 0x2A, 0x01, 0x02 });
            Interlocked.Increment(ref _streamCount);
        }

        /// <summary>把收到的数据转成十六进制预览。</summary>
        public string DescribeReceived(int maxBytes = 32)
        {
            lock (_sync)
            {
                if (_received.Count == 0) return "（还没收到数据）";
                var n = Math.Min(maxBytes, _received.Count);
                var slice = new byte[n];
                _received.CopyTo(0, slice, 0, n);
                var hex = SerialConvert.BytesToHex(slice);
                return _received.Count > n ? hex + " …（共 " + _received.Count + "B）" : hex;
            }
        }
    }
}
