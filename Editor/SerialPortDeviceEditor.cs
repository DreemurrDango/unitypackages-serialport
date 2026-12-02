using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using DreemurrStudio.SerialPortSystem;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// SerialPortDevice 的检查器。
    ///
    /// 所有字段只出现一次：串口参数、端口名解析、连接开关、配置文件合成一个「连接」区块，
    /// 剩下的拆包、事件规则、日志、UnityEvent 由 DrawDefaultInspector 画。
    /// 以前上半部分是手画的助手区、下半部分又 DrawDefaultInspector，同一个字段会出现两块。
    /// </summary>
    [CustomEditor(typeof(SerialPortDevice))]
    [CanEditMultipleObjects]
    public sealed class SerialPortDeviceEditor : Editor
    {
        private static readonly int[] BaudRates = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600 };
        private static readonly string[] BaudLabels = { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600" };
        private static readonly string[] ParityLabels = { "None（无）", "Odd（奇）", "Even（偶）", "Mark（标记）", "Space（空格）" };
        private static readonly string[] StopLabels = { "1", "1.5", "2" };
        private static readonly string[] DataBitsLabels = { "5", "6", "7", "8" };
        private static readonly string[] HandshakeLabels = { "None", "XOnXOff", "RequestToSend", "RequestToSendXOnXOff" };

        private SerialPortDevice Device => (SerialPortDevice)target;

        private void OnEnable()
        {
            // 运行时统计需要持续刷新。
            EditorApplication.update += RepaintIfPlaying;
        }

        private void OnDisable()
        {
            EditorApplication.update -= RepaintIfPlaying;
        }

        private void RepaintIfPlaying()
        {
            if (Application.isPlaying) Repaint();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawConnectionSection();
            DrawSwitchRow();
            DrawConfigRows();
            DrawStatistics();

            EditorGUILayout.Space(8f);
            DrawSerializedSections();

            serializedObject.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------ 连接

        /// <summary>
        /// 串口参数整块：只有这一处画 settings，字段在 SerialPortSettings 里，
        /// 用 PropertyField 逐项画才能拿到它自己的 Tooltip。
        /// </summary>
        private void DrawConnectionSection()
        {
            var settingsProp = serializedObject.FindProperty("settings");
            var portProp = settingsProp.FindPropertyRelative("portName");

            EditorGUILayout.LabelField("连接", EditorStyles.boldLabel);

            DrawPortRow(portProp);
            DrawParameterRows(settingsProp);
        }

        private void DrawPortRow(SerializedProperty portProp)
        {
            var modeProp = serializedObject.FindProperty("nameMode");
            var patternProp = serializedObject.FindProperty("namePattern");
            var autoMode = (SerialPortNameMode)modeProp.enumValueIndex == SerialPortNameMode.AutoByPattern;

            var ports = SerialPortRegistry.GetPortNames();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("端口", "本机枚举到的串口。选「手动输入…」可以直接填 COM10 这类名字。"));
            GUI.enabled = !autoMode;

            var choices = new string[ports.Length + 1];
            choices[0] = "手动输入…";
            for (var i = 0; i < ports.Length; i++)
            {
                var busy = SerialPortRegistry.IsPortBusy(ports[i]);
                choices[i + 1] = busy ? ports[i] + "（被占用）" : ports[i];
            }

            var index = ArrayIndexOf(ports, portProp.stringValue) + 1;
            var picked = EditorGUILayout.Popup(index, choices);
            if (picked > 0 && picked <= ports.Length)
            {
                portProp.stringValue = ports[picked - 1];
            }
            else
            {
                portProp.stringValue = EditorGUILayout.TextField(portProp.stringValue);
            }

            GUI.enabled = true;
            if (GUILayout.Button("刷新", GUILayout.Width(48f))) Repaint();
            EditorGUILayout.EndHorizontal();

            if (autoMode)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PrefixLabel(new GUIContent("匹配规则", "自动模式：从本机串口里挑第一个匹配这条正则的口，忽略大小写。默认 COM[2-9]；要匹配 COM10 以上写 COM\\d+。"));
                patternProp.stringValue = EditorGUILayout.TextField(patternProp.stringValue);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox("自动模式下，上面填的端口名只在没有匹配项时作为提示；打开串口时会被匹配到的口覆盖。", MessageType.Info);
            }
            else if (ports.Length == 0)
            {
                EditorGUILayout.HelpBox("没有枚举到本机串口。确认设备已插好、驱动已装；也可以直接手动填 COM7。", MessageType.Warning);
            }

            EditorGUILayout.PropertyField(modeProp, new GUIContent("端口名解析",
                "固定：始终用上面填的端口名。\n自动：从本机串口里按正则挑一个，适合把配置拷到另一台机器、串口号变化的情况。"));
        }

        private void DrawParameterRows(SerializedProperty settingsProp)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("波特率", "必须与设备手册一致。"));
            var baudProp = settingsProp.FindPropertyRelative("baudRate");
            var baudIndex = ArrayIndexOf(BaudRates, baudProp.intValue);
            var newBaudIndex = EditorGUILayout.Popup(Mathf.Max(0, baudIndex), BaudLabels);
            if (newBaudIndex >= 0 && newBaudIndex < BaudRates.Length) baudProp.intValue = BaudRates[newBaudIndex];
            baudProp.intValue = EditorGUILayout.IntField(baudProp.intValue, GUILayout.Width(70f));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("数据位", "一般 8；老设备可能是 7。"));
            var dataBitsProp = settingsProp.FindPropertyRelative("dataBits");
            var dbIndex = Mathf.Clamp(dataBitsProp.intValue - 5, 0, 3);
            dataBitsProp.intValue = EditorGUILayout.Popup(dbIndex, DataBitsLabels) + 5;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("校验位", "绝大多数设备是 None。"));
            var parityProp = settingsProp.FindPropertyRelative("parity");
            parityProp.enumValueIndex = EditorGUILayout.Popup(parityProp.enumValueIndex, ParityLabels);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("停止位", "一般 1。"));
            var stopProp = settingsProp.FindPropertyRelative("stopBits");
            stopProp.enumValueIndex = EditorGUILayout.Popup(stopProp.enumValueIndex, StopLabels);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("流控", "一般 None；RS-232 硬件流控选 RequestToSend。"));
            var hsProp = settingsProp.FindPropertyRelative("handshake");
            hsProp.enumValueIndex = EditorGUILayout.Popup(hsProp.enumValueIndex, HandshakeLabels);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("DTR / RTS", "个别设备靠这两根信号判断上位机是否在线、或者当电源脚用。"));
            var dtrProp = settingsProp.FindPropertyRelative("dtrEnable");
            var rtsProp = settingsProp.FindPropertyRelative("rtsEnable");
            dtrProp.boolValue = EditorGUILayout.ToggleLeft("DTR", dtrProp.boolValue, GUILayout.Width(70f));
            rtsProp.boolValue = EditorGUILayout.ToggleLeft("RTS", rtsProp.boolValue, GUILayout.Width(70f));
            EditorGUILayout.EndHorizontal();
        }

        private void DrawSwitchRow()
        {
            EditorGUILayout.Space(4f);
            var open = Device != null && Device.IsOpen;

            EditorGUILayout.BeginHorizontal();
            GUI.backgroundColor = open ? new Color(1f, 0.72f, 0.45f) : new Color(0.55f, 0.92f, 0.80f);
            if (GUILayout.Button(open ? "关闭串口" : "打开串口", GUILayout.Height(26f)))
            {
                foreach (var obj in targets)
                {
                    var device = obj as SerialPortDevice;
                    if (device == null) continue;
                    if (open) device.Close();
                    else device.Open();
                }
            }
            GUI.backgroundColor = Color.white;

            if (GUILayout.Button("重建链路", GUILayout.Height(26f), GUILayout.Width(90f)))
            {
                foreach (var obj in targets)
                {
                    var device = obj as SerialPortDevice;
                    if (device == null) continue;
                    device.Rebuild();
                    if (Application.isPlaying && device.IsOpen) device.Open();
                }
            }
            EditorGUILayout.EndHorizontal();

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("打开/关闭只在运行时有效：编辑模式没有游戏循环，收不到数据也不会触发事件。", MessageType.None);
            }
        }

        private void DrawConfigRows()
        {
            var device = Device;
            if (device == null) return;

            EditorGUILayout.Space(2f);
            EditorGUILayout.LabelField(new GUIContent("配置文件",
                "把当前这套参数存成 JSON，运行时由 SerialPortDevice 自动读取。\n" +
                "放在 StreamingAssets/Configs/ComConfigs 下，装机后可以直接改文本，不必重新打包。"), EditorStyles.boldLabel);

            var nameProp = serializedObject.FindProperty("configFileName");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("文件名", "留空 = 用本 GameObject 的名字，跟着物体改名走。\n填了就固定用这个名字，不受端口号和物体名影响。"));
            nameProp.stringValue = EditorGUILayout.TextField(nameProp.stringValue);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("路径", "配置文件位置，相对于 StreamingAssets。"));
            EditorGUILayout.SelectableLabel(device.ConfigPath, EditorStyles.textField, GUILayout.Height(18f));
            if (GUILayout.Button("定位", GUILayout.Width(48f)))
            {
                var full = device.ConfigPath;
                if (System.IO.File.Exists(full)) EditorUtility.RevealInFinder(full);
                else EditorUtility.RevealInFinder(System.IO.Path.GetDirectoryName(full) ?? Application.streamingAssetsPath);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("保存配置", GUILayout.Height(24f)))
            {
                foreach (var obj in targets)
                {
                    var target = obj as SerialPortDevice;
                    if (target == null) continue;
                    target.SaveConfig();
                    AssetDatabase.Refresh();
                }
            }

            if (GUILayout.Button("从配置载入", GUILayout.Height(24f)))
            {
                foreach (var obj in targets)
                {
                    var target = obj as SerialPortDevice;
                    if (target == null) continue;
                    if (target.LoadConfig())
                    {
                        EditorUtility.SetDirty(target);
                        serializedObject.Update();
                    }
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawStatistics()
        {
            var stats = Device.Statistics;
            if (!Application.isPlaying || stats == null)
            {
                if (Application.isPlaying) EditorGUILayout.LabelField("统计", "尚未建立链路");
                return;
            }

            EditorGUILayout.Space(2f);
            EditorGUILayout.LabelField("运行统计", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("接收", stats.BytesReceived + " 字节 / " + stats.FramesReceived + " 帧");
            EditorGUILayout.LabelField("发送", stats.BytesSent + " 字节 / " + stats.FramesSent + " 次");
            EditorGUILayout.LabelField("丢弃", stats.DiscardedBytes + " 字节 · 溢出 " + stats.DroppedFrames + " 帧");
            EditorGUILayout.LabelField("异常", "校验失败 " + stats.ChecksumFailures + " · 故障 " + stats.Faults);

            if (Device.Link != null && Device.Link.PendingBytes > 0)
            {
                EditorGUILayout.HelpBox("拆包缓存里有 " + Device.Link.PendingBytes +
                                        " 字节还没凑成整帧。若一直涨，多半是拆包模式或包头设错了。", MessageType.Warning);
            }
        }

        /// <summary>
        /// 其余序列化字段（拆包、事件规则、日志、UnityEvent、运行行为）。
        /// 已经在上面画过的 settings / nameMode / namePattern / configFileName / loadConfigOnEnable 跳过，
        /// 避免同一个字段在同一个面板里出现两块。
        /// </summary>
        private void DrawSerializedSections()
        {
            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                switch (iterator.propertyPath)
                {
                    case "m_Script":
                    case "settings":
                    case "nameMode":
                    case "namePattern":
                    case "configFileName":
                    case "loadConfigOnEnable":
                        continue;
                }
                EditorGUILayout.PropertyField(iterator, true);
            }
        }

        private static int ArrayIndexOf<T>(T[] array, T value) where T : IComparable
        {
            if (array == null) return -1;
            for (var i = 0; i < array.Length; i++)
            {
                if (array[i].CompareTo(value) == 0) return i;
            }
            return -1;
        }
    }
}
