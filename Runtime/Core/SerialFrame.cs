using System;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 一帧已拆包的数据。Data 由拆包器分配，调用方可以安全持有。
    /// </summary>
    public readonly struct SerialFrame
    {
        public static readonly SerialFrame Empty = new SerialFrame(Array.Empty<byte>(), 0L, 0L);

        /// <summary>帧内容（不含分隔符/包头之外的裁剪由拆包配置决定）。</summary>
        public readonly byte[] Data;
        /// <summary>拆出该帧时的单调时间戳（Stopwatch 刻度），仅用于排序与显示。</summary>
        public readonly long TimestampTicks;
        /// <summary>单调递增的序号，从 1 开始；出现跳号说明中间丢了帧。</summary>
        public readonly long Sequence;

        public SerialFrame(byte[] data, long timestampTicks, long sequence)
        {
            Data = data ?? Array.Empty<byte>();
            TimestampTicks = timestampTicks;
            Sequence = sequence;
        }

        public int Length => Data?.Length ?? 0;
        public bool IsEmpty => Length == 0;

        public string ToHex() => SerialConvert.BytesToHex(Data, 0, Length);
        public string ToText(PayloadEncoding encoding) => SerialConvert.ToText(Data, 0, Length, encoding);

        public override string ToString() => $"#{Sequence} {Length}B {ToHex()}";
    }
}
