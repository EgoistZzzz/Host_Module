using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MotorHost.Usart
{
    public struct SignalSample
    {
        public int Segment;
        public uint Index;
        public double Seconds, SegmentSeconds;
        public double TimeCorrection;
        public TimerTimeStatus TimerStatus;
        public int ChannelCount;
        public bool BreakBefore;
        internal float[] RawValues;
        internal int RawOffset;
        public int Channels { get { return ChannelCount; } }
        public float Value(int channel)
        {
            // Gaps and channels absent from a shorter frame have no plotted value.
            if (RawValues == null || (uint)channel >= (uint)ChannelCount) return float.NaN;
            return RawValues[RawOffset + channel];
        }
        public bool Finite { get { for (int c = 0; c < Channels; c++) if (!WireProtocol.Finite(Value(c))) return false; return true; } }

    }

    public sealed class SampleTimeline
    {
        readonly double rate;
        bool seen;
        int lastChannels;
        uint expected;
        long segmentSamples;
        double nextTime;
        readonly TimerTimeAxis timerAxis;
        public long TimerCorrected { get { return timerAxis.Corrected; } }
        public long TimerFallback { get { return timerAxis.Fallback; } }
        public int Segment { get; private set; }
        public long MissingSamples, Discontinuities;
        public SampleTimeline(double sampleRate, TimerTimeSettings timer = null)
        {
            if (!(sampleRate >= 1 && sampleRate <= 1000000)) throw new ArgumentException("采样率应为 1 至 1,000,000 Hz。");
            rate = sampleRate;
            timerAxis = new TimerTimeAxis(timer, rate);
        }
        public SignalSample[] Decode(SampleBlock block)
        {
            uint delta = unchecked(block.FirstIndex - expected);
            bool layoutChanged = seen && lastChannels != block.ChannelCount;
            bool reset = seen && delta > rate * 10;
            bool broken = !seen || delta != 0 || layoutChanged || block.BreakBefore;
            if (!seen) { Segment = 1; seen = true; }
            else if (delta != 0)
            {
                Discontinuities++;
                if (!reset) { MissingSamples += delta; segmentSamples += delta; nextTime += delta / rate; }
                else { Segment++; segmentSamples = 0; }
            }
            if (layoutChanged) { if (!reset) Segment++; segmentSamples = 0; }
            lastChannels = block.ChannelCount;
            if (reset || layoutChanged) timerAxis.Reset();
            var samples = new SignalSample[block.SampleCount];
            for (int i = 0; i < block.SampleCount; i++) {
                var sample = new SignalSample { Segment = Segment, Index = unchecked(block.FirstIndex + (uint)i),
                    Seconds = nextTime + i / rate, SegmentSeconds = (segmentSamples + i) / rate,
                    ChannelCount = block.ChannelCount,
                    RawValues = block.Values, RawOffset = i * block.ChannelCount,
                    BreakBefore = i == 0 && broken };
                timerAxis.Apply(ref sample); samples[i] = sample;
            }
            nextTime += block.SampleCount / rate; segmentSamples += block.SampleCount;
            expected = unchecked(block.FirstIndex + (uint)block.SampleCount); return samples;
        }
    }

    // Full-rate recent cache; overwritten history is explicit, never the recording source.
    public sealed class SignalHistory
    {
        public const int DefaultRetentionSeconds = 60;
        public const int MaximumRetentionSeconds = 600;
        public const int Capacity = 1200000;
        const int ExtendedCapacity = 3000000;
        const long DefaultScalarLimit = 8000000, ExtendedScalarLimit = 24000000;
        const int ChunkSize = 4096;

        readonly int capacity;
        readonly long scalarLimit;
        readonly SignalSample[][] chunks;
        readonly SignalSample[] frozen;
        SignalSample[] spareChunk;
        int first, count;
        long scalarCount;

        static int GroupLimit(int seconds) { return seconds > DefaultRetentionSeconds ? ExtendedCapacity : Capacity; }
        static long ScalarLimit(int seconds) { return seconds > DefaultRetentionSeconds ? ExtendedScalarLimit : DefaultScalarLimit; }

        internal static double NominalRetention(double samplesPerSecond, int channels, int seconds = DefaultRetentionSeconds)
        {
            long groups = Math.Min(GroupLimit(seconds), ScalarLimit(seconds) / Math.Max(1, channels));
            return Math.Min(seconds, groups / samplesPerSecond);
        }

        internal static SignalHistory ForDuration(int seconds)
        {
            if (seconds < 1 || seconds > MaximumRetentionSeconds) throw new ArgumentOutOfRangeException("seconds");
            return new SignalHistory(GroupLimit(seconds), seconds, ScalarLimit(seconds));
        }

        public SignalHistory() : this(Capacity) { }
        public SignalHistory(int capacity) : this(capacity, DefaultRetentionSeconds) { }
        internal SignalHistory(int capacity, int seconds) : this(capacity, seconds, ScalarLimit(seconds)) { }
        internal SignalHistory(int capacity, int seconds, long scalarLimit)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            this.capacity = capacity;
            this.scalarLimit = scalarLimit;
            Retention = seconds;
            chunks = new SignalSample[(capacity + ChunkSize - 1) / ChunkSize][];
        }

        public SignalHistory(SignalSample[] frozen)
        {
            this.frozen = frozen;
            capacity = count = frozen.Length;
            scalarLimit = DefaultScalarLimit;
            Retention = DefaultRetentionSeconds;
        }

        public int Count { get { return count; } }
        public long Evicted { get; private set; }
        internal int Retention { get; private set; }
        internal int LatestChannels { get { return count == 0 ? 0 : At(count - 1).Channels; } }
        internal SignalSample? LastSample { get { return count == 0 ? (SignalSample?)null : At(count - 1); } }
        public double Latest { get { return count == 0 ? 0 : At(count - 1).Seconds; } }

        SignalSample ReadSlot(int slot)
        {
            return frozen == null ? chunks[slot / ChunkSize][slot % ChunkSize] : frozen[slot];
        }

        void WriteSlot(int slot, SignalSample sample)
        {
            if (frozen != null) { frozen[slot] = sample; return; }
            int block = slot / ChunkSize;
            var chunk = chunks[block];
            if (chunk == null)
            {
                int size = Math.Min(ChunkSize, capacity - block * ChunkSize);
                if (spareChunk != null && size == ChunkSize) { chunk = spareChunk; spareChunk = null; }
                else chunk = new SignalSample[size];
                chunks[block] = chunk;
            }
            chunk[slot % ChunkSize] = sample;
        }

        void EvictFirst()
        {
            int block = first / ChunkSize;
            scalarCount -= ReadSlot(first).Channels;
            WriteSlot(first, default(SignalSample));
            first = (first + 1) % capacity;
            count--; Evicted++;
            // The tail can wrap into the same block. Recycle only blocks with no live slots.
            if (chunks == null || first / ChunkSize == block ||
                count > 0 && ((first + count - 1) % capacity) / ChunkSize == block) return;
            var released = chunks[block];
            chunks[block] = null;
            if (released.Length == ChunkSize) spareChunk = released;
        }

        public SignalSample At(int i)
        {
            if (i < 0 || i >= count) throw new ArgumentOutOfRangeException("i");
            return ReadSlot((first + i) % capacity);
        }

        public void Clear()
        {
            if (frozen == null) Array.Clear(chunks, 0, chunks.Length);
            else Array.Clear(frozen, 0, frozen.Length);
            spareChunk = null;
            first = count = 0; scalarCount = 0; Evicted = 0;
        }

        public void Add(SignalSample[] values)
        {
            foreach (SignalSample sample in values)
            {
                while (count > 0 && (count == capacity || scalarCount + sample.Channels > scalarLimit ||
                    sample.Seconds - ReadSlot(first).Seconds > Retention))
                    EvictFirst();
                WriteSlot((first + count++) % capacity, sample); scalarCount += sample.Channels;
            }
        }

        int LowerBound(double x)
        { int lo = 0, hi = count; while (lo < hi) { int mid = lo + (hi - lo) / 2; if (At(mid).Seconds < x) lo = mid + 1; else hi = mid; } return lo; }

        public SignalSample[] Recent(int limit)
        {
            var samples = new SignalSample[Math.Min(count, limit)];
            int copied = 0;
            while (copied < samples.Length)
            {
                int slot = (first + count - samples.Length + copied) % capacity;
                var source = frozen ?? chunks[slot / ChunkSize];
                int offset = frozen == null ? slot % ChunkSize : slot;
                int length = Math.Min(samples.Length - copied, source.Length - offset);
                Array.Copy(source, offset, samples, copied, length);
                copied += length;
            }
            return samples;
        }
        public SignalSample[] Snapshot() { return Recent(count); }
        public bool Contains(SignalSample sample, double displayOrigin = 0)
        {
            int index = LowerBound(sample.Seconds + displayOrigin);
            if (displayOrigin == 0) return index < count && At(index).Equals(sample);
            for (int i = Math.Max(0, index - 1); i <= index && i < count; i++)
            {
                SignalSample original = At(i);
                original.Seconds -= displayOrigin;
                if (original.Equals(sample)) return true;
            }
            return false;
        }
        public SignalSample[] PlotSnapshot(double start, double end, int pixels, int channel = -1)
        {
            pixels = Math.Max(100, Math.Min(2400, pixels));
            int lo = LowerBound(start), hi = Math.Min(count, LowerBound(end) + 1);
            if (hi <= lo || end <= start) return new SignalSample[0];
            if (hi - lo <= pixels * 2)
            { var raw = new SignalSample[hi - lo]; for (int i = 0; i < raw.Length; i++) raw[i] = At(lo + i); return raw; }
            var output = new List<SignalSample>(pixels * 8);
            int a = lo; double scale = pixels / (end - start);
            int[] picks = new int[14];
            while (a < hi)
            {
                int bucket = (int)((At(a).Seconds - start) * scale), b = a + 1;
                while (b < hi && (int)((At(b).Seconds - start) * scale) == bucket) b++;
                picks[0] = a; picks[1] = b - 1; int picked = 2;
                int firstGap = b, lastGap = -1;
                int firstChannel = channel < 0 ? 0 : channel, lastChannel = channel < 0 ? Math.Min(3, At(a).Channels) : channel + 1;
                for (int c = firstChannel; c < lastChannel; c++)
                {
                    int minIndex = a, maxIndex = a; float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    for (int i = a; i < b; i++)
                    {
                        var value = At(i); float y = value.Value(c);
                        bool finite = WireProtocol.Finite(y);
                        if (value.BreakBefore || !finite)
                        {
                            firstGap = Math.Min(firstGap, i); lastGap = Math.Max(lastGap, i);
                            if (!finite) continue;
                        }
                        if (y < low) { low = y; minIndex = i; } if (y > high) { high = y; maxIndex = i; }
                    }
                    picks[picked++] = minIndex; picks[picked++] = maxIndex;
                }
                // Keep the edges of interruptions without letting a noisy pixel
                // expand into an unbounded number of points.
                if (lastGap >= a)
                {
                    for (int i = Math.Max(a, firstGap - 1); i <= Math.Min(b - 1, firstGap + 1); i++) picks[picked++] = i;
                    for (int i = Math.Max(a, lastGap - 1); i <= Math.Min(b - 1, lastGap + 1); i++) picks[picked++] = i;
                }
                Array.Sort(picks, 0, picked);
                int previous = a - 1;
                for (int i = 0; i < picked; i++)
                {
                    int index = picks[i];
                    if (index == previous) continue;
                    SignalSample point = At(index);
                    // A skipped discontinuity must still separate the retained points.
                    for (int j = Math.Max(previous + 1, firstGap); j < index && j <= lastGap && !point.BreakBefore; j++)
                    {
                        SignalSample skipped = At(j);
                        point.BreakBefore = skipped.BreakBefore;
                        for (int c = firstChannel; c < lastChannel && !point.BreakBefore; c++)
                            point.BreakBefore = !WireProtocol.Finite(skipped.Value(c));
                    }
                    output.Add(point); previous = index;
                }
                a = b;
            }
            return output.ToArray();
        }
    }

    public static class CsvData
    {
        public static void Header(TextWriter writer, int channels = 3, bool timer = false, bool includeGap = false, int source = 0)
        {
            writer.Write("segment,sample_index,nominal_elapsed_s,segment_nominal_s,frame_type,wire_version,channel_count,control_stride,numeric_finite");
            for (int c = 0; c < channels; c++) writer.Write("," + (source == 0 ? "CH" + c : CaptureGroup.Columns[source][c]));
            if (timer) writer.Write(",elapsed_s,segment_elapsed_s,timer_correction_s,timer_status");
            if (includeGap) writer.Write(",break_before");
            writer.WriteLine();
        }
        public static void Write(TextWriter writer, SignalSample sample, int channels = 3, bool timer = false, bool includeGap = false, string source = "JustFloat")
        {
            var culture = CultureInfo.InvariantCulture;
            writer.Write(sample.Segment.ToString(culture) + "," + sample.Index.ToString(culture) + "," + (sample.Seconds - sample.TimeCorrection).ToString("F8", culture) + "," +
                (sample.SegmentSeconds - sample.TimeCorrection).ToString("F8", culture) + "," + source + ",," +
                sample.Channels.ToString(culture) + ",1," + (sample.Finite ? "1" : "0"));
            for (int c = 0; c < channels; c++) { writer.Write(','); if (c < sample.Channels) writer.Write(sample.Value(c).ToString("R", culture)); }
            if (timer) writer.Write("," + sample.Seconds.ToString("F9", culture) + "," + sample.SegmentSeconds.ToString("F9", culture) + "," + sample.TimeCorrection.ToString("F9", culture) + "," + sample.TimerStatus);
            if (includeGap) writer.Write(sample.BreakBefore ? ",1" : ",0");
            writer.WriteLine();
        }
        public static void WriteSnapshot(TextWriter writer, SignalSample[] samples, bool includeGap = false, int source = 0)
        {
            int channels = 0; bool timer = false;
            foreach (var sample in samples) { channels = Math.Max(channels, sample.Channels); timer |= sample.TimerStatus != TimerTimeStatus.Nominal; }
            Header(writer, channels, timer, includeGap, source); foreach (var sample in samples) Write(writer, sample, channels, timer, includeGap, source == 0 ? "JustFloat" : CaptureGroup.Names[source]);
        }
        public static StreamParser ConvertBin(string input, string output, double sampleRate, TimerTimeSettings timer = null)
        {
            if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("输入和输出不能相同。");
            if (File.Exists(output)) throw new IOException("输出文件已存在，请选择新文件名。");
            WireProtocol.CheckRecordingProtocol(input);
            int channels = 0;
            // The first pass determines a stable CH header across all layouts in this recording.
            using (var src = File.OpenRead(input))
            {
                var scan = new StreamParser(); var bytes = new byte[65536]; int n;
                Action<SampleBlock> inspect = delegate(SampleBlock block) { channels = Math.Max(channels, block.ChannelCount); };
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0) scan.Feed(bytes, 0, n, inspect); scan.Complete();
            }
            if (channels == 0) throw new InvalidDataException("文件中没有完整的 JustFloat 数据帧。");
            if (timer == null) timer = TimerTimeSettings.ReadRecording(input);
            var parser = new StreamParser(); var timeline = new SampleTimeline(sampleRate, timer);
            bool timed = timer != null && timer.Enabled;
            using (var src = File.OpenRead(input))
            using (var dst = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write), new System.Text.UTF8Encoding(true)))
            {
                Header(dst, channels, timed); var bytes = new byte[65536]; int n;
                Action<SampleBlock> accept = delegate(SampleBlock block) { foreach (var sample in timeline.Decode(block)) Write(dst, sample, channels, timed); };
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0) parser.Feed(bytes, 0, n, accept); parser.Complete();
            }
            return parser;
        }
    }
}
