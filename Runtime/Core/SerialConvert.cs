using System;
using System.Globalization;
using System.Text;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 字节与文本之间的转换。与旧包不同，非法输入一律抛异常而不是静默截断。
    /// </summary>
    public static class SerialConvert
    {
        private static readonly char[] Separators = { ' ', '-', ':', ',', '\t', '\r', '\n' };

        /// <summary>
        /// 把 "A0 01 FF" / "A0-01" / "0xA0,0x01" 解析为字节数组。
        /// 长度为奇数或含非法字符时抛 FormatException，并指出出错位置。
        /// </summary>
        public static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Array.Empty<byte>();

            var digits = new char[hex.Length];
            var count = 0;
            for (var i = 0; i < hex.Length; i++)
            {
                var c = hex[i];
                if (Array.IndexOf(Separators, c) >= 0) continue;
                // 跳过 0x 前缀：只有处在记号开头（字符串起始或前一个字符是分隔符）时才认
                if ((c == '0') && (i + 1 < hex.Length) && (hex[i + 1] == 'x' || hex[i + 1] == 'X'))
                {
                    var prevIsBoundary = i == 0 || Array.IndexOf(Separators, hex[i - 1]) >= 0;
                    if (prevIsBoundary)
                    {
                        i++;
                        continue;
                    }
                }

                if (!IsHexDigit(c))
                    throw new FormatException($"十六进制字符串第 {i} 个字符 '{c}' 不是合法的十六进制数字：\"{hex}\"");
                digits[count++] = c;
            }

            if ((count % 2) != 0)
                throw new FormatException($"十六进制字符串的位数为奇数（{count} 位），无法凑成完整字节：\"{hex}\"；请检查是否漏写一位");

            var result = new byte[count / 2];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = (byte)((HexValue(digits[i * 2]) << 4) | HexValue(digits[i * 2 + 1]));
            }
            return result;
        }

        /// <summary>安全版解析：失败返回 false 并给出可读错误。</summary>
        public static bool TryHexToBytes(string hex, out byte[] bytes, out string error)
        {
            try
            {
                bytes = HexToBytes(hex);
                error = null;
                return true;
            }
            catch (FormatException e)
            {
                bytes = Array.Empty<byte>();
                error = e.Message;
                return false;
            }
        }

        public static string BytesToHex(byte[] data) => BytesToHex(data, 0, data?.Length ?? 0);

        /// <summary>转成大写、空格分隔的十六进制字符串；空数组返回空串。</summary>
        public static string BytesToHex(byte[] data, int offset, int count)
        {
            if (data == null || count <= 0) return string.Empty;
            var sb = new StringBuilder(count * 3);
            for (var i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[offset + i].ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>紧凑形式（无分隔符），用于与硬件协议文档对照。</summary>
        public static string BytesToHexCompact(byte[] data, int offset, int count)
        {
            if (data == null || count <= 0) return string.Empty;
            var sb = new StringBuilder(count * 2);
            for (var i = 0; i < count; i++) sb.Append(data[offset + i].ToString("X2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static string ToText(byte[] data, int offset, int count, PayloadEncoding encoding)
        {
            if (data == null || count <= 0) return string.Empty;
            switch (encoding)
            {
                case PayloadEncoding.Hex:
                    return BytesToHex(data, offset, count);
                case PayloadEncoding.Ascii:
                {
                    var chars = new char[count];
                    for (var i = 0; i < count; i++)
                    {
                        var b = data[offset + i];
                        chars[i] = b >= 0x20 && b < 0x7F ? (char)b : '?';
                    }
                    return new string(chars);
                }
                default:
                    return Encoding.UTF8.GetString(data, offset, count);
            }
        }

        public static byte[] FromText(string text, PayloadEncoding encoding)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<byte>();
            switch (encoding)
            {
                case PayloadEncoding.Hex:
                    return HexToBytes(text);
                case PayloadEncoding.Ascii:
                {
                    var bytes = new byte[text.Length];
                    for (var i = 0; i < text.Length; i++)
                    {
                        var c = text[i];
                        if (c > 0xFF)
                            throw new FormatException($"字符 '{c}' 超出 ASCII 范围，无法用 ASCII 编码发送");
                        bytes[i] = (byte)c;
                    }
                    return bytes;
                }
                default:
                    return Encoding.UTF8.GetBytes(text);
            }
        }

        private static bool IsHexDigit(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return c - 'A' + 10;
        }
    }
}
