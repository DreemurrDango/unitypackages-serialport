# Unity 串口通信模块 (Serial Port Module)

## 概述

本模块提供 Unity 项目里访问串口（COM）与 USB HID 设备的能力，覆盖两类典型场景：

* **低频事件型设备**：玩家互动装置、按钮面板、读卡器。数据包很短（例如 `A0`、`A1`），一次读取就是一条消息。
* **高频数据流设备**：心电仪、压力/称重传感器。每秒上百包，通常有固定包头与长度字段，必须处理粘包与半包。

6.0.0 是一次完全重写：底层换成 .NET 自带的 `System.IO.Ports`，不再附带 `cnCommWrapper.dll` / `USBDll.dll` 这类预编译原生 DLL；5.x 里 `SerialPort` / `SerialPortController` / `SerialPortManager` 三个几乎相同的组件合并为一个 `SerialPortDevice`。

**6.1.0 起数据一律按十六进制处理**：早期版本为了兼容 `W/A/S/D` 这类道闸式文本协议保留了文本编码通道，实测新项目与后续协议全部走 HEX，文本协议该由协议层自己解释，不该压在串口层上。因此 `PayloadEncoding`、`SendText`、`SerialFrame.ToText`、`SerialConvert.ToText/FromText`、`onFrameText` 全部移除。

## 核心特性

* **四种拆包模式**：`Raw`（一次读取成帧）、`Delimiter`（分隔符）、`FixedLength`（定长）、`HeaderLength`（包头 + 长度字段）。半包自动缓冲拼接，噪声自动重同步并计数。
* **五种校验码**：CRC16-MODBUS、XOR8、SUM8、SUM16；发送时自动追加，接收时按配置校验。校验只在**分隔符以外的三种模式**生效：`Raw` 每次读到的整段就是一帧，配了校验码同样会校验，不合格直接丢弃（6.1.1 起，之前 Raw 模式静默跳过校验）。
* **后台读线程 + 主线程派发**：读串口在独立线程，拆包后进队列，`Update()` 里统一在主线程派发事件，业务侧可以直接改 UI。
* **端口占用保护**：同一个 COM 口被两个链路打开时 Windows 会让其中一方静默收不到数据，`SerialPortRegistry` 在打开前就拦下并给出明确错误。
* **可替换传输层**：`ISerialTransport` 让链路可以跑在真实串口、模拟数据或自定义传输上，因此拆包/收发逻辑都能离线单测。
* **配置外部化**：串口参数、拆包配置与事件表存成 JSON 放到 `StreamingAssets`，打包后仍可修改；支持「启动时自动载入配置文件」。
* **端口名自动匹配**：配置里端口名可以写成「按正则匹配」，安装到新机器后串口号变了也能自动挑到正确的口。
* **事件表**：一份设备协议只需配置一次「开始位 + 数据长度」，每条事件只写「事件名 + 事件码」。开始位可为负数，表示从帧尾倒数。命中即回调 `(事件名, 整帧十六进制)`。
* **十六进制字段**：`FrameConfig.Delimiter` / `Header` 在 Inspector 里直接填 `AA 55`、`0D 0A`，不用心算十进制。
* **中文 Tooltip**：`SerialPortDevice` 以及 `SerialPortSettings` / `FrameConfig` / `SerialEventRule` / `SerialEventTable` 的每个字段都有中文说明。
* **编辑器工具**：`SerialPortDevice` 的自定义 Inspector 按前置选项联动显隐，不常用项收进「高级」。不再提供内置的串口调试窗口。
* **USB HID**：零二进制依赖的 Windows HID 访问（枚举、读报告、写报告、Feature Report），附交接文档。

## 依赖项

**无第三方依赖，也不依赖 `com.dreemurrstudio.core`。** 6.1.0 把最后两处对 Core 的引用（HID 回调的主线程调度器）改成了包内自带的线程安全队列，Assembly Definition 的 `references` 现在是空数组。

`System.IO.Ports` 由 Unity 自带的 Mono / .NET 提供，**不需要**额外包。IL2CPP 下已通过 `Runtime/link.xml` 保护相关类型不被裁剪。

* 仅在 Windows / macOS / Linux 的 Standalone 与 Editor 下可用；WebGL 等平台编译即使通过，运行时也会抛 `NotSupportedException`。
* USB HID 部分**仅 Windows**（`hid.dll` / `setupapi.dll` P/Invoke）。

