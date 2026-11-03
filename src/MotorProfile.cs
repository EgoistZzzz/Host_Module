using System;

namespace MotorHost
{
    // Profiles bind wire format and software limits to the reviewed firmware snapshot.
    // These are not mechanical travel/load ratings or evidence of a board's installed version.
    public sealed class MotorProfile
    {
        public static readonly MotorProfile P125 = new MotorProfile("125P", true, false, 25, 100, 360, 150, 150, 50);
        public static readonly MotorProfile P100 = new MotorProfile("100P", true, false, 24, 150, 360, 86, 86, 50);
        public static readonly MotorProfile P60 = new MotorProfile("60P", true, false, 36, 125, 360, 25.4f, 25.4f, 50);
        // Stay inside the feedback +/-6.28 rad mapping and the PI/quantization limits.
        public static readonly MotorProfile H40 = new MotorProfile("40H", false, false, 101, 61.1f, 359, 2.88f, 2.8f, 200);
        public static MotorProfile[] All { get { return new MotorProfile[] { P125, P100, P60, H40 }; } }
        public readonly string Name;
        public readonly bool Fd, DefaultBrs;
        public readonly int Ratio, DefaultFrequency;
        public readonly float MaxSpeed, MaxPosition, MaxCurrent, MaxCurrentLimit;
        public const float ClassicSpeedSlew = 10; // Host policy: output rpm/s, not a device guarantee.
        MotorProfile(string name, bool fd, bool brs, int ratio, float speed, float position, float current, float limit, int frequency)
        { Name = name; Fd = fd; DefaultBrs = brs; Ratio = ratio; MaxSpeed = speed; MaxPosition = position;
            MaxCurrent = current; MaxCurrentLimit = limit; DefaultFrequency = frequency; }
        public CanConnectionSettings DefaultSettings
        { get { return new CanConnectionSettings(1000000, 5000000, 1000000, DefaultBrs, this); } }
        public override string ToString() { return Name + (Fd ? " · CAN FD" : " · CAN 2.0"); }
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
            if (command.Mode == MotionMode.Position)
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
                d[5] = (byte)(current >> 8); d[6] = (byte)current; d[7] = 50;
            }
            else
            {
                d[0] = 0x61; short current = (short)Math.Round(command.Target * 100);
                d[1] = (byte)(current >> 8); d[2] = (byte)current;
            }
            return new CanFrame(command.JointId, d, false, false);
        }
        public static Feedback Decode(CanFrame frame)
        {
            byte[] d = frame.Data;
            if (frame.Fd || d.Length != 8 || d[0] >> 5 != 1 || frame.Id < 1 || frame.Id > 255) return null;
            return new Feedback { Profile = MotorProfile.H40, JointId = frame.Id, Mode = -1, Errors = d[0] & 31,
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
            string[] names = { "无故障", "电机过温", "过流", "母线欠压", "MOS 过温", "堵转（待验证）", "母线过压", "缺相（待验证）", "编码器错误（待验证）" };
            return "错误码 " + error + " · " + (error >= 0 && error < names.Length ? names[error] : "未知错误");
        }
    }
}
