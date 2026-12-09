using System;
using System.Collections.Generic;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>模拟数据的期望效果。</summary>
    public enum FrameSampleKind
    {
        /// <summary>能成帧，且事件表命中。</summary>
        Event = 0,
        /// <summary>能成帧，但事件表不命中（下游只拿到整帧）。</summary>
        NoEvent = 1,
        /// <summary>能成帧，但校验码不对，被丢弃。</summary>
        ChecksumFailure = 2,
        /// <summary>不合拆包规则：找不到包头 / 没有分隔符，成不了帧。</summary>
        InvalidFrame = 3
    }

    /// <summary>一条模拟接收数据及其期望效果。</summary>
    public readonly struct FrameSample
    {
        public readonly byte[] Data;
        public readonly FrameSampleKind Kind;
        public readonly string Note;

        public FrameSample(byte[] data, FrameSampleKind kind, string note)
        {
            Data = data;
            Kind = kind;
            Note = note;
        }

        public bool IsEmpty => Data == null || Data.Length == 0;

        public string Hex => IsEmpty ? string.Empty : SerialConvert.BytesToHex(Data, 0, Data.Length);
    }

    /// <summary>推荐用例的三个位置，顺序固定，界面不再随配置变化换位。</summary>
    public enum FrameSampleRole
    {
        /// <summary>会成帧、且事件表命中。</summary>
        Event = 0,
        /// <summary>会成帧、但事件表不命中，只当数据帧交给上层。</summary>
        NoEvent = 1,
        /// <summary>会被拆包器丢掉：校验失败，或压根不成帧。</summary>
        Discarded = 2
    }

    /// <summary>
    /// 一条推荐用例。造不出对应效果时 <see cref="Sample"/> 为空、<see cref="Reason"/> 说明为什么造不出来，
    /// 界面直接把原因摆出来，比给一个空行或一条错位的数据有用。
    /// </summary>
    public readonly struct FrameSampleSlot
    {
        public readonly FrameSampleRole Role;
        public readonly FrameSample Sample;
        public readonly string Reason;

        public FrameSampleSlot(FrameSampleRole role, FrameSample sample, string reason)
        {
            Role = role;
            Sample = sample;
            Reason = reason;
        }

        public bool IsAvailable => !Sample.IsEmpty;

        /// <summary>位置标题，三个位置固定不变。</summary>
        public string Title
        {
            get
            {
                switch (Role)
                {
                    case FrameSampleRole.Event: return "会触发事件";
                    case FrameSampleRole.NoEvent: return "只接收，不触发事件";
                    default: return "会被丢弃";
                }
            }
        }

        /// <summary>效果后缀：「会被丢弃」这个位置要说明是被哪种规则丢的。</summary>
        public string Suffix
        {
            get
            {
                if (!IsAvailable || Role != FrameSampleRole.Discarded) return string.Empty;
                return Sample.Kind == FrameSampleKind.ChecksumFailure ? "（校验失败）" : "（不合拆包规则）";
            }
        }
    }

    /// <summary>
    /// 按当前拆包/校验/事件配置反向造一帧数据，用于「模拟接收」与推荐用例。
    ///
    /// 造出来的是字节串，喂给 SerialLink.Inject 后走的是和真机完全相同的路径，
    /// 所以「期望效果」不是写死的标签，而是这套配置真实会做出的反应。
    /// </summary>
    public static class SerialFrameFactory
    {
        /// <summary>这套配置下能演示哪几种效果。</summary>
        public static List<FrameSampleKind> AvailableKinds(FrameConfig config, SerialEventTable table)
        {
            if (config == null) config = new FrameConfig();

            var kinds = new List<FrameSampleKind>();
            if (HasUsableRule(table)) kinds.Add(FrameSampleKind.Event);
            kinds.Add(FrameSampleKind.NoEvent);

            // 分隔符模式的帧不带校验码（分隔符本身就是边界），其余三种模式配了校验码就会真的校验。
            if (config.checksum != ChecksumKind.None && config.mode != FrameMode.Delimiter)
            {
                kinds.Add(FrameSampleKind.ChecksumFailure);
            }

            // 定长模式来什么数据都能凑成帧；原始模式更不用说。只有这两种能造出「不成帧」。
            if (config.mode == FrameMode.Delimiter || config.mode == FrameMode.HeaderLength)
            {
                kinds.Add(FrameSampleKind.InvalidFrame);
            }

            return kinds;
        }

        /// <summary>效果的固定说明文字，界面与文档共用。</summary>
        public static string Describe(FrameSampleKind kind)
        {
            switch (kind)
            {
                case FrameSampleKind.Event: return "触发事件";
                case FrameSampleKind.NoEvent: return "不触发事件";
                case FrameSampleKind.ChecksumFailure: return "校验失败被丢弃";
                case FrameSampleKind.InvalidFrame: return "不合拆包规则被丢弃";
                default: return kind.ToString();
            }
        }

        /// <summary>
        /// 按固定顺序造三条推荐用例：会触发事件 → 只接收不触发 → 会被丢弃。
        /// 某个位置造不出数据时给出原因，而不是悄悄换一条别的效果顶上。
        /// </summary>
        public static List<FrameSampleSlot> GenerateSlots(FrameConfig config, SerialEventTable table, int seed = 0)
        {
            if (config == null) config = new FrameConfig();
            return new List<FrameSampleSlot>(3)
            {
                GenerateSlot(config, table, FrameSampleRole.Event, seed + 11),
                GenerateSlot(config, table, FrameSampleRole.NoEvent, seed + 101),
                GenerateSlot(config, table, FrameSampleRole.Discarded, seed + 211)
            };
        }

        /// <summary>造某一条推荐用例；造不出来时返回带原因的不可用槽位。</summary>
        public static FrameSampleSlot GenerateSlot(FrameConfig config, SerialEventTable table, FrameSampleRole role, int seed = 0)
        {
            if (config == null) config = new FrameConfig();

            switch (role)
            {
                case FrameSampleRole.Event:
                    return BuildEventSlot(config, table, seed);
                case FrameSampleRole.NoEvent:
                    return BuildNoEventSlot(config, table, seed);
                default:
                    return BuildDiscardedSlot(config, table, seed);
            }
        }

        private static FrameSampleSlot BuildEventSlot(FrameConfig config, SerialEventTable table, int seed)
        {
            FrameSample last = default;
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var sample = Generate(config, table, FrameSampleKind.Event, seed + attempt * 131);
                if (sample.IsEmpty) continue;
                last = sample;

                if (!Probe(config, table, sample.Data, out var frames, out var failures, out var matched)) continue;
                if (frames == 1 && failures == 0 && matched != null)
                {
                    return new FrameSampleSlot(FrameSampleRole.Event, sample, string.Empty);
                }
            }

            return new FrameSampleSlot(FrameSampleRole.Event, default,
                ExplainEventUnavailable(config, table, last));
        }

        private static FrameSampleSlot BuildNoEventSlot(FrameConfig config, SerialEventTable table, int seed)
        {
            for (var attempt = 0; attempt < 12; attempt++)
            {
                var sample = Generate(config, table, FrameSampleKind.NoEvent, seed + attempt * 197);
                if (sample.IsEmpty) continue;

                if (!Probe(config, table, sample.Data, out var frames, out var failures, out var matched)) continue;
                if (frames == 1 && failures == 0 && matched == null)
                {
                    return new FrameSampleSlot(FrameSampleRole.NoEvent, sample, string.Empty);
                }
            }

            return new FrameSampleSlot(FrameSampleRole.NoEvent, default,
                table != null && table.rules != null && table.rules.Count > 0
                    ? "事件表覆盖了太多取值，凑不出不命中的字节"
                    : "当前拆包配置造不出能成帧的数据");
        }

        private static FrameSampleSlot BuildDiscardedSlot(FrameConfig config, SerialEventTable table, int seed)
        {
            // 分隔符模式只按分隔符切帧，帧内校验码不校验，所以这种模式没有「校验失败」这条路。
            if (config.checksum != ChecksumKind.None && config.mode != FrameMode.Delimiter)
            {
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    var sample = Generate(config, table, FrameSampleKind.ChecksumFailure, seed + attempt * 233);
                    if (sample.IsEmpty) continue;

                    Probe(config, table, sample.Data, out _, out var failures, out _);
                    if (failures > 0)
                    {
                        return new FrameSampleSlot(FrameSampleRole.Discarded, sample, string.Empty);
                    }
                }
            }

            // 包头 + 长度模式下不含包头的噪声会真的被丢掉（计入 DiscardedBytes）；
            // 分隔符模式下的噪声只是留在缓冲里等分隔符，谈不上「丢弃」，所以不拿它充数。
            if (config.mode == FrameMode.HeaderLength)
            {
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    var sample = Generate(config, table, FrameSampleKind.InvalidFrame, seed + attempt * 257);
                    if (sample.IsEmpty) continue;

                    Probe(config, table, sample.Data, out var frames, out var failures, out _);
                    if (frames == 0 && failures == 0)
                    {
                        return new FrameSampleSlot(FrameSampleRole.Discarded, sample, string.Empty);
                    }
                }
            }

            return new FrameSampleSlot(FrameSampleRole.Discarded, default, ExplainDiscardedUnavailable(config));
        }

        /// <summary>把数据喂进真正的拆包器，确认「期望效果」真的是这套配置会做出的反应。</summary>
        private static bool Probe(FrameConfig config, SerialEventTable table, byte[] data,
            out int frames, out long failures, out SerialEventRule matched)
        {
            frames = 0;
            failures = 0;
            matched = null;
            if (data == null || data.Length == 0) return false;

            var framer = new FrameFramer(config);
            var output = new List<SerialFrame>(1);
            framer.Feed(data, 0, data.Length, 0, output);
            frames = output.Count;
            failures = framer.ChecksumFailures;

            if (frames > 0 && table != null)
            {
                table.TryMatch(output[0].Data, 0, output[0].Length, out matched);
            }

            return true;
        }

        private static string ExplainEventUnavailable(FrameConfig config, SerialEventTable table, FrameSample probe)
        {
            if (table == null || table.rules == null || table.rules.Count == 0)
            {
                return "事件表是空的，没有事件码可写";
            }

            if (!table.Validate(out var tableError))
            {
                return "事件表有误：" + tableError;
            }

            var usable = 0;
            for (var i = 0; i < table.rules.Count; i++)
            {
                var rule = table.rules[i];
                if (rule == null) continue;
                if (!rule.TryGetCode(out var code, out _)) continue;
                if (code.Length == table.codeLength) usable++;
            }

            if (usable == 0) return "没有事件码长度与「长度」一致的规则";

            if (probe.IsEmpty) return "当前拆包配置造不出能成帧的数据";

            var frame = probe.Data;
            var checksumSize = config.checksum == ChecksumKind.None ? 0 : Checksums.SizeOf(config.checksum);
            var headerLength = config.mode == FrameMode.HeaderLength && config.header != null ? config.header.Length : 0;
            var payloadStart = config.mode == FrameMode.HeaderLength
                ? Math.Max(headerLength, config.lengthFieldOffset + config.lengthFieldSize)
                : 0;
            var payloadEnd = frame.Length - checksumSize;

            var start = table.ResolveStart(frame.Length);
            if (start < 0)
            {
                return "开始位 " + table.startIndex + " 越界（帧长 " + frame.Length + " 字节）";
            }

            if (start < payloadStart)
            {
                return "开始位落在包头里，数据区从第 " + payloadStart + " 字节起";
            }

            if (start + table.codeLength > payloadEnd)
            {
                return "开始位 + 长度超出数据区（校验码占 " + checksumSize + " 字节）";
            }

            return "事件码写进去也会被别的规则先命中";
        }

        private static string ExplainDiscardedUnavailable(FrameConfig config)
        {
            if (config.mode == FrameMode.Delimiter)
            {
                return "分隔符模式不校验校验码，造不出会被丢弃的数据";
            }

            return "「" + DescribeMode(config.mode) + "」模式没配校验码，没有该丢弃的数据";
        }

        private static string DescribeMode(FrameMode mode)
        {
            switch (mode)
            {
                case FrameMode.Raw: return "原始";
                case FrameMode.Delimiter: return "分隔符";
                case FrameMode.FixedLength: return "固定长度";
                default: return "包头 + 长度";
            }
        }

        /// <summary>
        /// 造一条数据。seed 相同则结果相同，便于复现某次测试。
        /// </summary>
        public static FrameSample Generate(FrameConfig config, SerialEventTable table, FrameSampleKind kind, int seed = 0)
        {
            if (config == null) config = new FrameConfig();
            var random = new Random(seed == 0 ? Environment.TickCount : seed);

            switch (kind)
            {
                case FrameSampleKind.InvalidFrame:
                    return new FrameSample(BuildInvalid(config, random), kind, Describe(kind));

                case FrameSampleKind.ChecksumFailure:
                {
                    // 先造一帧完全合法的，再改坏一个字节、且不重算校验码。
                    var frame = BuildValid(config, table, HasUsableRule(table), random, out _);
                    Corrupt(frame, config);
                    return new FrameSample(frame, kind, Describe(kind));
                }

                case FrameSampleKind.Event:
                {
                    var frame = BuildValid(config, table, true, random, out var rule);
                    var note = rule == null ? "不触发事件（事件表为空或开始位落不进帧内）" : "触发事件：" + rule.name;
                    return new FrameSample(frame, rule == null ? FrameSampleKind.NoEvent : kind, note);
                }

                default:
                {
                    var frame = BuildValid(config, table, false, random, out _);
                    return new FrameSample(frame, kind, Describe(kind));
                }
            }
        }

        /// <summary>按配置造一整组，效果尽量不重复。</summary>
        public static List<FrameSample> GenerateSet(FrameConfig config, SerialEventTable table, int count, int seed = 0)
        {
            var kinds = AvailableKinds(config, table);
            var result = new List<FrameSample>(count);
            for (var i = 0; i < count; i++)
            {
                var kind = kinds[i % kinds.Count];
                result.Add(Generate(config, table, kind, seed + i * 7919));
            }
            return result;
        }

        // ------------------------------------------------------------ 生成

        private static bool HasUsableRule(SerialEventTable table)
        {
            if (table == null || table.rules == null) return false;
            for (var i = 0; i < table.rules.Count; i++)
            {
                var rule = table.rules[i];
                if (rule != null && rule.IsValid) return true;
            }
            return false;
        }

        private static byte[] BuildValid(FrameConfig config, SerialEventTable table, bool wantEvent, Random random, out SerialEventRule matched)
        {
            matched = null;

            var checksumSize = config.checksum == ChecksumKind.None ? 0 : Checksums.SizeOf(config.checksum);
            var headerLength = config.mode == FrameMode.HeaderLength && config.header != null ? config.header.Length : 0;
            var fieldEnd = config.mode == FrameMode.HeaderLength
                ? Math.Max(headerLength, config.lengthFieldOffset + config.lengthFieldSize)
                : 0;

            var total = ResolveTotal(config, table, checksumSize, fieldEnd, random);
            var frame = new byte[total];
            for (var i = 0; i < total; i++) frame[i] = (byte)random.Next(0, 256);

            // 包头与长度字段必须正确，否则帧本身就不成立。
            if (config.mode == FrameMode.HeaderLength && headerLength > 0)
            {
                Buffer.BlockCopy(config.header, 0, frame, 0, Math.Min(headerLength, total));
                if (config.fixedTotalLength <= 0 && fieldEnd <= total - checksumSize)
                {
                    var payloadLength = config.lengthIncludesHeader ? total : total - fieldEnd - checksumSize;
                    WriteLengthField(frame, config, payloadLength);
                }
            }

            var payloadStart = fieldEnd;
            var payloadEnd = total - checksumSize;

            if (table != null)
            {
                if (wantEvent)
                {
                    matched = PlaceEvent(frame, table, payloadStart, payloadEnd, random);
                }
                else
                {
                    AvoidEvent(frame, table, payloadStart, payloadEnd, random);
                }
            }

            if (checksumSize > 0 && payloadEnd >= 0)
            {
                var crc = Checksums.Compute(config.checksum, frame, 0, payloadEnd);
                WriteTrailing(frame, payloadEnd, checksumSize, crc, config.checksumLittleEndian);
            }

            if (config.mode == FrameMode.Delimiter && config.delimiter != null && config.delimiter.Length > 0)
            {
                var framed = new byte[frame.Length + config.delimiter.Length];
                Buffer.BlockCopy(frame, 0, framed, 0, frame.Length);
                Buffer.BlockCopy(config.delimiter, 0, framed, frame.Length, config.delimiter.Length);
                return framed;
            }

            return frame;
        }

        private static int ResolveTotal(FrameConfig config, SerialEventTable table, int checksumSize, int fieldEnd, Random random)
        {
            switch (config.mode)
            {
                case FrameMode.FixedLength:
                    return Math.Max(1, Math.Min(config.fixedLength, Math.Max(1, config.maxFrameLength)));

                case FrameMode.HeaderLength:
                    // 固定总长时拆包器根本不看长度字段，整帧就取这么多字节。
                    // 这里必须给出完全一样的长度：否则造出来的「正确帧」到拆包器手里会被截断，校验必然失败。
                    if (config.fixedTotalLength > 0)
                    {
                        return Math.Max(1, Math.Min(config.fixedTotalLength, Math.Max(1, config.maxFrameLength)));
                    }
                    for (var payload = 1; payload <= 64; payload++)
                    {
                        var candidate = fieldEnd + payload + checksumSize;
                        if (candidate > config.maxFrameLength) break;
                        if (table == null || table.ResolveStart(candidate) >= 0) return candidate;
                    }
                    return fieldEnd + 1 + checksumSize;

                default:
                {
                    // 原始 / 分隔符：帧长自己定，但必须同时容得下「事件码窗口 + 校验码」。
                    // 只管窗口落得进、不管校验码会盖住载荷的话，造出来的「正确帧」自己就过不了校验。
                    var codeBytes = table != null && table.codeLength > 0 ? table.codeLength : 1;
                    var first = Math.Max(1, codeBytes + checksumSize);
                    if (table == null) return first;

                    for (var length = first; length < first + 48; length++)
                    {
                        var start = table.ResolveStart(length);
                        if (start >= 0 && start + codeBytes <= length - checksumSize) return length;
                    }
                    return first + random.Next(0, 3);
                }
            }
        }

        private static SerialEventRule PlaceEvent(byte[] frame, SerialEventTable table, int payloadStart, int payloadEnd, Random random)
        {
            if (table == null || table.rules == null || table.rules.Count == 0) return null;

            var start = table.ResolveStart(frame.Length);
            if (start < payloadStart || start + table.codeLength > payloadEnd) return null;

            // 从末尾往前挑，尽量让「事件码」是第一条规则，方便对照配置。
            var index = random.Next(0, table.rules.Count);
            for (var i = 0; i < table.rules.Count; i++)
            {
                var rule = table.rules[(index + i) % table.rules.Count];
                if (rule == null || !rule.TryGetCode(out var code, out _)) continue;
                if (code.Length != table.codeLength) continue;
                Buffer.BlockCopy(code, 0, frame, start, code.Length);
                return rule;
            }
            return null;
        }

        private static void AvoidEvent(byte[] frame, SerialEventTable table, int payloadStart, int payloadEnd, Random random)
        {
            if (table == null) return;
            for (var attempt = 0; attempt < 16; attempt++)
            {
                if (!table.TryMatch(frame, 0, frame.Length, out _)) return;
                var start = table.ResolveStart(frame.Length);
                if (start < payloadStart || start + table.codeLength > payloadEnd) return;
                for (var i = 0; i < table.codeLength; i++) frame[start + i] = (byte)random.Next(0, 256);
            }
        }

        private static void Corrupt(byte[] frame, FrameConfig config)
        {
            var checksumSize = config.checksum == ChecksumKind.None ? 0 : Checksums.SizeOf(config.checksum);
            var last = frame.Length - checksumSize - 1;
            for (var i = Math.Max(0, last); i >= 0; i--)
            {
                if (i < frame.Length)
                {
                    frame[i] ^= 0xFF;
                    return;
                }
            }
            if (frame.Length > 0) frame[0] ^= 0xFF;
        }

        private static byte[] BuildInvalid(FrameConfig config, Random random)
        {
            var length = random.Next(3, 9);
            var data = new byte[length];
            for (var i = 0; i < length; i++) data[i] = (byte)random.Next(0, 256);

            if (config.mode == FrameMode.HeaderLength && config.header != null && config.header.Length > 0)
            {
                // 保证整段里不出现包头，这样拆包器会把它判成噪声丢掉。
                for (var attempt = 0; attempt < 8; attempt++)
                {
                    if (IndexOf(data, config.header) < 0) break;
                    for (var i = 0; i < data.Length; i++) data[i] = (byte)random.Next(0, 256);
                    data[0] = (byte)(config.header[0] ^ 0xFF);
                }
            }
            else if (config.mode == FrameMode.Delimiter && config.delimiter != null && config.delimiter.Length > 0)
            {
                for (var attempt = 0; attempt < 8; attempt++)
                {
                    if (IndexOf(data, config.delimiter) < 0) break;
                    for (var i = 0; i < data.Length; i++) data[i] = (byte)random.Next(0, 256);
                    data[0] = (byte)(config.delimiter[0] ^ 0xFF);
                }
            }

            return data;
        }

        private static int IndexOf(byte[] data, byte[] pattern)
        {
            if (data == null || pattern == null || pattern.Length == 0 || pattern.Length > data.Length) return -1;
            for (var i = 0; i <= data.Length - pattern.Length; i++)
            {
                var hit = true;
                for (var j = 0; j < pattern.Length; j++)
                {
                    if (data[i + j] == pattern[j]) continue;
                    hit = false;
                    break;
                }
                if (hit) return i;
            }
            return -1;
        }

        private static void WriteLengthField(byte[] frame, FrameConfig config, int value)
        {
            var offset = config.lengthFieldOffset;
            var size = config.lengthFieldSize;
            if (offset < 0 || size < 1 || offset + size > frame.Length) return;

            for (var i = 0; i < size; i++)
            {
                var shift = config.lengthFieldLittleEndian ? 8 * i : 8 * (size - 1 - i);
                frame[offset + i] = (byte)((value >> shift) & 0xFF);
            }
        }

        private static void WriteTrailing(byte[] frame, int offset, int size, int value, bool littleEndian)
        {
            for (var i = 0; i < size; i++)
            {
                var shift = littleEndian ? 8 * i : 8 * (size - 1 - i);
                frame[offset + i] = (byte)((value >> shift) & 0xFF);
            }
        }
    }
}
