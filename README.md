# Unity 串口通信模块 (Serial Port Module)

## 概述

本模块提供 Unity 项目里访问串口（COM）与 USB HID 设备的能力，覆盖两类典型场景：

* **低频事件型设备**：玩家互动装置、按钮面板。数据包很短（例如 `A0`、`FF`），一次读取就是一条消息。
* **高频数据流设备**：心电仪、压力/称重传感器。每秒上百包，通常有固定包头与长度字段，必须处理粘包与半包。

6.0.0 是一次完全重写：底层换成 .NET 自带的 `System.IO.Ports`，不再附带 `cnCommWrapper.dll` / `USBDll.dll` 这类预编译原生 DLL；5.x 里 `SerialPort` / `SerialPortController` / `SerialPortManager` 三个几乎相同的组件合并为一个 `SerialPortDevice`。**升级前请阅读文末的迁移对照表。**

## 核心特性

* **四种拆包模式**：`Raw`（一次读取成帧）、`Delimiter`（分隔符）、`FixedLength`（定长）、`HeaderLength`（包头 + 长度字段）。半包自动缓冲拼接，噪声自动重同步并计数。
* **四种校验码**：CRC16-MODBUS、XOR8、SUM8、SUM16；发送时自动追加，接收时按配置校验。
* **后台读线程 + 主线程派发**：读串口在独立线程，拆包后进队列，`Update()` 里统一在主线程派发事件，业务侧可以直接改 UI。
* **端口占用保护**：同一个 COM 口被两个链路打开时 Windows 会让其中一方静默收不到数据，`SerialPortRegistry` 在打开前就拦下并给出明确错误。
* **可替换传输层**：`ISerialTransport` 让链路可以跑在真实串口、模拟数据或自定义传输上，因此拆包/收发逻辑都能离线单测。
* **配置外部化**：串口参数与拆包配置可以存成 JSON 放到 `StreamingAssets`，打包后仍可修改；支持「启动时自动载入配置文件」。
* **端口名自动匹配**：配置里端口名可以写成「按正则匹配」，安装到新机器后串口号变了也能自动挑到正确的口。
* **事件规则**：三种帧筛选（帧前缀 / 逐字节掩码 / 任意帧）+ 五种取值（不取值 / 单字节 / 2 字节 / 4 字节 / 文本）+ 取值映射表。同一帧可以同时取出方向与幅度；电气接错线时改映射表就能在软件侧重映射，不用动硬件。
* **十六进制字段**：`FrameConfig.Delimiter` / `Header`、事件规则的匹配键与掩码，在 Inspector 里直接填 `AA 55`、`0D 0A`，不用心算十进制。
* **中文 Tooltip**：`SerialPortDevice` 以及 `SerialPortSettings` / `FrameConfig` / `SerialEventRule` 的每个字段都有中文说明，鼠标悬停即可看到。
* **编辑器工具**：`SerialPortDevice` 的自定义 Inspector（端口下拉、参数、配置存取、实时统计），每个字段只出现一次；不再提供内置的串口调试窗口。
* **USB HID**：零二进制依赖的 Windows HID 访问（枚举、读报告、写报告、Feature Report），附交接文档。

## 依赖项

| 依赖 | 版本 | 用途 |
| :--- | :--- | :--- |
| `com.dreemurrstudio.core` | 1.0.0 | `UnityMainThreadDispatcher`（HID 回调切主线程） |

`System.IO.Ports` 由 Unity 自带的 Mono / .NET 提供，**不需要**额外包。IL2CPP 下已通过 `Runtime/link.xml` 保护相关类型不被裁剪。

* 仅在 Windows / macOS / Linux 的 Standalone 与 Editor 下可用；WebGL 等平台编译即使通过，运行时也会抛 `NotSupportedException`。
* USB HID 部分**仅 Windows**（`hid.dll` / `setupapi.dll` P/Invoke）。

---

## 一、快速开始

### 1. 挂组件

