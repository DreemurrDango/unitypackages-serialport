# 串口模块交接文档（com.dreemurrstudio.serialport 6.3.0）

> 写给下一个接手这个模块的人（包括 AI 助手）。读完这一篇，配合包内 `README.md` 就能上手。

## 一、这是什么

Unity 串口 + USB HID 通信模块，以 UPM 本地包形式存在。

| 项 | 值 |
| :--- | :--- |
| 包路径 | `Packages/com.dreemurrstudio.serialport/`（宿主工程 `E:/UnityProjects/模块化测试`，嵌入式包） |
| 当前版本 | `6.3.0`（`package.json`） |
| Unity | 6000.3.27f2 |
| 仓库 | https://github.com/DreemurrDango/UnityPackages-SerialPort.git ，分支 `main` |
| 依赖 | **零第三方依赖**，也不依赖 `com.dreemurrstudio.core`（6.1.0 起刻意断开） |
| 数据约定 | 一律十六进制字符串，6.1.0 起删除了所有文本/编码相关 API |

包内文档分工：`README.md` 是使用者手册（API、配置、编辑器界面、迁移对照），`CHANGELOG.md` 记版本变更，`Documentation~/USB-HID-Handover.md` 是 HID 子系统的专门交接说明。**本文不复制它们的内容**，只写「接手时必须知道、但文档里没写」的部分。

## 二、当前状态

`6.3.0` 已完成、已跑通测试、已提交推送：commit `f797f1b`（`b5be1b9..f797f1b main -> main`）。工作区干净。

推送注意：**bash 自带的 git 没有 credential helper**，会报 `could not read Username for 'https://github.com'`；推送必须用 `"C:/Program Files/Git/cmd/git.exe" push origin main`。远端仓库已迁移，现在推的是 https://github.com/DreemurrDango/UnityPackages-SerialPort.git 。

## 三、架构地图

### 程序集

| 程序集 | 位置 | 引用 |
| :--- | :--- | :--- |
| `DreemurrStudio.SerialPortSystem` | `Runtime/` | `references: []`（空，零依赖） |
| `DreemurrStudio.SerialPortSystem.Editor` | `Editor/` | Runtime + uGUI/TMP |
| `DreemurrStudio.SerialPort.Tests.EditMode` | `Tests/EditMode/` | Runtime + TestRunner |
| `DreemurrStudio.SerialPort.Tests` | `Tests/Runtime/` | Runtime + TMP + uGUI（演示脚本） |
| `DreemurrStudio.SerialPort.Tests.Editor` | `Tests/Editor/` | Runtime + Editor（场景构建器） |

注意 `Tests/Runtime` 的 asmdef 文件名与程序集名不一致（文件叫 `DreemurrStudio.SerialPort.Tests.Runtime.asmdef`，name 是 `DreemurrStudio.SerialPort.Tests`），改引用时按 name 找。

### 命名空间分界（踩过坑）

- `DreemurrStudio.SerialPortSystem.Core`：`FrameConfig`、`FrameMode`、`ChecksumKind`、`FrameFramer`、`SerialFrame`、`SerialLink`、`SerialFrameFactory`（含 `FrameSampleKind` / `FrameSampleRole` / `FrameSampleSlot`）、`SerialConvert`、`Checksums`
- `DreemurrStudio.SerialPortSystem`：`SerialEventTable`、`SerialEventRule`、`SerialPortDevice`、`SerialPortNameMode`
- `DreemurrStudio.SerialPortSystem.UsbHid`：HID 相关，整目录被 `#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN` 包住
- `DreemurrStudio.SerialPortSystem.DEMO`：`SerialPortDemoPresenter`（演示场景脚本）
- `DreemurrStudio.SerialPortSystem.EditorTools`：`SerialPortDemoSceneBuilder`

**`FrameSampleSlot` 这类被演示脚本引用的类型必须建在 namespace 级**，不能嵌套在工厂类里，否则 Presenter 引用时 `CS0246`。

### 数据流

```
ISerialTransport（真实串口 / 模拟）
  -> SerialLink 后台读线程：塞进字节队列
  -> SerialLink.Drain()：主线程取出，喂给 FrameFramer
  -> FrameFramer.Feed()：按 FrameConfig 拆包 + 校验（IFrameValidator）
       校验失败 -> ChecksumFailures++，计入 DiscardedFrames/DiscardedBytes
  -> SerialLink.FrameReceived/FramesReceived
  -> SerialPortDevice.Dispatch()：
       logFrames -> FrameReceived 事件 -> eventTable.TryMatch
       -> logEvents -> EventFired / onEvent(事件名, 整帧HEX) -> onFrame(整帧HEX)
```

