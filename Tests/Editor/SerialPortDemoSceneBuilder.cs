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
        private static readonly Color ScrollbarHandle = Hex("#5C6A80");

        private static TMP_FontAsset _font;
        private static Sprite _round;

        public static void Build()
        {
            LoadAssets();

            // 重建会覆盖场景文件里手工调过的排版，所以先把上一份留底。
            // 有人在编辑器里改过 UI 再来跑构建时，这份 .bak 就是唯一的退路。
            BackupExistingScene();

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
            Tmp(root, "Subtitle", 60f, -58f, 1500f, 20f,
                "左边调参 · 中间看数据 · 右边发送与模拟接收（不插硬件也能验证事件规则）", 12f, Muted, FontStyles.Normal);

            var presenterGo = new GameObject("SerialPortDemo");
            var presenter = presenterGo.AddComponent<SerialPortDemoPresenter>();
            // 设备脚本挂在场景根下，而不是塞进 SerialPortDemo 里：它是这个包的核心组件，
            // 使用者在层级里一眼就能看到并选中它，不必先展开演示对象。
            var device = CreateDevice(null, "SerialPortDevice", "COM7");
            presenter.device = device;

            var deviceCard = Card(root, "DeviceCard", 60f, -74f, 600f, 950f, "01", "设备配置");
            var receiveCard = Card(root, "ReceiveCard", 680f, -74f, 640f, 950f, "02", "接收区");
            var sendCard = Card(root, "SendCard", 1340f, -74f, 520f, 950f, "03", "发送 / 模拟接收");

            BuildDevicePanel(deviceCard, presenter, device);
            BuildReceivePanel(receiveCard, presenter);
            BuildSendPanel(sendCard, presenter);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath) ?? ".");
            EditorSceneManager.SaveScene(scene, ScenePath, true);
            AssetDatabase.SaveAssets();
            Debug.Log("[SerialPort] 演示场景已生成：" + ScenePath);
        }

        /// <summary>
        /// 把现有场景留底一份，只留最近一份。场景不存在时什么也不做。
        /// 备份放在工程的 Temp/ 下：那是 Unity 自己也会忽略的目录，
        /// 不会给包仓库添一个永远在变的二进制文件。
        /// </summary>
        private static void BackupExistingScene()
        {
            if (!File.Exists(ScenePath))
            {
                return;
            }

            var backupDir = Path.Combine("Temp", "SceneBackups");
            var backupPath = Path.Combine(backupDir, Path.GetFileName(ScenePath) + ".bak");
            try
            {
                Directory.CreateDirectory(backupDir);
                File.Copy(ScenePath, backupPath, true);
                Debug.Log("[SerialPort] 已备份原场景：" + backupPath);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[SerialPort] 备份原场景失败，继续重建：" + ex.Message);
            }
        }

        // ----------------------------------------------------------- 01 设备配置

        private static void BuildDevicePanel(RectTransform card, SerialPortDemoPresenter presenter, SerialPortDevice device)
        {
            var y = -60f;
            var labelW = 118f;
            var fieldX = 152f;
            var fieldW = 300f;

            Label(card, "PortLabel", 24f, y, labelW, 34f, "串口号");
            presenter.portDropdown = Dropdown(card, "PortDropdown", fieldX, y, fieldW, 34f,
                new[] { "（自动匹配）", "COM7", "（手动输入）" });
            presenter.refreshPortsButton = Button(card, "RefreshPorts", 462f, y, 114f, 34f, "刷新", CardLine);
            y -= 40f;

            // 正则只在「自动匹配」下才有意义，Presenter 会把非自动状态的输入框灰掉。
            var patternRow = NewRow(card, "NamePatternRow", y);
            Label(patternRow, "Label", 24f, 0f, labelW, 32f, "匹配正则");
            presenter.namePatternInput = Input(patternRow, "NamePattern", fieldX, 0f, fieldW, 32f, "COM[2-9]");
            Tmp(patternRow, "Hint", 462f, 0f, 114f, 32f, "如 COM(6|7|8)", 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.namePatternRow = patternRow;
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
            y -= 46f;

            presenter.openButton = Button(card, "OpenButton", 24f, y, 552f, 46f, "打开串口", Accent);
            y -= 52f;

            presenter.statusText = Tmp(card, "Status", 24f, y, 552f, 22f, "未连接", 14f, Dim, FontStyles.Bold,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 22f;

            presenter.configPathText = Tmp(card, "ConfigPath", 24f, y, 552f, 18f, string.Empty, 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.configPathText.overflowMode = TextOverflowModes.Ellipsis;
            y -= 26f;

            HLine(card, "SepA", 24f, y, 552f, 1f, CardLine);
            y -= 12f;

            Label(card, "ModeLabel", 24f, y, labelW, 34f, "拆包模式");
            presenter.frameModeDropdown = Dropdown(card, "FrameModeDropdown", fieldX, y, fieldW, 34f,
                new[] { "原始（读到什么就是什么）", "分隔符", "固定长度", "包头 + 长度字段" });
            presenter.frameModeDropdown.value = 3;
            y -= 40f;

            // 三个模式专属行占用同一行位置，按当前模式显隐，避免面板里留一片空白。
            BuildDelimiterRow(card, presenter, labelW, fieldX, fieldW, y);
            BuildHeaderRow(card, presenter, labelW, fieldX, fieldW, y);
            BuildFixedLengthRow(card, presenter, labelW, fieldX, fieldW, y);
            BuildHeaderLengthRow(card, presenter, labelW, fieldX, fieldW, y - 38f);
            // 包头模式要放两行（包头一行、长度字段一行），其它模式只有一行，第二行留空。
            y -= 76f;

            Label(card, "ChecksumLabel", 24f, y, 92f, 34f, "校验码");
            presenter.checksumDropdown = Dropdown(card, "ChecksumDropdown", 124f, y, 160f, 34f,
                new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
            Label(card, "IdleLabel", 296f, y, 92f, 34f, "自动断帧");
            presenter.idleFlushInput = Input(card, "IdleFlushInput", 396f, y, 84f, 34f, "6000");
            Tmp(card, "IdleUnit", 486f, y, 30f, 34f, "ms", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 34f;

            HLine(card, "SepB", 24f, y, 552f, 1f, CardLine);
            y -= 12f;

            Tmp(card, "EventTitle", 24f, y, 340f, 20f, "事件表", 12f, Amber, FontStyles.Bold);
            y -= 22f;

            Label(card, "StartLabel", 24f, y, 56f, 32f, "开始位");
            presenter.eventStartInput = Input(card, "EventStartInput", 84f, y, 62f, 32f, "3");
            Label(card, "LengthLabel", 158f, y, 52f, 32f, "长度");
            presenter.eventLengthInput = Input(card, "EventLengthInput", 214f, y, 56f, 32f, "1");
            Tmp(card, "StartHint", 282f, y, 294f, 32f,
                "从 0 数；负数 = 倒数第几字节", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 38f;

            // 事件列表做成滚动视窗：条目多时不会把面板撑破，运行时可以逐条增删改。
            var eventScroll = ScrollView(card, "EventScroll", 24f, y, 552f, 230f, out var eventContent);
            presenter.eventListContent = eventContent;
            presenter.eventRuleRowTemplate = RuleRow(eventContent);
            y -= 240f;

            presenter.eventHintText = Tmp(card, "EventHint", 24f, y, 552f, 18f, string.Empty, 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 24f;

            presenter.eventAddButton = Button(card, "EventAdd", 24f, y, 180f, 30f, "添加事件", CardLine);
            presenter.eventClearButton = Button(card, "EventClear", 214f, y, 120f, 30f, "清空", CardLine);
            Tmp(card, "EventTip", 344f, y, 232f, 30f, "改完即生效，无需重开串口", 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 36f;

            HLine(card, "SepC", 24f, y, 552f, 1f, CardLine);
            y -= 12f;

            presenter.saveConfigButton = Button(card, "SaveConfig", 24f, y, 180f, 38f, "保存配置", CardLine);
            presenter.loadConfigButton = Button(card, "LoadConfig", 214f, y, 180f, 38f, "重新载入", CardLine);
            Tmp(card, "SaveHint", 408f, y, 168f, 38f,
                "运行时改完点保存才会落盘", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
        }

        /// <summary>事件列表里的一行：序号 / 事件名 / 事件码 / 提示 / 删除。运行时克隆它。</summary>
        private static GameObject RuleRow(RectTransform content)
        {
            var go = new GameObject("EventRuleRow", typeof(RectTransform), typeof(LayoutElement));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(content, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, 36f);

            var layout = go.GetComponent<LayoutElement>();
            layout.minHeight = 36f;
            layout.preferredHeight = 36f;

            Tmp(rt, "Index", 4f, -2f, 20f, 32f, "1", 10f, Dim, FontStyles.Bold,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);
            Input(rt, "Name", 28f, -2f, 196f, 32f, string.Empty);
            Input(rt, "Code", 230f, -2f, 104f, 32f, string.Empty);
            Tmp(rt, "Hint", 340f, -2f, 148f, 32f, string.Empty, 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            Button(rt, "Delete", 494f, -2f, 32f, 32f, "删", CardLine);

            go.SetActive(false);
            return go;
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

        /// <summary>
        /// 包头+长度模式专用行：长度字段在哪、几个字节、是否含包头、固定总长。
        /// 这些项缺一个就说不清帧有多长，光有「包头」字段是不够的。
        /// </summary>
        private static void BuildHeaderLengthRow(RectTransform card, SerialPortDemoPresenter presenter,
            float labelW, float fieldX, float fieldW, float y)
        {
            var row = NewRow(card, "HeaderLengthRow", y);

            Tmp(row, "OffsetLabel", 24f, 0f, 58f, 32f, "长度位置", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.headerLengthOffsetInput = Input(row, "LengthOffsetInput", 86f, 0f, 48f, 32f, "2");

            Tmp(row, "SizeLabel", 142f, 0f, 50f, 32f, "字节数", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.headerLengthSizeInput = Input(row, "LengthSizeInput", 196f, 0f, 44f, 32f, "1");

            presenter.headerLengthIncludesHeaderToggle = Toggle(row, "IncludesHeader", 252f, 0f, 84f, "含包头");

            Tmp(row, "TotalLabel", 350f, 0f, 58f, 32f, "固定总长", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.headerFixedTotalInput = Input(row, "FixedTotalInput", 414f, 0f, 58f, 32f, "0");
            Tmp(row, "TotalHint", 478f, 0f, 74f, 32f, "0=读长度", 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);

            presenter.headerLengthRow = row;
            row.gameObject.SetActive(false);
        }

        // ----------------------------------------------------------- 02 接收区

        private static void BuildReceivePanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -60f;

            presenter.filterConnection = Toggle(card, "FilterConnection", 24f, y, 96f, "连接");
            presenter.filterFrames = Toggle(card, "FilterFrames", 128f, y, 76f, "帧");
            presenter.filterEvents = Toggle(card, "FilterEvents", 212f, y, 96f, "事件");
            presenter.filterErrors = Toggle(card, "FilterErrors", 316f, y, 96f, "错误");
            Tmp(card, "FilterHint", 420f, y, 196f, 30f, "按类型筛选", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right, VerticalAlignmentOptions.Middle);
            y -= 40f;

            presenter.logScroll = ScrollView(card, "LogScroll", 24f, y, 592f, 720f, out var logContent);
            presenter.logContent = logContent;

            var line = Tmp(logContent, "LogLine", 0f, 0f, 560f, 18f, string.Empty, 11f, Text, FontStyles.Normal,
                TextAlignmentOptions.TopLeft, VerticalAlignmentOptions.Top);
            line.textWrappingMode = TextWrappingModes.Normal;
            line.overflowMode = TextOverflowModes.Overflow;
            line.lineSpacing = 2f;
            line.gameObject.SetActive(false);
            presenter.logLineTemplate = line;

            y -= 732f;

            presenter.counterText = Tmp(card, "Counter", 24f, y, 592f, 20f, "收 0 B  ·  发 0 B", 12f, Text, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 22f;
            presenter.discardText = Tmp(card, "Discard", 24f, y, 592f, 20f, "丢弃 0 帧", 11f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 28f;

            presenter.clearButton = Button(card, "ClearButton", 24f, y, 170f, 38f, "清空日志", CardLine);
            presenter.resetCountersButton = Button(card, "ResetCounters", 206f, y, 170f, 38f, "计数复位", CardLine);
            Tmp(card, "ScrollTip", 388f, y, 204f, 38f, "滚轮 / 拖动查看历史", 10f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right, VerticalAlignmentOptions.Middle);
        }

        // ----------------------------------------------------------- 03 发送 + 模拟接收

        private static void BuildSendPanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -60f;

            Tmp(card, "SendLabel", 24f, y, 300f, 20f, "发送内容（十六进制）", 12f, Muted, FontStyles.Bold);
            y -= 22f;

            var inputBg = Panel(card, "SendBg", 24f, y, 472f, 132f, FieldBg);
            Outline(inputBg.gameObject, CardLine);
            presenter.sendInput = Input(inputBg, "SendInput", 8f, -6f, 456f, 120f, "A0 01 02 03");
            presenter.sendInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            presenter.sendInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            presenter.sendInput.textComponent.textWrappingMode = TextWrappingModes.Normal;
            presenter.sendInput.textComponent.verticalAlignment = VerticalAlignmentOptions.Top;
            y -= 142f;

            Label(card, "ChecksumLabel", 24f, y, 92f, 34f, "追加校验码");
            presenter.sendChecksumDropdown = Dropdown(card, "SendChecksum", 124f, y, 180f, 34f,
                new[] { "无", "CRC16-MODBUS", "XOR8", "SUM8", "SUM16" });
            y -= 42f;

            presenter.sendButton = Button(card, "SendButton", 24f, y, 472f, 44f, "发 送", Accent);
            y -= 50f;

            presenter.sendPreviewText = Tmp(card, "Preview", 24f, y, 472f, 38f, string.Empty, 11f, Dim, FontStyles.Normal);
            presenter.sendPreviewText.textWrappingMode = TextWrappingModes.Normal;
            y -= 40f;

            HLine(card, "SepB", 24f, y, 472f, 1f, CardLine);
            y -= 12f;

            presenter.autoSendToggle = Toggle(card, "AutoSend", 24f, y, 130f, "定时发送");
            presenter.autoSendToggle.isOn = false;
            Label(card, "IntervalLabel", 166f, y, 52f, 30f, "间隔");
            presenter.autoSendIntervalInput = Input(card, "IntervalInput", 222f, y, 70f, 30f, "1.0");
            Tmp(card, "IntervalUnit", 298f, y, 30f, 30f, "秒", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 38f;

            HLine(card, "SepC", 24f, y, 472f, 1f, CardLine);
            y -= 14f;

            Tmp(card, "SimTitle", 24f, y, 472f, 20f, "模拟接收", 12f, Amber, FontStyles.Bold);
            y -= 22f;

            var simBg = Panel(card, "SimBg", 24f, y, 472f, 110f, FieldBg);
            Outline(simBg.gameObject, CardLine);
            presenter.simulateInput = Input(simBg, "SimInput", 8f, -6f, 456f, 98f, "A0 01 02 03");
            presenter.simulateInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            presenter.simulateInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            presenter.simulateInput.textComponent.textWrappingMode = TextWrappingModes.Normal;
            presenter.simulateInput.textComponent.verticalAlignment = VerticalAlignmentOptions.Top;
            y -= 120f;

            presenter.simulateChecksumToggle = Toggle(card, "SimChecksum", 24f, y, 236f, "追加对应校验码");
            presenter.simulateChecksumToggle.isOn = false;
            Tmp(card, "SimChecksumHint", 268f, y, 228f, 30f, "勾选后按当前配置补校验码", 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 38f;

            presenter.simulateButton = Button(card, "SimulateButton", 24f, y, 150f, 36f, "模拟接收", Accent);
            presenter.simulateAutoToggle = Toggle(card, "SimAuto", 186f, y, 116f, "定时发送");
            presenter.simulateAutoToggle.isOn = false;
            presenter.simulateAutoIntervalInput = Input(card, "SimInterval", 306f, y + 3f, 64f, 30f, "1.0");
            Tmp(card, "SimIntervalUnit", 374f, y, 30f, 36f, "秒", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 44f;

            presenter.simulateHintText = Tmp(card, "SimHint", 24f, y, 472f, 52f, string.Empty, 10f, Dim, FontStyles.Normal);
            presenter.simulateHintText.textWrappingMode = TextWrappingModes.Normal;
            presenter.simulateHintText.lineSpacing = 2f;
            y -= 56f;

            HLine(card, "SepD", 24f, y, 472f, 1f, CardLine);
            y -= 14f;

            // 「刷新全部用例」挪到推荐用例标题行右侧，标题和说明各占一行，比把按钮挤在模拟接收那一排更清爽。
            Tmp(card, "SampleTitle", 24f, y, 300f, 20f, "推荐用例", 12f, Amber, FontStyles.Bold);
            presenter.regenerateSamplesButton = Button(card, "RegenerateAll", 344f, y - 6f, 128f, 30f, "刷新全部用例", CardLine);
            y -= 24f;

            Tmp(card, "SampleTip", 24f, y, 472f, 18f, "按当前配置生成，可直接复制", 9f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 22f;

            // 三条用例的位置固定：会触发事件 / 只接收不触发 / 会被丢弃。
            // 造不出数据时这一格显示两行：标题 + 「不存在示例：原因」，原因控制在能放下的一行内。
            for (var i = 0; i < 3; i++)
            {
                var rowY = y - i * 60f;
                var text = Tmp(card, "Sample" + (i + 1), 24f, rowY, 472f, 30f, string.Empty, 10f, Text, FontStyles.Normal);
                text.textWrappingMode = TextWrappingModes.Normal;
                text.lineSpacing = 2f;
                text.overflowMode = TextOverflowModes.Ellipsis;
                presenter.sampleTexts[i] = text;

                presenter.sampleCopyButtons[i] = Button(card, "SampleCopy" + (i + 1), 24f, rowY - 26f, 100f, 24f, "复制", CardLine);
                presenter.sampleRegenButtons[i] = Button(card, "SampleRegen" + (i + 1), 132f, rowY - 26f, 100f, 24f, "重新生成", CardLine);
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
            Stretch(viewport, 10f, 8f, ScrollbarWidth + 14f, 8f);
            viewport.gameObject.AddComponent<RectMask2D>();

            // ScrollRect 的拖拽靠 GraphicRaycaster 命中 Graphic 才会收到拖动事件。
            // 面板里的 Image 一律 raycastTarget=false，这里必须单独打开，否则鼠标滚轮与拖动都不响应。
            viewport.GetComponent<Image>().raycastTarget = true;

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
            AddVerticalScrollbar(scroll);
            return scroll;
        }

        /// <summary>滚动条宽度：视窗右侧留出的槽位宽度。</summary>
        private const float ScrollbarWidth = 10f;

        /// <summary>
        /// 给 ScrollRect 加一条常驻的纵向滚动条：既提示「这块内容可以滚」，也能看出当前位置。
        /// 结构是 Scrollbar > Sliding Area > Handle，Scrollbar 自己按 content/viewport 比例算 handle 尺寸。
        /// </summary>
        internal static Scrollbar AddVerticalScrollbar(ScrollRect scroll)
        {
            var parent = (RectTransform)scroll.transform;

            var barGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            var barRt = barGo.GetComponent<RectTransform>();
            barRt.SetParent(parent, false);
            barRt.anchorMin = new Vector2(1f, 0f);
            barRt.anchorMax = new Vector2(1f, 1f);
            barRt.pivot = new Vector2(1f, 0.5f);
            barRt.sizeDelta = new Vector2(ScrollbarWidth, -16f);
            barRt.anchoredPosition = new Vector2(-6f, 0f);

            var track = barGo.GetComponent<Image>();
            track.color = FieldBg;
            track.raycastTarget = true;

            var sliderGo = new GameObject("Sliding Area", typeof(RectTransform));
            var sliderRt = sliderGo.GetComponent<RectTransform>();
            sliderRt.SetParent(barRt, false);
            Stretch(sliderRt, 0f, 0f, 0f, 0f);

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            var handleRt = handleGo.GetComponent<RectTransform>();
            handleRt.SetParent(sliderRt, false);
            Stretch(handleRt, 0f, 0f, 0f, 0f);

            var handle = handleGo.GetComponent<Image>();
            // 滚动条要一眼看得见（提示「这块能滚」），所以用比卡片描边更亮的灰蓝。
            handle.color = ScrollbarHandle;
            handle.sprite = _round;
            handle.type = _round != null ? Image.Type.Sliced : Image.Type.Simple;
            handle.raycastTarget = true;

            var bar = barGo.GetComponent<Scrollbar>();
            bar.handleRect = handleRt;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            bar.size = 1f;
            bar.value = 1f;

            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scroll.verticalScrollbarSpacing = 2f;
            return bar;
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

        /// <summary>
        /// 给已存在的演示场景补上「包头 + 长度」那几项配置，不重建整个场景。
        ///
        /// 演示场景常被人手动调过排版，重建一次就把这些改动冲掉了；这里只在原来的位置上
        /// 插一行、把下面的事件表滚动视窗压短同样高度，其余坐标一概不动。
        /// </summary>
        internal static string UpgradeOpenScene()
        {
            var card = GameObject.Find("DeviceCard");
            if (card == null) return "找不到 DeviceCard，请先打开 SerialPortDemo 场景";

            var presenter = Object.FindFirstObjectByType<SerialPortDemoPresenter>();
            if (presenter == null) return "找不到 SerialPortDemoPresenter";

            var cardRect = card.transform as RectTransform;
            if (cardRect == null) return "DeviceCard 上没有 RectTransform";

            LoadAssets();

            var created = false;
            if (presenter.headerLengthRow == null)
            {
                // 这一行插在「校验码」那一行的位置上，所以从它开始（含事件表滚动视窗）整体下移一行高度。
                const float rowY = -418f;
                const float shift = 38f;
                for (var i = 0; i < cardRect.childCount; i++)
                {
                    var child = cardRect.GetChild(i) as RectTransform;
                    if (child == null) continue;
                    var y = child.anchoredPosition.y;
                    if (y > rowY || y < -524f) continue;
                    child.anchoredPosition = new Vector2(child.anchoredPosition.x, y - shift);
                }

                // 滚动视窗跟着下移后按同一高度收短，底边保持不动，下面的事件按钮与保存按钮就不用挪。
                var scroll = cardRect.Find("EventScroll") as RectTransform;
                if (scroll != null) scroll.sizeDelta = new Vector2(scroll.sizeDelta.x, Mathf.Max(120f, scroll.sizeDelta.y - shift));

                BuildHeaderLengthRow(cardRect, presenter, 118f, 152f, 300f, rowY);
                PositionHeaderLengthRow(presenter.headerLengthRow, rowY);
                created = true;
            }

            // 固定总长 + CRC16 只留得下 4 个字节时载荷是空的，推荐用例永远触发不了事件；
            // 演示场景按「读长度字段」工作才说得通。
            var device = presenter.device;
            var fixedTotal = 0;
            if (device != null)
            {
                var so = new SerializedObject(device);
                var prop = so.FindProperty("frameConfig").FindPropertyRelative("fixedTotalLength");
                fixedTotal = prop.intValue;
                if (fixedTotal > 0)
                {
                    prop.intValue = 0;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            if (created) EditorUtility.SetDirty(presenter);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return "已补长度配置行=" + (created ? "是" : "否（已存在）") + "，固定总长 " + fixedTotal + " → " + (device == null ? "-" : "0");
        }

        /// <summary>NewRow 的行容器自身是零尺寸、左上对齐，子控件用绝对 x/y，这里只校正它的纵向位置。</summary>
        private static void PositionHeaderLengthRow(RectTransform row, float y)
        {
            if (row == null) return;
            row.anchoredPosition = new Vector2(0f, y);
            row.sizeDelta = Vector2.zero;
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
