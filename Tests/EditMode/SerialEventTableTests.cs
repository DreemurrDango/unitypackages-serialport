using System.Collections.Generic;
using NUnit.Framework;
using DreemurrStudio.SerialPortSystem;
using DreemurrStudio.SerialPortSystem.Core;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    /// <summary>
    /// 事件表：从帧里取「开始位 + 定长」的一小段，和事件码逐字节比对。
    /// 这是整个模块唯一的业务分发机制，测试要覆盖开始位正负、越界、长度不匹配。
    /// </summary>
    public class SerialEventTableTests
    {
        private static SerialEventTable Table(int startIndex, int codeLength, params (string name, string code)[] rules)
        {
            var table = new SerialEventTable { startIndex = startIndex, codeLength = codeLength };
            foreach (var rule in rules) table.rules.Add(new SerialEventRule(rule.name, rule.code));
            return table;
        }

        [Test]
        public void 开始位为0_短事件码命中()
        {
            var table = Table(0, 1, ("ButtonA", "A0"), ("ButtonB", "A1"));

            Assert.IsTrue(table.TryMatch(new byte[] { 0xA0 }, 0, 1, out var hit));
            Assert.AreEqual("ButtonA", hit.name);

            Assert.IsTrue(table.TryMatch(new byte[] { 0xA1, 0x00, 0x00 }, 0, 3, out hit));
            Assert.AreEqual("ButtonB", hit.name, "多出来的字节不该影响事件码比对");
        }

        [Test]
        public void 未命中返回false()
        {
            var table = Table(0, 1, ("ButtonA", "A0"));
            Assert.IsFalse(table.TryMatch(new byte[] { 0xFF }, 0, 1, out var hit));
            Assert.IsNull(hit);
        }

        [Test]
        public void 开始位指向帧中间()
        {
            // 01 02 00 03 AA FF：第 4 个字节 03 才是业务标记
            var table = Table(3, 1, ("Up", "01"), ("Down", "02"), ("Left", "03"), ("Right", "04"));
            var frame = new byte[] { 0x01, 0x02, 0x00, 0x03, 0xAA, 0xFF };

            Assert.IsTrue(table.TryMatch(frame, 0, frame.Length, out var hit));
            Assert.AreEqual("Left", hit.name);
        }

        [Test]
        public void 开始位为负数时从帧尾数()
        {
            var frame = new byte[] { 0x01, 0x02, 0xAA, 0xFF };

            // -1 是最后一个字节
            var last = Table(-1, 1, ("End", "FF"));
            Assert.IsTrue(last.TryMatch(frame, 0, frame.Length, out var hit));
            Assert.AreEqual("End", hit.name);
            Assert.AreEqual(3, last.ResolveStart(frame.Length));

            // -2 是倒数第二个字节
            var secondLast = Table(-2, 1, ("SecondLast", "AA"));
            Assert.IsTrue(secondLast.TryMatch(frame, 0, frame.Length, out hit));
            Assert.AreEqual("SecondLast", hit.name);
            Assert.AreEqual(2, secondLast.ResolveStart(frame.Length));
        }

        [Test]
        public void 开始位越界不命中()
        {
            var table = Table(8, 1, ("Any", "A0"));
            Assert.IsFalse(table.TryMatch(new byte[] { 0xA0 }, 0, 1, out _), "开始位超出帧长时不该抛异常");
            Assert.AreEqual(-1, table.ResolveStart(1));
        }

        [Test]
        public void 帧短于事件码长度不命中()
        {
            var table = Table(0, 2, ("Pair", "A0 B1"));
            Assert.IsFalse(table.TryMatch(new byte[] { 0xA0 }, 0, 1, out _));
            Assert.IsTrue(table.TryMatch(new byte[] { 0xA0, 0xB1 }, 0, 2, out _));
        }

        [Test]
        public void 非零offset的整帧片段也能用()
        {
            var table = Table(0, 1, ("B", "B1"));
            var buffer = new byte[] { 0xFF, 0xFF, 0xB1, 0x00 };
            Assert.IsTrue(table.TryMatch(buffer, 2, 2, out _), "开始位是相对片段首字节算的，不是相对整个缓冲区");
        }

        [Test]
        public void 取窗口返回副本()
        {
            var table = Table(1, 2);
            var frame = new byte[] { 0x00, 0xAA, 0x55, 0x00 };
            Assert.IsTrue(table.TryGetWindow(frame, 0, frame.Length, out var window));
            CollectionAssert.AreEqual(new byte[] { 0xAA, 0x55 }, window);
        }

        [Test]
        public void 校验_事件码长度必须与表一致()
        {
            var ok = Table(0, 2, ("Pair", "A0 B1"));
            Assert.IsTrue(ok.Validate(out var okError), okError);

            var wrongLength = Table(0, 2, ("Single", "A0"));
            Assert.IsFalse(wrongLength.Validate(out var lengthError));
            StringAssert.Contains("2", lengthError);

            var badHex = Table(0, 1, ("Bad", "ZZ"));
            Assert.IsFalse(badHex.Validate(out var hexError));
            StringAssert.Contains("Bad", hexError, "错误信息里要带上出问题的事件名");

            var noName = Table(0, 1, ("", "A0"));
            Assert.IsFalse(noName.Validate(out _));

            var zeroLength = Table(0, 0);
            Assert.IsFalse(zeroLength.Validate(out _));
        }

        [Test]
        public void 事件码解析与规范化()
        {
            var rule = new SerialEventRule("CardOk", "a0 01");
            Assert.IsTrue(rule.TryGetCode(out var bytes, out _));
            CollectionAssert.AreEqual(new byte[] { 0xA0, 0x01 }, bytes);
            Assert.AreEqual("A0 01", rule.NormalizedCode);

            Assert.IsTrue(SerialEventRule.TryGetCodeStatic("0xAA", out var staticBytes, out _));
            CollectionAssert.AreEqual(new byte[] { 0xAA }, staticBytes);
            Assert.IsFalse(SerialEventRule.TryGetCodeStatic("A", out _, out var error));
            StringAssert.Contains("奇数", error);
        }

        [Test]
        public void 克隆后改名字不影响原表()
        {
            var table = Table(0, 1, ("A", "A0"));
            var clone = table.Clone();
            clone.rules[0].name = "B";
            Assert.AreEqual("A", table.rules[0].name);
        }

        [Test]
        public void 空表不命中也不抛异常()
        {
            var table = Table(0, 1);
            Assert.IsFalse(table.TryMatch(new byte[] { 0xA0 }, 0, 1, out _));
            Assert.IsTrue(table.Validate(out _), "空事件表是合法配置：用户可能只想拿整帧数据");
        }
    }
}
