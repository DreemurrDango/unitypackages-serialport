using System;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>
    /// 事件匹配规则：帧内容以 <see cref="key"/> 开头时，视为名为 <see cref="name"/> 的事件。
    /// 取代旧版的 SerialEvent{ name, key }，语义保持一致，方便从 5.x 迁移。
    /// </summary>
    [Serializable]
    public sealed class SerialEventRule
    {
        [Tooltip("事件名，会作为参数传给 UnityEvent，业务侧用它区分「玩家按了哪个按钮」。")]
        public string name = "Event";

        [Tooltip("匹配键。十六进制模式形如 A0 或 A0 01；文本模式形如 PING。")]
        public string key = "A0";

        [Tooltip("勾选后按文本比较（配合「忽略大小写」），不勾选则按十六进制字节比较。")]
        public bool keyIsText = false;

        [Tooltip("文本比较时是否忽略大小写。")]
        public bool ignoreCase = true;

        [Tooltip("把整帧数据一起抛给 UnityEvent。关闭可以少分配一个字符串，只传事件名。")]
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
