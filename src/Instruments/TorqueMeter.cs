using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MotorHost
{
    internal sealed class TorqueReading
    {
        internal readonly double Seconds, TorqueNm, SpeedRpm, PowerKw;
        internal TorqueReading(double seconds, double torque, double speed, double power)
        { Seconds = seconds; TorqueNm = torque; SpeedRpm = speed; PowerKw = power; }
    }

    // DYN-200 mode 3. No header, address, decimal metadata or power field.
    internal sealed class MeterQuality
    {
        internal long Errors, Skipped, Missed;
        internal string Summary()
        {
            return "校验/格式异常 " + Errors + " · 跳过 " + Skipped + " 字节 · 未应答 " + Missed;
        }
    }

    internal sealed class MeterStreamDecoder
    {
        readonly byte[] frame;
        internal readonly int Mode;
        readonly MeterQuality quality;
        internal bool Matched { get; private set; }
        readonly double torqueScale, speedScale;
        int size;
        internal int Consecutive { get; private set; }
        internal long SkippedBytes { get; private set; }

        internal MeterStreamDecoder(int torqueDecimals, int speedDecimals, int mode = 3, MeterQuality stats = null)
        {
            if (mode != 0 && mode != 2 && mode != 3) throw new ArgumentOutOfRangeException("mode");
            Mode = mode;
            quality = stats ?? new MeterQuality();
            frame = new byte[mode == 0 ? 6 : 8];
            if (torqueDecimals < 0 || torqueDecimals > 4 || speedDecimals < 0 || speedDecimals > 3)
                throw new ArgumentOutOfRangeException();
            torqueScale = Math.Pow(10, torqueDecimals);
            speedScale = Math.Pow(10, speedDecimals);
        }

        // Mode 2 is seven right-aligned ASCII characters followed by CR. No speed or power.
        bool ReadAscii(out double torque)
        {
            torque = 0;
            if (frame[7] != 13) return false;
            int p = 0;
            while (p < 7 && frame[p] == 32) p++;
            if (p >= 6 || (frame[p] != '+' && frame[p] != '-')) return false;
            bool negative = frame[p++] == '-';
            for (; p < 7; p++)
            {
                if (p == 5 && frame[p] == '.' && frame[4] >= '0' && frame[4] <= '9') continue;
                if (frame[p] < '0' || frame[p] > '9') return false;
                torque = torque * 10 + frame[p] - '0';
            }
            if (frame[5] == '.') torque /= 10;
            if (negative) torque = -torque;
            return true;
        }

        internal void Feed(byte[] bytes, int count, Action<TorqueReading> received)
        {
            for (int i = 0; i < count; i++)
            {
                frame[size++] = bytes[i];
                if (size < frame.Length) continue;
                double ascii = 0;
                if (Mode == 2 ? !ReadAscii(out ascii) : TorqueMeterDecoder.Crc(frame, size) != 0)
                {
                    if (Consecutive > 0) quality.Errors++;
                    quality.Skipped++;
                    --size;
                    Buffer.BlockCopy(frame, 1, frame, 0, size);
                    Consecutive = 0;
                    SkippedBytes++;
                    continue;
                }
                size = 0;
                Consecutive++;
                // Require adjacent valid frames to lock after startup or byte loss.
                if (Consecutive >= (Mode == 2 ? 6 : 3)) Matched = true;
                if (Consecutive < 2 || received == null) continue;
                if (Mode == 2)
                {
                    received(new TorqueReading(HostTime.Now, ascii, double.NaN, double.NaN));
                    continue;
                }
                double torque = (Mode == 0 ? ((sbyte)frame[0] << 8) | frame[1] : ((sbyte)frame[0] << 16) | (frame[1] << 8) | frame[2]) / torqueScale;
                double rpm = (Mode == 0 ? (frame[2] << 8) | frame[3] : (frame[3] << 16) | (frame[4] << 8) | frame[5]) / speedScale;
                received(new TorqueReading(HostTime.Now, torque, rpm, torque * rpm * Math.PI / 30000.0));
            }
        }
    }

    internal sealed class TorqueMeterDecoder
    {
        static readonly byte[] request = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x06, 0xC5, 0xC8 };
        internal static byte[] Request { get { return (byte[])request.Clone(); } }
        readonly byte[] frame = new byte[17];
        readonly double torqueDivisor;
        int size;

        readonly MeterQuality quality;
        internal TorqueMeterDecoder(int decimals = 1, MeterQuality stats = null) { quality = stats ?? new MeterQuality(); torqueDivisor = Math.Pow(10, decimals); }

        internal static byte[] DecimalRequest
        {
            get {
                byte[] q = { 1, 3, 0, 8, 0, 2, 0, 0 };
                int crc = Crc(q, 6);
                q[6] = (byte)crc; q[7] = (byte)(crc >> 8);
                return q;
            }
        }

        internal static int DecimalPlaces(byte[] reply)
        {
            if (reply.Length != 9 || reply[0] != 1 || reply[1] != 3 || reply[2] != 4 ||
                Crc(reply, 9) != 0 || Protocol.Read32(reply, 3) > 6) return -1;
            return reply[6];
        }

        internal void Feed(byte[] bytes, int count, Action<TorqueReading> received)
        {
            for (int i = 0; i < count; ++i)
            {
                frame[size++] = bytes[i];
                while (size > 0)
                {
                    int expectedLength = size >= 2 && frame[1] == 0x83 ? 5 : frame.Length;
                    bool header = frame[0] == 1 && (size < 2 || frame[1] == 3 || frame[1] == 0x83) &&
                        (size < 3 || expectedLength == 5 || frame[2] == 12);
                    if (header && size < expectedLength) break;
                    if (header && Crc(frame, expectedLength - 2) ==
                        (frame[expectedLength - 2] | frame[expectedLength - 1] << 8))
                    {
                        if (expectedLength == frame.Length)
                            received(new TorqueReading(HostTime.Now, SignedWord(3) / torqueDivisor,
                                SignedWord(7), SignedWord(11) / 10.0));
                        size = 0;
                        break;
                    }
                    if (header) quality.Errors++;
                    quality.Skipped++;
                    Buffer.BlockCopy(frame, 1, frame, 0, --size);
                }
            }
        }

        int SignedWord(int offset) { return unchecked((int)Protocol.Read32(frame, offset)); }

        internal static int Crc(byte[] data, int count)
        {
            int crc = 0xffff;
            for (int i = 0; i < count; ++i)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; ++bit) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xa001 : crc >> 1;
            }
            return crc;
        }
    }

    internal enum MeterState { Waiting, Receiving, TimedOut }

    internal sealed class MeterRate
    {
        internal const int Maximum = 1000;
        volatile int hz;
        internal int Hz
        {
            get { return hz; }
            set {
                if (value < 0 || value > Maximum) throw new ArgumentOutOfRangeException("value");
                hz = value;
            }
        }

        internal static bool TryParse(string text, out int result)
        {
            text = text.Trim();
            result = 0;
            if (text == "最快") return true;
            if (text.EndsWith("Hz", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 2).Trim();
            return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out result) && result > 0 && result <= Maximum;
        }

        internal static string Caption(int value) { return value == 0 ? "最快" : value + " Hz"; }
    }

    internal static class TorqueMeter
    {
        const double ResponseTimeout = .7;
        internal const int DefaultBaud = 19200;

        // A high-resolution one-shot timer avoids rounding a 2 ms RTU gap up to
        // a full Windows scheduler tick. Older Windows falls back to a timed wait.
        sealed class FrameGap : WaitHandle
        {
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            static extern SafeWaitHandle CreateWaitableTimerEx(IntPtr attributes, string name, uint flags, uint access);
            [DllImport("kernel32.dll")]
            static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr callback, IntPtr arg, bool resume);
            readonly long ticks;
            readonly WaitHandle[] waits;
            internal FrameGap(int baud, CancellationToken stop)
            {
                ticks = (long)Math.Ceiling(1e7 * (baud > 19200 ? .00175 : 35.0 / baud));
                SafeWaitHandle = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002);
                waits = new WaitHandle[] { this, stop.WaitHandle };
            }
            internal void Pause(CancellationToken stop, double remaining = 0)
            {
                long duration = Math.Max(ticks, (long)Math.Ceiling(remaining * 1e7));
                long due = -duration;
                if (!SafeWaitHandle.IsInvalid && SetWaitableTimer(SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                    WaitHandle.WaitAny(waits);
                else stop.WaitHandle.WaitOne((int)Math.Ceiling(duration / 10000.0));
            }
        }

        static int ReadDecimals(SerialPort link, FrameGap gap, CancellationToken stop)
        {
            var q = TorqueMeterDecoder.DecimalRequest;
            var reply = new byte[9];
            for (int attempt = 0; attempt < 3 && !stop.IsCancellationRequested; attempt++)
            {
                link.DiscardInBuffer();
                link.Write(q, 0, q.Length);
                int n = 0;
                try {
                    while (n < reply.Length && !stop.IsCancellationRequested)
                        n += link.Read(reply, n, reply.Length - n);
                } catch (TimeoutException) { }
                gap.Pause(stop);
                int decimals = n == reply.Length ? TorqueMeterDecoder.DecimalPlaces(reply) : -1;
                if (decimals >= 0) return decimals;
            }
            stop.ThrowIfCancellationRequested();
            throw new IOException("无法读取扭矩小数位 (0x0008)，请检查仪表通信和协议。");
        }

        internal static void ReadSerial(string port, int baud, Action<TorqueReading> received, Action<MeterState> status,
            CancellationToken stop, MeterRate rate, MeterQuality quality = null)
        {
            using (var link = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
            using (var gap = new FrameGap(baud, stop))
            {
                link.ReadTimeout = Math.Max(120, (int)Math.Ceiling(300000.0 / baud)); link.WriteTimeout = 150;
                link.Open();
                status(MeterState.Waiting);
                int decimals = ReadDecimals(link, gap, stop);
                Poll(b => link.Read(b, 0, b.Length), q => link.Write(q, 0, q.Length),
                    received, status, stop, rate, gap, decimals, link.ReadTimeout / 1000.0, quality ?? new MeterQuality());
            }
        }

        internal static void ReadStream(string port, int baud, int torqueDecimals, int speedDecimals,
            Action<TorqueReading> received, Action<MeterState> status, CancellationToken stop,
            int mode = 3, MeterQuality quality = null)
        {
            using (var link = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
            {
                link.ReadTimeout = 100;
                link.ReadBufferSize = 65536;
                link.Open();
                link.DiscardInBuffer();
                var parser = new MeterStreamDecoder(torqueDecimals, speedDecimals, mode, quality);
                var buffer = new byte[4096];
                var state = MeterState.Waiting;
                status(state);
                double last = HostTime.Now;
                Action<TorqueReading> publish = value => {
                    if (state != MeterState.Receiving) status(state = MeterState.Receiving);
                    last = value.Seconds;
                    received(value);
                };
                while (!stop.IsCancellationRequested)
                {
                    int count = 0;
                    try { count = link.Read(buffer, 0, buffer.Length); }
                    catch (TimeoutException) { }
                    if (count > 0) parser.Feed(buffer, count, publish);
                    if (state != MeterState.TimedOut && HostTime.Now - last > ResponseTimeout)
                    {
                        parser = new MeterStreamDecoder(torqueDecimals, speedDecimals, mode, quality);
                        status(state = MeterState.TimedOut);
                    }
                }
            }
        }

        static void Poll(Func<byte[], int> read, Action<byte[]> write, Action<TorqueReading> received,
            Action<MeterState> status, CancellationToken stop, MeterRate rate, FrameGap gap, int decimals, double responseWindow, MeterQuality quality)
        {
            var parser = new TorqueMeterDecoder(decimals, quality);
            var buffer = new byte[17];
            var request = TorqueMeterDecoder.Request;
            double last = HostTime.Now;
            var state = MeterState.Waiting;
            while (!stop.IsCancellationRequested)
            {
                double sent = HostTime.Now;
                write(request);
                bool complete = false;
                while (!complete && !stop.IsCancellationRequested && HostTime.Now < sent + responseWindow)
                {
                    int n;
                    try { n = read(buffer); }
                    catch (TimeoutException) { break; }
                    if (n > 0) parser.Feed(buffer, n, value => {
                        complete = true;
                        if (state != MeterState.Receiving) status(state = MeterState.Receiving);
                        last = value.Seconds;
                        received(value);
                    });
                }
                if (!complete)
                {
                    quality.Missed++;
                    parser = new TorqueMeterDecoder(decimals, quality);
                    if (state != MeterState.TimedOut && HostTime.Now - last > ResponseTimeout)
                        status(state = MeterState.TimedOut);
                }
                // Limit request starts, including reply time. Never queue catch-up requests.
                int hz = rate.Hz;
                gap.Pause(stop, hz == 0 ? 0 : sent + 1.0 / hz - HostTime.Now);
            }
        }
    }
}
