# 更新日志

> 此文件记录了该软件包所有重要的变更
> 文件格式基于 [Keep a Changelog](http://keepachangelog.com/en/1.0.0/) 更新日志规范，且此项目版本号遵循 [语义化版本](http://semver.org/spec/v2.0.0.html) 规范

## [6.3.0] - 2026-12-09

### 新增

- 推荐用例改为**位置固定**的三条：从上到下依次是「会触发事件」「只接收，不触发事件」「会被丢弃」。此前三条用例的效果随配置变化排列，同一位置两次刷新可能是不同的预期效果，没法和上一次的结果对照。
- `SerialFrameFactory` 新增 `FrameSampleRole` / `FrameSampleSlot` 与 `GenerateSlots` / `GenerateSlot`：按角色造用例，造不出来时在槽位里带上原因，而不是悄悄换一条别的效果顶上。
- 造不出来的用例在界面上直接写明原因（琥珀色「不存在示例：…」，复制按钮置灰），例如事件表为空、事件码长度与「长度」不一致、开始位落进包头、分隔符模式造不出会被丢弃的数据。

### 修复

- **原始模式配了校验码时，造出的「正确帧」自己就过不了校验**：帧长按事件码窗口推算，1~2 字节的帧放不下 2 字节 CRC，等于把载荷整个变成校验码。现在帧长至少放得下「校验码 + 事件码」，造出来的帧必然通过校验。

### 说明

- 每条推荐用例在显示之前都会被真的喂进 `FrameFramer` 复核（拆出的帧数、校验失败次数、是否命中事件表），所以界面上的期望效果不是标签，而是这套配置真会做出的反应。

## [6.2.1] - 2026-12-09

### 修复

- **「包头 + 长度」模式下配置了固定总长时，推荐用例与手输的正确帧一律校验失败**：拆包器在 `fixedTotalLength > 0` 时完全忽略长度字段、按固定总长取帧，而 `SerialFrameFactory` 造帧时却按「长度字段 + 校验码」算出更长的帧，于是自动生成的「正确帧」到拆包器手里被截断，CRC 必然对不上。现在造帧与拆包按同一个总长工作。
- `FrameConfig.Validate` 拒绝「固定总长不大于校验码长度」的配置：这种取值整帧都是校验码、载荷为空，任何数据都对不上。

### 新增

- 「包头 + 长度」在演示场景与 Inspector 里补齐四个长度参数：长度位置、字节数、含包头、固定总长。此前演示场景只给「包头」一项，长度字段偏移与大小只能在 Inspector 里改，工作台上根本配不出一个能跑通的协议。
- `SerialFrameFactory` 新增覆盖各拆包模式的回归用例（`Tests/EditMode/SerialFrameFactoryTests.cs`）：造出来的帧必须被拆包器原样接受。

### 说明

- 演示场景就地升级（`SerialPortDemoSceneBuilder.UpgradeOpenScene`），只在原来的位置上插一行、把事件表滚动视窗压短同样高度，不重建场景，手工调过的排版都保留。

## [6.2.0] - 2026-12-09

### 新增

- 演示场景的两个滚动视窗（接收区日志、事件表）右侧加了常驻纵向滚动条：既能提示「这里可以滚」，也能一眼看出当前滚到哪。
- 事件表滚动视窗运行时可增删改：新增事件的事件码自动取「上一条事件码 +1」（AE → AF → B0，FF 进位回 00），空表从 A0 起；事件名仍按 `事件 N` 递增。

### 修复

- 演示场景的滚动视窗无法拖拽翻动：Viewport 的 `Image.raycastTarget` 原为 false，`ScrollRect` 收不到 `IBeginDragHandler`。现改为 true 并让出右侧滚动条槽位，滚轮、拖拽、拖动滚动条三种方式都能滚。

### 说明

- 场景布局位置（`anchoredPosition` / `sizeDelta`）仍由构建器写死，没有改用 LayoutGroup：这是刻意选择，理由见 README「六、演示场景」的说明。
- 场景构建器在重建前会把现有场景复制到 `Temp/SceneBackups/SerialPortDemo.unity.bak`：重建会整场景覆盖，手工调过的排版只有这份留底。

## [6.1.1] - 2026-12-08

### 修复

- 配置路径旁的「打开」按钮不再弹 `Invalid AssetDatabase path: /Assets/...` 警告：去掉多余的 `AssetDatabase.OpenAsset`，只调系统默认程序打开文件。
- `Delimiter` / `Header` 在 Inspector 里真正支持十六进制文本输入（`AA 55`、`0D 0A`、`0xAA`、`AA55`）：自定义 Inspector 改为手绘 `HexBytesRow`，不再依赖 `PropertyField` 走绘制器。
- Inspector 里重复出现的两个「配置文件」标题与一个空「日志」标题：移除 `SerialPortDevice` 上多余的 `[Header]`，UnityEvent 不再把它们带出来。
- 运行统计里的「丢弃」改为按帧优先显示：`丢弃 N 帧 / M 字节 · 校验失败 K 帧 · 队列溢出 X 帧 · 故障 Y`，与演示场景一致。
- **Raw 模式配了校验码却总通过**：`FrameFramer.Feed` 的 Raw 分支原本写死 `validate: false`，现在配了校验码就照常校验，不合格的帧计入校验失败并丢弃。
- 模拟接收的结论误报：校验失败的帧不进 `FramesReceived`，原逻辑先说「没有拆出整帧」；现在先判断校验失败，文案为「拆出 N 帧，其中 K 帧校验失败被丢弃」。
- 日志视窗的跟随逻辑：往上翻历史时不再被新消息拽回底部（原实现 `_followTail` 永远为真）。
- 端口名正则写错时的错误文案补上正确写法提示：方括号只匹配单字符，数值区间要写 `COM(6|7|8|9|1[0-9]|20)`。

### 更改

- 演示场景从四张卡重排为三张卡：01 设备配置、02 接收区、03 发送 / 模拟接收（模拟接收与推荐用例收进发送卡下半部分）。去掉没有意义的「常用示例」静态文本，压缩发送/模拟区高度，让三张卡在 1080p 下铺满且不溢出。
- 演示场景去掉「自动匹配端口名」勾选框：端口下拉本身就有「（自动匹配）」选项，选中即启用，此时正则输入框才可编辑。
- 演示场景的事件表改为可滚动列表，运行时可增删改事件名与事件码，长度不符时行内即时提示。
- 演示场景模拟接收新增「追加对应校验码」与「定时」注入：勾选后按当前 `FrameConfig.checksum` 自动补算校验码，与真机收到的一致；并且 `SerialPortDevice.Pump()` 后立即结算统计，结论不再滞后。

## [6.1.0] - 2026-12-06

### 新增

- 事件系统按「设备级协议 + 事件级码表」重做，替换 6.0.2 的匹配器方案：
  - 新增 `SerialEventTable`（设备级）：`startIndex` 开始位（可为负数，表示从帧尾倒数）、`codeLength` 比对长度（1~64）、`rules` 事件码表；提供 `Validate` / `ResolveStart` / `TryGetWindow` / `TryMatch` / `Clone`。
  - `SerialEventRule` 精简为 `name` + `code` 两个字段（事件名 + 十六进制事件码），带解析缓存与 `TryGetCodeStatic`，Inspector 校验未序列化的文本时可用。
  - `SerialPortDevice` 的 `eventRules` 字段替换为 `eventTable`，回调统一为 `onEvent(事件名, 整帧十六进制)` 与 `EventFired(string, SerialFrame)`；未命中时不触发事件回调，但仍会触发 `FrameReceived` / `onFrame`。
- 新增 `SerialFrameFactory`（`Tests` 之外的运行时程序集，供演示场景与自动化复现使用）：按当前 `FrameConfig` + `SerialEventTable` 反推生成四种模拟帧——触发事件 / 不触发事件 / 校验失败被丢弃 / 不合拆包规则被丢弃，`AvailableKinds` 只返回当前配置真正可能产生的效果。
- 新增 `SerialLink.Inject(byte[])`：把字节直接送进真实拆包链路（不经过端口），用于模拟接收；`SerialLink.FlushPending()` 提升为公开方法并返回吐出的帧数，`DiscardPending()` 清空缓冲。
- `SerialPortDevice` 新增 `InjectHex(string, out string)` / `InjectBytes(byte[])` / `FlushPendingInput()` / `DiscardPendingInput()` / `ApplyFrameConfig()` / `ApplyRuntimeLimits()` / `Reopen()`，以及运行期可读写的 `LogConnection` / `LogFrames` / `LogEvents` / `LogErrors`。
- 演示场景重做为四个区块：01 设备配置（与 Inspector 高度重合的运行时面板，串口打开期间端口参数置灰）、02 接收区（可滚动日志视窗 + 四种日志类型筛选 + 收发与丢弃统计）、03 发送区（十六进制 + 可选追加校验 + 定时发送）、04 模拟接收与推荐用例（可编辑输入、一键模拟接收、三条按当前配置生成的推荐用例，带复制/重新生成与期望效果标签）。

### 更改

- **数据一律按十六进制**：移除 `PayloadEncoding` 枚举与 `SerialPortSettings.encoding`、`SerialLink.SendText`、`SerialFrame.ToText`、`SerialConvert.ToText` / `FromText`、`SerialPortDevice.onFrameText`。文本协议请在业务层自行编码后 `SendBytes`。
- **解除对 `com.dreemurrstudio.core` 的依赖**：`Runtime` 的 asmdef `references` 改为空数组，`package.json` 删除 `dependencies`；`HidDeviceBehaviour` 不再使用 `UnityMainThreadDispatcher`，改为包内自带的两级线程安全队列（报告队列上限 256、故障队列上限 32，`Update()` 内统一在主线程派发）。
- `SerialPortDeviceEditor` 重排为分区块 + 联动显隐：选「自动匹配」才显示匹配规则；拆包区只画当前模式适用的字段，校验码为「无」时不画字节序；不常用项（流控、DTR/RTS、读写超时/缓冲、`MaxFrameLength`、`MaxPendingBytes`、`IdleFlushMs`、`KeepInvalidFrames`、`MaxFramesPerUpdate`、`QueueCapacity`）收进「高级」并由 `EditorPrefs` 记住展开状态；「打开串口 / 重建链路」按钮仅在播放模式出现；配置文件路径用只读框显示，右侧按钮改为「打开」，直接调系统默认程序。
- `FrameConfig` 的 `Delimiter` / `Header` 在 Inspector 内改用 `HexBytesDrawer`，直接输入 `AA 55`、`0D 0A`（同时兼容 `0xAA`、`aa-55`、`AA55`）。
- 配置文件命名默认跟随 GameObject 名（显式 `Config File Name` 优先），物体改名时自动迁移旧的配置文件。

### 移除

- `SerialEventMatcher` 及 `EventMatchMode` / `EventValueMode` / `SerialEventValueMap` 整套匹配器（被事件表取代）。
- `Editor/SerialEventRuleDrawer.cs`（事件规则改为事件表后不再需要）。
- 演示场景中的 `RemoteDeviceSimulator` 与其开关按钮：真实项目接真机，虚拟串口应由外部串口调试助手提供；无硬件验证改用「模拟接收」。
## [6.0.2] - 2026-12-02

### 新增

- 事件系统重做：`SerialEventRule` 由「前缀匹配」扩展为「筛选 + 取值 + 映射」三段式。
  - 筛选 `EventMatchMode`：`帧前缀` / `逐字节掩码`（掩码为 00 的字节不参与比较，适合固定包头 + 流水号的设备）/ `任意帧`。
  - 取值 `EventValueMode`：不取值 / 单字节 / 2 字节整数 / 4 字节整数 / 文本；`valueOffset` 指定帧内偏移，`valueLittleEndian` 指定字节序，取值越界视为不命中。
  - 映射 `SerialEventValueMap{ value, label, name }`：把原始数值翻译成业务标签，`name` 可覆盖规则名，因此同一帧可以拆成多条规则（例如摇杆帧同时取方向与幅度）。
  - 新增 `SerialEventMatcher`（纯函数、可离线单测）与 `SerialEventMatch` 结果结构。
  - `SerialPortDevice` 新增 `onEventValue(事件名, 取值标签, 整帧十六进制)` UnityEvent 与 `EventFired` C# 事件；新增 `InjectFrameHex` / `InjectFrame`，把合成帧直接喂给规则，用于无硬件时验证协议。
- 新增 `HexBytesAttribute` 与 `HexBytesDrawer`：`byte[]` 字段在 Inspector 里按十六进制编辑（`AA 55`、`0D 0A`），用于 `FrameConfig.Delimiter` / `Header`。
- 新增 `SerialEventRuleDrawer`：事件规则按「事件名 → 匹配方式 → 取值 → 映射」分组绘制，按模式隐藏无关字段，顶部显示一行摘要。
- 新增 `Tests/EditMode/SerialEventMatcherTests.cs`（12 例）。

### 更改

- 配置文件命名改为**跟随 GameObject 名字**（优先级：方法参数 > `Config File Name` > 物体名），不再回退到端口名；物体改名时自动把旧配置文件重命名，显式填了 `Config File Name` 的不参与迁移。
- `SerialPortDeviceEditor` 重排：串口配置只出现一次（连接区 + 开关区 + 拆包区 + 事件规则区），不再与默认字段列表重复。
- 演示场景接收区改为真正的滚动视窗（`ScrollRect` + `RectMask2D` + `ContentSizeFitter`），日志格式统一为 `[时间戳] 收到 4B HEX数据:A0 01 4F 4B`，长消息自动换行不再挤掉后续行；日志只在新消息到来时自动滚到底，用户向上翻看历史时不会被拽回。
- 演示场景「模拟远端设备」开关改为「事件功能调试」三个按钮（A0 短事件 / 方向 03 / 摇杆 03 / 05），场景预置对应的四条事件规则。
- `TMP_Dropdown` 模板补上 `itemText` 绑定，选项不再统一显示为 `Option`。
- `SerialPortDevice.BuildConfigPath` 输出统一为正斜杠路径。

### 修复

- `SerialEventMatcher.Matches` 对「任意帧」模式的空帧判定；文本取值遇到 `\0` 截断（原先 `TrimEnd('\0')` 只处理末尾）。
## [6.0.1] - 2026-11-30

### 新增

- 新增「自动断帧」`FrameConfig.idleFlushMs`（默认 6000 ms，0 关闭）：`SerialLink` 在无新字节超过该时长后调用 `FrameFramer.Flush`，把缓冲残留作为一帧交出；`Flush` 同时支持 `HeaderLength` 模式，残留不以包头开头时计入 `DiscardedBytes`。
- `SerialPortDevice` 新增端口名自动模式 `SerialPortNameMode.AutoByPattern` 与 `namePattern`（默认 `COM[2-9]`，正则忽略大小写），`Open()` 前从 `SerialPortRegistry.GetPortNames()` 里挑第一个匹配且未被占用的端口；新增 `ResolvePortName`、`SetPortNameMode`、`NameMode`、`NamePattern`、`ConfigPath`。
- `SerialPortDevice` 新增 `loadConfigOnEnable`（默认开启）与 `configFileName`，`OnEnable` 自动载入同名 JSON 配置；`LoadConfig` 改为 `JsonUtility.FromJsonOverwrite` 原地覆盖，保持 Inspector 对象引用；配置文件内容增加 `nameMode` / `namePattern`。
- `SerialPortDevice.SaveConfig` 增加文件名参数；`SendWithChecksum(byte[] payload, ChecksumKind kind)` 重载，允许运行时选择校验类型。
- `SerialPortSettings` / `FrameConfig` / `SerialEventRule` / `SerialPortDevice` 的全部字段与 UnityEvent 补充中文 `[Tooltip]`。
- 演示场景重做为单人视角的串口调试界面（参考常见串口调试助手）：左「串口设置」（端口下拉、自动匹配正则、波特率/数据位/校验位/停止位、打开按钮、状态与统计、模拟设备开关），中「接收区」（十六进制/文本、时间戳、自动断帧毫秒、计数、清空），右「发送区」（自定义十六进制或文本、校验码、实际发出字节预览、定时发送）。
- 新增 `Tests/Runtime/RemoteDeviceSimulator.cs`：占用另一个串口模拟远端设备，收到 `A0` 开头回 `A0 01 4F 4B`、`B1` 开头回 `B1 05`，其它原样回显，可主动发帧。

### 移除

- 删除 `Editor/SerialPortConsoleWindow.cs` 串口控制台窗口。串口本身的验证交给专门的调试助手，Unity 侧只保留自定义 Inspector。

### 更改

- `SerialPortDeviceEditor` 重做为「串口助手」面板：端口下拉与手输、匹配模式与正则、串口参数、DTR/RTS、拆包模式与校验码、打开/关闭/重建、配置路径与存取、实时统计，下方保留默认字段列表。
- `FrameConfig.Validate` 增加 `idleFlushMs` 的 0~600000 校验。

## [6.0.0] - 2026-11-28

破坏式重写。移除旧的原生 DLL 与三个重复组件，底层改为 .NET 的 `System.IO.Ports`。

### 新增

- 新增 `SerialPortDevice` 组件，合并原 `SerialPort` / `SerialPortController` / `SerialPortManager` 的全部功能。
- 新增 `FrameFramer` 拆包器，支持 `Raw` / `Delimiter` / `FixedLength` / `HeaderLength` 四种模式，处理粘包、半包与噪声重同步；`HeaderLength` 支持 1~4 字节长度字段、大小端、`LengthIncludesHeader`。
- 新增 `Checksums`：CRC16-MODBUS、XOR8、SUM8、SUM16，收发两侧共用；发送时可通过 `SendWithChecksum` 自动附加。
- 新增 `SerialConvert`：宽松的十六进制解析（空格 / 短横线 / 冒号 / 逗号 / `0x` 前缀），错误信息带字符位置。
- 新增 `SerialLink`：后台读线程 + 帧队列 + 主线程派发，配 `SerialStatistics` 统计收发字节、帧数、丢弃字节、队列溢出与校验失败。
- 新增 `SerialPortRegistry`：枚举本机串口（自然排序）并阻止同一个 COM 口被两个链路重复打开。
- 新增 `ISerialTransport` 抽象与 `SimulatedTransport`，链路可以脱离硬件做单元测试。
- 新增 `SerialEventRule`：按帧前缀（十六进制或文本）匹配具名事件，替代 5.x 的 `eventKeyStart` / `eventKeyLength` 截取。
- 新增编辑器串口控制台窗口（菜单 **Tools → DreemurrStudio → 串口控制台**）：实时收发日志、连接参数、拆包配置、统计与最近一帧。
- 新增 `SerialPortDevice` 自定义 Inspector：端口下拉、打开/关闭、统计概览。
- 新增 `Tests/SerialPortDemo.unity` 演示场景与 `SerialPortDemoPresenter`。
- 新增 `Tests/EditMode` 单元测试 33 例：拆包、校验、转换、链路、真机回环。
- 新增 USB HID 访问（仅 Windows）：`HidManager` / `HidDevice` / `HidDeviceBehaviour`，直接 P/Invoke `hid.dll` 与 `setupapi.dll`；附 `Documentation~/USB-HID-Handover.md` 交接文档。
- 新增 `Runtime/link.xml`，避免 IL2CPP 裁剪 `System.IO.Ports` 相关类型。

### 更改

- 串口参数由 `PortInfo` 拆分为 `SerialPortSettings`（连接参数）与 `FrameConfig`（拆包与校验）。
- 所有回调统一在主线程触发，不再是后台线程回调。
- 读数据由 `Update()` 轮询改为后台线程阻塞读 + 队列，读超时默认 100 ms。
- 配置仍以 JSON 存放于 `StreamingAssets/Configs/ComConfigs`，但结构不兼容 5.x。
- 包依赖新增 `com.dreemurrstudio.core`（HID 回调切主线程使用 `UnityMainThreadDispatcher`）。

### 移除

- 删除 `Runtime/Port/Port.cs` 及 `cnCommWrapper.dll`（x86 / x86_64）。
- 删除 `Runtime/UsbHid/USBAPI.cs` 及 `USBDll.dll`（x86 / x86_64），改用 HID API。
- 删除 `SerialPort` / `SerialPortController` / `SerialPortManager` / `SerialPortDebugUIPanel` / `IPortDataCheck`。
- 删除 `Prefabs/SerialPort.prefab`、`Prefabs/SerialPortController.prefab`、`Tests/SerialPortTest.unity`。
- 移除对 Odin Inspector 的依赖。
## [5.4.0] - 2026-3-18]
### 新增
- 新增 `SerialPortManager` 类，此类使用.Net的 `System.IO.Ports.SerialPort` 类实现了一个更底层的串口管理器，提供了更直接的串口连接和数据收发功能，拥有更好的兼容性和可扩展性。其用法与 `SerialPort` 基本一致，建议优先使用该类进行串口通信，后续经过测试后将完全替代 `SerialPort` 类

## [5.3.4] - 2026-3-12]
### 更改
- `SerialPort` 提供了 `GetAvailablePortIDs()` 方法用于获取所有可用的串口号，在串口号设为0时，会自动获取第一个（串口号不为1的）串口进行连接
- `SerialPort` 将开启与关闭功能与脚本的enable状态相连接，当脚本被关闭时会自动关闭串口连接，启用时尝试连接串口，以便于手动控制串口连接状态

## [5.3.3] - 2026-3-9
### 更改
- `SerialPort` 修复了串口连接的关闭日志输出错误的BUG，现在会根据串口是否成功打开，输出串口是否打开的日志提示
- `SerialPort` 修复了在接收数据时，当有效数据长度设为<=0时未正确处理长度导致的数据错误，同时修改了数据裁剪逻辑：当设为非负值时，将末尾裁剪掉对应绝对值长度的数据要求（当设为0时，截取从开始位到数据包结尾）
- `SerialPort` 提供了 `showFullDebugLog` 和 `showFullEventLog` 用于在运行时控制是否输出完整的调试日志和事件日志，便于调试

## [5.3.2] - 2026-1-28
### 更改
- `SerialPort` 修复了未能正确打开串口时无对应日志输出，并在关闭时仍会正常提示串口关闭消息的BUG
- `SerialPort` 中暴露串口配置文件文件夹路径配置字段，可以自由地设置配置文件路径
- `SerialPort` 修复了将有效数据长度(`validDataLength`)设为<=0的值时，会被覆盖初始值导致不同长度的数据包传入时出现问题
- `SerialPort` 修复了接收字符串数据时，因赋值部分错误导致的bug，优化了编辑器内调试数据显示

## [5.3.0] - 2025-10-24
### 新增
- 添加了 DEMO 场景作为使用参考

### 更改
- 对检验码生成功能进行整理与测试，现在生成结果为包含检验位的完整待发送数据

## [5.2.0] - 2025-10-14
### 新增
- 为串口模块添加检验码生成功能，通过 `SerialPort.Send(byte[], CheckCodeType, int)` 方法调用

## [5.1.0] - 2025-09-20
### 更改
- 将串口插件的根目录移动到 `Plugins/DreemurrStudio/SerialPort`

### 修复
- 修复了16位数据接收中存在的错误（奇数长度处理错误和有效长度未正确应用）

## [5.0.0] - 2025-07-04
### 新增
- 添加了新的 `SerialPortController` 脚本作为 `SerialPort` 的升级版，增加了数据包解析、拼接功能
- 为 `SerialPortController` 预留了数据包校验的接口和方法
- 为新功能添加了对应的预制体与 JSON 数据

### 更改
- 优化了大量代码注释和编辑器内的调试体验
- 隐藏了 JSON 配置中部分内部使用的字段（如有效数据配置、缓存长度）

### 已知问题
- `SerialPortController` 中的 ASCII 码通信功能未经测试

## [4.1.0] - 2025-05-23
### 新增
- 添加了 `GetInstance()` 的无参数重载，方便单串口项目快速调用

### 更改
- 对用于编辑器内观察的变量（`receiveDataShow` 与 `validDataShow`）添加了文本格式化，并使用预编译条件使其仅在编辑器模式下运行，以优化性能
- 修改 `Send(byte)` 方法，使其仅发送长度为1的16位数组，以避免数据冗余

## [4.0.0] - 2025-05-22
### 更改
- 为串口脚本添加了静态方法与变量，以便于全局实例化和跨场景调用
- 将核心串口脚本和预制体更名为 `SerialPort`

### 修复
- 修正了串口未打开时的判断逻辑和异常抛出

## [3.1.0] - 2025-05-10
### 更改
- 将串口配置文件路径统一移动到 `StreamingAssets/Configs/ComConfigs`
- 将接收字节数组的缓冲长度从 64 调整为 32
- 预制体名称同步更名为 `SerialPort`

### 修复
- 修复了 `LoadPortInfo` 方法因被错误地放在 `#if UNITY_EDITOR` 作用域中而导致的构建失败问题

## [3.0.0] - 2025-04-21
### 新增
- 使用 Odin Inspector 优化了配置存读和调试界面
- 支持多个实例端口的配置存读和独立运行监听
- 支持截取有效数据位和事件匹配数据位

### 修复
- 修复了字符串比对时未忽略大小写以及字节数组转字符串无效的 BUG

## [2.0.0] - 2025-04-09
### 新增
- 串口管理器添加了事件转换功能，可将接收到的数据自动比对键值并转换为 Unity 事件
- 比对字典可存储为外部 JSON 文件，以便在打包后修改

### 修复
- 修复了打开配置文件功能无效的 BUG

## [1.1.0] - 2025-04-08
### 新增
- 为端口脚本添加了接收测试功能

### 更改
- 略微修改了对象的文件层级结构

## [1.0.0] - 2025-03-20
### 新增
- 初始版本发布，实现了在 Unity 内进行串流端口通信
- 支持通过 `SerialPort.GetInstance()` 获取实例
- 支持通过 `.Send()` 方法发送数据
- 支持在 Inspector 面板中配置端口数据并保存到 JSON 文件
- 支持通过事件监听接收到的数据
- 配置文件位于 `StreamingAsset/Configs/ComConfigs`，支持外部修改