---

## 一、快速开始

### 1. 挂组件

1. 场景里新建空物体（例如 `SerialPortDevice`）。
2. 添加组件 **DreemurrStudio → 串口设备 (Serial Port Device)**。
3. 在 Inspector 里配置 **端口名**（如 `COM3`）、**波特率**（如 `9600`）、数据位/校验位/停止位。
4. 需要拆包时在 **拆包与校验** 里选模式；默认 `原始` 表示每次读取到的数据整段就是一帧。

### 2. 收发数据

```csharp
using DreemurrStudio.SerialPortSystem;
using DreemurrStudio.SerialPortSystem.Core;
using UnityEngine;

public class MyDeviceController : MonoBehaviour
{
    [SerializeField] private SerialPortDevice device;

    private void OnEnable()
    {
        // 收到任意一帧都会触发；帧数据是拆包后的完整一帧，不含跨帧残留。
        device.FrameReceived += OnFrame;
        // 命中事件表的帧会额外触发一次，带事件名。
        device.EventFired += OnEvent;
    }

    private void OnDisable()
    {
        device.FrameReceived -= OnFrame;
        device.EventFired -= OnEvent;
    }

    private void OnFrame(SerialFrame frame)
    {
        Debug.Log($"第 {frame.Sequence} 帧，{frame.Length} 字节：{frame.ToHex()}");
    }

    private void OnEvent(string eventName, SerialFrame frame)
    {
        switch (eventName)
        {
            case "读卡成功": break;
            case "按钮 A0": break;
        }
    }

    public void SendStart()
    {
        device.SendHex("A0 01 02 03");                                    // 十六进制字符串，分隔符随意（空格/短横线/冒号/逗号）
        device.SendBytes(new byte[] { 0xA0, 0x01, 0x02, 0x03 });          // 直接给字节
        device.SendWithChecksum(new byte[] { 0xA0, 0x01, 0x02, 0x03 });   // 追加 FrameConfig.Checksum
        device.SendWithChecksum(payload, ChecksumKind.Crc16Modbus);       // 临时指定校验类型
    }
}
```

不开 `autoOpen` 时手动调用 `device.Open()` / `device.Close()`；返回 `false` 表示打开失败，原因见 `device.Link.LastError`。

---

## 二、事件表

事件系统的目标是「**协议固定，事件可配**」：一套设备协议只需要在 Inspector 里配一次**开始位**和**数据长度**，之后每加一个业务动作就加一行「事件名 + 事件码」。

### 1. 两张表的分工（设备级 / 事件级）

| 层级 | 字段 | 含义 |
| :--- | :--- | :--- |
| 设备级（整台设备固定） | `开始位 Start Index` | 从帧的第几个**字节**开始比对，**第一个字节是 0**。写负数表示从帧尾倒数：`-1` 是最后一字节，`-3` 是倒数第三字节。 |
| 设备级（整台设备固定） | `长度 Code Length` | 要比对的字节数，最小 1，最大 64。所有事件的码长度必须与它一致。 |
| 事件级（每条事件一行） | `事件名 Name` | 下游用来分辨要执行什么动作，中文/英文都行。 |
| 事件级（每条事件一行） | `事件码 Code` | 十六进制字符串，字节数必须等于上面的长度。写 `A0`、`A0 01`、`0xA0` 都可以。 |

运行时把帧上 `[开始位, 开始位+长度)` 这一段取出来，和每条事件的事件码逐字节比较，**完全一致**就触发该事件。

### 2. 为什么事件名用字符串而不是枚举

用户曾经纠结过「枚举 switch 更快更规范，但配置文件里看不懂」。这里的取舍是**用字符串**，理由：

1. **配置文件给人看**：`"事件名": "读卡成功"` 运维打开 JSON 就知道是什么；枚举序列化进去是数字，只有写代码的人看得懂。
2. **枚举序列化会错位**：Unity 把枚举序列化成整数，中间插入一个成员，后面所有事件的编号全变，历史配置静默指向别的事件。
3. **开销可以忽略**：事件是低频动作（一次刷卡、一次按键），字符串比较毫秒级以下；真正高频的是拆包与校验，那部分没有任何字符串操作。

需要 switch 时把常量写成 `public const string`，既有类型安全又不丢可读性：

