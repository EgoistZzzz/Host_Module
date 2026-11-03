using System;

namespace PhaseCurrentHost
{
    public enum FrameKind { Fast, Medium, Slow }

    // 通道顺序来自当前 debug.h；只接受已明确约定的布局，不猜测未知通道。
    public static class FrameLayout
    {
        public static string Magic(FrameKind kind) { return kind == FrameKind.Fast ? "PCUR" : kind == FrameKind.Medium ? "PCMD" : "PCSL"; }
        public static int Stride(FrameKind kind) { return kind == FrameKind.Fast ? 1 : kind == FrameKind.Medium ? 2 : 200; }
        public static string[] Columns(FrameKind kind, int channels = 0)
        {
            var names = new string[channels];
            for (int i = 0; i < channels; i++) names[i] = "CH" + i;
            return names;
        }

    }

    public sealed class CurrentBlock
    {
        public uint FirstIndex;
        public int Version = 3;
        public readonly FrameKind Kind;
        public readonly int ChannelCount;
        public readonly float[] Values;
        public int SampleCount { get { return Values.Length / ChannelCount; } }
        public bool IsSensorFrame { get { return Kind == FrameKind.Fast && Version == 4 && ChannelCount == 9; } }
        public int SampleStride { get { return FrameLayout.Stride(Kind); } }
        public CurrentBlock() : this(32) { }
        public CurrentBlock(int count) : this(count, 3, FrameKind.Fast) { }
        public CurrentBlock(int count, int channels, FrameKind kind)
        { Kind = kind; ChannelCount = channels; Version = kind == FrameKind.Fast ? 3 : 1; Values = new float[count * channels]; }
    }

