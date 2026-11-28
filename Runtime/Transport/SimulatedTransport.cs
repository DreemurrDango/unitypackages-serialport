using System;
using System.Collections.Generic;
using System.Threading;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 进程内模拟串口：不依赖任何硬件，可以脚本化投喂字节流并记录写出的内容。
    /// 用于单元测试、编辑器调试与演示场景。
    /// </summary>
    public sealed class SimulatedTransport : ISerialTransport
    {
        private readonly object _sync = new object();
        private readonly Queue<byte> _incoming = new Queue<byte>();
        private readonly List<byte> _written = new List<byte>();
        private readonly int _readTimeoutMs;
        private bool _open;

        /// <summary>自动回环：写出去的字节会立刻回到接收队列（模拟 COM7/COM8 这类双工对）。</summary>
        public bool Loopback { get; set; }

        /// <summary>被写出的全部字节（累计）。</summary>
        public byte[] WrittenBytes
        {
            get { lock (_sync) return _written.ToArray(); }
        }

        public SimulatedTransport(int readTimeoutMs = 20)
        {
            _readTimeoutMs = Math.Max(1, readTimeoutMs);
        }

        public bool IsOpen => _open;
        public string Description => "SIM";

        public int BytesToRead
        {
            get { lock (_sync) return _incoming.Count; }
        }

        public void Open()
        {
            lock (_sync)
            {
                _open = true;
            }
        }

        public void Close()
        {
            lock (_sync)
            {
                _open = false;
                _incoming.Clear();
            }
        }

        /// <summary>从外部（测试/演示）投喂接收数据。</summary>
        public void Inject(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            lock (_sync)
            {
                for (var i = 0; i < data.Length; i++) _incoming.Enqueue(data[i]);
                Monitor.PulseAll(_sync);
            }
        }

        public void Inject(string hex) => Inject(SerialConvert.HexToBytes(hex));

        public int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset + count > buffer.Length)
                throw new ArgumentOutOfRangeException(nameof(count));

            var deadline = Environment.TickCount + _readTimeoutMs;
            lock (_sync)
            {
                while (_open && _incoming.Count == 0)
                {
                    var remaining = deadline - Environment.TickCount;
                    if (remaining <= 0) return 0;
                    Monitor.Wait(_sync, remaining);
                }

                if (!_open) return 0;

                var n = Math.Min(count, _incoming.Count);
                for (var i = 0; i < n; i++) buffer[offset + i] = _incoming.Dequeue();
                return n;
            }
        }

        public void Write(byte[] buffer, int offset, int count)
        {
            if (buffer == null || count <= 0) return;
            lock (_sync)
            {
                if (!_open) throw new InvalidOperationException("模拟串口尚未打开，无法写入");
                for (var i = 0; i < count; i++)
                {
                    var b = buffer[offset + i];
                    _written.Add(b);
                    if (Loopback) _incoming.Enqueue(b);
                }
                if (Loopback) Monitor.PulseAll(_sync);
            }
        }

        public void DiscardBuffers()
        {
            lock (_sync) _incoming.Clear();
        }

        public void ClearWritten()
        {
            lock (_sync) _written.Clear();
        }

        public void Dispose() => Close();
    }
}
