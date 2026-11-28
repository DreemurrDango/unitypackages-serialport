using System;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    public class SerialConvertTests
    {
        [TestCase("A0 FF", new byte[] { 0xA0, 0xFF })]
        [TestCase("A0-FF", new byte[] { 0xA0, 0xFF })]
        [TestCase("a0:ff", new byte[] { 0xA0, 0xFF })]
        [TestCase("0xA0 0xFF", new byte[] { 0xA0, 0xFF })]
        [TestCase(" A0FF ", new byte[] { 0xA0, 0xFF })]
        public void HexToBytes_接受常见写法(string input, byte[] expected)
        {
            Assert.AreEqual(expected, SerialConvert.HexToBytes(input));
        }

        [Test]
        public void HexToBytes_奇数长度抛异常并给出位置()
        {
            var ex = Assert.Throws<FormatException>(() => SerialConvert.HexToBytes("A0F"));
            StringAssert.Contains("奇数", ex.Message);
        }

        [Test]
        public void HexToBytes_非法字符抛异常()
        {
            Assert.Throws<FormatException>(() => SerialConvert.HexToBytes("A0 ZZ"));
            Assert.IsFalse(SerialConvert.TryHexToBytes("A0 ZZ", out _, out _));
        }

        [Test]
        public void BytesToHex_空格分隔大写()
        {
            Assert.AreEqual("A0 FF 00", SerialConvert.BytesToHex(new byte[] { 0xA0, 0xFF, 0x00 }));
            Assert.AreEqual("A0FF00", SerialConvert.BytesToHexCompact(new byte[] { 0xA0, 0xFF, 0x00 }, 0, 3));
        }

        [Test]
        public void 文本编解码_按编码往返()
        {
            var bytes = SerialConvert.FromText("AB", PayloadEncoding.Ascii);
            Assert.AreEqual("AB", SerialConvert.ToText(bytes, 0, bytes.Length, PayloadEncoding.Ascii));

            var utf8 = SerialConvert.FromText("中文", PayloadEncoding.Utf8);
            Assert.AreEqual("中文", SerialConvert.ToText(utf8, 0, utf8.Length, PayloadEncoding.Utf8));
        }

        [Test]
        public void 设置校验_拦住非法参数()
        {
            var settings = new SerialPortSettings { portName = "", baudRate = 9600 };
            Assert.IsFalse(settings.Validate(out var error));
            StringAssert.Contains("端口", error);

            settings.portName = "COM1";
            settings.dataBits = 9;
            Assert.IsFalse(settings.Validate(out _));

            settings.dataBits = 8;
            Assert.IsTrue(settings.Validate(out _));
            StringAssert.Contains("COM1", settings.FormatDescription());
        }
    }
}
