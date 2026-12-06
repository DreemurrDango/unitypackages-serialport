using System;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 一条事件：事件名 + 事件码。
    ///
    /// 为什么事件名用字符串而不是枚举：
    /// 1. 配置文件是给人看的。枚举在 JSON 里会变成数字，运维拿着配置文件对不上任何一个可读的词；
    /// 2. 枚举在 Unity 里序列化成整数，改动顺序或插入新值会让旧配置全部错位；
    /// 3. 下游只需要 switch/比较字符串，开销可以忽略（事件是低频的，一帧一次）。
    /// 需要「枚举那样」的输入提示时，在业务侧写一串 public const string 常量即可，编译期同样能查错。
    /// </summary>
    [Serializable]
    public sealed class SerialEventRule
    {
        [Tooltip("事件名，会原样传给业务侧，用于区分要执行的动作。建议用英文标识符，例如 ButtonA、CardOk。")]
        public string name = "Event";

        [Tooltip("事件码，十六进制，例如 A0 或 01 02 03。字节数必须等于事件表里的「事件码长度」。")]
        public string code = "A0";

        [NonSerialized] private string _cachedText;
        [NonSerialized] private byte[] _cachedBytes;

        public SerialEventRule() { }

        public SerialEventRule(string name, string code)
        {
            this.name = name;
            this.code = code;
        }

        /// <summary>
        /// 不建实例直接解析一段事件码文本，给检查器算长度用。
        /// 不能调用实例方法：检查器里需要校验的是「正在输入、还没序列化回对象」的文本。
        /// </summary>
        public static bool TryGetCodeStatic(string text, out byte[] bytes, out string error)
        {
            return Core.SerialConvert.TryHexToBytes(text ?? string.Empty, out bytes, out error);
        }

        /// <summary>事件码解析成字节；解析失败返回 false 并把原因写进 error。</summary>
        public bool TryGetCode(out byte[] bytes, out string error)
        {
            var text = code ?? string.Empty;
            if (_cachedBytes != null && string.Equals(_cachedText, text, StringComparison.Ordinal))
            {
                bytes = _cachedBytes;
                error = null;
                return true;
            }

            if (!Core.SerialConvert.TryHexToBytes(text, out var parsed, out error))
            {
                bytes = Array.Empty<byte>();
                return false;
            }

            // Unity 的检查器会在每次按键后重新序列化，缓存可以避免每帧重复解析。
            _cachedText = text;
            _cachedBytes = parsed;
            bytes = parsed;
            error = null;
            return true;
        }

        /// <summary>事件码的规范化写法（两位大写、空格分隔）；非法时原样返回。</summary>
        public string NormalizedCode
        {
            get
            {
                return TryGetCode(out var bytes, out _)
                    ? Core.SerialConvert.BytesToHex(bytes, 0, bytes.Length)
                    : code;
            }
        }

        /// <summary>事件名非空、事件码能被解析且不是空串。</summary>
        public bool IsValid
        {
            get
            {
                if (string.IsNullOrEmpty(name)) return false;
                return TryGetCode(out var bytes, out _) && bytes.Length > 0;
            }
        }

        public override string ToString() => $"{name} <- {NormalizedCode}";

        public SerialEventRule Clone() => new SerialEventRule(name, code);
    }
}
