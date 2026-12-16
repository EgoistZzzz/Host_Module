using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using MotorHost.Usart;

public static class HostTests
{
    static int passed;
    static readonly List<string> failures = new List<string>();
    static void Check(bool b, string message) { if (!b) throw new Exception(message); }
    static void Equal<T>(T a, T b) { Check(EqualityComparer<T>.Default.Equals(a, b), "Expected " + b + ", got " + a); }
    static void Test(string name, Action action) { try { action(); passed++; Console.WriteLine("PASS " + name); } catch (Exception ex) { failures.Add(name); Console.WriteLine("FAIL " + name + ": " + ex); } }
    [STAThread]
    public static int Main()
    {
        try
        {
            Test("all four sources share time and replay at native sample counts", delegate {
                string folder = Path.Combine(Path.GetTempPath(), "MotorCapture_" + Guid.NewGuid().ToString("N"));
                string path = StagedUsartCapture.NewPath(folder, true);
                using (var group = new CaptureGroup(path, new[] { true,true,true,true }, "", false)) {
                    double t = MotorHost.HostTime.Now;
                    group.AddSerial(new[] { new SignalSample { Seconds = 10, ChannelCount = 1, RawValues = new[] { 23f } } },
                        new MotorHost.ScopeTimeAnchor(false, t, 10));
                    for (int i = 1; i <= 3; i++)
                        for (int j = 0; j < i; j++)
                            group.AddHost(i, new SignalSample { Seconds = t + i + j * .01, Index = (uint)j,
                                RawValues = new[] { (float)i, 2f, 3f, float.NaN, 5f }, ChannelCount = CaptureGroup.Columns[i].Length });
                    group.Finish("");
                    Check(group.Error == null && group.Dropped == 0, "write failure");
                }
                double start = 0;
                for (int i = 0; i <= 3; i++) {
                    string file = CaptureGroup.FileFor(path, i);
                    var rows = new List<SignalSample>(StagedUsartCapture.ReadSnapshot(file, false));
                    Equal(rows.Count, Math.Max(i, 1));
                    if (i == 0) start = rows[0].Seconds;
                    Check(Math.Abs(rows[0].Seconds - start - i) < .000001, "clock offset");
                    Equal(rows[0].Value(0), i == 0 ? 23f : (float)i);
                    StagedUsartCapture.Delete(folder, file);
                }
                Directory.Delete(folder);
            });
            Test("CAN only without USART ignores disabled sources", delegate {
                string folder = Path.Combine(Path.GetTempPath(), "MotorCapture_" + Guid.NewGuid().ToString("N"));
                string path = StagedUsartCapture.NewPath(folder, true);
                using (var receiver = new Receiver()) {
                    receiver.StartRecording(path, new[] { false, false, true, false });
                    var sample = new SignalSample { Seconds = MotorHost.HostTime.Now, ChannelCount = 3, RawValues = new[] { 1f, 2f, 3f } };
                    receiver.RecordHost(2, sample);
                    receiver.RecordHost(3, sample);
                    receiver.StopRecording();
                }
                Equal(Directory.GetFiles(folder, "*.csv").Length, 1);
                StagedUsartCapture.Delete(folder, CaptureGroup.FileFor(path, 2));
                Directory.Delete(folder);
            });
            Test("receiver average rate uses monotonic session duration and freezes after stop", delegate {
                using (var r = new Receiver()) {
                    r.Start("", WireProtocol.DefaultBaudRate, WireProtocol.DefaultSampleRate, true, null); Thread.Sleep(120); r.Stop();
                    var a = r.Stats(); Thread.Sleep(40); var b = r.Stats(); Equal(a.DurationSeconds, b.DurationSeconds); Equal(a.Bytes, b.Bytes);
                    Check(a.DurationSeconds > 0 && a.AverageBytesPerSecond > 0 && a.AverageSamplesPerSecond > 0, "no measured averages"); Equal(a.Baud, 12000000);
                }
            });
            Test("serial frame, parity and overrun flags are counted and reported separately", delegate {
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var observe = typeof(Receiver).GetMethod("RecordSerialError", flags);
                    observe.Invoke(r, new object[] { System.IO.Ports.SerialError.Frame | System.IO.Ports.SerialError.RXParity });
                    observe.Invoke(r, new object[] { System.IO.Ports.SerialError.RXOver | System.IO.Ports.SerialError.Frame });
                    var stats = r.Stats(); Equal(stats.SerialErrors, 2L); Equal(stats.SerialFrameErrors, 2L);
                    Equal(stats.SerialParityErrors, 1L); Equal(stats.SerialOverruns, 1L);
                    stats.Bytes = 4096;
                    Check(stats.Diagnosis.Contains("帧错误 2") && stats.Diagnosis.Contains("波特率"), "serial error cause hidden");
                    Check(stats.Summary().Contains("serial_frame_error_events=2") && stats.Summary().Contains("serial_parity_error_events=1"), "serial error metadata missing");
                }
            });
            Test("uint32 wrap remains continuous", delegate {
                var s = new SampleTimeline(5000); var a = s.Decode(new SampleBlock { FirstIndex = 0xFFFFFFE0 }); var b = s.Decode(new SampleBlock { FirstIndex = 0 }); Equal(s.MissingSamples, 0L); Equal(s.Segment, 1); Check(!b[0].BreakBefore && b[0].Seconds > a[31].Seconds, "wrap timeline");
            });
            Test("forward gap is estimated and plotted as a break", delegate {
                var s = new SampleTimeline(5000); s.Decode(new SampleBlock { FirstIndex = 0 }); var b = s.Decode(new SampleBlock { FirstIndex = 64 }); Equal(s.MissingSamples, 32L); Equal(b[0].Seconds, 64 / 5000.0); Check(b[0].BreakBefore, "missing gap");
            });
            Test("reset and huge jump open segments without giant missing count", delegate {
                var s = new SampleTimeline(5000); var a = s.Decode(new SampleBlock { FirstIndex = 200 }); var b = s.Decode(new SampleBlock { FirstIndex = 0 }); Equal(s.Segment, 2); Equal(s.MissingSamples, 0L); Equal(b[0].SegmentSeconds, 0.0); Check(b[0].Seconds > a[31].Seconds, "reset timeline"); s.Decode(new SampleBlock { FirstIndex = 3000000000 }); Equal(s.Segment, 3);
            });
            Test("new connection establishes fresh sequence and time origin", delegate { var s = new SampleTimeline(5000); var a = s.Decode(new SampleBlock { FirstIndex = 123456 }); Equal(s.MissingSamples, 0L); Equal(a[0].Seconds, 0.0); });
            Test("64 channels share frame storage and never read into the next group", delegate {
                var block = new SampleBlock(2, 64);
                block.Values[63] = 9;
                block.Values[64] = 12;
                var samples = new SampleTimeline(20000).Decode(block);
                Check(object.ReferenceEquals(samples[0].RawValues, samples[1].RawValues), "duplicated frame buffer");
                Check(samples[0].Value(63) == 9 && samples[1].Value(0) == 12, "offset");
                Check(float.IsNaN(samples[0].Value(64)) && float.IsNaN(samples[1].Value(-1)), "channel bounds");
                var csv = new StringWriter();
                CsvData.Write(csv, samples[0], 64);
                Check(csv.ToString().Contains(",JustFloat,,64,1,1,"), "unexpected wire version");
            });
            Test("CSV uses invariant numbers and marks finite values only", delegate {
                var s = new SignalSample { Segment = 2, Index = uint.MaxValue, Seconds = .25, SegmentSeconds = .125, ChannelCount = 3, RawValues = new[] { 1.5f, float.NaN, float.NegativeInfinity } };
                var old = CultureInfo.CurrentCulture; try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); var w = new StringWriter(); CsvData.Header(w); CsvData.Write(w, s); Check(w.ToString().Contains("numeric_finite") && w.ToString().Contains("2,4294967295,0.25000000,0.12500000,JustFloat,,3,1,0,1.5,NaN,-Infinity"), "CSV format"); } finally { CultureInfo.CurrentCulture = old; }
            });
            Test("display reduction retains three channel peaks and leaves gap buckets", delegate {
                var h = new SignalHistory(); var a = new SignalSample[10000]; for (int i = 0; i < a.Length; i++) a[i] = new SignalSample { Seconds = i / 5000.0, Index = (uint)i, ChannelCount = 3, RawValues = new float[3] };
                a[5001].RawValues[0] = 99; a[5002].RawValues[1] = -77; a[5003].RawValues[2] = 55; a[7000].BreakBefore = true; h.Add(a); bool u = false, v = false, w = false, gap = false;
                foreach (var s in h.PlotSnapshot(0, 2, 100)) { u |= s.Value(0) == 99; v |= s.Value(1) == -77; w |= s.Value(2) == 55; gap |= !s.Finite || s.BreakBefore; } Check(u && v && w && gap && h.Count == 10000, "peak/gap reduction");
            });
            Test("long CH1 view keeps peaks and gaps even with interruptions in every pixel", delegate {
                var h = new SignalHistory(60000, 90);
                var samples = new SignalSample[60000];
                for (int i = 0; i < samples.Length; i++) {
                    int offset = i % 600;
                    float y = offset == 50 ? -2 : offset == 540 ? 2 : offset == 300 ? float.NaN : 0;
                    samples[i] = new SignalSample { Seconds = (i + .5) / 1000, Index = (uint)i,
                        ChannelCount = 2, RawValues = new[] { 0f, y }, BreakBefore = offset == 100 || offset == 500 };
                }
                h.Add(samples);
                var reduced = h.PlotSnapshot(0, 60, 100, 1);
                int lows = 0, highs = 0, previous = -1;
                foreach (var sample in reduced) {
                    int index = (int)sample.Index;
                    Check(index > previous, "unordered points");
                    for (int j = previous + 1; j < index; j++)
                        if (samples[j].BreakBefore || float.IsNaN(samples[j].Value(1)))
                            Check(sample.BreakBefore, "bridged gap");
                    if (sample.Value(1) == -2) lows++;
                    if (sample.Value(1) == 2) highs++;
                    previous = index;
                }
                Check(lows == 100 && highs == 100 && reduced.Length <= 1000, "missing peaks or unbounded reduction");
                Check(!h.Snapshot()[499].BreakBefore, "history mutated");
            });
            Test("full-rate cache retention and immutable frozen snapshot", delegate {
                var h = new SignalHistory(); var a = new SignalSample[SignalHistory.Capacity + 100]; for (int i = 0; i < a.Length; i++) a[i].Seconds = i / 5000.0; h.Add(a); Check(h.Count <= SignalHistory.Capacity && h.Evicted >= 100, "cache unbounded"); var frozen = new SignalHistory(h.Snapshot()); h.Clear(); Check(frozen.Count > 0 && h.Count == 0, "frozen changed");
            });
            Test("raw preview retains latest 512 bytes independently of protocol", delegate {
                var bytes = new byte[600]; for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)i; var preview = new RawBytePreview(); preview.Add(bytes, bytes.Length); string text = preview.Text(); Check(text.StartsWith("0000  58 59 5A 5B"), "raw ring order"); Equal(text.Split(new string[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Length, 32);
            });
            Test("bounded recording queue explicitly accounts for overflow", delegate {
                string bin = Path.Combine(Path.GetTempPath(), "USART_V3Queue_" + Guid.NewGuid().ToString("N") + ".bin");
                try { using (var r = new RawRecorder(bin, "test=true", 1)) { var bytes = new byte[16 * 1024 * 1024]; r.Add(bytes, bytes.Length); r.Finish(""); Equal(r.Written + r.Dropped, (long)bytes.Length); Check(r.Dropped > 0, "overflow not exercised"); } }
                finally { if (File.Exists(bin)) File.Delete(bin); if (File.Exists(bin + ".meta.txt")) File.Delete(bin + ".meta.txt"); }
            });
            Test("display viewport preserves separate X/Y scale controls", delegate { var v = new MotorHost.PlotViewport(.0002, SignalHistory.MaximumRetentionSeconds); double x = v.X.Span, y = v.Y.Span; v.Zoom(MotorHost.PlotZoomRegion.XAxis, 120, .5, .5); Check(v.X.Span < x && v.Y.Span == y, "X isolation"); x = v.X.Span; v.Zoom(MotorHost.PlotZoomRegion.YAxis, 120, .5, .5); Equal(v.X.Span, x); Check(v.Y.Span < y, "Y isolation"); });
            DynamicChannelTests.Run(Test);
            TimerTimeTests.Run(Test);
            LoggingTests.RunUsart(Test);
            ScopePlotTests.Run(Test);
            passed += DslogicTests.Run();
            if (failures.Count > 0) { Console.Error.WriteLine("FAILED: " + failures.Count + " tests"); return 1; }
            Console.WriteLine("PASS: " + passed + " offline USART tests (JustFloat and DSLogic UART/DSL)."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }
}
