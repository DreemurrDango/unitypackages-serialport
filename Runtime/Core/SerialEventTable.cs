using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 事件表：同一台设备的协议是固定的，所以「从第几个字节开始比、比几个字节」是全局配置，
    /// 每条事件只写「事件名 + 事件码」。
    ///
    /// 典型用法：
    /// 1. 按钮类设备发 A0 / A1：开始位 0、长度 1，事件码 A0、A1；
    /// 2. 读卡器把业务标记放在数据中间：开始位填那个字节的位置（例如 3），长度 1，事件码 A0/A1/A2；
    /// 3. 灯控 01 06 00 18 00 01 FF FF 这类要交给下游自己解析的帧，事件表里不用配，
    ///    业务侧直接订阅「收到整帧」的回调即可。
    /// </summary>
    [Serializable]
    public sealed class SerialEventTable
    {
        [Tooltip("开始位序号：从帧的第几个字节开始比对，第一个字节是 0。\n填负数表示从帧尾倒数：-1 是最后一个字节，-2 是倒数第二个。")]
        public int startIndex = 0;

        [Tooltip("事件码字节长度，至少 1。所有事件码都必须正好是这个长度。")]
        public int codeLength = 1;

        [Tooltip("事件列表：每条写事件名与十六进制事件码。")]
        public List<SerialEventRule> rules = new List<SerialEventRule>();

        /// <summary>事件码长度与开始位是否自洽。</summary>
        public bool Validate(out string error)
        {
            if (codeLength < 1)
            {
                error = "事件码长度至少为 1 个字节";
                return false;
            }

            if (codeLength > 64)
            {
                error = "事件码长度不能超过 64 字节（再长就不是事件码而是数据块了）";
                return false;
            }

            if (rules == null)
            {
                error = null;
                return true;
            }

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (rule == null) continue;
                if (string.IsNullOrEmpty(rule.name))
                {
                    error = $"第 {i + 1} 条事件没有填事件名";
                    return false;
                }

                if (!rule.TryGetCode(out var bytes, out var codeError))
                {
                    error = $"第 {i + 1} 条事件（{rule.name}）的事件码无法解析：{codeError}";
                    return false;
                }

                if (bytes.Length != codeLength)
                {
                    error = $"第 {i + 1} 条事件（{rule.name}）的事件码是 {bytes.Length} 字节，与「事件码长度」{codeLength} 不一致";
                    return false;
                }
            }

            error = null;
            return true;
        }

        /// <summary>
        /// 把开始位序号换算成帧内的实际下标。越界（含负数倒数越界）返回 -1。
        /// </summary>
        public int ResolveStart(int frameLength)
        {
            if (frameLength <= 0) return -1;
            var start = startIndex >= 0 ? startIndex : frameLength + startIndex;
            if (start < 0) return -1;
            if (start + codeLength > frameLength) return -1;
            return start;
        }

        /// <summary>按开始位与长度截出「事件码窗口」，用于展示与比对。</summary>
        public bool TryGetWindow(byte[] data, int offset, int count, out byte[] window)
        {
            window = null;
            if (data == null || count <= 0) return false;

            var start = ResolveStart(count);
            if (start < 0) return false;

            window = new byte[codeLength];
            Buffer.BlockCopy(data, offset + start, window, 0, codeLength);
            return true;
        }

        /// <summary>命中某条事件时返回 true，并把规则带出去。</summary>
        public bool TryMatch(byte[] data, int offset, int count, out SerialEventRule matched)
        {
            matched = null;
            if (rules == null || rules.Count == 0) return false;
            if (!TryGetWindow(data, offset, count, out var window)) return false;

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (rule == null) continue;
                if (!rule.TryGetCode(out var code, out _)) continue;
                if (!BytesEqual(window, code)) continue;

                matched = rule;
                return true;
            }

            return false;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        public SerialEventTable Clone()
        {
            var clone = new SerialEventTable { startIndex = startIndex, codeLength = codeLength, rules = new List<SerialEventRule>() };
            if (rules != null)
            {
                for (var i = 0; i < rules.Count; i++)
                {
                    if (rules[i] != null) clone.rules.Add(rules[i].Clone());
                }
            }
            return clone;
        }
    }
}