```csharp
public static class DeviceEvents
{
    public const string CardOk = "读卡成功";
    public const string ButtonA0 = "按钮 A0";
}

private void OnEvent(string name, SerialFrame frame)
{
    switch (name)
    {
        case DeviceEvents.CardOk: break;
        case DeviceEvents.ButtonA0: break;
    }
}
```

### 3. 三个典型场景

**① 短事件码设备**（一帧就是一个字节）：

```
开始位 = 0   长度 = 1
按钮 A0  <-  A0
按钮 A1  <-  A1
```

**② 带包头 + 校验的长帧，业务标记在中间**（`01 02 00 A1 AA FF`）：

```
开始位 = 3   长度 = 1
读卡成功  <-  A1
读卡失败  <-  A2
```

注意：开始位是**从帧首（含包头）算**的绝对位置。如果设备协议规定包头可能变长，把开始位写成负数更稳，例如倒数第 3 字节就是 `-3`。

**③ 一帧里多个字段各管一件事**（`01 04 00 03 00 05 AA FF`，第 4 字节方向、第 6 字节幅度）——这类不要塞进事件表，事件表只负责「是什么事件」，方向/幅度这种**连续量**交给下游业务程序解析整帧：

```
开始位 = 3   长度 = 1     // 只看方向字节
摇杆按下  <-  03
```

事件回调会带**整帧十六进制**，业务侧想取第 6 字节的幅度，直接 `SerialConvert.HexToBytes(hex)` 再取下标即可。

### 4. 回调

| 形态 | 签名 | 说明 |
| :--- | :--- | :--- |
| C# 事件 | `event Action<string, SerialFrame> EventFired` | 事件名 + 帧对象（含 `Sequence`、`TimestampTicks`） |
| UnityEvent | `onEvent(string, string)` | 事件名 + 整帧十六进制，可在 Inspector 里连线 |
| UnityEvent | `onFrame(string)` | 每帧都触发，只给十六进制 |

**未命中任何事件时不会触发 `onEvent`**，但仍然会触发 `FrameReceived` / `onFrame`——下游需要处理「协议里没有登记的数据」时用这两个。

---

## 三、配置文件

`SaveConfig()` 把 `settings` + `frameConfig` + `eventTable` + 端口名匹配模式写到 `StreamingAssets/Configs/ComConfigs/<名字>.json`。

### 1. 文件名从哪来

| 优先级 | 来源 | 说明 |
| :--- | :--- | :--- |
| 1 | `SaveConfig(fileName)` / `LoadConfig(fileName)` 的参数 | 代码里显式指定 |
| 2 | Inspector 的 `Config File Name` | 非空就用它；多个物体可以共用一份配置 |
| 3 | **所在 GameObject 的名字** | 默认，`SerialPortDevice` 物体 → `SerialPortDevice.json` |

> 默认用**物体名而不是端口名**：现场主机换个 COM 口不该让整份配置读不到。5.x 的 `COM3.json` 会在第一次保存时按新规则另存，旧文件可手工迁移。

### 2. 物体改名会自动迁移配置文件

`SerialPortDevice` 在编辑期检测到物体改名时，如果**旧名字**对应的配置文件存在、**新名字**的还不存在，就把文件重命名并输出一条 Console 日志：

```
物体改名，配置文件已同步改名：SerialPortDevice.json → CardReader.json
```

显式填了 `Config File Name` 的物体不参与迁移（名字不是从物体名来的，跟着改反而会误伤共用配置）。

### 3. 运行期保存

`loadConfigOnEnable` 打开时，`OnEnable` 会自动载入同名配置。**运行期改参数不会自动落盘**，确认要保留时必须显式调 `SaveConfig()`——演示场景里就是左下角的「保存配置」按钮。

---

## 四、端口名自动匹配

`Name Mode` 选 `自动匹配` 后，打开前会用 `namePattern`（默认 `COM[2-9]`）对系统串口列表做正则匹配（忽略大小写），挑第一个**存在且未被占用**的端口。

* 适合批量安装：每台机器 COM 号不同，配置里只写规则。
* 正则写错了不会崩，只是匹配不到，`Open()` 返回 `false` 并在 `LastError` 里说明。
* **方括号只能列单字符**：`COM[6-20]` 不代表 6~20，正则会把它读成 `6`、`2`、`0` 三个字符并因为区间反了而报错。表示数值区间要写成 `COM(6|7|8|9|1[0-9]|20)` 或 `COM([6-9]|1[0-9]|20)`。
* 想固定某一段可以写 `COM(7|8|9)`；想排除调试口可以写更复杂的表达式。

