using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// 把 byte[] 画成一行十六进制文本（AA 55），允许直接敲 0xAA、aa-55、AA55 等写法。
    /// Unity 默认的数组控件要求逐项填十进制，对着协议文档抄一遍非常容易出错。
    /// </summary>
    [CustomPropertyDrawer(typeof(HexBytesAttribute))]
    public sealed class HexBytesDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (!property.isArray) return EditorGUIUtility.singleLineHeight;
            return EditorGUIUtility.singleLineHeight * 2f + 4f;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (!property.isArray || property.propertyType != SerializedPropertyType.Generic)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            var attribute = (HexBytesAttribute)this.attribute;
            var line = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var hint = new Rect(position.x, position.y + EditorGUIUtility.singleLineHeight + 2f, position.width,
                EditorGUIUtility.singleLineHeight);

            var current = ReadBytes(property);
            var text = ToHex(current);

            EditorGUI.BeginChangeCheck();
            var edited = EditorGUI.DelayedTextField(line, label, text);
            if (EditorGUI.EndChangeCheck())
            {
                if (TryParse(edited, out var bytes, out var error))
                {
                    if (attribute != null && attribute.MaxLength > 0 && bytes.Length > attribute.MaxLength)
                    {
                        Debug.LogWarning($"[SerialPort] {label.text} 最多 {attribute.MaxLength} 字节，已截断");
                        Array.Resize(ref bytes, attribute.MaxLength);
                    }
                    WriteBytes(property, bytes);
                }
                else
                {
                    Debug.LogWarning($"[SerialPort] {label.text} 解析失败：{error}");
                }
            }

            var hintText = attribute != null && !string.IsNullOrEmpty(attribute.Hint)
                ? "十六进制，空格分隔，例如 " + attribute.Hint
                : "十六进制，空格分隔";
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUI.LabelField(hint, hintText, EditorStyles.miniLabel);
            }
        }

        internal static string ToHex(byte[] data)
        {
            if (data == null || data.Length == 0) return string.Empty;
            var parts = new string[data.Length];
            for (var i = 0; i < data.Length; i++) parts[i] = data[i].ToString("X2", CultureInfo.InvariantCulture);
            return string.Join(" ", parts);
        }

        internal static bool TryParse(string text, out byte[] bytes, out string error)
        {
            bytes = Array.Empty<byte>();
            error = null;
            if (string.IsNullOrWhiteSpace(text)) return true;

            var digits = new List<char>(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == ' ' || c == '-' || c == ':' || c == ',' || c == '\t' || c == '\r' || c == '\n') continue;
                if (c == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X')) { i++; continue; }
                if (!Uri.IsHexDigit(c))
                {
                    error = $"第 {i} 个字符 '{c}' 不是十六进制数字";
                    return false;
                }
                digits.Add(c);
            }

            if ((digits.Count & 1) == 1)
            {
                error = "位数为奇数，无法凑成完整字节";
                return false;
            }

            bytes = new byte[digits.Count / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)((HexValue(digits[i * 2]) << 4) | HexValue(digits[i * 2 + 1]));
            }
            return true;
        }

        private static int HexValue(char c) =>
            c <= '9' ? c - '0' : (c <= 'F' ? c - 'A' + 10 : c - 'a' + 10);

        internal static byte[] ReadBytes(SerializedProperty array)
        {
            var result = new byte[array.arraySize];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = (byte)array.GetArrayElementAtIndex(i).intValue;
            }
            return result;
        }

        internal static void WriteBytes(SerializedProperty array, byte[] bytes)
        {
            array.arraySize = bytes.Length;
            for (var i = 0; i < bytes.Length; i++)
            {
                array.GetArrayElementAtIndex(i).intValue = bytes[i];
            }
        }
    }
}
