using System;
using UnityEngine;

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
        [Tooltip("端口名，例如 COM7。可以在 SerialPortDevice 的检查器里用下拉框选择本机现有串口；\n换机器后串口号变了，就在这里改，或者改用「端口名自动」。")]
        public string portName = "COM1";

        [Tooltip("波特率。必须与设备手册一致，常见值 9600 / 19200 / 38400 / 57600 / 115200。")]
        public int baudRate = 9600;

        [Tooltip("校验位。绝大多数设备是 None；只有设备手册明确写了时才改。")]
        public SerialParity parity = SerialParity.None;

        [Tooltip("数据位。一般填 8；老设备可能是 7 位。")]
        public int dataBits = 8;

        [Tooltip("停止位。一般填 1。")]
        public SerialStopBits stopBits = SerialStopBits.One;

        [Tooltip("流控方式。绝大多数设备用 None；RS-232 硬件流控选 RequestToSend。")]
        public SerialHandshake handshake = SerialHandshake.None;

        [Tooltip("DTR 信号电平。个别设备靠它判断「上位机是否在线」，收不到数据时可以试试勾上。")]
        public bool dtrEnable = false;

        [Tooltip("RTS 信号电平。一般不用；把它当电源脚用的板子需要勾上。")]
        public bool rtsEnable = false;

        [Tooltip("单次阻塞读取的超时（毫秒），1~60000。越小越容易及时响应关闭请求，但空转也更多。")]
        public int readTimeout = 100;

        [Tooltip("写入超时（毫秒），0 表示一直等待，最大 60000。")]
        public int writeTimeout = 1000;

        [Tooltip("驱动层读取缓冲区字节数（256~1048576）。高频数据流可以调大。")]
        public int readBufferSize = 4096;

        [Tooltip("驱动层写入缓冲区字节数（256~1048576）。")]
        public int writeBufferSize = 2048;

        [Tooltip("把帧转成文本时使用的编码：Hex 显示成 A0 01，Ascii/Utf8 按文本解码。")]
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
