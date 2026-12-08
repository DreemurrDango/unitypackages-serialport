using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using DreemurrStudio.SerialPortSystem;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// SerialPortDevice 的检查器。面向「拿到插件就要能用」的人：
    /// 默认只显示端口、波特率、拆包模式、事件表这些每次都会改的东西，
    /// 流控、缓冲区、队列上限这类调通一次就不再动的放进「高级」。
    /// </summary>
    [CustomEditor(typeof(SerialPortDevice))]
    [CanEditMultipleObjects]
    public sealed class SerialPortDeviceEditor : Editor
    {
        private const string AdvancedKey = "DreemurrStudio.SerialPortDevice.Advanced";

        private static readonly int[] BaudRates = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600 };
        private static readonly string[] BaudLabels = { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600" };
        private static readonly string[] ParityLabels = { "无 (None)", "奇 (Odd)", "偶 (Even)", "标记 (Mark)", "空格 (Space)" };
        private static readonly string[] StopLabels = { "1", "1.5", "2" };
        private static readonly string[] DataBitsLabels = { "5", "6", "7", "8" };
        private static readonly string[] HandshakeLabels = { "无 (None)", "软件 XOn/XOff", "硬件 RTS/CTS", "RTS 与 XOn/XOff" };
        private static readonly string[] ModeLabels = { "原始（读到什么就是什么）", "分隔符", "固定长度", "包头 + 长度字段" };
        private static readonly string[] ChecksumLabels = { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" };

        private SerialPortDevice Device => (SerialPortDevice)target;

        private void OnEnable() => EditorApplication.update += RepaintIfPlaying;

        private void OnDisable() => EditorApplication.update -= RepaintIfPlaying;

        private void RepaintIfPlaying()
        {
            if (Application.isPlaying) Repaint();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawConnectionSection();
            DrawSwitchRow();
            DrawFrameSection();
            DrawEventSection();
            DrawConfigSection();
            DrawLogSection();
            DrawUnityEvents();
            DrawAdvancedSection();
            DrawStatistics();

            serializedObject.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------ 连接

        private void DrawConnectionSection()
        {
            EditorGUILayout.LabelField("连接", EditorStyles.boldLabel);

            var settingsProp = serializedObject.FindProperty("settings");
            var modeProp = serializedObject.FindProperty("nameMode");

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("端口名解析",
                "固定：始终用下面选的端口名。\n自动：从本机串口里按正则挑一个，适合把配置拷到另一台机器、串口号变化的情况。"));
            modeProp.enumValueIndex = EditorGUILayout.Popup(modeProp.enumValueIndex, new[] { "固定", "自动匹配" });
            EditorGUILayout.EndHorizontal();

            var autoMode = (SerialPortNameMode)modeProp.enumValueIndex == SerialPortNameMode.AutoByPattern;

            if (autoMode)
            {
                var patternProp = serializedObject.FindProperty("namePattern");
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PrefixLabel(new GUIContent("匹配规则",
                    "从本机串口里挑第一个匹配这条正则的口，忽略大小写。默认 COM[2-9]；要匹配 COM10 以上写 COM\\d+。"));
                patternProp.stringValue = EditorGUILayout.TextField(patternProp.stringValue);
                EditorGUILayout.EndHorizontal();
            }

            DrawPortRow(settingsProp);

            if (!autoMode && !Application.isPlaying && SerialPortRegistry.GetPortNames().Length == 0)
            {
                EditorGUILayout.HelpBox("没有枚举到本机串口。确认设备已插好、驱动已装；也可以直接手动填 COM7。", MessageType.Warning);
            }

            DrawParameterRows(settingsProp);
        }

        private void DrawPortRow(SerializedProperty settingsProp)
        {
            var portProp = settingsProp.FindPropertyRelative("portName");
            var autoMode = (SerialPortNameMode)serializedObject.FindProperty("nameMode").enumValueIndex == SerialPortNameMode.AutoByPattern;
            var ports = SerialPortRegistry.GetPortNames();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("端口",
                "本机枚举到的串口。选「手动输入」可以直接填 COM10 这类名字。\n自动匹配模式下这里显示的是上次匹配到的口，打开时会被覆盖。"));

            using (new EditorGUI.DisabledScope(autoMode && Application.isPlaying))
            {
                var choices = new string[ports.Length + 1];
                choices[0] = "手动输入…";
                for (var i = 0; i < ports.Length; i++)
                {
                    choices[i + 1] = SerialPortRegistry.IsPortBusy(ports[i]) ? ports[i] + "（占用中）" : ports[i];
                }

                var index = ArrayIndexOf(ports, portProp.stringValue) + 1;
                var picked = EditorGUILayout.Popup(index, choices);
                if (picked > 0 && picked <= ports.Length) portProp.stringValue = ports[picked - 1];
                else portProp.stringValue = EditorGUILayout.TextField(portProp.stringValue);
            }

            if (GUILayout.Button("刷新", GUILayout.Width(48f)))
            {
                Repaint();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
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

            if (!Advanced) return;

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

            EditorGUILayout.PropertyField(settingsProp.FindPropertyRelative("readTimeout"), new GUIContent("读取超时 (ms)"));
            EditorGUILayout.PropertyField(settingsProp.FindPropertyRelative("writeTimeout"), new GUIContent("写入超时 (ms)"));
            EditorGUILayout.PropertyField(settingsProp.FindPropertyRelative("readBufferSize"), new GUIContent("读取缓冲区"));
            EditorGUILayout.PropertyField(settingsProp.FindPropertyRelative("writeBufferSize"), new GUIContent("写入缓冲区"));
        }

        /// <summary>打开/关闭只在运行时才有意义，编辑模式下整行不画。</summary>
        private void DrawSwitchRow()
        {
            if (!Application.isPlaying)
            {
                DrawPlayModeHint();
                return;
            }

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
                    if (device.IsOpen) device.Open();
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawPlayModeHint()
        {
            EditorGUILayout.HelpBox("编辑模式不会真的打开串口：进入 Play 模式后这里会出现「打开串口」按钮，运行时也能改参数。", MessageType.None);
        }

        // ------------------------------------------------------------ 拆包

        /// <summary>
        /// byte[] 按十六进制文本编辑。Unity 默认的数组控件要求逐项填十进制，
        /// 对着协议文档抄 AA 55 得先算成 170 85，非常容易敲错。
        /// </summary>
        private static void HexBytesRow(SerializedProperty prop, GUIContent label, string hint)
        {
            var bytes = HexBytesDrawer.ReadBytes(prop);
            var text = HexBytesDrawer.ToHex(bytes);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(label);
            EditorGUI.BeginChangeCheck();
            var edited = EditorGUILayout.DelayedTextField(text);
            if (EditorGUI.EndChangeCheck())
            {
                if (HexBytesDrawer.TryParse(edited, out var parsed, out var error))
                {
                    HexBytesDrawer.WriteBytes(prop, parsed);
                }
                else
                {
                    Debug.LogWarning($"[SerialPort] {label.text} 解析失败：{error}");
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("十六进制，空格可选，例如 " + hint, EditorStyles.miniLabel);
            EditorGUI.indentLevel--;
        }

        private void DrawFrameSection()
        {
            var frameProp = serializedObject.FindProperty("frameConfig");
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("拆包与校验", EditorStyles.boldLabel);

            var modeProp = frameProp.FindPropertyRelative("mode");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("拆包模式",
                "原始：每次读到的字节就是一帧，适合 A0、FF 这种事件型设备；\n分隔符：按 0D 0A 这类分隔符切帧；\n固定长度：每 N 字节一帧；\n包头+长度：先找包头再读长度字段，适合心电/压力这类高频量表设备。"));
            modeProp.enumValueIndex = EditorGUILayout.Popup(modeProp.enumValueIndex, ModeLabels);
            EditorGUILayout.EndHorizontal();

            var mode = (FrameMode)modeProp.enumValueIndex;
            switch (mode)
            {
                case FrameMode.Delimiter:
                    HexBytesRow(frameProp.FindPropertyRelative("delimiter"),
                        new GUIContent("分隔符", "十六进制，直接敲 0D 0A 或 0D0A，不用换算十进制。"),
                        "0D 0A（回车换行）");
                    EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("includeDelimiter"), new GUIContent("分隔符算进帧内容"));
                    break;
                case FrameMode.FixedLength:
                    EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("fixedLength"), new GUIContent("每帧字节数"));
                    break;
                case FrameMode.HeaderLength:
                    HexBytesRow(frameProp.FindPropertyRelative("header"),
                        new GUIContent("包头", "十六进制，直接敲 AA 55 或 AA55，不用换算十进制。"),
                        "AA 55");
                    EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("fixedTotalLength"), new GUIContent("固定总长", "大于 0 时直接按这个长度取帧，不再读长度字段。"));
                    using (new EditorGUI.DisabledScope(frameProp.FindPropertyRelative("fixedTotalLength").intValue > 0))
                    {
                        EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("lengthFieldOffset"), new GUIContent("长度字段位置", "相对帧首的偏移。包头占 2 字节时填 2。"));
                        EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("lengthFieldSize"), new GUIContent("长度字段字节数"));
                        EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("lengthFieldLittleEndian"), new GUIContent("长度字段低字节在前"));
                        EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("lengthIncludesHeader"), new GUIContent("长度包含包头"));
                    }
                    break;
            }

            var checksumProp = frameProp.FindPropertyRelative("checksum");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("校验码",
                "帧尾校验。设为非「无」后，接收时自动校验、不合格的帧丢弃；发送时 SendWithChecksum 会自动追加。"));
            checksumProp.enumValueIndex = EditorGUILayout.Popup(checksumProp.enumValueIndex, ChecksumLabels);
            EditorGUILayout.EndHorizontal();

            if ((ChecksumKind)checksumProp.enumValueIndex != ChecksumKind.None)
            {
                EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("checksumLittleEndian"), new GUIContent("校验码低字节在前", "CRC16/MODBUS 就是低字节在前。"));
            }

            if (!Advanced) return;

            EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("maxFrameLength"), new GUIContent("单帧最大字节数"));
            EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("maxPendingBytes"), new GUIContent("拆包缓冲上限"));
            EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("idleFlushMs"), new GUIContent("自动断帧 (ms)", "超过这个时间没有新字节，就把缓存里的残留当成最后一帧交出去。0 关闭。"));
            EditorGUILayout.PropertyField(frameProp.FindPropertyRelative("keepInvalidFrames"), new GUIContent("校验失败也交给上层", "排查协议时临时勾上，看看究竟收到了什么。"));
        }

        // ------------------------------------------------------------ 事件

        private void DrawEventSection()
        {
            var tableProp = serializedObject.FindProperty("eventTable");
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("事件", EditorStyles.boldLabel);

            EditorGUILayout.PropertyField(tableProp.FindPropertyRelative("startIndex"), new GUIContent("开始位",
                "从帧的第几个字节开始比对，第一个字节是 0。\n填负数表示从帧尾倒数：-1 是最后一个字节。"));
            EditorGUILayout.PropertyField(tableProp.FindPropertyRelative("codeLength"), new GUIContent("事件码长度",
                "所有事件码的字节数，至少 1。"));

            var rulesProp = tableProp.FindPropertyRelative("rules");
            var table = Device != null ? Device.EventTable : null;

            for (var i = 0; i < rulesProp.arraySize; i++)
            {
                var ruleProp = rulesProp.GetArrayElementAtIndex(i);
                var nameProp = ruleProp.FindPropertyRelative("name");
                var codeProp = ruleProp.FindPropertyRelative("code");

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(i + 1 + ".", GUILayout.Width(22f));
                nameProp.stringValue = EditorGUILayout.TextField(nameProp.stringValue, GUILayout.MinWidth(80f));
                codeProp.stringValue = EditorGUILayout.TextField(codeProp.stringValue, GUILayout.Width(96f));

                // 事件码长度对不上时当场标黄，比等到运行时静默不触发好。
                var warn = string.Empty;
                if (table != null && SerialEventRule.TryGetCodeStatic(codeProp.stringValue, out var codeBytes, out var codeError))
                {
                    if (codeBytes.Length != table.codeLength) warn = $"需要 {table.codeLength} 字节";
                }
                else
                {
                    warn = "非法十六进制";
                }

                if (!string.IsNullOrEmpty(warn))
                {
                    var style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(1f, 0.72f, 0.35f) } };
                    EditorGUILayout.LabelField(warn, style, GUILayout.Width(84f));
                }

                if (GUILayout.Button("✕", GUILayout.Width(22f)))
                {
                    rulesProp.DeleteArrayElementAtIndex(i);
                    break;
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("添加事件"))
            {
                rulesProp.InsertArrayElementAtIndex(rulesProp.arraySize);
                var added = rulesProp.GetArrayElementAtIndex(rulesProp.arraySize - 1);
                added.FindPropertyRelative("name").stringValue = "Event" + (rulesProp.arraySize);
                added.FindPropertyRelative("code").stringValue = "A0";
            }
            if (rulesProp.arraySize > 0 && GUILayout.Button("清空"))
            {
                rulesProp.ClearArray();
            }
            EditorGUILayout.EndHorizontal();

            if (rulesProp.arraySize == 0)
            {
                EditorGUILayout.HelpBox("还没有事件。按钮类设备常见做法：开始位 0、长度 1、事件码 A0 / A1。\n不需要事件、只想拿整帧数据的协议可以不配，直接接 onFrame。", MessageType.None);
            }
        }

        // ------------------------------------------------------------ 配置文件

        private void DrawConfigSection()
        {
            var device = Device;
            if (device == null) return;

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("配置文件", EditorStyles.boldLabel);

            var nameProp = serializedObject.FindProperty("configFileName");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("文件名",
                "留空 = 用本 GameObject 的名字，跟着物体改名走。\n填了就固定用这个名字，不受端口号和物体名影响。"));
            nameProp.stringValue = EditorGUILayout.TextField(nameProp.stringValue);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("loadConfigOnEnable"),
                new GUIContent("启动时读取配置", "OnEnable 时先读 JSON；文件存在时以文件里的参数为准，换机器只改文本不必重打包。"));

            // 路径是算出来的，标成只读的灰色文本框，和可编辑字段区分开。
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("路径", "由「文件名」自动算出，不能手改。"));
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.TextField(device.ConfigPath);
            }
            if (GUILayout.Button(new GUIContent("打开", "打开这个配置文件；文件还不存在时打开它所在的目录。"), GUILayout.Width(52f)))
            {
                OpenConfigFile(device.ConfigPath);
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

        private static void OpenConfigFile(string path)
        {
            if (System.IO.File.Exists(path))
            {
                // 配置是 StreamingAssets 里的纯 JSON，不是 Unity 资源，交给系统默认程序打开即可；
                // 走 AssetDatabase 会因为它不在 Assets 下刷出 Invalid AssetDatabase path 警告。
                EditorUtility.OpenWithDefaultApp(path);
                return;
            }

            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) EditorUtility.RevealInFinder(directory);
        }

        // 已删除：配置是 StreamingAssets 下的纯 JSON，不需要转成 Assets 相对路径。

        // ------------------------------------------------------------ 日志与事件

        private void DrawLogSection()
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("日志", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("logConnection"), new GUIContent("连接（打开/关闭）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("logFrames"), new GUIContent("帧（每帧一条，高频设备会刷屏）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("logEvents"), new GUIContent("事件（命中事件表时）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("logErrors"), new GUIContent("错误（建议保持开启）"));
        }

        private void DrawUnityEvents()
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("回调", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("onFrame"), new GUIContent("收到整帧", "（十六进制内容）每帧都触发，不管有没有命中事件。"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("onEvent"), new GUIContent("命中事件", "（事件名, 十六进制内容）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("onLinkFault"), new GUIContent("串口故障"));
        }

        // ------------------------------------------------------------ 高级

        private bool Advanced
        {
            get => EditorPrefs.GetBool(AdvancedKey, false);
            set => EditorPrefs.SetBool(AdvancedKey, value);
        }

        private void DrawAdvancedSection()
        {
            EditorGUILayout.Space(6f);
            var advanced = Advanced;
            var style = new GUIStyle(EditorStyles.toolbarButton);
            if (GUILayout.Button(advanced ? "收起高级选项" : "显示高级选项", style))
            {
                Advanced = !advanced;
                advanced = !advanced;
            }

            if (!advanced) return;

            EditorGUILayout.PropertyField(serializedObject.FindProperty("autoOpen"), new GUIContent("OnEnable 自动打开"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxFramesPerUpdate"), new GUIContent("每帧最多取帧"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("queueCapacity"), new GUIContent("帧队列上限"));

            if (Application.isPlaying && Device != null && Device.Link != null && Device.Link.PendingBytes > 0)
            {
                EditorGUILayout.HelpBox("拆包缓存里有 " + Device.Link.PendingBytes +
                                        " 字节还没凑成整帧。若一直涨，多半是拆包模式或包头设错了。", MessageType.Warning);
            }
        }

        // ------------------------------------------------------------ 统计

        private void DrawStatistics()
        {
            var stats = Device != null ? Device.Statistics : null;
            if (!Application.isPlaying || stats == null) return;

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("运行统计", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("接收", stats.BytesReceived + " 字节 / " + stats.FramesReceived + " 帧");
            EditorGUILayout.LabelField("发送", stats.BytesSent + " 字节 / " + stats.FramesSent + " 次");
            EditorGUILayout.LabelField("丢弃",
                stats.DiscardedFrames + " 帧 / " + stats.DiscardedBytes + " 字节 · 校验失败 " + stats.ChecksumFailures + " 帧 · 队列溢出 " + stats.DroppedFrames + " 帧");
            EditorGUILayout.LabelField("异常", stats.Faults + " 次");
        }

        private static int ArrayIndexOf<T>(T[] array, T value) where T : System.IComparable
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
