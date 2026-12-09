using System;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>拆包模式。</summary>
    public enum FrameMode
    {
        /// <summary>每次读取到的一段字节就是一帧。适合 A0、FF 这类低频事件设备。</summary>
        Raw = 0,
        /// <summary>按分隔符切帧（\r\n、0xFF 等），跨读取缓冲自动拼接。</summary>
        Delimiter = 1,
        /// <summary>固定长度一帧。</summary>
        FixedLength = 2,
        /// <summary>先找包头，再按长度字段或固定总长取整帧。适合高频量表设备。</summary>
        HeaderLength = 3
    }

    /// <summary>
    /// 拆包与校验配置。默认值面向「固定包头 + 1 字节长度字段」的量表设备：
    /// 包头 AA 55，第 2 字节是长度，长度值表示长度字段之后的载荷字节数。
    /// </summary>
    [Serializable]
    public sealed class FrameConfig
    {
        [Tooltip("怎么把字节流切成帧：\n原始：每次读到的字节就是一帧，适合 A0、FF 这种事件型设备；\n分隔符：按 \\r\\n 这类分隔符切帧，适合文本协议；\n固定长度：每 N 字节一帧；\n包头+长度：先找到包头，再读长度字段取整帧，适合心电/压力这类高频量表设备。")]
        public FrameMode mode = FrameMode.Raw;

        [Tooltip("分隔符模式下用来切帧的字节，例如 0D 0A 表示 \\r\\n。其它模式忽略此项。")]
        [HexBytes(64, "0D 0A")]
        public byte[] delimiter = { 0x0D, 0x0A };

        [Tooltip("分隔符模式：勾选后分隔符本身也算进帧内容。")]
        public bool includeDelimiter = false;

        [Tooltip("固定长度模式：每帧的字节数。")]
        public int fixedLength = 8;

        [Tooltip("包头+长度模式：帧头的字节序列，例如 AA 55。其它模式忽略此项。")]
        [HexBytes(64, "AA 55")]
        public byte[] header = { 0xAA, 0x55 };

        [Tooltip("包头+长度模式：大于 0 时直接按这个总长度取帧，不再读长度字段。适合长度固定的协议。")]
        public int fixedTotalLength = 0;

        [Tooltip("包头+长度模式：长度字段相对帧首（包头第一个字节）的偏移。默认 2 表示包头占 2 字节后紧跟长度。")]
        public int lengthFieldOffset = 2;

        [Tooltip("包头+长度模式：长度字段占几个字节，1~4。")]
        public int lengthFieldSize = 1;

        [Tooltip("包头+长度模式：长度字段是否低字节在前（小端）。多数设备是小端，MODBUS 也是。")]
        public bool lengthFieldLittleEndian = true;

        [Tooltip("包头+长度模式：长度字段里的值是否已经包含包头与长度字段本身。\n不勾选（默认）= 长度只描述它之后的载荷，总长会自动加上包头和校验码。")]
        public bool lengthIncludesHeader = false;

        [Tooltip("帧尾校验码类型：None 不校验；CRC16-MODBUS 最常见；XOR8/SUM8/SUM16 用于简单协议。\n设为非 None 后，除「分隔符」模式以外的三种模式都会在接收时自动校验，不合格的帧丢弃；发送时可以用 SerialPortDevice.SendWithChecksum 自动追加。")]
        public ChecksumKind checksum = ChecksumKind.None;

        [Tooltip("16 位校验码的字节序：勾选为低字节在前（CRC16/MODBUS 就是这种）。")]
        public bool checksumLittleEndian = true;

        [Tooltip("单帧最大字节数。超过这个值会判定为找错包头并重新同步，默认 64 KB。")]
        public int maxFrameLength = 65536;

        [Tooltip("拆包缓冲区上限，防止一直没有分隔符/包头时内存无限增长，默认 1 MB。")]
        public int maxPendingBytes = 1048576;

        [Tooltip("校验失败时是否仍然把帧交给上层。默认丢弃；排查协议时可以临时勾上，看看到底收到了什么。")]
        public bool keepInvalidFrames = false;

        [Tooltip("自动断帧超时（毫秒），0 表示关闭。\n串口没有「一包」的概念，事件型设备（A0 01 这种）发完就停，收多少算一帧没法确定。\n这里约定：超过这个时间没有新字节，就把拆包缓存里剩下的字节当成最后一帧交出去。\n量表这类连续数据流不要依赖它，用「包头+长度」模式才可靠。")]
        public int idleFlushMs = 6000;

        public bool Validate(out string error)
        {
            switch (mode)
            {
                case FrameMode.Delimiter:
                    if (delimiter == null || delimiter.Length == 0)
                    {
                        error = "Delimiter 模式必须提供至少 1 个分隔符字节";
                        return false;
                    }
                    if (delimiter.Length > 64)
                    {
                        error = "分隔符长度不能超过 64 字节";
                        return false;
                    }
                    break;
                case FrameMode.FixedLength:
                    if (fixedLength < 1 || fixedLength > maxFrameLength)
                    {
                        error = $"固定帧长必须在 1~{maxFrameLength} 之间";
                        return false;
                    }
                    break;
                case FrameMode.HeaderLength:
                    if (header == null || header.Length == 0)
                    {
                        error = "HeaderLength 模式必须提供至少 1 个包头字节";
                        return false;
                    }
                    if (fixedTotalLength <= 0)
                    {
                        if (lengthFieldOffset < 0)
                        {
                            error = "长度字段偏移不能为负";
                            return false;
                        }
                        if (lengthFieldSize < 1 || lengthFieldSize > 4)
                        {
                            error = "长度字段字节数必须在 1~4 之间";
                            return false;
                        }
                        if (lengthFieldOffset + lengthFieldSize > maxFrameLength)
                        {
                            error = "长度字段位置超出单帧上限";
                            return false;
                        }
                    }
                    else if (fixedTotalLength < header.Length || fixedTotalLength > maxFrameLength)
                    {
                        error = $"固定总长必须在包头长度~{maxFrameLength} 之间";
                        return false;
                    }
                    else if (fixedTotalLength <= Checksums.SizeOf(checksum))
                    {
                        error = "固定总长必须大于校验码长度，否则整帧都是校验码";
                        return false;
                    }
                    break;
            }

            if (idleFlushMs < 0 || idleFlushMs > 600000)
            {
                error = "自动断帧超时必须在 0~600000 毫秒之间（0 表示关闭）";
                return false;
            }
            if (maxFrameLength < 1)
            {
                error = "单帧上限必须大于 0";
                return false;
            }
            if (maxPendingBytes < maxFrameLength)
            {
                error = "待拼接缓冲上限不能小于单帧上限";
                return false;
            }
            if (Checksums.SizeOf(checksum) >= maxFrameLength)
            {
                error = "校验码长度不小于单帧上限";
                return false;
            }

            error = null;
            return true;
        }

        public FrameConfig Clone()
        {
            var clone = (FrameConfig)MemberwiseClone();
            clone.delimiter = delimiter == null ? null : (byte[])delimiter.Clone();
            clone.header = header == null ? null : (byte[])header.Clone();
            return clone;
        }
    }
}
