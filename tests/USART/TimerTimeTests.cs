using System;
using System.Globalization;
using System.IO;
using System.Threading;
using MotorHost.Usart;

public static class TimerTimeTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Near(double actual, double expected) { Check(Math.Abs(actual - expected) < 1e-12, actual.ToString("R") + " != " + expected.ToString("R")); }
    static SampleBlock Block(uint first, params float[] counts)
    {
        var block = new SampleBlock(counts.Length, 7) { FirstIndex = first };
        for (int i = 0; i < counts.Length; i++) { block.Values[i * 7] = counts[i]; block.Values[i * 7 + 3] = -1.23456f + i; }
        return block;
    }
    public static void Run(Action<string, Action> test)
    {
        test("TIMER: 200MHz signed phase correction preserves raw Iq and nominal CSV", delegate {
            var block = Block(1000, 800, 900, 700); var values = new SampleTimeline(20000, TimerTimeSettings.DefaultProfile()).Decode(block);
            Near(values[1].Seconds, .0000505); Near(values[2].Seconds, .0000995); Near(values[2].TimeCorrection, -.0000005);
            for (int i = 0; i < values.Length; i++) { Check(values[i].Value(3) == block.Values[i * 7 + 3], "Iq changed"); Check(values[i].TimerStatus == TimerTimeStatus.Corrected, "not corrected"); }
            var csv = new StringWriter(CultureInfo.InvariantCulture); CsvData.WriteSnapshot(csv, values);
            Check(csv.ToString().Contains("elapsed_s,segment_elapsed_s,timer_correction_s,timer_status") && csv.ToString().Contains("0.000050500") && csv.ToString().Contains("0.00005000"), "time columns lost");
        });
        test("TIMER: selection follows configured CH and down-counting reverses offset", delegate {
            var settings = TimerTimeSettings.DefaultProfile(); settings.Channel = 2; settings.CountDown = true;
            var block = Block(0, 9000, 9000); block.Values[2] = 800; block.Values[9] = 900;
            var values = new SampleTimeline(20000, settings).Decode(block); Near(values[1].Seconds, .0000495);
        });
        test("TIMER: uint sequence wrap and dropped groups retain signed fine phase", delegate {
            var tracker = new SampleTimeline(20000, TimerTimeSettings.DefaultProfile()); tracker.Decode(Block(uint.MaxValue, 800));
            var wrap = tracker.Decode(Block(0, 700)); Near(wrap[0].Seconds, .0000495); Check(!wrap[0].BreakBefore, "wrap broke line");
            var gap = tracker.Decode(Block(3, 900)); Near(gap[0].Seconds, .0002005); Check(tracker.MissingSamples == 2 && gap[0].BreakBefore, "gap hidden");
        });
        test("TIMER: device restart and layout change establish new phase reference", delegate {
            var tracker = new SampleTimeline(20000, TimerTimeSettings.DefaultProfile()); tracker.Decode(Block(500, 700, 900));
            var reset = tracker.Decode(Block(0, 1000, 1050)); Near(reset[0].TimeCorrection, 0); Check(reset[0].Segment == 2 && reset[0].BreakBefore, "restart lost");
            var changed = new SampleBlock(1, 8) { FirstIndex = 2 }; changed.Values[0] = 2000;
            var layout = tracker.Decode(changed); Near(layout[0].TimeCorrection, 0); Check(layout[0].Segment == 3, "layout reference kept");
        });
        test("TIMER: invalid integer range and missing column fall back visibly without touching data", delegate {
            var tracker = new SampleTimeline(20000, TimerTimeSettings.DefaultProfile());
            var values = tracker.Decode(Block(0, 800, float.NaN, -1, 5000, 801.5f, 700));
            for (int i = 1; i <= 4; i++) { Check(values[i].TimerStatus == TimerTimeStatus.InvalidCount, "invalid count used"); Near(values[i].Seconds, i / 20000.0); }
            Near(values[5].Seconds, .0002495); Check(values[1].BreakBefore && values[5].BreakBefore && tracker.TimerFallback == 4, "fallback hidden");
            var settings = TimerTimeSettings.DefaultProfile(); settings.Channel = 63;
            var missing = new SampleTimeline(20000, settings).Decode(Block(0, 800)); Check(missing[0].TimerStatus == TimerTimeStatus.MissingChannel, "column guessed");
        });
        test("TIMER: disabled timer retains nominal time and CSV schema", delegate {
            var values = new SampleTimeline(20000).Decode(Block(0, 800, 900)); Near(values[1].Seconds, .00005);
            var csv = new StringWriter(); CsvData.WriteSnapshot(csv, values); Check(!csv.ToString().Contains("timer_status"), "nominal CSV changed");
        });
        test("TIMER: extreme valid count differences remain strictly monotonic across fallback", delegate {
            var values = new SampleTimeline(20000, TimerTimeSettings.DefaultProfile()).Decode(Block(0, 2500, 4999, 0, float.PositiveInfinity, 4999, 0));
            for (int i = 1; i < values.Length; i++) Check(values[i].Seconds > values[i - 1].Seconds, "time reversed");
        });
        test("TIMER: invalid clock bounds are rejected and caller mutations cannot change active decoding", delegate {
            var settings = TimerTimeSettings.DefaultProfile(); var tracker = new SampleTimeline(20000, settings); settings.ClockHz = 100000000; settings.Channel = 5;
            var values = tracker.Decode(Block(0, 800, 900)); Near(values[1].Seconds, .0000505);
            bool rejected = false; try { new SampleTimeline(20000, settings); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "nonmonotonic configuration allowed");
        });
        test("TIMER: recording metadata drives replay and full CSV with identical intervals", delegate {
            string dir = Path.Combine(Path.GetTempPath(), "TimerAxis_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try {
                string bin = Path.Combine(dir, "data.bin"), csv = Path.Combine(dir, "data.csv");
                byte[] frame = WireProtocol.EncodeFrames(32, 9, delegate(int i, int c) { return c == 0 ? 800 + (i % 3 - 1) * 100 : c == 3 ? -1.23456f : 0; }); File.WriteAllBytes(bin, frame);
                File.WriteAllText(bin + ".meta.txt", TimerTimeSettings.DefaultProfile().Summary());
                CsvData.ConvertBin(bin, csv, 20000); string[] lines = File.ReadAllLines(csv); string[] row = lines[2].Split(',');
                Check(lines[0].EndsWith("timer_status") && row[row.Length - 1] == "Corrected" && row[12] == "-1.23456", "metadata conversion failed");
                using (var receiver = new Receiver()) {
                    receiver.Start("", 12000000, 20000, false, bin);
                    string recording = Path.Combine(dir, "recorded.bin"); receiver.StartRecording(recording);
                    for (int i = 0; i < 100 && receiver.Stats().Running; i++) Thread.Sleep(20);
                    receiver.Stop(); var samples = receiver.CacheSnapshot(); Check(samples.Length == 32 && receiver.Stats().TimerCorrected == 32, "replay nominal");
                    Near(samples[1].Seconds, double.Parse(row[row.Length - 4], CultureInfo.InvariantCulture)); Check(samples[1].Value(3) == -1.23456f, "replay changed Iq");
                    var recordedSettings = TimerTimeSettings.ReadRecording(recording);
                    Check(recordedSettings != null && recordedSettings.Enabled && recordedSettings.ClockHz == 200000000, "recording metadata lost");
                    using (var diagnostic = new ReceiveDiagnostics(dir, "offline test", 20000, recordedSettings)) {
                        diagnostic.Capture(frame, frame.Length); diagnostic.Finish(receiver.Stats());
                        Check(TimerTimeSettings.ReadRecording(diagnostic.RawPath).Enabled, "diagnostic metadata lost");
                    }
                }
                File.WriteAllText(bin + ".meta.txt", "old_record=true"); Check(TimerTimeSettings.ReadRecording(bin) == null, "old metadata guessed");
                CsvData.ConvertBin(bin, Path.Combine(dir, "old.csv"), 20000); Check(!File.ReadAllLines(Path.Combine(dir, "old.csv"))[0].Contains("timer_status"), "old file corrected silently");
                File.WriteAllText(bin + ".meta.txt", "timer_axis_enabled=true\r\ntimer_axis_method=unknown");
                bool rejected = false; try { TimerTimeSettings.ReadRecording(bin); } catch (InvalidDataException) { rejected = true; } Check(rejected, "bad metadata accepted");
            } finally { Directory.Delete(dir, true); }
        });
    }
}
