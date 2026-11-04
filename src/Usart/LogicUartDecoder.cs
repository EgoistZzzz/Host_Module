using System;

namespace PhaseCurrentHost
{
    // A single bit plane: sample n is bit (n & 7) of byte (n >> 3), as in DSView.
    // State survives USB/.dsl boundaries. Only UART bytes go to the existing PCUR parser.
    public sealed class LogicUartDecoder
    {
        readonly double samplesPerBit;
        readonly bool inverted;
        readonly byte[] output = new byte[16384];
        // -1 waits for a falling edge; 0 confirms the start bit; 1..8 are data; 9 checks stop.
        // target is an absolute logic-sample index at the centre of the next bit.
        int state = -1, value, used;
        bool previousHigh;
        long start, target;
        public long Samples { get; private set; }
        public long Bytes { get; private set; }
        public long FramingErrors { get; private set; }
        public long FalseStarts { get; private set; }
        public bool SawHigh { get; private set; }
        public bool SawLow { get; private set; }
        public LogicUartDecoder(long logicRate, double baud, bool invert)
        {
            if (double.IsNaN(baud) || double.IsInfinity(baud) || baud < 1200 || baud > UartBaudSettings.MaximumDecodeBaud || logicRate < baud * 8 || logicRate > 1000000000L)
                throw new ArgumentException("逻辑采样率须至少为实际解码波特率的 8 倍，推荐 10 倍以上。");
            samplesPerBit = (double)logicRate / baud; inverted = invert;
        }
        public void Feed(byte[] data, int count, long validSamples, Action<byte[], int> accept)
        {
            if (data == null || count < 0 || count > data.Length || validSamples < 0 || validSamples > count * 8L)
                throw new ArgumentException("无效的逻辑样本块。");
            long begin = Samples, end = checked(begin + validSamples), cursor = begin;
            while (cursor < end)
            {
                if (state >= 0)
                {
                    if (target >= end) break;
                    bool high = Level(data, target - begin);
                    if (high) SawHigh = true; else SawLow = true;
                    cursor = target + 1;
                    if (state == 0 && high)
                    { FalseStarts++; state = -1; previousHigh = true; continue; }
                    if (state >= 1 && state <= 8 && high) value |= 1 << (state - 1);
                    if (state == 9)
                    {
                        if (high)
                        {
                            output[used++] = (byte)value; Bytes++;
                            if (used == output.Length) { accept(output, used); used = 0; }
                        }
                        else FramingErrors++;
                        state = -1; previousHigh = high;
                    }
                    else { state++; target = start + (long)Math.Floor((state + .5) * samplesPerBit); }
                    continue;
                }
                long local = cursor - begin;
                // Skip flat bytes instead of scanning every sample at 100+ MS/s.
                int packed = data[(int)(local >> 3)] ^ (inverted ? 255 : 0);
                if ((local & 7) == 0 && end - cursor >= 8 && (packed == 255 || packed == 0 && !previousHigh))
                { previousHigh = packed == 255; if (previousHigh) SawHigh = true; else SawLow = true; cursor += 8; continue; }
                bool currentHigh = (packed & (1 << (int)(local & 7))) != 0;
                if (currentHigh) SawHigh = true; else SawLow = true;
                if (previousHigh && !currentHigh)
                { start = cursor; state = value = 0; target = start + (long)Math.Floor(.5 * samplesPerBit); }
                previousHigh = currentHigh; cursor++;
            }
            Samples = end;
            if (used != 0) { accept(output, used); used = 0; }
        }
        bool Level(byte[] data, long local)
        { return (((data[(int)(local >> 3)] >> (int)(local & 7)) & 1) != 0) != inverted; }
    }
}
