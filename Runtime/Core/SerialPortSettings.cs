using System;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>校验位。</summary>
    public enum SerialParity
    {
        None = 0,
        Odd = 1,
        Even = 2,
        Mark = 3,
        Space = 4
    }

    /// <summary>停止位。</summary>
    public enum SerialStopBits
    {
        One = 0,
        OnePointFive = 1,
        Two = 2
    }

    /// <summary>流控方式。</summary>
    public enum SerialHandshake
    {
        None = 0,
        XOnXOff = 1,
        RequestToSend = 2,
        RequestToSendXOnXOff = 3
    }

    /// <summary>文本载荷的编解码方式。</summary>
    public enum PayloadEncoding
    {
        /// <summary>十六进制字符串，如 "A0 01 FF"。</summary>
        Hex = 0,
        /// <summary>ASCII 文本，非 ASCII 字节显示为 '?'。</summary>
        Ascii = 1,
        /// <summary>UTF-8 文本。</summary>
        Utf8 = 2
    }

    /// <summary>
    /// 串口连接参数。这里刻意不使用 System.IO.Ports 的枚举，
    /// 以便在不支持串口的平台（WebGL/Android 等）上依然能编译。
    /// </summary>
    [Serializable]
    public sealed class SerialPortSettings
    {
        public string portName = "COM1";
        public int baudRate = 9600;
        public SerialParity parity = SerialParity.None;
        public int dataBits = 8;
        public SerialStopBits stopBits = SerialStopBits.One;
        public SerialHandshake handshake = SerialHandshake.None;
        public bool dtrEnable = false;
        public bool rtsEnable = false;
        /// <summary>单次阻塞读取的超时（毫秒）。越小越容易及时响应关闭请求，1~60000。</summary>
        public int readTimeout = 100;
        /// <summary>写入超时（毫秒），0 表示一直等待，最大 60000。</summary>
        public int writeTimeout = 1000;
        public int readBufferSize = 4096;
        public int writeBufferSize = 2048;
        /// <summary>把帧转成文本时使用的编码。</summary>
        public PayloadEncoding encoding = PayloadEncoding.Utf8;

        /// <summary>在打开端口之前做一次完整校验，把非法配置挡在运行期之外。</summary>
        public bool Validate(out string error)
        {
            if (string.IsNullOrWhiteSpace(portName))
            {
                error = "端口名不能为空";
                return false;
            }
            if (baudRate <= 0)
            {
                error = "波特率必须大于 0";
                return false;
            }
            if (dataBits < 5 || dataBits > 8)
            {
                error = "数据位必须在 5~8 之间";
                return false;
            }
            if (readTimeout < 1 || readTimeout > 60000)
            {
                error = "读取超时必须在 1~60000 毫秒之间";
                return false;
            }
            if (writeTimeout < 0 || writeTimeout > 60000)
            {
                error = "写入超时必须在 0~60000 毫秒之间（0 表示一直等待）";
                return false;
            }
            if (readBufferSize < 256 || readBufferSize > 1048576)
            {
                error = "读取缓冲区必须在 256~1048576 字节之间";
                return false;
            }
            if (writeBufferSize < 256 || writeBufferSize > 1048576)
            {
                error = "写入缓冲区必须在 256~1048576 字节之间";
                return false;
            }
            error = null;
            return true;
        }

        public SerialPortSettings Clone() => (SerialPortSettings)MemberwiseClone();

        /// <summary>生成 "COM3 9600 8N1" 形式的简短描述。</summary>
        public string FormatDescription()
        {
            char p;
            switch (parity)
            {
                case SerialParity.Odd: p = 'O'; break;
                case SerialParity.Even: p = 'E'; break;
                case SerialParity.Mark: p = 'M'; break;
                case SerialParity.Space: p = 'S'; break;
                default: p = 'N'; break;
            }

            string s;
            switch (stopBits)
            {
                case SerialStopBits.OnePointFive: s = "1.5"; break;
                case SerialStopBits.Two: s = "2"; break;
                default: s = "1"; break;
            }

            return $"{portName} {baudRate} {dataBits}{p}{s}";
        }

        public override string ToString() => FormatDescription();
    }
}
