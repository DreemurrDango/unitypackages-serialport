using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    public class ChecksumsTests
    {
        [Test]
        public void Crc16Modbus_标准向量()
        {
            var data = System.Text.Encoding.ASCII.GetBytes("123456789");
            Assert.AreEqual(0x4B37, Checksums.Compute(ChecksumKind.Crc16Modbus, data, 0, data.Length));
        }

        [Test]
        public void Xor8_与Sum8_基本正确()
        {
            var data = new byte[] { 0xFF, 0x02 };
            Assert.AreEqual(0xFD, Checksums.Compute(ChecksumKind.Xor8, data, 0, data.Length));
            Assert.AreEqual(0x01, Checksums.Compute(ChecksumKind.Sum8, data, 0, data.Length));

            var bulky = new byte[300];
            for (var i = 0; i < bulky.Length; i++) bulky[i] = 0xFF;
            Assert.AreEqual(300 * 255 & 0xFFFF, Checksums.Compute(ChecksumKind.Sum16, bulky, 0, bulky.Length));
        }

        [Test]
        public void Append_与Verify_自洽()
        {
            var payload = new byte[] { 0xA0, 0x01, 0x02 };
            foreach (var kind in new[] { ChecksumKind.Crc16Modbus, ChecksumKind.Xor8, ChecksumKind.Sum8, ChecksumKind.Sum16 })
            {
                var frame = Checksums.Append(payload, kind);
                Assert.AreEqual(payload.Length + Checksums.SizeOf(kind), frame.Length, kind.ToString());
                Assert.IsTrue(Checksums.Verify(kind, frame), kind + " 应通过校验");

                frame[0] ^= 0x01;
                Assert.IsFalse(Checksums.Verify(kind, frame), kind + " 篡改后应失败");
            }
        }

        [Test]
        public void 大端校验码可读回()
        {
            var payload = new byte[] { 0x01, 0x02 };
            var frame = Checksums.Append(payload, ChecksumKind.Crc16Modbus, littleEndian: false);
            Assert.IsTrue(Checksums.Verify(ChecksumKind.Crc16Modbus, frame, littleEndian: false));
            Assert.IsFalse(Checksums.Verify(ChecksumKind.Crc16Modbus, frame, littleEndian: true));
        }
    }
}
