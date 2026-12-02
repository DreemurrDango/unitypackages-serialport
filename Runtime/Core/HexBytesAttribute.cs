using UnityEngine;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 让 byte[] 字段在检查器里按十六进制编辑（AA 55、0D 0A），
    /// 而不是 Unity 默认的十进制逐项输入。属性本身只是给自定义绘制器打标记。
    /// </summary>
    public sealed class HexBytesAttribute : PropertyAttribute
    {
        /// <summary>最大字节数，0 表示不限制。</summary>
        public readonly int MaxLength;

        /// <summary>占位提示。</summary>
        public readonly string Hint;

        public HexBytesAttribute(int maxLength = 64, string hint = "AA 55")
        {
            MaxLength = maxLength;
            Hint = hint;
        }
    }
}
