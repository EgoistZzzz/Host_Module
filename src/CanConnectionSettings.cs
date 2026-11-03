using System;
using System.Globalization;

namespace MotorHost
{
    // Immutable connection snapshot; only the worker uses it for port/config/frame writes.
    public sealed class CanConnectionSettings
    {
        static readonly int[] nominalRates = { 10000, 20000, 50000, 100000, 125000, 250000, 500000, 1000000 };
        static readonly int[] nominalCodes = { 0, 1, 2, 3, 4, 5, 6, 8 };
        static readonly int[] dataRates = { 2000000, 5000000 };
        static readonly int[] serialRates = { 115200, 230400, 460800, 921600, 1000000, 2000000, 3000000 };
        public static int[] NominalRates { get { return (int[])nominalRates.Clone(); } }
        public static int[] DataRates { get { return (int[])dataRates.Clone(); } }
        public static int[] SerialRates { get { return (int[])serialRates.Clone(); } }
        public static CanConnectionSettings Default { get { return new CanConnectionSettings(1000000, 5000000, 1000000, false); } }
        public readonly int NominalBitRate, DataBitRate, SerialBaudRate;
        public readonly bool Brs;
        public readonly MotorProfile Profile;
        public CanConnectionSettings(int nominalBitRate, int dataBitRate, int serialBaudRate, bool brs)
            : this(nominalBitRate, dataBitRate, serialBaudRate, brs, MotorProfile.P125) { }
        public CanConnectionSettings(int nominalBitRate, int dataBitRate, int serialBaudRate, bool brs, MotorProfile profile)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (!profile.Fd && brs) throw new ArgumentException("40H 使用经典 CAN，不支持 BRS。");
            Profile = profile;
            if (Array.IndexOf(nominalRates, nominalBitRate) < 0 || Array.IndexOf(dataRates, dataBitRate) < 0 ||
                Array.IndexOf(serialRates, serialBaudRate) < 0) throw new ArgumentException("请选择列表中支持的 CAN / 串口速率。");
            NominalBitRate = nominalBitRate; DataBitRate = dataBitRate; SerialBaudRate = serialBaudRate; Brs = brs;
        }
        public string[] ConfigurationCommands
        {
            get { string rate = "S" + nominalCodes[Array.IndexOf(nominalRates, NominalBitRate)];
                return Profile.Fd ? new string[] { "C", rate, "Y" + (DataBitRate / 1000000), "O" } : new string[] { "C", rate, "O" }; }
        }
        public CanFrame FormatFrame(CanFrame frame)
        {
            if (frame.Fd != Profile.Fd) throw new ArgumentException("报文格式与电机配置不匹配。");
            return new CanFrame(frame.Id, frame.Data, frame.Fd, frame.Fd && Brs);
        }
        public static string RateText(int rate)
        { return rate >= 1000000 ? (rate / 1000000.0).ToString("0.###", CultureInfo.InvariantCulture) + " Mbit/s" :
                (rate / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " kbit/s"; }
        public string Summary
        {
            get { return Profile.Name + (Profile.Fd ? " · CAN FD" : " · CAN 2.0") + " · 标准帧 · 仲裁 " + RateText(NominalBitRate) +
                (Profile.Fd ? " · 数据 " + RateText(DataBitRate) + " · BRS " + (Brs ? "开启" : "关闭") : "") + " · 串口 " + SerialBaudRate + " 8N1"; }
        }
    }
}
