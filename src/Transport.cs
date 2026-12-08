using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Text;

namespace MotorHost
{
    public interface ICanTransport : IDisposable
    {
        void Open();
        void WriteLine(string line);
        string ReadAvailable();
        void Advance(double nowMs);
    }

    public sealed class SerialTransport : ICanTransport
    {
        readonly SerialPort port;
        public SerialTransport(string name) : this(name, 1000000) { }
        public SerialTransport(string name, int baudRate)
        {
            port = new SerialPort(name, baudRate, Parity.None, 8, StopBits.One);
            port.Handshake = Handshake.None;
            port.DtrEnable = false; port.RtsEnable = false;
            port.ReadTimeout = 50; port.WriteTimeout = 50;
            port.ReadBufferSize = 16384; port.Encoding = Encoding.ASCII;
        }
        public void Open() { port.Open(); port.DiscardInBuffer(); port.DiscardOutBuffer(); }
        public void WriteLine(string line) { port.Write(line + "\r"); }
        public string ReadAvailable() { return port.ReadExisting(); }
        public void Advance(double nowMs) { }
        public void Dispose() { port.Dispose(); }
    }

    // A deliberately separate in-process device: it never enumerates or opens a COM port.
    public sealed class SimulatedTransport : ICanTransport
    {
        readonly MotorProfile profile;
        internal readonly SimulatedFirmware Firmware;
        public SimulatedTransport() : this(MotorProfile.CiH408) { }
        public SimulatedTransport(MotorProfile selectedProfile)
        {
            profile = selectedProfile;
            Firmware = new SimulatedFirmware();
        }
        readonly StringBuilder incoming = new StringBuilder();
        bool opened, channel, enabled;
        float position = -20, speed, target, speedLimit = 1, currentLimit = 1;
        int mode, id = 1;
        double previous = -1;
        double lastControl = double.NegativeInfinity, lastTemperature;
        // Fault injection for offline tests, never connected to physical hardware.
        public bool DropStatus, DropEnableAck, DropStopAck, FailWrites, DropSettingAck;
        public int FaultCode;
        public readonly List<string> TestTrace = new List<string>();
        public bool RecordTrace;

