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
        private const string FontAssetPath = "Packages/com.dreemurrstudio.core/Tests/Fonts/NotoSansSC-Demo.asset";
        private const string UiArtDir = "Packages/com.dreemurrstudio.core/Tests/Art";

        private static readonly Color Bg = Hex("#12141A");
        private static readonly Color CardBg = Hex("#1A1F29");
        private static readonly Color CardLine = Hex("#2A3340");
        private static readonly Color FieldBg = Hex("#0E1117");
        private static readonly Color Text = Hex("#E9EEF7");
        private static readonly Color Muted = Hex("#9AA6B8");
        private static readonly Color Dim = Hex("#77839A");
        private static readonly Color Accent = Hex("#4DE1C1");
        private static readonly Color Amber = Hex("#FFB547");

        private static TMP_FontAsset _font;
        private static Sprite _round;

        public static void Build()
        {
            LoadAssets();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var root = canvasGo.GetComponent<RectTransform>();

            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule))
                .GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            Object.FindFirstObjectByType<EventSystem>().sendNavigationEvents = false;

            Panel(root, "Background", 0f, 0f, 1920f, 1080f, Bg, null);

            Tmp(root, "Title", 60f, -32f, 900f, 42f, "串口通信演示", 28f, Text, FontStyles.Bold);
            Tmp(root, "Subtitle", 60f, -74f, 1100f, 22f,
                "单个串口设备 + 模拟远端设备 · 自定义收发内容 · 事件规则调试", 13f, Muted, FontStyles.Normal);

            var presenterGo = new GameObject("SerialPortDemo");
            var presenter = presenterGo.AddComponent<SerialPortDemoPresenter>();

            var device = CreateDevice(presenterGo.transform, "SerialPortDevice", "COM7");
            var simulator = presenterGo.AddComponent<RemoteDeviceSimulator>();
            simulator.portName = "COM8";
            simulator.baudRate = 9600;
            simulator.autoReply = true;
            simulator.autoOpen = true;

            var deviceCard = Card(root, "DeviceCard", 60f, -110f, 600f, 830f, "01", "串口设置与事件调试");
            var receiveCard = Card(root, "ReceiveCard", 680f, -110f, 640f, 830f, "02", "接收区");
            var sendCard = Card(root, "SendCard", 1340f, -110f, 520f, 830f, "03", "发送区");

            BuildDevicePanel(deviceCard, presenter, device, simulator);
            BuildReceivePanel(receiveCard, presenter);
            BuildSendPanel(sendCard, presenter);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath) ?? ".");
            EditorSceneManager.SaveScene(scene, ScenePath, true);
            AssetDatabase.SaveAssets();
            Debug.Log("[SerialPort] 演示场景已生成：" + ScenePath);
        }

        // ----------------------------------------------------------- 01 串口设置

        private static void BuildDevicePanel(RectTransform card, SerialPortDemoPresenter presenter,
            SerialPortDevice device, RemoteDeviceSimulator simulator)
        {
            presenter.device = device;
            presenter.simulator = simulator;

            var y = -66f;
            Row(card, "PortLabel", y, "串口号");
            presenter.portDropdown = Dropdown(card, "PortDropdown", 176f, y, 268f, 38f, new[] { "COM7" });
            Button(card, "RefreshPorts", 460f, y, 116f, 38f, "刷新", CardLine);
            y -= 50f;

            presenter.autoNameToggle = Toggle(card, "AutoName", 24f, y, "端口名自动匹配（按正则从可用串口里挑）", 380f);
            y -= 42f;
            presenter.namePatternInput = Input(card, "NamePattern", 176f, y, 268f, 34f, "COM[2-9]");
            Tmp(card, "PatternLabel", 24f, y, 148f, 34f, "匹配正则", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 46f;

            Row(card, "BaudLabel", y, "波特率");
            presenter.baudDropdown = Dropdown(card, "BaudDropdown", 176f, y, 130f, 38f,
                new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800" });
            presenter.baudDropdown.value = 3;
            Tmp(card, "DataBitsLabel", 322f, y, 60f, 38f, "数据位", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.dataBitsDropdown = Dropdown(card, "DataBitsDropdown", 388f, y, 92f, 38f,
                new[] { "5", "6", "7", "8" });
            presenter.dataBitsDropdown.value = 3;
            y -= 48f;

            Row(card, "ParityLabel", y, "校验位");
            presenter.parityDropdown = Dropdown(card, "ParityDropdown", 176f, y, 130f, 38f,
                new[] { "无 (None)", "奇 (Odd)", "偶 (Even)", "标记 (Mark)", "空格 (Space)" });
            Tmp(card, "StopBitsLabel", 322f, y, 60f, 38f, "停止位", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.stopBitsDropdown = Dropdown(card, "StopBitsDropdown", 388f, y, 92f, 38f,
                new[] { "1", "1.5", "2" });
            y -= 60f;

            presenter.openButton = Button(card, "OpenButton", 24f, y, 556f, 50f, "打开串口", Accent);
            y -= 66f;

            presenter.statusText = Tmp(card, "Status", 24f, y, 556f, 24f, "未连接", 15f, Dim, FontStyles.Bold);
            y -= 28f;
            presenter.configText = Tmp(card, "Config", 24f, y, 556f, 20f, string.Empty, 12f, Dim, FontStyles.Normal);
            y -= 24f;
            presenter.statsText = Tmp(card, "Stats", 24f, y, 556f, 48f, string.Empty, 12f, Text, FontStyles.Normal);
            presenter.statsText.lineSpacing = 4f;
            y -= 60f;

            HLine(card, "SepA", 24f, y, 556f, 1f, CardLine);
            y -= 26f;

            Tmp(card, "EventTitle", 24f, y, 556f, 22f, "事件功能调试（无需硬件，直接把合成帧喂给规则）",
                13f, Amber, FontStyles.Bold);
            y -= 28f;

            presenter.eventLogText = Tmp(card, "EventLog", 24f, y, 556f, 96f, "点下面的按钮合成一帧，命中规则后在这里显示。",
                12f, Dim, FontStyles.Normal);
            presenter.eventLogText.lineSpacing = 4f;
            y -= 106f;

            presenter.eventShortButton = Button(card, "EventShort", 24f, y, 178f, 44f, "A0 短事件", CardLine);
            presenter.eventDirectionButton = Button(card, "EventDirection", 214f, y, 178f, 44f, "方向 03", CardLine);
            presenter.eventJoystickButton = Button(card, "EventJoystick", 404f, y, 176f, 44f, "摇杆 03 / 05", CardLine);
            y -= 56f;

            presenter.hintText = Tmp(card, "Hint", 24f, y, 556f, 112f, string.Empty, 12f, Dim, FontStyles.Normal);
            presenter.hintText.lineSpacing = 5f;
            presenter.hintText.textWrappingMode = TextWrappingModes.Normal;
        }

        // ----------------------------------------------------------- 02 接收区

        private static void BuildReceivePanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -66f;

            presenter.hexViewToggle = Toggle(card, "HexView", 24f, y, "十六进制显示", 170f);
            presenter.hexViewToggle.isOn = true;
            presenter.timestampToggle = Toggle(card, "Timestamp", 206f, y, "时间戳", 110f);
            Tmp(card, "BreakLabel", 328f, y, 96f, 30f, "自动断帧", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.breakInput = Input(card, "BreakInput", 428f, y, 84f, 32f, "6000");
            Tmp(card, "BreakUnit", 518f, y, 40f, 32f, "ms", 13f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 52f;

            // 日志区是一个真正的滚动视窗：内容随行数增长，超出部分靠滚轮/拖动查看。
            presenter.logScroll = ScrollView(card, "LogScroll", 24f, y, 592f, 600f, out var logContent);
            presenter.logContent = logContent;

            var line = Tmp(logContent, "LogLine", 0f, 0f, 560f, 18f, string.Empty, 12f, Text, FontStyles.Normal,
                TextAlignmentOptions.TopLeft, VerticalAlignmentOptions.Top);
            line.textWrappingMode = TextWrappingModes.Normal;
            line.overflowMode = TextOverflowModes.Overflow;
            line.lineSpacing = 2f;
            line.gameObject.SetActive(false);
            presenter.logLineTemplate = line;

            y -= 616f;

            presenter.receiveCounterText = Tmp(card, "Counter", 24f, y, 592f, 24f, "收 0 B  ·  发 0 B", 12f, Dim,
                FontStyles.Normal);
            y -= 32f;
            presenter.clearButton = Button(card, "ClearButton", 24f, y, 180f, 44f, "清空接收", CardLine);
            presenter.resetCountersButton = Button(card, "ResetCounters", 220f, y, 180f, 44f, "计数复位", CardLine);
            Tmp(card, "ScrollTip", 420f, y, 196f, 44f, "滚轮 / 拖动 查看历史", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right, VerticalAlignmentOptions.Middle);
        }

        // ----------------------------------------------------------- 03 发送区

        private static void BuildSendPanel(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var y = -66f;

            presenter.sendHexToggle = Toggle(card, "SendHex", 24f, y, "十六进制发送", 180f);
            presenter.sendHexToggle.isOn = true;
            Tmp(card, "ChecksumLabel", 224f, y, 76f, 30f, "校验码", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.sendChecksumDropdown = Dropdown(card, "ChecksumDropdown", 306f, y, 190f, 34f,
                new[] { "无", "CRC16-Modbus", "XOR8", "SUM8", "SUM16" });
            y -= 52f;

            Tmp(card, "SendLabel", 24f, y, 472f, 22f, "发送内容", 13f, Muted, FontStyles.Bold);
            y -= 28f;

            var inputBg = Panel(card, "SendBg", 24f, y, 472f, 128f, FieldBg, _round);
            Outline(inputBg.gameObject, CardLine);

            presenter.sendInput = Input(inputBg, "SendInput", 12f, -8f, 448f, 112f, "A0 01 02 03");
            presenter.sendInput.lineType = TMP_InputField.LineType.MultiLineNewline;
            presenter.sendInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
            y -= 144f;

            presenter.sendPreviewText = Tmp(card, "Preview", 24f, y, 472f, 42f, string.Empty, 12f, Dim,
                FontStyles.Normal);
            presenter.sendPreviewText.lineSpacing = 4f;
            y -= 56f;

            presenter.sendButton = Button(card, "SendButton", 24f, y, 472f, 54f, "发 送", Accent);
            y -= 70f;

            HLine(card, "SepB", 24f, y, 472f, 1f, CardLine);
            y -= 24f;

            presenter.autoSendToggle = Toggle(card, "AutoSend", 24f, y, "定时发送", 150f);
            Tmp(card, "IntervalLabel", 186f, y, 60f, 30f, "间隔", 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            presenter.autoSendIntervalInput = Input(card, "IntervalInput", 250f, y, 84f, 32f, "1.0");
            Tmp(card, "IntervalUnit", 340f, y, 40f, 32f, "秒", 13f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            y -= 52f;

            Tmp(card, "Tips", 24f, y, 472f, 300f, string.Empty, 12f, Dim, FontStyles.Normal).text =
                "常用示例\n" +
                "· A0 01 02 03 —— 模拟设备会回 A0 01 4F 4B\n" +
                "· B1 05 —— 模拟设备会回 B1 05\n" +
                "· AA 55 03 2A 01 02 —— 配合「包头+长度」拆包模式演示分帧\n\n" +
                "发送区不勾选十六进制时按 UTF-8 文本发送；\n" +
                "校验码追加在载荷之后，字节序取 Frame Config 里的设置。";
        }

        // ----------------------------------------------------------- helpers

        private static SerialPortDevice CreateDevice(Transform parent, string name, string portName)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(100f, 30f);

            var device = go.AddComponent<SerialPortDevice>();

            var so = new SerializedObject(device);
            var settings = so.FindProperty("settings");
            settings.FindPropertyRelative("portName").stringValue = portName;
            settings.FindPropertyRelative("baudRate").intValue = 9600;
            so.FindProperty("autoOpen").boolValue = false;
            so.FindProperty("loadConfigOnEnable").boolValue = false;
            so.FindProperty("logConnection").boolValue = false;
            so.FindProperty("logFrames").boolValue = false;

            // 预置四条规则，对应面板上的三个调试按钮：
            // 短事件码只判断帧前缀；方向帧取第 4 位并按位值映射成 上/下/左/右；
            // 摇杆帧同一条帧上取两次值（方向 + 幅度），演示「一帧多值」。
            var rules = so.FindProperty("eventRules");
            rules.arraySize = 0;
            AddRule(rules, "短事件", EventMatchMode.Prefix, "A0", EventValueMode.None, 0, null);
            AddRule(rules, "方向", EventMatchMode.Prefix, "01 02", EventValueMode.Byte, 3, new[]
            {
                new SerialEventValueMap(1, "上"),
                new SerialEventValueMap(2, "下"),
                new SerialEventValueMap(3, "左"),
                new SerialEventValueMap(4, "右")
            });
            AddRule(rules, "摇杆方向", EventMatchMode.Prefix, "01 04", EventValueMode.Byte, 3, new[]
            {
                new SerialEventValueMap(1, "上"),
                new SerialEventValueMap(2, "下"),
                new SerialEventValueMap(3, "左"),
                new SerialEventValueMap(4, "右")
            });
            AddRule(rules, "摇杆幅度", EventMatchMode.Prefix, "01 04", EventValueMode.Byte, 5, null);

            so.ApplyModifiedPropertiesWithoutUndo();
            return device;
        }

        private static void AddRule(SerializedProperty rules, string name, EventMatchMode mode, string key,
            EventValueMode valueMode, int valueOffset, SerialEventValueMap[] maps)
        {
            var index = rules.arraySize;
            rules.InsertArrayElementAtIndex(index);
            var rule = rules.GetArrayElementAtIndex(index);
            rule.FindPropertyRelative("name").stringValue = name;
            rule.FindPropertyRelative("matchMode").enumValueIndex = (int)mode;
            rule.FindPropertyRelative("key").stringValue = key;
            rule.FindPropertyRelative("keyIsText").boolValue = false;
            rule.FindPropertyRelative("valueMode").enumValueIndex = (int)valueMode;
            rule.FindPropertyRelative("valueOffset").intValue = valueOffset;
            rule.FindPropertyRelative("valueLength").intValue = 1;
            rule.FindPropertyRelative("includePayload").boolValue = false;

            var mapProp = rule.FindPropertyRelative("valueMaps");
            mapProp.arraySize = maps == null ? 0 : maps.Length;
            for (var i = 0; i < mapProp.arraySize; i++)
            {
                var item = mapProp.GetArrayElementAtIndex(i);
                item.FindPropertyRelative("value").intValue = maps[i].value;
                item.FindPropertyRelative("label").stringValue = maps[i].label ?? string.Empty;
                item.FindPropertyRelative("name").stringValue = maps[i].name ?? string.Empty;
            }
        }

        private static RectTransform Card(RectTransform root, string name, float x, float y, float w, float h,
            string index, string title)
        {
            var card = Panel(root, name, x, y, w, h, CardBg, _round);
            Outline(card.gameObject, CardLine);

            var idx = Panel(card, "Idx", 24f, -20f, 34f, 20f, Accent, _round);
            Tmp(idx, "Text", 0f, 0f, 34f, 20f, index, 11f, Hex("#08130F"), FontStyles.Bold,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);

            Tmp(card, "Title", 72f, -20f, 460f, 22f, title, 16f, Text, FontStyles.Bold);
            HLine(card, "Sep", 24f, -50f, w - 48f, 1f, CardLine);
            return card;
        }

        private static void Row(RectTransform parent, string label, float y, string text)
        {
            Tmp(parent, label, 24f, y, 148f, 38f, text, 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
        }

        private static RectTransform Panel(RectTransform parent, string name, float x, float y, float w, float h,
            Color color, Sprite sprite)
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
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = sprite != null && sprite.border != Vector4.zero;
            return rt;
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
            var rt = Panel(parent, name, x, y, w, h, background, _round);
            var image = rt.GetComponent<Image>();
            image.raycastTarget = true;
            image.type = Image.Type.Sliced;
            if (_round != null) image.sprite = _round;

            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.highlightedColor = new Color(1.06f, 1.06f, 1.06f, 1f);
            colors.pressedColor = new Color(0.86f, 0.86f, 0.86f, 1f);
            button.colors = colors;

            var textColor = background == CardLine ? Text : Hex("#08130F");
            var tmp = Tmp(rt, "Label", 0f, 0f, w, h, label, 14f, textColor, FontStyles.Bold,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);
            var tmpRt = tmp.rectTransform;
            tmpRt.anchorMin = Vector2.zero;
            tmpRt.anchorMax = Vector2.one;
            tmpRt.offsetMin = Vector2.zero;
            tmpRt.offsetMax = Vector2.zero;
            tmpRt.pivot = new Vector2(0.5f, 0.5f);
            return button;
        }

        private static TMP_InputField Input(RectTransform parent, string name, float x, float y, float w, float h,
            string value)
        {
            var bg = Panel(parent, name, x, y, w, h, FieldBg, _round);
            var bgImage = bg.GetComponent<Image>();
            bgImage.raycastTarget = true;
            if (_round != null) bgImage.sprite = _round;
            bgImage.type = Image.Type.Sliced;
            Outline(bg.gameObject, CardLine);

            var field = bg.gameObject.AddComponent<TMP_InputField>();

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            var textRt = textGo.GetComponent<RectTransform>();
            textRt.SetParent(bg, false);
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(12f, 6f);
            textRt.offsetMax = new Vector2(-12f, -6f);
            textRt.pivot = new Vector2(0.5f, 0.5f);

            var text = textGo.GetComponent<TextMeshProUGUI>();
            text.fontSize = 14f;
            text.color = Text;
            text.alignment = TextAlignmentOptions.Left;
            text.verticalAlignment = VerticalAlignmentOptions.Middle;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            if (_font != null) text.font = _font;

            var placeholderGo = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
            var placeholderRt = placeholderGo.GetComponent<RectTransform>();
            placeholderRt.SetParent(bg, false);
            placeholderRt.anchorMin = Vector2.zero;
            placeholderRt.anchorMax = Vector2.one;
            placeholderRt.offsetMin = new Vector2(12f, 6f);
            placeholderRt.offsetMax = new Vector2(-12f, -6f);
            placeholderRt.pivot = new Vector2(0.5f, 0.5f);

            var placeholder = placeholderGo.GetComponent<TextMeshProUGUI>();
            placeholder.fontSize = 14f;
            placeholder.color = Dim;
            placeholder.alignment = TextAlignmentOptions.Left;
            placeholder.verticalAlignment = VerticalAlignmentOptions.Middle;
            placeholder.raycastTarget = false;
            placeholder.textWrappingMode = TextWrappingModes.NoWrap;
            if (_font != null) placeholder.font = _font;

            field.textViewport = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.targetGraphic = bgImage;
            field.pointSize = 14f;
            field.text = value;
            return field;
        }

        private static Toggle Toggle(RectTransform parent, string name, float x, float y, string label, float w)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, 30f);

            var box = Panel(rt, "Box", 0f, -3f, 24f, 24f, FieldBg, _round);
            box.GetComponent<Image>().raycastTarget = true;
            Outline(box.gameObject, CardLine);

            var check = Panel(box, "Check", 5f, -5f, 14f, 14f, Accent, _round);
            check.GetComponent<Image>().raycastTarget = false;

            var toggle = go.AddComponent<Toggle>();
            toggle.targetGraphic = box.GetComponent<Image>();
            toggle.graphic = check.GetComponent<Image>();
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };

            var text = Tmp(rt, "Label", 32f, 0f, w - 32f, 30f, label, 13f, Muted, FontStyles.Normal,
                TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            text.raycastTarget = true;
            return toggle;
        }

        /// <summary>
        /// 带遮罩与纵向滚动的内容视窗。内容节点挂了 VerticalLayoutGroup + ContentSizeFitter，
        /// 每行按自己的文字高度撑开，行数超出视窗高度就能滚——这样长消息也不会把后一行挤没。
        /// </summary>
        private static ScrollRect ScrollView(RectTransform parent, string name, float x, float y, float w, float h,
            out RectTransform content)
        {
            var root = Panel(parent, name, x, y, w, h, FieldBg, _round);
            Outline(root.gameObject, CardLine);

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D))
                .GetComponent<RectTransform>();
            viewport.SetParent(root, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(10f, 8f);
            viewport.offsetMax = new Vector2(-12f, -8f);

            var viewportImage = viewport.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = true;

            content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = 2f;
            layout.padding = new RectOffset(0, 0, 0, 4);

            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            return scroll;
        }

        private static TMP_Dropdown Dropdown(RectTransform parent, string name, float x, float y, float w, float h,
            string[] options)
        {
            var bg = Panel(parent, name, x, y, w, h, FieldBg, _round);
            var bgImage = bg.GetComponent<Image>();
            bgImage.raycastTarget = true;
            if (_round != null) bgImage.sprite = _round;
            bgImage.type = Image.Type.Sliced;
            Outline(bg.gameObject, CardLine);

            var caption = Tmp(bg, "Caption", 12f, 0f, w - 42f, h, options.Length > 0 ? options[0] : string.Empty,
                14f, Text, FontStyles.Normal, TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);

            var arrow = Tmp(bg, "Arrow", w - 26f, 0f, 16f, h, "v", 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Center, VerticalAlignmentOptions.Middle);

            var template = DropdownTemplate(bg, w, out var itemLabel);

            var dropdown = bg.gameObject.AddComponent<TMP_Dropdown>();
            dropdown.targetGraphic = bgImage;
            dropdown.captionText = caption;
            // 不指定 itemText 的话，每一项都会显示模板里预置的占位文本（以前是 "Option"）。
            dropdown.itemText = itemLabel;
            dropdown.template = template;
            dropdown.navigation = new Navigation { mode = Navigation.Mode.None };
            dropdown.ClearOptions();
            dropdown.AddOptions(new System.Collections.Generic.List<string>(options));
            return dropdown;
        }

        private static RectTransform DropdownTemplate(RectTransform parent, float width, out TMP_Text itemLabel)
        {
            var root = Panel(parent, "Template", 0f, 0f, width, 220f, CardBg, _round);
            Outline(root.gameObject, CardLine);
            var rootImage = root.GetComponent<Image>();
            rootImage.raycastTarget = true;
            if (_round != null) rootImage.sprite = _round;
            rootImage.type = Image.Type.Sliced;

            var scrollRt = new GameObject("ScrollRect", typeof(RectTransform)).GetComponent<RectTransform>();
            scrollRt.SetParent(root, false);
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(6f, 6f);
            scrollRt.offsetMax = new Vector2(-6f, -6f);

            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D))
                .GetComponent<RectTransform>();
            viewport.SetParent(scrollRt, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero;
            viewport.offsetMax = Vector2.zero;
            viewport.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 32f);

            var scroll = scrollRt.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            var item = new GameObject("Item", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            item.SetParent(content, false);
            item.anchorMin = new Vector2(0f, 1f);
            item.anchorMax = new Vector2(0f, 1f);
            item.pivot = new Vector2(0.5f, 0.5f);
            item.sizeDelta = new Vector2(0f, 32f);
            item.GetComponent<Image>().color = new Color(0.15f, 0.18f, 0.23f, 1f);

            itemLabel = Tmp(item, "Item Label", 12f, 0f, width - 32f, 32f, string.Empty, 14f, Text,
                FontStyles.Normal, TextAlignmentOptions.Left, VerticalAlignmentOptions.Middle);
            var labelRt = itemLabel.rectTransform;
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = new Vector2(12f, 0f);
            labelRt.offsetMax = new Vector2(-8f, 0f);

            var itemToggle = item.gameObject.AddComponent<Toggle>();

            var check = Panel(item, "Item Checkmark", 0f, 0f, 0f, 0f, Accent, _round);
            check.gameObject.SetActive(false);

            dropdownSetup(itemToggle, item.GetComponent<Image>(), check.GetComponent<Image>());

            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;

            root.gameObject.SetActive(false);
            return root;
        }

        private static void dropdownSetup(Toggle toggle, Image background, Image checkmark)
        {
            toggle.targetGraphic = background;
            toggle.graphic = checkmark;
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            toggle.isOn = true;
        }

        private static void HLine(RectTransform parent, string name, float x, float y, float w, float h, Color color)
        {
            Panel(parent, name, x, y, w, h, color, null).GetComponent<Image>().raycastTarget = false;
        }

        private static void Outline(GameObject go, Color color)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(1f, 1f);
        }

        private static void LoadAssets()
        {
            _font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (_font == null)
            {
                Debug.LogWarning("[SerialPort] 未找到中文字体资产 " + FontAssetPath + "，演示场景将退回默认字体（中文会缺字）");
            }

            _round = EnsureSprite(UiArtDir + "/ui_r12.png", 12);
            if (_round == null) _round = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        }

        private static Sprite EnsureSprite(string path, int border)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;

            var dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (importer.spriteBorder != new Vector4(border, border, border, border)) { importer.spriteBorder = new Vector4(border, border, border, border); dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (dirty) importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            return color;
        }
    }
}
