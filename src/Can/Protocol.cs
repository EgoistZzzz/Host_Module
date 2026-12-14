using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MotorHost
{
    public enum MotionMode { Speed, Position, Current, Hybrid }

    internal sealed class CiH408GainPrecisionException : ArgumentException
    {
        public CiH408GainPrecisionException(string message) : base(message) { }
    }

    // Immutable command snapshots: editing a textbox never changes a running frame.
    public sealed class MotionCommand
    {
        internal const int CiH408GainScale = 10;
        public readonly int JointId;
        public readonly MotorProfile Profile;
        public readonly MotionMode Mode;
        public readonly float Target, SpeedLimit, CurrentLimit, Kp, Kd, HybridSpeed, FeedForward;
        public readonly double DurationSeconds;
        public readonly int FrequencyHz;
        public readonly MotionWaveform Waveform;
        public double PeriodMs { get { return 1000.0 / FrequencyHz; } }

        public MotionCommand(int id, MotionMode mode, float target, float speedLimit,
                             float currentLimit, double duration) : this(id, mode, target, speedLimit, currentLimit, duration, 50) { }
        public MotionCommand(int id, MotionMode mode, float target, float speedLimit,
                             float currentLimit, double duration, int frequencyHz)
            : this(id, mode, target, speedLimit, currentLimit, duration, frequencyHz, MotorProfile.CiH408) { }
        public MotionCommand(int id, MotionMode mode, float target, float speedLimit,
                             float currentLimit, double duration, int frequencyHz, MotorProfile profile,
                             float kp = 0, float kd = 0, float hybridSpeed = 0, float feedForward = 0,
                             MotionWaveform waveform = default(MotionWaveform))
        {
            if (profile == null) throw new ArgumentNullException("profile");
            Profile = profile;
            if (id < 1 || id > 255) throw new ArgumentException("关节 ID 必须为 1～255。");
            if (!Enum.IsDefined(typeof(MotionMode), mode)) throw new ArgumentException("无效控制模式。");
            float bound = mode == MotionMode.Speed ? profile.MaxSpeed : mode == MotionMode.Current ? profile.MaxCurrent : profile.MaxPosition;
            if (mode == MotionMode.Hybrid)
            {
                Check(kp, 0, profile.Fd ? 6553.5f : 2000, "KP");
                Check(kd, 0, profile.Fd ? 6553.5f : 300, "KD");
                float speedBound = profile.Fd ? profile.MaxSpeed : (float)(21 * 30 / Math.PI);
                Check(hybridSpeed, -speedBound, speedBound, "混合模式目标速度");
                Check(feedForward, profile.Fd ? short.MinValue : -300, profile.Fd ? short.MaxValue : 300, "前馈");
                if (profile.Fd)
                {
                    CheckCiH408Gain(kp, "KP");
                    CheckCiH408Gain(kd, "KD");
                    CheckStep(feedForward, 1, "前馈", "1");
                }
            }
            Check(target, -bound, bound, "参考值");
            if (mode == MotionMode.Position) Check(speedLimit, profile.Fd ? 0.001f : 0.1f, profile.MaxSpeed, "位置模式速度上限");
            if (mode == MotionMode.Position || mode == MotionMode.Speed) Check(currentLimit, profile.Fd ? 0.001f : 0.1f, profile.MaxCurrent, "Iq 参考限幅");
            if (!profile.Fd)
            {
                if (mode == MotionMode.Position) CheckStep(speedLimit, 10, "速度上限", "0.1 rpm");
                if (mode == MotionMode.Speed || mode == MotionMode.Position) CheckStep(currentLimit, 10, "Iq 限幅", "0.1 A");
                if (mode == MotionMode.Current) CheckStep(target, 100, "Iq 目标", "0.01 A");
            }
            if (frequencyHz != 20 && frequencyHz != 25 && frequencyHz != 50 && frequencyHz != 100 && frequencyHz != 200)
                throw new ArgumentException("发送频率请选择 20、25、50、100 或 200 Hz。");
            if (double.IsNaN(duration) || double.IsInfinity(duration) || duration < 0 || duration > 3600)
                throw new ArgumentException("运行时长必须为 0～3600 秒，0 表示持续运行。");
            JointId = id; Mode = mode; Target = target; SpeedLimit = speedLimit;
            CurrentLimit = currentLimit; DurationSeconds = duration;
            waveform.Validate(mode, frequencyHz);
            FrequencyHz = frequencyHz; Waveform = waveform;
            Kp = kp; Kd = kd; HybridSpeed = hybridSpeed; FeedForward = feedForward;
        }

        static void CheckCiH408Gain(float value, string name)
        {
            double scaled = (double)value * CiH408GainScale;
            if (value == (float)(Math.Round(scaled) / CiH408GainScale)) return;
            throw new CiH408GainPrecisionException(string.Format(CultureInfo.InvariantCulture,
                "{0} {1:G7} 无法用 CiH408 的 0.1 步进发送。相邻可编码值为 {2:0.#} 和 {3:0.#}。",
                name, value, Math.Floor(scaled) / CiH408GainScale, Math.Ceiling(scaled) / CiH408GainScale));
        }

        static void CheckStep(float value, int scale, string name, string step)
        { if (Math.Abs(value * scale - Math.Round(value * scale)) > 0.0001) throw new ArgumentException(name + "须为 " + step + " 的整数倍。"); }

        static void Check(float value, float min, float max, string name)
        {
            if (!Protocol.IsFinite(value) || value < min || value > max)
                throw new ArgumentException(name + "超出范围（" + min.ToString(CultureInfo.InvariantCulture) +
                    "～" + max.ToString(CultureInfo.InvariantCulture) + "）。");
        }

        public int FirmwareMode { get { return DeviceMode(Mode); } }
        internal static int DeviceMode(MotionMode mode)
        { return mode == MotionMode.Hybrid ? 2 : mode == MotionMode.Speed ? 4 : mode == MotionMode.Position ? 3 : 5; }
        public bool SameReferences(MotionCommand other)
        {
            return other != null && Profile == other.Profile && JointId == other.JointId && Mode == other.Mode && Target == other.Target &&
                Waveform.Equals(other.Waveform) &&
                (Mode != MotionMode.Hybrid || (Kp == other.Kp && Kd == other.Kd && HybridSpeed == other.HybridSpeed && FeedForward == other.FeedForward)) &&
                (Mode == MotionMode.Current || Mode == MotionMode.Hybrid || CurrentLimit == other.CurrentLimit) &&
                (Mode != MotionMode.Position || SpeedLimit == other.SpeedLimit);
        }
        public string TargetText
        {
            get { return (Mode == MotionMode.Position || Mode == MotionMode.Hybrid ? "位置 " : Mode == MotionMode.Speed ? "速度 " : "电流 ") +
                Target.ToString("G7", CultureInfo.InvariantCulture) + (Mode == MotionMode.Position || Mode == MotionMode.Hybrid ? " °" : Mode == MotionMode.Speed ? " rpm" : " A"); }
        }
        public string ReferenceText
        {
            get { if (Mode == MotionMode.Hybrid) return TargetText + "，速度 " + HybridSpeed.ToString("G7", CultureInfo.InvariantCulture) + " rpm";
                return TargetText + (Mode == MotionMode.Position ? "，输出轴限速 " + SpeedLimit.ToString("G7", CultureInfo.InvariantCulture) + " rpm" : "") +
                (Mode != MotionMode.Current ? "，Iq 限幅 " + CurrentLimit.ToString("G7", CultureInfo.InvariantCulture) + " A" : ""); }
        }

        internal MotionCommand AtTarget(float target)
        {
            return new MotionCommand(JointId, Mode, target, SpeedLimit, CurrentLimit, DurationSeconds,
                FrequencyHz, Profile, Kp, Kd, HybridSpeed, FeedForward);
        }

        public CanFrame Frame(byte sequence)
        {
            if (!Profile.Fd) return ClassicProtocol.Motion(this);
            if (Mode == MotionMode.Hybrid)
            {
                byte[] mixed = new byte[16]; mixed[0] = 0x11;
                Protocol.Write16(mixed, 1, (int)Math.Round((double)Kp * CiH408GainScale));
                Protocol.Write16(mixed, 3, (int)Math.Round((double)Kd * CiH408GainScale));
                Protocol.WriteFloat(mixed, 5, Target);
                Protocol.WriteFloat(mixed, 9, HybridSpeed);
                Protocol.Write16(mixed, 13, (int)FeedForward);
                mixed[15] = sequence;
                return new CanFrame(JointId, mixed, true, false);
            }
            byte[] data = new byte[Mode == MotionMode.Speed ? 12 : Mode == MotionMode.Position ? 16 : 6];
            data[0] = Mode == MotionMode.Speed ? (byte)0x13 : Mode == MotionMode.Position ? (byte)0x12 : (byte)0x14;
            Protocol.WriteFloat(data, 1, Target);
            if (Mode == MotionMode.Speed)
            {
                Protocol.WriteFloat(data, 5, CurrentLimit); data[9] = sequence;
            }
            else if (Mode == MotionMode.Position)
            {
                Protocol.WriteFloat(data, 5, SpeedLimit);
                Protocol.WriteFloat(data, 9, CurrentLimit); data[13] = sequence;
            }
            else data[5] = sequence;
            return new CanFrame(JointId, data, true, false);
        }
    }

    public sealed class CanFrame
    {
        public readonly int Id;
        public readonly byte[] Data;
        public readonly bool Fd, Brs;
        public CanFrame(int id, byte[] data, bool fd, bool brs)
        {
            if (id < 0 || id > 0x7FF || data == null) throw new ArgumentException("无效 CAN 帧。");
            Protocol.LengthToDlc(data.Length);
            if ((!fd && data.Length > 8) || (brs && !fd)) throw new ArgumentException("无效帧格式。");
            Id = id; Data = (byte[])data.Clone(); Fd = fd; Brs = brs;
        }
        public string ToSlcan()
        {
            return (Fd ? (Brs ? "b" : "d") : "t") + Id.ToString("X3") +
                Protocol.LengthToDlc(Data.Length).ToString("X1") + Protocol.Hex(Data, false);
        }
        public string Description
        {
            get { return "CAN ID=0x" + Id.ToString("X3") + " | 标准帧 | " +
                (Fd ? "CAN FD" : "CAN") + " | BRS=" + (Brs ? "1" : "0") +
                " | " + Data.Length + " 字节 | DLC=0x" + Protocol.LengthToDlc(Data.Length).ToString("X1") +
                "\r\n数据: " + Protocol.Hex(Data, true); }
        }
        public string LogDescription { get { return Description.Replace("\r\n", " | "); } }
    }

    public sealed class Feedback
    {
        public MotorProfile Profile = MotorProfile.CiH408;
        public bool HasTemperature = true;
        public int JointId, Mode, Errors;
        public float Position, Speed, Iq;
        public float MotorTemperature, MosTemperature;
        // 125P/100P snapshots send a constant; 60P uses sampled bus voltage; 40H has no voltage field.
        public float ProtocolVoltage;
        public bool Finite { get { return Protocol.IsFinite(Position) && Protocol.IsFinite(Speed) && Protocol.IsFinite(Iq); } }
        // CiH408 modes 2–5 are motion feedback. 0 and 1 are stop/enable markers.
        internal bool IsMotionSample
        { get { return Finite && (Profile.Fd ? Mode >= 2 && Mode <= 5 : Mode == -1); } }
        public static Feedback Decode(CanFrame frame)
        { return Decode(frame, MotorProfile.CiH408); }
        public static Feedback Decode(CanFrame frame, MotorProfile profile)
        {
            if (!profile.Fd) return ClassicProtocol.Decode(frame, profile);
            if (!frame.Fd) return null;
            if (frame.Data.Length != 16 || frame.Data[0] != 0x80) return null;
            byte[] d = frame.Data;
            int word = (d[11] << 8) | d[12];
            if (word >= 32768) word -= 65536;
            return new Feedback { Profile = profile, JointId = frame.Id, Mode = d[1] >> 4, Errors = ((d[1] & 15) << 8) | d[2],
                Position = Protocol.ReadFloat(d, 3), Speed = Protocol.ReadFloat(d, 7), Iq = word / 100f,
                MotorTemperature = d[13] - 50, MosTemperature = d[14] - 50, ProtocolVoltage = d[15] / 2f };
        }
        public string ModeName
        {
            get { switch (Mode) { case -1: return "未知（无状态字段）"; case 0: return "停止标记"; case 1: return "使能标记";
                case 2: return "力位混合模式"; case 3: return "位置模式"; case 4: return "速度模式"; case 5: return "电流模式";
                default: return "未知模式 " + Mode; } }
        }
        public string ErrorText
        {
            get
            {
                if (!Profile.Fd) return ClassicProtocol.ErrorText(Errors);
                if (Errors == 0) return "0x000 · 无故障";
                var names = new List<string>();
                int known = 0;
                int[] bits = { 11, 10, 9, 8, 7, 6, 5, 4 };
                string[] labels = { "指令超限", "母线过压", "母线欠压", "MOS 过温", "电机过温", "堵转", "过流", "编码器数据错误" };
                for (int i = 0; i < bits.Length; i++)
                    if ((Errors & (1 << bits[i])) != 0) { names.Add(labels[i]); known |= 1 << bits[i]; }
                if ((Errors & ~known) != 0) names.Add("其他故障位");
                return "0x" + Errors.ToString("X3") + " · " + string.Join(" / ", names.ToArray());
            }
        }
    }

    public static class Protocol
    {
        static readonly int[] Lengths = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12, 16, 20, 24, 32, 48, 64 };
        public static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        public static int LengthToDlc(int length)
        {
            int index = Array.IndexOf(Lengths, length);
            if (index < 0) throw new ArgumentException("CAN FD 长度必须为 0～8、12、16、20、24、32、48、64。");
            return index;
        }
        public static string Hex(byte[] data, bool spaces)
        { return data.Length == 0 ? (spaces ? "（无数据）" : "") : spaces ? "0x" + BitConverter.ToString(data).Replace("-", " 0x") : BitConverter.ToString(data).Replace("-", ""); }
        internal static uint Read32(byte[] buffer, int offset)
        { return (uint)buffer[offset] << 24 | (uint)buffer[offset + 1] << 16 | (uint)buffer[offset + 2] << 8 | buffer[offset + 3]; }

        internal static void Write16(byte[] buffer, int offset, int value)
        { buffer[offset] = (byte)(value >> 8); buffer[offset + 1] = (byte)value; }
        public static void WriteFloat(byte[] buffer, int offset, float value)
        {
            byte[] data = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian) Array.Reverse(data);
            Array.Copy(data, 0, buffer, offset, 4);
        }
        public static float ReadFloat(byte[] buffer, int offset)
        {
            byte[] data = new byte[4]; Array.Copy(buffer, offset, data, 0, 4);
            if (BitConverter.IsLittleEndian) Array.Reverse(data);
            return BitConverter.ToSingle(data, 0);
        }
        public static CanFrame Enable(int id, bool enabled)
        { return new CanFrame(id, new byte[] { 0x10, enabled ? (byte)1 : (byte)0 }, true, false); }
        public static CanFrame QueryStatus(int id) { return new CanFrame(id, new byte[] { 0x17 }, true, false); }
        public static CanFrame QueryId() { return new CanFrame(0, new byte[8], true, false); }

        public static bool TryParse(string line, out CanFrame frame)
        {
            frame = null;
            if (string.IsNullOrEmpty(line) || line.Length < 5 || (line[0] != 'd' && line[0] != 'b' && line[0] != 't')) return false;
            for (int i = 1; i < line.Length; i++)
                if (!((line[i] >= '0' && line[i] <= '9') || (line[i] >= 'a' && line[i] <= 'f') || (line[i] >= 'A' && line[i] <= 'F'))) return false;
            int id, dlc;
            if (!int.TryParse(line.Substring(1, 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id) || id > 0x7FF ||
                !int.TryParse(line.Substring(4, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out dlc)) return false;
            bool fd = line[0] != 't';
            if (!fd && dlc > 8) return false;
            int length = Lengths[dlc];
            int expected = 5 + length * 2;
            if (line.Length != expected && line.Length != expected + 4) return false;
            if (line.Length == expected + 4)
            {
                int timestamp;
                if (!int.TryParse(line.Substring(expected), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out timestamp)) return false;
            }
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
                if (!byte.TryParse(line.Substring(5 + i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i])) return false;
            frame = new CanFrame(id, bytes, fd, line[0] == 'b'); return true;
        }
    }

    public sealed class SlcanFramer
    {
        readonly StringBuilder pending = new StringBuilder();
        bool overflow;
        public IEnumerable<string> Feed(string chunk)
        {
            foreach (char c in chunk)
            {
                if (c == '\a') { pending.Clear(); overflow = false; yield return "\a"; }
                else if (c == '\r')
                {
                    if (!overflow) yield return pending.ToString();
                    pending.Clear(); overflow = false;
                }
                else if (c != '\n' && !overflow)
                {
                    if (pending.Length >= 1024) { pending.Clear(); overflow = true; }
                    else pending.Append(c);
                }
            }
        }
    }
}