        public void Open() { opened = true; }
        public void Advance(double nowMs)
        {
            double dt = previous < 0 ? 0 : Math.Max(0, (nowMs - previous) / 1000);
            previous = nowMs;
            if (!profile.Fd)
            {
                if (nowMs - lastControl >= 100) enabled = false;
                if (opened && channel && nowMs - lastTemperature >= 1000)
                { lastTemperature = nowMs; Reply(new CanFrame(id, new byte[] { (byte)(0xA0 + FaultCode), 10, 0, 102, 0, 104, 0xCC, 0xDD }, false, false)); }
            }
            if (!enabled || FaultCode != 0) { speed = 0; return; }
            if (mode == 4) { speed = target; position += (float)(speed * 6 * dt); }
            else if (mode == 3 || mode == 2)
            {
                double distance = target - position;
                double step = Math.Min(Math.Abs(distance), speedLimit * 6 * dt) * Math.Sign(distance);
                position += (float)step;
                speed = Math.Abs(distance) < 0.001 ? 0 : Math.Sign(distance) * speedLimit;
            }
            else if (mode == 5) { speed = Math.Max(-profile.MaxSpeed, Math.Min(profile.MaxSpeed, speed + (float)(target * dt))); position += (float)(speed * 6 * dt); }
        }
        public void WriteLine(string line)
        {
            if (!opened || FailWrites) throw new System.IO.IOException("模拟串口连接已中断。");
            if (RecordTrace) TestTrace.Add(line);
            if (line == "C") { channel = false; enabled = false; incoming.Append('\r'); return; }
            if ((line.Length == 2 && line[0] == 'S' && "01234568".IndexOf(line[1]) >= 0) || line == "Y2" || line == "Y5")
            { incoming.Append('\r'); return; }
            if (line == "O") { channel = true; incoming.Append('\r'); return; }
            CanFrame frame;
            if (!channel || !Protocol.TryParse(line, out frame)) { incoming.Append('\a'); return; }
            incoming.Append('\r');
            if (frame.Fd != profile.Fd) return;
            if (!profile.Fd) { WriteClassic(frame); return; }
            if (frame.Id == 0 && frame.Data.Length == 8 && Array.TrueForAll(frame.Data, delegate(byte b) { return b == 0; }))
            { Reply(new CanFrame(0, new byte[] { 0x80, (byte)id }, true, false)); return; }
            if (frame.Id == SettingCommand.VersionIdBase + id)
            {
                byte[] reply = Firmware.Reply(frame.Data, previous, DropSettingAck);
                if (reply != null) Reply(new CanFrame(frame.Id, reply, true, frame.Brs));
                return;
            }
            if (frame.Id != id) return;
            byte[] d = frame.Data;
            if (d.Length == 0) return;
            if (d.Length == 2 && d[0] == 0x10)
            {
                enabled = d[1] == 1 && FaultCode == 0;
                if (!enabled) speed = 0;
                if ((d[1] == 1 && !DropEnableAck) || (d[1] == 0 && !DropStopAck))
                    Reply(new CanFrame(id, new byte[] { 0x90, d[1] }, true, false));
            }
            else if (d[0] == 0x05 && d.Length == 1)
            {
                byte[] uid = new byte[16]; uid[0] = 0x85;
                for (int i = 1; i <= 12; i++) uid[i] = (byte)i;
                if (!DropSettingAck) Reply(new CanFrame(id, uid, true, false));
            }
            else if (d[0] == 0x02 && d.Length == 3 && d[1] == id && d[2] != 0)
            {
                int old = id; id = d[2];
                if (!DropSettingAck) Reply(new CanFrame(id, new byte[] { 0x82, (byte)old, (byte)id }, true, false));
            }
            else if (d[0] == 0x03 && d.Length == 1)
            {
                byte[] result = new byte[6]; result[0] = 0x83; result[1] = 1;
                Protocol.WriteFloat(result, 2, position); position = 0;
                if (!DropSettingAck) Reply(new CanFrame(id, result, true, false));
            }
            else if (d[0] == 0x17 && d.Length == 1)
            {
                if (!DropStatus) Reply(Status());
            }
            else if (d[0] == 0x11 && d.Length == 16)
            {
                mode = 2; target = Protocol.ReadFloat(d, 5);
                speedLimit = Math.Max(1, Math.Abs(Protocol.ReadFloat(d, 9))); currentLimit = .5f;
                if (!DropStatus) Reply(Status());
            }
            else if ((d[0] == 0x13 && d.Length == 12) || (d[0] == 0x12 && d.Length == 16) || (d[0] == 0x14 && d.Length == 6))
            {
                mode = d[0] == 0x13 ? 4 : d[0] == 0x12 ? 3 : 5;
                target = Protocol.ReadFloat(d, 1);
                if (mode == 3) speedLimit = Protocol.ReadFloat(d, 5);
                currentLimit = mode == 5 ? Math.Abs(target) : Protocol.ReadFloat(d, mode == 3 ? 9 : 5);
                if (!DropStatus) Reply(Status());
            }
        }
        CanFrame Status()
        {
            if (!profile.Fd)
            {
                byte[] bytes = new byte[8]; bytes[0] = (byte)(0x20 + FaultCode);
                int p = Quantize(position * Math.PI / 180, 6.28, 16777215);
                int v = Quantize(speed * 2 * Math.PI / 60, 21, 65535);
                float classicIq = enabled ? (mode == 5 ? target : Math.Sign(speed) * Math.Min(currentLimit, .5f)) : 0;
                int i = Quantize(classicIq, 200, 65535);
                if (profile.PlanetaryFeedback)
                {
                    p = Quantize(position * Math.PI / 180, 6.28, 65535);
                    v = Quantize(speed * Math.PI / 30, 21, 4095);
                    i = Quantize(classicIq, 200, 4095);
                    bytes[1] = (byte)(p >> 8); bytes[2] = (byte)p;
                    bytes[3] = (byte)(v >> 4); bytes[4] = (byte)((v << 4) | (i >> 8)); bytes[5] = (byte)i;
                    bytes[6] = 102; bytes[7] = 104;
                    return new CanFrame(id, bytes, false, false);
                }
                bytes[1] = (byte)(p >> 16); bytes[2] = (byte)(p >> 8); bytes[3] = (byte)p;
                bytes[4] = (byte)(v >> 8); bytes[5] = (byte)v; bytes[6] = (byte)(i >> 8); bytes[7] = (byte)i;
                return new CanFrame(id, bytes, false, false);
            }
            byte[] d = new byte[16]; d[0] = 0x80;
            d[1] = (byte)((mode << 4) | (FaultCode >> 8)); d[2] = (byte)FaultCode;
            Protocol.WriteFloat(d, 3, position); Protocol.WriteFloat(d, 7, speed);
            short iq = (short)(enabled ? (mode == 5 ? target : Math.Sign(speed) * Math.Min(currentLimit, 0.5f)) * 100 : 0);
            d[11] = (byte)(iq >> 8); d[12] = (byte)iq;
            d[13] = 76; d[14] = 77; d[15] = 96;
            return new CanFrame(id, d, true, false);
        }
        static int Quantize(double value, double bound, int max)
        { return (int)Math.Max(0, Math.Min(max, (value + bound) * max / (2 * bound))); }
        void WriteClassic(CanFrame frame)
        {
            byte[] d = frame.Data; if (d.Length != 8) return;
            if (frame.Id == 0x7FF)
            {
                byte[] result = new byte[8]; result[2] = 1;
                if (d[0] == 0xFF && d[1] == 0xFF && d[3] == 0x82)
                { result[0] = result[1] = 0xFF; result[4] = (byte)id; }
                else if (d[0] == 0 && d[1] == id)
                {
                    if (d[3] == 4) { id = (d[4] << 8) | d[5]; result[3] = 4; }
                    if (d[3] == 3) { position = 0; result[3] = 3; }
                    result[1] = (byte)id;
                }
                else { result[1] = (byte)id; }
                if (!DropSettingAck) Reply(new CanFrame(0x7FF, result, false, false)); return;
            }
            if (frame.Id == SettingCommand.VersionIdBase + id && d[0] == 1)
            {
                if (!DropSettingAck)
                    Reply(new CanFrame(frame.Id, new byte[] { 0x81, 0x28, 0x00, 0x00, 0x01, 0xFF, 0xFF, 0xFF }, false, false));
                return;
            }
            if (frame.Id != id) return;
            if (d[0] == 0xE0 && d[1] == 1)
            {
                uint pos = (uint)Quantize(position * Math.PI / 180, 6.28, int.MaxValue);
                byte[] result = { (byte)(0xA0 + FaultCode), 1, (byte)(pos >> 24), (byte)(pos >> 16), (byte)(pos >> 8), (byte)pos, 0, 0 };
                if (!DropSettingAck) Reply(new CanFrame(id, result, false, false));
                return;
            }
            lastControl = previous;
            int type = d[0] >> 5;
            if (FaultCode == 0)
            {
                if (type == 0)
                {
                    target = (float)((((d[3] << 8) | d[4]) * 12.56 / 65535 - 6.28) * 180 / Math.PI);
                    int velocity = (d[5] << 4) | (d[6] >> 4);
                    speedLimit = Math.Max(1, (float)Math.Abs((velocity * 42.0 / 4095 - 21) * 30 / Math.PI));
                    mode = 2; currentLimit = .5f; enabled = true;
                }
                else if (type == 1)
                {
                    uint bits = ((uint)(d[0] & 31) << 27) | ((uint)d[1] << 19) | ((uint)d[2] << 11) | ((uint)d[3] << 3) | ((uint)d[4] >> 5);
                    target = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
                    speedLimit = (((d[4] & 31) << 10) | (d[5] << 2) | (d[6] >> 6)) / 10f;
                    currentLimit = (((d[6] & 63) << 6) | (d[7] >> 2)) / 10f; mode = 3; enabled = true;
                }
                else if (type == 2)
                { mode = 4; target = Protocol.ReadFloat(d, 1); currentLimit = ((d[5] << 8) | d[6]) / 10f; enabled = d[7] != 0; }
                else if (type == 3)
                { mode = 5; target = (short)((d[1] << 8) | d[2]) / 100f; enabled = true; }
            }
            if (type <= 3 && !DropStatus) Reply(Status());
        }
        void Reply(CanFrame frame) { incoming.Append(frame.ToSlcan()).Append('\r'); }
        public void Inject(CanFrame frame) { Reply(frame); }
        public string ReadAvailable() { string result = incoming.ToString(); incoming.Clear(); return result; }
        public void Dispose() { opened = false; enabled = false; incoming.Clear(); }
    }
}
