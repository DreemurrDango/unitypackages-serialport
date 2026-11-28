using System.Threading;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    /// <summary>
    /// 真机回环测试：本机 COM7 与 COM8 是一对虚拟双工串口。
    /// 默认不跑（[Explicit]），端口不存在时自动跳过。
    /// 运行方式：Test Runner 里单独选中本测试执行，或命令行 -testFilter。
    /// </summary>
    public class LoopbackTests
    {
        private const string PortA = "COM7";
        private const string PortB = "COM8";

        [Test]
        [Explicit("需要 COM7/COM8 虚拟串口对，按需手动运行")]
        public void COM7与COM8_可以互发数据()
        {
            var names = SerialPortRegistry.GetPortNames();
            if (System.Array.IndexOf(names, PortA) < 0 || System.Array.IndexOf(names, PortB) < 0)
                Assert.Ignore($"本机没有 {PortA}/{PortB}，跳过回环测试");

            var config = new FrameConfig { mode = FrameMode.Raw };
            var linkA = new SerialLink(new SerialPortSettings { portName = PortA }, config, null, new DotNetSerialTransport(new SerialPortSettings { portName = PortA }));
            var linkB = new SerialLink(new SerialPortSettings { portName = PortB }, config, null, new DotNetSerialTransport(new SerialPortSettings { portName = PortB }));
            try
            {
                // 端口存在但被别的程序占用时跳过，而不是让自动化跑出失败。
                if (!linkA.TryOpen(out var errorA))
                    Assert.Ignore($"{PortA} 打不开（可能被其他程序占用）：{errorA}");
                if (!linkB.TryOpen(out var errorB))
                    Assert.Ignore($"{PortB} 打不开（可能被其他程序占用）：{errorB}");

                linkA.SendHex("A0 01 FF");

                var deadline = System.Environment.TickCount + 2000;
                while (System.Environment.TickCount < deadline && linkB.PendingFrames == 0) Thread.Sleep(10);

                Assert.Greater(linkB.PendingFrames, 0, "COM8 没有收到 COM7 的数据");
                Assert.AreEqual(3, linkB.Statistics.BytesReceived);
            }
            finally
            {
                linkA.Dispose();
                linkB.Dispose();
            }
        }
    }
}
