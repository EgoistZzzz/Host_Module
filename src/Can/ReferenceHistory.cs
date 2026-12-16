using System;
using System.Diagnostics;
using MotorHost.Usart;

namespace MotorHost
{
    internal static class HostTime
    {
        internal static double Now { get { return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency; } }
    }

    // An immutable, first-packet arrival anchor. This is display alignment,
    // not a shared hardware clock or a measurement of CAN-to-USART latency.
    internal sealed class ScopeTimeAnchor
    {
        internal readonly bool Replay, Anchored;
        internal readonly double HostSeconds, SampleSeconds;
        internal ScopeTimeAnchor(bool replay) { Replay = replay; }
        internal ScopeTimeAnchor(bool replay, double host, double sample)
        { Replay = replay; Anchored = true; HostSeconds = host; SampleSeconds = sample; }
        internal double Offset { get { return HostSeconds - SampleSeconds; } }
    }

    // UI-owned, bounded host-time history shared by sent references and CAN
    // telemetry. Samples keep source identity outside this storage class.
    internal class HostSignalHistory
    {
        internal const int Capacity = 24000;
        internal const double RetentionSeconds = 120;
        readonly SignalSample[] ring = new SignalSample[Capacity];
        int first, count, generation = 1;
        uint next;
        internal long Revision { get; private set; }
        internal int Count { get { return count; } }
        internal double Origin { get; private set; }
        internal double Latest { get { return count == 0 ? Origin : At(count - 1).Seconds; } }
        internal SignalSample? Last { get { return count == 0 ? (SignalSample?)null : At(count - 1); } }
        SignalSample At(int index) { return ring[(first + index) % Capacity]; }
        internal virtual void Clear()
        { Array.Clear(ring, 0, ring.Length); first = count = 0; Origin = 0; next = 0; generation++; Revision++; }
        internal event Action<SignalSample> SampleAdded;
        protected bool Append(double time, float[] values, bool broken)
        {
            if (double.IsNaN(time) || double.IsInfinity(time) || time < 0 || count > 0 && time < Latest) return false;
            if (count == 0) Origin = time;
            while (count > 0 && (count == Capacity || time - At(0).Seconds > RetentionSeconds))
            { ring[first] = default(SignalSample); first = (first + 1) % Capacity; count--; }
            ring[(first + count++) % Capacity] = new SignalSample { Seconds = time, Index = next++, Segment = generation,
                ChannelCount = values.Length, RawValues = values, BreakBefore = broken };
            Revision++;
            if (SampleAdded != null) SampleAdded(At(count - 1));
            return true;
        }
        int LowerBound(double time)
        {
            int lo = 0, hi = count;
            while (lo < hi) { int mid = lo + (hi - lo) / 2; if (At(mid).Seconds < time) lo = mid + 1; else hi = mid; }
            return lo;
        }
        internal SignalSample[] Snapshot(double offset)
        { return Range(double.NegativeInfinity, double.PositiveInfinity, offset); }
        internal SignalSample[] Range(double start, double end, double offset)
        {
            int lo = Math.Max(0, LowerBound(start + offset) - 1), hi = Math.Min(count, LowerBound(end + offset) + 1);
            var result = new SignalSample[Math.Max(0, hi - lo)];
            for (int i = 0; i < result.Length; i++) { result[i] = At(lo + i); result[i].Seconds -= offset; }
            return result;
        }
        internal bool Contains(SignalSample sample)
        {
            if (count == 0) return false;
            int index = unchecked((int)(sample.Index - At(0).Index));
            return index >= 0 && index < count && At(index).Segment == sample.Segment && At(index).RawValues == sample.RawValues;
        }
        internal static SignalSample[] Slice(SignalSample[] values, double start, double end)
        {
            int lo = 0; while (lo < values.Length && values[lo].Seconds < start) lo++;
            lo = Math.Max(0, lo - 1); int hi = lo;
            while (hi < values.Length && values[hi].Seconds <= end) hi++;
            hi = Math.Min(values.Length, hi + 1);
            var result = new SignalSample[hi - lo]; Array.Copy(values, lo, result, 0, result.Length); return result;
        }
    }
    internal sealed class ReferenceHistory : HostSignalHistory
    {
        internal static readonly string[] Names = { "位置参考 (°)", "速度参考 (rpm)", "Iq 参考 (A)", "速度上限 (rpm)", "Iq 限幅 (A)" };
        bool active;
        internal override void Clear() { base.Clear(); active = false; }
        internal void Add(double hostSeconds, MotionCommand command)
        {
            if (command == null) return;
            var values = new[] { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN };
            if (command.Mode == MotionMode.Position) { values[0] = command.Target; values[3] = command.SpeedLimit; }
            else if (command.Mode == MotionMode.Hybrid) { values[0] = command.Target; values[1] = command.HybridSpeed; }
            else if (command.Mode == MotionMode.Speed) values[1] = command.Target;
            else values[2] = command.Target;
            if (command.Mode == MotionMode.Speed || command.Mode == MotionMode.Position) values[4] = command.CurrentLimit;
            if (Append(hostSeconds, values, !active)) active = true;
        }
        internal void End(double hostSeconds)
        {
            if (active && Append(hostSeconds, new[] { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN }, false)) active = false;
        }
    }
    internal sealed class TorqueMeterHistory : HostSignalHistory
    {
        internal static readonly string[] Names = { "扭矩 (N·m)", "仪表转速 (rpm)", "功率 (kW)" };
        bool gap = true;
        internal void Break() { gap = true; }
        internal override void Clear() { base.Clear(); Break(); }
        internal void Add(TorqueReading value)
        {
            if (Append(value.Seconds, new[] { (float)value.TorqueNm, (float)value.SpeedRpm, (float)value.PowerKw },
                gap || value.Seconds - Latest > .65)) gap = false;
        }
    }

    internal sealed class CanFeedbackHistory : HostSignalHistory
    {
        internal static readonly string[] Names = { "角度反馈 (°)", "转速反馈 (rpm)", "Iq 反馈 (A)" };
        internal void Add(double hostSeconds, Feedback value)
        {
            if (value == null || !value.IsMotionSample) return;
            Append(hostSeconds, new[] { value.Position, value.Speed, value.Iq }, Count == 0 || hostSeconds - Latest > .25);
        }
    }
}
