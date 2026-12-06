using System.Collections.Generic;
using System.IO;
using DreemurrStudio.SerialPortSystem.Core;
using DreemurrStudio.SerialPortSystem.DEMO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DreemurrStudio.SerialPortSystem.EditorTools
{
    /// <summary>
    /// 程序化生成 Tests/SerialPortDemo.unity。场景是随包分发的固定资产，
    /// 因此这里不注册菜单项，只在需要重建时由维护者通过脚本调用 <see cref="Build"/>。
    /// </summary>
    internal static class SerialPortDemoSceneBuilder
    {
        private const string ScenePath = "Packages/com.dreemurrstudio.serialport/Tests/SerialPortDemo.unity";
        private const string NotoFontPath = "Packages/com.dreemurrstudio.core/Tests/Fonts/NotoSansSC-Demo.asset";
        private const string RoundSpritePath = "Packages/com.dreemurrstudio.core/Tests/Art/ui_r12.png";

        private static readonly Color Bg = Hex("#12141A");
        private static readonly Color CardBg = Hex("#1A1F29");
        private static readonly Color CardLine = Hex("#2A3340");
        private static readonly Color FieldBg = Hex("#0E1117");
        private static readonly Color Text = Hex("#E9EEF7");
        private static readonly Color Muted = Hex("#9AA6B8");
        private static readonly Color Dim = Hex("#77839A");
        private static readonly Color Accent = Hex("#4DE1C1");
        private static readonly Color Amber = Hex("#FFB547");
        private static readonly Color Danger = Hex("#F2715F");

        private static TMP_FontAsset _font;
        private static Sprite _round;

        public static void Build()
        {
            LoadAssets();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Game 视图必须有相机，否则显示 NoDisplay；相机不参与 UI 渲染，只是给场景一个合法的渲染出口。
            var cameraGo = new GameObject("MainCamera", typeof(Camera), typeof(AudioListener));
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Bg;
            camera.orthographic = true;
            camera.transform.position = new Vector3(0f, 0f, -10f);

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var root = canvasGo.GetComponent<RectTransform>();

            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule))
                .GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            Object.FindFirstObjectByType<EventSystem>().sendNavigationEvents = false;

            Panel(root, "Background", 0f, 0f, 1920f, 1080f, Bg);

            Tmp(root, "Title", 60f, -22f, 900f, 34f, "串口通信演示", 26f, Text, FontStyles.Bold);
            Tmp(root, "Subtitle", 60f, -58f, 1200f, 20f,
                "左边调参 · 中间看数据 · 右下角不插硬件也能验证事件规则", 12f, Muted, FontStyles.Normal);

            var presenterGo = new GameObject("SerialPortDemo");
            var presenter = presenterGo.AddComponent<SerialPortDemoPresenter>();
            var device = CreateDevice(presenterGo.transform, "SerialPortDevice", "COM7");
            presenter.device = device;

            var deviceCard = Card(root, "DeviceCard", 60f, -80f, 600f, 764f, "01", "设备配置");
            var receiveCard = Card(root, "ReceiveCard", 680f, -80f, 640f, 764f, "02", "接收区");
            var sendCard = Card(root, "SendCard", 1340f, -80f, 520f, 764f, "03", "发送区");
            var simulateCard = Card(root, "SimulateCard", 60f, -846f, 1800f, 224f, "04", "模拟接收与推荐用例");

            BuildDevicePanel(deviceCard, presenter, device);
            BuildReceivePanel(receiveCard, presenter);
            BuildSendPanel(sendCard, presenter);
            BuildSimulatePanel(simulateCard, presenter);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath) ?? ".");
            EditorSceneManager.SaveScene(scene, ScenePath, true);
            AssetDatabase.SaveAssets();
            Debug.Log("[SerialPort] 演示场景已生成：" + ScenePath);
        }

        // ----------------------------------------------------------- 01 设备配置

        private static void BuildDevicePanel(RectTransform card, SerialPortDemoPresenter presenter, SerialPortDevice device)
        {
            var y = -60f;
            var labelW = 118f;
            var fieldX = 152f;
            var fieldW = 300f;

            Label(card, "PortLabel", 24f, y, labelW, 34f, "串口号");
            presenter.portDropdown = Dropdown(card, "PortDropdown", fieldX, y, fieldW, 34f, new[] { "COM7" });
            presenter.refreshPortsButton = Button(card, "RefreshPorts", 462f, y, 114f, 34f, "刷新", CardLine);
            y -= 40f;

            presenter.autoNameToggle = Toggle(card, "AutoName", fieldX, y, 300f, "自动匹配端口名");
            y -= 34f;

            Label(card, "PatternLabel", 24f, y, labelW, 32f, "匹配正则");
            presenter.namePatternInput = Input(card, "NamePattern", fieldX, y, fieldW, 32f, "COM[2-9]");
            y -= 40f;

            Label(card, "BaudLabel", 24f, y, labelW, 34f, "波特率");
            presenter.baudDropdown = Dropdown(card, "BaudDropdown", fieldX, y, 136f, 34f,
                new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800" });
            presenter.baudDropdown.value = 3;
            Label(card, "DataBitsLabel", 304f, y, 54f, 34f, "数据位");
            presenter.dataBitsDropdown = Dropdown(card, "DataBitsDropdown", 366f, y, 86f, 34f, new[] { "5", "6", "7", "8" });
            presenter.dataBitsDropdown.value = 3;
            y -= 42f;

            Label(card, "ParityLabel", 24f, y, labelW, 34f, "校验位");
            presenter.parityDropdown = Dropdown(card, "ParityDropdown", fieldX, y, 136f, 34f,
                new[] { "无 (None)", "奇 (Odd)", "偶 (Even)", "标记 (Mark)", "空格 (Space)" });
            Label(card, "StopBitsLabel", 304f, y, 54f, 34f, "停止位");
            presenter.stopBitsDropdown = Dropdown(card, "StopBitsDropdown", 366f, y, 86f, 34f, new[] { "1", "1.5", "2" });
            y -= 58f;

            presenter.openButton = Button(card, "OpenButton", 24f, y, 552f, 46f, "打开串口", Accent);
            y -= 56f;

            presenter.statusText = Tmp(card, "Status", 24f, y, 552f, 22f, "未连接", 14f, Dim, FontStyles.Bold);
            y -= 24f;

            presenter.configPathText = Tmp(card, "ConfigPath", 24f, y, 552f, 18f, string.Empty, 10f, Dim, FontStyles.Normal);
            presenter.configPathText.overflowMode = TextOverflowModes.Ellipsis;
            y -= 24f;

            HLine(card, "SepA", 24f, y, 552f, 1f, CardLine);
            y -= 14f;

            Label(card, "ModeLabel", 24f, y, labelW, 34f, "拆包模式");
            presenter.frameModeDropdown = Dropdown(card, "FrameModeDropdown", fieldX, y, fieldW, 34f,
                new[] { "原始（读到什么就是什么）", "分隔符", "固定长度", "包头 + 长度字段" });
            presenter.frameModeDropdown.value = 3;
            y -= 42f;

            // 三个模式专属行占用同一行位置，按当前模式显隐，避免面板里留一片空白。
            BuildDelimiterRow(card, presenter, labelW, fieldX, fieldW, y);
            BuildHeaderRow(card, presenter, labelW, fieldX, fieldW, y);
            BuildFixedLengthRow(card, presenter, labelW, fieldX, fieldW, y);
            y -= 42f;

            Label(card, "ChecksumLabel", 24f, y, 92f, 34f, "校验码");
            presenter.checksumDropdown = Dropdown(card, "ChecksumDropdown", 124f, y, 160f, 34f,
                new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
            Label(card, "IdleLabel", 296f, y, 92f, 34f, "自动断帧");
            presenter.idleFlushInput = Input(card, "IdleFlushInput", 396f, y, 84f, 34f, "6000");
            Tmp(card, "IdleUnit", 486f, y, 30f, 34f, "ms", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 42f;

            HLine(card, "SepB", 24f, y, 552f, 1f, CardLine);
            y -= 12f;

            Tmp(card, "EventTitle", 24f, y, 340f, 20f, "事件表", 12f, Amber, FontStyles.Bold);
            y -= 24f;

            Label(card, "StartLabel", 24f, y, 56f, 32f, "开始位");
            presenter.eventStartInput = Input(card, "EventStartInput", 84f, y, 62f, 32f, "0");
            Label(card, "LengthLabel", 158f, y, 52f, 32f, "长度");
            presenter.eventLengthInput = Input(card, "EventLengthInput", 214f, y, 56f, 32f, "1");
            Tmp(card, "StartHint", 282f, y, 294f, 32f,
                "从 0 数；负数 = 倒数第几字节", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 40f;

            presenter.eventRulesText = Tmp(card, "EventRules", 24f, y, 552f, 110f, string.Empty, 11f, Text, FontStyles.Normal);
            presenter.eventRulesText.textWrappingMode = TextWrappingModes.Normal;
            presenter.eventRulesText.lineSpacing = 3f;
            y -= 118f;

            HLine(card, "SepC", 24f, y, 552f, 1f, CardLine);
            y -= 14f;

            presenter.saveConfigButton = Button(card, "SaveConfig", 24f, y, 180f, 38f, "保存配置", CardLine);
            presenter.loadConfigButton = Button(card, "LoadConfig", 214f, y, 180f, 38f, "重新载入", CardLine);
            Tmp(card, "SaveHint", 408f, y, 168f, 38f,
                "运行时改完点保存才会落盘", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
        }

        private static void BuildDelimiterRow(RectTransform card, SerialPortDemoPresenter presenter,
            float labelW, float fieldX, float fieldW, float y)
        {
            var row = NewRow(card, "DelimiterRow", y);
            Label(row, "Label", 24f, 0f, labelW, 34f, "分隔符");
            presenter.delimiterInput = Input(row, "DelimiterInput", fieldX, 0f, fieldW, 34f, "0D 0A");
            Tmp(row, "Hint", fieldX + fieldW + 12f, 0f, 120f, 34f, "如 0D 0A", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.delimiterRow = row;
        }

        private static void BuildHeaderRow(RectTransform card, SerialPortDemoPresenter presenter,
            float labelW, float fieldX, float fieldW, float y)
        {
            var row = NewRow(card, "HeaderRow", y);
            Label(row, "Label", 24f, 0f, labelW, 34f, "包头");
            presenter.headerInput = Input(row, "HeaderInput", fieldX, 0f, fieldW, 34f, "AA 55");
            Tmp(row, "Hint", fieldX + fieldW + 12f, 0f, 120f, 34f, "如 AA 55", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.headerRow = row;
        }

        private static void BuildFixedLengthRow(RectTransform card, SerialPortDemoPresenter presenter,
            float labelW, float fieldX, float fieldW, float y)
        {
            var row = NewRow(card, "FixedLengthRow", y);
            Label(row, "Label", 24f, 0f, labelW, 34f, "固定长度");
            presenter.fixedLengthInput = Input(row, "FixedLengthInput", fieldX, 0f, 120f, 34f, "8");
            Tmp(row, "Hint", fieldX + 132f, 0f, 140f, 34f, "字节数", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.fixedLengthRow = row;
        }

        // ----------------------------------------------------------- 02 接收区

        private static void BuildReceivePanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -60f;

            presenter.filterConnection = Toggle(card, "FilterConnection", 24f, y, 96f, "连接");
            presenter.filterFrames = Toggle(card, "FilterFrames", 128f, y, 76f, "帧");
            presenter.filterEvents = Toggle(card, "FilterEvents", 212f, y, 96f, "事件");
            presenter.filterErrors = Toggle(card, "FilterErrors", 316f, y, 96f, "错误");
            Tmp(card, "FilterHint", 420f, y, 156f, 30f, "按类型筛选", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right, VerticalAlignmentOptions.Middle);
            y -= 40f;

            presenter.logScroll = ScrollView(card, "LogScroll", 24f, y, 592f, 520f, out var logContent);
            presenter.logContent = logContent;

            var line = Tmp(logContent, "LogLine", 0f, 0f, 560f, 18f, string.Empty, 11f, Text, FontStyles.Normal,
                TextAlignmentOptions.TopLeft, VerticalAlignmentOptions.Top);
            line.textWrappingMode = TextWrappingModes.Normal;
            line.overflowMode = TextOverflowModes.Overflow;
            line.lineSpacing = 2f;
            line.gameObject.SetActive(false);
            presenter.logLineTemplate = line;

            y -= 532f;

            presenter.counterText = Tmp(card, "Counter", 24f, y, 592f, 20f, "收 0 B  ·  发 0 B", 12f, Text, FontStyles.Normal);
            y -= 22f;
            presenter.discardText = Tmp(card, "Discard", 24f, y, 592f, 20f, "丢弃 0 B", 11f, Dim, FontStyles.Normal);
            y -= 30f;

            presenter.clearButton = Button(card, "ClearButton", 24f, y, 170f, 38f, "清空日志", CardLine);
            presenter.resetCountersButton = Button(card, "ResetCounters", 206f, y, 170f, 38f, "计数复位", CardLine);
            Tmp(card, "ScrollTip", 388f, y, 204f, 38f, "滚轮 / 拖动查看历史", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right, VerticalAlignmentOptions.Middle);
        }

        // ----------------------------------------------------------- 03 发送区

        private static void BuildSendPanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -60f;

            Tmp(card, "SendLabel", 24f, y, 200f, 20f, "发送内容（十六进制）", 12f, Muted, FontStyles.Bold);
            y -= 26f;

            var inputBg = Panel(card, "SendBg", 24f, y, 472f, 140f, FieldBg);
            Outline(inputBg.gameObject, CardLine);
            presenter.sendInput = Input(inputBg, "SendInput", 8f, -6f, 456f, 128f, "A0 01 02 03");
            presenter.sendInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            presenter.sendInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            presenter.sendInput.textComponent.textWrappingMode = TextWrappingModes.Normal;
            presenter.sendInput.textComponent.verticalAlignment = VerticalAlignmentOptions.Top;
            y -= 152f;

            Label(card, "ChecksumLabel", 24f, y, 92f, 34f, "追加校验码");
            presenter.sendChecksumDropdown = Dropdown(card, "SendChecksum", 124f, y, 180f, 34f,
                new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
            y -= 44f;

            presenter.sendButton = Button(card, "SendButton", 24f, y, 472f, 48f, "发 送", Accent);
            y -= 58f;

            presenter.sendPreviewText = Tmp(card, "Preview", 24f, y, 472f, 38f, string.Empty, 11f, Dim, FontStyles.Normal);
            presenter.sendPreviewText.textWrappingMode = TextWrappingModes.Normal;
            y -= 46f;

            HLine(card, "SepB", 24f, y, 472f, 1f, CardLine);
            y -= 14f;

            presenter.autoSendToggle = Toggle(card, "AutoSend", 24f, y, 120f, "定时发送");
            presenter.autoSendToggle.isOn = false;
            Label(card, "IntervalLabel", 156f, y, 52f, 30f, "间隔");
            presenter.autoSendIntervalInput = Input(card, "IntervalInput", 212f, y, 70f, 30f, "1.0");
            Tmp(card, "IntervalUnit", 288f, y, 30f, 30f, "秒", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 44f;

            HLine(card, "SepC", 24f, y, 472f, 1f, CardLine);
            y -= 16f;

            Tmp(card, "ExampleTitle", 24f, y, 300f, 20f, "常用示例", 12f, Muted, FontStyles.Bold);
            y -= 24f;

            var tips = Tmp(card, "Examples", 24f, y, 472f, 180f, string.Empty, 11f, Dim, FontStyles.Normal);
            tips.textWrappingMode = TextWrappingModes.Normal;
            tips.lineSpacing = 4f;
            tips.text =
                "A0 01 02 03\n" +
                "  -> 命中 A0 事件（默认协议）\n\n" +
                "A1 00 00 00\n" +
                "  -> 命中 A1 事件\n\n" +
                "01 06 00 18 00 01 FF FF\n" +
                "  -> 灯控类长帧，不命中事件，只当作数据帧\n\n" +
                "发出去的内容会按当前拆包/校验配置解析，\n" +
                "本机没有硬件时用右下角的模拟接收看效果。";
        }

        // ----------------------------------------------------------- 04 模拟接收

        private static void BuildSimulatePanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            // 左半：输入 + 两个按钮；右半：三条推荐用例，每列自带「复制 / 重新生成」。
            var inputBg = Panel(card, "SimBg", 24f, -76f, 380f, 82f, FieldBg);
            Outline(inputBg.gameObject, CardLine);
            presenter.simulateInput = Input(inputBg, "SimInput", 8f, -6f, 364f, 70f, "A0 01 02 03");
            presenter.simulateInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            presenter.simulateInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            presenter.simulateInput.textComponent.textWrappingMode = TextWrappingModes.Normal;
            presenter.simulateInput.textComponent.verticalAlignment = VerticalAlignmentOptions.Top;

            Tmp(card, "InputLabel", 24f, -56f, 300f, 18f, "模拟收到的数据（十六进制）", 11f, Muted, FontStyles.Bold);

            presenter.simulateButton = Button(card, "SimulateButton", 24f, -166f, 180f, 30f, "模拟接收", Accent);
            presenter.regenerateSamplesButton = Button(card, "RegenerateAll", 212f, -166f, 192f, 30f, "重新生成全部", CardLine);

            presenter.simulateHintText = Tmp(card, "SimHint", 24f, -200f, 1752f, 18f, string.Empty, 9f, Dim, FontStyles.Normal);
            presenter.simulateHintText.textWrappingMode = TextWrappingModes.NoWrap;
            presenter.simulateHintText.overflowMode = TextOverflowModes.Ellipsis;
            presenter.simulateHintText.text = string.Empty;

            var widths = new[] { 440f, 440f, 440f };
            for (var i = 0; i < 3; i++)
            {
                var x = 424f + i * (widths[i] + 12f);
                var column = NewRow(card, "Sample" + (i + 1), -56f);

                var text = Tmp(column, "Text", x, 0f, widths[i], 40f, string.Empty, 10f, Text, FontStyles.Normal);
                text.textWrappingMode = TextWrappingModes.Normal;
                text.lineSpacing = 2f;
                text.overflowMode = TextOverflowModes.Ellipsis;
                presenter.sampleTexts[i] = text;

                presenter.sampleCopyButtons[i] = Button(column, "Copy", x, -44f, 210f, 28f, "复制", CardLine);
                presenter.sampleRegenButtons[i] = Button(column, "Regen", x + 220f, -44f, 210f, 28f, "重新生成", CardLine);
            }
        }

        // ----------------------------------------------------------- 数据

        private static SerialPortDevice CreateDevice(Transform parent, string name, string portName)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.SetActive(false);

            var device = go.AddComponent<SerialPortDevice>();
            var so = new SerializedObject(device);

            var settings = so.FindProperty("settings");
            settings.FindPropertyRelative("portName").stringValue = portName;
            settings.FindPropertyRelative("baudRate").intValue = 9600;
            settings.FindPropertyRelative("dataBits").intValue = 8;
            settings.FindPropertyRelative("parity").enumValueIndex = 0;
            settings.FindPropertyRelative("stopBits").enumValueIndex = 0;

            so.FindProperty("autoOpen").boolValue = false;
            so.FindProperty("loadConfigOnEnable").boolValue = false;
            so.FindProperty("logConnection").boolValue = true;
            so.FindProperty("logFrames").boolValue = false;
            so.FindProperty("logEvents").boolValue = true;
            so.FindProperty("logErrors").boolValue = true;

            // 演示协议：AA 55 <长度> <载荷...> <CRC16-MODBUS 小端>，长度不含包头也不含校验码。
            var frame = so.FindProperty("frameConfig");
            frame.FindPropertyRelative("mode").enumValueIndex = (int)FrameMode.HeaderLength;
            frame.FindPropertyRelative("checksum").enumValueIndex = (int)ChecksumKind.Crc16Modbus;
            frame.FindPropertyRelative("lengthFieldOffset").intValue = 2;
            frame.FindPropertyRelative("lengthFieldSize").intValue = 1;
            frame.FindPropertyRelative("lengthFieldLittleEndian").boolValue = true;
            frame.FindPropertyRelative("lengthIncludesHeader").boolValue = false;
            frame.FindPropertyRelative("fixedTotalLength").intValue = 0;
            frame.FindPropertyRelative("idleFlushMs").intValue = 6000;

            var header = frame.FindPropertyRelative("header");
            header.arraySize = 2;
            header.GetArrayElementAtIndex(0).intValue = 0xAA;
            header.GetArrayElementAtIndex(1).intValue = 0x55;

            // 事件窗口取载荷第 1 个字节（帧内第 4 个字节，索引 3）。
            var table = so.FindProperty("eventTable");
            table.FindPropertyRelative("startIndex").intValue = 3;
            table.FindPropertyRelative("codeLength").intValue = 1;
            AddRule(table.FindPropertyRelative("rules"), "按钮 A0", "A0");
            AddRule(table.FindPropertyRelative("rules"), "按钮 A1", "A1");
            AddRule(table.FindPropertyRelative("rules"), "设备 B1", "B1");

            so.ApplyModifiedPropertiesWithoutUndo();
            go.SetActive(true);
            return device;
        }

        private static void AddRule(SerializedProperty rules, string name, string code)
        {
            var index = rules.arraySize;
            rules.InsertArrayElementAtIndex(index);
            var rule = rules.GetArrayElementAtIndex(index);
            rule.FindPropertyRelative("name").stringValue = name;
            rule.FindPropertyRelative("code").stringValue = code;
        }

        // ----------------------------------------------------------- 基础控件

        private static RectTransform Card(RectTransform root, string name, float x, float y, float w, float h,
            string index, string title)
        {
            var card = Panel(root, name, x, y, w, h, CardBg);
            Outline(card.gameObject, CardLine);

            var idx = Panel(card, "Idx", 24f, -20f, 34f, 20f, Accent);
            Tmp(idx, "Text", 0f, 0f, 34f, 20f, index, 11f, Hex("#08130F"), FontStyles.Bold,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);

            Tmp(card, "Title", 72f, -20f, 460f, 22f, title, 15f, Text, FontStyles.Bold);
            HLine(card, "Sep", 24f, -50f, w - 48f, 1f, CardLine);
            return card;
        }

        private static RectTransform NewRow(RectTransform parent, string name, float y)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(0f, 0f);
            return rt;
        }

        private static TMP_Text Label(RectTransform parent, string name, float x, float y, float w, float h, string text)
        {
            return Tmp(parent, name, x, y, w, h, text, 12f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
        }

        private static RectTransform Panel(RectTransform parent, string name, float x, float y, float w, float h,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);

            var image = go.GetComponent<Image>();
            image.color = color;
            image.sprite = _round;
            image.type = _round != null ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return rt;
        }

        private static void Stretch(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static TMP_Text Tmp(RectTransform parent, string name, float x, float y, float w, float h,
            string text, float size, Color color, FontStyles style,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft,
            VerticalAlignmentOptions vertical = VerticalAlignmentOptions.Top)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = align;
            tmp.verticalAlignment = vertical;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            if (_font != null) tmp.font = _font;
            return tmp;
        }

        private static Button Button(RectTransform parent, string name, float x, float y, float w, float h,
            string label, Color background)
        {
            var rt = Panel(parent, name, x, y, w, h, background);
            var image = rt.GetComponent<Image>();
            image.raycastTarget = true;
            image.type = Image.Type.Sliced;

            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            button.colors = colors;

            var textColor = background == CardLine ? Text : Hex("#08130F");
            var tmp = Tmp(rt, "Label", 0f, 0f, w, h, label, 13f, textColor, FontStyles.Bold,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);
            Stretch(tmp.rectTransform, 0f, 0f, 0f, 0f);
            return button;
        }

        private static Toggle Toggle(RectTransform parent, string name, float x, float y, float w, string label)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, 30f);

            var box = Panel(rt, "Box", 0f, -4f, 22f, 22f, FieldBg);
            box.GetComponent<Image>().raycastTarget = true;
            Outline(box.gameObject, CardLine);

            var check = Panel(box, "Check", 5f, -5f, 12f, 12f, Accent);

            var text = Tmp(rt, "Label", 32f, 0f, w - 32f, 30f, label, 12f, Text, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);

            var toggle = go.AddComponent<Toggle>();
            toggle.targetGraphic = box.GetComponent<Image>();
            toggle.graphic = check.GetComponent<Image>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.isOn = true;
            check.gameObject.SetActive(true);
            check.GetComponent<Image>().enabled = true;
            return toggle;
        }

        private static TMP_InputField Input(RectTransform parent, string name, float x, float y, float w, float h,
            string value)
        {
            var bg = Panel(parent, name, x, y, w, h, FieldBg);
            var bgImage = bg.GetComponent<Image>();
            bgImage.raycastTarget = true;
            bgImage.type = Image.Type.Sliced;
            Outline(bg.gameObject, CardLine);

            var field = bg.gameObject.AddComponent<TMP_InputField>();

            var text = Tmp(bg, "Text", 0f, 0f, w, h, string.Empty, 12f, Text, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            // 撑满输入框内边距：只设 sizeDelta 的话多行输入会按 0 宽度逐字换行。
            Stretch(text.rectTransform, 10f, 4f, 10f, 4f);
            text.alignment = TextAlignmentOptions.Left;

            var placeholder = Tmp(bg, "Placeholder", 0f, 0f, w, h, "输入", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            Stretch(placeholder.rectTransform, 10f, 4f, 10f, 4f);
            placeholder.alignment = TextAlignmentOptions.Left;

            field.textViewport = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.targetGraphic = bgImage;
            field.pointSize = 12f;
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.text = value;
            return field;
        }

        private static TMP_Dropdown Dropdown(RectTransform parent, string name, float x, float y, float w, float h,
            string[] options)
        {
            var bg = Panel(parent, name, x, y, w, h, FieldBg);
            var bgImage = bg.GetComponent<Image>();
            bgImage.raycastTarget = true;
            bgImage.type = Image.Type.Sliced;
            Outline(bg.gameObject, CardLine);

            var caption = Tmp(bg, "Caption", 10f, 0f, w - 38f, h, options.Length > 0 ? options[0] : string.Empty,
                12f, Text, FontStyles.Normal, TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            Tmp(bg, "Arrow", w - 24f, 0f, 14f, h, "v", 11f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);

            var template = BuildDropdownTemplate(bg, w, h, out var itemLabel, out var itemToggle);

            var dropdown = bg.gameObject.AddComponent<TMP_Dropdown>();
            dropdown.targetGraphic = bgImage;
            dropdown.template = template;
            dropdown.captionText = caption;
            dropdown.itemText = itemLabel;
            dropdown.itemImage = null;
            dropdown.navigation = new Navigation { mode = Navigation.Mode.None };
            dropdown.ClearOptions();
            dropdown.AddOptions(new List<string>(options));
            dropdown.RefreshShownValue();

            // itemToggle 只用于把模板里的 Toggle 存下来，避免被当作未引用对象优化掉。
            if (itemToggle != null) itemToggle.isOn = false;
            template.gameObject.SetActive(false);
            return dropdown;
        }

        private static RectTransform BuildDropdownTemplate(RectTransform parent, float w, float rowHeight,
            out TMP_Text itemLabel, out Toggle itemToggle)
        {
            var template = Panel(parent, "Template", 0f, -rowHeight, w, 148f, FieldBg);
            var templateImage = template.GetComponent<Image>();
            templateImage.raycastTarget = true;
            templateImage.type = Image.Type.Sliced;
            Outline(template.gameObject, CardLine);

            var scroll = template.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = Panel(template, "Viewport", 0f, 0f, w, 148f, new Color(0f, 0f, 0f, 0f));
            Stretch(viewport, 4f, 4f, 4f, 4f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content", typeof(RectTransform));
            var content = contentGo.GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, rowHeight);

            var itemGo = new GameObject("Item", typeof(RectTransform), typeof(Toggle));
            var item = itemGo.GetComponent<RectTransform>();
            item.SetParent(content, false);
            item.anchorMin = new Vector2(0f, 1f);
            item.anchorMax = new Vector2(1f, 1f);
            item.pivot = new Vector2(0.5f, 1f);
            item.anchoredPosition = Vector2.zero;
            item.sizeDelta = new Vector2(0f, rowHeight);

            var itemBg = Panel(item, "Item Background", 0f, 0f, w, rowHeight, new Color(0f, 0f, 0f, 0f));
            Stretch(itemBg, 0f, 0f, 0f, 0f);
            itemBg.GetComponent<Image>().raycastTarget = true;

            var check = Panel(itemBg, "Item Checkmark", 8f, -9f, 12f, 12f, Accent);

            itemLabel = Tmp(itemBg, "Item Label", 26f, 0f, w - 40f, rowHeight, string.Empty, 12f, Text, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);

            itemToggle = itemGo.GetComponent<Toggle>();
            itemToggle.targetGraphic = itemBg.GetComponent<Image>();
            itemToggle.graphic = check.GetComponent<Image>();
            itemToggle.navigation = new Navigation { mode = Navigation.Mode.None };
            itemToggle.isOn = false;

            scroll.viewport = viewport;
            scroll.content = content;
            return template;
        }

        private static ScrollRect ScrollView(RectTransform parent, string name, float x, float y, float w, float h,
            out RectTransform content)
        {
            var bg = Panel(parent, name, x, y, w, h, FieldBg);
            Outline(bg.gameObject, CardLine);

            var viewport = Panel(bg, "Viewport", 0f, 0f, w, h, new Color(0f, 0f, 0f, 0f));
            Stretch(viewport, 10f, 8f, 12f, 8f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content", typeof(RectTransform));
            content = contentGo.GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 0f);

            var layout = contentGo.AddComponent<VerticalLayoutGroup>();
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = 6f;
            layout.padding = new RectOffset(0, 4, 0, 4);

            var fitter = contentGo.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = bg.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;
            return scroll;
        }

        private static void HLine(RectTransform parent, string name, float x, float y, float w, float h, Color color)
        {
            Panel(parent, name, x, y, w, h, color);
        }

        private static void Outline(GameObject go, Color color)
        {
            var outline = go.GetComponent<Outline>();
            if (outline == null) outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(1f, -1f);
            outline.useGraphicAlpha = false;
        }

        // ----------------------------------------------------------- 资源

        private static void LoadAssets()
        {
            _font = LoadFont();
            _round = EnsureSprite(RoundSpritePath, 12);
        }

        private static TMP_FontAsset LoadFont()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(NotoFontPath);
            if (font != null) return font;

            // 串口包不依赖 com.dreemurrstudio.core：core 不在工程里时退回到任何可用的 TMP 字体。
            var guids = AssetDatabase.FindAssets("t:TMP_FontAsset");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var candidate = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                if (candidate != null) return candidate;
            }

            Debug.LogWarning("[SerialPort] 找不到 TMP 字体资产，演示场景文字可能不显示。");
            return null;
        }

        private static Sprite EnsureSprite(string path, int border)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null) return null;

            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                var dirty = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    dirty = true;
                }
                if (importer.spriteImportMode != SpriteImportMode.Single)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                    dirty = true;
                }
                if (importer.spriteBorder != new Vector4(border, border, border, border))
                {
                    importer.spriteBorder = new Vector4(border, border, border, border);
                    dirty = true;
                }
                if (importer.mipmapEnabled)
                {
                    importer.mipmapEnabled = false;
                    dirty = true;
                }
                if (dirty) importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            return color;
        }
    }
}
