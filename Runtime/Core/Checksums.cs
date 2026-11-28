using System;
using System.Collections.Generic;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>校验码类型。</summary>
    public enum ChecksumKind
    {
        None = 0,
        /// <summary>CRC-16/MODBUS：多项式 0xA001（反向），初值 0xFFFF，结果小端存放。</summary>
        Crc16Modbus = 1,
        /// <summary>单字节异或。</summary>
        Xor8 = 2,
        /// <summary>单字节累加和（取低 8 位）。</summary>
        Sum8 = 3,
        /// <summary>16 位累加和（取低 16 位）。</summary>
        Sum16 = 4
    }

    /// <summary>校验码计算与追加。所有函数都是纯函数，可直接单测。</summary>
    public static class Checksums
    {
        /// <summary>该校验码占用的字节数。</summary>
        public static int SizeOf(ChecksumKind kind)
        {
            switch (kind)
            {
                case ChecksumKind.Crc16Modbus:
                case ChecksumKind.Sum16:
                    return 2;
                case ChecksumKind.Xor8:
                case ChecksumKind.Sum8:
                    return 1;
                default:
                    return 0;
            }
        }

        public static ushort Compute(ChecksumKind kind, byte[] data, int offset, int count)
        {
            if (data == null || count <= 0) return 0;
            switch (kind)
            {
                case ChecksumKind.Crc16Modbus:
                {
                    var crc = 0xFFFF;
                    for (var i = 0; i < count; i++)
                    {
                        crc ^= data[offset + i];
                        for (var bit = 0; bit < 8; bit++)
                        {
                            if ((crc & 1) != 0) crc = (crc >> 1) ^ 0xA001;
                            else crc >>= 1;
                        }
                    }
                    return (ushort)crc;
                }
                case ChecksumKind.Xor8:
                {
                    byte x = 0;
                    for (var i = 0; i < count; i++) x ^= data[offset + i];
                    return x;
                }
                case ChecksumKind.Sum8:
                {
                    var sum = 0;
                    for (var i = 0; i < count; i++) sum += data[offset + i];
                    return (ushort)(sum & 0xFF);
                }
                case ChecksumKind.Sum16:
                {
                    var sum = 0;
                    for (var i = 0; i < count; i++) sum += data[offset + i];
                    return (ushort)(sum & 0xFFFF);
                }
                default:
                    return 0;
            }
        }

        /// <summary>把校验码追加到 output（按字节序）。用于组包发送。</summary>
        public static void AppendTo(ChecksumKind kind, byte[] data, int offset, int count, List<byte> output, bool littleEndian = true)
        {
            if (kind == ChecksumKind.None) return;
            var value = Compute(kind, data, offset, count);
            var size = SizeOf(kind);
            if (size == 1)
            {
                output.Add((byte)(value & 0xFF));
                return;
            }

            var low = (byte)(value & 0xFF);
            var high = (byte)((value >> 8) & 0xFF);
            if (littleEndian)
            {
                output.Add(low);
                output.Add(high);
            }
            else
            {
                output.Add(high);
                output.Add(low);
            }
        }

        /// <summary>返回「载荷 + 校验码」的新数组。</summary>
        public static byte[] Append(byte[] payload, ChecksumKind kind, bool littleEndian = true)
        {
            if (payload == null) payload = Array.Empty<byte>();
            if (kind == ChecksumKind.None) return (byte[])payload.Clone();
            var list = new List<byte>(payload.Length + SizeOf(kind));
            list.AddRange(payload);
            AppendTo(kind, payload, 0, payload.Length, list, littleEndian);
            return list.ToArray();
        }

        /// <summary>
        /// 校验整帧：假定校验码位于帧尾，按 kind 的长度反推被校验区间。
        /// 帧长不足以容纳校验码时返回 false。
        /// </summary>
        public static bool Verify(ChecksumKind kind, byte[] frame, bool littleEndian = true)
        {
            if (kind == ChecksumKind.None) return true;
            if (frame == null) return false;
            var size = SizeOf(kind);
            if (frame.Length <= size) return false;

            var expected = ReadTrailing(frame, frame.Length, size, littleEndian);
            var actual = Compute(kind, frame, 0, frame.Length - size);
            return expected == actual;
        }

        internal static ushort ReadTrailing(byte[] data, int length, int size, bool littleEndian)
        {
            if (size == 1) return data[length - 1];
            var a = data[length - 2];
            var b = data[length - 1];
            return littleEndian ? (ushort)(a | (b << 8)) : (ushort)((a << 8) | b);
        }
    }
}
