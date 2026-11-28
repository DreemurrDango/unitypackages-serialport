namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 帧校验器：拆包器在把整帧交给上层之前调用。
    /// 返回 false 的帧会被丢弃并计入 ChecksumFailures（可配置为保留）。
    /// </summary>
    public interface IFrameValidator
    {
        bool Validate(byte[] data, int offset, int length);
    }

    /// <summary>接受一切帧。</summary>
    public sealed class NullFrameValidator : IFrameValidator
    {
        public static readonly NullFrameValidator Instance = new NullFrameValidator();
        public bool Validate(byte[] data, int offset, int length) => true;
    }

    /// <summary>按帧尾校验码验证整帧。</summary>
    public sealed class ChecksumFrameValidator : IFrameValidator
    {
        public ChecksumKind Kind { get; }
        public bool LittleEndian { get; }

        public ChecksumFrameValidator(ChecksumKind kind, bool littleEndian = true)
        {
            Kind = kind;
            LittleEndian = littleEndian;
        }

        public bool Validate(byte[] data, int offset, int length)
        {
            if (Kind == ChecksumKind.None) return true;
            var size = Checksums.SizeOf(Kind);
            if (length <= size) return false;

            var expected = Checksums.ReadTrailing(data, offset + length, size, LittleEndian);
            var actual = Checksums.Compute(Kind, data, offset, length - size);
            return expected == actual;
        }
    }
}
