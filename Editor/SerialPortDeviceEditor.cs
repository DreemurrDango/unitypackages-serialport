using UnityEditor;
using UnityEngine;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// SerialPortDevice 的检查器：在默认字段之上加端口下拉、开关按钮与实时统计，
    /// 让挂上组件就能直接调试，不必先打开控制台窗口。
    /// </summary>
    [CustomEditor(typeof(SerialPortDevice))]
    [CanEditMultipleObjects]
    public sealed class SerialPortDeviceEditor : Editor
    {
        private SerialPortDevice Device => (SerialPortDevice)target;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space(8f);
            DrawPortPicker();
            EditorGUILayout.Space(4f);
            DrawActions();
            EditorGUILayout.Space(6f);
            DrawStatistics();

            if (Application.isPlaying) Repaint();
        }

        private void DrawPortPicker()
        {
            var settings = Device.Settings;
            var ports = SerialPortRegistry.GetPortNames();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("本机串口");

            var choices = new string[ports.Length + 1];
            choices[0] = "（手动输入：" + settings.portName + "）";
            for (var i = 0; i < ports.Length; i++) choices[i + 1] = ports[i];

            var current = ArrayIndexOf(ports, settings.portName) + 1;
            var picked = EditorGUILayout.Popup(current, choices);
            if (picked > 0 && picked < choices.Length)
            {
                Undo.RecordObject(Device, "选择串口");
                settings.portName = choices[picked];
                EditorUtility.SetDirty(Device);
            }

            if (GUILayout.Button("刷新", GUILayout.Width(52f))) Repaint();
            EditorGUILayout.EndHorizontal();

            if (ports.Length == 0)
            {
                EditorGUILayout.HelpBox("没有枚举到串口设备。可以手动把 Port Name 填成 COM7 之类的名字。", MessageType.Info);
            }
        }

        private void DrawActions()
        {
            EditorGUILayout.BeginHorizontal();

            var open = Device.IsOpen;
            GUI.backgroundColor = open ? new Color(1f, 0.72f, 0.45f) : new Color(0.55f, 0.92f, 0.80f);
            if (GUILayout.Button(open ? "关闭串口" : "打开串口", GUILayout.Height(26f)))
            {
                if (open) Device.Close();
                else Device.Open();
            }

            GUI.backgroundColor = Color.white;
            if (GUILayout.Button("控制台", GUILayout.Height(26f), GUILayout.Width(88f)))
            {
                SerialPortConsoleWindow.OpenWindow();
            }

            EditorGUILayout.EndHorizontal();

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("打开/关闭只在运行时有效；编辑模式下请用“控制台”窗口直接收发。", MessageType.None);
            }
        }

        private void DrawStatistics()
        {
            var stats = Device.Statistics;
            if (stats == null)
            {
                EditorGUILayout.LabelField("统计", "尚未建立链路");
                return;
            }

            EditorGUILayout.LabelField("统计", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("接收", stats.BytesReceived + " 字节 / " + stats.FramesReceived + " 帧");
            EditorGUILayout.LabelField("发送", stats.BytesSent + " 字节 / " + stats.FramesSent + " 次");
            EditorGUILayout.LabelField("丢弃", stats.DiscardedBytes + " 字节 · 溢出 " + stats.DroppedFrames + " 帧");
            EditorGUILayout.LabelField("异常", "校验失败 " + stats.ChecksumFailures + " · 故障 " + stats.Faults);

            if (Device.Link != null && Device.Link.PendingBytes > 0)
            {
                EditorGUILayout.HelpBox("拆包缓存中有 " + Device.Link.PendingBytes + " 字节尚未凑成整帧。", MessageType.Warning);
            }
        }

        private static int ArrayIndexOf(string[] array, string value)
        {
            if (array == null || value == null) return -1;
            for (var i = 0; i < array.Length; i++)
            {
                if (string.Equals(array[i], value, System.StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }
    }
}