所有回调都在主线程。`SerialPortDevice.Pump()` 是「立刻处理一次队列」的手动入口，模拟接收（Inject）后要靠它同步拿到结果——**不要靠等 Update**。

## 四、必须守住的不变量

这几条是踩过 bug 换来的，改动前先读：

1. **工厂造的帧必须能被拆包器原样接受。** `SerialFrameFactory` 与 `FrameFramer` 对「总长怎么算」必须是同一套规则。历史 bug：`fixedTotalLength > 0` 时拆包器按固定总长截帧、工厂按长度字段造更长的帧，导致「正确帧」CRC 必然失败。
2. **帧长必须容得下「事件码窗口 + 校验码」。** 历史 bug：原始/分隔符模式帧长从 1 字节起试，2 字节 CRC 把载荷全盖住，造的「正确帧」自己过不了校验。
3. **原始模式配了校验码就要真校验。** 6.1.1 之前 `FrameFramer` 的 Raw 分支写死 `validate: false`，配了校验码也永远通过，使用者以为校验生效了。分隔符模式不校验（分隔符即边界、帧内无校验位），这是有意的，README 里写了。
4. **推荐用例必须在 `Probe` 里喂进真正的 `FrameFramer` 复核**（拆出的帧数、校验失败次数、是否命中事件表），对上了才显示。所以「界面上写什么效果」= 「这套配置真会怎样」，不是标签。
5. **推荐用例三个位置固定**：0 会触发事件 / 1 只接收不触发 / 2 会被丢弃。造不出来时**写明原因**，绝不换一条别的效果顶上——位置和标题固定，用户才能跨次对比。
6. **计数单位**：`DiscardedFrames` 是帧、`DiscardedBytes` 是字节，界面要都显示。`FlushIfIdle`/`FlushPending` 后必须结算快照，否则重复累加。
7. **事件名用字符串不用枚举**：配置文件给人看、枚举序列化在增删项时会错位、事件低频开销可忽略。这条是设计决定，别改回枚举。

## 五、演示场景的隐形契约

演示场景 `Tests/SerialPortDemo.unity` 里，`SerialPortDemoPresenter` 的字段是**按名字**由场景构建器 `SerialPortDemoSceneBuilder` 赋值的，改字段名 = 断场景。

- 构建器入口：反射调 `SerialPortDemoSceneBuilder.Build()`。
- **构建器会 `EditorSceneManager.NewScene(EmptyScene, Single)` 整场景重建**。这曾经冲掉用户手动排版且无法恢复（`Temp/__Backupscenes` 是二进制、回收站里只有提交版、`.dsh/rewind-snapshots` 只存 <400KB 文本）。构建器里已加 `BackupExistingScene()`（复制到 `Temp/SceneBackups/SerialPortDemo.unity.bak`），但**能就地改就别重建**。
- 场景 `.meta` 的 guid 是 `53a26e3e516e29340a7ca321ed34be1d`，宿主 `Assets/vHierarchy/vHierarchy Data.asset` 引用了它，重建后 guid 会变，必须改回。
- 三卡布局是**写死坐标**（不是 LayoutGroup），理由见 README `### 0. 为什么场景布局不用 LayoutGroup`：固定结构的调试工作台，坐标写死更可控；运行时数量会变的列表（日志、事件表）才用 LayoutGroup + ScrollRect。
- ScrollRect 的 Viewport 必须 `Image.raycastTarget = true`，否则收不到 `IBeginDragHandler`，滚轮能用而拖动没用（6.2.0 的 bug）。

## 六、怎么验证（每次都这么做）

1. **EditMode 测试**（不需要硬件）：`unity test --mode EditMode --output <path>`。当前 52 个用例：51 passed / 0 failed / 1 skipped（跳过的是 `[Explicit]` 真串口回环，需要 COM7/COM8 虚拟串口对）。
   - 若要跑带 TestRunner API 的脚本，必须在 `Assets/DreemurrTestTools/` 建 asmdef（`references: ["UnityEditor.TestRunner","UnityEngine.TestRunner"], includePlatforms: ["Editor"]`）。写在 `Assets/` 根属于 Assembly-CSharp-Editor，**拿不到 TestTools 命名空间**。用完用 `AssetDatabase.DeleteAsset` 删掉，残留会阻塞编译。
