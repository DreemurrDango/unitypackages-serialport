using System;
using System.Collections.Generic;

namespace DreemurrStudio.SerialPortSystem.Core
{
    /// <summary>
    /// 端口注册表：枚举可用串口，并保证同一个端口不会被两个链路同时打开
    /// （两个 SerialPort 抢同一个 COM 口时，Windows 上通常只有一方收到数据，很难排查）。
    /// </summary>
    public static class SerialPortRegistry
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, object> Owners =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>枚举本机串口名，按数字自然排序（COM2 排在 COM10 前面）。</summary>
        public static string[] GetPortNames()
        {
#if UNITY_STANDALONE || UNITY_EDITOR
            try
            {
                var names = System.IO.Ports.SerialPort.GetPortNames();
                Array.Sort(names, ComparePortNames);
                return names;
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
#else
            return Array.Empty<string>();
#endif
        }

        public static bool IsPortBusy(string portName) => OwnerOf(portName) != null;

        /// <summary>占用端口；已被其他 owner 占用时返回 false。</summary>
        public static bool TryReserve(string portName, object owner, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(portName))
            {
                error = "端口名不能为空";
                return false;
            }

            lock (Sync)
            {
                if (Owners.TryGetValue(portName, out var current) && current != null && !ReferenceEquals(current, owner))
                {
                    error = $"{portName} 已被其他链路占用";
                    return false;
                }
                Owners[portName] = owner;
                return true;
            }
        }

        public static void Release(string portName, object owner)
        {
            if (string.IsNullOrWhiteSpace(portName)) return;
            lock (Sync)
            {
                if (Owners.TryGetValue(portName, out var current) && ReferenceEquals(current, owner))
                {
                    Owners.Remove(portName);
                }
            }
        }

        /// <summary>当前被占用的端口名快照。</summary>
        public static string[] BusyPorts
        {
            get
            {
                lock (Sync)
                {
                    var result = new string[Owners.Count];
                    Owners.Keys.CopyTo(result, 0);
                    return result;
                }
            }
        }

        private static object OwnerOf(string portName)
        {
            if (string.IsNullOrWhiteSpace(portName)) return null;
            lock (Sync)
            {
                return Owners.TryGetValue(portName, out var owner) ? owner : null;
            }
        }

        private static int ComparePortNames(string a, string b)
        {
            var na = TrailingNumber(a);
            var nb = TrailingNumber(b);
            if (na >= 0 && nb >= 0) return na.CompareTo(nb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static int TrailingNumber(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            var i = name.Length;
            while (i > 0 && char.IsDigit(name[i - 1])) i--;
            if (i == name.Length) return -1;
            return int.TryParse(name.Substring(i), out var value) ? value : -1;
        }
    }
}
