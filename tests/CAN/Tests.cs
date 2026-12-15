using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MotorHost;

public static class HostTests
{
    static int passed;
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Equal<T>(T actual, T expected) { Assert(EqualityComparer<T>.Default.Equals(actual, expected), "Expected " + expected + ", got " + actual); }
    static void Reject(Action action) { bool rejected = false; try { action(); } catch (ArgumentException) { rejected = true; } Assert(rejected, "Invalid input accepted"); }
    static MotionCommand Speed(float speed, double duration) { return new MotionCommand(1, MotionMode.Speed, speed, 1, 1, duration); }
    static void Test(string name, Action test) { test(); passed++; Console.WriteLine("PASS " + name); }

    sealed class Harness : IDisposable
    {
        public readonly MotorSession Session = new MotorSession();
        public readonly SimulatedTransport Device = new SimulatedTransport { RecordTrace = true };
        public double Now;
        public Harness() : this(CanConnectionSettings.Default) { }
        public Harness(CanConnectionSettings settings) { Device = new SimulatedTransport(settings.Profile) { RecordTrace = true }; Session.Connect(Device, 1, 0, settings); Advance(200); Equal(Session.State, SessionState.Idle); }
        public void Advance(double milliseconds)
        { double end = Now + milliseconds; while (Now < end) { Now = Math.Min(end, Now + 2); Session.Tick(Now); } }
        public void Run() { Session.Start(Speed(1, 0), Now); Advance(80); Equal(Session.State, SessionState.Running); }
        public int Enables { get { return Device.TestTrace.FindAll(delegate(string s) { return s == "d00121001"; }).Count; } }
        public int Motions { get { return Device.TestTrace.FindAll(delegate(string s) { return s.StartsWith("d001913") || s.StartsWith("d001A12") || s.StartsWith("d001614"); }).Count; } }
        public void Dispose() { Session.Dispose(); }
    }

    static FirmwareImage SampleFirmware()
    {
        return new FirmwareImage(new byte[] { 0, 0x20, 0, 0x20, 9, 0, 4, 8, 0, 0xBF, 0x70, 0x47 });
    }

    static string HexRecord(int kind, int address, params byte[] payload)
    {
        var data = new byte[payload.Length + 5];
        data[0] = (byte)payload.Length;
        data[1] = (byte)(address >> 8);
        data[2] = (byte)address;
        data[3] = (byte)kind;
        Array.Copy(payload, 0, data, 4, payload.Length);
        int sum = 0; foreach (byte value in data) sum += value;
        data[data.Length - 1] = (byte)-sum;
        return ":" + BitConverter.ToString(data).Replace("-", "") + "\n";
    }

