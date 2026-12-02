using System;
using System.Collections.Generic;
using System.Text;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>规则命中后的解析结果。</summary>
    public readonly struct SerialEventMatch
    {
        /// <summary>规则本身。</summary>
        public readonly SerialEventRule Rule;
        /// <summary>实际派发的事件名（规则 name，或取值映射里覆盖的 name）。</summary>
        public readonly string Name;
        /// <summary>取到的原始数值；不取值时为 0。</summary>
        public readonly long Value;
        /// <summary>取值映射表里对应标签；没有映射或没命中映射时为空串。</summary>
        public readonly string Label;
        /// <summary>文本模式下取到的文本；其它模式为空串。</summary>
        public readonly string Text;

        public SerialEventMatch(SerialEventRule rule, string name, long value, string label, string text)
        {
            Rule = rule;
            Name = name;
            Value = value;
            Label = label;
            Text = text;
        }

        public bool HasName => !string.IsNullOrEmpty(Name);

        /// <summary>最适合展示的取值描述：有标签用标签，文本用文本，否则用数字。</summary>
        public string DescribeValue()
        {
            if (!string.IsNullOrEmpty(Label)) return Label;
            if (!string.IsNullOrEmpty(Text)) return Text;
            return Rule != null && Rule.HasValue ? Value.ToString() : string.Empty;
        }
    }

    /// <summary>
    /// 事件规则的匹配与取值。纯函数、不依赖 Unity 运行时，方便单测。
    /// </summary>
    public static class SerialEventMatcher
    {
        private static readonly char[] Separators = { ' ', '-', ':', ',', '\t', '\r', '\n' };

        /// <summary>判断一帧是否命中规则（不看取值）。</summary>
        public static bool Matches(SerialEventRule rule, byte[] data, int offset, int count)
        {
            if (rule == null || data == null) return false;

            switch (rule.matchMode)
            {
                case EventMatchMode.Always:
                    // 「任意帧」不关心内容，空帧也算命中——但调用方通常拿它做兜底规则。
                    return true;
                case EventMatchMode.ByteMask:
                    return MatchesMask(rule, data, offset, count);
                default:
                    return rule.keyIsText
                        ? MatchesText(rule, data, offset, count)
                        : MatchesBytes(rule, data, offset, count);
            }
        }

        /// <summary>
        /// 匹配并解析取值。命中返回 true，结果写入 match；不命中返回 false。
        /// </summary>
        public static bool TryMatch(SerialEventRule rule, byte[] data, int offset, int count, out SerialEventMatch match)
        {
            match = default;
            if (!Matches(rule, data, offset, count)) return false;

            long value = 0;
            var text = string.Empty;

            if (rule.HasValue)
            {
                switch (rule.valueMode)
                {
                    case EventValueMode.Byte:
                        if (!TryReadUInt(rule, data, offset, count, 1, out value)) return false;
                        break;
                    case EventValueMode.UInt16:
                        if (!TryReadUInt(rule, data, offset, count, 2, out value)) return false;
                        break;
                    case EventValueMode.UInt32:
                        if (!TryReadUInt(rule, data, offset, count, 4, out value)) return false;
                        break;
                    case EventValueMode.Text:
                        if (!TryReadText(rule, data, offset, count, out text)) return false;
                        break;
                }
            }

            var label = string.Empty;
            var name = rule.name;

            if (rule.HasValue && rule.valueMaps != null)
            {
                for (var i = 0; i < rule.valueMaps.Count; i++)
                {
                    var map = rule.valueMaps[i];
                    if (map == null || map.value != value) continue;
                    label = map.label ?? string.Empty;
                    if (!string.IsNullOrEmpty(map.name)) name = map.name;
                    break;
                }
            }

            match = new SerialEventMatch(rule, name, value, label, text);
            return true;
        }

        // ---------------------------------------------------------------- 匹配

        private static bool MatchesBytes(SerialEventRule rule, byte[] data, int offset, int count)
        {
            if (count <= 0) return false;
            var key = ParseHex(rule.key);
            if (key == null || key.Length == 0 || key.Length > count) return false;
            for (var i = 0; i < key.Length; i++)
            {
                if (data[offset + i] != key[i]) return false;
            }
            return true;
        }

        private static bool MatchesText(SerialEventRule rule, byte[] data, int offset, int count)
        {
            if (count <= 0 || string.IsNullOrEmpty(rule.key)) return false;
            var length = Math.Min(count, rule.key.Length * 4);
            var text = Encoding.UTF8.GetString(data, offset, length);
            return text.StartsWith(rule.key,
                rule.ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        private static bool MatchesMask(SerialEventRule rule, byte[] data, int offset, int count)
        {
            var mask = ParseHex(rule.maskPattern);
            var expected = ParseHex(rule.maskValue);
            if (mask == null || expected == null) return false;
            if (mask.Length == 0 || mask.Length != expected.Length || mask.Length > count) return false;

            for (var i = 0; i < mask.Length; i++)
            {
                if ((data[offset + i] & mask[i]) != (expected[i] & mask[i])) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- 取值

        private static bool TryReadUInt(SerialEventRule rule, byte[] data, int offset, int count, int size, out long value)
        {
            value = 0;
            var start = rule.valueOffset;
            if (start < 0 || start + size > count) return false;

            for (var i = 0; i < size; i++)
            {
                var index = rule.valueLittleEndian ? start + size - 1 - i : start + i;
                value = (value << 8) | data[offset + index];
            }
            return true;
        }

        private static bool TryReadText(SerialEventRule rule, byte[] data, int offset, int count, out string text)
        {
            text = string.Empty;
            var start = rule.valueOffset;
            if (start < 0 || start >= count) return false;

            var available = count - start;
            var length = rule.valueLength <= 0 ? available : Math.Min(rule.valueLength, available);
            if (length <= 0) return false;

            text = Encoding.UTF8.GetString(data, offset + start, length);
            // 定长字段常用 0 填充，取到第一个 0 就截断，否则会带一串不可见字符进日志。
            var terminator = text.IndexOf('\0');
            if (terminator >= 0) text = text.Substring(0, terminator);
            return true;
        }

        /// <summary>把 "A0 01"/"A0-01"/"0xA0,0x01" 解析成字节；非法输入返回 null（规则是数据，不该抛异常）。</summary>
        public static byte[] ParseHex(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return null;

            var digits = new List<char>(hex.Length);
            for (var i = 0; i < hex.Length; i++)
            {
                var c = hex[i];
                if (Array.IndexOf(Separators, c) >= 0) continue;
                if (c == '0' && i + 1 < hex.Length && (hex[i + 1] == 'x' || hex[i + 1] == 'X')
                    && (i == 0 || Array.IndexOf(Separators, hex[i - 1]) >= 0))
                {
                    i++;
                    continue;
                }
                if (!IsHexDigit(c)) return null;
                digits.Add(c);
            }

            if (digits.Count == 0 || (digits.Count % 2) != 0) return null;

            var result = new byte[digits.Count / 2];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = (byte)((HexValue(digits[i * 2]) << 4) | HexValue(digits[i * 2 + 1]));
            }
            return result;
        }

        private static bool IsHexDigit(char c) =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

        private static int HexValue(char c) =>
            c <= '9' ? c - '0' : (c <= 'F' ? c - 'A' + 10 : c - 'a' + 10);
    }
}
