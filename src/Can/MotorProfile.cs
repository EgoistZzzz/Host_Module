using System;

namespace MotorHost
{
    // Protocol limits bound encoding. The control UI also applies configured software limits.
    public sealed class MotorProfile
    {
        public static readonly MotorProfile CiH408 = new MotorProfile("CiH408 · CAN FD", true, 1000, 360, 327.67f, 50);
        public static readonly MotorProfile Can20B = new MotorProfile("CAN 2.0B · E V1.2", false, 200.5f, 359, 200, 200);
        public static readonly MotorProfile Can20BPlanetary = new MotorProfile(Can20B.Name, false,
            Can20B.MaxSpeed, Can20B.MaxPosition, Can20B.MaxCurrent, Can20B.DefaultFrequency, true);
        public static MotorProfile[] All { get { return new[] { CiH408, Can20B }; } }
        public readonly bool Fd, PlanetaryFeedback;
        public readonly string Name;
        public readonly int DefaultFrequency;
        public readonly float MaxSpeed, MaxPosition, MaxCurrent;
        public const float ClassicSpeedSlew = 10; // Host policy: output rpm/s, not a device guarantee.

        MotorProfile(string name, bool fd, float speed, float position, float current, int frequency, bool planetaryFeedback = false)
        {
            Name = name; Fd = fd; MaxSpeed = speed; MaxPosition = position;
            MaxCurrent = current; DefaultFrequency = frequency; PlanetaryFeedback = planetaryFeedback;
        }

        public CanConnectionSettings DefaultSettings
        { get { return new CanConnectionSettings(1000000, 5000000, 1000000, false, this); } }
        public override string ToString() { return Fd ? Name : "CAN 2.0B"; }
    }

    public sealed class TemperatureReading
    {
        public int JointId, Error;
        public float Motor, Mos;
    }

    public static class ClassicProtocol
    {
        public static CanFrame Motion(MotionCommand command)
        {
            byte[] d = new byte[8];
            if (command.Mode == MotionMode.Hybrid)
            {
                int kp = Quantize(command.Kp, 0, 2000, 4095), kd = Quantize(command.Kd, 0, 300, 511);
                int position = Quantize(command.Target * Math.PI / 180, -6.28, 6.28, 65535);
                int speed = Quantize(command.HybridSpeed * Math.PI / 30, -21, 21, 4095);
                int torque = Quantize(command.FeedForward, -300, 300, 4095);
                ulong word = ((ulong)kp << 49) | ((ulong)kd << 40) | ((ulong)position << 24) | ((ulong)speed << 12) | (uint)torque;
                for (int i = 7; i >= 0; i--) { d[i] = (byte)word; word >>= 8; }
            }
            else if (command.Mode == MotionMode.Position)
            {
                uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(command.Target), 0);
                ulong word = (1UL << 61) | ((ulong)bits << 29) |
                    ((ulong)Math.Round(command.SpeedLimit * 10) << 14) | ((ulong)Math.Round(command.CurrentLimit * 10) << 2) | 1UL;
                for (int i = 7; i >= 0; i--) { d[i] = (byte)word; word >>= 8; }
            }
            else if (command.Mode == MotionMode.Speed)
            {
                d[0] = 0x41; Protocol.WriteFloat(d, 1, command.Target);
                int current = (int)Math.Round(command.CurrentLimit * 10);
                d[5] = (byte)(current >> 8); d[6] = (byte)current; d[7] = 0xFF;
            }
            else
            {
                d[0] = 0x61; short current = (short)Math.Round(command.Target * 100);
                d[1] = (byte)(current >> 8); d[2] = (byte)current;
            }
            return new CanFrame(command.JointId, d, false, false);
        }
        internal static int Quantize(double value, double min, double max, int top)
        { return (int)Math.Max(0, Math.Min(top, (value - min) * top / (max - min))); }

        public static Feedback Decode(CanFrame frame, MotorProfile profile)
        {
            byte[] d = frame.Data;
            if (frame.Fd || d.Length != 8 || d[0] >> 5 != 1 || frame.Id < 1 || frame.Id > 255) return null;
            if (profile.PlanetaryFeedback)
                return new Feedback { Profile = profile, JointId = frame.Id, Mode = -1, Errors = d[0] & 31,
                    Position = (float)(Expand((d[1] << 8) | d[2], 6.28, 65535) * 180 / Math.PI),
                    Speed = (float)(Expand((d[3] << 4) | (d[4] >> 4), 21, 4095) * 30 / Math.PI),
                    Iq = (float)Expand(((d[4] & 15) << 8) | d[5], 200, 4095),
                    MotorTemperature = (d[6] - 50) / 2f, MosTemperature = (d[7] - 50) / 2f, ProtocolVoltage = float.NaN };
            return new Feedback { Profile = profile, JointId = frame.Id, Mode = -1, Errors = d[0] & 31,
                Position = (float)(Expand((d[1] << 16) | (d[2] << 8) | d[3], 6.28, 16777215) * 180 / Math.PI),
                Speed = (float)(Expand((d[4] << 8) | d[5], 21, 65535) * 60 / (2 * Math.PI)),
                Iq = (float)Expand((d[6] << 8) | d[7], 200, 65535), ProtocolVoltage = float.NaN, HasTemperature = false };
        }
        static double Expand(int raw, double bound, int max) { return raw * (2 * bound) / max - bound; }
        public static TemperatureReading DecodeTemperature(CanFrame frame)
        {
            byte[] d = frame.Data;
            if (frame.Fd || d.Length != 8 || d[0] >> 5 != 5 || d[1] != 0x0A) return null;
            return new TemperatureReading { JointId = frame.Id, Error = d[0] & 31,
                Motor = (((d[2] << 8) | d[3]) - 50) / 2f, Mos = (((d[4] << 8) | d[5]) - 50) / 2f };
        }
        public static string ErrorText(int error)
        {
            string[] names = { "无故障", "电机过温", "过流", "母线欠压", "MOS 过温", "堵转", "母线过压", "缺相", "编码器错误" };
            return "错误码 " + error + " · " + (error >= 0 && error < names.Length ? names[error] : "未知错误");
        }
    }
}
