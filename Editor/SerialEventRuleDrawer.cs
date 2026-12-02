using UnityEditor;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// SerialEventRule 的检查器：只显示当前匹配方式用得上的字段，
    /// 并在最上面给一行「人话摘要」，省得每次都要自己在脑子里拼规则。
    ///
    /// 高度必须和 OnGUI 完全对齐：映射表那一段用 EditorGUI.GetPropertyHeight 算，
    /// 否则列表展开后会盖住下面的字段。
    /// </summary>
    [CustomPropertyDrawer(typeof(SerialEventRule))]
    public sealed class SerialEventRuleDrawer : PropertyDrawer
    {
        private const float Gap = 2f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var lineHeight = EditorGUIUtility.singleLineHeight;
            var mode = (EventMatchMode)property.FindPropertyRelative("matchMode").enumValueIndex;
            var valueMode = (EventValueMode)property.FindPropertyRelative("valueMode").enumValueIndex;
            var keyIsText = property.FindPropertyRelative("keyIsText").boolValue;
            var maps = property.FindPropertyRelative("valueMaps");

            var lines = 3; // 摘要、事件名、匹配方式
            switch (mode)
            {
                case EventMatchMode.ByteMask:
                    lines += 3; // 按文本比较、掩码、期望值
                    break;
                case EventMatchMode.Always:
                    break;
                default:
                    lines += keyIsText ? 3 : 2; // 文本开关、（忽略大小写）、key
                    break;
            }

            lines++; // 取值模式
            if (valueMode != EventValueMode.None)
            {
                lines++; // 偏移
                if (valueMode == EventValueMode.Text) lines++; // 最大字节数
                if (valueMode == EventValueMode.UInt16 || valueMode == EventValueMode.UInt32) lines++; // 字节序
            }

            lines++; // 附带整帧数据

            var height = lines * (lineHeight + Gap) + Gap * 2f;
            if (valueMode != EventValueMode.None)
            {
                height += EditorGUI.GetPropertyHeight(maps, new GUIContent("取值映射"), true) + Gap;
                height += lineHeight + Gap; // 添加映射按钮
            }
            return height;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            var lineHeight = EditorGUIUtility.singleLineHeight;
            var width = position.width;
            var y = position.y + Gap;

            var nameProp = property.FindPropertyRelative("name");
            var modeProp = property.FindPropertyRelative("matchMode");
            var keyProp = property.FindPropertyRelative("key");
            var keyIsTextProp = property.FindPropertyRelative("keyIsText");
            var ignoreCaseProp = property.FindPropertyRelative("ignoreCase");
            var maskProp = property.FindPropertyRelative("maskPattern");
            var maskValueProp = property.FindPropertyRelative("maskValue");
            var valueModeProp = property.FindPropertyRelative("valueMode");
            var valueOffsetProp = property.FindPropertyRelative("valueOffset");
            var valueLengthProp = property.FindPropertyRelative("valueLength");
            var valueLittleEndianProp = property.FindPropertyRelative("valueLittleEndian");
            var includePayloadProp = property.FindPropertyRelative("includePayload");
            var mapsProp = property.FindPropertyRelative("valueMaps");

            var mode = (EventMatchMode)modeProp.enumValueIndex;
            var valueMode = (EventValueMode)valueModeProp.enumValueIndex;

            // 摘要：一眼看出这条规则在做什么。
            var summary = mode == EventMatchMode.Prefix
                ? (keyIsTextProp.boolValue ? "帧以文本「" + keyProp.stringValue + "」开头" : "帧以 " + keyProp.stringValue + " 开头")
                : mode == EventMatchMode.ByteMask
                    ? "按掩码 " + maskValueProp.stringValue + " / " + maskProp.stringValue + " 比对"
                    : "任意帧都命中";
            if (valueMode != EventValueMode.None)
            {
                summary += "  ·  取 " + ValueModeLabel(valueMode) + " @ 偏移 " + valueOffsetProp.intValue;
            }
            if (mode == EventMatchMode.Prefix && !keyIsTextProp.boolValue && SerialEventMatcher.ParseHex(keyProp.stringValue) == null)
            {
                summary = "前缀不是合法的十六进制：" + keyProp.stringValue;
            }
            EditorGUI.LabelField(new Rect(position.x, y, width, lineHeight), summary, EditorStyles.miniBoldLabel);
            y += lineHeight + Gap;

            EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), nameProp, new GUIContent("事件名"));
            y += lineHeight + Gap;

            EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), modeProp, new GUIContent("匹配方式"));
            y += lineHeight + Gap;

            switch (mode)
            {
                case EventMatchMode.ByteMask:
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), maskValueProp, new GUIContent("期望值（十六进制）"));
                    y += lineHeight + Gap;
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), maskProp, new GUIContent("掩码（00 = 不比较）"));
                    y += lineHeight + Gap;
                    break;
                case EventMatchMode.Always:
                    break;
                default:
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), keyIsTextProp, new GUIContent("按文本比较"));
                    y += lineHeight + Gap;
                    if (keyIsTextProp.boolValue)
                    {
                        EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), ignoreCaseProp, new GUIContent("忽略大小写"));
                        y += lineHeight + Gap;
                    }
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), keyProp,
                        new GUIContent(keyIsTextProp.boolValue ? "前缀文本" : "前缀（十六进制）"));
                    y += lineHeight + Gap;
                    break;
            }

            EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), valueModeProp, new GUIContent("取值"));
            y += lineHeight + Gap;

            if (valueMode != EventValueMode.None)
            {
                EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), valueOffsetProp, new GUIContent("取值偏移（从 0 起）"));
                y += lineHeight + Gap;

                if (valueMode == EventValueMode.Text)
                {
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), valueLengthProp, new GUIContent("最大字节数"));
                    y += lineHeight + Gap;
                }

                if (valueMode == EventValueMode.UInt16 || valueMode == EventValueMode.UInt32)
                {
                    EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), valueLittleEndianProp, new GUIContent("低字节在前"));
                    y += lineHeight + Gap;
                }

                var mapsHeight = EditorGUI.GetPropertyHeight(mapsProp, new GUIContent("取值映射"), true);
                EditorGUI.PropertyField(new Rect(position.x, y, width, mapsHeight), mapsProp,
                    new GUIContent("取值映射（原值 → 标签 / 事件名）"), true);
                y += mapsHeight + Gap;

                if (GUI.Button(new Rect(position.x, y, width, lineHeight), "添加映射"))
                {
                    mapsProp.InsertArrayElementAtIndex(mapsProp.arraySize);
                    var item = mapsProp.GetArrayElementAtIndex(mapsProp.arraySize - 1);
                    item.FindPropertyRelative("value").intValue = mapsProp.arraySize;
                    item.FindPropertyRelative("label").stringValue = "第" + mapsProp.arraySize + "档";
                    item.FindPropertyRelative("name").stringValue = string.Empty;
                }
                y += lineHeight + Gap;
            }

            EditorGUI.PropertyField(new Rect(position.x, y, width, lineHeight), includePayloadProp,
                new GUIContent("附带整帧数据"));

            EditorGUI.EndProperty();
        }

        private static string ValueModeLabel(EventValueMode mode)
        {
            switch (mode)
            {
                case EventValueMode.Byte: return "1 字节";
                case EventValueMode.UInt16: return "2 字节整数";
                case EventValueMode.UInt32: return "4 字节整数";
                case EventValueMode.Text: return "文本";
                default: return "不取值";
            }
        }
    }
}
