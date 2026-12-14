using System;
using System.IO;

namespace MotorHost.Usart
{
    public static class FrameLayout
    {
        public static string[] Columns(int channels)
        {
            var names = new string[channels];
            for (int i = 0; i < channels; i++) names[i] = "CH" + i;
            return names;
        }

    }

    public sealed class SampleBlock
    {
        public uint FirstIndex;
        public bool BreakBefore;
        public readonly int ChannelCount;
        public readonly float[] Values;
        public int SampleCount { get { return Values.Length / ChannelCount; } }
        public SampleBlock(int count = 32, int channels = 3)
        { ChannelCount = channels; Values = new float[count * channels]; }
    }

    public static class WireProtocol
    {
        public const int DefaultBaudRate = 12000000, MaximumBaudRate = 15000000;
        public const double DefaultSampleRate = 20000;
        public const int MaxChannels = 64;
        public const int MaxFrameBytes = (MaxChannels + 1) * 4;
        public const string Description = "JustFloat: 1..64 little-endian float32 channels, frame tail 00 00 80 7F. One sample per frame.";
        static readonly byte[] Tail = { 0, 0, 0x80, 0x7F };

        public static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
        public static double MinimumBytesPerSecond(double rate) { return 8 * rate; }
        public static void ValidateBaud(int baud)
        {
            if (baud < 1200 || baud > MaximumBaudRate)
                throw new ArgumentException("波特率范围为 1200..15000000，请与板端实际发送速率一致。");
        }
        internal static void CheckRecordingProtocol(string path)
        {
            string metadata = path + ".meta.txt";
            if (File.Exists(metadata))
                foreach (string line in File.ReadLines(metadata))
                    if ((line.StartsWith("protocol=", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("protocol_magic=", StringComparison.OrdinalIgnoreCase)) &&
                        (line.IndexOf("PCUR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("PCMD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("PCSL", StringComparison.OrdinalIgnoreCase) >= 0))
                        throw new InvalidDataException("这份录波使用旧串口协议。当前上位机读取 JustFloat 录波。");
        }

        internal static void WriteFrame(BinaryWriter writer, SignalSample sample)
        {
            for (int channel = 0; channel < sample.Channels; channel++)
            {
                float value = sample.Value(channel);
                if (float.IsPositiveInfinity(value))
                    throw new InvalidDataException("JustFloat 使用正无穷作为帧尾，不能将其写为通道值。");
                writer.Write(value);
            }
            writer.Write(Tail);
        }

        internal static byte[] EncodeFrames(int count, int channels, Func<int, int, float> value)
        {
            if (count < 1 || channels < 1 || channels > MaxChannels) throw new ArgumentOutOfRangeException();
            int stride = (channels + 1) * 4;
            var bytes = new byte[checked(count * stride)];
            for (int row = 0; row < count; row++)
            {
                int start = row * stride;
                for (int channel = 0; channel < channels; channel++)
                {
                    byte[] field = BitConverter.GetBytes(value(row, channel));
                    if (!BitConverter.IsLittleEndian) Array.Reverse(field);
                    Buffer.BlockCopy(field, 0, bytes, start + channel * 4, 4);
                }
                Buffer.BlockCopy(Tail, 0, bytes, start + channels * 4, 4);
            }
            return bytes;
        }
    }

    public sealed class StreamParser
    {
        readonly byte[] frame = new byte[WireProtocol.MaxFrameBytes];
        int count, tailWindow;
        bool oversized;
        uint nextIndex;
        bool breakBefore;
        public long Bytes, Blocks, Samples, ValidBytes, InvalidPayloads, NoiseBytes, NonfiniteSamples;
        public int Channels;
        public string LastFailure = "";
        public int BufferedBytes { get { return count; } }

        public double ExpectedBytesPerSecond(double nominalRate)
        { return Channels == 0 ? 0 : nominalRate * (Channels + 1) * 4; }

        public void Feed(byte[] bytes, int offset, int length, Action<SampleBlock> accept)
        {
            if (bytes == null || offset < 0 || length < 0 || offset > bytes.Length - length) throw new ArgumentException("Invalid byte range");
            Bytes += length;
            for (int i = offset; i < offset + length; i++)
            {
                byte value = bytes[i];
                if (count < frame.Length) frame[count++] = value;
                else { NoiseBytes++; oversized = true; }
                tailWindow = unchecked((tailWindow << 8) | value);
                if (tailWindow == 0x0000807F && count >= 4) FinishFrame(accept);
            }
        }

        public void Complete()
        {
            if (count != 0) Reject("数据结束时存在未完成的 JustFloat 帧。");
        }

        void FinishFrame(Action<SampleBlock> accept)
        {
            int payload = count - 4;
            if (oversized || payload < 4 || payload % 4 != 0)
            {
                Reject("JustFloat 帧长度无效，已重新同步到帧尾。");
                return;
            }
            int channels = payload / 4;
            var block = new SampleBlock(1, channels) { FirstIndex = nextIndex++, BreakBefore = breakBefore };
            for (int i = 0; i < channels; i++)
            {
                int p = i * 4;
                if (BitConverter.IsLittleEndian) block.Values[i] = BitConverter.ToSingle(frame, p);
                else block.Values[i] = BitConverter.ToSingle(new byte[] { frame[p + 3], frame[p + 2], frame[p + 1], frame[p] }, 0);
            }
            foreach (float value in block.Values) if (!WireProtocol.Finite(value)) { NonfiniteSamples++; break; }
            ValidBytes += count;
            Channels = channels;
            Blocks++; Samples++;
            ResetFrame(); breakBefore = false;
            accept(block);
        }

        void Reject(string message)
        {
            NoiseBytes += count; InvalidPayloads++; LastFailure = message; breakBefore = true;
            ResetFrame();
        }

        void ResetFrame() { count = tailWindow = 0; oversized = false; }
    }
}