    static void VerifyFirmwareUpgrade()
    {
        Test("firmware version detection verifies H757 and E518 code paths and ignores ambiguous or broken matches", delegate {
            // A Thumb BL at offset 50 or 52 targets the byte-reversal routine at offset 24.
            var h7 = new byte[104];
            var e51 = new byte[104];
            var h7Reverse = new byte[] { 0x00, 0xBA, 0x70, 0x47 };
            var e51Reverse = new byte[] { 0x0A, 0xBA, 0x01, 0xBA, 0x10, 0x46, 0x70, 0x47 };
            var h7Version = new byte[] {
                0xB0, 0xB5, 0x40, 0xF6, 0xF1, 0x20, 0xC7, 0xF6, 0xFE, 0x50, 0xFF, 0xF7, 0xF1, 0xFF,
                0x4A, 0xF2, 0x80, 0x51, 0xC2, 0xF2, 0x01, 0x41, 0x09, 0x68, 0x09, 0x68, 0x81, 0x42, 0x08, 0xBF,
                0xB0, 0xBD, 0x04, 0x46, 0x02, 0xF0, 0xE3, 0xFE, 0x49, 0xF2, 0x00, 0x05, 0xC0, 0xF6, 0x01, 0x05 };
            var e51Version = new byte[] {
                0xB0, 0xB5, 0x4A, 0xF2, 0xF1, 0x00, 0xC3, 0xF6, 0xFE, 0x40, 0x00, 0x21, 0xFF, 0xF7, 0xF0, 0xFF,
                0x4B, 0xF2, 0x44, 0x02, 0xC2, 0xF2, 0x01, 0x02, 0x12, 0x68, 0x4C, 0xF6, 0x58, 0x65, 0x12, 0x68,
                0xC2, 0xF2, 0x01, 0x05, 0x8A, 0x42, 0xC5, 0xE9, 0x00, 0x01, 0x08, 0xBF, 0xB0, 0xBD };
            h7Reverse.CopyTo(h7, 24);
            e51Reverse.CopyTo(e51, 24);
            h7Version.CopyTo(h7, 40);
            e51Version.CopyTo(e51, 40);
            Equal(FirmwareVersionDetector.Detect(h7), "7D.FE.0A.F1");
            Equal(FirmwareVersionDetector.Detect(e51), "3C.FE.A0.F1");
            h7[44] = 0xF2;
            Equal(FirmwareVersionDetector.Detect(h7), "7D.FE.0A.F2");
            var ambiguous = new byte[h7.Length + e51.Length];
            h7.CopyTo(ambiguous, 0);
            e51.CopyTo(ambiguous, h7.Length);
            Equal(FirmwareVersionDetector.Detect(ambiguous), null);
            h7[24] = 0x01;
            e51[54] = 0xF1;
            Equal(FirmwareVersionDetector.Detect(h7), null);
            Equal(FirmwareVersionDetector.Detect(e51), null);
            Equal(SampleFirmware().DetectedVersion, null);
        });
        Test("firmware image validates Intel HEX addressing and checksum and pads for GD32E518", delegate {
            string baseRecord = HexRecord(4, 0, 8, 4);
            string vector = HexRecord(0, 0, 0, 0x20, 0, 0x20, 9, 0, 4, 8, 0, 0xBF, 0x70, 0x47);
            string eof = HexRecord(1, 0);
            var image = FirmwareImage.LoadHex(new StringReader(baseRecord + vector + eof));
            Equal(image.Length, 16); Equal(image.Blocks, 2);
            Equal(image.Crc, SampleFirmware().Crc);
            string itcmVector = HexRecord(0, 0, 0, 0x10, 0, 0, 9, 0, 4, 8, 0, 0xBF, 0x70, 0x47);
            Equal(FirmwareImage.LoadHex(new StringReader(baseRecord + itcmVector + eof)).Length, 16);
            Equal(FirmwareImage.Crc16(System.Text.Encoding.ASCII.GetBytes("123456789")), (ushort)0x4B37);
            var block = new byte[16]; image.FillBlock(1, block);
            for (int i = 3; i < 15; i++) Equal(block[i], (byte)0xFF);
            foreach (string bad in new[] { vector + eof, baseRecord + vector, baseRecord + vector + vector + eof,
                baseRecord + vector.Replace("BF", "BE") + eof })
            {
                bool rejected = false;
                try { FirmwareImage.LoadHex(new StringReader(bad)); } catch (InvalidDataException) { rejected = true; }
                Assert(rejected, "invalid HEX accepted");
            }
        });
        Test("firmware upgrade uses stop, read, checked blocks, commit and verified post-reset status", delegate {
            using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
            {
                string status = null; h.Session.FirmwareProgress += delegate(string text) { status = text; };
                int firstWrite = h.Device.TestTrace.Count;
                const string version = "7D.FE.0A.F2";
                h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion(version), h.Now);
                Equal(h.Session.State, SessionState.UpgradingFirmware);
                h.Advance(3500);
                Equal(h.Session.State, SessionState.Idle);
                Assert(status.Contains("固件升级完成") && status.Contains(version), status);
                string[] sequence = { "d00121000", "d401101", "d401502", "d401603", "d401A040000",
                    "d401A040001", "d401105", "d401101", "d401106", "d401107" };
                Equal(h.Device.TestTrace.Count - firstWrite, sequence.Length);
                for (int i = 0; i < sequence.Length; i++)
                    Assert(h.Device.TestTrace[firstWrite + i].StartsWith(sequence[i], StringComparison.Ordinal),
                        "Unexpected upgrade frame " + h.Device.TestTrace[firstWrite + i]);
            }
        });
        Test("version mismatch and missing stop acknowledgement never send erase requests", delegate {
            foreach (bool dropStop in new[] { false, true })
                using (var h = new Harness())
                {
                    h.Device.DropStopAck = dropStop;
                    h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("7D.FF.0A.F2"), h.Now);
                    h.Advance(1200);
                    Equal(h.Session.State, SessionState.Idle);
                    Assert(!h.Device.TestTrace.Exists(delegate(string tx) { return tx.StartsWith("d401502"); }), "upgrade started");
                }
        });
        Test("V1.6 erase progress is polled before sending blocks", delegate {
            using (var h = new Harness())
            {
                h.Device.Firmware.ProgressiveErase = true;
                string status = null; h.Session.FirmwareProgress += delegate(string text) { status = text; };
                int writeStart = h.Device.TestTrace.Count;
                h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("7D.FE.0A.F2"), h.Now);
                h.Advance(120);
                Assert(status.Contains("25%"), status);
                Assert(!h.Device.TestTrace.Exists(delegate(string tx) { return tx.StartsWith("d401A04"); }), "sent upgrade data before erase completed");
                h.Advance(3500);
                List<string> sent = h.Device.TestTrace.GetRange(writeStart, h.Device.TestTrace.Count - writeStart);
                Equal(sent[2], "d4015027DFE0AF2");
                for (int i = 4; i <= 6; i++) Equal(sent[i], sent[3]);
                Assert(sent[7].StartsWith("d401A040000"), "first block did not follow completed erase");
                Assert(status.Contains("固件升级完成"), status);
            }
        });
        Test("V1.6 installed version without completion acknowledgement is reported distinctly", delegate {
            using (var h = new Harness())
            {
                h.Device.Firmware.DropStatusAck = true;
                string status = null; h.Session.FirmwareProgress += delegate(string text) { status = text; };
                h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("7D.FE.0A.F2"), h.Now);
                h.Advance(3500);
                Equal(h.Session.State, SessionState.Disconnected);
                Assert(status.Contains("已读回目标版本 7D.FE.0A.F2") && status.Contains("未确认升级标志"), status);
                Equal(h.Device.TestTrace.FindAll(delegate(string tx) { return tx == "d401106"; }).Count, 1);
            }
        });
        Test("block timeout and operator cancellation never send commit", delegate {
            foreach (bool cancel in new[] { false, true })
                using (var h = new Harness())
                {
                    h.Device.Firmware.DropBlockAck = true;
                    h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("7D.FE.0A.F2"), h.Now);
                    h.Advance(50);
                    h.Device.Inject(new CanFrame(0x401, new byte[] { 0x84, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true, false));
                    if (cancel) h.Session.Stop(1, "用户停止", h.Now, false);
                    h.Advance(1700);
                    Equal(h.Session.State, SessionState.Idle);
                    Assert(!h.Device.TestTrace.Contains("d401105"), "commit sent after timeout, bad echo or cancel");
                    Equal(h.Device.TestTrace.FindAll(delegate(string tx) { return tx.StartsWith("d401A04"); }).Count, 1);
                }
        });
        Test("commit is never resent and old version leaves an unconfirmed installation", delegate {
            foreach (bool old in new[] { false, true })
                using (var h = new Harness())
                {
                    h.Device.Firmware.DropCommitAck = true;
                    h.Device.Firmware.KeepOldVersion = old;
                    string result = null; h.Session.FirmwareProgress += delegate(string text) { result = text; };
                    h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("7D.FE.0A.F2"), h.Now);
                    h.Advance(19300);
                    Equal(h.Session.State, old ? SessionState.Disconnected : SessionState.Idle);
                    Assert(result.Contains(old ? "仍报告 7D.FE.0A.F1" : "固件升级完成"), result);
                    if (old) Assert(result.Contains("未确认安装目标版本 7D.FE.0A.F2"), result);
                    Equal(h.Device.TestTrace.FindAll(delegate(string tx) { return tx == "d401105"; }).Count, 1);
                    Equal(h.Device.TestTrace.Contains("d401106"), !old);
                }
        });
    }

    static MotionCommand Wave(MotionMode mode, float peak, MotionWaveform wave, double duration = 0, MotorProfile profile = null)
    {
        profile = profile ?? MotorProfile.CiH408;
        return new MotionCommand(1, mode, peak, 10, 1, duration, profile.DefaultFrequency, profile, waveform: wave);
    }

    static void TestWaveforms()
    {
        Test("waveform options validate allowed modes and sampled rate", delegate {
            var sine = new MotionWaveform(MotionWaveKind.Sine, 1);
            Equal(sine.ValueAt(10, 0), 0f);
            Equal(sine.ValueAt(10, .25), 10f);
            Equal(sine.ValueAt(10, .75), -10f);
            var square = new MotionWaveform(MotionWaveKind.Square, 2);
            Equal(square.ValueAt(10, 0), 10f);
            Equal(square.ValueAt(10, .25), -10f);
            Equal(square.ValueAt(10, .5), 10f);
            Reject(() => Wave(MotionMode.Current, 1, sine));
            Reject(() => Wave(MotionMode.Position, 1, new MotionWaveform(MotionWaveKind.Trapezoid, rise: 1, hold: 1, fall: 1)));
            Reject(() => Wave(MotionMode.Speed, 1, new MotionWaveform(MotionWaveKind.Square, 10)));
            Reject(() => Wave(MotionMode.Speed, 1, new MotionWaveform(MotionWaveKind.Sine, double.NaN)));
            Reject(() => Wave(MotionMode.Speed, 1, new MotionWaveform(MotionWaveKind.Trapezoid, rise: 0, fall: 1)));
        });
        Test("CiH408 waveform starts after enable ACK and apply preserves phase and deadline", delegate {
            using (var h = new Harness())
            {
                var wave = new MotionWaveform(MotionWaveKind.Sine, 1);
                h.Session.Start(Wave(MotionMode.Position, 30, wave, 1), h.Now);
                h.Advance(70); Equal(h.Motions, 0);
                h.Advance(4); Equal(h.Motions, 1); Equal(h.Session.LastMotionSent.Target, 0f);
                h.Advance(240);
                Assert(h.Session.LastMotionSent.Target > 29, "sine peak not transmitted");
                h.Session.Apply(Wave(MotionMode.Position, 15, wave, 5));
                h.Advance(20);
                Assert(h.Session.LastMotionSent.Target > 14, "amplitude apply reset the phase");
                h.Advance(500);
                Assert(h.Session.LastMotionSent.Target < -14, "negative target was not transmitted");
                h.Advance(400);
                Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1);
            }
        });
        Test("trapezoid sends rising plateau and falling frames then disables", delegate {
            using (var h = new Harness())
            {
                var wave = new MotionWaveform(MotionWaveKind.Trapezoid, rise: .08, hold: .04, fall: .08);
                var targets = new List<float>();
                h.Session.MotionSent += value => targets.Add(value.Target);
                h.Session.Start(Wave(MotionMode.Speed, -4, wave), h.Now);
                h.Advance(550);
                Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1);
                Equal(targets[0], 0f); Equal(targets[3], -3f); Equal(targets[4], -4f);
                Equal(targets[6], -4f); Equal(targets[7], -3f); Equal(targets[targets.Count - 1], 0f);
            }
        });
        Test("classic speed waveform retains the original reference slew limit", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                var wave = new MotionWaveform(MotionWaveKind.Square, 1);
                float previous = 0;
                var values = new List<float>();
                h.Session.MotionSent += cmd => values.Add(cmd.Target);
                h.Session.Start(Wave(MotionMode.Speed, 2, wave, .75, MotorProfile.Can20B), h.Now);
                h.Advance(1550);
                Equal(h.Session.State, SessionState.Idle);
                Assert(values.Exists(x => x > 1) && values.Exists(x => x < 0), "classic waveform did not change sign");
                foreach (var value in values) {
                    Assert(Math.Abs(value - previous) <= .061f, "speed slew bypassed");
                    previous = value;
                }
            }
        });
    }

    static byte[] MeterFrame()
    {
        // -1234, -456, +789 in wire order with the meter CRC.
        var frame = new byte[] { 1, 3, 12, 0xFF, 0xFF, 0xFB, 0x2E, 0xFF, 0xFF, 0xFE, 0x38, 0, 0, 3, 0x15, 0x63, 0xDA };
        return frame;
    }

    static void TestSerialDiscovery()
    {
        var meter = new ProbeResponse();
        var frame = new byte[17]; frame[0] = 1; frame[1] = 3; frame[2] = 12;
        Assert(!meter.Feed(ProbeKind.Meter, frame, 17), "bad CRC accepted");
        frame[15] = 0x93; frame[16] = 0x70;
        Assert(meter.Feed(ProbeKind.Meter, frame, 17), "zero reading rejected");
        var can = new ProbeResponse();
        byte[] line = System.Text.Encoding.ASCII.GetBytes("V\r\rV01");
        Assert(!can.Feed(ProbeKind.Can, line, line.Length), "echo accepted");
        Assert(can.Feed(ProbeKind.Can, System.Text.Encoding.ASCII.GetBytes("02\r"), 3), "version not found");
        can = new ProbeResponse();
        line = System.Text.Encoding.ASCII.GetBytes("16e7497-dirty github.com/normaldotcom/other.git\r");
        Assert(!can.Feed(ProbeKind.Can, line, line.Length), "unrelated firmware accepted");
        line = System.Text.Encoding.ASCII.GetBytes("16e7497-dirty github.com/normaldotcom/canable2.git");
        Assert(!can.Feed(ProbeKind.Can, line, line.Length), "partial version accepted");
        Assert(can.Feed(ProbeKind.Can, new byte[] { 13 }, 1), "CANable 2 version not found");
        var serial = new ProbeResponse();
        byte[] raw = MotorHost.Usart.WireProtocol.EncodeFrames(1, 7, (i,c) => c);
        Assert(!serial.Feed(ProbeKind.Usart, raw, raw.Length) && !serial.Feed(ProbeKind.Usart, raw, raw.Length)
            && serial.Feed(ProbeKind.Usart, raw, raw.Length), "JustFloat frame count");
            Assert(serial.ReliableStream, "clean stream rejected");
            serial.Feed(ProbeKind.Usart, new byte[2048], 2048);
            Assert(!serial.ReliableStream, "stale frames followed by noise accepted");
        Equal(TorqueMeter.DefaultBaud, 19200);
    }

    static void TestTorqueMeter()
    {
        Test("meter rate accepts fastest, manual Hz and presets, rejects invalid targets", delegate {
            int hz;
            Assert(MeterRate.TryParse("最快", out hz) && hz == 0, "fastest rejected");
            Assert(MeterRate.TryParse(" 17 ", out hz) && hz == 17, "manual rate rejected");
            foreach (var value in new[] { 1, 5, 30, 1000 })
                Assert(MeterRate.TryParse(MeterRate.Caption(value), out hz) && hz == value, "rate did not round-trip");
            foreach (var text in new[] { "", "0", "-1", "5.5", "1001 Hz", "Hz", "NaN", "1e3" })
                Assert(!MeterRate.TryParse(text, out hz), "invalid rate accepted: " + text);
            var rate = new MeterRate { Hz = 17 };
            Reject(() => rate.Hz = -1);
            Reject(() => rate.Hz = 1001);
            Equal(rate.Hz, 17);
        });
        Test("DYN-200 decimal register and 11 Nm panel regression", delegate {
            byte[] reply = { 1,3,4,0,0,0,1,0x3b,0xf3 };
            int places = TorqueMeterDecoder.DecimalPlaces(reply);
            Equal(places, 1);
            reply[6] = 2;
            Equal(TorqueMeterDecoder.DecimalPlaces(reply), -1);
            var data = new byte[17]; data[0] = 1; data[1] = 3; data[2] = 12; data[6] = 110;
            int crc = TorqueMeterDecoder.Crc(data, 15);
            data[15] = (byte)crc; data[16] = (byte)(crc >> 8);
            TorqueReading result = null;
            new TorqueMeterDecoder(places).Feed(data, 17, value => result = value);
            Equal(result.TorqueNm, 11.0);
        });
        Test("meter decoding resynchronizes, checks CRC and supports two decimal places", delegate {
            var payload = MeterFrame();
            var request = TorqueMeterDecoder.Request;
            Equal(BitConverter.ToString(request), "01-03-00-00-00-06-C5-C8");
            Equal(TorqueMeterDecoder.Crc(request, 6), 0xC8C5);
            for (int split = 1; split < payload.Length; split++)
            {
                var serial = new TorqueMeterDecoder(2);
                var results = new List<TorqueReading>();
                byte[] corrupt = (byte[])payload.Clone(); corrupt[5] ^= 1;
                serial.Feed(request, request.Length, results.Add);
                serial.Feed(corrupt, corrupt.Length, results.Add);
                var first = new byte[split]; var last = new byte[payload.Length - split];
                Array.Copy(payload, first, split); Array.Copy(payload, split, last, 0, last.Length);
                serial.Feed(first, first.Length, results.Add);
                Equal(results.Count, 0);
                serial.Feed(last, last.Length, results.Add);
                Equal(results.Count, 1);
                Equal(results[0].TorqueNm, -12.34); Equal(results[0].SpeedRpm, -456.0); Equal(results[0].PowerKw, 78.9);
            }
            var defaultDecoder = new TorqueMeterDecoder();
            TorqueReading reading = null;
            defaultDecoder.Feed(payload, payload.Length, value => reading = value);
            Assert(reading != null, "defaultDecoder frame rejected");
            Equal(reading.TorqueNm, -123.4);
        });
    }

    public static int Main()
    {
        try
        {
            Test("Mode 0 captured COM7 frame, alignment, CRC and scale", delegate {
                byte[] raw = {0, 8, 3, 230, 0, 156};
                var stats = new MeterQuality();
                var decoder = new MeterStreamDecoder(1, 3, 0, stats);
                var readings = new List<TorqueReading>();
                decoder.Feed(new byte[]{17}, 1, readings.Add);
                for (int i = 0; i < 3; i++)
                    foreach (byte b in raw) decoder.Feed(new[]{b}, 1, readings.Add);
                Assert(decoder.Matched && readings.Count == 2, "mode 0 detection");
                Equal(readings[0].TorqueNm, .8);
                Equal(readings[0].SpeedRpm, .998);
                raw[4] ^= 1;
                decoder.Feed(raw, 6, readings.Add);
                Equal(stats.Errors, 1L);
                Equal(readings.Count, 2);
                raw[0] = 255; raw[1] = 248;
                int crc = TorqueMeterDecoder.Crc(raw, 4);
                raw[4] = (byte)crc; raw[5] = (byte)(crc >> 8);
                for (int i = 0; i < 3; i++) decoder.Feed(raw, 6, readings.Add);
                Equal(readings[readings.Count - 1].TorqueNm, -.8);
            });
            Test("Mode 2 signed ASCII, no invented speed or power, reject corrupt text", delegate {
                var decoder = new MeterStreamDecoder(0, 0, 2);
                var readings = new List<TorqueReading>();
                byte[] line = System.Text.Encoding.ASCII.GetBytes("   +0.0\r");
                for (int i = 0; i < 6; i++) decoder.Feed(line, line.Length, null);
                Assert(decoder.Matched, "mode 2 detection");
                foreach (byte b in System.Text.Encoding.ASCII.GetBytes("  -12.3\r  -1x.3\r"))
                    decoder.Feed(new[]{b}, 1, readings.Add);
                Equal(readings.Count, 1);
                Equal(readings[0].TorqueNm, -12.3);
                Assert(double.IsNaN(readings[0].SpeedRpm) && double.IsNaN(readings[0].PowerKw), "missing channels");
            });
            Test("Mode 3 decodes signed 24-bit torque, unsigned rpm, decimal scales and power", delegate {
                byte[] raw = { 255, 255, 144, 0, 23, 112, 0, 0 };
                int crc = TorqueMeterDecoder.Crc(raw, 6);
                raw[6] = (byte)crc; raw[7] = (byte)(crc >> 8);
                var parser = new MeterStreamDecoder(1, 1);
                var values = new List<TorqueReading>();
                parser.Feed(new byte[]{0xAB, 0xDE}, 2, values.Add);
                parser.Feed(raw, 8, values.Add);
                Equal(values.Count, 0);
                foreach (byte b in raw) parser.Feed(new[]{b}, 1, values.Add);
                Equal(values.Count, 1);
                Equal(values[0].TorqueNm, -11.2);
                Equal(values[0].SpeedRpm, 600.0);
                Assert(Math.Abs(values[0].PowerKw + 11.2 * 600 * Math.PI / 30000) < 1e-8, "derived kW");
                Equal(parser.SkippedBytes, 2L);
                raw[0] ^= 1;
                parser.Feed(raw, 8, values.Add);
                raw[0] ^= 1;
                parser.Feed(raw, 8, values.Add); parser.Feed(raw, 8, values.Add);
                Equal(values.Count, 2);
            });
            Test("Mode 3 passive discovery accepts three consecutive CRC frames only", delegate {
                byte[] raw = {0, 0, 0, 0, 0, 0, 0, 0};
                int crc = TorqueMeterDecoder.Crc(raw, 6);
                raw[6] = (byte)crc; raw[7] = (byte)(crc >> 8);
                var probe = new ProbeResponse();
                Assert(!probe.Feed(ProbeKind.MeterStream, raw, 8), "early match");
                Assert(!probe.Feed(ProbeKind.MeterStream, raw, 8), "early match");
                Assert(probe.Feed(ProbeKind.MeterStream, raw, 8), "three frames");
            });
            Test("ChuangXin probe ignores echoes, wrong protocol, invalid IDs and unrelated frames", delegate {
                var fd = new SettingCommand(SettingKind.QueryId, 1, 1, MotorProfile.CiH408);
                var classic = new SettingCommand(SettingKind.QueryId, 1, 1, MotorProfile.Can20B);
                Equal(ChuangXinTransport.QueryReplyId(fd, "b00028007"), 7);
                Equal(ChuangXinTransport.QueryReplyId(fd, "d000280FF"), 255);
                Equal(ChuangXinTransport.QueryReplyId(classic, "t7FF8FFFF010009000000"), 9);
                foreach (var line in new[] { "d00028000", "d00128001", "t00028001", "t7FF8FFFF010000000000",
                    "d000280", fd.Frame().ToSlcan(), classic.Frame().ToSlcan() })
                {
                    Equal(ChuangXinTransport.QueryReplyId(fd, line), 0);
                    Equal(ChuangXinTransport.QueryReplyId(classic, line), 0);
                }
            });
            Test("ChuangXin probe selects only one unambiguous responding channel", delegate {
                Equal(ChuangXinTransport.UniqueChannel(new List<int>(), false), -1);
                Equal(ChuangXinTransport.UniqueChannel(new List<int>{0}, false), 0);
                Equal(ChuangXinTransport.UniqueChannel(new List<int>{1}, false), 1);
                Equal(ChuangXinTransport.UniqueChannel(new List<int>{0,1}, false), -1);
                Equal(ChuangXinTransport.UniqueChannel(new List<int>{1}, true), -1);
            });
            Test("Auto-fill only a unique motor ID for both protocols", delegate {
                Equal(ChuangXinTransport.UniqueId(new SortedSet<int>()), 0);
                Equal(ChuangXinTransport.UniqueId(new SortedSet<int>{7,7}), 7);
                Equal(ChuangXinTransport.UniqueId(new SortedSet<int>{7,9}), 0);
                foreach (var profile in MotorProfile.All)
                using (var link = new SimulatedTransport(profile))
                {
                    var config = new CanConnectionSettings(1000000, 5000000, 1000000, false, profile);
                    link.Open();
                    foreach (var command in config.ConfigurationCommands) link.WriteLine(command);
                    var ids = new SortedSet<int>();
                    ChuangXinTransport.QueryIds(link, config, ids);
                    Equal(ChuangXinTransport.UniqueId(ids), 1);
                }
            });
            Test("ChuangXin native layout, standard ID, BRS and byte count", delegate {
                foreach (int len in new[] { 0, 8, 12, 16, 20, 24, 32, 48, 64 })
                {
                    bool fd = len != 8;
                    byte[] p = new byte[len];
                    if (len > 0) p[len-1] = 0xA5;
                    var frame = new CanFrame(0x621, p, fd, fd);
                    var raw = ChuangXinTransport.Encode(frame);
                    Assert(raw.Length == (fd ? 76 : 20) && raw[4] == len && raw[5] == (fd ? 1 : 0), "native header");
                    Equal(ChuangXinTransport.Decode(raw, 0, fd).ToSlcan(), frame.ToSlcan());
                    raw[3] = 0x80;
                    Assert(ChuangXinTransport.Decode(raw, 0, fd) == null, "extended ID");
                    raw[3] = 0; raw[4] = 9;
                    Assert(ChuangXinTransport.Decode(raw, 0, fd) == null, "invalid length");
                }
            });
            Test("COM menu labels preserve device names and omit duplicate port suffixes", delegate {
                Equal(SerialPortChoice.Label("COM8", "USB Serial Port (COM8)"), "COM8  —  USB Serial Port");
                Equal(SerialPortChoice.Label("COM10", "USB-CAN"), "COM10  —  USB-CAN");
                Equal(SerialPortChoice.Label("COM1", null), "COM1");
            });
            Test("serial discovery requires a protocol response", TestSerialDiscovery);
            Test("step arrows are exact vertical mirrors at 100 to 200 percent", delegate {
                foreach (int dpi in new[] { 96, 120, 144, 168, 192 })
                using (var image = new System.Drawing.Bitmap(24, 32))
                using (var g = System.Drawing.Graphics.FromImage(image))
                {
                    int rows = DisplayLayout.Pixels(4, dpi), filled = 0;
                    UiNumericStyle.DrawArrowPixels(g, 12, 8, true, dpi, System.Drawing.Color.Black);
                    UiNumericStyle.DrawArrowPixels(g, 12, 24, false, dpi, System.Drawing.Color.Black);
                    for (int y = 0; y < rows; y++)
                        for (int x = 0; x < image.Width; x++) {
                            var pixel = image.GetPixel(x, 8 - rows / 2 + y);
                            Equal(pixel, image.GetPixel(x, 24 - rows / 2 + rows - 1 - y));
                            if (pixel.A != 0) filled++;
                        }
                    Equal(filled, rows * (rows + 1));
                }
            });
            TestWaveforms();
            TestTorqueMeter();
            Test("golden speed +1 rpm / 1 A, matches recorded bench frame", delegate {
                Equal(Speed(1, 5).Frame(0).ToSlcan(), "d0019133F8000003F800000000000");
            });
            Test("golden negative speed and sequence", delegate {
                Equal(new MotionCommand(1, MotionMode.Speed, -1, 1, .5f, 5).Frame(7).ToSlcan(), "d001913BF8000003F000000070000");
            });
            Test("golden position 90 degrees, 1 rpm, 1 A", delegate {
                Equal(new MotionCommand(1, MotionMode.Position, 90, 1, 1, 5).Frame(0).ToSlcan(), "d001A1242B400003F8000003F800000000000");
            });
            Test("enable/stop/discovery golden frames", delegate {
                Equal(Protocol.Enable(1, true).ToSlcan(), "d00121001");
                Equal(Protocol.Enable(1, false).ToSlcan(), "d00121000");
                Equal(Protocol.QueryId().ToSlcan(), "d00080000000000000000");
            });
            Test("reject nonfinite and out-of-range physical inputs", delegate {
                Reject(delegate { Speed(float.NaN, 5); }); Reject(delegate { Speed(float.PositiveInfinity, 5); });
                Speed(1000, 5); Reject(delegate { Speed(1000.1f, 5); }); Reject(delegate { Speed(1, double.NaN); });
                Reject(delegate { new MotionCommand(0, MotionMode.Speed, 1, 1, 1, 5); });
                Reject(delegate { new MotionCommand(256, MotionMode.Speed, 1, 1, 1, 5); });
                Reject(delegate { new MotionCommand(1, MotionMode.Position, 361, 1, 1, 5); });
                Reject(delegate { new MotionCommand(1, MotionMode.Position, 0, 0, 1, 5); });
                Reject(delegate { new MotionCommand(1, MotionMode.Speed, 1, 1, 0, 5); });
                Reject(delegate { new MotionCommand(1, MotionMode.Speed, 1, 1, 327.68f, 5); });
            });
            Test("FD physical lengths and classic limits", delegate {
                Equal(Protocol.LengthToDlc(12), 9); Equal(Protocol.LengthToDlc(16), 10);
                Reject(delegate { new CanFrame(1, new byte[10], true, false); });
                Reject(delegate { new CanFrame(1, new byte[14], true, false); });
                Reject(delegate { new CanFrame(1, new byte[12], false, false); });
                Reject(delegate { new CanFrame(1, new byte[2], false, true); });
            });
            Test("status decode signed Iq, units, mode and fault bits", delegate {
                CanFrame frame; Assert(Protocol.TryParse("d001A804200C12000003F800000FFCE4C4D60", out frame), "status parse");
                Feedback f = Feedback.Decode(frame); Equal(f.Position, -10f); Equal(f.Speed, 1f); Equal(f.Iq, -.5f);
                Equal(f.Mode, 4); Equal(f.Errors, 0x200); Equal(f.MotorTemperature, 26); Equal(f.MosTemperature, 27);
                Equal(f.ProtocolVoltage, 48f); Assert(f.ErrorText.Contains("欠压"), "fault mapping");
            });
            Test("parser rejects truncated/extra/invalid/extended frames", delegate {
                CanFrame f;
                Assert(!Protocol.TryParse("d001913", out f), "short accepted");
                Assert(!Protocol.TryParse("d0012900Z", out f), "invalid hex accepted");
                Assert(!Protocol.TryParse("d001290 0", out f), "whitespace accepted");
                Assert(!Protocol.TryParse("t001A00000000000000000000000000000000", out f), "classic FD accepted");
                Assert(!Protocol.TryParse("D0000000129000", out f), "extended accepted");
                Assert(!Protocol.TryParse("d80029000", out f), "invalid ID accepted");
                Assert(Protocol.TryParse("d00129000abcd", out f), "timestamp rejected");
                Assert(!Protocol.TryParse("d00129000abcg", out f), "invalid timestamp accepted");
            });
            Test("fragmented CR framing, bell and overflow recovery", delegate {
                var parser = new SlcanFramer(); var lines = new List<string>(parser.Feed("d0012")); Equal(lines.Count, 0);
                lines.AddRange(parser.Feed("9000\r\n\r\a")); Equal(lines.Count, 3); Equal(lines[0], "d00129000"); Equal(lines[2], "\a");
                lines = new List<string>(parser.Feed(new string('x', 1200) + "\rd00129000\r")); Equal(lines.Count, 1); Equal(lines[0], "d00129000");
            });
            Test("all CAN FD modes send their first motion 50 ms after one enable acknowledgement", delegate {
                foreach (MotionMode mode in Enum.GetValues(typeof(MotionMode))) using (var h = new Harness())
                {
                    var command = Command(MotorProfile.CiH408, mode, 1);
                    var frames = new List<string>();
                    var times = new List<double>();
                    h.Session.FrameTraced += delegate(bool tx, CanFrame frame)
                    {
                        frames.Add((tx ? "TX " : "RX ") + frame.ToSlcan());
                        times.Add(h.Now);
                    };
                    h.Session.Start(command, h.Now);
                    h.Advance(80);
                    Equal(h.Session.State, SessionState.Running);
                    Equal(frames[0], "TX d00121000");
                    Equal(frames[1], "RX d00129000");
                    Equal(frames[2], "TX d001117");
                    Assert(frames[3].StartsWith("RX d001A80"), "missing preflight status");
                    Equal(frames[4], "TX d00121001");
                    Equal(frames[5], "RX d00129001");
                    Equal(frames[6], "TX " + command.Frame(0).ToSlcan());
                    Equal(times[6] - times[5], 50.0);
                    h.Advance(200);
                    Equal(h.Enables, 1);
                    Assert(h.Session.MotionTxCount >= 8, "not periodic");
                }
            });
            Test("stop cancels every future motion and repeats disable", delegate {
                using (var h = new Harness()) { h.Run(); int motions = h.Motions; h.Session.Stop(1, "test", h.Now, false); h.Advance(600);
                    Equal(h.Session.State, SessionState.Idle); Equal(h.Motions, motions); Equal(h.Enables, 1);
                    int n = h.Device.TestTrace.Count; Equal(h.Device.TestTrace[n - 1], "d00121000"); Equal(h.Device.TestTrace[n - 2], "d00121000"); Equal(h.Device.TestTrace[n - 3], "d00121000"); }
            });
            Test("missing stop acknowledgement prevents enable", delegate {
                using (var h = new Harness()) { h.Device.DropStopAck = true; h.Session.Start(Speed(1, 5), h.Now); h.Advance(1200); Equal(h.Enables, 0); Equal(h.Motions, 0); }
            });
            Test("missing preflight status prevents enable", delegate {
                using (var h = new Harness()) { h.Device.DropStatus = true; h.Session.Start(Speed(1, 5), h.Now); h.Advance(1200); Equal(h.Enables, 0); Equal(h.Motions, 0); }
            });
            Test("faulted preflight prevents enable", delegate {
                using (var h = new Harness()) { h.Device.FaultCode = 0x200; h.Session.Start(Speed(1, 5), h.Now); h.Advance(250); Equal(h.Enables, 0); Equal(h.Motions, 0); Equal(h.Session.State, SessionState.Idle); }
            });
            Test("missing enable acknowledgement cancels start without retry", delegate {
                using (var h = new Harness()) { h.Device.DropEnableAck = true; h.Session.Start(Speed(1, 5), h.Now); h.Advance(300); Equal(h.Enables, 1); Equal(h.Motions, 0); Equal(h.Session.State, SessionState.Idle); }
            });
            Test("fault arriving after enable acknowledgement cancels the first motion", delegate {
                using (var h = new Harness())
                {
                    h.Session.Start(Speed(1, 0), h.Now);
                    h.Advance(24);
                    Equal(h.Session.State, SessionState.Enabling);
                    var status = new byte[16]; status[0] = 0x80; status[1] = 0x10; status[2] = 0x20;
                    h.Device.Inject(new CanFrame(1, status, true, false));
                    h.Advance(120);
                    Equal(h.Session.State, SessionState.Idle);
                    Equal(h.Enables, 1);
                    Equal(h.Motions, 0);
                }
            });
            Test("enabled mode before motion feedback cannot extend the feedback timeout", delegate {
                using (var h = new Harness())
                {
                    h.Session.Start(Speed(1, 0), h.Now);
                    h.Advance(24);
                    h.Device.DropStatus = true;
                    h.Advance(50);
                    double firstMotionAt = h.Now;
                    Equal(h.Session.State, SessionState.Running);
                    Equal(h.Motions, 1);
                    var status = new byte[16]; status[0] = 0x80; status[1] = 0x10;
                    for (int i = 0; i < 4; i++)
                    {
                        h.Device.Inject(new CanFrame(1, status, true, false));
                        h.Advance(20);
                        Equal(h.Session.State, SessionState.Running);
                        Equal(h.Session.LastFeedbackAt, firstMotionAt);
                    }
                    h.Advance(2);
                    Equal(h.Session.State, SessionState.Stopping);
                }
            });
            Test("motion-mode feedback closes the initial enabled-mode transition", delegate {
                using (var h = new Harness())
                {
                    h.Run();
                    Equal(h.Session.LastFeedback.Mode, 4);
                    var status = new byte[16]; status[0] = 0x80; status[1] = 0x10;
                    h.Device.Inject(new CanFrame(1, status, true, false));
                    h.Advance(2);
                    Equal(h.Session.State, SessionState.Stopping);
                }
            });
            Test("lost feedback stops an active run", delegate {
                using (var h = new Harness()) { h.Run(); h.Device.DropStatus = true; h.Advance(220); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1); }
            });
            Test("late worker never resumes a stale motion stream", delegate {
                using (var h = new Harness()) { h.Run(); int motions = h.Motions; h.Now += 90; h.Session.Tick(h.Now); Equal(h.Session.State, SessionState.Stopping); Equal(h.Motions, motions); }
            });
            Test("fault during run stops and latches host idle", delegate {
                using (var h = new Harness()) { h.Run(); h.Device.FaultCode = 0x20; h.Advance(200); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1); }
            });
            Test("apply target does not reenable or extend duration", delegate {
                using (var h = new Harness()) { h.Session.Start(Speed(1, .2), h.Now); h.Advance(80); h.Session.Apply(Speed(-1, 100));
                    h.Advance(300); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1);
                    Assert(h.Device.TestTrace.Exists(delegate(string s) { return s.StartsWith("d001913BF800000"); }), "update not sent"); }
            });
            Test("position mode end-to-end in simulator", delegate {
                using (var h = new Harness()) { h.Session.Start(new MotionCommand(1, MotionMode.Position, -18, 1, 1, 1), h.Now); h.Advance(500);
                    Equal(h.Session.State, SessionState.Running); Equal(h.Session.LastFeedback.Mode, 3);
                    Assert(h.Session.LastFeedback.Position > -20, "position did not progress"); }
            });
            Test("disconnect during enable cannot start motion later", delegate {
                using (var h = new Harness()) { h.Session.Start(Speed(1, 5), h.Now); h.Advance(24);
                    Equal(h.Session.State, SessionState.Enabling); int motions = h.Motions;
                    h.Session.Stop(1, "disconnect", h.Now, true); h.Advance(300);
                    Equal(h.Session.State, SessionState.Disconnected); Equal(h.Enables, 1); Equal(h.Motions, motions); }
            });
            Test("serial failure closes connection and never retries enable", delegate {
                using (var h = new Harness()) { h.Run(); h.Device.FailWrites = true; h.Advance(50); Equal(h.Session.State, SessionState.Disconnected); Equal(h.Enables, 1); }
            });
            Test("golden current -0.5 A and sequence; six physical bytes", delegate {
                Equal(new MotionCommand(1, MotionMode.Current, -.5f, 1, 1, 5, 100).Frame(7).ToSlcan(), "d001614BF00000007");
                Reject(delegate { new MotionCommand(1, MotionMode.Current, -327.68f, 1, 1, 5); });
                Reject(delegate { new MotionCommand(1, MotionMode.Current, float.NaN, 1, 1, 5); });
                using (var h = new Harness()) {
                    h.Session.Start(new MotionCommand(1, MotionMode.Current, -.5f, 1, 1, 1, 100), h.Now); h.Advance(140);
                    Equal(h.Session.State, SessionState.Running); Equal(h.Session.LastFeedback.Mode, 5); Equal(h.Session.LastFeedback.Iq, -.5f); Equal(h.Enables, 1);
                    h.Session.Stop(1, "stop current", h.Now, false); int motions = h.Motions; h.Advance(200); Equal(h.Motions, motions);
                }
            });
            Test("all selectable rates schedule by their actual period", delegate {
                foreach (int hz in new int[] { 20, 25, 50, 100, 200 }) using (var h = new Harness()) {
                    var cmd = new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 0, hz);
                    Equal(cmd.PeriodMs, 1000.0 / hz); h.Session.Start(cmd, h.Now); h.Advance(80);
                    Equal(h.Session.State, SessionState.Running); int before = h.Motions;
                    for (int tick = 0; tick < 300; tick++) { h.Now++; h.Session.Tick(h.Now); }
                    int actual = h.Motions - before;
                    Assert(Math.Abs(actual - 300.0 * hz / 1000) <= 1, "wrong rate " + hz + ": " + actual);
                    Equal(h.Session.State, SessionState.Running);
                }
                Reject(delegate { new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 5, 10); });
                Reject(delegate { new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 5, 1000); });
            });
            Test("frequency change during active motion is rejected", delegate {
                using (var h = new Harness()) { h.Run(); bool rejected = false;
                    try { h.Session.Apply(new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 5, 100)); } catch (InvalidOperationException) { rejected = true; }
                    Assert(rejected, "rate changed during run"); Equal(h.Session.Active.FrequencyHz, 50); }
            });
            Test("human-readable preview and trace contain prefixed CAN bytes, no SLCAN", delegate {
                string description = Speed(1, 5).Frame(0).Description;
                Assert(description.Contains("CAN ID=0x001"), "missing ID prefix");
                Assert(description.Contains("0x13 0x3F 0x80 0x00 0x00"), "missing byte prefixes");
                using (var h = new Harness()) { var lines = new List<string>(); h.Session.Trace += lines.Add; h.Run();
                    Assert(lines.Exists(delegate(string s) { return s.StartsWith("TX CAN ID=0x001") && s.Contains("数据: 0x13"); }), "missing CAN trace");
                    foreach (string line in lines) { Assert(!line.Contains("d001") && !line.Contains("\\r"), "raw serial text leaked"); }
                }
                Equal(new CanFrame(1, new byte[0], true, false).ToSlcan(), "d0010");
            });
            Test("joint setting golden commands and unsupported preview commands", delegate {
                Equal(new SettingCommand(SettingKind.QueryMcuId, 1, 2).Frame().ToSlcan(), "d001105");
                Equal(new SettingCommand(SettingKind.ChangeId, 1, 2).Frame().ToSlcan(), "d0013020102");
                Equal(new SettingCommand(SettingKind.SetZero, 1, 2).Frame().ToSlcan(), "d001103");
                Equal(new SettingCommand(SettingKind.ResetId, 1, 2).Frame().ToSlcan(), "d000801D5A3F1E8C2B734");
                Equal(new SettingCommand(SettingKind.FanOn, 1, 2).Frame().ToSlcan(), "d00120401");
                Equal(new SettingCommand(SettingKind.FanOff, 1, 2).Frame().ToSlcan(), "d00120400");
                Equal(new SettingCommand(SettingKind.QueryVersion, 1, 2).Frame().ToSlcan(), "d401101");
                Reject(delegate { new SettingCommand(SettingKind.ChangeId, 1, 1); });
                Reject(delegate { new SettingCommand(SettingKind.ChangeId, 1, 256); });
            });
            Test("MCUID query decodes only 96 bits and never enables or stops", delegate {
                using (var h = new Harness()) { SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryMcuId, 1, 2), h.Now); h.Advance(20);
                    Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 0); Equal(h.Motions, 0);
                    Assert(result != null && result.Success && result.Text.EndsWith("0x0A 0x0B 0x0C"), "UID padding decoded");
                    Assert(!h.Device.TestTrace.Contains("d00121000"), "read-only query sent stop"); }
            });
            Test("broadcast ID query collects multiple responses without changing target", delegate {
                using (var h = new Harness()) { var ids = new List<int>(); h.Session.IdReceived += ids.Add;
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryId, 1, 2), h.Now);
                    h.Device.Inject(new CanFrame(0, new byte[] { 0x80, 9 }, true, false)); h.Advance(20);
                    Assert(ids.Contains(1) && ids.Contains(9), "lost broadcast reply"); Equal(h.Session.State, SessionState.Servicing);
                    h.Advance(1000); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 0); }
            });
            Test("ID change is sent once after acknowledged stop; new-ID acknowledgement accepted", delegate {
                using (var h = new Harness()) { SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.ChangeId, 1, 2), h.Now);
                    Assert(!h.Device.TestTrace.Contains("d0013020102"), "write before stop confirmation"); h.Advance(80);
                    Equal(h.Session.State, SessionState.Idle); Assert(result != null && result.NewId == 2 && result.Success, "new ID not accepted");
                    Equal(h.Device.TestTrace.FindAll(delegate(string s) { return s == "d0013020102"; }).Count, 1); Equal(h.Enables, 0);
                    h.Session.Start(new MotionCommand(2, MotionMode.Speed, 1, 1, 1, 5), h.Now); h.Advance(80); Equal(h.Session.State, SessionState.Running); }
            });
            Test("missing stop ACK prevents Flash setting", delegate {
                using (var h = new Harness()) { h.Device.DropStopAck = true;
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2), h.Now); h.Advance(1100);
                    Equal(h.Session.State, SessionState.Idle); Assert(!h.Device.TestTrace.Contains("d001103"), "zero written without stop ACK"); Equal(h.Enables, 0); }
            });
            Test("zero response preserves failure flag and stored float", delegate {
                using (var h = new Harness()) { SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                    h.Device.DropSettingAck = true; h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2), h.Now); h.Advance(30);
                    h.Device.Inject(new CanFrame(1, new byte[] { 0x83, 0, 0x41, 0x48, 0, 0 }, true, false)); h.Advance(10);
                    Assert(result != null && !result.Success && result.Text.Contains("12.5"), "zero failure hidden"); Equal(h.Session.State, SessionState.Idle); }
            });
            Test("wrong-ID, wrong-length and mismatched setting replies do not complete transaction", delegate {
                using (var h = new Harness()) { int results = 0; h.Session.SettingReceived += delegate { results++; }; h.Device.DropSettingAck = true;
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.ChangeId, 1, 2), h.Now); h.Advance(30);
                    h.Device.Inject(new CanFrame(1, new byte[] { 0x82, 1, 2 }, true, false));
                    h.Device.Inject(new CanFrame(2, new byte[] { 0x82, 3, 2 }, true, false));
                    h.Device.Inject(new CanFrame(2, new byte[] { 0x82, 1 }, true, false)); h.Advance(20);
                    Equal(results, 0); Equal(h.Session.State, SessionState.Servicing);
                    h.Advance(1100); Equal(h.Session.State, SessionState.Idle);
                    Equal(h.Device.TestTrace.FindAll(delegate(string s) { return s == "d0013020102"; }).Count, 1); }
            });
            Test("unsupported settings rejected before bus write", delegate {
                using (var h = new Harness()) foreach (SettingKind kind in new SettingKind[] { SettingKind.ResetId, SettingKind.FanOn, SettingKind.FanOff }) {
                    int count = h.Device.TestTrace.Count; bool blocked = false;
                    try { h.Session.ExecuteSetting(new SettingCommand(kind, 1, 2), h.Now); } catch (InvalidOperationException) { blocked = true; }
                    Assert(blocked, "unsupported command sent"); Equal(h.Device.TestTrace.Count, count); Equal(h.Session.State, SessionState.Idle); }
            });
            Test("display geometry fits scaled small and offset work areas without invalid split limits", delegate {
                foreach (int dpi in new[] { 96, 120, 144, 192 })
                    foreach (var area in new[] { new System.Drawing.Rectangle(0, 0, 1366, 728),
                        new System.Drawing.Rectangle(-1280, -50, 1280, 672), new System.Drawing.Rectangle(1920, 40, 1920, 1040) })
                    {
                        var requested = new System.Drawing.Rectangle(area.Right - 70, area.Bottom - 20, 2200, 1600);
                        var fitted = DisplayLayout.Fit(requested, area, dpi);
                        Assert(area.Contains(fitted), "window or title bar outside operating area");
                        var minimum = DisplayLayout.Minimum(area, dpi);
                        Assert(fitted.Width >= minimum.Width && fitted.Height >= minimum.Height, "minimum exceeds work area");
                        int space = fitted.Width - DisplayLayout.Pixels(10, dpi);
                        var panels = DisplayLayout.PaneMinimums(space, dpi);
                        Assert(panels.Width > 0 && panels.Height > 0 && panels.Width + panels.Height <= space, "invalid split limits");
                    }
                Equal(DisplayLayout.Scale(1800, 144, 96), 1200);
            });
            Test("CiH408 and E V1.2 hybrid commands match the protocol bit layouts", delegate {
                var fd = new MotionCommand(1, MotionMode.Hybrid, 10, 1, 1, 0, 50, MotorProfile.CiH408, 10, 2.5f, -2, -2);
                Equal(fd.Frame(7).ToSlcan(), "d001A110064001941200000C0000000FFFE07");
                var e = new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 200, MotorProfile.Can20B, 1000, 10, 0, 50);
                Equal(e.Frame(7).ToSlcan(), "t00180FFE117FFF7FF954");
                Reject(delegate { new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 50, MotorProfile.CiH408, 1.05f); });
                Reject(delegate { new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 200, MotorProfile.Can20B, 2001); });
            });
            Test("CiH408 rejects unencodable KD and previews the actual unsigned gain bytes", delegate {
                foreach (float kd in new[] { .003f, .000001f })
                    Reject(delegate { new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 50, MotorProfile.CiH408, 1.1f, kd); });
                var command = new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 50, MotorProfile.CiH408, 1.1f, .1f);
                CanFrame frame = command.Frame(0);
                PreviewField[] fields = SendPreview.Fields(frame);
                Equal(fields[1].Name, "KP 1.1"); Equal(fields[1].Hex(frame), "0x00 0x0B");
                Equal(fields[2].Name, "KD 0.1"); Equal(fields[2].Hex(frame), "0x00 0x01");
                var maximum = new MotionCommand(1, MotionMode.Hybrid, 0, 1, 1, 0, 50, MotorProfile.CiH408, 6553.5f, 6553.5f).Frame(0);
                Equal(maximum.Data[3], (byte)0xFF); Equal(maximum.Data[4], (byte)0xFF);
            });
            Test("E V1.2 planetary feedback decodes packed 16/12/12 fields and half-degree temperatures", delegate {
                var frame = new CanFrame(1, new byte[] { 0x20, 0xFF, 0xFF, 0x00, 0x0F, 0xFF, 101, 104 }, false, false);
                Feedback planet = Feedback.Decode(frame, MotorProfile.Can20BPlanetary);
                Assert(planet.HasTemperature && planet.Position > 359 && planet.Speed < -200, "wrong planetary fields");
                Equal(planet.Iq, 200f); Equal(planet.MotorTemperature, 25.5f); Equal(planet.MosTemperature, 27f);
                Feedback harmonic = Feedback.Decode(frame, MotorProfile.Can20B);
                Assert(!harmonic.HasTemperature && harmonic.Iq != planet.Iq, "same payload decoded with incorrect layout");
                Equal(planet.Mode, -1);
            });
            Test("the selected protocol queries the correct status, position and firmware version without writes", delegate {
                using (var h = new Harness(MotorProfile.Can20BPlanetary.DefaultSettings))
                {
                    SettingResult last = null; h.Session.SettingReceived += delegate(SettingResult r) { last = r; };
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryVersion, 1, 2, MotorProfile.Can20BPlanetary), h.Now);
                    h.Advance(300);
                    Assert(last != null && last.Text.Contains("28.00.00.01"), "E V1.2 version reply was dropped");
                    Equal(h.Device.TestTrace[3], "t401801FFFFFFFFFFFFFF");
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryPosition, 1, 2, MotorProfile.Can20BPlanetary), h.Now);
                    h.Advance(300);
                    Assert(last != null && last.Kind == SettingKind.QueryPosition && last.Text.Contains("当前位置"), "E V1.2 position reply was dropped");
                    Equal(h.Device.TestTrace[4], "t0018E001000000000000"); Equal(h.Session.MotionTxCount, 0L);
                    Refuse(delegate { h.Session.UpgradeFirmware(1, SampleFirmware(), FirmwareImage.ParseVersion("28.00.00.02"), h.Now); });
                }
                using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
                {
                    SettingResult last = null; h.Session.SettingReceived += delegate(SettingResult r) { last = r; };
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryStatus, 1, 2, MotorProfile.CiH408), h.Now);
                    h.Advance(300); Equal(h.Device.TestTrace[4], "d001117");
                    Assert(last != null && last.Kind == SettingKind.QueryStatus && h.Session.LastFeedback != null, "CiH408 status reply was dropped");
                    Equal(h.Session.MotionTxCount, 0L);
                }
            });
            VerifyFirmwareUpgrade();
            Test("firmware version uses one read-only CAN FD request and accepts the selected profile reply", delegate {
                using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
                {
                    var command = new SettingCommand(SettingKind.QueryVersion, 1, 2, MotorProfile.CiH408);
                    Equal(SendPreview.Fields(command.Frame())[0].Name, "指令：查询版本号");
                    SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                    int writes = h.Device.TestTrace.Count;
                    h.Session.ExecuteSetting(command, h.Now);
                    h.Advance(1010);
                    Equal(h.Session.State, SessionState.Idle);
                    Equal(h.Device.TestTrace.Count, writes + 1);
                    Equal(h.Device.TestTrace[writes], "d401101");
                    Assert(result != null && result.Success && result.Kind == SettingKind.QueryVersion, "version reply not accepted");
                    const string version = "7D.FE.0A.F1";
                    Equal(result.Text, "关节 1 固件版本：" + version);
                    Equal(result.NewId, 0);
                }
                var classic = new SettingCommand(SettingKind.QueryVersion, 1, 2, MotorProfile.Can20B);
                Equal(classic.Frame().ToSlcan(), "t401801FFFFFFFFFFFFFF");
            });
            Test("firmware version filters malformed and unrelated replies and times out without a retry", delegate {
                using (var h = new Harness())
                {
                    h.Device.DropSettingAck = true;
                    string stateText = null; h.Session.StateChanged += delegate(SessionState state, string text) { stateText = text; };
                    int replies = 0; h.Session.SettingReceived += delegate { replies++; };
                    int writes = h.Device.TestTrace.Count;
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryVersion, 2, 1), h.Now);
                    var version = new byte[] { 0x81, 0x7D, 0x0E, 0x00, 0x96 };
                    h.Device.Inject(new CanFrame(0x401, version, true, true));
                    h.Device.Inject(new CanFrame(0x402, version, false, false));
                    h.Device.Inject(new CanFrame(0x402, new byte[] { 0x01 }, true, false));
                    h.Device.Inject(new CanFrame(0x402, new byte[] { 0x81, 0x7D, 0x0E, 0x96 }, true, true));
                    h.Advance(20);
                    Equal(h.Session.State, SessionState.Servicing);
                    h.Advance(1000);
                    Equal(h.Session.State, SessionState.Idle);
                    Assert(stateText.Contains("版本查询超时"), "missing version timeout");
                    h.Device.Inject(new CanFrame(0x402, version, true, true)); h.Advance(20);
                    Equal(replies, 0);
                    Equal(h.Device.TestTrace.Count, writes + 1);
                    Equal(h.Device.TestTrace[writes], "d402101");
                }
            });
            Test("settings cannot interrupt an active run; stop cancels waiting Flash request", delegate {
                using (var h = new Harness()) { h.Run(); bool blocked = false;
                    try { h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2), h.Now); } catch (InvalidOperationException) { blocked = true; }
                    Assert(blocked, "setting accepted while running"); }
                using (var h = new Harness()) { h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2), h.Now);
                    h.Session.Stop(1, "cancel", h.Now, false); h.Advance(200);
                    Assert(!h.Device.TestTrace.Contains("d001103"), "cancelled setting sent later"); Equal(h.Session.State, SessionState.Idle); }
            });
            Test("test-frame selectors match protocol 5.2", delegate {
                for (int i = 0; i <= 5; i++) Equal(ReplyText.SelectTestFrame(1, i).ToSlcan(), "d0012200" + i);
                Reject(delegate { ReplyText.SelectTestFrame(1, 6); }); Reject(delegate { ReplyText.SelectTestFrame(0, 1); });
            });
            Test("test frames decode signed scaled integers, floats, sequence and raw gain", delegate {
                string a1 = ReplyText.Describe(ReplyText.TestExample(1, 1)); Assert(a1.Contains("-10 / -20") && a1.Contains("0.25") && a1.Contains("前馈力矩: -1"), "A1 decode");
                string a2 = ReplyText.Describe(ReplyText.TestExample(1, 2)); Assert(a2.Contains("-0.5 A") && a2.Contains("-0.25 A") && a2.Contains("26.5 / 27.5") && a2.Contains("0x07"), "A2 decode");
                string a3 = ReplyText.Describe(ReplyText.TestExample(1, 3)); Assert(a3.Contains("12.5") && a3.Contains("192.5"), "A3 decode");
                Assert(ReplyText.Describe(ReplyText.TestExample(1, 5)).Contains("10.020 s"), "A5 time decode");
                string a4 = ReplyText.Describe(ReplyText.TestExample(1, 4)); Assert(a4.Contains("25") && a4.Contains("4660"), "A4 gain scaling guessed");
                Equal(ReplyText.Describe(new CanFrame(1, new byte[] { 0xA2, 0 }, true, false)), "");
                Equal(ReplyText.Describe(new CanFrame(1, new byte[] { 0xA4, 25 }, true, false)), "");
            });
            Test("test frames cannot substitute default status or keep motion alive", delegate {
                using (var h = new Harness()) { h.Run(); h.Device.DropStatus = true; int received = 0;
                    h.Session.TestFrameReceived += delegate { received++; };
                    for (int i = 0; i < 6; i++) { h.Device.Inject(ReplyText.TestExample(1, 2)); h.Advance(20); }
                    Assert(received > 0, "test frames not surfaced"); h.Advance(200); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1); }
            });
            Test("position updates 20 to 15 to 10 to 30 reach new targets without reenable", delegate {
                using (var h = new Harness()) {
                    h.Session.Start(new MotionCommand(1, MotionMode.Position, 20, 100, 1, 0), h.Now); h.Advance(250);
                    Equal(h.Session.State, SessionState.Running); Equal(h.Session.LastMotionSent.Target, 20f);
                    foreach (float target in new float[] { 15, 10, 30 }) {
                        h.Session.Apply(new MotionCommand(1, MotionMode.Position, target, 10, 1, 0)); h.Advance(450);
                        Equal(h.Session.State, SessionState.Running); Equal(h.Session.LastMotionSent.Target, target);
                        Assert(Math.Abs(h.Session.LastFeedback.Position - target) < .01f, "position target not followed: " + target);
                        Equal(h.Enables, 1);
                    }
                }
            });
            Test("position apply changes full reference snapshot on next actual send", delegate {
                using (var h = new Harness()) {
                    h.Session.Start(new MotionCommand(1, MotionMode.Position, 20, 1, 1, 0), h.Now); h.Advance(80);
                    var previous = h.Session.LastMotionSent;
                    var edited = new MotionCommand(1, MotionMode.Position, -30, 2, .5f, 0);
                    h.Session.Apply(edited); Assert(object.ReferenceEquals(h.Session.LastMotionSent, previous), "UI acceptance presented as sent");
                    h.Advance(30); Equal(h.Session.LastMotionSent.Target, -30f); Equal(h.Session.LastMotionSent.SpeedLimit, 2f); Equal(h.Session.LastMotionSent.CurrentLimit, .5f);
                    string last = h.Device.TestTrace.FindLast(delegate(string s) { return s.StartsWith("d001A12"); }); CanFrame frame;
                    Assert(Protocol.TryParse(last, out frame), "last position frame invalid");
                    Equal(Protocol.ReadFloat(frame.Data, 1), -30f); Equal(Protocol.ReadFloat(frame.Data, 5), 2f); Equal(Protocol.ReadFloat(frame.Data, 9), .5f); Equal(h.Enables, 1);
                }
            });
            Test("failed write never confirms a reference as sent", delegate {
                using (var h = new Harness()) { h.Run(); var previous = h.Session.LastMotionSent; h.Device.FailWrites = true;
                    h.Session.Apply(Speed(2, 0)); h.Advance(40); Equal(h.Session.State, SessionState.Disconnected);
                    Assert(object.ReferenceEquals(h.Session.LastMotionSent, previous), "failed reference confirmed"); }
            });
            Test("current reference can change sign while running", delegate {
                using (var h = new Harness()) { h.Session.Start(new MotionCommand(1, MotionMode.Current, -.5f, 1, 1, 0), h.Now); h.Advance(80);
                    h.Session.Apply(new MotionCommand(1, MotionMode.Current, .25f, 1, 1, 0)); h.Advance(100);
                    Equal(h.Session.LastMotionSent.Target, .25f); Equal(h.Session.LastFeedback.Iq, .25f); Equal(h.Enables, 1); }
            });
            Test("reference identity includes position limits but ignores duration and unused fields", delegate {
                var p = new MotionCommand(1, MotionMode.Position, 20, 1, 1, 5);
                Assert(p.SameReferences(new MotionCommand(1, MotionMode.Position, 20, 1, 1, 100)), "duration considered reference");
                Assert(!p.SameReferences(new MotionCommand(1, MotionMode.Position, 20, 2, 1, 5)), "speed limit change lost");
                Assert(!p.SameReferences(new MotionCommand(1, MotionMode.Position, 20, 1, .5f, 5)), "current limit change lost");
                Assert(!p.SameReferences(new MotionCommand(2, MotionMode.Position, 20, 1, 1, 5)), "ID change lost");
                Assert(!p.SameReferences(new MotionCommand(1, MotionMode.Speed, 20, 1, 1, 5)), "mode change lost");
                Assert(new MotionCommand(1, MotionMode.Current, .5f, 1, 1, 5).SameReferences(new MotionCommand(1, MotionMode.Current, .5f, 2, 2, 5)), "unused current-mode fields compared");
            });
            Test("rapid repeated applies use latest snapshot, preserve run deadline and one enable", delegate {
                using (var h = new Harness()) { h.Session.Start(new MotionCommand(1, MotionMode.Position, 20, 1, 1, .3), h.Now); h.Advance(80);
                    for (int i = 0; i < 100; i++) h.Session.Apply(new MotionCommand(1, MotionMode.Position, i, 1, 1, 100));
                    h.Advance(30); Equal(h.Session.LastMotionSent.Target, 99f); h.Advance(400);
                    Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1); }
            });
            Test("curve samples preserve feedback units and receive-time spacing in a UI batch", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 3, Position = 721.25f, Speed = -2.5f, Iq = -.75f };
                Assert(h.Add(100, f), "sample rejected"); f.Position = 722; h.Add(100.02, f); h.Add(100.04, f);
                Equal(h.At(0).Position, 721.25f); Equal(h.At(0).Speed, -2.5f); Equal(h.At(0).Iq, -.75f);
                Assert(Math.Abs(h.At(1).Seconds - .02) < .000001 && Math.Abs(h.At(2).Seconds - .04) < .000001, "timestamps collapsed to repaint time");
            });
            Test("captured CiH408 hybrid feedback reaches both CAN plot histories", delegate {
                CanFrame frame;
                Assert(Protocol.TryParse("d001A8020003F1132003D617D6400194D4F60", out frame), "captured frame did not parse");
                Feedback sample = Feedback.Decode(frame);
                Assert(sample != null && sample.Mode == 2 && sample.Errors == 0, "wrong hybrid frame classification");
                Assert(Math.Abs(sample.Position - .5672f) < .0001f && Math.Abs(sample.Speed - .05505f) < .0001f, "wrong feedback units");
                Equal(sample.Iq, .25f);

                var plots = new FeedbackHistory();
                var scope = new CanFeedbackHistory();
                Assert(plots.Add(10, sample), "hybrid feedback dropped from CAN plots");
                scope.Add(10, sample);
                Equal(plots.At(0).Mode, 2); Equal(plots.At(0).Iq, .25f);
                Equal(scope.Count, 1); Equal(scope.Last.Value.Value(2), .25f);
                foreach (int marker in new[] { 0, 1, 6 })
                {
                    sample.Mode = marker;
                    Assert(!plots.Add(11, sample), "non-motion mode accepted");
                    scope.Add(11, sample);
                }
                Equal(scope.Count, 1);
            });
            Test("curves reject stop-enable markers, nonfinite feedback and backward time", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 4, Speed = 1 };
                h.Add(10, f); Assert(!h.Add(9, f), "backward time accepted");
                Assert(!h.Add(double.NaN, f) && !h.Add(double.PositiveInfinity, f) && !h.Add(-1, f), "invalid time accepted");
                f.Mode = 0; Assert(!h.Add(11, f), "stop marker plotted as zero"); f.Mode = 1; Assert(!h.Add(11, f), "enable marker plotted");
                f.Mode = 4; f.Position = float.NaN; Assert(!h.Add(11, f), "nonfinite angle accepted"); f.Position = 0; f.Iq = float.PositiveInfinity;
                Assert(!h.Add(11, f) && !h.Add(11, null), "invalid feedback accepted"); Equal(h.Count, 1);
            });
            Test("curve ring remains bounded and ordered after capacity overflow", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 4 };
                for (int i = 0; i < FeedbackHistory.Capacity + 10; i++) { f.Speed = i; h.Add(i * .001, f); }
                Equal(h.Count, FeedbackHistory.Capacity); Equal(h.At(0).Speed, 10f); Equal(h.At(h.Count - 1).Speed, 24009f);
                Assert(h.At(h.Count - 1).Seconds > h.At(0).Seconds, "ring order reversed");
            });
            Test("curve retention removes old samples without resetting elapsed time", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 3, Position = -20 };
                h.Add(1000, f); h.Add(1119, f); h.Add(1121, f); Equal(h.Count, 2); Equal(h.At(0).Seconds, 119d); Equal(h.LatestSeconds, 121d);
                h.Add(1300, f); Equal(h.Count, 1); Equal(h.LatestSeconds, 300d);
            });
            Test("curve window snapshots are stable while acquisition continues; clear resets origin", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 5 };
                h.Add(20, f); f.Iq = -1; h.Add(25, f); f.Iq = .5f; h.Add(30, f);
                FeedbackSample[] frozen = h.Snapshot(4, 10); Equal(frozen.Length, 2);
                f.Iq = 2; h.Add(35, f); Equal(frozen.Length, 2); Equal(frozen[1].Iq, .5f);
                h.Clear(); Equal(h.Count, 0); Equal(h.LatestSeconds, 0d); h.Add(500, f); Equal(h.At(0).Seconds, 0d);
            });
            Test("curve CSV retains signed feedback and uses invariant decimals", delegate {
                CultureInfo previous = System.Threading.Thread.CurrentThread.CurrentCulture;
                try {
                    System.Threading.Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                    var h = new FeedbackHistory(); h.Add(0, new Feedback { Mode = 3, Position = -365.5f, Speed = 1.25f, Iq = -.5f });
                    var writer = new StringWriter(); h.WriteCsv(writer); string csv = writer.ToString();
                    Assert(csv.Contains("elapsed_s,firmware_mode,output_angle_deg,output_speed_rpm,iq_A"), "CSV units missing");
                    Assert(csv.Contains("0.000000,3,-365.5,1.25,-0.5"), "CSV values or delimiters changed by locale");
                } finally { System.Threading.Thread.CurrentThread.CurrentCulture = previous; }
            });
            Test("curve data preserves real gaps without interpolated or synthetic zero samples", delegate {
                var h = new FeedbackHistory(); var f = new Feedback { Mode = 4, Speed = -1, Iq = .3f };
                h.Add(10, f); h.Add(10.02, f); h.Add(11, f); FeedbackSample[] samples = h.Snapshot(0, 2);
                Equal(samples.Length, 3); Assert(samples[2].Seconds - samples[1].Seconds > .9, "gap removed");
                Equal(samples[2].Speed, -1f); Equal(samples[2].Iq, .3f);
            });
            Test("wheel X zoom preserves cursor time and leaves Y unchanged", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(10, 30), Y = new PlotAxisRange(-4, 6) };
                double anchor = view.X.Minimum + view.X.Span * .25;
                view.Zoom(PlotZoomRegion.XAxis, 120, .25, .8);
                Assert(Math.Abs(view.X.Span - 16) < 1e-10, "X zoom step wrong");
                Assert(Math.Abs(view.X.Minimum + view.X.Span * .25 - anchor) < 1e-10, "cursor time moved");
                Equal(view.Y.Minimum, -4d); Equal(view.Y.Maximum, 6d);
                view.Zoom(PlotZoomRegion.XAxis, -120, .25, .8);
                Assert(Math.Abs(view.X.Minimum - 10) < 1e-10 && Math.Abs(view.X.Maximum - 30) < 1e-10, "opposite scroll not reversible");
            });
            Test("wheel Y zoom is local to its plot and preserves cursor value", delegate {
                var first = new PlotViewport { Y = new PlotAxisRange(-10, 10) }; var second = new PlotViewport();
                first.Zoom(PlotZoomRegion.YAxis, 120, .1, .75);
                Equal(first.X.Span, 30d); Equal(second.Y.Span, 2.48d);
                Assert(Math.Abs(first.Y.Span - 16) < 1e-10 && Math.Abs(first.Y.Minimum + first.Y.Span * .75 - 5) < 1e-10, "Y anchor changed");
            });
            Test("plot-area wheel zoom preserves XY range ratio", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(5, 25), Y = new PlotAxisRange(-3, 7) };
                double ratio = view.Y.Span / view.X.Span;
                view.Zoom(PlotZoomRegion.PlotArea, 120, .4, .6);
                Assert(Math.Abs(view.Y.Span / view.X.Span - ratio) < 1e-10, "XY zoom distorted aspect ratio");
                Assert(Math.Abs(view.X.Minimum + view.X.Span * .4 - 13) < 1e-10, "XY time anchor moved");
                Assert(Math.Abs(view.Y.Minimum + view.Y.Span * .6 - 3) < 1e-10, "XY value anchor moved");
            });
            Test("repeated wheel zoom stays finite, ordered and within retention scale", delegate {
                var view = new PlotViewport();
                for (int i = 0; i < 2000; i++) view.Zoom(PlotZoomRegion.PlotArea, 120, 0, .5);
                Assert(view.X.Minimum >= 0 && view.X.Span >= .009999 && view.Y.Span > 0, "zoom-in collapsed ranges");
                for (int i = 0; i < 2000; i++) view.Zoom(PlotZoomRegion.PlotArea, -120, 0, .5);
                Assert(view.X.Span <= FeedbackHistory.RetentionSeconds && view.Y.Span <= 1.000001e40 && !double.IsInfinity(view.Y.Span), "zoom-out escaped bounds");
            });
            Test("invalid ranges rejected and empty wheel events leave ranges intact", delegate {
                Reject(delegate { new PlotAxisRange(1, 1); }); Reject(delegate { new PlotAxisRange(double.NaN, 2); });
                var view = new PlotViewport();
                Assert(!view.Zoom(PlotZoomRegion.None, 120, .5, .5) && !view.Zoom(PlotZoomRegion.PlotArea, 0, .5, .5), "empty wheel changed view");
                Equal(view.X.Span, 30d); Equal(view.Y.Span, 2.48d);
            });
            Test("X drag follows the pointer without changing span or Y", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(10, 30), Y = new PlotAxisRange(-4, 6) };
                view.Pan(PlotZoomRegion.XAxis, .25, .75);
                Equal(view.X.Minimum, 5d); Equal(view.X.Maximum, 25d); Equal(view.Y.Minimum, -4d); Equal(view.Y.Span, 10d);
            });
            Test("Y drag is independent and preserves its scale", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(10, 30), Y = new PlotAxisRange(-4, 6) };
                var other = new PlotViewport(); view.Pan(PlotZoomRegion.YAxis, .5, .2);
                Equal(view.Y.Minimum, -2d); Equal(view.Y.Maximum, 8d); Equal(view.X.Minimum, 10d); Equal(other.Y.Minimum, -1.24d);
            });
            Test("plot drag moves XY while keeping zoom ratio", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(10, 30), Y = new PlotAxisRange(-4, 6) };
                view.Pan(PlotZoomRegion.PlotArea, -.5, -.3);
                Equal(view.X.Minimum, 20d); Equal(view.X.Span, 20d); Equal(view.Y.Minimum, -7d); Equal(view.Y.Span, 10d);
                view.Pan(PlotZoomRegion.PlotArea, .5, .3);
                Equal(view.X.Minimum, 10d); Equal(view.Y.Minimum, -4d);
            });
            Test("drag clamps elapsed time at zero without collapsing the window", delegate {
                var view = new PlotViewport { X = new PlotAxisRange(2, 12) };
                view.Pan(PlotZoomRegion.XAxis, 20, 0); Equal(view.X.Minimum, 0d); Equal(view.X.Span, 10d);
                Reject(delegate { view.X.Shift(double.NaN, true); }); Reject(delegate { view.Y.Shift(double.PositiveInfinity, false); });
            });
            Test("ticks use readable steps anchored to numeric multiples instead of viewport edges", delegate {
                var ticks = new PlotTicks(new PlotAxisRange(.544, 30.54), 6);
                Equal(ticks.Step, 5d); Equal(ticks.Values[0], 5d); Equal(ticks.Values[ticks.Values.Length - 1], 30d);
                var y = new PlotTicks(new PlotAxisRange(19.07, 42.24), 4);
                Equal(y.Step, 10d); Equal(y.Label(y.Values[0]), "20");
            });
            Test("direct wheel customizes only its axis and restores automatic tracking independently", delegate {
                var view = new PlotViewport(); Assert(view.AutoX && view.AutoY, "not automatic initially");
                view.Zoom(PlotZoomRegion.XAxis, 120, .5, .5); Assert(!view.AutoX && view.AutoY, "X wheel changed Y auto state");
                view.RestoreAutomatic(PlotZoomRegion.XAxis); Assert(view.AutoX && view.AutoY, "X auto not restored");
                view.Zoom(PlotZoomRegion.YAxis, 120, .5, .5); Assert(view.AutoX && !view.AutoY, "Y wheel changed X auto state");
                view.RestoreAutomatic(PlotZoomRegion.YAxis); Assert(view.AutoX && view.AutoY, "Y auto not restored");
                view.Zoom(PlotZoomRegion.PlotArea, 120, .5, .5); Assert(!view.AutoX && !view.AutoY, "XY wheel did not customize both");
                view.RestoreAutomatic(PlotZoomRegion.XAxis); Assert(view.AutoX && !view.AutoY, "single reset changed the other axis");
                view.RestoreAutomatic(PlotZoomRegion.PlotArea); Assert(view.AutoX && view.AutoY, "full auto reset failed");
            });
            Test("pan changes only touched automatic flags and empty wheel leaves automatic state intact", delegate {
                var view = new PlotViewport(); view.Zoom(PlotZoomRegion.None, 120, .5, .5); view.Zoom(PlotZoomRegion.PlotArea, 0, .5, .5);
                Assert(view.AutoX && view.AutoY, "empty wheel disabled auto");
                view.Pan(PlotZoomRegion.XAxis, .1, .1); Assert(!view.AutoX && view.AutoY, "X pan changed Y state");
                view.RestoreAutomatic(PlotZoomRegion.PlotArea); view.Pan(PlotZoomRegion.YAxis, .1, .1);
                Assert(view.AutoX && !view.AutoY, "Y pan changed X state");
                view.RestoreAutomatic(PlotZoomRegion.PlotArea); view.Pan(PlotZoomRegion.PlotArea, .1, .1);
                Assert(!view.AutoX && !view.AutoY, "plot pan failed");
            });
            Test("annotation cards keep an exact data-point corner in all four drag quadrants", delegate {
                var anchor = new System.Drawing.PointF(123.5f, 78.25f); var size = new System.Drawing.SizeF(110, 43);
                foreach (PlotLabelQuadrant quadrant in Enum.GetValues(typeof(PlotLabelQuadrant)))
                {
                    System.Drawing.RectangleF box = PlotAnnotation.Bounds(anchor, size, quadrant);
                    Equal(box.Size, size);
                    Assert((box.Left == anchor.X || box.Right == anchor.X) && (box.Top == anchor.Y || box.Bottom == anchor.Y), "card detached from point");
                    var center = new System.Drawing.PointF(box.Left + box.Width / 2, box.Top + box.Height / 2);
                    Equal(PlotAnnotation.Direction(anchor, center), quadrant);
                }
            });
            Test("panning moves grid positions while preserving globally aligned tick values", delegate {
                var first = new PlotTicks(new PlotAxisRange(.544, 30.544), 6);
                var next = new PlotTicks(new PlotAxisRange(2.544, 32.544), 6);
                Equal(first.Step, next.Step); Equal(first.Values[0], next.Values[0]);
                Assert((first.Values[0] - .544) / 30 != (next.Values[0] - 2.544) / 30, "grid stuck to pixel divisions");
                var zoomed = new PlotTicks(new PlotAxisRange(2.544, 14.544), 6); Equal(zoomed.Step, 2d);
            });
            Test("fractional and negative ticks have exact readable labels and no negative zero", delegate {
                var ticks = new PlotTicks(new PlotAxisRange(-.0031, .0031), 6);
                Equal(ticks.Step, .002d); Equal(ticks.Label(ticks.Values[0]), "-0.002");
                Equal(ticks.Label(0), "0"); Equal(ticks.Label(ticks.Values[ticks.Values.Length - 1]), "0.002");
            });
            Test("tiny and huge ranges have bounded ordered ticks with distinct labels", delegate {
                foreach (PlotAxisRange range in new PlotAxisRange[] { new PlotAxisRange(-2e-9, 4e-9),
                    new PlotAxisRange(-1e40, 1e40), new PlotAxisRange(999999999, 999999999.01) })
                {
                    var ticks = new PlotTicks(range, 6); Assert(ticks.Values.Length >= 2 && ticks.Values.Length <= 9, "tick count escaped bounds");
                    var labels = new HashSet<string>();
                    foreach (double value in ticks.Values)
                    { Assert(value >= range.Minimum - ticks.Step * 1e-9 && value <= range.Maximum + ticks.Step * 1e-9, "tick outside view");
                        Assert(labels.Add(ticks.Label(value)), "tick labels collided"); }
                }
            });
            Test("short plots retain multiple useful Y ticks instead of only a zero line", delegate {
                var ticks = new PlotTicks(new PlotAxisRange(-1.24, 1.24), 2);
                Equal(ticks.Step, 1d); Equal(ticks.Values.Length, 3);
                var offset = new PlotTicks(new PlotAxisRange(10.1, 11.9), 2);
                Assert(offset.Values.Length >= 2, "short plot lost its value scale");
            });
            Test("default connection retains original adapter commands and golden frame flags", delegate {
                var options = CanConnectionSettings.Default;
                Equal(options.NominalBitRate, 1000000); Equal(options.DataBitRate, 5000000); Equal(options.SerialBaudRate, 1000000); Equal(options.Brs, false);
                Equal(string.Join(",", options.ConfigurationCommands), "C,S8,Y5,O");
                Equal(options.FormatFrame(Speed(1, 5).Frame(0)).ToSlcan(), "d0019133F8000003F800000000000");
            });
            Test("connection rejects unsupported rates and returns immutable option lists", delegate {
                Reject(delegate { new CanConnectionSettings(123456, 5000000, 1000000, false); });
                Reject(delegate { new CanConnectionSettings(1000000, 8000000, 1000000, false); });
                Reject(delegate { new CanConnectionSettings(1000000, 5000000, 12345, false); });
                int[] rates = CanConnectionSettings.NominalRates; rates[0] = 123;
                Equal(CanConnectionSettings.NominalRates[0], 10000);
                string[] commands = CanConnectionSettings.Default.ConfigurationCommands; commands[0] = "O";
                Equal(CanConnectionSettings.Default.ConfigurationCommands[0], "C");
            });
            Test("all supported adapter rate selections map to exact SLCAN presets", delegate {
                int[] rates = CanConnectionSettings.NominalRates; string[] commands = { "S0", "S1", "S2", "S3", "S4", "S5", "S6", "S8" };
                for (int i = 0; i < rates.Length; i++) foreach (int data in CanConnectionSettings.DataRates)
                {
                    var options = new CanConnectionSettings(rates[i], data, 1000000, true);
                    Equal(options.ConfigurationCommands[1], commands[i]); Equal(options.ConfigurationCommands[2], data == 2000000 ? "Y2" : "Y5");
                }
            });
            Test("custom connection applies rates and BRS to settings, motion, enable and stop without reenable", delegate {
                using (var h = new Harness(new CanConnectionSettings(125000, 2000000, 921600, true)))
                {
                    Equal(string.Join(",", h.Device.TestTrace.GetRange(0, 4).ToArray()), "C,S4,Y2,O");
                    var sent = new List<CanFrame>(); h.Session.FrameTraced += delegate(bool tx, CanFrame f) { if (tx) sent.Add(f); };
                    h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryMcuId, 1, 2), h.Now); h.Advance(30);
                    Equal(h.Session.State, SessionState.Idle);
                    h.Session.Start(Speed(1, .3), h.Now); h.Advance(80); Equal(h.Session.State, SessionState.Running);
                    h.Session.Apply(Speed(-1, 100)); h.Advance(400); Equal(h.Session.State, SessionState.Idle);
                    Equal(h.Device.TestTrace.FindAll(delegate(string line) { return line == "b00121001"; }).Count, 1);
                    Assert(h.Device.TestTrace.Contains("b001105") && h.Device.TestTrace.Contains("b00121000") &&
                        h.Device.TestTrace.Exists(delegate(string line) { return line.StartsWith("b001913BF800000"); }), "custom flags not used on wire");
                    foreach (CanFrame frame in sent) Assert(frame.Fd && frame.Brs, "trace differs from wire format");
                }
            });
            Test("reconnecting with defaults clears previous BRS and custom rates", delegate {
                using (var h = new Harness(new CanConnectionSettings(500000, 2000000, 115200, true)))
                {
                    h.Session.Stop(1, "disconnect", h.Now, true); h.Advance(200); Equal(h.Session.State, SessionState.Disconnected);
                    var replacement = new SimulatedTransport { RecordTrace = true };
                    h.Session.Connect(replacement, 1, h.Now); h.Advance(200); h.Run();
                    Equal(string.Join(",", replacement.TestTrace.GetRange(0, 4).ToArray()), "C,S8,Y5,O");
                    Assert(replacement.TestTrace.Contains("d00121001"), "BRS leaked into default reconnect");
                }
            });
            Test("motion preview covers every physical byte exactly once using protocol one-based numbering", delegate {
                foreach (MotionCommand command in new MotionCommand[] { Speed(-1, 5), new MotionCommand(1, MotionMode.Position, 45.5f, 2, .5f, 5),
                    new MotionCommand(1, MotionMode.Current, -.5f, 1, 1, 5) })
                {
                    CanFrame frame = command.Frame(7); var covered = new int[frame.Data.Length];
                    foreach (PreviewField field in SendPreview.Fields(frame))
                        for (int i = field.FirstByte - 1; i < field.FirstByte - 1 + field.Length; i++) covered[i]++;
                    foreach (int count in covered) Equal(count, 1);
                    Equal(SendPreview.Fields(frame)[1].Range, "Byte2-5");
                }
            });
            Test("preview decodes signed float bytes and distinguishes effective length from FD padding", delegate {
                CanFrame frame = Speed(-1, 5).Frame(7); PreviewField[] fields = SendPreview.Fields(frame);
                Equal(fields[1].Hex(frame), "0xBF 0x80 0x00 0x00"); Equal(fields[3].Range, "Byte10"); Equal(fields[3].Hex(frame), "0x07");
                Equal(fields[4].Range, "Byte11-12"); Equal(fields[4].Hex(frame), "0x00 0x00");
                string text = SendPreview.Describe(frame);
                Assert(fields[1].Name.Contains("目标速度 -1 rpm") && text.Contains("速度(rpm)") && text.Contains("12 字节") &&
                    text.Contains("有效 10") && text.Contains("DLC 0x9"), "ambiguous length or units");
                string position = SendPreview.Describe(new MotionCommand(1, MotionMode.Position, 20, 2, .5f, 5).Frame(0));
                Assert(position.Contains("Byte6-9") && position.Contains("Byte10-13") && position.Contains("Byte14") && position.Contains("Byte15-16") && position.Contains("有效 14"), "position field layout wrong");
            });
            Test("all supported setting and enable previews map actual payload bytes and selected flags", delegate {
                foreach (CanFrame frame in new CanFrame[] { Protocol.QueryId(), Protocol.Enable(1, true), Protocol.Enable(1, false),
                    new SettingCommand(SettingKind.QueryMcuId, 1, 2).Frame(), new SettingCommand(SettingKind.ChangeId, 1, 2).Frame(),
                    new SettingCommand(SettingKind.SetZero, 1, 2).Frame() })
                {
                    int count = 0; foreach (PreviewField field in SendPreview.Fields(frame)) count += field.Length;
                    Equal(count, frame.Data.Length);
                    Assert(SendPreview.Describe(new CanConnectionSettings(1000000, 5000000, 1000000, true).FormatFrame(frame)).Contains("BRS 开启"), "preview ignores selected flags");
                }
                Equal(SendPreview.Fields(Protocol.QueryId())[0].Range, "Byte1-8");
            });
            ProfileTests();
            LoggingTests.RunCan(Test);
            Console.WriteLine("ALL " + passed + " TESTS PASSED. No physical port opened."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + passed + " tests: " + ex); return 1; }
    }

    static MotionCommand Command(MotorProfile p, MotionMode mode, float target, float speed = 1, float current = .5f, double duration = 0)
    { return new MotionCommand(1, mode, target, speed, current, duration, p.DefaultFrequency, p); }
    static CanFrame Classic(params byte[] bytes) { return new CanFrame(1, bytes, false, false); }
    static void Refuse(Action action)
    { bool refused = false; try { action(); } catch (InvalidOperationException) { refused = true; } Assert(refused, "Invalid operation accepted"); }
    static void ProfileTests()
    {
        Test("protocol choices and CiH408 default adapter settings", delegate {
            MotorProfile[] choices = MotorProfile.All;
            Equal(choices.Length, 2);
            Equal(choices[0], MotorProfile.CiH408); Equal(choices[1], MotorProfile.Can20B);
            Equal(string.Join(",", MotorProfile.CiH408.DefaultSettings.ConfigurationCommands), "C,S8,Y5,O");
            Assert(!MotorProfile.CiH408.DefaultSettings.Brs && MotorProfile.CiH408.Fd, "CiH408 default flags");
        });
        Test("CiH408 golden FD payloads retain output units, sequence and physical padding", delegate {
            Equal(Command(MotorProfile.CiH408, MotionMode.Speed, 150, 1, 86).Frame(7).ToSlcan(), "d0019134316000042AC0000070000");
            Equal(Command(MotorProfile.CiH408, MotionMode.Position, -90, 150, 86).Frame(9).ToSlcan(), "d001A12C2B400004316000042AC0000090000");
            Equal(Command(MotorProfile.CiH408, MotionMode.Current, -86).Frame(4).ToSlcan(), "d001614C2AC000004");
            string preview = SendPreview.Describe(Command(MotorProfile.CiH408, MotionMode.Position, -90, 150, 86).Frame(9));
            Assert(preview.Contains("Byte6-9") && preview.Contains("Byte10-13") && preview.Contains("有效 14"), "CiH408 preview lost byte mapping");
        });
        Test("CiH408 feedback uses its own profile with unchanged mode, units and constant voltage field", delegate {
            Feedback f = Feedback.Decode(ReplyText.TestExample(1, 0), MotorProfile.CiH408);
            Equal(f.Profile, MotorProfile.CiH408); Equal(f.Mode, 4); Equal(f.Position, -20f); Equal(f.Speed, 1f);
            Equal(f.Iq, .5f); Equal(f.ProtocolVoltage, 48f);
            var history = new FeedbackHistory(); Assert(history.Add(1, f), "CiH408 telemetry not accepted for curves");
            Equal(history.At(0).Speed, 1f);
        });
        Test("CiH408 applies full position snapshot without reenable, deadline extension or cross-profile updates", delegate {
            using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
            {
                Refuse(delegate { h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Speed, 1), h.Now); });
                h.Session.Start(Command(MotorProfile.CiH408, MotionMode.Position, 10, 2, .5f, .2), h.Now); h.Advance(80);
                Equal(h.Session.State, SessionState.Running);
                Refuse(delegate { h.Session.Apply(Command(MotorProfile.Can20B, MotionMode.Position, 10)); });
                h.Session.Apply(Command(MotorProfile.CiH408, MotionMode.Position, -60, 4, 85.5f, 30)); h.Advance(25);
                Equal(h.Session.LastMotionSent.Profile, MotorProfile.CiH408); Equal(h.Session.LastMotionSent.Target, -60f);
                Equal(h.Session.LastMotionSent.SpeedLimit, 4f); Equal(h.Session.LastMotionSent.CurrentLimit, 85.5f);
                h.Advance(500); Equal(h.Session.State, SessionState.Idle); Equal(h.Enables, 1);
            }
        });
        Test("CiH408 MCUID uses 13 meaningful bytes in a physical 16-byte frame and retains FD setting transactions", delegate {
            var command = new SettingCommand(SettingKind.QueryMcuId, 1, 2, MotorProfile.CiH408);
            Equal(command.Frame().ToSlcan(), "d001105");
            byte[] d = new byte[16]; d[0] = 0x85; for (int i = 1; i <= 12; i++) d[i] = (byte)i;
            d[13] = 0xE1; d[14] = 0xE2; d[15] = 0xE3;
            var reply = new CanFrame(1, d, true, false);
            Assert(command.Matches(reply), "physical UID reply rejected");
            Assert(ReplyText.Describe(reply).Contains("0x0C") && !ReplyText.Describe(reply).Contains("0xE1"), "UID includes stale padding");
            using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
            {
                SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                h.Session.ExecuteSetting(command, h.Now); h.Advance(10);
                Assert(result != null && result.Success && result.Text.Contains("0x0C"), "CiH408 UID transaction failed");
                Equal(h.Enables, 0);
            }
        });
        Test("E V1.2 six independent firmware golden vectors: PP/PV/PC signed targets", delegate {
            Equal(Protocol.Hex(Command(MotorProfile.Can20B, MotionMode.Position, 12.5f).Frame(99).Data, false), "2829000000028015");
            Equal(Protocol.Hex(Command(MotorProfile.Can20B, MotionMode.Position, -12.5f).Frame(0).Data, false), "3829000000028015");
            Equal(Command(MotorProfile.Can20B, MotionMode.Speed, 2).Frame(0).ToSlcan(), "t001841400000000005FF");
            Equal(Command(MotorProfile.Can20B, MotionMode.Speed, -2).Frame(0).ToSlcan(), "t001841C00000000005FF");
            Equal(Command(MotorProfile.Can20B, MotionMode.Current, .5f).Frame(0).ToSlcan(), "t00186100320000000000");
            Equal(Command(MotorProfile.Can20B, MotionMode.Current, -.5f).Frame(0).ToSlcan(), "t001861FFCE0000000000");
        });
        Test("E V1.2 PP fields independently recovered at boundaries and random float bit patterns", delegate {
            var random = new Random(17);
            for (int i = 0; i < 128; i++)
            {
                float angle = i == 0 ? -359 : i == 1 ? 359 : (float)(random.NextDouble() * 718 - 359);
                float speed = random.Next(1, 612) / 10f, current = random.Next(1, 29) / 10f;
                byte[] d = Command(MotorProfile.Can20B, MotionMode.Position, angle, speed, current).Frame(0).Data;
                uint bits = ((uint)(d[0] & 31) << 27) | ((uint)d[1] << 19) | ((uint)d[2] << 11) | ((uint)d[3] << 3) | ((uint)d[4] >> 5);
                Equal(BitConverter.ToSingle(BitConverter.GetBytes(bits), 0), angle);
                Equal((((d[4] & 31) << 10) | (d[5] << 2) | (d[6] >> 6)), (int)Math.Round(speed * 10));
                Equal((((d[6] & 63) << 6) | (d[7] >> 2)), (int)Math.Round(current * 10)); Equal(d[7] & 3, 1);
            }
        });
        Test("E V1.2 rejects firmware-limit overflow, fractional raw units and nonfinite inputs", delegate {
            Command(MotorProfile.Can20B, MotionMode.Current, -200f); Command(MotorProfile.Can20B, MotionMode.Speed, 200.5f, 1, 200f);
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Current, 200.01f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Current, .015f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Speed, 200.6f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Position, 360); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Position, 0, .15f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Speed, 0, 1, 200.1f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Speed, 0, 1, .15f); });
            Reject(delegate { Command(MotorProfile.Can20B, MotionMode.Speed, float.NaN); });
        });
        Test("E V1.2 adapter configuration omits FD data-rate command; frame mismatch refused", delegate {
            Equal(string.Join(",", MotorProfile.Can20B.DefaultSettings.ConfigurationCommands), "C,S8,O");
            Reject(delegate { new CanConnectionSettings(1000000, 5000000, 1000000, true, MotorProfile.Can20B); });
            Reject(delegate { MotorProfile.Can20B.DefaultSettings.FormatFrame(Protocol.Enable(1, true)); });
            Reject(delegate { CanConnectionSettings.Default.FormatFrame(Command(MotorProfile.Can20B, MotionMode.Current, 0).Frame(0)); });
        });
        Test("E V1.2 harmonic feedback endpoints, biased unsigned current and unknown mode", delegate {
            Feedback f = Feedback.Decode(Classic(0x20, 0, 0, 0, 0, 0, 0, 0), MotorProfile.Can20B);
            Assert(Math.Abs(f.Position + 6.28 * 180 / Math.PI) < .001 && Math.Abs(f.Speed + 21 * 60 / (2 * Math.PI)) < .001, "rad conversion");
            Equal(f.Iq, -200f); Equal(f.Mode, -1); Assert(!f.HasTemperature && float.IsNaN(f.ProtocolVoltage), "fabricated telemetry");
            f = Feedback.Decode(Classic(0x26, 255, 255, 255, 255, 255, 255, 255), MotorProfile.Can20B);
            Equal(f.Iq, 200f); Equal(f.Errors, 6); Assert(f.ErrorText.Contains("过压"), "error treated as bit mask");
            f = Feedback.Decode(Classic(0x20, 0x80, 0, 0, 0x80, 0, 0x80, 0), MotorProfile.Can20B);
            Assert(Math.Abs(f.Position) < .001 && Math.Abs(f.Speed) < .004 && f.Iq > 0 && f.Iq < .004, "quantized zero");
            var history = new FeedbackHistory(); Assert(history.Add(1, f), "unknown-mode classic telemetry rejected from history");
            Equal(history.At(0).Mode, -1);
        });
        Test("E V1.2 brief, temperature, wrong-format and settings frames cannot decode as motion", delegate {
            foreach (byte type in new byte[] { 0x40, 0x80, 0xA0, 0xE0 })
                Assert(Feedback.Decode(Classic(type, 10, 255, 255, 255, 255, 255, 255), MotorProfile.Can20B) == null, "stale tail became measurements");
            Assert(Feedback.Decode(new CanFrame(1, new byte[8], true, false), MotorProfile.Can20B) == null, "FD accepted");
            Assert(Feedback.Decode(Classic(0x20, 0, 0, 0, 0, 0, 0, 0), MotorProfile.CiH408) == null, "classic accepted by FD");
            TemperatureReading t = ClassicProtocol.DecodeTemperature(Classic(0xA0, 10, 0, 101, 0, 104, 0xFF, 0xFF));
            Equal(t.Motor, 25.5f); Equal(t.Mos, 27f);
        });
        Test("CiH408 accepts BRS feedback while transmit BRS is off", delegate {
            using (var h = new Harness())
            {
                h.Session.Start(Command(MotorProfile.CiH408, MotionMode.Speed, 1), h.Now); h.Advance(80);
                Equal(h.Session.State, SessionState.Running);
                h.Device.DropStatus = true;
                var status = ReplyText.TestExample(1, 0);
                h.Device.Inject(new CanFrame(status.Id, status.Data, true, true)); h.Advance(5);
                Equal(h.Session.LastFeedback.Position, -20f);
                foreach (string line in h.Device.TestTrace)
                {
                    CanFrame frame;
                    if (Protocol.TryParse(line, out frame)) Assert(frame.Fd && !frame.Brs, "TX used BRS");
                }
            }
        });
        Test("E V1.2 connect and quiet startup do not send fake enable, stop or preloaded motion", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                Equal(h.Device.TestTrace.Count, 3); h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Position, 12.5f), h.Now);
                h.Advance(149); Equal(h.Device.TestTrace.Count, 3); h.Advance(12); Equal(h.Session.State, SessionState.Running);
                Assert(h.Session.LastFeedback != null && h.Session.LastFeedback.Mode == -1, "valid telemetry missing");
                foreach (string line in h.Device.TestTrace) Assert(line.Length <= 2 || line.StartsWith("t0018"), "fake FD/enable/stop sent");
                Refuse(delegate { h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Speed, 1), h.Now); });
            }
        });
        Test("E V1.2 speed ramp bounds every transmitted change, including reverse and apply", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                float previous = 0; double at = 0;
                h.Session.MotionSent += delegate(MotionCommand cmd) {
                    if (at != 0) Assert(Math.Abs(cmd.Target - previous) <= (h.Now - at) * .01001 + .00001, "slew exceeded");
                    previous = cmd.Target; at = h.Now;
                };
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Speed, 20), h.Now); h.Advance(500);
                Assert(h.Session.LastMotionSent.Target > 0 && h.Session.LastMotionSent.Target < 4, "first target jumped");
                h.Session.Apply(Command(MotorProfile.Can20B, MotionMode.Speed, -20)); h.Advance(500);
                Assert(h.Session.LastMotionSent.Target < 0, "reverse ramp absent");
            }
        });
        Test("E V1.2 stop cancels all node traffic and never claims acknowledged disable", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                string last = ""; h.Session.StateChanged += delegate(SessionState state, string text) { last = text; };
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(180);
                int count = h.Device.TestTrace.Count; h.Session.Stop(1, "test", h.Now, false); h.Advance(600);
                Equal(h.Device.TestTrace.Count, count); Equal(h.Session.State, SessionState.Idle); Assert(last.Contains("状态未知"), "false disable claim");
                Refuse(delegate { h.Session.Apply(Command(MotorProfile.Can20B, MotionMode.Current, 0)); });
                h.Advance(500); Equal(h.Device.TestTrace.Count, count);
            }
        });
        Test("E V1.2 feedback loss cannot be kept alive by temperature, brief replies or wrong node", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(180);
                h.Device.DropStatus = true; h.Advance(2); double fresh = h.Session.LastFeedbackAt;
                for (int i = 0; i < 8; i++)
                {
                    h.Device.Inject(Classic(0xA0, 10, 0, 102, 0, 104, 0, 0)); h.Device.Inject(Classic(0x40, 255, 255, 255, 255, 255, 255, 255));
                    h.Device.Inject(new CanFrame(2, new byte[] { 0x20, 0, 0, 0, 0, 0, 0, 0 }, false, false)); h.Advance(15);
                }
                Equal(h.Session.LastFeedbackAt, fresh); Assert(h.Session.State != SessionState.Running, "non-motion frames kept run alive");
            }
        });
        Test("E V1.2 faults and late scheduling stop without any disable writes or automatic restart", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(180);
                int n = h.Device.TestTrace.Count; h.Device.Inject(Classic(0x22, 0x80, 0, 0, 0x80, 0, 0x80, 0)); h.Advance(200);
                Equal(h.Session.State, SessionState.Idle); Equal(h.Device.TestTrace.Count, n);
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(180);
                n = h.Device.TestTrace.Count; h.Now += 76; h.Session.Tick(h.Now); h.Advance(500); Equal(h.Device.TestTrace.Count, n);
            }
        });
        Test("E V1.2 duration is not extended by apply and profile switching is refused", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                Refuse(delegate { h.Session.Start(Speed(1, 0), h.Now); });
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f, 1, .5f, .1), h.Now); h.Advance(180);
                h.Session.Apply(Command(MotorProfile.Can20B, MotionMode.Current, -.5f, 1, .5f, 30)); h.Advance(300);
                Equal(h.Session.State, SessionState.Idle);
            }
        });
        Test("E V1.2 local TX echo is logged but never becomes telemetry or fault feedback", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Position, 12.5f), h.Now); h.Advance(180);
                h.Device.DropStatus = true; h.Advance(2); double fresh = h.Session.LastFeedbackAt;
                h.Device.Inject(h.Session.LastMotionSent.Frame(0)); h.Advance(2);
                Equal(h.Session.LastFeedbackAt, fresh); Equal(h.Session.State, SessionState.Running);
            }
        });
        Test("E V1.2 settings use 0x7FF; matching ignores undefined tails but rejects other nodes", delegate {
            var query = new SettingCommand(SettingKind.QueryId, 1, 2, MotorProfile.Can20B);
            Equal(query.Frame().ToSlcan(), "t7FF8FFFF008200000000");
            var change = new SettingCommand(SettingKind.ChangeId, 1, 2, MotorProfile.Can20B);
            Equal(change.Frame().ToSlcan(), "t7FF80001000400020000");
            Equal(new SettingCommand(SettingKind.SetZero, 1, 2, MotorProfile.Can20B).Frame().ToSlcan(), "t7FF80001000300000000");
            Assert(change.Matches(new CanFrame(0x7FF, new byte[] { 0, 2, 1, 4, 0xFF, 0xCC, 0x80, 1 }, false, false)), "tail incorrectly required zero");
            Assert(!change.Matches(new CanFrame(0x7FF, new byte[] { 0, 1, 1, 4, 0, 0, 0, 0 }, false, false)), "wrong node accepted");
            Assert(!new SettingCommand(SettingKind.QueryMcuId, 1, 2, MotorProfile.Can20B).Supported, "unsupported MCU query exposed");
        });
        Test("E V1.2 Flash operations require manual stop confirmation and never retry when reply lost", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                Refuse(delegate { h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2, MotorProfile.Can20B), h.Now); });
                Equal(h.Device.TestTrace.Count, 3); h.Device.DropSettingAck = true;
                h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2, MotorProfile.Can20B, true), h.Now); h.Advance(1400);
                Equal(h.Session.State, SessionState.Idle); Equal(h.Device.TestTrace.FindAll(delegate(string s) { return s == "t7FF80001000300000000"; }).Count, 1);
            }
        });
        Test("E V1.2 ID change updates target only after single read query confirms candidate", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                h.Session.ExecuteSetting(new SettingCommand(SettingKind.ChangeId, 1, 2, MotorProfile.Can20B, true), h.Now); h.Advance(300);
                Assert(result != null && result.Success && result.NewId == 2, "ID not confirmed");
                Equal(h.Device.TestTrace.FindAll(delegate(string s) { return s == "t7FF80001000400020000"; }).Count, 1);
                Equal(h.Device.TestTrace.FindAll(delegate(string s) { return s == "t7FF8FFFF008200000000"; }).Count, 1);
            }
        });
        Test("E V1.2 previews describe bit-packed PP, nonzero timeout and corrected PC opcode", delegate {
            Assert(SendPreview.Describe(Command(MotorProfile.Can20B, MotionMode.Position, 12.5f).Frame(0)).Contains("Byte0[4:0]～Byte4[7:5]"), "bit layout missing");
            Assert(SendPreview.Describe(Command(MotorProfile.Can20B, MotionMode.Speed, 2).Frame(0)).Contains("Byte7 固定 0xFF"), "fixed E V1.2 footer missing");
            Assert(SendPreview.Describe(Command(MotorProfile.Can20B, MotionMode.Current, .5f).Frame(0)).Contains("0x61"), "PDF typo retained");
        });
        Test("E V1.2 stop and disconnect during quiet startup prevent every control frame", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(100);
                h.Session.Stop(1, "cancel", h.Now, false); h.Advance(500); Equal(h.Device.TestTrace.Count, 3);
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(100);
                h.Session.Stop(1, "disconnect", h.Now, true); h.Advance(500); Equal(h.Session.State, SessionState.Disconnected);
                Equal(string.Join(",", h.Device.TestTrace), "C,S8,O,C");
            }
        });
        Test("E V1.2 serial failure cannot send fake disable or automatically resume", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.Start(Command(MotorProfile.Can20B, MotionMode.Current, .5f), h.Now); h.Advance(180);
                int n = h.Device.TestTrace.Count; h.Device.FailWrites = true; h.Advance(500);
                Equal(h.Session.State, SessionState.Disconnected); Equal(h.Device.TestTrace.Count, n);
                h.Device.FailWrites = false; h.Advance(1000); Equal(h.Device.TestTrace.Count, n);
            }
        });
        Test("E V1.2 stop cancels queued Flash write before quiet period completes", delegate {
            using (var h = new Harness(MotorProfile.Can20B.DefaultSettings))
            {
                h.Session.ExecuteSetting(new SettingCommand(SettingKind.SetZero, 1, 2, MotorProfile.Can20B, true), h.Now); h.Advance(100);
                h.Session.Stop(1, "cancel setting", h.Now, false); h.Advance(500); Equal(h.Device.TestTrace.Count, 3);
                Equal(h.Session.State, SessionState.Idle);
            }
        });
        Test("All-zero MCUID remains raw and does not claim a valid unique identity", delegate {
            using (var h = new Harness(MotorProfile.CiH408.DefaultSettings))
            {
                SettingResult result = null; h.Session.SettingReceived += delegate(SettingResult r) { result = r; };
                h.Device.DropSettingAck = true;
                h.Session.ExecuteSetting(new SettingCommand(SettingKind.QueryMcuId, 1, 2, MotorProfile.CiH408), h.Now);
                h.Advance(1);
                byte[] uid = new byte[16]; uid[0] = 0x85;
                h.Device.Inject(new CanFrame(1, uid, true, false)); h.Advance(10);
                Assert(result != null && result.Text.Contains("MCUID 全零") && result.Text.Contains("0x00"), "unimplemented UID mislabeled");
            }
        });
        Test("E V1.2 unknown-mode curve CSV preserves deg/rpm/A without inventing a firmware mode", delegate {
            var h = new FeedbackHistory();
            Feedback f = Feedback.Decode(Classic(0x20, 0x80, 0, 0, 0x80, 0, 0x80, 0), MotorProfile.Can20B);
            Assert(h.Add(1, f), "classic history rejected");
            using (var text = new StringWriter(CultureInfo.InvariantCulture))
            { h.WriteCsv(text); Assert(text.ToString().Contains("firmware_mode,output_angle_deg,output_speed_rpm,iq_A") && text.ToString().Contains("0.000000,-1,"), "unknown mode not preserved"); }
        });
    }
}
