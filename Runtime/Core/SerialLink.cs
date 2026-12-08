using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>链路级故障（打开失败、读写异常、队列溢出等）。</summary>
    public readonly struct SerialLinkFault
    {
        public readonly string Message;
        public readonly Exception Exception;
        public readonly long TimestampTicks;

        public SerialLinkFault(string message, Exception exception, long timestampTicks)
        {
            Message = message;
            Exception = exception;
            TimestampTicks = timestampTicks;
        }

        public override string ToString() => Exception == null ? Message : $"{Message}: {Exception.Message}";
    }

    /// <summary>
    /// 串口链路：后台线程阻塞读 → 拆包 → 帧队列；主线程调用 <see cref="Drain"/> 取帧并触发事件。
    ///
    /// 这样设计的原因：
    /// 1. 低频事件设备（A0、FF）与高频量表设备（100+ 帧/秒）用同一条路径，不需要两套代码；
    /// 2. 所有回调都在调用 Drain 的线程（通常是主线程）触发，业务侧不需要自己切线程；
    /// 3. 队列可以限长并统计丢帧，避免主线程卡顿时内存无限增长。
    /// </summary>
    public sealed class SerialLink : IDisposable
    {
        private const int ReadChunkSize = 4096;
        private const int MaxConsecutiveFaults = 20;

        private readonly object _sync = new object();
        private readonly object _writeSync = new object();
        private readonly object _framerSync = new object();
        private readonly Queue<SerialFrame> _frames = new Queue<SerialFrame>();
        private readonly Queue<SerialLinkFault> _faults = new Queue<SerialLinkFault>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private ISerialTransport _transport;
        private FrameFramer _framer;
        private IFrameValidator _validator;
        private Thread _readThread;
        private volatile bool _running;
        private volatile bool _disposed;
        private int _queueCapacity = 4096;
        private string _lastError;

        public SerialLink(
            SerialPortSettings settings,
            FrameConfig frameConfig = null,
            IFrameValidator validator = null,
            ISerialTransport transport = null)
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            FrameConfig = frameConfig ?? new FrameConfig();
            _validator = validator;
            _transport = transport ?? CreateDefaultTransport(Settings);
            RebuildFramer();
            Statistics = new SerialStatistics();
        }

        public SerialPortSettings Settings { get; }
        public FrameConfig FrameConfig { get; private set; }
        public SerialStatistics Statistics { get; }

        /// <summary>实际使用的传输层（测试时可替换为 SimulatedTransport）。</summary>
        public ISerialTransport Transport => _transport;

        public bool IsOpen => _running && _transport != null && _transport.IsOpen;

        public string LastError => _lastError;

        /// <summary>帧队列上限，超出的最旧帧会被丢弃并计入 Statistics.DroppedFrames。</summary>
        public int QueueCapacity
        {
            get => _queueCapacity;
            set => _queueCapacity = Math.Max(1, value);
        }

        /// <summary>当前排队等待主线程取走的帧数。</summary>
        public int PendingFrames
        {
            get { lock (_sync) return _frames.Count; }
        }

        /// <summary>拆包器缓存中尚未凑成整帧的字节数。</summary>
        public int PendingBytes
        {
            get { lock (_framerSync) return _framer.PendingBytes; }
        }

        /// <summary>打开成功后触发（在调用 Open 的线程）。</summary>
        public event Action<SerialLink> Opened;
        /// <summary>关闭后触发（在调用 Close 的线程）。</summary>
        public event Action<SerialLink> Closed;
        /// <summary>批量帧事件：每次 Drain 最多触发一次，高频场景优先订阅这个。</summary>
        public event Action<SerialFrame[]> FramesReceived;
        /// <summary>单帧事件：高频场景会有较大开销，按需使用。</summary>
        public event Action<SerialFrame> FrameReceived;
        public event Action<SerialLink, SerialLinkFault> Faulted;

        /// <summary>
        /// 打开串口并启动读取线程。失败不抛异常，返回 false 并填充 error（读取线程的异常请订阅 Faulted）。
        /// </summary>
        public bool TryOpen(out string error)
        {
            error = null;
            if (_disposed)
            {
                error = "链路已释放";
                return false;
            }
            if (IsOpen)
            {
                return true;
            }

            if (!Settings.Validate(out error)) return false;
            if (!FrameConfig.Validate(out error)) return false;

            lock (_sync)
            {
                _frames.Clear();
                _faults.Clear();
            }
            Statistics.Reset();
            ResetFramerState();

            if (!SerialPortRegistry.TryReserve(Settings.portName, this, out error))
            {
                _lastError = error;
                return false;
            }

            try
            {
                _transport.Open();
            }
            catch (Exception ex)
            {
                SerialPortRegistry.Release(Settings.portName, this);
                error = ex.Message;
                _lastError = ex.Message;
                Statistics.AddFault();
                return false;
            }

            _running = true;
            _readThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = "SerialLink " + Settings.portName
            };
            _readThread.Start();

            Opened?.Invoke(this);
            return true;
        }

        /// <summary>打开串口，失败时抛异常。</summary>
        public void Open()
        {
            if (!TryOpen(out var error)) throw new InvalidOperationException(error ?? "串口打开失败");
        }

        /// <summary>停止读取线程并关闭串口。会把拆包器里的残留字节作为最后一帧吐出。</summary>
        public void Close()
        {
            var wasOpen = _running;
            _running = false;

            var thread = _readThread;
            _readThread = null;
            if (thread != null && thread.IsAlive)
            {
                // 读取超时最短 1ms，正常几十毫秒内就能退出；不要无限等，避免卡住主线程。
                thread.Join(500);
            }

            FlushPending();

            try { _transport.Close(); }
            catch (Exception ex) { _lastError = ex.Message; }

            SerialPortRegistry.Release(Settings.portName, this);

            if (wasOpen) Closed?.Invoke(this);
        }

        /// <summary>
        /// 在主线程取走最多 maxFrames 帧并触发事件，返回取到的帧数。
        /// 建议每帧调用一次（高频流可以每帧多一点）。
        /// </summary>
        public int Drain(int maxFrames = 512) => Drain(null, maxFrames);

        /// <summary>
        /// 取帧到调用方提供的缓冲区（不清空缓冲区，会先 Clear）。
        /// buffer 为 null 时等价于调用 <see cref="Drain(int)"/>，只触发事件不保留副本。
        /// </summary>
        public int Drain(List<SerialFrame> buffer, int maxFrames = 512)
        {
            SerialFrame[] batch = null;
            SerialLinkFault[] faults = null;

            lock (_sync)
            {
                if (_frames.Count > 0)
                {
                    var n = Math.Min(Math.Max(1, maxFrames), _frames.Count);
                    batch = new SerialFrame[n];
                    for (var i = 0; i < n; i++) batch[i] = _frames.Dequeue();
                }

                if (_faults.Count > 0)
                {
                    faults = _faults.ToArray();
                    _faults.Clear();
                }
            }

            if (faults != null)
            {
                foreach (var fault in faults) Faulted?.Invoke(this, fault);
            }

            if (batch == null) return 0;

            if (buffer != null)
            {
                buffer.Clear();
                buffer.AddRange(batch);
            }

            FramesReceived?.Invoke(batch);
            var single = FrameReceived;
            if (single != null)
            {
                foreach (var frame in batch) single(frame);
            }
            return batch.Length;
        }

        /// <summary>发送原始字节。</summary>
        public void Send(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            Send(data, 0, data.Length);
        }

        /// <summary>按十六进制字符串发送，例如 "A0 01 FF"。</summary>
        public void SendHex(string hex)
        {
            Send(SerialConvert.HexToBytes(hex));
        }

        /// <summary>发送「载荷 + 校验码」。</summary>
        public void Send(byte[] payload, ChecksumKind kind, bool littleEndian = true)
        {
            Send(Checksums.Append(payload, kind, littleEndian));
        }

        public void Send(byte[] data, int offset, int count)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SerialLink));
            if (!IsOpen) throw new InvalidOperationException("串口尚未打开，无法发送");
            if (data == null || count <= 0) return;

            lock (_writeSync)
            {
                _transport.Write(data, offset, count);
            }
            Statistics.AddBytesSent(count);
            Statistics.AddFrameSent();
        }

        /// <summary>丢弃排队中尚未被主线程处理的帧。</summary>
        public void ClearQueue()
        {
            lock (_sync) _frames.Clear();
        }

        /// <summary>
        /// 灌入一段字节，走和真实串口完全相同的路径（拆包 → 校验 → 入队）。
        /// 用于「模拟接收」：不用打开端口也能验证拆包规则与事件表。
        /// </summary>
        public void Inject(byte[] data)
        {
            if (data == null || data.Length == 0) return;
            if (_disposed) throw new ObjectDisposedException(nameof(SerialLink));

            Statistics.AddBytesReceived(data.Length);
            lock (_framerSync) _lastDataTicks = _clock.ElapsedTicks;
            Consume(data, data.Length);
        }

        /// <summary>
        /// 灌入「载荷 + 校验码」：先按当前配置追加校验码，再走 Inject 的同一条路径。
        /// 界面上「追加对应校验码」勾选时用这个，和真实设备发出来的字节完全一致。
        /// </summary>
        public void InjectWithChecksum(byte[] payload, ChecksumKind kind, bool littleEndian = true)
        {
            if (payload == null || payload.Length == 0) return;
            Inject(Checksums.Append(payload, kind, littleEndian));
        }

        /// <summary>丢弃拆包缓存里尚未凑成整帧的字节（切换协议后清场用）。</summary>
        public void DiscardPending()
        {
            lock (_framerSync) _framer.Reset();
            _lastDataTicks = _clock.ElapsedTicks;
        }


        /// <summary>替换拆包配置（会清空尚未凑整的残留字节与帧队列）。</summary>
        public void Reconfigure(FrameConfig frameConfig, IFrameValidator validator = null)
        {
            FrameConfig = frameConfig ?? throw new ArgumentNullException(nameof(frameConfig));
            _validator = validator;
            RebuildFramer();
            ResetFramerState();
            ClearQueue();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Close();
            try { _transport.Dispose(); }
            catch (Exception) { /* 释放阶段忽略 */ }
            Opened = null;
            Closed = null;
            FramesReceived = null;
            FrameReceived = null;
            Faulted = null;
        }

        private void ReadLoop()
        {
            var buffer = new byte[Math.Max(256, Math.Min(ReadChunkSize, Settings.readBufferSize))];
            var consecutiveFaults = 0;

            while (_running)
            {
                int count;
                try
                {
                    count = _transport.Read(buffer, 0, buffer.Length);
                    consecutiveFaults = 0;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    consecutiveFaults++;
                    Statistics.AddFault();
                    QueueFault("读取串口失败", ex);

                    if (consecutiveFaults >= MaxConsecutiveFaults)
                    {
                        QueueFault("连续读取失败，已停止读取", ex);
                        _running = false;
                        break;
                    }

                    Thread.Sleep(50);
                    continue;
                }

                if (count <= 0)
                {
                    FlushIfIdle();
                    continue;
                }

                Statistics.AddBytesReceived(count);
                _lastDataTicks = _clock.ElapsedTicks;
                Consume(buffer, count);
            }
        }

        private void Consume(byte[] buffer, int count)
        {
            var frames = new List<SerialFrame>(4);
            var timestamp = _clock.ElapsedTicks;

            try
            {
                lock (_framerSync)
                {
                    _framer.Feed(buffer, 0, count, timestamp, frames);
                    SettleFramerStatistics();
                }
            }
            catch (Exception ex)
            {
                Statistics.AddFault();
                QueueFault("拆包失败", ex);
                return;
            }

            if (frames.Count == 0) return;

            lock (_sync)
            {
                foreach (var frame in frames)
                {
                    while (_frames.Count >= _queueCapacity)
                    {
                        _frames.Dequeue();
                        Statistics.AddDroppedFrame();
                    }
                    _frames.Enqueue(frame);
                    Statistics.AddFrameReceived();
                }
            }
        }

        /// <summary>
        /// 空闲断帧：串口没有包边界，事件型设备发完一串字节就停，
        /// 超过 FrameConfig.idleFlushMs 没有新字节时把残留当成最后一帧交出去。
        /// </summary>
        private void FlushIfIdle()
        {
            var timeoutMs = FrameConfig != null ? FrameConfig.idleFlushMs : 0;
            if (timeoutMs <= 0) return;
            if (PendingBytes <= 0) return;

            var idleMs = (_clock.ElapsedTicks - _lastDataTicks) * 1000.0 / Stopwatch.Frequency;
            if (idleMs < timeoutMs) return;

            var frames = new List<SerialFrame>(4);
            try
            {
                lock (_framerSync)
                {
                    _framer.Flush(_clock.ElapsedTicks, frames);
                    SettleFramerStatistics();
                }
            }
            catch (Exception ex)
            {
                Statistics.AddFault();
                QueueFault("空闲断帧失败", ex);
                return;
            }

            _lastDataTicks = _clock.ElapsedTicks;
            if (frames.Count == 0) return;
            Enqueue(frames);
        }

        private void Enqueue(List<SerialFrame> frames)
        {
            lock (_sync)
            {
                foreach (var frame in frames)
                {
                    while (_frames.Count >= _queueCapacity)
                    {
                        _frames.Dequeue();
                        Statistics.AddDroppedFrame();
                    }
                    _frames.Enqueue(frame);
                    Statistics.AddFrameReceived();
                }
            }
        }

        /// <summary>
        /// 把拆包缓存里的残留当成最后一帧吐出来，返回新增的帧数。
        /// 关闭串口时会自动调用；模拟接收时也可以手动调用，验证「设备发完就停」的断帧效果。
        /// </summary>
        public int FlushPending()
        {
            var frames = new List<SerialFrame>(4);
            try
            {
                lock (_framerSync)
                {
                    _framer.Flush(_clock.ElapsedTicks, frames);
                    // 刷新也可能判定出残留作废（HeaderLength 下的噪声尾巴），
                    // 这里必须同样结算一次，否则下一次 Feed 会把这段差值重复计入。
                    SettleFramerStatistics();
                }
            }
            catch (Exception ex)
            {
                QueueFault("刷新残留数据失败", ex);
                return 0;
            }

            _lastDataTicks = _clock.ElapsedTicks;
            if (frames.Count == 0) return 0;

            lock (_sync)
            {
                foreach (var frame in frames)
                {
                    while (_frames.Count >= _queueCapacity)
                    {
                        _frames.Dequeue();
                        Statistics.AddDroppedFrame();
                    }
                    _frames.Enqueue(frame);
                    Statistics.AddFrameReceived();
                }
            }

            return frames.Count;
        }

        private void QueueFault(string message, Exception exception)
        {
            _lastError = message + ": " + exception?.Message;
            lock (_sync)
            {
                // 故障队列不需要很长，保留最近 32 条即可。
                if (_faults.Count >= 32) _faults.Dequeue();
                _faults.Enqueue(new SerialLinkFault(message, exception, _clock.ElapsedTicks));
            }
        }

        private long _discardedSnapshot;
        private long _checksumSnapshot;
        private long _discardedFrameSnapshot;
        private long _lastDataTicks;

        /// <summary>
        /// 把拆包器自上次结算以来的计数增量搬到链路的统计数据里。
        /// 调用方必须已经持有 _framerSync。
        /// </summary>
        private void SettleFramerStatistics()
        {
            var discarded = _framer.DiscardedBytes - _discardedSnapshot;
            if (discarded > 0) Statistics.AddDiscardedBytes((int)discarded);

            var dropped = _framer.DiscardedFrames - _discardedFrameSnapshot;
            if (dropped > 0) Statistics.AddDiscardedFrames((int)dropped);

            var failures = _framer.ChecksumFailures - _checksumSnapshot;
            if (failures > 0) Statistics.AddChecksumFailures((int)failures);

            _discardedSnapshot = _framer.DiscardedBytes;
            _discardedFrameSnapshot = _framer.DiscardedFrames;
            _checksumSnapshot = _framer.ChecksumFailures;
        }

        private void RebuildFramer()
        {
            var validator = _validator;
            if (validator == null && FrameConfig.checksum != ChecksumKind.None)
            {
                validator = new ChecksumFrameValidator(FrameConfig.checksum, FrameConfig.checksumLittleEndian);
            }

            lock (_framerSync)
            {
                _framer = new FrameFramer(FrameConfig, validator);
                _discardedSnapshot = 0;
                _discardedFrameSnapshot = 0;
                _checksumSnapshot = 0;
            }
        }

        private void ResetFramerState()
        {
            lock (_framerSync)
            {
                _framer.Reset();
                _discardedSnapshot = 0;
                _discardedFrameSnapshot = 0;
                _checksumSnapshot = 0;
            }
        }

        private static ISerialTransport CreateDefaultTransport(SerialPortSettings settings)
        {
#if UNITY_STANDALONE || UNITY_EDITOR
            return new DotNetSerialTransport(settings);
#else
            return new UnsupportedTransport();
#endif
        }
    }
}
