using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PhaseCurrentHost
{
    public struct CurrentSample
    {
        public int Segment;
        public uint Index;
        public double Seconds, SegmentSeconds;
        public double TimeCorrection;
        public TimerTimeStatus TimerStatus;
        public float U, V, W;
        public float Extra0, Extra1, Extra2;
        public float Extra3, Extra4, Extra5, Extra6;
        public FrameKind Kind;
        public int ChannelCount, Version;
        public bool BreakBefore;
        internal float[] RawValues;
        internal int RawOffset;
        public int Channels { get { return ChannelCount == 0 ? 3 : ChannelCount; } }
        public float Value(int c)
        {
            if (c < 0 || c >= Channels) return float.NaN;
            if (RawValues != null) return RawValues[RawOffset + c];
            return c == 0 ? U : c == 1 ? V : c == 2 ? W : c == 3 ? Extra0 : c == 4 ? Extra1 : c == 5 ? Extra2 :
                c == 6 ? Extra3 : c == 7 ? Extra4 : c == 8 ? Extra5 : float.NaN;
        }
        public float WireValue(int c) { return Value(c); }
        public bool PhaseFinite { get { for (int c = 0; c < Math.Min(3, Channels); c++) if (!WireProtocol.Finite(Value(c))) return false; return true; } }
        public bool Finite { get { for (int c = 0; c < Channels; c++) if (!WireProtocol.Finite(Value(c))) return false; return true; } }

    }

    public sealed class SequenceTracker
    {
        readonly double rate;
        readonly int stride;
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
        public SequenceTracker(double sampleRate) : this(sampleRate, 1, 0) { }
        public SequenceTracker(double sampleRate, int sampleStride, double initialSeconds, TimerTimeSettings timer = null)
        { if (double.IsNaN(sampleRate) || double.IsInfinity(sampleRate) || sampleRate < 1 || sampleRate > 1000000 || sampleStride < 1) throw new ArgumentException("Invalid nominal sample rate/stride"); rate = sampleRate; stride = sampleStride; nextTime = initialSeconds; timerAxis = new TimerTimeAxis(timer, rate); }
        public CurrentSample[] Decode(CurrentBlock block)
        {
            if (block.SampleStride != stride) throw new ArgumentException("不同分频的帧必须使用独立序号跟踪器。");
            uint delta = unchecked(block.FirstIndex - expected);
            bool layoutChanged = seen && lastChannels != block.ChannelCount;
            bool reset = seen && delta != 0 && (delta > rate * 10 || delta % stride != 0);
            bool broken = !seen || delta != 0 || layoutChanged || block.BreakBefore;
            if (!seen) { Segment = 1; seen = true; }
            else if (delta != 0)
            {
                Discontinuities++;
                if (delta <= rate * 10 && delta % stride == 0) { MissingSamples += delta / stride; segmentSamples += delta; nextTime += delta / rate; }
                else { Segment++; segmentSamples = 0; }
            }
            if (layoutChanged) { if (!reset) Segment++; segmentSamples = 0; }
            lastChannels = block.ChannelCount;
            if (reset || layoutChanged) timerAxis.Reset();
            var samples = new CurrentSample[block.SampleCount];
            for (int i = 0; i < block.SampleCount; i++) {
                var sample = new CurrentSample { Segment = Segment, Index = unchecked(block.FirstIndex + (uint)(i * stride)),
                    Seconds = nextTime + i * stride / rate, SegmentSeconds = (segmentSamples + i * stride) / rate,
                    Kind = block.Kind, ChannelCount = block.ChannelCount, Version = block.Version,
                    RawValues = block.Values, RawOffset = i * block.ChannelCount,
                    U = block.Values[i * block.ChannelCount],
                    V = block.ChannelCount > 1 ? block.Values[i * block.ChannelCount + 1] : float.NaN,
                    W = block.ChannelCount > 2 ? block.Values[i * block.ChannelCount + 2] : float.NaN,
                    BreakBefore = i == 0 && broken };
                timerAxis.Apply(ref sample); samples[i] = sample;
            }
            nextTime += block.SampleCount * stride / rate; segmentSamples += block.SampleCount * stride;
            expected = unchecked(block.FirstIndex + (uint)(block.SampleCount * stride)); return samples;
        }
    }

    // JustFloat 各组由接收端顺序编号；名义采样率决定其显示时间。
    public sealed class StreamSequenceTracker
    {
        readonly double rate;
        readonly SequenceTracker[] trackers = new SequenceTracker[3];
        bool anchored;
        uint origin;
        readonly TimerTimeSettings timerSettings;
        public StreamSequenceTracker(double controlRate, TimerTimeSettings timer = null)
        { if (double.IsNaN(controlRate) || double.IsInfinity(controlRate) || controlRate < 1 || controlRate > 1000000) throw new ArgumentException("Invalid nominal control rate"); rate = controlRate; timerSettings = timer == null ? null : timer.Copy(); if (timerSettings != null && timerSettings.Enabled) timerSettings.Validate(rate); }
        public long TimerCorrected { get { return trackers[0] == null ? 0 : trackers[0].TimerCorrected; } }
        public long TimerFallback { get { return trackers[0] == null ? 0 : trackers[0].TimerFallback; } }
        public long MissingSamples { get { long n = 0; foreach (var t in trackers) if (t != null) n += t.MissingSamples; return n; } }
        public long Discontinuities { get { long n = 0; foreach (var t in trackers) if (t != null) n += t.Discontinuities; return n; } }
        public int Segment { get { return trackers[0] == null ? 0 : trackers[0].Segment; } }
        public long Missing(FrameKind kind) { return trackers[(int)kind] == null ? 0 : trackers[(int)kind].MissingSamples; }
        public CurrentSample[] Decode(CurrentBlock block)
        {
            if (!anchored) { origin = block.FirstIndex; anchored = true; }
            int k = (int)block.Kind;
            if (trackers[k] == null) trackers[k] = new SequenceTracker(rate, block.SampleStride, unchecked((int)(block.FirstIndex - origin)) / rate, k == 0 ? timerSettings : null);
            return trackers[k].Decode(block);
        }
    }

    // Full-rate recent cache; overwritten history is explicit, never the recording source.
    public sealed class CurrentHistory
    {
        public const int DefaultRetentionSeconds = 60;
        public const int MaximumRetentionSeconds = 600;
        public const int Capacity = 1200000;
        const int ExtendedCapacity = 3000000;
        const long DefaultScalarLimit = 8000000, ExtendedScalarLimit = 24000000;
        const int ChunkSize = 4096;

        readonly int capacity;
        readonly long scalarLimit;
        readonly CurrentSample[][] chunks;
        readonly CurrentSample[] frozen;
        CurrentSample[] spareChunk;
        int first, count;
        long scalarCount;

        static int GroupLimit(int seconds) { return seconds > DefaultRetentionSeconds ? ExtendedCapacity : Capacity; }
        static long ScalarLimit(int seconds) { return seconds > DefaultRetentionSeconds ? ExtendedScalarLimit : DefaultScalarLimit; }

        internal static double NominalRetention(double samplesPerSecond, int channels, int seconds = DefaultRetentionSeconds)
        {
            long groups = Math.Min(GroupLimit(seconds), ScalarLimit(seconds) / Math.Max(1, channels));
            return Math.Min(seconds, groups / samplesPerSecond);
        }

        internal static CurrentHistory ForDuration(int seconds)
        {
            if (seconds < 1 || seconds > MaximumRetentionSeconds) throw new ArgumentOutOfRangeException("seconds");
            return new CurrentHistory(GroupLimit(seconds), seconds, ScalarLimit(seconds));
        }

        public CurrentHistory() : this(Capacity) { }
        public CurrentHistory(int capacity) : this(capacity, DefaultRetentionSeconds) { }
        internal CurrentHistory(int capacity, int seconds) : this(capacity, seconds, ScalarLimit(seconds)) { }
        internal CurrentHistory(int capacity, int seconds, long scalarLimit)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException("capacity");
            this.capacity = capacity;
            this.scalarLimit = scalarLimit;
            Retention = seconds;
            chunks = new CurrentSample[(capacity + ChunkSize - 1) / ChunkSize][];
        }

        public CurrentHistory(CurrentSample[] frozen)
        {
            this.frozen = frozen;
            capacity = count = frozen.Length;
            scalarLimit = DefaultScalarLimit;
            Retention = DefaultRetentionSeconds;
        }

        public int Count { get { return count; } }
        public long Evicted { get; private set; }
        internal int Retention { get; private set; }
        public double Latest { get { return count == 0 ? 0 : At(count - 1).Seconds; } }

        CurrentSample ReadSlot(int slot)
        {
            return frozen == null ? chunks[slot / ChunkSize][slot % ChunkSize] : frozen[slot];
        }

        void WriteSlot(int slot, CurrentSample sample)
        {
            if (frozen != null) { frozen[slot] = sample; return; }
            int block = slot / ChunkSize;
            var chunk = chunks[block];
            if (chunk == null)
            {
                int size = Math.Min(ChunkSize, capacity - block * ChunkSize);
                if (spareChunk != null && size == ChunkSize) { chunk = spareChunk; spareChunk = null; }
                else chunk = new CurrentSample[size];
                chunks[block] = chunk;
            }
            chunk[slot % ChunkSize] = sample;
        }

        void EvictFirst()
        {
            int block = first / ChunkSize;
            scalarCount -= ReadSlot(first).Channels;
            WriteSlot(first, default(CurrentSample));
            first = (first + 1) % capacity;
            count--; Evicted++;
            // The tail can wrap into the same block. Recycle only blocks with no live slots.
            if (chunks == null || first / ChunkSize == block ||
                count > 0 && ((first + count - 1) % capacity) / ChunkSize == block) return;
            var released = chunks[block];
            chunks[block] = null;
            if (released.Length == ChunkSize) spareChunk = released;
        }

        public CurrentSample At(int i)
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

        public void Add(CurrentSample[] values)
        {
            foreach (CurrentSample sample in values)
            {
                while (count > 0 && (count == capacity || scalarCount + sample.Channels > scalarLimit ||
                    sample.Seconds - ReadSlot(first).Seconds > Retention))
                    EvictFirst();
                WriteSlot((first + count++) % capacity, sample); scalarCount += sample.Channels;
            }
        }

        int LowerBound(double x)
        { int lo = 0, hi = count; while (lo < hi) { int mid = lo + (hi - lo) / 2; if (At(mid).Seconds < x) lo = mid + 1; else hi = mid; } return lo; }

        public CurrentSample[] Recent(int limit)
        {
            var samples = new CurrentSample[Math.Min(count, limit)];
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
        public CurrentSample[] Snapshot() { return Recent(count); }
        public bool Contains(CurrentSample sample, double displayOrigin = 0)
        {
            int index = LowerBound(sample.Seconds + displayOrigin);
            if (displayOrigin == 0) return index < count && At(index).Equals(sample);
            for (int i = Math.Max(0, index - 1); i <= index && i < count; i++)
            {
                CurrentSample original = At(i);
                original.Seconds -= displayOrigin;
                if (original.Equals(sample)) return true;
            }
            return false;
        }
        public CurrentSample[] PlotSnapshot(double start, double end, int pixels, int channel = -1)
        {
            pixels = Math.Max(100, Math.Min(2400, pixels));
            int lo = LowerBound(start), hi = Math.Min(count, LowerBound(end) + 1);
            if (hi <= lo || end <= start) return new CurrentSample[0];
            if (hi - lo <= pixels * 2)
            { var raw = new CurrentSample[hi - lo]; for (int i = 0; i < raw.Length; i++) raw[i] = At(lo + i); return raw; }
            var output = new List<CurrentSample>(pixels * 8);
            int a = lo; double scale = pixels / (end - start);
            int[] picks = new int[8];
            while (a < hi)
            {
                int bucket = (int)((At(a).Seconds - start) * scale), b = a + 1;
                while (b < hi && (int)((At(b).Seconds - start) * scale) == bucket) b++;
                picks[0] = a; picks[1] = b - 1; int picked = 2;
                bool gap = false;
                int firstChannel = channel < 0 ? 0 : channel, lastChannel = channel < 0 ? Math.Min(3, At(a).Channels) : channel + 1;
                for (int c = firstChannel; c < lastChannel; c++)
                {
                    int minIndex = a, maxIndex = a; float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    for (int i = a; i < b; i++)
                    {
                        var value = At(i); float y = value.Value(c);
                        gap |= value.BreakBefore || !WireProtocol.Finite(y);
                        if (y < low) { low = y; minIndex = i; } if (y > high) { high = y; maxIndex = i; }
                    }
                    picks[picked++] = minIndex; picks[picked++] = maxIndex;
                }
                if (gap)
                {
                    CurrentSample value = At(a); value.RawValues = null;
                    value.U = value.V = value.W = value.Extra0 = value.Extra1 = value.Extra2 = value.Extra3 = value.Extra4 = value.Extra5 = value.Extra6 = float.NaN;
                    value.BreakBefore = true; output.Add(value);
                }
                else
                {
                    Array.Sort(picks, 0, picked); int previous = -1;
                    for (int i = 0; i < picked; i++) if (picks[i] != previous) { output.Add(At(picks[i])); previous = picks[i]; }
                }
                a = b;
            }
            return output.ToArray();
        }
    }

    public static class CsvData
    {
        public static void Header(TextWriter writer, int channels = 3, bool timer = false, bool includeGap = false)
        {
            writer.Write("segment,sample_index,nominal_elapsed_s,segment_nominal_s,frame_type,wire_version,channel_count,control_stride,numeric_finite");
            for (int c = 0; c < channels; c++) writer.Write(",CH" + c);
            if (timer) writer.Write(",elapsed_s,segment_elapsed_s,timer_correction_s,timer_status");
            if (includeGap) writer.Write(",break_before");
            writer.WriteLine();
        }
        public static void Write(TextWriter writer, CurrentSample sample, int channels = 3, bool timer = false, bool includeGap = false)
        {
            var culture = CultureInfo.InvariantCulture;
            writer.Write(sample.Segment.ToString(culture) + "," + sample.Index.ToString(culture) + "," + (sample.Seconds - sample.TimeCorrection).ToString("F8", culture) + "," +
                (sample.SegmentSeconds - sample.TimeCorrection).ToString("F8", culture) + "," + FrameLayout.Magic(sample.Kind) + "," + (sample.Version == WireProtocol.NoWireVersion ? "" : sample.Version.ToString(culture)) + "," +
                sample.Channels.ToString(culture) + "," + FrameLayout.Stride(sample.Kind).ToString(culture) + "," + (sample.Finite ? "1" : "0"));
            for (int c = 0; c < channels; c++) { writer.Write(','); if (c < sample.Channels) writer.Write(sample.Value(c).ToString("R", culture)); }
            if (timer) writer.Write("," + sample.Seconds.ToString("F9", culture) + "," + sample.SegmentSeconds.ToString("F9", culture) + "," + sample.TimeCorrection.ToString("F9", culture) + "," + sample.TimerStatus);
            if (includeGap) writer.Write(sample.BreakBefore ? ",1" : ",0");
            writer.WriteLine();
        }
        public static void WriteSnapshot(TextWriter writer, CurrentSample[] samples, bool includeGap = false)
        {
            int channels = 0; bool timer = false;
            foreach (var sample in samples) { channels = Math.Max(channels, sample.Channels); timer |= sample.TimerStatus != TimerTimeStatus.Nominal; }
            Header(writer, channels, timer, includeGap); foreach (var sample in samples) Write(writer, sample, channels, timer, includeGap);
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
                Action<CurrentBlock> inspect = delegate(CurrentBlock block) { channels = Math.Max(channels, block.ChannelCount); };
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0) scan.Feed(bytes, 0, n, inspect); scan.Flush(inspect, true);
            }
            if (channels == 0) throw new InvalidDataException("文件中没有完整的 JustFloat 数据帧。");
            if (timer == null) timer = TimerTimeSettings.ReadRecording(input);
            var parser = new StreamParser(); var sequence = new StreamSequenceTracker(sampleRate, timer);
            bool timed = timer != null && timer.Enabled;
            using (var src = File.OpenRead(input))
            using (var dst = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write), new System.Text.UTF8Encoding(true)))
            {
                Header(dst, channels, timed); var bytes = new byte[65536]; int n;
                Action<CurrentBlock> accept = delegate(CurrentBlock block) { foreach (var sample in sequence.Decode(block)) Write(dst, sample, channels, timed); };
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0) parser.Feed(bytes, 0, n, accept); parser.Flush(accept, true);
            }
            return parser;
        }
    }
}
