using System.IO;
using DreemurrStudio.SerialPortSystem.DEMO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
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
        private static readonly Color CardLine = Hex("#262E3C");
        private static readonly Color Text = Hex("#E9EEF7");
        private static readonly Color Muted = Hex("#9AA6B8");
        private static readonly Color Dim = Hex("#8593A6");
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

            Tmp(root, "Title", 60f, -36f, 900f, 44f, "串口通信演示", 30f, Text, FontStyles.Bold);
            Tmp(root, "Subtitle", 60f, -82f, 900f, 24f,
                "A / B 双链路回环 · 拆包与校验 · 帧统计", 14f, Muted, FontStyles.Normal);
            Tmp(root, "ScenePath", 1400f, -40f, 460f, 22f, ScenePath, 12f, Dim, FontStyles.Normal,
                TextAlignmentOptions.Right);

            var cardA = Card(root, "CardA", 60f, -150f, 560f, 470f, "01", "A 口");
            var cardB = Card(root, "CardB", 660f, -150f, 560f, 470f, "02", "B 口");
            var cardC = Card(root, "CardLog", 1260f, -150f, 600f, 470f, "03", "收发日志");
            var cardD = Card(root, "CardHelp", 60f, -660f, 1800f, 320f, "04", "使用说明");

            var presenter = new GameObject("SerialPortDemo").AddComponent<SerialPortDemoPresenter>();
            presenter.deviceA = CreateDevice(root, "SerialPortDeviceA", "COM7", new Vector2(60f, 660f));
            presenter.deviceB = CreateDevice(root, "SerialPortDeviceB", "COM8", new Vector2(660f, 660f));


            BuildSide(cardA, presenter, true);
            BuildSide(cardB, presenter, false);
            BuildLog(cardC, presenter);
            BuildHelp(cardD);

            var hint = Tmp(root, "Hint", 60f, -1000f, 1200f, 26f, string.Empty, 13f, Dim, FontStyles.Normal);
            presenter.hintText = hint;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath) ?? ".");
            EditorSceneManager.SaveScene(scene, ScenePath, true);
            AssetDatabase.SaveAssets();
            Debug.Log("[SerialPort] 演示场景已生成：" + ScenePath);
        }

        private static void BuildSide(RectTransform card, SerialPortDemoPresenter presenter, bool isA)
        {
            var state = Tmp(card, "State", 24f, -64f, 512f, 28f, "未连接", 16f, Dim, FontStyles.Bold);
            var port = Tmp(card, "Port", 24f, -96f, 512f, 22f, string.Empty, 13f, Muted, FontStyles.Normal);
            var stats = Tmp(card, "Stats", 24f, -140f, 512f, 96f, string.Empty, 13f, Text, FontStyles.Normal);
            var config = Tmp(card, "Config", 24f, -244f, 512f, 22f, string.Empty, 12f, Dim, FontStyles.Normal);
            var last = Tmp(card, "Last", 24f, -272f, 512f, 22f, string.Empty, 12f, Dim, FontStyles.Normal);

            var open = Button(card, "OpenButton", 24f, -386f, 180f, 46f, isA ? "打开 A" : "打开 B", Accent);
            var send = Button(card, "SendButton", 220f, -386f, 180f, 46f, "发送", CardLine);

            if (isA)
            {
                presenter.stateA = state;
                presenter.portA = port;
                presenter.statsA = stats;
                presenter.configA = config;
                presenter.lastA = last;
                presenter.openAButton = open;
                presenter.sendAButton = send;
            }
            else
            {
                presenter.stateB = state;
                presenter.portB = port;
                presenter.statsB = stats;
                presenter.configB = config;
                presenter.lastB = last;
                presenter.openBButton = open;
                presenter.sendBButton = send;
            }
        }

        private static void BuildLog(RectTransform card, SerialPortDemoPresenter presenter)
        {
            var log = Tmp(card, "Log", 24f, -64f, 552f, 320f, string.Empty, 13f, Text, FontStyles.Normal);
            log.alignment = TextAlignmentOptions.TopLeft;
            log.lineSpacing = 6f;

            presenter.logText = log;
            presenter.clearButton = Button(card, "ClearButton", 24f, -400f, 160f, 44f, "清空日志", CardLine);
        }

        private static void BuildHelp(RectTransform card)
        {
            var lines = new[]
            {
                "1. 两台互通的串口才能对发：虚拟串口对（如 VSPE 的 COM7/COM8）或一根交叉线回环。场景默认写的是 COM7 与 COM8。",
                "2. 端口名、波特率等在场景里两个 SerialPortDevice 组件的 Settings 里改；运行时改完点一次 Inspector 的「重建链路」。",
                "3. 「发送」固定发 A0 01 02 03；拆包模式、校验码在 Inspector 的 Frame Config 里配置，默认 Raw 模式整段成帧。",
                "4. 右卡日志按行显示最近的收发帧，最多 11 行；统计里的「丢弃」是拆包重同步时丢弃的字节数。",
                "5. 需要更细的调试（逐字节收发、切拆包模式、手动发任意数据）用菜单 Tools → DreemurrStudio → 串口控制台。",
            };

            var y = -64f;
            foreach (var line in lines)
            {
                var text = Tmp(card, "HelpLine", 24f, y, 1752f, 26f, line, 13f, Muted, FontStyles.Normal);
                text.alignment = TextAlignmentOptions.TopLeft;
                y -= 44f;
            }
        }

        private static SerialPortDevice CreateDevice(RectTransform parent, string name, string portName, Vector2 position)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(100f, 30f);
            rt.anchoredPosition = new Vector2(position.x, -position.y);

            var device = go.AddComponent<SerialPortDevice>();

            var so = new SerializedObject(device);
            var settings = so.FindProperty("settings");
            settings.FindPropertyRelative("portName").stringValue = portName;
            settings.FindPropertyRelative("baudRate").intValue = 9600;
            so.FindProperty("autoOpen").boolValue = false;
            so.FindProperty("logConnection").boolValue = false;
            so.FindProperty("logFrames").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();

            Tmp(rt, "Label", 0f, 0f, 400f, 24f, name + " · " + portName, 12f, Dim, FontStyles.Normal);
            return device;
        }

        // ----------------------------------------------------------- helpers

        private static RectTransform Card(RectTransform root, string name, float x, float y, float w, float h,
            string index, string title)
        {
            var card = Panel(root, name, x, y, w, h, CardBg, _round);
            Outline(card.gameObject, CardLine);

            var idx = Panel(card, "Idx", 24f, -22f, 34f, 20f, Accent, _round);
            Tmp(idx, "Text", 0f, 0f, 34f, 20f, index, 11f, Hex("#08130F"), FontStyles.Bold, TextAlignmentOptions.Center);

            Tmp(card, "Title", 72f, -22f, 400f, 22f, title, 16f, Text, FontStyles.Bold);
            HLine(card, "Sep", 24f, -50f, w - 48f, 1f, CardLine);
            return card;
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
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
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
            var tmp = Tmp(rt, "Label", 0f, 0f, w, h, label, 14f, textColor, FontStyles.Bold, TextAlignmentOptions.Center);
            tmp.alignment = TextAlignmentOptions.Center;
            var tmpRt = tmp.rectTransform;
            tmpRt.anchorMin = Vector2.zero;
            tmpRt.anchorMax = Vector2.one;
            tmpRt.offsetMin = Vector2.zero;
            tmpRt.offsetMax = Vector2.zero;
            return button;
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

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            return color;
        }
    }
}
