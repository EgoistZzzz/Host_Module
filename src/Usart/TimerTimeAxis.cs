using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PhaseCurrentHost
{
    public enum TimerTimeStatus { Nominal, Corrected, MissingChannel, InvalidCount, UnsupportedFormat }

    // JustFloat carries values, not field identities or the timer direction bit.
    // A fixed counting branch must be known independently; CNT is not a timestamp.
    public sealed class TimerTimeSettings
    {
        public bool Enabled;
        public int Channel;
        public double ClockHz = 200000000;
        public int MaxCount = 4999;
        public bool CountDown;
        public TimerTimeSettings Copy() { return (TimerTimeSettings)MemberwiseClone(); }
        public static TimerTimeSettings Current125P() { return new TimerTimeSettings { Enabled = true }; }
        public void Validate(double sampleRate)
        {
            if (Channel < 0 || Channel >= 64 || MaxCount < 1 || MaxCount > 16777215 ||
                double.IsNaN(ClockHz) || double.IsInfinity(ClockHz) || ClockHz < 1 || ClockHz > 2000000000 ||
                double.IsNaN(sampleRate) || double.IsInfinity(sampleRate) || sampleRate < 1 ||
                MaxCount / ClockHz >= 0.5 / sampleRate)
                throw new ArgumentException("TIMER 参数无效：通道为 CH0..CH63，计数范围/时钟必须小于半个名义采样周期。");
        }
        public string Summary()
        {
            return "timer_axis_enabled=" + Enabled.ToString().ToLowerInvariant() + "\r\ntimer_axis_channel=" + Channel +
                "\r\ntimer_axis_clock_hz=" + ClockHz.ToString("R", CultureInfo.InvariantCulture) +
                "\r\ntimer_axis_max_count=" + MaxCount + "\r\ntimer_axis_count_down=" + CountDown.ToString().ToLowerInvariant() +
                "\r\ntimer_axis_method=fixed_branch_relative_phase_v1\r\ntimer_axis_scope=justfloat_with_explicit_timer_channel";
        }
        // Old files without these keys stay nominal unless the caller explicitly supplies settings.
        public static TimerTimeSettings ReadRecording(string input)
        {
            string meta = input + ".meta.txt";
            if (!File.Exists(meta)) return null;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(meta)) {
                int split = line.IndexOf('='); if (split > 0) values[line.Substring(0, split)] = line.Substring(split + 1).Trim();
            }
            if (!values.ContainsKey("timer_axis_enabled")) return null;
            try {
                if (values["timer_axis_method"] != "fixed_branch_relative_phase_v1") throw new FormatException();
                return new TimerTimeSettings { Enabled = bool.Parse(values["timer_axis_enabled"]),
                    Channel = int.Parse(values["timer_axis_channel"], CultureInfo.InvariantCulture),
                    ClockHz = double.Parse(values["timer_axis_clock_hz"], CultureInfo.InvariantCulture),
                    MaxCount = int.Parse(values["timer_axis_max_count"], CultureInfo.InvariantCulture),
                    CountDown = bool.Parse(values["timer_axis_count_down"]) };
            } catch (Exception ex) {
                if (!(ex is FormatException) && !(ex is OverflowException) && !(ex is KeyNotFoundException)) throw;
                throw new InvalidDataException("录波的 TIMER 时间轴元数据无效，请检查 .meta.txt。", ex);
            }
        }
    }

    internal sealed class TimerTimeAxis
    {
        readonly TimerTimeSettings settings;
        bool anchored;
        float reference;
        TimerTimeStatus previous;
        public long Corrected, Fallback;
        public TimerTimeAxis(TimerTimeSettings value, double rate)
        { settings = (value ?? new TimerTimeSettings()).Copy(); if (settings.Enabled) settings.Validate(rate); }
        public void Reset() { anchored = false; previous = TimerTimeStatus.Nominal; }
        public void Apply(ref CurrentSample sample)
        {
            if (!settings.Enabled) return;
            sample.TimerStatus = sample.Kind != FrameKind.Fast || sample.Version != WireProtocol.NoWireVersion ? TimerTimeStatus.UnsupportedFormat :
                settings.Channel >= sample.Channels ? TimerTimeStatus.MissingChannel : TimerTimeStatus.Corrected;
            if (sample.TimerStatus == TimerTimeStatus.Corrected) {
                float count = sample.Value(settings.Channel);
                if (!WireProtocol.Finite(count) || count < 0 || count > settings.MaxCount || count != Math.Floor(count))
                    sample.TimerStatus = TimerTimeStatus.InvalidCount;
                else {
                    if (!anchored) { reference = count; anchored = true; }
                    // Signed offset, never unsigned modulo. Down-counting reverses the sign.
                    sample.TimeCorrection = (count - reference) * (settings.CountDown ? -1.0 : 1.0) / settings.ClockHz;
                    sample.Seconds += sample.TimeCorrection; sample.SegmentSeconds += sample.TimeCorrection;
                    Corrected++;
                }
            }
            if (sample.TimerStatus != TimerTimeStatus.Corrected) Fallback++;
            if (previous != sample.TimerStatus) sample.BreakBefore = true;
            previous = sample.TimerStatus;
        }
    }
}
