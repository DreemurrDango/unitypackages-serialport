using System;
using UnityEditor;
using UnityEngine;
using DreemurrStudio.SerialPortSystem;
using DreemurrStudio.SerialPortSystem.Core;
using Object = UnityEngine.Object;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// SerialPortDevice 的检查器：
    /// 上半部分是面向使用者的「串口助手」——挑端口、调参数、存/读配置文件、开关串口；
    /// 下半部分是序列化字段本身（带逐项 Tooltip）与运行期统计。
    /// 这里不做收发调试，收发请到游戏内的演示场景或用专门的串口调试助手。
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
        private static readonly string[] NameModeLabels = { "固定端口名", "自动匹配（正则）" };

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

            DrawAssistantHeader();
            DrawPortRow();
            DrawParameterRows();
            DrawSwitchRow();
            DrawConfigRows();
            DrawStatistics();

            EditorGUILayout.Space(10f);
            DrawDefaultInspector();

            serializedObject.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------ 串口助手

        private void DrawAssistantHeader()
        {
            EditorGUILayout.Space(4f);
            var style = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            EditorGUILayout.LabelField("串口助手", style);
            EditorGUILayout.HelpBox(
                "这里只负责「连上设备」：选端口、对参数、存配置。\n" +
                "实际收发请在游戏里跑（见 Tests/SerialPortDemo 演示场景），或者用专门的串口调试助手对照。",
                MessageType.None);
        }

        private void DrawPortRow()
        {
            var settingsProp = serializedObject.FindProperty("settings");
            var portProp = settingsProp.FindPropertyRelative("portName");
            var ports = SerialPortRegistry.GetPortNames();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("端口", "本机枚举到的串口。选「手动输入」可以直接填 COM10 这类名字。"));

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

            if (GUILayout.Button("刷新", GUILayout.Width(48f))) Repaint();
            EditorGUILayout.EndHorizontal();

            if (ports.Length == 0)
            {
                EditorGUILayout.HelpBox("没有枚举到本机串口。确认设备已插好、驱动已装；也可以直接手动填 COM7。", MessageType.Warning);
            }

            // 端口名自动模式
            var modeProp = serializedObject.FindProperty("nameMode");
            var patternProp = serializedObject.FindProperty("namePattern");
            EditorGUILayout.PropertyField(modeProp, new GUIContent("端口名解析",
                "固定：用上面填的端口名。\n自动：从本机串口里挑第一个匹配正则的口，适合换机器后串口号变化。"));
            if ((SerialPortNameMode)modeProp.enumValueIndex == SerialPortNameMode.AutoByPattern)
            {
                EditorGUILayout.PropertyField(patternProp, new GUIContent("匹配规则",
                    ".NET 正则、忽略大小写。默认 COM[2-9] 匹配 COM2~COM9；要匹配 COM10 以上写 COM\\d+。"));
            }
        }

        private void DrawParameterRows()
        {
            var settingsProp = serializedObject.FindProperty("settings");

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("波特率", "必须与设备手册一致。"));
            var baudProp = settingsProp.FindPropertyRelative("baudRate");
            var baudIndex = ArrayIndexOf(BaudRates, baudProp.intValue);
            var newBaudIndex = EditorGUILayout.Popup(baudIndex, BaudLabels);
            if (newBaudIndex >= 0) baudProp.intValue = BaudRates[newBaudIndex];
            baudProp.intValue = EditorGUILayout.IntField(baudProp.intValue, GUILayout.Width(80f));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("数据位", "一般 8；老设备可能是 7。"));
            var dataBitsProp = settingsProp.FindPropertyRelative("dataBits");
            var dbIndex = Mathf.Clamp(dataBitsProp.intValue - 5, 0, 3);
            dataBitsProp.intValue = EditorGUILayout.Popup(dbIndex, DataBitsLabels) + 5;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("校验位", "绝大多数设备是 None。"));
            settingsProp.FindPropertyRelative("parity").enumValueIndex =
                EditorGUILayout.Popup(settingsProp.FindPropertyRelative("parity").enumValueIndex, ParityLabels);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("停止位", "一般 1。"));
            settingsProp.FindPropertyRelative("stopBits").enumValueIndex =
                EditorGUILayout.Popup(settingsProp.FindPropertyRelative("stopBits").enumValueIndex, StopLabels);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("流控", "一般 None；RS-232 硬件流控选 RequestToSend。"));
            settingsProp.FindPropertyRelative("handshake").enumValueIndex =
                EditorGUILayout.Popup(settingsProp.FindPropertyRelative("handshake").enumValueIndex,
                    new[] { "None", "XOnXOff", "RequestToSend", "RequestToSendXOnXOff" });
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("DTR / RTS", "个别设备靠这两根信号判断上位机是否在线、或者当电源脚用。"));
            settingsProp.FindPropertyRelative("dtrEnable").boolValue =
                EditorGUILayout.ToggleLeft("DTR", settingsProp.FindPropertyRelative("dtrEnable").boolValue, GUILayout.Width(70f));
            settingsProp.FindPropertyRelative("rtsEnable").boolValue =
                EditorGUILayout.ToggleLeft("RTS", settingsProp.FindPropertyRelative("rtsEnable").boolValue, GUILayout.Width(70f));
            EditorGUILayout.EndHorizontal();

            var frameProp = serializedObject.FindProperty("frameConfig");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("拆包 / 校验", "怎么把字节流切成帧，以及帧尾有没有校验码。"));
            frameProp.FindPropertyRelative("mode").enumValueIndex =
                EditorGUILayout.Popup(frameProp.FindPropertyRelative("mode").enumValueIndex,
                    new[] { "原始 Raw", "分隔符", "固定长度", "包头+长度" });
            frameProp.FindPropertyRelative("checksum").enumValueIndex =
                EditorGUILayout.Popup(frameProp.FindPropertyRelative("checksum").enumValueIndex,
                    new[] { "无校验", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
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

            var loadOnEnable = serializedObject.FindProperty("loadConfigOnEnable");
            EditorGUILayout.PropertyField(loadOnEnable, new GUIContent("启动时自动载入",
                "勾选后每次 OnEnable 先读配置文件；文件存在时以文件里的参数为准。"));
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