1. 场景里新建空物体（例如 `SerialPortDevice`）。
2. 添加组件 **DreemurrStudio → 串口设备 (Serial Port Device)**。
3. 在 Inspector 里配置 **Port Name**（如 `COM3`）、**Baud Rate**（如 `9600`）、数据位/校验位/停止位。
4. 需要拆包时在 **Frame Config** 里选模式；默认 `Raw` 表示每次读取到的数据整段就是一帧。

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
        // 命中 Event Rules 的帧会额外触发一次，带规则名。
        device.EventReceived += OnEvent;
    }

    private void OnDisable()
    {
        device.FrameReceived -= OnFrame;
        device.EventReceived -= OnEvent;
    }

    private void OnFrame(SerialFrame frame)
    {
        Debug.Log($"第 {frame.Sequence} 帧，{frame.Length} 字节：{frame.ToHex()}");
    }

    private void OnEvent(string eventName, SerialFrame frame)
    {
        if (eventName == "按下") { /* ... */ }
    }

    public void SendStart()
    {
        device.SendHex("A0 01 02 03");            // 十六进制字符串，分隔符随意
        device.SendText("HELLO" + "\r\n");          // 按 Settings.Encoding 编码
        device.SendWithChecksum(new byte[] { 0xA0, 0x01, 0x02, 0x03 });  // 追加 FrameConfig.Checksum
    }
}
```

不开 `autoOpen` 时手动调用 `device.Open()` / `device.Close()`；返回 `false` 表示打开失败，原因见 `device.Link.LastError`。

### 3. 事件规则（可选）

**Event Rules** 把「这一帧是什么事件」翻译成一个具名事件 + 一个取值标签，避免在业务里写一堆 `if`。
一条规则 = **怎么筛选帧** + **从帧里取什么** + **取值怎么翻译**。

#### 3.1 筛选方式（Match Mode）

| Match Mode | 判定 | 典型设备 |
| :--- | :--- | :--- |
| `帧前缀` Prefix | 帧以 `Key` 开头 | 短事件码：`A0`、`A1`、`AA`、`BB` |
| `逐字节掩码` ByteMask | `掩码 & 帧` 逐字节等于 `期望值 & 掩码`，掩码为 `00` 的字节不参与比较 | 固定包头、中间带流水号/序号 |
| `任意帧` Always | 不做筛选，每帧都命中 | 只关心第 N 个字节的量表 |

* `Key Is Text` 未勾选时 `Key` / `掩码` / `期望值` 都按十六进制解析（`A0 01`、`FF FF 00 FF`）；勾选后 `Key` 按文本前缀比较，`Ignore Case` 控制是否忽略大小写。
* 未命中任何规则的帧事件名为空字符串，仍然会触发 `FrameReceived`。

#### 3.2 取值（Value Mode）

| Value Mode | 读取 | 长度 |
| :--- | :--- | :--- |
| `不取值` None | 只派发事件名 | — |
| `单字节` Byte | 1 字节，0~255 | 1 |
| `2 字节整数` UInt16 | 2 字节整数，字节序由 `Value Little Endian` 决定 | 2 |
| `4 字节整数` UInt32 | 4 字节整数 | 4 |
| `文本` Text | 按 `Settings.Encoding` 解码，最多 `Value Length` 字节，遇到 `\0` 截断 | `Value Length` |

`Value Offset` 是取值起点相对**帧首**的偏移（从 0 开始）。取值越界时该帧不命中，不会抛异常。

#### 3.3 取值映射（Value Maps）

`Value Maps` 把设备发来的原始数值翻译成业务含义：`1 → 上`、`2 → 下`、`3 → 左`、`4 → 右`。
命中时 `Label` 会作为「取值标签」传给业务；`Name` 留空则继续用规则名，填了就用它覆盖——
这样同一帧的方向与幅度可以做成两条规则、各给一个事件名。

> 电气接错线（上下左右接反）时**不要改硬件**，直接改这张表即可在软件侧重映射。

#### 3.4 三个典型场景

| 设备 | 规则配置 | 收到的数据 | 派发结果 |
| :--- | :--- | :--- | :--- |
| 短事件码面板 | Prefix `A0`，不取值 | `A0 01 02 03` | 事件名 `A0 短事件` |
| 固定包头 + 方向字节 | Prefix `01 02`，Byte @ 3，映射 `1上 / 2下 / 3左 / 4右` | `01 02 00 03 AA FF` | `方向 = 左` |
| 同一帧取方向 + 幅度 | 两条规则，Prefix 都是 `01 04`：一条 Byte @ 3（带映射），一条 Byte @ 5（不带映射） | `01 04 00 03 00 05 AA FF` | `摇杆方向 = 左`、`摇杆幅度 = 5` |

业务侧接 `onEventValue(事件名, 取值标签, 整帧十六进制)` 即可；需要帧对象时用 C# 事件 `EventFired`。

### 4. 配置文件

`device.SaveConfig()` 把当前 `settings` + `frameConfig` + `eventRules` + 端口名匹配模式写到
`Assets/StreamingAssets/Configs/ComConfigs/<文件名>.json`（运行时为 `Application.streamingAssetsPath` 下同路径）。
`device.LoadConfig()` 读回并重建链路，`device.ConfigPath` 可以拿到实际路径。

文件名按下面的优先级决定：

| 优先级 | 来源 | 说明 |
| :--- | :--- | :--- |
| 1 | `SaveConfig(fileName)` / `LoadConfig(fileName)` 的显式参数 | 代码里指定，最优先 |
| 2 | Inspector 的 `Config File Name` | 留空则走第 3 条 |
| 3 | **所在 GameObject 的名字** | 默认策略：`SerialPortDevice` 物体 → `SerialPortDevice.json` |

> 默认用物体名而不是端口名：现场主机换个 COM 口不该让整份配置读不到。
> 需要多个物体共用一份配置时，把它们 `Config File Name` 填成同一个值即可。

#### 物体改名会自动迁移配置文件

编辑器里给物体改名时，如果 `Config File Name` 为空且旧名字对应的 JSON 存在，组件会把它**自动重命名**成新名字，
并在 Console 打一条 `物体改名，配置文件已同步改名：… → …`。显式填了 `Config File Name` 的物体不参与迁移。

Inspector 的「配置」区有「保存配置 / 从配置载入 / 在文件夹中显示」三个按钮，勾选 **Load Config On Enable** 后，
`OnEnable` 会自动读取同名配置文件——这样同一份工程拷到现场主机，只要改一次 JSON 就能对上新的串口号。

### 5. 端口名自动匹配

安装到实际主机后串口号常常与开发机不同（USB 转串口拔插也会变号）。把 `Name Mode` 设为
**Auto By Pattern**，并给出正则可让组件自己挑端口：

| 字段 | 说明 |
| :--- | :--- |
| Name Pattern | 匹配可用串口的正则，默认 `COM[2-9]`，忽略大小写 |
| 解析时机 | `Open()` 之前；命中的端口会写回 `Settings.PortName` |

被其它链路占用的端口会被跳过；一个都没匹配到时 `Open()` 返回 `false`，原因在 `Link.LastError`。

---

## 二、拆包模式（Frame Config）

| 模式 | 适用场景 | 关键字段 |
| :--- | :--- | :--- |
| `Raw` | 低频事件设备（`A0`、`FF`）。一次读取到的字节就是一条消息 | — |
| `Delimiter` | 文本协议，`\r\n`、`;` 等分隔 | `Delimiter`（十六进制文本，如 `0D 0A`）、`Include Delimiter` |
| `FixedLength` | 每包长度完全固定 | `Fixed Length` |
| `HeaderLength` | 高频量表设备，固定包头后跟长度字段 | `Header`（十六进制文本，如 `AA 55`）、`Fixed Total Length`（>0 时忽略长度字段）、`Length Field Offset`、`Length Field Size`（1~4）、`Length Field Little Endian`、`Length Includes Header` |

公共字段：

* `Checksum` / `Checksum Little Endian`：帧尾校验码类型与字节序。非 `None` 时拆包器会自动补上校验码长度（长度字段只描述载荷即可）。
* `Max Frame Length`：单帧上限，超过视为长度不可信，丢 1 字节重新找包头。
* `Max Pending Bytes`：待拼接缓冲上限，防止设备一直不发分隔符时内存无限增长。
* `Keep Invalid Frames`：校验失败时是否仍然把帧交给上层（默认丢弃并计入 `ChecksumFailures`）。
* `Idle Flush Ms`（自动断帧）：超过这么多毫秒没有新字节，就把缓冲里的残留当成一帧交出来，供**没有明确分隔符/长度字段**的设备使用（例如按键面板在空闲后才算一包）。默认 6000，填 0 关闭。

`Raw` 模式不做拼接，因此**不适合**会粘包的高速流；`HeaderLength` 会在噪声里自动重新同步，并统计 `DiscardedBytes`。

## 三、统计与故障

`device.Statistics`（`SerialStatistics`）字段：

| 字段 | 含义 |
| :--- | :--- |
| `BytesReceived` / `BytesSent` | 底层读到的 / 写出的字节数 |
| `FramesReceived` / `FramesSent` | 成帧数 |
| `DiscardedBytes` | 拆包重同步时丢弃的噪声字节 |
| `DroppedFrames` | 队列满时丢掉的最旧帧数 |
| `ChecksumFailures` | 校验失败的帧数 |
| `Faults` | 读线程异常次数 |

链路级故障通过 `device.onLinkFault`（UnityEvent<string>）或 `Link.Faulted` 事件抛出，`Link.LastError` 保存最近一条错误。

## 四、编辑器工具

> 6.0.1 起移除了内置的「串口控制台」窗口：串口本身的验证用专门的调试助手（如 sscom、串口猎人）更直接，Unity 侧只需要保证「能连上、能收发」。

* **自定义 Inspector**：分四块，**每个字段只出现一次**——① 连接（端口下拉/手输、匹配模式与正则、波特率/数据位/校验位/停止位/流控、DTR/RTS、打开/关闭/重建、配置文件路径与存/取按钮、实时统计）② 开关（autoOpen、maxFramesPerUpdate、队列容量、日志开关、UnityEvent）③ 拆包配置（全部带中文 Tooltip）④ 事件规则列表（用自定义绘制器，带一行摘要）。
* **十六进制绘制器**：`[HexBytes]` 标注的 `byte[]` 字段（`Delimiter`、`Header`）在 Inspector 里填 `AA 55`、`0D 0A`；事件规则的 `Key` / `Mask` 同样是十六进制文本，非法输入会就地提示。
* **事件规则绘制器**：`SerialEventRule` 按「事件名 → 匹配方式 → 取值 → 取值映射」分组显示，切换匹配方式/取值模式时自动隐藏无关字段，顶部有一行摘要（例如 `方向 <- 01 02 [Byte@3]`）。
* **演示场景**：`Tests/SerialPortDemo.unity`。左侧是串口设置与事件调试，中间是接收区，右侧是发送区，布局参照常见串口调试助手：

  | 区域 | 内容 |
  | :--- | :--- |
  | 01 串口设置与事件调试 | 端口下拉、自动匹配正则、波特率/数据位/校验位/停止位、打开按钮、连接状态、统计；下方是**事件功能调试**：三个按钮分别注入 `A0 01 02 03`、方向帧 `01 02 00 03 AA FF`、摇杆帧 `01 04 00 03 00 05 AA FF`，命中的规则与取值标签显示在上方日志里 |
  | 02 接收区 | 十六进制 / 文本显示切换、时间戳、自动断帧毫秒数；**可滚动日志视窗**，每行格式为 `[时间戳] 收到 4B HEX数据:A0 01 4F 4B`；收发字节计数、清空、计数复位 |
  | 03 发送区 | 任意十六进制或文本、校验码（CRC16-MODBUS / XOR8 / SUM8 / SUM16）、实际发出的字节预览、定时发送 |

  场景里只有 **一个** `SerialPortDevice`（默认 `COM7`）参与实际业务；另一个口由 `RemoteDeviceSimulator`
  占用（默认 `COM8`），它会在收到 `A0` 开头的数据时回 `A0 01 4F 4B`、收到 `B1` 开头时回 `B1 05`，
  所以即使现场没有真实硬件，也能把整条链路走通。事件调试**完全不经过串口**，没有硬件也能验证规则。

## 五、USB HID（仅 Windows）

```csharp
using DreemurrStudio.SerialPortSystem.USB;

