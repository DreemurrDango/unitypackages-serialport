using System.Collections.Generic;
using DreemurrStudio.SerialPortSystem.Core;
using NUnit.Framework;
using UnityEngine;

namespace DreemurrStudio.SerialPortSystem.Tests
{
    /// <summary>
    /// 事件规则匹配与取值的单元测试：覆盖帧前缀、逐字节掩码、任意帧三种匹配方式，
    /// 以及单字节/2 字节/文本三种取值与「原值 → 标签」的价值重映射。
    /// </summary>
    public class SerialEventMatcherTests
    {
        private static SerialEventRule Rule(EventMatchMode mode, string key)
        {
            return new SerialEventRule
            {
                name = "测试",
                matchMode = mode,
                key = key,
                keyIsText = false,
                valueMode = EventValueMode.None
            };
        }

        [Test]
        public void 前缀匹配_命中与不命中()
        {
            var rule = Rule(EventMatchMode.Prefix, "A0");
            var data = new byte[] { 0xA0, 0x01, 0x02 };

            Assert.IsTrue(SerialEventMatcher.Matches(rule, data, 0, data.Length));
            Assert.IsFalse(SerialEventMatcher.Matches(rule, new byte[] { 0xA1, 0x01 }, 0, 2));
            Assert.IsFalse(SerialEventMatcher.Matches(rule, new byte[] { 0xA0 }, 0, 0), "长度为 0 不该命中");
        }

        [Test]
        public void 前缀匹配_支持多字节前缀()
        {
            var rule = Rule(EventMatchMode.Prefix, "01 02");
            var ok = new byte[] { 0x01, 0x02, 0x00, 0x03 };
            var no = new byte[] { 0x01, 0x03, 0x00, 0x03 };

            Assert.IsTrue(SerialEventMatcher.Matches(rule, ok, 0, ok.Length));
            Assert.IsFalse(SerialEventMatcher.Matches(rule, no, 0, no.Length));
        }

        [Test]
        public void 前缀匹配_文本模式忽略大小写()
        {
            var rule = Rule(EventMatchMode.Prefix, "hello");
            rule.keyIsText = true;
            rule.ignoreCase = true;
            var data = System.Text.Encoding.UTF8.GetBytes("HeLLo world");

            Assert.IsTrue(SerialEventMatcher.Matches(rule, data, 0, data.Length));

            rule.ignoreCase = false;
            Assert.IsFalse(SerialEventMatcher.Matches(rule, data, 0, data.Length));
        }

        [Test]
        public void 掩码匹配_只比较掩码覆盖的位()
        {
            var rule = Rule(EventMatchMode.ByteMask, string.Empty);
            rule.maskPattern = "F0";
            rule.maskValue = "A0";

            var ok = new byte[] { 0xA5 };
            var no = new byte[] { 0xB5 };
            Assert.IsTrue(SerialEventMatcher.Matches(rule, ok, 0, 1));
            Assert.IsFalse(SerialEventMatcher.Matches(rule, no, 0, 1));
        }

        [Test]
        public void 任意帧_永远命中()
        {
            var rule = Rule(EventMatchMode.Always, string.Empty);
            var data = new byte[] { 0x11, 0x22 };

            Assert.IsTrue(SerialEventMatcher.Matches(rule, data, 0, data.Length));
            Assert.IsTrue(SerialEventMatcher.Matches(rule, new byte[0], 0, 0));
        }

        [Test]
        public void 单字节取值_按偏移读取()
        {
            var rule = Rule(EventMatchMode.Prefix, "01 02");
            rule.valueMode = EventValueMode.Byte;
            rule.valueOffset = 3;
            var data = new byte[] { 0x01, 0x02, 0x00, 0x03 };

            Assert.IsTrue(SerialEventMatcher.TryMatch(rule, data, 0, data.Length, out var match));
            Assert.AreEqual(3L, match.Value);
            Assert.AreEqual("3", match.DescribeValue());
        }

        [Test]
        public void 单字节取值_越界时不命中()
        {
            var rule = Rule(EventMatchMode.Prefix, "01");
            rule.valueMode = EventValueMode.Byte;
            rule.valueOffset = 8;
            var data = new byte[] { 0x01, 0x00 };

            Assert.IsFalse(SerialEventMatcher.TryMatch(rule, data, 0, data.Length, out _),
                "取值偏移超出帧长时应视为不命中，而不是抛异常");
        }

        [Test]
        public void 双字节取值_支持两种字节序()
        {
            var data = new byte[] { 0x01, 0x02, 0x34, 0x12 };

            var little = Rule(EventMatchMode.Prefix, "01");
            little.valueMode = EventValueMode.UInt16;
            little.valueOffset = 2;
            little.valueLittleEndian = true;
            Assert.IsTrue(SerialEventMatcher.TryMatch(little, data, 0, data.Length, out var l));
            Assert.AreEqual(0x1234L, l.Value);

            little.valueLittleEndian = false;
            Assert.IsTrue(SerialEventMatcher.TryMatch(little, data, 0, data.Length, out var b));
            Assert.AreEqual(0x3412L, b.Value);
        }

        [Test]
        public void 文本取值_截到零字节为止()
        {
            var rule = Rule(EventMatchMode.Prefix, "A0");
            rule.valueMode = EventValueMode.Text;
            rule.valueOffset = 1;
            rule.valueLength = 8;
            var data = new byte[] { 0xA0, (byte)'O', (byte)'K', 0x00, (byte)'X' };

            Assert.IsTrue(SerialEventMatcher.TryMatch(rule, data, 0, data.Length, out var match));
            Assert.AreEqual("OK", match.Text);
            Assert.AreEqual("OK", match.DescribeValue());
        }

        [Test]
        public void 取值映射_把原值翻译成标签并覆盖事件名()
        {
            var rule = Rule(EventMatchMode.Prefix, "01 02");
            rule.valueMode = EventValueMode.Byte;
            rule.valueOffset = 3;
            rule.valueMaps = new List<SerialEventValueMap>
            {
                new SerialEventValueMap(1, "上"),
                new SerialEventValueMap(3, "左") { name = "左移" }
            };

            var data = new byte[] { 0x01, 0x02, 0x00, 0x03 };
            Assert.IsTrue(SerialEventMatcher.TryMatch(rule, data, 0, data.Length, out var match));
            Assert.AreEqual("左", match.Label, "映射命中时应有标签");
            Assert.AreEqual("左移", match.Name, "映射项填了事件名时覆盖规则名");

            data[3] = 0x01;
            Assert.IsTrue(SerialEventMatcher.TryMatch(rule, data, 0, data.Length, out var up));
            Assert.AreEqual("上", up.Label);
            Assert.AreEqual("测试", up.Name, "没有覆盖事件名时沿用规则名");
        }

        [Test]
        public void 解析十六进制_非法输入返回空()
        {
            Assert.IsNotNull(SerialEventMatcher.ParseHex("A0 01"));
            Assert.IsNull(SerialEventMatcher.ParseHex("ZZ"));
            Assert.IsNull(SerialEventMatcher.ParseHex("A"));
        }
    }
}