2. **Play Mode 手动验收**：进 play mode，串口不用开，用模拟接收注入三条推荐用例，应分别得到「触发 1 条事件 / 不触发事件 / 校验失败被丢弃」。截图用 `unity_eval` 跑 `ScreenCapture.CaptureScreenshotAsTexture()` + `EncodeToPNG()`（`unity_command` 没有截图命令）。
3. **改完 .cs 必须强制重编译**：`File.SetLastWriteTimeUtc` + `AssetDatabase.ImportAsset(path, ForceUpdate|ForceSynchronousImport)` + `CompilationPipeline.RequestScriptCompilation()`，再等 25~30 秒。`AssetDatabase.Refresh` 不会让改过的 .cs 重编译，会跑到旧程序集上得出假结论。

## 七、环境坑（省时间）

- **Unity 有未保存改动时弹 `#32770`「场景已更改」模态框，会卡住 Pipeline 直到被点掉**，`unity_status` 显示 `unreachable`。修法：`EnumWindows` + `GetWindowThreadProcessId` 找属于 Unity PID 的 `#32770`，`EnumChildWindows` 找 caption 为「保存」的 Button，`SendMessageW(h, 0x00F5, 0, 0)` 点掉，几秒后恢复 `ready`。
- Pipeline `script eval` 默认 30 秒超时，跑长任务会 `504`；`unity_cli` **没有** `eval` 子命令，测试用 `unity test`。
- 进/出播放模式是 `unity_command` 的 `editor.playmode.start` / `editor.playmode.stop`，没有 `status`、没有 `screenshot`。
- `unity_eval` 顶层脚本不能写 `yield`；一次只能一段脚本，要等帧就分两次调用。
- 反射调私有成员用 `BindingFlags.Instance|NonPublic`；`FrameSampleSlot` 取 `Sample` 要用 `GetField` 不是 `GetProperty`。
- `FrameFramer.Flush(long, List<SerialFrame>)` 注意签名，`SerialLink.FlushPending()` 返回 int。
- PowerShell 内联 `-Command` 容易静默失败，写成 `.ps1` 再 `-File` 执行；含中文必须存 UTF-8 带 BOM。

## 八、常见改动怎么做

| 任务 | 要动的地方 |
| :--- | :--- |
| 加一个可配置字段 | `FrameConfig` / `SerialPortDevice` 加字段并写 Tooltip -> `Editor/SerialPortDeviceEditor.cs` 手绘一行 -> `SerialPortDemoPresenter` 加控件字段 + `ApplyFrameSettings` 写入 -> `SerialPortDemoSceneBuilder` 按同名字段赋值 -> README 表格 |
| 改拆包语义 | `FrameFramer`（真拆包）+ `SerialFrameFactory`（造样本，必须在 `Probe` 里复核）+ `FrameFramerTests` / `SerialFrameFactoryTests` |
| 加校验算法 | `Checksums.SizeOf/Compute` -> `ChecksumKind` 枚举 -> `ChecksumsTests` 加已知向量 -> Inspector 下拉（自动） |
| 改事件匹配 | `SerialEventTable.ResolveStart/TryMatch` + `SerialEventTableTests`；注意负数开始位是从帧尾数 |
| 改演示界面 | 优先**就地改场景**或改 Presenter；改构建器要接受「整场景重建」的代价 |

Inspector 是**手绘**的（`[CustomEditor]` + 手写 OnInspectorGUI），不是默认 Inspector。`HexBytesDrawer` 只在手绘时用 `HexBytesRow` 才生效——直接 `PropertyField` 传 SerializedProperty 时 drawer 的 isArray 分支不生效（这是 6.1.x 的老 bug）。

## 九、待办 / 开放问题

- 场景重建的备份机制只写到 `Temp/`，跨机器不保留；若以后还要频繁重建，考虑把备份写到宿主工程 `Library/` 之外并给人看得到的位置。
- HID 只支持 Windows；macOS/Linux 的正确做法见 `Documentation~/USB-HID-Handover.md`（抽 `HidBackend` 接口，不要引第三方包）。
- 自动断帧依赖「无新字节」判断，`idleFlushMs` 过小会把长帧切断——现场问题优先怀疑这一项。

## 十、建议先加载的技能

| 技能 | 什么时候用 |
| :--- | :--- |
| `unity-workflow` | 任何要用 `unity_*` 工具操作编辑器/场景的场合，先读它 |
| `unity-pipeline` | 需要编译、跑测试、eval、进播放模式、截图时的命令速查 |
| `ui-ugui` | 改演示场景的 Canvas / RectTransform / ScrollRect |
| `ui-imgui` | 改 `SerialPortDeviceEditor` 这个手绘 Inspector |
| `diagnosing-bugs` | 「配了校验码还是不通过」「帧数对不上」这类问题，先建立可复现的最小用例 |
| `windows-integrity-label` | 工作区里的程序出现「换到别处就正常」的怪问题时（COM 失败、写不了 %TEMP%） |
