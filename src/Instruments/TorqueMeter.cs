using System;
using System.IO;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace MotorHost
{
    internal sealed class TorqueReading
    {
        internal readonly double Seconds, TorqueNm, SpeedRpm, PowerKw;
        internal TorqueReading(double seconds, double torque, double speed, double power)
        { Seconds = seconds; TorqueNm = torque; SpeedRpm = speed; PowerKw = power; }
    }

    // The Ethernet instrument uses the same byte stream as the serial instrument.
    internal sealed class TorqueMeterDecoder
    {
        static readonly byte[] request = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x06, 0xC5, 0xC8 };
        internal static byte[] Request { get { return (byte[])request.Clone(); } }
        readonly byte[] frame = new byte[17];
        readonly double torqueDivisor;
        int size;

        internal TorqueMeterDecoder(bool serial) { torqueDivisor = serial ? 100 : 10; }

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

    internal enum MeterState { Listening, Waiting, Receiving, TimedOut }

    internal static class TorqueMeter
    {
        const int PollMilliseconds = 200;
        const double ResponseTimeout = .7;

        internal static void ReadSerial(string port, int baud, Action<TorqueReading> received, Action<MeterState> status, CancellationToken stop)
        {
            using (var link = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
            {
                link.ReadTimeout = 80; link.WriteTimeout = 150;
                link.Open();
                Poll(true, delegate(byte[] b) {
                    int available = Math.Min(link.BytesToRead, b.Length);
                    return available == 0 ? 0 : link.Read(b, 0, available);
                }, delegate(byte[] b) { link.Write(b, 0, b.Length); }, received, status, stop);
            }
        }

        internal static void ReadNetwork(TcpListener listener, IPAddress instrument, Action<TorqueReading> received,
            Action<MeterState> status, CancellationToken stop)
        {
            listener.Start(1);
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    status(MeterState.Listening);
                    while (!stop.IsCancellationRequested && !listener.Pending()) stop.WaitHandle.WaitOne(30);
                    if (stop.IsCancellationRequested) return;
                    using (var client = listener.AcceptTcpClient())
                    {
                        var peer = (IPEndPoint)client.Client.RemoteEndPoint;
                        if (!instrument.Equals(peer.Address)) continue;
                        try
                        {
                            client.NoDelay = true;
                            using (var stream = client.GetStream())
                            {
                                stream.ReadTimeout = 150; stream.WriteTimeout = 150;
                                Poll(false, delegate(byte[] b) {
                                    if (!client.Client.Poll(0, SelectMode.SelectRead)) return 0;
                                    int count = stream.Read(b, 0, b.Length);
                                    if (count == 0) throw new EndOfStreamException();
                                    return count;
                                }, delegate(byte[] b) { stream.Write(b, 0, b.Length); }, received, status, stop);
                            }
                        }
                        catch (IOException) { }
                        catch (SocketException) { }
                    }
                }
            }
            finally { listener.Stop(); }
        }

        static void Poll(bool serial, Func<byte[], int> read, Action<byte[]> write, Action<TorqueReading> received,
            Action<MeterState> status, CancellationToken stop)
        {
            var parser = new TorqueMeterDecoder(serial);
            var buffer = new byte[256];
            var request = TorqueMeterDecoder.Request;
            double next = HostTime.Now, last = next;
            var state = MeterState.Waiting;
            status(state);
            while (!stop.IsCancellationRequested)
            {
                double now = HostTime.Now;
                if (now >= next) { write(request); next = now + PollMilliseconds / 1000.0; }
                int count = read(buffer);
                if (count > 0) parser.Feed(buffer, count, delegate(TorqueReading value)
                {
                    if (state != MeterState.Receiving) status(state = MeterState.Receiving);
                    last = value.Seconds;
                    received(value);
                });
                if (state != MeterState.TimedOut && now - last > ResponseTimeout)
                    status(state = MeterState.TimedOut);
                stop.WaitHandle.WaitOne(10);
            }
        }
    }
}
