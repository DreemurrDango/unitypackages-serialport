#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DreemurrStudio.SerialPortSystem.UsbHid
{
    /// <summary>枚举本机 HID 设备。所有方法都是同步的，建议不要在逐帧路径调用。</summary>
    public static class HidManager
    {
        /// <summary>枚举全部 HID 设备。</summary>
        public static List<HidDeviceInfo> Enumerate()
        {
            var result = new List<HidDeviceInfo>();
            HidNative.HidD_GetHidGuid(out var hidGuid);

            var deviceInfoSet = HidNative.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
                HidNative.DIGCF_PRESENT | HidNative.DIGCF_DEVICEINTERFACE);
            if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1)) return result;

            try
            {
                var interfaceData = new HidNative.SP_DEVICE_INTERFACE_DATA();
                interfaceData.cbSize = Marshal.SizeOf(interfaceData);

                for (var index = 0; ; index++)
                {
                    if (!HidNative.SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData))
                        break;

                    var detail = new HidNative.SP_DEVICE_INTERFACE_DETAIL_DATA();
                    detail.cbSize = IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize;

                    if (!HidNative.SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, ref detail,
                        Marshal.SizeOf(detail), out _, IntPtr.Zero))
                        continue;

                    var info = Describe(detail.DevicePath);
                    if (info != null) result.Add(info);
                }
            }
            catch (Exception)
            {
                // 枚举失败时返回已收集到的部分，不抛给调用方。
            }
            finally
            {
                HidNative.SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }

            return result;
        }

        /// <summary>按 VID/PID 过滤枚举。</summary>
        public static List<HidDeviceInfo> Enumerate(ushort vendorId, ushort productId)
        {
            var all = Enumerate();
            var filtered = new List<HidDeviceInfo>();
            foreach (var device in all)
            {
                if (device.VendorId == vendorId && device.ProductId == productId) filtered.Add(device);
            }
            return filtered;
        }

        /// <summary>枚举并用描述串做模糊匹配（不区分大小写）。</summary>
        public static List<HidDeviceInfo> Enumerate(string keyword)
        {
            var all = Enumerate();
            if (string.IsNullOrWhiteSpace(keyword)) return all;

            var filtered = new List<HidDeviceInfo>();
            foreach (var device in all)
            {
                if (device.DisplayName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (device.Manufacturer ?? string.Empty).IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (device.SerialNumber ?? string.Empty).IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    filtered.Add(device);
                }
            }
            return filtered;
        }

        private static HidDeviceInfo Describe(string path)
        {
            var handle = HidNative.CreateFile(path, 0,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
                IntPtr.Zero, HidNative.OPEN_EXISTING, 0, IntPtr.Zero);

            if (HidNative.IsInvalidHandle(handle)) return null;

            try
            {
                var attributes = new HidNative.HIDD_ATTRIBUTES();
                attributes.Size = Marshal.SizeOf(attributes);
                if (!HidNative.HidD_GetAttributes(handle, ref attributes)) return null;

                var info = new HidDeviceInfo
                {
                    Path = path,
                    VendorId = attributes.VendorID,
                    ProductId = attributes.ProductID,
                    VersionNumber = attributes.VersionNumber
                };

                if (HidNative.HidD_GetPreparsedData(handle, out var preparsed))
                {
                    try
                    {
                        var caps = new HidNative.HIDP_CAPS();
                        if (HidNative.HidP_GetCaps(preparsed, ref caps) == HidNative.HIDP_STATUS_SUCCESS)
                        {
                            info.Usage = caps.Usage;
                            info.UsagePage = caps.UsagePage;
                            info.InputReportLength = caps.InputReportByteLength;
                            info.OutputReportLength = caps.OutputReportByteLength;
                            info.FeatureReportLength = caps.FeatureReportByteLength;
                        }
                    }
                    finally
                    {
                        HidNative.HidD_FreePreparsedData(preparsed);
                    }
                }

                info.Manufacturer = ReadString(handle, 1);
                info.Product = ReadString(handle, 2);
                info.SerialNumber = ReadString(handle, 3);
                return info;
            }
            finally
            {
                HidNative.CloseHandle(handle);
            }
        }

        private static string ReadString(IntPtr handle, int which)
        {
            var buffer = new byte[256];
            bool ok;
            switch (which)
            {
                case 1: ok = HidNative.HidD_GetManufacturerString(handle, buffer, buffer.Length); break;
                case 2: ok = HidNative.HidD_GetProductString(handle, buffer, buffer.Length); break;
                default: ok = HidNative.HidD_GetSerialNumberString(handle, buffer, buffer.Length); break;
            }
            return ok ? HidNative.Utf16String(buffer, buffer.Length) : string.Empty;
        }
    }
}

#endif
