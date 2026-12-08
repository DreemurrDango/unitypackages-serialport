using System;
using System.Collections.Generic;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 纯函数式拆包器：不做任何 IO，也不依赖 Unity，因此可以直接单测。
    /// 所有跨读取的半包都会被缓冲并在下一次 Feed 时继续拼接。
    /// 输出帧的 Data 是新分配的数组，调用方可以安全持有。
    /// </summary>
    public sealed class FrameFramer
    {
        private readonly FrameConfig _config;
        private readonly IFrameValidator _validator;

        private byte[] _pending;
        private int _pendingCount;
        private long _sequence;

        public FrameConfig Config => _config;

        public FrameFramer(FrameConfig config, IFrameValidator validator = null)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            // 未显式传入校验器时，按配置里的校验码类型自动补一个，
            // 这样单独用拆包器（不经过 SerialLink）也能得到校验失败计数。
            _validator = validator
                         ?? (config.checksum == ChecksumKind.None
                             ? NullFrameValidator.Instance
                             : new ChecksumFrameValidator(config.checksum, config.checksumLittleEndian));
            _pending = new byte[Math.Max(64, Math.Min(config.maxPendingBytes, 8192))];
        }

        /// <summary>已被丢弃的垃圾字节总数（包头前的噪声、超长帧等）。</summary>
        public long DiscardedBytes { get; private set; }
        /// <summary>校验失败的帧数。</summary>
        public long ChecksumFailures { get; private set; }
        /// <summary>被整帧丢弃的数量（校验失败且不保留、残留半帧作废等）。</summary>
        public long DiscardedFrames { get; private set; }
        /// <summary>当前尚未凑成整帧的残留字节数。</summary>
        public int PendingBytes => _pendingCount;
        /// <summary>已输出的帧数。</summary>
        public long FrameCount => _sequence;

        public void Reset()
        {
            _pendingCount = 0;
            _sequence = 0;
            DiscardedBytes = 0;
            DiscardedFrames = 0;
            ChecksumFailures = 0;
        }

        /// <summary>
        /// 喂入一段刚读到的字节，把能拆出的整帧追加到 output。
        /// timestampTicks 会写进每一个本次产出的帧。
        /// </summary>
        public void Feed(byte[] data, int offset, int count, long timestampTicks, List<SerialFrame> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (data == null || count <= 0) return;
            if (offset < 0 || offset + count > data.Length) throw new ArgumentOutOfRangeException(nameof(count));

            if (_config.mode == FrameMode.Raw)
            {
                // Raw 模式下每次读取到的一段就是一帧，不做拼接。
                // 配了校验码就照常校验：否则「设置了 CRC 却什么都通过」会让人以为校验生效了。
                var copy = new byte[count];
                Buffer.BlockCopy(data, offset, copy, 0, count);
                Emit(copy, 0, count, timestampTicks, output, validate: _config.checksum != ChecksumKind.None);
                return;
            }

            Append(data, offset, count);

            if (_pendingCount > _config.maxPendingBytes)
            {
                // 缓冲失控：整段丢弃并重新同步，避免无限增长。
                DiscardedBytes += _pendingCount;
                DiscardedFrames++;
                _pendingCount = 0;
                return;
            }

            switch (_config.mode)
            {
                case FrameMode.Delimiter:
                    DrainByDelimiter(timestampTicks, output);
                    break;
                case FrameMode.FixedLength:
                    DrainByFixedLength(timestampTicks, output);
                    break;
                case FrameMode.HeaderLength:
                    DrainByHeader(timestampTicks, output);
                    break;
            }
        }

        /// <summary>把残留字节也当作一帧吐出（仅 Delimiter/FixedLength 用得上，例如流结束）。</summary>
        public void Flush(long timestampTicks, List<SerialFrame> output)
        {
            if (_pendingCount <= 0) return;

            if (_config.mode == FrameMode.HeaderLength)
            {
                // 残留不是以包头开头时说明只是噪声尾巴，直接丢掉；
                // 以包头开头、但长度字段说还差几个字节的，说明设备把一帧拆成了两次发送，
                // 只要残留的帧头是完整的就按半帧交出去，交给业务侧按事件处理。
                if (!StartsWithHeader())
                {
                    DiscardedBytes += _pendingCount;
                    DiscardedFrames++;
                    _pendingCount = 0;
                    return;
                }
            }

            var copy = new byte[_pendingCount];
            Buffer.BlockCopy(_pending, 0, copy, 0, _pendingCount);
            _pendingCount = 0;
            Emit(copy, 0, copy.Length, timestampTicks, output, validate: false);
        }

        private bool StartsWithHeader()
        {
            var header = _config.header;
            if (header == null || header.Length == 0) return false;
            if (_pendingCount < header.Length) return false;
            for (var i = 0; i < header.Length; i++)
            {
                if (_pending[i] != header[i]) return false;
            }
            return true;
        }

        private void Append(byte[] data, int offset, int count)
        {
            EnsureCapacity(_pendingCount + count);
            Buffer.BlockCopy(data, offset, _pending, _pendingCount, count);
            _pendingCount += count;
        }

        private void EnsureCapacity(int required)
        {
            if (_pending.Length >= required) return;
            var size = _pending.Length;
            while (size < required) size *= 2;
            if (size > _config.maxPendingBytes) size = _config.maxPendingBytes;
            if (size < required) size = required;
            var grown = new byte[size];
            Buffer.BlockCopy(_pending, 0, grown, 0, _pendingCount);
            _pending = grown;
        }

        private void DrainByDelimiter(long timestampTicks, List<SerialFrame> output)
        {
            var delimiter = _config.delimiter;
            var consumed = 0;
            while (true)
            {
                var index = IndexOf(_pending, consumed, _pendingCount - consumed, delimiter);
                if (index < 0) break;

                var frameEnd = _config.includeDelimiter ? index + delimiter.Length : index;
                var frameLength = frameEnd - consumed;
                if (frameLength > 0)
                {
                    Emit(_pending, consumed, frameLength, timestampTicks, output, validate: false);
                }
                else
                {
                    // 连续分隔符之间没有内容，属于正常情况，不算丢弃。
                }
                consumed = index + delimiter.Length;
            }

            Compact(consumed);
        }

        private void DrainByFixedLength(long timestampTicks, List<SerialFrame> output)
        {
            var size = _config.fixedLength;
            var consumed = 0;
            while (_pendingCount - consumed >= size)
            {
                Emit(_pending, consumed, size, timestampTicks, output, validate: true);
                consumed += size;
            }
            Compact(consumed);
        }

        private void DrainByHeader(long timestampTicks, List<SerialFrame> output)
        {
            var header = _config.header;
            var consumed = 0;

            while (true)
            {
                var available = _pendingCount - consumed;
                if (available <= 0) break;

                var headerIndex = IndexOf(_pending, consumed, available, header);
                if (headerIndex < 0)
                {
                    // 没有包头：保留末尾 header.Length-1 字节，其余判为噪声丢弃。
                    var keep = Math.Min(available, header.Length - 1);
                    var drop = available - keep;
                    if (drop > 0)
                    {
                        DiscardedBytes += drop;
                        consumed += drop;
                    }
                    break;
                }

                if (headerIndex > consumed)
                {
                    DiscardedBytes += headerIndex - consumed;
                    consumed = headerIndex;
                }

                var availableFromHeader = _pendingCount - consumed;
                int total;
                if (_config.fixedTotalLength > 0)
                {
                    total = _config.fixedTotalLength;
                }
                else
                {
                    var fieldEnd = _config.lengthFieldOffset + _config.lengthFieldSize;
                    if (availableFromHeader < fieldEnd)
                    {
                        // 长度字段还没到齐，等下一次读取。
                        break;
                    }

                    var value = ReadLengthField(_pending, consumed);
                    // 长度字段通常只描述载荷；帧尾校验码不写在长度里，需要额外补上。
                    var checksumSize = _config.checksum == ChecksumKind.None ? 0 : Checksums.SizeOf(_config.checksum);
                    total = _config.lengthIncludesHeader ? value : fieldEnd + value + checksumSize;
                }

                if (total <= 0 || total > _config.maxFrameLength)
                {
                    // 长度不可信：丢掉 1 个字节重新找包头，避免死循环。
                    DiscardedBytes += 1;
                    consumed += 1;
                    continue;
                }

                if (availableFromHeader < total)
                {
                    // 半包，等后续字节。
                    break;
                }

                Emit(_pending, consumed, total, timestampTicks, output, validate: true);
                consumed += total;
            }

            Compact(consumed);
        }

        private int ReadLengthField(byte[] buffer, int frameStart)
        {
            var offset = frameStart + _config.lengthFieldOffset;
            var size = _config.lengthFieldSize;
            var value = 0;

            if (_config.lengthFieldLittleEndian)
            {
                for (var i = size - 1; i >= 0; i--) value = (value << 8) | buffer[offset + i];
            }
            else
            {
                for (var i = 0; i < size; i++) value = (value << 8) | buffer[offset + i];
            }
            return value;
        }

        private void Emit(byte[] buffer, int offset, int length, long timestampTicks, List<SerialFrame> output, bool validate)
        {
            var copy = new byte[length];
            Buffer.BlockCopy(buffer, offset, copy, 0, length);

            if (validate && !_validator.Validate(copy, 0, length))
            {
                ChecksumFailures++;
                if (!_config.keepInvalidFrames)
                {
                    DiscardedFrames++;
                    return;
                }
            }

            _sequence++;
            output.Add(new SerialFrame(copy, timestampTicks, _sequence));
        }

        private void Compact(int consumed)
        {
            if (consumed <= 0) return;
            var remaining = _pendingCount - consumed;
            if (remaining > 0) Buffer.BlockCopy(_pending, consumed, _pending, 0, remaining);
            _pendingCount = remaining;
        }

        private static int IndexOf(byte[] haystack, int start, int count, byte[] needle)
        {
            if (needle == null || needle.Length == 0) return -1;
            var last = start + count - needle.Length;
            for (var i = start; i <= last; i++)
            {
                var matched = true;
                for (var j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { matched = false; break; }
                }
                if (matched) return i;
            }
            return -1;
        }
    }
}
