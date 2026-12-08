using System.Threading;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 链路计数器。字段用 Interlocked 维护，可以在主线程安全读取、在读取线程安全累加。
    /// </summary>
    public sealed class SerialStatistics
    {
        private long bytesReceived;
        private long bytesSent;
        private long framesReceived;
        private long framesSent;
        private long discardedBytes;
        private long discardedFrames;
        private long droppedFrames;
        private long checksumFailures;
        private long faults;

        public long BytesReceived => Interlocked.Read(ref bytesReceived);
        public long BytesSent => Interlocked.Read(ref bytesSent);
        public long FramesReceived => Interlocked.Read(ref framesReceived);
        public long FramesSent => Interlocked.Read(ref framesSent);
        /// <summary>被拆包器判定为垃圾字节而丢弃的数量（包头前的噪声、超长帧等）。</summary>
        public long DiscardedBytes => Interlocked.Read(ref discardedBytes);
        /// <summary>被拆包器整帧丢弃的数量（校验失败、残留半帧作废等）。</summary>
        public long DiscardedFrames => Interlocked.Read(ref discardedFrames);
        /// <summary>帧队列溢出导致被丢弃的帧数；非 0 说明主线程消费不及时。</summary>
        public long DroppedFrames => Interlocked.Read(ref droppedFrames);
        public long ChecksumFailures => Interlocked.Read(ref checksumFailures);
        public long Faults => Interlocked.Read(ref faults);

        public void AddBytesReceived(int n) => Interlocked.Add(ref bytesReceived, n);
        public void AddBytesSent(int n) => Interlocked.Add(ref bytesSent, n);
        public void AddFrameReceived() => Interlocked.Increment(ref framesReceived);
        public void AddFrameSent() => Interlocked.Increment(ref framesSent);
        public void AddDiscardedBytes(int n) => Interlocked.Add(ref discardedBytes, n);
        public void AddDiscardedFrames(int n) => Interlocked.Add(ref discardedFrames, n);
        public void AddDiscardedFrame() => Interlocked.Increment(ref discardedFrames);
        public void AddDroppedFrame() => Interlocked.Increment(ref droppedFrames);
        public void AddChecksumFailure() => Interlocked.Increment(ref checksumFailures);
        public void AddChecksumFailures(int n) => Interlocked.Add(ref checksumFailures, n);
        public void AddFault() => Interlocked.Increment(ref faults);

        public void Reset()
        {
            Interlocked.Exchange(ref bytesReceived, 0);
            Interlocked.Exchange(ref bytesSent, 0);
            Interlocked.Exchange(ref framesReceived, 0);
            Interlocked.Exchange(ref framesSent, 0);
            Interlocked.Exchange(ref discardedBytes, 0);
            Interlocked.Exchange(ref discardedFrames, 0);
            Interlocked.Exchange(ref droppedFrames, 0);
            Interlocked.Exchange(ref checksumFailures, 0);
            Interlocked.Exchange(ref faults, 0);
        }

        public override string ToString() =>
            $"收 {BytesReceived}B/{FramesReceived}帧 发 {BytesSent}B 丢弃 {DiscardedFrames}帧/{DiscardedBytes}B 溢出 {DroppedFrames}帧 异常 {Faults}";
    }
}
