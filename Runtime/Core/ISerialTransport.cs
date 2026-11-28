using System;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 串口传输层抽象。上层（拆包、设备门面）只依赖这个接口，
    /// 因此单元测试可以完全脱离硬件运行。
    /// </summary>
    public interface ISerialTransport : IDisposable
    {
        bool IsOpen { get; }

        /// <summary>用于日志与调试的简短描述（端口名或 "SIM"）。</summary>
        string Description { get; }

        void Open();
        void Close();

        /// <summary>
        /// 阻塞读取，最多等待连接配置里的读取超时。
        /// 返回实际读到的字节数，超时返回 0（不抛异常）。
        /// </summary>
        int Read(byte[] buffer, int offset, int count);

        void Write(byte[] buffer, int offset, int count);

        int BytesToRead { get; }

        void DiscardBuffers();
    }
}
