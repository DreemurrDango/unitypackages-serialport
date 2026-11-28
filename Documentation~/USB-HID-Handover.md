# USB HID 交接说明

本文档面向后续接手这个模块的开发者（包括 AI 助手）。

## 现状

- 旧的 `Runtime/UsbHid/USBAPI.cs` 与随包分发的 `USBDll.dll` 已删除。那套实现依赖第三方 DLL、
  使用 `Thread.Abort()`（现代 .NET 会抛 `PlatformNotSupportedException`），并且在 `FixedUpdate` 里每 120 帧
  手动 `GC.Collect()`。
- 新的实现只用 Windows 自带的系统 DLL，没有任何随包二进制：
  - `Runtime/UsbHid/HidNative.cs`：`hid.dll` / `setupapi.dll` / `kernel32.dll` 的 P/Invoke 声明。
  - `Runtime/UsbHid/HidManager.cs`：枚举 HID 设备（VID/PID/关键字过滤）。
  - `Runtime/UsbHid/HidDevice.cs`：打开设备、后台线程阻塞 `ReadFile`、写输出报告、特性报告读写。
  - `Runtime/UsbHid/HidDeviceBehaviour.cs`：MonoBehaviour 门面，自动打开 + 主线程派发 + UnityEvent。
- 整个目录被 `#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN` 包住，其他平台不参与编译。

## 平台覆盖

目前只实现 Windows。macOS/Linux 需要各自的原生实现（IOHIDManager / hidraw），
如果将来要支持，正确的做法是新增 `HidBackend` 接口，把现在 `HidDevice` 里的
P/Invoke 调用挪到 `WindowsHidBackend`，再补 `LinuxHidBackend`（`/dev/hidraw*`）与
`MacHidBackend`（IOKit）。不要试图用跨平台的第三方包，包内零依赖是刻意保持的。

## 关键细节

- **报告长度**：Windows 的 `InputReportByteLength` / `OutputReportByteLength` 都**包含 1 字节 Report ID**。
  `HidDevice.Write` 会把不足长度的报告补 0、超出截断；`ReadFile` 缓冲区按 `InputReportLength` 分配。
- **输入缓冲**：`HidD_SetNumInputBuffers(handle, 256)`。系统默认只有 32，高频设备会丢包。
- **停止读取**：先置 `_running=false`，再 `CancelIo`，然后 `Join(300)`。不这样做的话
  阻塞中的 `ReadFile` 会让线程永久挂起（旧的 `Thread.Abort` 就是这么来的）。
- **线程**：读取回调在后台线程，`HidDeviceBehaviour` 通过 `UnityMainThreadDispatcher` 切回主线程，
  然后用 `Update` 里的队列消费。队列上限 256，超出丢最旧的。
- **热插拔**：没有做 Windows 消息监听，插拔后需要手动调用 `Rescan()`。
  做自动热插拔的正确做法是注册 `WM_DEVICECHANGE` 的隐藏窗口，成本不低，按需再加。

## 尚未验证的部分

用户明确要求「不做过多测试检查，等真实项目再验证」。因此下面这些只在代码层面成立，
没有实机验证过：

1. 具体型号设备的报告长度与 Report ID 约定（不同厂商差异很大）。
2. `HidD_GetFeature` / `HidD_SetFeature` 的缓冲区长度是否符合厂商预期。
3. IL2CPP 后端下的 P/Invoke（`hid.dll` 等系统库不需要 `link.xml`，托管侧只有 `System.IO.Ports` 需要）。
4. macOS/Linux 完全未实现。

## 调试建议

- `HidDeviceBehaviour.DescribeAll()` 返回当前所有 HID 设备的描述，把它打到控制台就能核对 VID/PID。
- 打开 `logReports` 会把每个输入报告以十六进制打到控制台，排查协议时很有用，正式发布要关掉。
- 如果 `Open` 报「没有匹配到 HID 设备」，先用 Windows 的「设备和打印机」或 USBView 确认设备类型，
  复合设备（键盘/鼠标）会被系统独占，普通用户态进程打不开。
