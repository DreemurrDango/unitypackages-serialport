using System.Threading;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    public class SerialLinkTests
    {
        private static SerialLink CreateRawLink(SimulatedTransport transport, out FrameConfig config)
        {
            config = new FrameConfig { mode = FrameMode.Raw };
            var settings = new SerialPortSettings { portName = "SIM", readTimeout = 20 };
            var link = new SerialLink(settings, config, null, transport);
            return link;
        }

        [Test]
        public void 模拟链路_收到注入的数据()
        {
            var transport = new SimulatedTransport();
            var link = CreateRawLink(transport, out _);
            try
            {
                Assert.IsTrue(link.TryOpen(out var error), error);

                transport.Inject("A0 01");
                Assert.IsTrue(WaitUntil(() => link.PendingFrames > 0, 1000), "读取线程没有把数据送进队列");

                var count = link.Drain();
                Assert.AreEqual(1, count);
                Assert.AreEqual(1, link.Statistics.FramesReceived, "一次读取产出一帧，统计应按帧计数");
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 帧队列溢出时丢弃最旧帧并计数()
        {
            var transport = new SimulatedTransport();
            var link = CreateRawLink(transport, out _);
            link.QueueCapacity = 4;
            try
            {
                Assert.IsTrue(link.TryOpen(out _));

                for (var i = 0; i < 12; i++)
                {
                    transport.Inject(new byte[] { (byte)i });
                    Thread.Sleep(15);
                }

                Assert.IsTrue(WaitUntil(() => link.PendingFrames >= 4, 1000));
                Assert.Greater(link.Statistics.DroppedFrames, 0);
                Assert.LessOrEqual(link.PendingFrames, 4);
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 发送会记入统计()
        {
            var transport = new SimulatedTransport();
            var link = CreateRawLink(transport, out _);
            try
            {
                Assert.IsTrue(link.TryOpen(out _));
                link.SendHex("01 02 03");

                Assert.AreEqual(3, transport.WrittenBytes.Length);
                Assert.AreEqual(3, link.Statistics.BytesSent);
                Assert.AreEqual(1, link.Statistics.FramesSent);
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 未打开时发送抛异常()
        {
            var transport = new SimulatedTransport();
            var link = CreateRawLink(transport, out _);
            try
            {
                Assert.Throws<System.InvalidOperationException>(() => link.SendHex("01"));
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 发送可自动附加校验码()
        {
            var transport = new SimulatedTransport();
            var link = CreateRawLink(transport, out _);
            try
            {
                Assert.IsTrue(link.TryOpen(out _));
                link.Send(new byte[] { 0x01, 0x02 }, ChecksumKind.Crc16Modbus);

                var written = transport.WrittenBytes;
                Assert.AreEqual(4, written.Length);
                Assert.IsTrue(Checksums.Verify(ChecksumKind.Crc16Modbus, written));
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 包头模式_端到端拼出整帧()
        {
            var transport = new SimulatedTransport();
            var config = new FrameConfig
            {
                mode = FrameMode.HeaderLength,
                header = new byte[] { 0xAA, 0x55 },
                lengthFieldOffset = 2,
                lengthFieldSize = 1
            };
            var link = new SerialLink(new SerialPortSettings { portName = "SIM" }, config, null, transport);
            try
            {
                Assert.IsTrue(link.TryOpen(out _));

                // 故意拆成两段注入，验证跨读取拼接
                transport.Inject("00 AA 55 02 10");
                Thread.Sleep(60);
                transport.Inject("20");

                Assert.IsTrue(WaitUntil(() => link.PendingFrames > 0, 1000));
                link.Drain();

                Assert.AreEqual(1, link.Statistics.FramesReceived);
            }
            finally
            {
                link.Dispose();
            }
        }

        [Test]
        public void 电池图样的配置非法时打开失败()
        {
            var transport = new SimulatedTransport();
            var config = new FrameConfig { mode = FrameMode.Delimiter, delimiter = new byte[0] };
            var link = new SerialLink(new SerialPortSettings { portName = "SIM" }, config, null, transport);
            try
            {
                Assert.IsFalse(link.TryOpen(out var error));
                Assert.IsNotNull(error);
            }
            finally
            {
                link.Dispose();
            }
        }

        private static bool WaitUntil(System.Func<bool> condition, int timeoutMs)
        {
            var deadline = System.Environment.TickCount + timeoutMs;
            while (System.Environment.TickCount < deadline)
            {
                if (condition()) return true;
                Thread.Sleep(10);
            }
            return condition();
        }
    }
}
