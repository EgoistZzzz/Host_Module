using System;
using System.Globalization;

namespace MotorHost
{
    public enum SettingKind { QueryId, QueryMcuId, ChangeId, SetZero, QueryVersion, ResetId, FanOn, FanOff, QueryStatus, QueryPosition }

    public sealed class SettingCommand
    {
        internal const int VersionIdBase = 0x400;

        public readonly SettingKind Kind;
        public readonly int JointId, NewId;
        public readonly MotorProfile Profile;
        public readonly bool ManualStopConfirmed;
        public SettingCommand(SettingKind kind, int id, int newId)
            : this(kind, id, newId, MotorProfile.CiH408, false) { }
        public SettingCommand(SettingKind kind, int id, int newId, MotorProfile profile, bool manualStopConfirmed = false)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            Profile = profile; ManualStopConfirmed = manualStopConfirmed;
            if (!Enum.IsDefined(typeof(SettingKind), kind) || id < 1 || id > 255 || newId < 1 || newId > 255)
                throw new ArgumentException("关节 ID 必须为 1～255。");
            if (kind == SettingKind.ChangeId && id == newId) throw new ArgumentException("新 ID 与当前 ID 相同。");
            Kind = kind; JointId = id; NewId = newId;
        }
        public bool Supported
        {
            get
            {
                if (Kind == SettingKind.QueryVersion) return true;
                if (Kind == SettingKind.QueryMcuId || Kind == SettingKind.QueryStatus) return Profile.Fd;
                if (Kind == SettingKind.QueryPosition) return !Profile.Fd;
                return Kind == SettingKind.QueryId || Kind == SettingKind.ChangeId || Kind == SettingKind.SetZero;
            }
        }
        public bool WritesFlash { get { return Kind == SettingKind.ChangeId || Kind == SettingKind.SetZero; } }
        public string Name
        {
            get { return new string[] { "查询关节 ID", "查询 MCUID", "修改关节 ID", "设置当前位置为零点",
                "查询版本号", "广播重置 ID", "启动风扇", "停止风扇", "查询当前状态", "查询当前位置" }[(int)Kind]; }
        }
        public string Hint
        {
            get
            {
                if (!Profile.Fd)
                {
                    if (Kind == SettingKind.QueryId) return "仅连接单个关节；查询使用 0x7FF，不发送控制帧。";
                    if (Kind == SettingKind.QueryMcuId) return "E V1.2 未定义 MCUID 查询。";
                    if (Kind == SettingKind.SetZero) return "仅单设备、人工确认停机后执行一次；返回 03 也不保证 Flash 校验成功，00 仍可能已改零点。";
                    if (Kind == SettingKind.ChangeId) return "仅单设备、人工确认停机后执行；成功候选后单次查询新 ID，不自动重写 Flash。";
                }
                switch (Kind)
                {
                    case SettingKind.QueryId: return "查询总线上的关节 ID。可能有多个应答，请在上方 ID 输入框选择目标。";
                    case SettingKind.QueryMcuId: return "读取芯片的唯一标识，用于识别和记录设备。";
                    case SettingKind.ChangeId: return "修改后保存在设备中。收到新 ID 的应答后，上位机才更新目标 ID；超时不自动重发。";
                    case SettingKind.SetZero: return "将当前输出轴位置保存为零点，重新上电仍生效。重复设置同一位置时，设备可能返回失败。";
                    case SettingKind.ResetId: return "当前固件的广播重置判断条件异常，指令无法生效。仅预览，不发送。";
                    case SettingKind.QueryVersion: return "读取目标关节的固件版本。设备固件需支持版本查询。";
                    case SettingKind.QueryStatus: return "使用 0x17 读取当前反馈。";
                    case SettingKind.QueryPosition: return "使用 E0 01 读取输出轴当前位置。";
                    default: return "当前固件未实现 0x04 风扇指令，风扇由温度逻辑自动控制。仅预览，不发送。";
                }
            }
        }
        public CanFrame Frame()
        {
            if (!Profile.Fd)
            {
                if (!Supported) throw new ArgumentException("E V1.2 不支持此设置。");
                byte[] d = new byte[8];
                if (Kind == SettingKind.QueryVersion)
                    return new CanFrame(VersionIdBase + JointId, new byte[] { 1, 255, 255, 255, 255, 255, 255, 255 }, false, false);
                if (Kind == SettingKind.QueryPosition) { d[0] = 0xE0; d[1] = 1; return new CanFrame(JointId, d, false, false); }
                if (Kind == SettingKind.QueryId) { d[0] = d[1] = 0xFF; d[3] = 0x82; }
                else { d[0] = (byte)(JointId >> 8); d[1] = (byte)JointId; d[3] = Kind == SettingKind.ChangeId ? (byte)4 : (byte)3;
                    if (Kind == SettingKind.ChangeId) { d[4] = (byte)(NewId >> 8); d[5] = (byte)NewId; } }
                return new CanFrame(0x7FF, d, false, false);
            }
            switch (Kind)
            {
                case SettingKind.QueryId: return Protocol.QueryId();
                case SettingKind.QueryMcuId: return new CanFrame(JointId, new byte[] { 0x05 }, true, false);
                case SettingKind.ChangeId: return new CanFrame(JointId, new byte[] { 0x02, (byte)JointId, (byte)NewId }, true, false);
                case SettingKind.SetZero: return new CanFrame(JointId, new byte[] { 0x03 }, true, false);
                case SettingKind.ResetId: return new CanFrame(0, new byte[] { 0x01, 0xD5, 0xA3, 0xF1, 0xE8, 0xC2, 0xB7, 0x34 }, true, false);
                case SettingKind.QueryVersion: return new CanFrame(VersionIdBase + JointId, new byte[] { 0x01 }, true, false);
                case SettingKind.QueryStatus: return new CanFrame(JointId, new byte[] { 0x17 }, true, false);
                default: return new CanFrame(JointId, new byte[] { 0x04, Kind == SettingKind.FanOn ? (byte)1 : (byte)0 }, true, false);
            }
        }
        public bool Matches(CanFrame f)
        {
            byte[] d = f.Data;
            if (f.Fd != Profile.Fd) return false;
            if (Kind == SettingKind.QueryVersion) return f.Id == VersionIdBase + JointId && IsVersionReply(f);
            if (Kind == SettingKind.QueryStatus) return f.Id == JointId && Feedback.Decode(f, Profile) != null;
            if (Kind == SettingKind.QueryPosition) return f.Id == JointId && d.Length == 8 && d[0] >> 5 == 5 && d[1] == 1 && (d[2] & 0x80) == 0;
            if (!Profile.Fd)
            {
                if (f.Id != 0x7FF || d.Length != 8 || d[2] != 1) return false;
                if (Kind == SettingKind.QueryId) return d[0] == 0xFF && d[1] == 0xFF && d[3] == 0 && d[4] > 0;
                if (Kind == SettingKind.ChangeId) return d[0] == 0 && d[1] == NewId && d[3] == 4;
                if (Kind == SettingKind.SetZero) return d[0] == 0 && d[1] == JointId && (d[3] == 1 || d[3] == 3 || d[3] == 0);
                return false;
            }
            switch (Kind)
            {
                case SettingKind.QueryId: return f.Id == 0 && d.Length == 2 && d[0] == 0x80 && d[1] > 0;
                case SettingKind.QueryMcuId: return f.Id == JointId && d.Length == 16 && d[0] == 0x85;
                case SettingKind.ChangeId: return f.Id == NewId && d.Length == 3 && d[0] == 0x82 && d[1] == JointId && d[2] == NewId;
                case SettingKind.SetZero: return f.Id == JointId && d.Length == 6 && d[0] == 0x83 && d[1] <= 1 && Protocol.IsFinite(Protocol.ReadFloat(d, 2));
                default: return false;
            }
        }
        internal static bool IsVersionReply(CanFrame frame)
        {
            return frame.Id > VersionIdBase && frame.Id <= VersionIdBase + 255 &&
                frame.Data.Length == (frame.Fd ? 5 : 8) && frame.Data[0] == 0x81;
        }
    }

    public sealed class SettingResult
    {
        public SettingKind Kind;
        public bool Success;
        public int NewId;
        public string Text;
    }

    public static class ReplyText
    {
        static string N(float value) { return value.ToString("0.######", CultureInfo.InvariantCulture); }
        static float S16(byte[] d, int i) { return (short)((d[i] << 8) | d[i + 1]) / 100f; }
        public static string Describe(CanFrame f)
        {
            byte[] d = f.Data;
            if (d.Length == 0) return "";
            if (!f.Fd && d.Length == 8 && d[0] >> 5 == 5 && d[1] == 1 && (d[2] & 0x80) == 0)
            {
                uint raw = Protocol.Read32(d, 2);
                return "当前位置 " + N((float)((raw * 12.56 / 2147483647 - 6.28) * 180 / Math.PI)) + " °；" + ClassicProtocol.ErrorText(d[0] & 31);
            }
            switch (d[0])
            {
                case 0x80: return f.Id == 0 && d.Length == 2 ? "发现关节 ID=" + d[1] + "（0x" + d[1].ToString("X2") + "）" : "";
                case 0x81:
                    return SettingCommand.IsVersionReply(f)
                        ? "关节 " + (f.Id - SettingCommand.VersionIdBase) + " 固件版本：" + BitConverter.ToString(d, 1, 4).Replace('-', '.')
                        : "";
                case 0x82: return d.Length == 3 ? "ID 修改应答：" + d[1] + " → " + d[2] : "";
                case 0x83: return d.Length == 6 ? "零点设置" + (d[1] == 1 ? "成功" : "失败") + "；存储零点=" + N(Protocol.ReadFloat(d, 2)) + " °" : "";
                case 0x85:
                    if (d.Length != 16) return "";
                    byte[] uid = new byte[12]; Array.Copy(d, 1, uid, 0, 12);
                    return "MCUID（96 位）: " + Protocol.Hex(uid, true);
                case 0x90: return d.Length == 2 ? (d[1] == 1 ? "使能应答" : d[1] == 0 ? "停止应答" : "未知启停应答") : "";
                case 0xA0: return d.Length == 2 && d[1] <= 5 ? "返回帧切换应答：类型 " + d[1] : "";
                case 0xA1:
                    if (d.Length != 16) return "";
                    return "测试帧 1\r\n目标 / 当前角度: " + N(S16(d, 1)) + " / " + N(S16(d, 3)) + " °\r\n目标 / 当前速度: " + N(S16(d, 5)) + " / " + N(S16(d, 7)) +
                        " rpm\r\n目标 / 当前电流: " + N(S16(d, 9)) + " / " + N(S16(d, 11)) + " A\r\n力矩系数: " + N(((d[13] << 8) | d[14]) / 100f) + "；前馈力矩: " + (sbyte)d[15];
                case 0xA2:
                    if (d.Length != 16) return "";
                    return "测试帧 2\r\n目标电流: " + N(S16(d, 1)) + " A\r\n当前电流: " + N(Protocol.ReadFloat(d, 3)) + " A\r\n电机 / MOS 温度: " + N(Protocol.ReadFloat(d, 7)) + " / " + N(Protocol.ReadFloat(d, 11)) + " °C\r\n回传序号: 0x" + d[15].ToString("X2");
                case 0xA3:
                    if (d.Length != 16) return "";
                    return "测试帧 3\r\n关节零点: " + N(Protocol.ReadFloat(d, 1)) + " °\r\n电机绝对位置: " + N(Protocol.ReadFloat(d, 5)) + " °\r\n减速器绝对位置: " + N(Protocol.ReadFloat(d, 9)) + " °";
                case 0xA5:
                    if (!f.Fd || d.Length != 16) return "";
                    return "测试帧 5 · 上次 " + Protocol.Read32(d, 1) + "." + ((d[5] << 8) | d[6]).ToString("D3") +
                        " s，本次 " + Protocol.Read32(d, 7) + "." + ((d[11] << 8) | d[12]).ToString("D3") + " s";
                case 0xA4:
                    return d.Length == 4 ? "测试帧 4\r\n减速比: " + d[1] + "\r\nI_Gain（原始 uint16）: " + ((d[2] << 8) | d[3]) : "";
                default: return "";
            }
        }
        public static CanFrame SelectTestFrame(int id, int type)
        {
            if (id < 1 || id > 255 || type < 0 || type > 5) throw new ArgumentException("返回帧类型必须为 0～5，ID 为 1～255。");
            return new CanFrame(id, new byte[] { 0x20, (byte)type }, true, false);
        }
        public static string TestSchema(int type)
        {
            switch (type)
            {
                case 0: return "默认帧 0x80 · 16 字节：模式/故障、位置、速度、Iq、温度、电压。当前固件固定返回此帧；模式编号按固件解释。";
                case 1: return "测试帧 1 · 0xA1 · 16 字节：目标/实际位置、速度、电流均为 int16÷100；力矩系数 uint16÷100；前馈力矩 int8。";
                case 2: return "测试帧 2 · 0xA2 · 16 字节：目标电流 int16÷100；实际电流、电机/MOS 温度 float；回传序号 uint8。";
                case 3: return "测试帧 3 · 0xA3 · 13 字节逻辑数据，FD 补齐至 16：零点、电机绝对位置、减速器绝对位置，均为 float。";
                case 5: return "测试帧 5 · 0xA5 · 13 字节有效数据：上次和本次报文时间，各为 uint32 秒 + uint16 毫秒。";
                default: return "测试帧 4 · 0xA4 · 4 字节：减速比 uint8、I_Gain uint16。文档未定义 I_Gain 缩放，显示原值。";
            }
        }
        // Offline samples are never sent and never counted as device feedback.
        public static CanFrame TestExample(int id, int type)
        {
            if (type < 0 || type > 5) throw new ArgumentException("返回帧类型必须为 0～5。");
            byte[] d = new byte[type == 4 ? 4 : 16];
            d[0] = type == 0 ? (byte)0x80 : (byte)(0xA0 + type);
            if (type == 0) { d[1] = 0x40; Protocol.WriteFloat(d, 3, -20); Protocol.WriteFloat(d, 7, 1); d[12] = 50; d[13] = 76; d[14] = 77; d[15] = 96; }
            if (type == 1) { d[1] = 0xFC; d[2] = 0x18; d[3] = 0xF8; d[4] = 0x30; d[6] = 100; d[8] = 100; d[10] = 100; d[12] = 50; d[14] = 25; d[15] = 0xFF; }
            if (type == 2) { d[1] = 0xFF; d[2] = 0xCE; Protocol.WriteFloat(d, 3, -.25f); Protocol.WriteFloat(d, 7, 26.5f); Protocol.WriteFloat(d, 11, 27.5f); d[15] = 7; }
            if (type == 3) { Protocol.WriteFloat(d, 1, 12.5f); Protocol.WriteFloat(d, 5, 180); Protocol.WriteFloat(d, 9, 192.5f); }
            if (type == 4) { d[1] = 25; d[2] = 0x12; d[3] = 0x34; }
            if (type == 5) { d[4] = d[10] = 10; d[6] = 20; d[12] = 40; }
            return new CanFrame(id, d, true, false);
        }
    }
}
