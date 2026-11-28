#if UNITY_STANDALONE || UNITY_EDITOR

using System;
using System.IO.Ports;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 基于 .NET System.IO.Ports 的传输实现，取代旧的 cnCommWrapper 原生 DLL。
    /// 只负责搬运字节，「什么时候读」由 SerialLink 的读线程决定。
    /// </summary>
    public sealed class DotNetSerialTransport : ISerialTransport
    {
        private readonly SerialPortSettings _settings;
        private SerialPort _port;

        public DotNetSerialTransport(SerialPortSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public bool IsOpen => _port != null && _port.IsOpen;

        public string Description => _settings.FormatDescription();

        public int BytesToRead => _port != null && _port.IsOpen ? SafeBytesToRead() : 0;

        public void Open()
        {
            if (IsOpen) return;

            if (!_settings.Validate(out var error))
                throw new ArgumentException(error, nameof(_settings));

            var port = new SerialPort(
                _settings.portName,
                _settings.baudRate,
                ToParity(_settings.parity),
                _settings.dataBits,
                ToStopBits(_settings.stopBits))
            {
                Handshake = ToHandshake(_settings.handshake),
                DtrEnable = _settings.dtrEnable,
                RtsEnable = _settings.rtsEnable,
                ReadTimeout = _settings.readTimeout,
                WriteTimeout = _settings.writeTimeout,
                ReadBufferSize = _settings.readBufferSize,
                WriteBufferSize = _settings.writeBufferSize
            };

            try
            {
                port.Open();
            }
            catch (Exception)
            {
                try { port.Dispose(); } catch { /* 关闭失败不应掩盖原始异常 */ }
                throw;
            }

            _port = port;
        }

        public void Close()
        {
            var port = _port;
            _port = null;
            if (port == null) return;
            try
            {
                if (port.IsOpen) port.Close();
            }
            catch (Exception)
            {
                // 设备已拔出时 Close 会抛异常，此处忽略，最终由 Dispose 兜底。
            }
            finally
            {
                try { port.Dispose(); } catch { /* ignore */ }
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            var port = _port;
            if (port == null || !port.IsOpen) return 0;
            try
            {
                return port.Read(buffer, offset, count);
            }
            catch (TimeoutException)
            {
                // 读取超时是正常路径：让读线程回到循环顶部检查退出标志。
                return 0;
            }
        }

        public void Write(byte[] buffer, int offset, int count)
        {
            var port = _port;
            if (port == null || !port.IsOpen)
                throw new InvalidOperationException("串口尚未打开，无法写入");
            if (buffer == null || count <= 0) return;
            port.Write(buffer, offset, count);
        }

        public void DiscardBuffers()
        {
            var port = _port;
            if (port == null || !port.IsOpen) return;
            try
            {
                port.DiscardInBuffer();
                port.DiscardOutBuffer();
            }
            catch (Exception)
            {
                // 部分虚拟串口驱动不支持 Discard，忽略即可。
            }
        }

        public void Dispose() => Close();

        private int SafeBytesToRead()
        {
            try { return _port.BytesToRead; }
            catch (Exception) { return 0; }
        }

        internal static Parity ToParity(SerialParity parity)
        {
            switch (parity)
            {
                case SerialParity.Odd: return Parity.Odd;
                case SerialParity.Even: return Parity.Even;
                case SerialParity.Mark: return Parity.Mark;
                case SerialParity.Space: return Parity.Space;
                default: return Parity.None;
            }
        }

        internal static StopBits ToStopBits(SerialStopBits stopBits)
        {
            switch (stopBits)
            {
                case SerialStopBits.OnePointFive: return StopBits.OnePointFive;
                case SerialStopBits.Two: return StopBits.Two;
                default: return StopBits.One;
            }
        }

        internal static Handshake ToHandshake(SerialHandshake handshake)
        {
            switch (handshake)
            {
                case SerialHandshake.XOnXOff: return Handshake.XOnXOff;
                case SerialHandshake.RequestToSend: return Handshake.RequestToSend;
                case SerialHandshake.RequestToSendXOnXOff: return Handshake.RequestToSendXOnXOff;
                default: return Handshake.None;
            }
        }
    }
}

#endif
