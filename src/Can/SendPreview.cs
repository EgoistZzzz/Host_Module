using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MotorHost
{
    public sealed class PreviewField
    {
        public readonly int FirstByte, Length;
        public readonly string Name, Caption;
        public PreviewField(int firstByte, int length, string name, string caption = null)
        { FirstByte = firstByte; Length = length; Name = name; Caption = caption ?? name; }
        public string Range { get { return "Byte" + FirstByte + (Length > 1 ? "-" + (FirstByte + Length - 1) : ""); } }
        public string Hex(CanFrame frame)
        { var bytes = new byte[Length]; Array.Copy(frame.Data, FirstByte - 1, bytes, 0, Length); return Protocol.Hex(bytes, true); }
    }

    public static class SendPreview
    {
        static string Number(float value) { return value.ToString("G7", CultureInfo.InvariantCulture); }
        public static string CompleteLine(CanFrame frame)
        {
            return "完整数据：" + Protocol.Hex(frame.Data, true);
        }
        public static PreviewField[] Fields(CanFrame frame)
        {
            byte[] data = frame.Data; var fields = new List<PreviewField>();
            if (data.Length == 0) return fields.ToArray();
            if (frame.Id == 0 && data.Length == 8 && Array.TrueForAll(data, delegate(byte b) { return b == 0; }))
                fields.Add(new PreviewField(1, 8, "查询 ID：全零数据"));
            else if (frame.Fd && frame.Id > SettingCommand.VersionIdBase && frame.Id <= SettingCommand.VersionIdBase + 255 &&
                data.Length == 1 && data[0] == 0x01)
                fields.Add(new PreviewField(1, 1, "指令：查询版本号"));
            else if (data[0] == 0x11 && data.Length == 16)
            {
                fields.Add(new PreviewField(1, 1, "力位混合"));
                fields.Add(new PreviewField(2, 2, "KP " + Number(((data[1] << 8) | data[2]) / (float)MotionCommand.CiH408GainScale)));
                fields.Add(new PreviewField(4, 2, "KD " + Number(((data[3] << 8) | data[4]) / (float)MotionCommand.CiH408GainScale)));
                fields.Add(new PreviewField(6, 4, "角度 " + Number(Protocol.ReadFloat(data, 5)) + " °"));
                fields.Add(new PreviewField(10, 4, "速度 " + Number(Protocol.ReadFloat(data, 9)) + " rpm"));
                fields.Add(new PreviewField(14, 2, "有符号前馈"));
                fields.Add(new PreviewField(16, 1, "序号（示例）"));
            }
            else if (data[0] == 0x17 && data.Length == 1)
                fields.Add(new PreviewField(1, 1, "指令：查询当前状态"));
            else if ((data[0] == 0x12 && data.Length == 16) || (data[0] == 0x13 && data.Length == 12) || (data[0] == 0x14 && data.Length == 6))
            {
                bool position = data[0] == 0x12, speed = data[0] == 0x13;
                fields.Add(new PreviewField(1, 1, "指令：" + (position ? "位置" : speed ? "速度" : "电流")));
                fields.Add(new PreviewField(2, 4, (position ? "目标角度 " : speed ? "目标速度 " : "目标 Iq ") +
                    Number(Protocol.ReadFloat(data, 1)) + (position ? " °" : speed ? " rpm" : " A"), position ? "角度(°)" : speed ? "速度(rpm)" : "Iq(A)"));
                if (position) fields.Add(new PreviewField(6, 4, "轴速度上限 " + Number(Protocol.ReadFloat(data, 5)) + " rpm", "限速(rpm)"));
                if (position || speed) fields.Add(new PreviewField(position ? 10 : 6, 4, "Iq 限幅 " +
                    Number(Protocol.ReadFloat(data, position ? 9 : 5)) + " A", "Iq限幅(A)"));
                fields.Add(new PreviewField(position ? 14 : speed ? 10 : 6, 1, "序号（示例）"));
                if (position || speed) fields.Add(new PreviewField(position ? 15 : 11, 2, "补零"));
            }
            else if (data[0] == 0x02 && data.Length == 3)
            {
                fields.Add(new PreviewField(1, 1, "指令：修改 ID"));
                fields.Add(new PreviewField(2, 1, "旧 ID " + data[1])); fields.Add(new PreviewField(3, 1, "新 ID " + data[2]));
            }
            else if (data.Length == 1 && (data[0] == 0x03 || data[0] == 0x05))
                fields.Add(new PreviewField(1, 1, data[0] == 0x03 ? "指令：设置当前位置为零点" : "指令：查询 MCUID"));
            else if (data[0] == 0x10 && data.Length == 2)
            {
                fields.Add(new PreviewField(1, 1, "指令：启动 / 停止"));
                fields.Add(new PreviewField(2, 1, data[1] == 1 ? "使能" : "停止并禁能"));
            }
            else fields.Add(new PreviewField(1, data.Length, "数据"));
            return fields.ToArray();
        }
        public static string Describe(CanFrame frame)
        {
            if (!frame.Fd) return DescribeClassic(frame);
            int effective = frame.Data.Length;
            if (frame.Data.Length == 16 && frame.Data[0] == 0x12) effective = 14;
            if (frame.Data.Length == 12 && frame.Data[0] == 0x13) effective = 10;
            var text = new StringBuilder();
            text.Append("ID 0x").Append(frame.Id.ToString("X3")).Append(" · ")
                .Append(frame.Fd ? "FD" : "CAN").Append(" · BRS ").Append(frame.Brs ? "开启" : "关闭")
                .Append("\r\n").Append(frame.Data.Length).Append(" 字节 · DLC 0x").Append(Protocol.LengthToDlc(frame.Data.Length).ToString("X1"));
            if (effective != frame.Data.Length) text.Append(" · 有效 ").Append(effective);
            text.Append("\r\n");
            foreach (PreviewField field in Fields(frame))
                text.Append(field.Range).Append(" ").Append(field.Caption).Append(field.Length <= 4 ? "  " : "\r\n")
                    .Append(field.Hex(frame)).Append("\r\n");
            return text.ToString().TrimEnd();
        }
        static string DescribeClassic(CanFrame frame)
        {
            string text = "ID 0x" + frame.Id.ToString("X3") + " · CAN 2.0\r\n8 字节 · DLC 0x8\r\n";
            byte[] d = frame.Data;
            if (d.Length != 8) return text + "数据 " + Protocol.Hex(d, true);
            if (frame.Id == 0x7FF)
                text += "Byte0-1 关节 ID / 广播\r\nByte2 收发标志；Byte3 功能\r\nByte4-5 新 ID（修改时）\r\nByte6-7 补零";
            else if (frame.Id > SettingCommand.VersionIdBase && d[0] == 1)
                text += "Byte0 查询版本号\r\nByte1–7 填充 FF";
            else if (d[0] == 0xE0 && d[1] == 1)
                text += "Byte0–1 E0 01 查询当前位置\r\nByte2–7 补零";
            else if (d[0] >> 5 == 0)
                text += "Byte0[7:5] 力位混合\r\n位 60–49 KP；48–40 KD\r\n位 39–24 位置；23–12 速度\r\n位 11–0 前馈扭矩";
            else if (d[0] >> 5 == 1)
                text += "Byte0[7:5] PP 位置模式\r\nByte0[4:0]～Byte4[7:5] 角度(°)\r\nByte4[4:0]～Byte6[7:6] 限速×10\r\nByte6[5:0]～Byte7[7:2] Iq限幅×10\r\nByte7[1:0] 完整反馈=1";
            else if (d[0] == 0x41)
                text += "Byte0 PV / 完整反馈 0x41\r\nByte1-4 速度(rpm) float32\r\nByte5-6 Iq限幅×10\r\nByte7 固定 0xFF";
            else if (d[0] == 0x61)
                text += "Byte0 PC / 完整反馈 0x61\r\nByte1-2 Iq×100 有符号\r\nByte3-7 补零";
            else text += "数据 " + Protocol.Hex(d, true);
            return text;
        }
    }
}