---

## 五、编辑器界面

Inspector 按**前置选项联动**，无关字段不会出现：

| 区块 | 内容 | 联动规则 |
| :--- | :--- | :--- |
| 连接 | 端口名解析、端口/波特率/数据位/校验位/停止位 | 选「自动匹配」才显示匹配规则；自动模式下端口下拉只读 |
| 开关 | 自动打开 / 打开 / 关闭 / 重建 | **仅播放模式显示**；编辑模式给一行提示，不画无意义的按钮 |
| 拆包与校验 | 模式、分隔符、包头、定长、长度位置 / 字节数 / 含包头 / 固定总长、校验码、自动断帧 | 只画当前模式用得上的字段；校验码为「无」时不画字节序；`fixedTotalLength > 0` 时长度字段整体灰显 |
| 事件表 | 开始位、长度、事件列表 | 事件码长度与「长度」不符时橙色提示「需要 N 字节」；非法十六进制提示「非法十六进制」 |
| 配置文件 | 文件名字段、**只读**路径、打开按钮 | 路径由物体名/文件名自动算出，用灰底只读框显示，右侧「打开」直接调系统默认程序打开 |
| 日志开关 | 连接 / 帧 / 事件 / 错误 | 关掉就不在 Console 打，不影响回调 |
| 高级 | 流控、DTR/RTS、读写超时、读写缓冲、`MaxFrameLength`、`MaxPendingBytes`、`IdleFlushMs`、`KeepInvalidFrames`、`MaxFramesPerUpdate`、`QueueCapacity` | 顶部「显示高级选项」按钮切换，状态记在 `EditorPrefs` |

**十六进制绘制器**：`Delimiter` / `Header` 直接填 `AA 55`、`0D 0A`；也接受 `0xAA`、`aa-55`、`AA55`。解析失败只报警告，不会把字段写成空。

---

## 六、演示场景

`Tests/SerialPortDemo.unity` 不是「点一下看看」的截图场景，而是**对着真实设备调参的工作台**：左边调、中间看、右边发。三张卡纵向铺满，没有为了填满屏幕而存在的空白区。

| 区块 | 用途 |
| :--- | :--- |
| **01 设备配置** | 与 Inspector 高度重合的运行时配置面板：端口/波特率/数据位/校验位/停止位、打开串口、拆包模式与校验码、事件表（滚动列表，运行时可增删改，新事件的事件码自动按上一条 +1）、保存/重新载入配置。**串口打开期间端口参数置灰**（改了也不生效，不如不给改）；拆包与事件表可以随时改，下一帧立即按新规则解析。 |
| **02 接收区** | 可滚动日志视窗（右侧常驻滚动条，可直接拖动查看历史），超出高度自动跟到底，往上翻历史时不会被新消息拽回去。顶部四个开关按类型筛选（连接 / 帧 / 事件 / 错误）。行格式 `[HH:mm:ss.fff] 收到4B HEX数据:A0 01 4F 4B` 或 `[HH:mm:ss.fff] 事件 按钮 A0 <- AA 55 01 A0 30 04`。底部是收发统计与**丢弃统计**（丢弃 N 帧 / M 字节 · 校验失败 · 队列溢出 · 故障）。 |
| **03 发送 / 模拟接收** | 上半是发送：十六进制、可选追加校验码、实时预览「实际发出 N 字节」、定时发送。下半是模拟接收与推荐用例：不打开串口也能完整走一遍「拆包 → 校验 → 事件匹配 → 回调」，输入框可改，可勾选「追加对应校验码」，也能定时注入；推荐用例每次按当前配置生成三条，位置**从上到下固定**为「会触发事件 / 只接收，不触发事件 / 会被丢弃」，每条带「复制 / 重新生成」按钮，造不出来时显示原因而不是换一条别的效果顶上。 |

### 0. 为什么场景布局不用 LayoutGroup

演示场景里所有控件的位置和尺寸都是构建器写死的（`anchoredPosition` + `sizeDelta`），没有套 `HorizontalLayoutGroup` / `VerticalLayoutGroup`：

