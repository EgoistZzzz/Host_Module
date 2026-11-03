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
        public bool IsSensorFrame { get { return Kind == FrameKind.Fast && Version == 4 && Channels == 9; } }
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
        int lastChannels, lastVersion;
        bool lastCompact;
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
            if ((block.Version == WireProtocol.NoWireVersion || block.Version == 4 || block.Kind != FrameKind.Fast || block.ChannelCount != 3) && rate != WireProtocol.DefaultSampleRate) throw new ArgumentException("分层协议及 v4 记录必须按 20000 控制周期/s 解算时间。");
            if (block.SampleStride != stride) throw new ArgumentException("不同分频的帧必须使用独立序号跟踪器。");
            uint delta = unchecked(block.FirstIndex - expected);
            bool compact = block.Kind == FrameKind.Fast && block.Version == 4 && block.ChannelCount == 3 && (block.SampleCount == 64 || block.SampleCount == 256);
            bool layoutChanged = seen && (lastChannels != block.ChannelCount || lastVersion != block.Version || lastCompact != compact);
            bool reset = seen && delta != 0 && (delta > rate * 10 || delta % stride != 0);
            bool broken = !seen || delta != 0 || layoutChanged;
            if (!seen) { Segment = 1; seen = true; }
            else if (delta != 0)
            {
                Discontinuities++;
                if (delta <= rate * 10 && delta % stride == 0) { MissingSamples += delta / stride; segmentSamples += delta; nextTime += delta / rate; }
                else { Segment++; segmentSamples = 0; }
            }
            if (layoutChanged) { if (!reset) Segment++; segmentSamples = 0; }
            lastChannels = block.ChannelCount; lastVersion = block.Version; lastCompact = compact;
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

    // 三种帧分别跟踪序号；共同的首控制序号用于对齐本连接的名义时间。
    // 重启/大跳变仍按各帧分段，协议没有启动标识，不能据此恢复真实墙钟时间。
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
        public const double RetentionSeconds = 60;
        public const int Capacity = 1200000;
        readonly CurrentSample[] ring;
        int first, count;
        long scalarCount;
        const long MaxScalars = 8000000;
        public CurrentHistory() { ring = new CurrentSample[Capacity]; }
        public CurrentHistory(int capacity) { ring = new CurrentSample[capacity]; }
        public CurrentHistory(CurrentSample[] frozen) { ring = frozen; count = frozen.Length; }
        public int Count { get { return count; } }
        public long Evicted { get; private set; }
        public double Latest { get { return count == 0 ? 0 : At(count - 1).Seconds; } }
        public CurrentSample At(int i) { if (i < 0 || i >= count) throw new ArgumentOutOfRangeException("i"); return ring[(first + i) % ring.Length]; }
        public void Clear() { Array.Clear(ring, 0, ring.Length); first = count = 0; scalarCount = 0; Evicted = 0; }
        public void Add(CurrentSample[] values)
        {
            foreach (CurrentSample s in values)
            {
                while (count > 0 && (count == ring.Length || scalarCount + s.Channels > MaxScalars || s.Seconds - At(0).Seconds > RetentionSeconds))
                { scalarCount -= ring[first].Channels; ring[first] = default(CurrentSample); first = (first + 1) % ring.Length; count--; Evicted++; }
                ring[(first + count++) % ring.Length] = s; scalarCount += s.Channels;
            }
        }
        int LowerBound(double x)
        { int lo = 0, hi = count; while (lo < hi) { int mid = lo + (hi - lo) / 2; if (At(mid).Seconds < x) lo = mid + 1; else hi = mid; } return lo; }
        public CurrentSample[] Recent(int limit)
        { var a = new CurrentSample[Math.Min(count, limit)]; for (int i = 0; i < a.Length; i++) a[i] = At(count - a.Length + i); return a; }
        public CurrentSample[] Snapshot() { return Recent(count); }
        public bool Contains(CurrentSample sample)
        {
            int index = LowerBound(sample.Seconds);
            return index < count && At(index).Equals(sample);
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
        public static void Header(TextWriter writer, int channels = 3, bool timer = false)
        {
            writer.Write("segment,sample_index,nominal_elapsed_s,segment_nominal_s,frame_type,wire_version,channel_count,control_stride,numeric_finite");
            for (int c = 0; c < channels; c++) writer.Write(",CH" + c);
            if (timer) writer.Write(",elapsed_s,segment_elapsed_s,timer_correction_s,timer_status"); writer.WriteLine();
        }
        public static void Write(TextWriter writer, CurrentSample sample, int channels = 3, bool timer = false)
        {
            var culture = CultureInfo.InvariantCulture;
            writer.Write(sample.Segment.ToString(culture) + "," + sample.Index.ToString(culture) + "," + (sample.Seconds - sample.TimeCorrection).ToString("F8", culture) + "," +
                (sample.SegmentSeconds - sample.TimeCorrection).ToString("F8", culture) + "," + FrameLayout.Magic(sample.Kind) + "," + (sample.Version == WireProtocol.NoWireVersion ? "" : sample.Version.ToString(culture)) + "," +
                sample.Channels.ToString(culture) + "," + FrameLayout.Stride(sample.Kind).ToString(culture) + "," + (sample.Finite ? "1" : "0"));
            for (int c = 0; c < channels; c++) { writer.Write(','); if (c < sample.Channels) writer.Write(sample.Value(c).ToString("R", culture)); }
            if (timer) writer.Write("," + sample.Seconds.ToString("F9", culture) + "," + sample.SegmentSeconds.ToString("F9", culture) + "," + sample.TimeCorrection.ToString("F9", culture) + "," + sample.TimerStatus);
            writer.WriteLine();
        }
        public static void WriteSnapshot(TextWriter writer, CurrentSample[] samples)
        {
            int channels = 0; bool timer = false;
            foreach (var sample in samples) { channels = Math.Max(channels, sample.Channels); timer |= sample.TimerStatus != TimerTimeStatus.Nominal; }
            Header(writer, channels, timer); foreach (var sample in samples) Write(writer, sample, channels, timer);
        }
        public static StreamParser ConvertBin(string input, string output, double sampleRate, TimerTimeSettings timer = null)
        {
            if (string.Equals(Path.GetFullPath(input), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("输入和输出不能相同。");
            if (File.Exists(output)) throw new IOException("输出文件已存在，请选择新文件名。");
            int channels = 0;
            // The first pass determines a stable CH header across all layouts in this recording.
            using (var src = File.OpenRead(input))
            {
                var scan = new StreamParser(); var bytes = new byte[65536]; int n;
                Action<CurrentBlock> inspect = delegate(CurrentBlock block) { channels = Math.Max(channels, block.ChannelCount); };
                while ((n = src.Read(bytes, 0, bytes.Length)) > 0) scan.Feed(bytes, 0, n, inspect); scan.Flush(inspect, true);
            }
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
