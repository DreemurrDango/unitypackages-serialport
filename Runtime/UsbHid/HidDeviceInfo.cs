using System;

namespace DreemurrStudio.SerialPortSystem.UsbHid
{
    /// <summary>枚举到的一个 HID 设备。</summary>
    public sealed class HidDeviceInfo
    {
        /// <summary>设备接口路径，打开设备时使用。</summary>
        public string Path { get; internal set; }
        public ushort VendorId { get; internal set; }
        public ushort ProductId { get; internal set; }
        public ushort VersionNumber { get; internal set; }
        public string Manufacturer { get; internal set; }
        public string Product { get; internal set; }
        public string SerialNumber { get; internal set; }

        public ushort UsagePage { get; internal set; }
        public ushort Usage { get; internal set; }

        /// <summary>输入报告长度（含 1 字节 Report ID）。</summary>
        public int InputReportLength { get; internal set; }
        /// <summary>输出报告长度（含 1 字节 Report ID）。</summary>
        public int OutputReportLength { get; internal set; }
        /// <summary>特性报告长度（含 1 字节 Report ID）。</summary>
        public int FeatureReportLength { get; internal set; }

        public bool IsValid => !string.IsNullOrEmpty(Path);

        public string DisplayName =>
            string.IsNullOrEmpty(Product) ? $"{VendorId:X4}:{ProductId:X4}" : Product;

        public override string ToString() =>
            $"{DisplayName} [{VendorId:X4}:{ProductId:X4}] 输入 {InputReportLength}B 输出 {OutputReportLength}B";
    }
}