    public static class WireProtocol
    {
        public const int DefaultBaudRate = 12000000;
        public const int MaximumBaudRate = 15000000;
        public const double DefaultSampleRate = 20000;
        // 当前格式没有版本字段；-1 仅表示内部元数据中的“无版本字段”，不写入帧。
        public const int NoWireVersion = -1, CurrentHeaderBytes = 15;
        public const int SensorSamples = 32, SensorChannels = 9, SensorBlockBytes = 1168;
        public const int MaxChannels = 64, MaxSamples = 256, MaxFrameBytes = HeaderBytes + MaxChannels * MaxSamples * 4;
        public const int Version = 4, HeaderBytes = 16, SamplesPerBlock = 256, LegacyCompactSamplesPerBlock = 64;
        public const int MinBlockBytes = 530, MaxCompactBlockBytes = 1550, BlockBytes = MaxCompactBlockBytes; // bounded for current and legacy frames
        public const string Description = "Current PCUR: no version field, channels@10, CRC32@11, float32@15; legacy PCUR v3/v4 float32; PCMD/PCSL v1 float32; 1..64 CH channels,1..256 groups; 16-byte header,CRC32/ISO-HDLC. Reserved legacy PCUR v4/64 or 256/3 uses compact decoding. CH indexes follow decoded array order; no physical names/units or sensor9 U reconstruction.";
        static readonly uint[] CrcTable = MakeCrcTable();
        static uint[] MakeCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320U : 0);
                table[i] = crc;
            }
            return table;
        }
        public static uint UpdateCrc(uint crc, byte[] bytes, int offset, int length)
        {
            for (int i = offset; i < offset + length; i++) crc = (crc >> 8) ^ CrcTable[(crc ^ bytes[i]) & 255];
            return crc;
        }
        public static uint FrameCrc(byte[] frame) { return FrameCrc(frame, frame.Length); }
        public static uint FrameCrc(byte[] frame, int length)
        { return UpdateCrc(UpdateCrc(0xFFFFFFFFU, frame, 0, 12), frame, HeaderBytes, length - HeaderBytes) ^ 0xFFFFFFFFU; }
        public static uint CurrentFrameCrc(byte[] frame, int length)
        { return UpdateCrc(UpdateCrc(0xFFFFFFFFU, frame, 0, 11), frame, CurrentHeaderBytes, length - CurrentHeaderBytes) ^ 0xFFFFFFFFU; }
        public static uint ReadU32(byte[] b, int p)
        { return (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24); }
        public static void PutU32(byte[] b, int p, uint v)
        { for (int k = 0; k < 4; k++) b[p + k] = (byte)(v >> (8 * k)); }
        static void PutI16(byte[] b, ref int p, int v) { b[p++] = (byte)v; b[p++] = (byte)(v >> 8); }
        public static int Quantize(float value)
        { return value >= -100f && value <= 100f ? (int)(value * 100f + (value >= 0 ? .5f : -.5f)) : -32768; }
        public static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }
        public static double MinimumBytesPerSecond(double rate) { return rate * (CurrentHeaderBytes + SensorSamples * SensorChannels * 4) / SensorSamples; }
        public static void ValidateLink(int baud, double rate)
        {
            if (baud < 1200 || baud > MaximumBaudRate) throw new ArgumentException("波特率范围为 1200..15000000，请与板端实际发送速率一致。");
            if (rate != DefaultSampleRate) throw new ArgumentException("当前固件的控制基准为 20000 周期/s；此设置不会改变板端采样频率。历史三相 v3 BIN 可按 5000 组/s 回放。");
            // 兼容历史 v4 低速流；收到有效帧后再按实际类型/通道数检查总带宽。
            if (baud < rate * MinBlockBytes / SamplesPerBlock * 10) throw new ArgumentException("波特率低于受支持格式的理论最低值；当前固件请使用 12000000 / 8N1。");
        }
        static byte[] Header(uint first, int count, byte version, int size)
        {
            var b = new byte[size]; b[0] = 80; b[1] = 67; b[2] = 85; b[3] = 82;
            // sample_count 是 uint16 小端；256 必须同时写高字节，不能只写 b[8]。
            PutU32(b, 4, first); b[8] = (byte)count; b[9] = (byte)(count >> 8); b[10] = version; b[11] = 3; return b;
        }
        // U is reconstructed. Quantization and tokens match debug.c.
        public static byte[] Encode(uint first, Func<int, int, float> value, int sampleCount = SamplesPerBlock)
        {
            if (sampleCount != SamplesPerBlock && sampleCount != LegacyCompactSamplesPerBlock) throw new ArgumentException("Unsupported v4 sample count");
            var b = Header(first, sampleCount, Version, 6 * sampleCount + 14); int p = HeaderBytes;
            int[] previous = { -32768, -32768 };
            for (int i = 0; i < sampleCount; i++) for (int c = 0; c < 2; c++)
            {
                int q = Quantize(value(i, c + 1)), delta = q - previous[c];
                if (i != 0 && q != -32768 && previous[c] != -32768 && delta >= -127 && delta <= 127) b[p++] = unchecked((byte)delta);
                else { if (i != 0) b[p++] = 128; PutI16(b, ref p, q); }
                previous[c] = q;
            }
            Array.Resize(ref b, p); PutU32(b, 12, FrameCrc(b)); return b;
        }
        public static byte[] EncodeLegacy(uint first, Func<int, int, float> value)
        {
            var b = Header(first, 32, 3, 400);
            for (int i = 0; i < 32; i++) for (int c = 0; c < 3; c++)
            {
                byte[] f = BitConverter.GetBytes(value(i, c)); if (!BitConverter.IsLittleEndian) Array.Reverse(f);
                Buffer.BlockCopy(f, 0, b, HeaderBytes + 12 * i + 4 * c, 4);
            }
            PutU32(b, 12, FrameCrc(b)); return b;
        }
        // 历史 v4 九通道录波编码；当前固件接收使用下方的无版本帧头。
        public static byte[] EncodeSensor(uint first, Func<int, int, float> value)
        {
            var b = Header(first, SensorSamples, 4, SensorBlockBytes); b[11] = SensorChannels;
            for (int i = 0; i < SensorSamples; i++) for (int c = 0; c < SensorChannels; c++) {
                byte[] f = BitConverter.GetBytes(value(i, c)); if (!BitConverter.IsLittleEndian) Array.Reverse(f);
                Buffer.BlockCopy(f, 0, b, HeaderBytes + (i * SensorChannels + c) * 4, 4);
            }
            PutU32(b, 12, FrameCrc(b)); return b;
        }
        // 当前默认模拟数据：15 字节帧头，不发送版本号或内存对齐字节。
        public static byte[] EncodeCurrent(uint first, Func<int, int, float> value)
        {
            var b = new byte[CurrentHeaderBytes + SensorSamples * SensorChannels * 4];
            b[0] = 80; b[1] = 67; b[2] = 85; b[3] = 82;
            PutU32(b, 4, first); b[8] = SensorSamples; b[9] = 0; b[10] = SensorChannels;
            for (int i = 0; i < SensorSamples; i++) for (int c = 0; c < SensorChannels; c++) {
                byte[] f = BitConverter.GetBytes(value(i, c)); if (!BitConverter.IsLittleEndian) Array.Reverse(f);
                Buffer.BlockCopy(f, 0, b, CurrentHeaderBytes + (i * SensorChannels + c) * 4, 4);
            }
            PutU32(b, 11, CurrentFrameCrc(b, b.Length)); return b;
        }
        // 0=不完整，-1=非法，正数=实际帧长；按头内组数解码，兼容旧 64 组记录。
        public static int DecodeCompact(byte[] b, int count, int[,] values, int sampleCount)
        {
            int p = HeaderBytes; int[] previous = { -32768, -32768 }; bool valid = true;
            for (int i = 0; i < sampleCount; i++) for (int c = 0; c < 2; c++)
            {
                bool absolute = i == 0;
                if (!absolute) { if (p >= count) return 0; absolute = b[p] == 128; if (absolute) p++; }
                int q;
                if (absolute) { if (p + 2 > count) return 0; q = unchecked((short)(b[p] | b[p + 1] << 8)); p += 2; }
                else { q = previous[c] + unchecked((sbyte)b[p++]); if (previous[c] == -32768) valid = false; }
                if (q != -32768 && (q < -10000 || q > 10000)) valid = false;
                previous[c] = q; values[i, c] = q;
            }
            return valid ? p : -1;
        }
    }

    public sealed class StreamParser
    {
        readonly byte[] buffer = new byte[WireProtocol.MaxFrameBytes];
        readonly int[,] compact = new int[WireProtocol.SamplesPerBlock, 2];
        int count;
        bool currentCrcRejected;
        public long Bytes, Blocks, Samples, ValidBytes, CrcErrors, InvalidHeaders, InvalidPayloads, UnknownVersions, NoiseBytes, NonfiniteSamples;
        public long TruncatedCandidates;
        public int LastVersion;
        public FrameKind LastKind;
        public readonly long[] StreamBlocks = new long[3], StreamSamples = new long[3], StreamBytes = new long[3];
        public readonly int[] StreamChannels = new int[3], StreamVersions = new int[3], StreamGroupCounts = new int[3], StreamFrameBytes = new int[3];
        public double ExpectedBytesPerSecond(double controlRate)
        {
            double total = 0;
            for (int i = 0; i < 3; i++) if (StreamSamples[i] > 0)
                total += controlRate / FrameLayout.Stride((FrameKind)i) * StreamFrameBytes[i] / StreamGroupCounts[i];
            return total;
        }
        public string LastFailure = "", LastHeaderHex = "";
        public int BufferedBytes { get { return count; } }
        public void Feed(byte[] bytes, int offset, int length, Action<CurrentBlock> accept)
        {
            if (bytes == null || offset < 0 || length < 0 || offset > bytes.Length - length) throw new ArgumentException("Invalid byte range");
            Bytes += length;
            for (int i = offset; i < offset + length; i++) { buffer[count++] = bytes[i]; Process(accept); }
        }
        public void Flush(Action<CurrentBlock> accept, bool final = false) { Process(accept, final); }
        void Process(Action<CurrentBlock> accept, bool final = false)
        {
            while (count >= 4)
            {
                if (!MagicAt(0)) { Drop(1, true); continue; }
                if (count < 12) return;
                // 先读完整 uint16 组数；256 的低字节为 0，高字节为 1。
                FrameKind kind = buffer[2] == 85 ? FrameKind.Fast : buffer[2] == 77 ? FrameKind.Medium : FrameKind.Slow;
                int version = buffer[10], samples = buffer[8] | buffer[9] << 8, channels = buffer[11];
                bool compactFrame = kind == FrameKind.Fast && version == 4 && channels == 3 &&
                    (samples == WireProtocol.LegacyCompactSamplesPerBlock || samples == WireProtocol.SamplesPerBlock);
                // 优先按当前固件解析：count@8、channels@10、CRC@11、负载@15。
                // 旧录波仅在当前 CRC 不匹配时走历史分支，不依靠版本字节识别新帧。
                int currentChannels = buffer[10];
                bool currentCandidate = kind == FrameKind.Fast && samples >= 1 && samples <= WireProtocol.MaxSamples &&
                    currentChannels >= 1 && currentChannels <= WireProtocol.MaxChannels;
                int currentLength = WireProtocol.CurrentHeaderBytes + samples * currentChannels * 4;
                if (currentCandidate && !currentCrcRejected && count >= currentLength) {
                    if (WireProtocol.ReadU32(buffer, 11) == WireProtocol.CurrentFrameCrc(buffer, currentLength)) {
                        var current = new CurrentBlock(samples, currentChannels, kind) { FirstIndex = WireProtocol.ReadU32(buffer, 4), Version = WireProtocol.NoWireVersion };
                        for (int j = 0; j < current.Values.Length; j++) {
                            int offset = WireProtocol.CurrentHeaderBytes + j * 4;
                            if (BitConverter.IsLittleEndian) current.Values[j] = BitConverter.ToSingle(buffer, offset);
                            else { var f = new byte[4]; Buffer.BlockCopy(buffer, offset, f, 0, 4); Array.Reverse(f); current.Values[j] = BitConverter.ToSingle(f, 0); }
                        }
                        Publish(current, currentLength, accept); continue;
                    }
                    currentCrcRejected = true; // 同一候选只算一次，避免每收到一字节就重算 CRC。
                }
                bool supported = samples >= 1 && samples <= WireProtocol.MaxSamples && channels >= 1 && channels <= WireProtocol.MaxChannels &&
                    (kind == FrameKind.Fast ? version == 3 || version == 4 : version == 1);
                if (!supported)
                {
                    if (currentCandidate) {
                        if (count < currentLength) {
                            if (!final) return;
                            TruncatedCandidates++; SaveHeader(); LastFailure = "当前 PCUR 尾部不完整；重新同步。";
                        } else {
                            CrcErrors++; SaveHeader(); LastFailure = "当前 PCUR CRC32 不符；已拒收并重新同步。";
                            if (version <= 2 && channels >= 1 && channels <= WireProtocol.MaxChannels) UnknownVersions++;
                        }
                        Drop(1, true); continue;
                    }
                    InvalidHeaders++; if (kind == FrameKind.Fast ? version != 3 && version != 4 : version != 1) UnknownVersions++;
                    SaveHeader(); LastFailure = FrameLayout.Magic(kind) + " 头字段不符：count=" + samples + ", version=" + version + ", channels=" + channels + "；支持 float32，1..64 通道、1..256 组；PCUR v3/v4、PCMD/PCSL v1；v4/64或256/3保留旧压缩格式。";
                    Drop(1, true); continue;
                }
                // 每组至少两个差分字节；先等最短帧长度，避免对每个接收字节重复解码。
                if (count < (compactFrame ? 2 * samples + 18 : WireProtocol.HeaderBytes)) { if (final && count >= WireProtocol.HeaderBytes) { TruncatedCandidates++; SaveHeader(); LastFailure = "结束时帧候选不完整；重新同步查找后续CRC有效帧。"; Drop(1, true); continue; } return; }
                int length = compactFrame ? WireProtocol.DecodeCompact(buffer, count, compact, samples) : WireProtocol.HeaderBytes + samples * channels * 4;
                if (length == 0 || length > count) { if (final) { TruncatedCandidates++; SaveHeader(); LastFailure = "结束时帧候选不完整；重新同步查找后续CRC有效帧。"; Drop(1, true); continue; } return; }
                if (length < 0)
                {
                    if (currentCandidate && count < currentLength && !final) return;
                    InvalidPayloads++; SaveHeader(); LastFailure = "v4 差分或定点值非法；拒收并重新同步。"; Drop(1, true); continue;
                }
                uint received = WireProtocol.ReadU32(buffer, 12), calculated = WireProtocol.FrameCrc(buffer, length);
                if (received != calculated)
                {
                    if (currentCandidate && count < currentLength && !final) return;
                    CrcErrors++; SaveHeader(); LastFailure = "CRC32 不符：收到 " + received.ToString("X8") + "，计算 " + calculated.ToString("X8") + "；已拒收并逐字节重新同步。";
                    Drop(1, true); continue;
                }
                var block = new CurrentBlock(samples, channels, kind) { FirstIndex = WireProtocol.ReadU32(buffer, 4), Version = version };
                if (!compactFrame)
                {
                    for (int j = 0; j < block.Values.Length; j++)
                    {
                        int offset = WireProtocol.HeaderBytes + j * 4;
                        if (BitConverter.IsLittleEndian) block.Values[j] = BitConverter.ToSingle(buffer, offset);
                        else { var f = new byte[4]; Buffer.BlockCopy(buffer, offset, f, 0, 4); Array.Reverse(f); block.Values[j] = BitConverter.ToSingle(f, 0); }
                    }
                }
                else for (int j = 0; j < samples; j++)
                {
                    int v = compact[j, 0], w = compact[j, 1];
                    block.Values[j * 3 + 1] = v == -32768 ? float.NaN : v / 100f;
                    block.Values[j * 3 + 2] = w == -32768 ? float.NaN : w / 100f;
                    block.Values[j * 3] = v == -32768 || w == -32768 ? float.NaN : (-v - w) / 100f;
                }
                Publish(block, length, accept);
            }
        }
        void Publish(CurrentBlock block, int length, Action<CurrentBlock> accept)
        {
            int samples = block.SampleCount, channels = block.ChannelCount, stream = (int)block.Kind;
            for (int j = 0; j < samples; j++) for (int c = 0; c < channels; c++)
                if (!WireProtocol.Finite(block.Values[j * channels + c])) { NonfiniteSamples++; break; }
            Blocks++; Samples += samples; ValidBytes += length; LastVersion = block.Version; LastKind = block.Kind;
            StreamBlocks[stream]++; StreamSamples[stream] += samples; StreamBytes[stream] += length; StreamChannels[stream] = channels;
            StreamVersions[stream] = block.Version; StreamGroupCounts[stream] = samples; StreamFrameBytes[stream] = length;
            Drop(length, false); accept(block);
        }
        bool MagicAt(int p) { return p + 4 <= count && buffer[p] == 80 && buffer[p + 1] == 67 &&
            (buffer[p + 2] == 85 && buffer[p + 3] == 82 || buffer[p + 2] == 77 && buffer[p + 3] == 68 || buffer[p + 2] == 83 && buffer[p + 3] == 76); }
        void SaveHeader() { LastHeaderHex = BitConverter.ToString(buffer, 0, Math.Min(count, WireProtocol.HeaderBytes)).Replace('-', ' '); }
        void Drop(int n, bool discarded) { currentCrcRejected = false; Buffer.BlockCopy(buffer, n, buffer, 0, count - n); count -= n; if (discarded) NoiseBytes += n; }
    }
}
