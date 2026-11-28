using System.Collections.Generic;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    public class FrameFramerTests
    {
        private static FrameConfig DelimiterConfig(byte[] delimiter, bool include = false) =>
            new FrameConfig { mode = FrameMode.Delimiter, delimiter = delimiter, includeDelimiter = include };

        private static FrameConfig FixedConfig(int length) =>
            new FrameConfig { mode = FrameMode.FixedLength, fixedLength = length };

        private static FrameConfig HeaderConfig(byte[] header = null, int lengthOffset = 2, int payload = 2) =>
            new FrameConfig
            {
                mode = FrameMode.HeaderLength,
                header = header ?? new byte[] { 0xAA, 0x55 },
                lengthFieldOffset = lengthOffset,
                lengthFieldSize = 1
            };

        [Test]
        public void Raw_每段读取就是一帧()
        {
            var framer = new FrameFramer(new FrameConfig { mode = FrameMode.Raw });
            var output = new List<SerialFrame>();

            framer.Feed(new byte[] { 0xA0 }, 0, 1, 0, output);
            framer.Feed(new byte[] { 0xFF, 0x01 }, 0, 2, 0, output);

            Assert.AreEqual(2, output.Count);
            Assert.AreEqual("A0", output[0].ToHex());
            Assert.AreEqual("FF 01", output[1].ToHex());
        }

        [Test]
        public void Delimiter_半包跨读取拼接()
        {
            var framer = new FrameFramer(DelimiterConfig(new byte[] { 0x0D, 0x0A }));
            var output = new List<SerialFrame>();

            framer.Feed(new byte[] { 0x41, 0x42, 0x0D }, 0, 3, 0, output);
            Assert.AreEqual(0, output.Count, "分隔符还没到齐时不应出帧");

            framer.Feed(new byte[] { 0x0A, 0x43, 0x0D, 0x0A }, 0, 4, 0, output);

            Assert.AreEqual(2, output.Count);
            Assert.AreEqual("41 42", output[0].ToHex());
            Assert.AreEqual("43", output[1].ToHex());
        }

        [Test]
        public void Delimiter_可保留分隔符()
        {
            var framer = new FrameFramer(DelimiterConfig(new byte[] { 0x3B }, include: true));
            var output = new List<SerialFrame>();
            framer.Feed(new byte[] { 0x41, 0x3B }, 0, 2, 0, output);
            Assert.AreEqual("41 3B", output[0].ToHex());
        }

        [Test]
        public void FixedLength_粘包与半包()
        {
            var framer = new FrameFramer(FixedConfig(3));
            var output = new List<SerialFrame>();

            framer.Feed(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, 0, 7, 0, output);
            Assert.AreEqual(2, output.Count);
            Assert.AreEqual(1, framer.PendingBytes);

            framer.Feed(new byte[] { 8, 9 }, 0, 2, 0, output);
            Assert.AreEqual(3, output.Count);
            Assert.AreEqual("07 08 09", output[2].ToHex());
        }

        [Test]
        public void HeaderLength_按长度字段取整帧()
        {
            var framer = new FrameFramer(HeaderConfig());
            var output = new List<SerialFrame>();

            // AA 55 | len=2 | payload 01 02  → 共 5 字节
            framer.Feed(new byte[] { 0xAA, 0x55, 0x02, 0x01 }, 0, 4, 0, output);
            Assert.AreEqual(0, output.Count);

            framer.Feed(new byte[] { 0x02, 0xAA, 0x55, 0x02, 0x03, 0x04 }, 0, 6, 0, output);

            Assert.AreEqual(2, output.Count);
            Assert.AreEqual("AA 55 02 01 02", output[0].ToHex());
            Assert.AreEqual("AA 55 02 03 04", output[1].ToHex());
        }

        [Test]
        public void HeaderLength_丢弃包头前的噪声并可重同步()
        {
            var framer = new FrameFramer(HeaderConfig());
            var output = new List<SerialFrame>();

            framer.Feed(new byte[] { 0x00, 0x11, 0x22, 0xAA, 0x55, 0x01, 0x7F }, 0, 7, 0, output);

            Assert.AreEqual(1, output.Count);
            Assert.AreEqual("AA 55 01 7F", output[0].ToHex());
            Assert.GreaterOrEqual(framer.DiscardedBytes, 3);
        }

        [Test]
        public void HeaderLength_长度字段不可信时逐字节重同步()
        {
            var config = HeaderConfig();
            config.maxFrameLength = 16;
            var framer = new FrameFramer(config);
            var output = new List<SerialFrame>();

            // 第一个包头后的长度是 200，超过上限 → 丢 1 字节继续找
            framer.Feed(new byte[] { 0xAA, 0x55, 0xC8, 0xAA, 0x55, 0x01, 0x09 }, 0, 7, 0, output);

            Assert.AreEqual(1, output.Count);
            Assert.AreEqual("AA 55 01 09", output[0].ToHex());
        }

        [Test]
        public void HeaderLength_长度含包头时可配置()
        {
            var config = HeaderConfig();
            config.lengthIncludesHeader = true;
            var framer = new FrameFramer(config);
            var output = new List<SerialFrame>();

            // 长度字段值 5 表示整帧 5 字节
            framer.Feed(new byte[] { 0xAA, 0x55, 0x05, 0x01, 0x02 }, 0, 5, 0, output);
            Assert.AreEqual(1, output.Count);
            Assert.AreEqual(5, output[0].Length);
        }

        [Test]
        public void 校验失败时默认丢弃()
        {
            var config = HeaderConfig();
            config.checksum = ChecksumKind.Crc16Modbus;
            var framer = new FrameFramer(config);

            var payload = new byte[] { 0xAA, 0x55, 0x02, 0x01, 0x02 };
            var good = Checksums.Append(payload, ChecksumKind.Crc16Modbus);
            var bad = (byte[])good.Clone();
            bad[3] ^= 0xFF;

            var output = new List<SerialFrame>();
            framer.Feed(good, 0, good.Length, 0, output);
            Assert.AreEqual(1, output.Count, "正确校验的帧应通过");

            var countBefore = framer.ChecksumFailures;
            framer.Feed(bad, 0, bad.Length, 0, output);
            Assert.AreEqual(countBefore + 1, framer.ChecksumFailures);
        }

        [Test]
        public void 超长待拼接缓冲会整体丢弃()
        {
            var config = DelimiterConfig(new byte[] { 0x0D, 0x0A });
            config.maxPendingBytes = 64;
            config.maxFrameLength = 32;
            var framer = new FrameFramer(config);
            var output = new List<SerialFrame>();

            var noise = new byte[200];
            framer.Feed(noise, 0, noise.Length, 0, output);

            Assert.AreEqual(0, output.Count);
            Assert.AreEqual(0, framer.PendingBytes);
            Assert.AreEqual(200, framer.DiscardedBytes);
        }

        [Test]
        public void 配置校验能拦住非法值()
        {
            var config = new FrameConfig { mode = FrameMode.HeaderLength, header = new byte[0] };
            Assert.IsFalse(config.Validate(out var error));
            Assert.IsNotNull(error);

            var ok = new FrameConfig { mode = FrameMode.Delimiter };
            Assert.IsTrue(ok.Validate(out _));
        }
    }
}