// 枚举所有 HID 设备
foreach (var info in HidManager.Enumerate())
    Debug.Log(info.DisplayName);   // VID_1234&PID_5678 厂商 产品

// 按 VID/PID 打开并读取输入报告
foreach (var info in HidManager.Enumerate(0x1234, 0x5678))
{
    var device = HidDevice.Open(info, out var error);
    if (device == null) { Debug.LogError(error); continue; }

    device.ReportReceived += report => Debug.Log("收到 " + report.Length + " 字节");
    device.StartReading();
    device.Write(new byte[] { 0x00, 0x01, 0x02 });   // 第 0 字节是 Report ID
    break;
}
```

也可以直接挂 `HidDeviceBehaviour` 组件，按 VID/PID 或产品名匹配，事件走 UnityEvent。

细节与已知限制（热插拔需要手动 Rescan、报告长度包含 Report ID 等）见 `Documentation~/USB-HID-Handover.md`。

## 六、测试

| 测试 | 内容 |
| :--- | :--- |
| `Tests/EditMode/FrameFramerTests.cs` | 四种模式的粘包、半包、重同步、超长缓冲 |
| `Tests/EditMode/ChecksumsTests.cs` | CRC16-MODBUS 标准向量（`123456789` → `0x4B37`）、XOR/SUM、篡改必失败 |
| `Tests/EditMode/SerialConvertTests.cs` | 五种十六进制写法、奇数位与非法字符报错、文本编解码、配置校验 |
| `Tests/EditMode/SerialLinkTests.cs` | 模拟链路收发、队列溢出丢最旧、发送统计、自动追加校验码 |
| `Tests/EditMode/SerialEventMatcherTests.cs` | 事件匹配：前缀/掩码/任意帧、三种取值模式、字节序、映射与越界不命中 |
| `Tests/EditMode/LoopbackTests.cs` | `[Explicit]` 真机回环，端口不存在或被占用时自动跳过 |

`Tests/SerialPortDemo.unity` 是手动验收场景：先确认 `RemoteDeviceSimulator` 已占住 `COM8`（`IsOpen` 为真），
点「打开串口」连上 `COM7`，在发送区输入 `A0 01 02 03` 回车，接收区应出现 `收到 4B HEX数据:A0 01 4F 4B`（模拟设备的回包）。
点左侧「A0 短事件 / 方向 03 / 摇杆 03 / 05」可以直接验证事件规则，不需要任何硬件。

## 七、从 5.x 迁移

| 5.x | 6.0.x |
| :--- | :--- |
| `SerialPort` / `SerialPortController` / `SerialPortManager` | 统一为 `SerialPortDevice`（三者行为差异靠 `FrameConfig` 表达） |
| `GetInstance()` / `GetInstance(string)` | 删除。场景里直接持有组件引用，或用 `FindFirstObjectByType<SerialPortDevice>()` |
| `PortInfo`（portID / baudRate / bufferLength / format / validDataStart…） | `SerialPortSettings`（portName / baudRate / dataBits / parity / stopBits / encoding…）+ `FrameConfig` |
| `validDataStart` / `validDataLength` | `FrameConfig` 的拆包模式（`Raw` / `Delimiter` / `FixedLength` / `HeaderLength`） |
| `eventKeyStart` / `eventKeyLength` | 事件规则的 `valueOffset`（取值起点）+ `valueMode`（取几个字节） |
| `SerialEvent{ name, key }` | `SerialEventRule`：`matchMode`（帧前缀/逐字节掩码/任意帧）+ `key` / `maskPattern` / `maskValue` + `valueMode`（不取值/单字节/2 字节/4 字节/文本）+ `valueOffset` + `valueMaps` 映射表 |
| `CheckCodeType{ None, CRC16, XOR, SUM }` | `ChecksumKind{ None, Crc16Modbus, Xor8, Sum8, Sum16 }` |
| `DataFormat{ hex, ascii }` | `PayloadEncoding{ Hex, Ascii, Utf8 }` |
| `Send(string, CheckCodeType, int)` | `SendHex(string)` / `SendWithChecksum(byte[])` + `FrameConfig.Checksum` |
| `onReceiveSerialByteEvent` / `onReceiveSerialStrEvent` | `onFrameEvent`（事件名 + 十六进制）/ `onFrameText`（事件名 + 文本）/ `onEventValue`（事件名 + 取值标签 + 十六进制），另有 C# 事件 `FrameReceived` / `EventReceived` / `EventFired` |
| `ShowFullDebugLog` / `showFullEventLog` | `logConnection` / `logFrames` / `logEvents` / `logErrors` 四个开关 |
| Odin Inspector 依赖 | 无。Inspector 使用原生 IMGUI |
| `cnCommWrapper.dll` / `USBDll.dll` | 删除，改用 `System.IO.Ports` 与 `hid.dll` P/Invoke |

配置文件格式也随之改变（JSON 结构不同），升级后需要重新保存一次配置。

## 目录结构

```
com.dreemurrstudio.serialport/
├── Runtime/
│   ├── Core/          拆包、校验、转换、链路、注册表（纯 C#，可离线单测）
│   ├── Transport/     ISerialTransport 实现：真实串口 / 模拟 / 不支持平台
│   ├── Device/        SerialPortDevice（MonoBehaviour 门面）
│   └── UsbHid/        Windows HID 访问与 HidDeviceBehaviour
├── Editor/            SerialPortDevice 自定义 Inspector + 事件规则/十六进制绘制器
├── Tests/
│   ├── EditMode/      拆包/校验/转换/链路/回环测试
│   ├── Runtime/       演示场景脚本与模拟远端设备
│   └── SerialPortDemo.unity
└── Documentation~/    USB HID 交接文档
```

## 已知限制

* `System.IO.Ports` 的 `DataReceived` 事件在 Mono 上不稳定，本模块改用后台线程阻塞读，因此读超时（`Read Timeout`，默认 100 ms）决定关闭串口时的响应延迟。
* 端口名在 Linux 下是 `/dev/ttyUSB0` 这类路径，`SerialPortRegistry` 的占用保护按字符串比较，跨进程无效。
* HID 部分未做热插拔监听，设备插拔后需要重新 `Rescan` / 重新打开。