| | 写死坐标（本场景） | LayoutGroup 自动排版 |
| :--- | :--- | :--- |
| 视觉密度 | 可以精确到像素地对齐标签列、按钮行、视窗高度，卡片之间能严格等高 | 间距由 padding/spacing 决定，卡内各段高度接近但不完全对齐 |
| 视窗高度控制 | 直接给固定高度，滚动区可预测 | `ContentSizeFitter` 会跟着内容长，需要 `LayoutElement.preferredHeight` 反向锁回 |
| 改界面成本 | 加一行文本要手工挪下面所有 y | 增删元素后自动重排，维护者最省事 |
| 适用前提 | 布局稳定、元素数量固定 | 元素数量、文本长度会变 |

这个场景的定位是「固定结构的调试工作台」：三张卡、每张卡里字段数量确定，硬件协议调参时不该有元素忽增忽减。这种前提下写死坐标换来的是可预期的像素级排版。反过来，如果是列表项、聊天记录、道具栏这类**运行时数量会变**的界面，就必须用 LayoutGroup —— 那才是它的主场。

### 1. 模拟接收

`device.InjectHex(hex)` 把字节直接喂进**真实的拆包链路**（`SerialLink.Inject`），不是绕过规则另开一条路：`BytesReceived` 会涨、校验会照做、事件会照触发，与真机收到一模一样。注入后立刻 `Pump()` 结算统计，所以下面的结论不会滞后一帧。

勾上「追加对应校验码」后改走 `InjectHexWithChecksum`：按当前 `FrameConfig.checksum` 与字节序把手算的那两个字节补在末尾，只输入载荷即可。**默认不勾**——想验证校验逻辑时，输入的就得是完整帧。

点「模拟接收」只跑一次；勾「定时」并填间隔（0.05~60 秒）就按节奏持续注入。

### 2. 推荐用例怎么生成

推荐用例不是写死的示例串，而是**按当前配置反向造帧**（`SerialFrameFactory.GenerateSlots`）。

**三个位置从上到下固定**，不会随配置变化换位——位置固定，才好在三次「模拟接收」之间对比结果：

| 位置 | 标题 | 生成方法 | 造不出来时 |
| :--- | :--- | :--- | :--- |
| 1 | 会触发事件 | 按当前模式算出帧长，填正确包头与长度字段，把某条事件的事件码写进窗口，最后按 `checksum` 算校验码写到帧尾 | 事件表为空、事件码长度与「长度」对不上、开始位落不进数据区时，显示「不存在示例：原因」 |
| 2 | 只接收，不触发事件 | 同上，但把窗口里的值改成任何一道都不匹配的随机值（最多重试 16 次直到 `TryMatch` 落空） | 事件表覆盖的取值太多、凑不出不命中的字节时，显示原因 |
| 3 | 会被丢弃 | 配了校验码就先造一帧合法的再把载荷末字节取反、**不重算校验码**；否则造一段不含包头（Header 模式）的噪声 | 分隔符模式不校验校验码、也没配校验码时，显示原因 |

每条用例在交给界面之前都会被**喂进真正的 `FrameFramer` 校验一遍**（`Probe`）：拆出的帧数、校验失败次数、是否命中事件表，都对上了才算可用。所以这三条不是「看起来像」的示例，而是这套配置真会做出的反应。

造不出来的位置**不会被别的效果顶替**：标题照旧显示，下面用琥珀色写「不存在示例：原因」，复制按钮置灰，还能看明白为什么造不出来。

### 3. 「包头 + 长度」的四个长度参数

选中这个模式后，**01** 卡会多出一行，缺了这行就说不清一帧到底多长：

| 参数 | 含义 | 常见写法 |
| :--- | :--- | :--- |
| 长度位置 | 长度字段相对**帧首**（包头第一个字节）的偏移 | `AA 55 01 A1 ...` 里长度在第 2 字节，填 `2` |
| 字节数 | 长度字段本身占几个字节，1~4 | 单字节长度填 `1`，16 位设备填 `2` |
| 含包头 | 长度值是否已经包含包头与长度字段 | 多数设备「只描述它后面的载荷」，不勾 |
| 固定总长 | 大于 0 时**直接**按这个总长度取帧，不再读长度字段 | 长度恒定的协议填实际帧长；协议靠长度字段说话就填 `0` |

> **固定总长会被拆包器无条件采信**：填了 4 就必须真的是 4 字节一帧。`AA 55` + 1 字节长度 + 2 字节 CRC16 最小也是 5 字节，此时填 4 会让每一帧都被截断、校验必然失败 —— 配置校验会直接拒绝「固定总长不大于校验码长度」的取值。演示场景里遇到「带正确校验码却一直报校验失败」，先看这里的固定总长是不是还留着一个旧值。

