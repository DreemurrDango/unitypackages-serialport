using System.Collections.Generic;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    /// <summary>
    /// 「推荐用例」必须真的能被拆包器接受——这条不变量比任何单个用例都重要。
    /// 之前固定总长模式下工厂按长度字段造帧、拆包器却按固定总长截帧，于是「正确帧」被判校验失败。
    /// </summary>
    public class SerialFrameFactoryTests
    {
        private static SerialEventTable Table(int start = 3, int codeLength = 1)
        {
            var table = new SerialEventTable { startIndex = start, codeLength = codeLength };
            table.rules.Add(new SerialEventRule("按钮 A0", "A0"));
            table.rules.Add(new SerialEventRule("按钮 A1", "A1"));
            return table;
        }

        private static FrameConfig Hex()
        {
            return new FrameConfig
            {
                mode = FrameMode.HeaderLength,
                header = new byte[] { 0xAA, 0x55 },
                lengthFieldOffset = 2,
                lengthFieldSize = 1,
                lengthFieldLittleEndian = true,
                lengthIncludesHeader = false,
                checksum = ChecksumKind.Crc16Modbus,
                checksumLittleEndian = true
            };
        }

        /// <summary>把用例喂进拆包器，返回 (整帧数, 校验失败数, 残留字节数)。</summary>
        private static void Feed(FrameConfig config, byte[] data, out int frames, out long failures, out int pending)
        {
            var framer = new FrameFramer(config);
            var output = new List<SerialFrame>();
            framer.Feed(data, 0, data.Length, 0, output);
            frames = output.Count;
            failures = framer.ChecksumFailures;
            pending = framer.PendingBytes;
        }

        [Test]
        public void 固定总长时造的帧长度与拆包器一致()
        {
            var config = Hex();
            config.fixedTotalLength = 8;

            var sample = SerialFrameFactory.Generate(config, Table(), FrameSampleKind.Event, 12345);

            Assert.AreEqual(8, sample.Data.Length, "固定总长模式下整帧就是固定总长，不能再按长度字段推算");

            Feed(config, sample.Data, out var frames, out var failures, out var pending);
            Assert.AreEqual(1, frames, "工厂造的帧必须能被拆包器成帧");
            Assert.AreEqual(0L, failures, "工厂造的帧校验码必须是对的");
            Assert.AreEqual(0, pending);
        }

        [Test]
        public void 固定总长比校验码还短时配置不合法()
        {
            var config = Hex();
            config.fixedTotalLength = 2;
            Assert.IsFalse(config.Validate(out var error), "整帧装不下包头+校验码时应当拒绝");
            Assert.IsNotNull(error);
        }

        [Test]
        public void 各种拆包模式下的推荐用例都能被拆包器接受()
        {
            var configs = new List<FrameConfig>();

            var lengthField = Hex();
            lengthField.fixedTotalLength = 0;
            lengthField.idleFlushMs = 0;
            configs.Add(lengthField);

            var fixedTotal = Hex();
            fixedTotal.fixedTotalLength = 8;
            fixedTotal.idleFlushMs = 0;
            configs.Add(fixedTotal);

            configs.Add(new FrameConfig { mode = FrameMode.FixedLength, fixedLength = 6, checksum = ChecksumKind.Xor8 });
            configs.Add(new FrameConfig { mode = FrameMode.Raw, checksum = ChecksumKind.None });
            configs.Add(new FrameConfig { mode = FrameMode.Delimiter, delimiter = new byte[] { 0x0D, 0x0A } });

            foreach (var config in configs)
            {
                Assert.IsTrue(config.Validate(out var configError), config.mode + " 配置本身要合法：" + configError);

                foreach (var kind in SerialFrameFactory.AvailableKinds(config, Table()))
                {
                    if (kind == FrameSampleKind.ChecksumFailure || kind == FrameSampleKind.InvalidFrame) continue;

                    var sample = SerialFrameFactory.Generate(config, Table(), kind, 4242);
                    Assert.IsFalse(sample.IsEmpty, config.mode + " / " + kind + " 不该造出空数据");

                    Feed(config, sample.Data, out var frames, out var failures, out _);
                    Assert.AreEqual(0L, failures, config.mode + " / " + kind + " 不该校验失败：" + sample.Hex);
                    if (kind == FrameSampleKind.Event || kind == FrameSampleKind.NoEvent)
                    {
                        Assert.AreEqual(1, frames, config.mode + " / " + kind + " 应当正好拆出一帧：" + sample.Hex);
                    }
                }
            }
        }

        [Test]
        public void 校验失败用例确实会被拆包器判成校验失败()
        {
            var config = Hex();
            config.fixedTotalLength = 8;

            var sample = SerialFrameFactory.Generate(config, Table(), FrameSampleKind.ChecksumFailure, 777);
            Feed(config, sample.Data, out _, out var failures, out _);
            Assert.AreEqual(1L, failures, "「校验失败被丢弃」这条用例必须真的校验失败：" + sample.Hex);
        }

        [Test]
        public void 不合拆包规则的用例拆不出帧()
        {
            var config = Hex();
            config.fixedTotalLength = 8;

            var sample = SerialFrameFactory.Generate(config, Table(), FrameSampleKind.InvalidFrame, 888);
            Assert.AreEqual(0, CountHeader(sample.Data, new byte[] { 0xAA, 0x55 }),
                "造出来的无效数据里不该出现包头：" + sample.Hex);

            Feed(config, sample.Data, out var frames, out _, out _);
            Assert.AreEqual(0, frames);
        }

        private static int CountHeader(byte[] data, byte[] header)
        {
            var count = 0;
            for (var i = 0; i + header.Length <= data.Length; i++)
            {
                var hit = true;
                for (var j = 0; j < header.Length; j++)
                {
                    if (data[i + j] == header[j]) continue;
                    hit = false;
                    break;
                }
                if (hit) count++;
            }
            return count;
        }
    }
}
