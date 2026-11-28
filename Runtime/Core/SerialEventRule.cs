using System;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 事件匹配规则：帧内容以 <see cref="key"/> 开头时，视为名为 <see cref="name"/> 的事件。
    /// 取代旧版的 SerialEvent{ name, key }，语义保持一致，方便从 5.x 迁移。
    /// </summary>
    [Serializable]
    public sealed class SerialEventRule
    {
        /// <summary>事件名，会作为参数传给 UnityEvent。</summary>
        public string name = "Event";

        /// <summary>匹配键。Hex 模式下形如 "A0" 或 "A0 01"，文本模式下形如 "PING"。</summary>
        public string key = "A0";

        /// <summary>true 时按文本比较（区分大小写可另设），false 时按十六进制字节比较。</summary>
        public bool keyIsText = false;

        /// <summary>文本比较时是否忽略大小写。</summary>
        public bool ignoreCase = true;

        /// <summary>把整帧数据作为事件参数一起抛给 UnityEvent（关闭可减少字符串分配）。</summary>
        public bool includePayload = true;

        public SerialEventRule() { }

        public SerialEventRule(string name, string key, bool keyIsText = false)
        {
            this.name = name;
            this.key = key;
            this.keyIsText = keyIsText;
        }

        public bool IsValid => !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(key);

        public override string ToString() => $"{name} <- {key}";
    }
}
