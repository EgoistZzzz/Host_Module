using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using PhaseCurrentHost;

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
                var s = new SequenceTracker(5000); var a = s.Decode(new CurrentBlock { FirstIndex = 0xFFFFFFE0 }); var b = s.Decode(new CurrentBlock { FirstIndex = 0 }); Equal(s.MissingSamples, 0L); Equal(s.Segment, 1); Check(!b[0].BreakBefore && b[0].Seconds > a[31].Seconds, "wrap timeline");
            });
            Test("forward gap is estimated and plotted as a break", delegate {
                var s = new SequenceTracker(5000); s.Decode(new CurrentBlock { FirstIndex = 0 }); var b = s.Decode(new CurrentBlock { FirstIndex = 64 }); Equal(s.MissingSamples, 32L); Equal(b[0].Seconds, 64 / 5000.0); Check(b[0].BreakBefore, "missing gap");
            });
            Test("reset and huge jump open segments without giant missing count", delegate {
                var s = new SequenceTracker(5000); var a = s.Decode(new CurrentBlock { FirstIndex = 200 }); var b = s.Decode(new CurrentBlock { FirstIndex = 0 }); Equal(s.Segment, 2); Equal(s.MissingSamples, 0L); Equal(b[0].SegmentSeconds, 0.0); Check(b[0].Seconds > a[31].Seconds, "reset timeline"); s.Decode(new CurrentBlock { FirstIndex = 3000000000 }); Equal(s.Segment, 3);
            });
            Test("new connection establishes fresh sequence and time origin", delegate { var s = new SequenceTracker(5000); var a = s.Decode(new CurrentBlock { FirstIndex = 123456 }); Equal(s.MissingSamples, 0L); Equal(a[0].Seconds, 0.0); });
            Test("CSV uses invariant numbers and marks finite values only", delegate {
                var s = new CurrentSample { Segment = 2, Index = uint.MaxValue, Seconds = .25, SegmentSeconds = .125, U = 1.5f, V = float.NaN, W = float.NegativeInfinity };
                var old = CultureInfo.CurrentCulture; try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); var w = new StringWriter(); CsvData.Header(w); CsvData.Write(w, s); Check(w.ToString().Contains("numeric_finite") && w.ToString().Contains("2,4294967295,0.25000000,0.12500000,JustFloat,0,3,1,0,1.5,NaN,-Infinity"), "CSV format"); } finally { CultureInfo.CurrentCulture = old; }
            });
            Test("display reduction retains U/V/W peaks and leaves gap buckets", delegate {
                var h = new CurrentHistory(); var a = new CurrentSample[10000]; for (int i = 0; i < a.Length; i++) a[i] = new CurrentSample { Seconds = i / 5000.0, Index = (uint)i };
                a[5001].U = 99; a[5002].V = -77; a[5003].W = 55; a[7000].BreakBefore = true; h.Add(a); bool u = false, v = false, w = false, gap = false;
                foreach (var s in h.PlotSnapshot(0, 2, 100)) { u |= s.U == 99; v |= s.V == -77; w |= s.W == 55; gap |= !s.Finite || s.BreakBefore; } Check(u && v && w && gap && h.Count == 10000, "peak/gap reduction");
            });
            Test("full-rate cache retention and immutable frozen snapshot", delegate {
                var h = new CurrentHistory(); var a = new CurrentSample[CurrentHistory.Capacity + 100]; for (int i = 0; i < a.Length; i++) a[i].Seconds = i / 5000.0; h.Add(a); Check(h.Count <= CurrentHistory.Capacity && h.Evicted >= 100, "cache unbounded"); var frozen = new CurrentHistory(h.Snapshot()); h.Clear(); Check(frozen.Count > 0 && h.Count == 0, "frozen changed");
            });
            Test("raw preview retains latest 512 bytes independently of protocol", delegate {
                var bytes = new byte[600]; for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)i; var preview = new RawBytePreview(); preview.Add(bytes, bytes.Length); string text = preview.Text(); Check(text.StartsWith("0000  58 59 5A 5B"), "raw ring order"); Equal(text.Split(new string[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Length, 32);
            });
            Test("bounded recording queue explicitly accounts for overflow", delegate {
                string bin = Path.Combine(Path.GetTempPath(), "USART_V3Queue_" + Guid.NewGuid().ToString("N") + ".bin");
                try { using (var r = new RawRecorder(bin, "test=true", 1)) { var bytes = new byte[16 * 1024 * 1024]; r.Add(bytes, bytes.Length); r.Finish(""); Equal(r.Written + r.Dropped, (long)bytes.Length); Check(r.Dropped > 0, "overflow not exercised"); } }
                finally { if (File.Exists(bin)) File.Delete(bin); if (File.Exists(bin + ".meta.txt")) File.Delete(bin + ".meta.txt"); }
            });
            Test("display viewport preserves separate X/Y scale controls", delegate { var v = new PlotViewport(); double x = v.X.Span, y = v.Y.Span; v.Zoom(PlotZoomRegion.XAxis, 120, .5, .5); Check(v.X.Span < x && v.Y.Span == y, "X isolation"); x = v.X.Span; v.Zoom(PlotZoomRegion.YAxis, 120, .5, .5); Equal(v.X.Span, x); Check(v.Y.Span < y, "Y isolation"); });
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
