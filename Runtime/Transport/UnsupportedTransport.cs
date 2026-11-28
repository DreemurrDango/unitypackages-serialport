#if !UNITY_STANDALONE && !UNITY_EDITOR

using System;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 不支持串口的平台（WebGL/Android/iOS 等）上的占位实现。
    /// 保留类型是为了让上层代码在所有平台都能编译，调用时给出可读的报错。
    /// </summary>
    public sealed class UnsupportedTransport : ISerialTransport
    {
        private readonly string _reason;

        public UnsupportedTransport(string reason = null)
        {
            _reason = reason ?? "当前平台不支持 System.IO.Ports 串口通信（仅 Windows/macOS/Linux 独立程序与编辑器可用）";
        }

        public bool IsOpen => false;
        public string Description => "UNSUPPORTED";
        public int BytesToRead => 0;

        public void Open() => throw new NotSupportedException(_reason);
        public void Close() { }
        public int Read(byte[] buffer, int offset, int count) => 0;
        public void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(_reason);
        public void DiscardBuffers() { }
        public void Dispose() { }
    }
}

#endif
