using System;
using System.Collections.Generic;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem
{
    /// <summary>事件规则怎么判断「这一帧是不是我的」。</summary>
    public enum EventMatchMode
    {
        /// <summary>帧内容以 key 开头（最小众也最常用：A0、A1、AA、BB 这类短事件码）。</summary>
        [InspectorName("帧前缀")] Prefix = 0,
        /// <summary>按掩码逐字节比对，掩码为 00 的字节表示「这一位随便」。适合固定包头、中间有不受控字段的设备。</summary>
        [InspectorName("逐字节掩码")] ByteMask = 1,
        /// <summary>不筛选，任何一帧都命中。用于「只关心第 N 个字节」的设备。</summary>
        [InspectorName("任意帧")] Always = 2
    }

    /// <summary>从帧里取哪个值。</summary>
    public enum EventValueMode
    {
        /// <summary>只派发事件名，不带值。</summary>
        [InspectorName("不取值")] None = 0,
        /// <summary>取 1 个字节，0~255。</summary>
        [InspectorName("单字节")] Byte = 1,
        /// <summary>取 2 个字节组成整数，可指定字节序。</summary>
        [InspectorName("2 字节整数")] UInt16 = 2,
        /// <summary>取 4 个字节组成整数，可指定字节序。</summary>
        [InspectorName("4 字节整数")] UInt32 = 3,
        /// <summary>把一段字节按 Encoding 解成文本。</summary>
        [InspectorName("文本")] Text = 4
    }

    /// <summary>
    /// 取值到含义的映射。用来把「设备发来的原始数值」翻译成业务含义，
    /// 也用来在电气接错线时做软件侧重映射（不改硬件，只改这张表）。
    /// </summary>
    [Serializable]
    public sealed class SerialEventValueMap
    {
        [Tooltip("设备发来的原始整数值，例如 1、2、3、4。")]
        public int value;

        [Tooltip("这个值代表什么，例如 上 / 下 / 左 / 右。会作为事件的「取值标签」传给业务侧。")]
        public string label = "";

        [Tooltip("可选：用这个事件名覆盖规则名。留空则继续用规则名。\n典型用法是同一帧里的方向、幅度做成两条规则，这里各自给不同的名字。")]
        public string name = "";

        public SerialEventValueMap() { }

        public SerialEventValueMap(int value, string label)
        {
            this.value = value;
            this.label = label;
        }
    }

    /// <summary>
    /// 事件匹配规则：判断一帧是不是某个事件，并可选地从帧里取一个值。
    ///
    /// 三种典型场景：
    /// 1. 短事件码设备：A0 / A1 / AA / BB，用「帧前缀」匹配，不取值。
    /// 2. 固定包头 + 校验码的设备，取其中某个字节，例如 01 02 00 03 AA FF 的第 4 个字节 03
    ///    代表方向，用「帧前缀 01 02」+「单字节 @偏移 3」+ 取值映射表。
    /// 3. 同一帧里既要方向又要幅度，例如 01 04 00 03 00 05 AA FF：
    ///    建两条规则，前缀都是 01 04，一条取偏移 3（方向），一条取偏移 5（幅度）。
    /// </summary>
    [Serializable]
    public sealed class SerialEventRule
    {
        [Tooltip("事件名，会作为参数传给 UnityEvent，业务侧用它区分「玩家按了哪个按钮」。")]
        public string name = "Event";

        [Tooltip("帧筛选方式：\n帧前缀 —— 帧以 key 开头才命中，适合 A0、A1 这类短事件码；\n逐字节掩码 —— 按字节比对，掩码为 00 的位不参与比较，适合包头固定、中间有流水号的设备；\n任意帧 —— 不筛选，任何一帧都命中。")]
        public EventMatchMode matchMode = EventMatchMode.Prefix;

        [Tooltip("匹配键。十六进制模式形如 A0 或 A0 01；文本模式形如 PING。")]
        public string key = "A0";

        [Tooltip("勾选后按文本比较（配合「忽略大小写」），不勾选则按十六进制字节比较。")]
        public bool keyIsText = false;

        [Tooltip("文本比较时是否忽略大小写。")]
        public bool ignoreCase = true;

        [Tooltip("掩码模式：要比较的字节，例如 FF FF 00 FF。写成十六进制、空格分隔。")]
        public string maskPattern = "";

        [Tooltip("掩码模式：期望的字节，例如 01 02 00 FF。与掩码等长，掩码为 00 的位置写什么都行。")]
        public string maskValue = "";

        [Tooltip("从帧里取什么值：\n不取值 —— 只发事件名；\n单字节 / 2 字节整数 / 4 字节整数 —— 取一个数值，可以配取值映射表；\n文本 —— 取一段字节按 Encoding 解码。")]
        public EventValueMode valueMode = EventValueMode.None;

        [Tooltip("取值起点相对帧首的字节偏移。例如 01 02 00 03 AA FF 里方向在第 4 个字节，偏移填 3。")]
        public int valueOffset = 0;

        [Tooltip("取值字节数。文本模式下表示最多取多少字节；整数模式会自动取 1/2/4。")]
        public int valueLength = 1;

        [Tooltip("多字节整数是否低字节在前（小端）。MODBUS 是小端，多数国产量表也是。")]
        public bool valueLittleEndian = true;

        [Tooltip("把整帧数据一起抛给 UnityEvent。关闭可以少分配一个字符串，只传事件名。")]
        public bool includePayload = true;

        [Tooltip("取值到含义的映射表。命中时会把 label 作为「取值标签」传出去；\n电气接错线（例如上下左右接反）时，直接改这张表即可在软件侧重映射，不必改硬件。")]
        public List<SerialEventValueMap> valueMaps = new List<SerialEventValueMap>();

        public SerialEventRule() { }

        public SerialEventRule(string name, string key, bool keyIsText = false)
        {
            this.name = name;
            this.key = key;
            this.keyIsText = keyIsText;
        }

        /// <summary>取值模式是否需要读数值。</summary>
        public bool HasValue => valueMode != EventValueMode.None;

        public bool IsValid
        {
            get
            {
                if (string.IsNullOrEmpty(name)) return false;
                switch (matchMode)
                {
                    case EventMatchMode.Always:
                        break;
                    case EventMatchMode.ByteMask:
                        if (string.IsNullOrEmpty(maskPattern) || string.IsNullOrEmpty(maskValue)) return false;
                        break;
                    default:
                        if (string.IsNullOrEmpty(key)) return false;
                        break;
                }

                if (HasValue && valueOffset < 0) return false;
                return true;
            }
        }

        public override string ToString()
        {
            var gate = matchMode == EventMatchMode.Prefix ? key
                : matchMode == EventMatchMode.ByteMask ? maskValue
                : "*";
            return HasValue ? $"{name} <- {gate} [{valueMode}@{valueOffset}]" : $"{name} <- {gate}";
        }

        public SerialEventRule Clone()
        {
            var clone = (SerialEventRule)MemberwiseClone();
            clone.valueMaps = new List<SerialEventValueMap>();
            if (valueMaps != null)
            {
                for (var i = 0; i < valueMaps.Count; i++)
                {
                    var map = valueMaps[i];
                    if (map == null) continue;
                    clone.valueMaps.Add(new SerialEventValueMap(map.value, map.label) { name = map.name });
                }
            }
            return clone;
        }
    }
}
