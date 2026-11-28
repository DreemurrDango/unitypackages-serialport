using System;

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
        public FrameMode mode = FrameMode.Raw;

        /// <summary>Delimiter 模式的分隔符。</summary>
        public byte[] delimiter = { 0x0D, 0x0A };
        /// <summary>Delimiter 模式是否把分隔符本身算进帧内容。</summary>
        public bool includeDelimiter = false;

        /// <summary>FixedLength 模式的帧长度。</summary>
        public int fixedLength = 8;

        /// <summary>HeaderLength 模式的包头字节序列。</summary>
        public byte[] header = { 0xAA, 0x55 };
        /// <summary>HeaderLength 模式：大于 0 时直接按此总长取帧，忽略长度字段。</summary>
        public int fixedTotalLength = 0;
        /// <summary>长度字段相对帧首的偏移（含包头）。</summary>
        public int lengthFieldOffset = 2;
        /// <summary>长度字段字节数，1~4。</summary>
        public int lengthFieldSize = 1;
        public bool lengthFieldLittleEndian = true;
        /// <summary>长度字段的值是否就是整帧长度（含包头与长度字段本身）。</summary>
        public bool lengthIncludesHeader = false;

        /// <summary>帧尾校验码类型。None 表示不校验。</summary>
        public ChecksumKind checksum = ChecksumKind.None;
        /// <summary>16 位校验码的字节序（true = 低字节在前，CRC16/MODBUS 就是这种）。</summary>
        public bool checksumLittleEndian = true;

        /// <summary>单帧上限，超过则丢弃当前字节并重新同步。默认 64 KB。</summary>
        public int maxFrameLength = 65536;
        /// <summary>待拼接缓冲上限，防止一直没有分隔符/包头时无限增长。</summary>
        public int maxPendingBytes = 1048576;
        /// <summary>校验失败时是否仍然把帧交给上层。</summary>
        public bool keepInvalidFrames = false;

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
                    break;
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