### 4. 典型用法

1. 接上真实设备，用 **01** 配好端口与波特率，点打开。
2. 让设备动作一次，看 **02** 里是不是出现预期的帧与事件。
3. 协议对不上时，在 **01** 里改拆包模式/事件表，不用重新进播放模式，下一帧就用新规则。
4. 现场没有设备时，用 **03** 下半部分的模拟接收与推荐用例验证「事件表配得对不对」。
5. 确认无误后点「保存配置」落盘。

---

## 七、测试

| 文件 | 覆盖内容 |
| :--- | :--- |
| `Tests/EditMode/SerialConvertTests.cs` | 十六进制解析/格式化、非法输入、奇数位、`0x` 前缀 |
| `Tests/EditMode/ChecksumTests.cs` | CRC16-MODBUS / XOR8 / SUM8 / SUM16 的已知向量与校验 |
| `Tests/EditMode/FrameFramerTests.cs` | 四种拆包模式的粘包/半包/噪声重同步 |
| `Tests/EditMode/SerialEventTableTests.cs` | 开始位（含负数）、长度不符、越界、窗口切片、`Validate`、`Clone` |
| `Tests/EditMode/SerialLinkTests.cs` | 内存传输层跑通收发与统计 |
| `Tests/EditMode/SerialFrameFactoryTests.cs` | 推荐用例生成器与拆包器必须互相认账：各模式下造出的帧都要被原样接受，校验失败/不合规则的用例要真被拒；三个位置的效果固定（第一条必命中事件表、第二条必不命中、第三条必被丢弃），造不出会触发事件的用例时给出原因 |
| `Tests/EditMode/LoopbackTests.cs` | `[Explicit]` 真机回环，需要一对虚拟串口 |

EditMode 测试不需要硬件；回环测试是 `[Explicit]`，没有虚拟串口时会跳过。

---

## 八、5.x 迁移对照

| 5.x | 6.0.x / 6.1.x |
| :--- | :--- |
| `SerialPort` / `SerialPortController` / `SerialPortManager` | 统一为 `SerialPortDevice` |
| `cnCommWrapper.dll` / `USBDll.dll` | 全部移除，改用 `System.IO.Ports` |
| `DataFormat{ hex, ascii }` | 已移除，**一律按十六进制** |
| `validDataStart` / `validDataLength` | `FrameConfig` 的四种模式（原始/分隔符/定长/包头+长度） |
| `eventKeyStart` / `eventKeyLength` | 事件表的 `startIndex` + `codeLength` |
| `onReceiveSerialByteEvent` / `onReceiveSerialStrEvent` | `onFrame(整帧十六进制)` / `onEvent(事件名, 整帧十六进制)`，另有 C# 事件 `FrameReceived` / `EventFired` |
| `SendText(string)` | 已移除；文本协议请在业务层自行编码成字节后 `SendBytes` |
| `TranslateBytesToString` 等文本工具 | 已移除；需要文本时用 `SerialConvert` 的十六进制工具 + 自己的编码 |

---

## 目录结构

```
com.dreemurrstudio.serialport/
├── Runtime/
│   ├── Core/                      拆包、校验、转换、事件表、模拟数据工厂
│   ├── Device/                    SerialPortDevice
│   ├── Transport/                 ISerialTransport 与真实串口实现
│   ├── UsbHid/                    Windows HID 访问
│   └── link.xml                   IL2CPP 裁剪保护
├── Editor/                        自定义 Inspector、十六进制绘制器
├── Tests/
│   ├── EditMode/                  单元测试
│   ├── Runtime/                   演示场景脚本
│   ├── Editor/                    场景构建器（维护用）
│   └── SerialPortDemo.unity       演示场景
├── Documentation~/
│   ├── USB-HID-Handover.md         HID 子系统交接说明
│   └── SerialPort-Handover.md      整个模块的交接说明（接手先读这篇）
└── README.md / CHANGELOG.md
```

## 已知限制

* 同一进程内同一个 COM 口只能被一个 `SerialLink` 打开。
* 自动断帧依赖「无新字节」判断，`idleFlushMs` 太小会把正常长帧切断，现场设备响应慢时适当调大。
* HID 仅 Windows；`HidDeviceBehaviour` 的报告读取在后台线程，结果统一在 `Update()` 派发。
