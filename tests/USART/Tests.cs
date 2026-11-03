using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using PhaseCurrentHost;

public static class HostTests
{
    static int passed;
    static readonly List<string> failures = new List<string>();
    const int PacketSamples = WireProtocol.SamplesPerBlock;
    static void Check(bool b, string message) { if (!b) throw new Exception(message); }
    static void Equal<T>(T a, T b) { Check(EqualityComparer<T>.Default.Equals(a, b), "Expected " + b + ", got " + a); }
    static void Test(string name, Action action) { try { action(); passed++; Console.WriteLine("PASS " + name); } catch (Exception ex) { failures.Add(name); Console.WriteLine("FAIL " + name + ": " + ex); } }
    static byte[] Frame(uint first) { return WireProtocol.EncodeLegacy(first, delegate(int i, int c) { return c == 0 ? i : c == 1 ? -i - 1 : 1; }); }
    static byte[] Join(params byte[][] parts) { var bytes = new List<byte>(); foreach (var p in parts) bytes.AddRange(p); return bytes.ToArray(); }
    static List<CurrentBlock> Parse(byte[] bytes, int chunk, out StreamParser parser)
    {
        var p = new StreamParser(); var blocks = new List<CurrentBlock>();
        for (int i = 0; i < bytes.Length; i += chunk) { p.Feed(bytes, i, Math.Min(chunk, bytes.Length - i), blocks.Add); Check(p.BufferedBytes <= WireProtocol.MaxFrameBytes, "unbounded parser"); }
        p.Flush(blocks.Add, true); parser = p; return blocks;
    }

    static void VerifyCompactVectors(string prefix, int samples, long expectedInvalid)
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        var raw = File.ReadAllBytes(Path.Combine(root, prefix + "-input.raw"));
        var golden = File.ReadAllBytes(Path.Combine(root, prefix + "-vectors.bin"));
        var expected = new List<byte>(); int rawBlockBytes = samples * 8;
        for (int k = 0; k < raw.Length / rawBlockBytes; k++) {
            int offset = k * rawBlockBytes;
            expected.AddRange(WireProtocol.Encode((uint)(k * samples), delegate(int i, int c) { return BitConverter.ToSingle(raw, offset + i * 8 + (c - 1) * 4); }, samples));
        }
        Equal(BitConverter.ToString(expected.ToArray()), BitConverter.ToString(golden));
        StreamParser parser; var blocks = Parse(golden, 17, out parser); Equal(blocks.Count, raw.Length / rawBlockBytes); Equal(parser.ValidBytes, (long)golden.Length);
        for (int k = 0; k < blocks.Count; k++) for (int i = 0; i < samples; i++) {
            int v = WireProtocol.Quantize(BitConverter.ToSingle(raw, k * rawBlockBytes + i * 8));
            int w = WireProtocol.Quantize(BitConverter.ToSingle(raw, k * rawBlockBytes + i * 8 + 4));
            float gotV = blocks[k].Values[i * 3 + 1], gotW = blocks[k].Values[i * 3 + 2], gotU = blocks[k].Values[i * 3];
            if (v == -32768) Check(float.IsNaN(gotV) && float.IsNaN(gotU), "invalid V hidden"); else Equal(gotV, v / 100f);
            if (w == -32768) Check(float.IsNaN(gotW) && float.IsNaN(gotU), "invalid W hidden"); else Equal(gotW, w / 100f);
            if (v != -32768 && w != -32768) Equal(gotU, (-v - w) / 100f);
        }
        Equal(parser.CrcErrors, 0L); Equal(parser.InvalidPayloads, 0L); Equal(parser.NonfiniteSamples, expectedInvalid);
    }
    [STAThread]
    public static int Main()
    {
        try
        {
            Test("firmware defaults: 12 Mbaud and 20k control cycles; legacy v4 budget remains measurable", delegate {
                Equal(WireProtocol.DefaultBaudRate, 12000000); Equal(WireProtocol.DefaultSampleRate, 20000.0);
                var s = new ReceiverStats { Baud = 700000, Rate = 20000, Bytes = 530000, ValidBytes = 530000, Samples = 256000, Blocks = 1000, DurationSeconds = 12.8 };
                Equal(s.ExpectedBytesPerSecond, 41406.25); Equal(s.AverageBytesPerSecond, 41406.25); Equal(s.AverageSamplesPerSecond, 20000.0);
                Check(Math.Abs(s.LineUsagePercent - (414062.5 / 700000 * 100)) < 1e-9, "wire budget");
            });
            Test("verification report separates no frames, sequence loss and numeric checks and reports CRC errors", delegate {
                var s = new ReceiverStats { Baud = 700000, Rate = 20000, Bytes = 530, ValidBytes = 530, Samples = 256, Blocks = 1, DurationSeconds = .01, LastValidAge = 0 };
                Check(s.ValidationStatus.Contains("当前 CRC 通过且序号连续"), "healthy structural status"); s.Missing = 32; Check(s.ValidationStatus.Contains("序号缺口"), "gap hidden");
                string text = s.VerificationReport(); Check(text.Contains("selected_baud=700000") && text.Contains("expected_bytes_per_second=41406.3") && text.Contains("payload_checksum=CRC32/ISO-HDLC") && text.Contains("crc_errors=0"), "incorrect report settings");
                s.Blocks = 0; Check(s.ValidationStatus.Contains("核对 COM / 波特率 / 固件模式"), "missing mismatch guidance");
            });
            Test("receiver average rate uses monotonic session duration and freezes after stop", delegate {
                using (var r = new Receiver()) {
                    r.Start("", WireProtocol.DefaultBaudRate, WireProtocol.DefaultSampleRate, true, null); Thread.Sleep(120); r.Stop();
                    var a = r.Stats(); Thread.Sleep(40); var b = r.Stats(); Equal(a.DurationSeconds, b.DurationSeconds); Equal(a.Bytes, b.Bytes);
                    Check(a.DurationSeconds > 0 && a.AverageBytesPerSecond > 0 && a.AverageSamplesPerSecond > 0, "no measured averages"); Equal(a.Baud, 12000000);
                }
            });
            Test("live receiver accepts v3 float32 at 3 Mbps and retains the 20k time base", delegate {
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(Receiver).GetField("selectedBaud", flags).SetValue(r, 3000000);
                    byte[] bytes = Join(Frame(0), Frame(32));
                    typeof(Receiver).GetMethod("Feed", flags).Invoke(r, new object[] { bytes, bytes.Length });
                    var stats = r.Stats(); Equal(stats.ProtocolVersion, 3); Equal(stats.Samples, 64L); Equal(stats.Cached, 64);
                    Equal(stats.CrcErrors, 0L); Equal(stats.Error, null); Equal(stats.ExpectedBytesPerSecond, 250000.0);
                    var values = r.CacheSnapshot(); Check(Math.Abs(values[1].Seconds - values[0].Seconds - .00005) < 1e-12, "v3 live time base");
                }
            });
            Test("live v3 stream rejects inadequate baud instead of silently losing samples", delegate {
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(Receiver).GetField("selectedBaud", flags).SetValue(r, 700000);
                    bool rejected = false; byte[] bytes = Frame(0);
                    try { typeof(Receiver).GetMethod("Feed", flags).Invoke(r, new object[] { bytes, bytes.Length }); }
                    catch (System.Reflection.TargetInvocationException e) {
                        rejected = e.InnerException is InvalidDataException && e.InnerException.Message.Contains("12000000");
                    }
                    Check(rejected, "v3 accepted at the legacy 700000 baud"); Equal(r.Stats().Cached, 0);
                }
            });
            Test("real COM6 capture reaches live curve history without a v4-only exception", delegate {
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(Receiver).GetField("selectedBaud", flags).SetValue(r, 3000000);
                    byte[] bytes = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "live-v3-3m.bin"));
                    typeof(Receiver).GetMethod("Feed", flags).Invoke(r, new object[] { bytes, bytes.Length });
                    var stats = r.Stats(); Equal(stats.ProtocolVersion, 3); Equal(stats.Blocks, 2L); Equal(stats.Cached, 64);
                    Equal(stats.CrcErrors, 0L); Equal(stats.Error, null);
                }
            });
            Test("10 Mbps live v3 keeps full values, CRC and a 25 percent line budget", delegate {
                WireProtocol.ValidateLink(10000000, 20000);
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(Receiver).GetField("selectedBaud", flags).SetValue(r, 10000000);
                    byte[] bytes = Join(Frame(0), Frame(32));
                    typeof(Receiver).GetMethod("Feed", flags).Invoke(r, new object[] { bytes, bytes.Length });
                    var stats = r.Stats(); Equal(stats.Samples, 64L); Equal(stats.Cached, 64); Equal(stats.CrcErrors, 0L);
                    Equal(stats.LineUsagePercent, 25.0); Equal(stats.Error, null);
                }
            });
            Test("high baud choices accept 10, 12, 15 Mbps and reject above the UI limit", delegate {
                foreach (int baud in new int[] { 10000000, 12000000, 15000000 }) WireProtocol.ValidateLink(baud, 20000);
                bool rejected = false; try { WireProtocol.ValidateLink(15000001, 20000); } catch (ArgumentException) { rejected = true; }
                Check(rejected, "above-limit baud accepted");
                using (var form = new UsartView()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var choices = (System.Windows.Forms.ComboBox)typeof(UsartView).GetField("baud", flags).GetValue(form);
                    Check(choices.Items.Contains("10000000") && choices.Items.Contains("12000000") && choices.Items.Contains("15000000"), "high baud missing from UI");
                }
            });
            Test("real mismatched 10 Mbps capture shows no-header diagnosis and never invents samples", delegate {
                using (var r = new Receiver()) {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(Receiver).GetField("selectedBaud", flags).SetValue(r, 10000000);
                    byte[] bytes = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "baud-mismatch-10m.bin"));
                    var feed = typeof(Receiver).GetMethod("Feed", flags);
                    feed.Invoke(r, new object[] { bytes, bytes.Length });
                    var stats = r.Stats(); Equal(stats.Blocks, 0L); Equal(stats.Cached, 0); Equal(stats.CrcErrors, 0L);
                    Check(stats.Diagnosis.Contains("未找到 PCUR") && stats.Diagnosis.Contains("波特率"), "mismatch not explained");
                    bytes = Join(Frame(0), Frame(32)); feed.Invoke(r, new object[] { bytes, bytes.Length });
                    Equal(r.Stats().Cached, 64); Equal(r.Stats().CrcErrors, 0L);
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
            Test("v3 handoff golden: 400 bytes, header16, version3, SHA256 and 96 floats", delegate {
                byte[] b = Frame(0); Equal(b.Length, 400); Equal(b[10], (byte)3); Equal(BitConverter.ToString(b, 0, 16), "50-43-55-52-00-00-00-00-20-00-03-03-8E-87-10-DB"); Equal(WireProtocol.ReadU32(b, 12), 0xDB10878EU);
                using (var sha = SHA256.Create()) Equal(BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant(), "ec1ef24513cd8ab5697198db6e768a0895e2d2ff0b61034295c1d0b985ffb034");
                StreamParser p; var a = Parse(b, 396, out p); Equal(a.Count, 1);
                for (int i = 0; i < 32; i++) { Equal(a[0].Values[i * 3], (float)i); Equal(a[0].Values[i * 3 + 1], (float)(-i - 1)); Equal(a[0].Values[i * 3 + 2], 1f); }
            });
            Test("all 401 two-part splits and final block flush", delegate {
                var b = Frame(0);
                for (int split = 0; split <= b.Length; split++) { int n = 0; var p = new StreamParser(); Action<CurrentBlock> accept = delegate { n++; }; p.Feed(b, 0, split, accept); p.Feed(b, split, b.Length - split, accept); p.Flush(accept); Equal(n, 1); }
            });
            Test("one-byte, arbitrary and multi-block reads produce identical output", delegate {
                var data = Join(Frame(0), Frame(32), Frame(64));
                foreach (int chunk in new int[] { 1, 17, 240, 394, 396, 400, 4096, 16384 }) { StreamParser p; var a = Parse(data, chunk, out p); Equal(a.Count, 3); Equal(a[2].FirstIndex, 64U); Equal(p.BufferedBytes, 0); }
            });
            Test("CRC-valid block emits immediately without next header or idle timeout", delegate {
                var p = new StreamParser(); int n = 0; var b = Frame(0); Action<CurrentBlock> accept = delegate { n++; }; p.Feed(b, 0, b.Length, accept); Equal(n, 1); p.Flush(accept); Equal(n, 1); Equal(p.BufferedBytes, 0);
            });
            Test("partial final frame is preserved, never emitted early", delegate {
                var p = new StreamParser(); int n = 0; var b = Frame(0); Action<CurrentBlock> accept = delegate { n++; }; p.Feed(b, 0, 399, accept); p.Flush(accept); Equal(n, 0); p.Feed(b, 399, 1, accept); p.Flush(accept); Equal(n, 1);
            });
            Test("million noise bytes and partial magic recover with bounded buffer", delegate {
                StreamParser p; var noise = new byte[1000000]; Equal(Parse(Join(noise, new byte[] { 80, 67, 80 }, Frame(0)), 16384, out p).Count, 1); Check(p.NoiseBytes >= noise.Length, "noise count");
            });
            Test("attach mid-frame and retain trailing partial header", delegate {
                var half = new byte[200]; Buffer.BlockCopy(Frame(0), 200, half, 0, 200); StreamParser p; var a = Parse(Join(half, Frame(32), new byte[] { 80, 67 }), 17, out p); Equal(a.Count, 1); Equal(a[0].FirstIndex, 32U); Equal(p.BufferedBytes, 2);
            });
            Test("old v1 recording is rejected, not parsed at wrong payload offset", delegate {
                var old = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "truncated-serial-COM10.bin")); StreamParser p; var a = Parse(Join(old, Frame(32)), 19, out p); Equal(a.Count, 1); Equal(a[0].FirstIndex, 32U); Check(p.UnknownVersions > 0, "v1 not reported");
            });
            Test("invalid fixed fields and unknown versions resynchronize", delegate {
                foreach (int offset in new int[] { 8, 9, 10, 11 }) { var b = Frame(0); b[offset] ^= 8; StreamParser p; Equal(Parse(Join(b, Frame(32)), 11, out p).Count, 1); Check((p.InvalidHeaders > 0 || p.CrcErrors > 0 || p.TruncatedCandidates > 0) && p.LastFailure.Length > 0, "missing header diagnostic"); }
            });
            Test("payload magic and even fake full header do not override correct block boundary", delegate {
                var b = Frame(0); var next = Frame(32); Buffer.BlockCopy(next, 0, b, 48, 16); WireProtocol.PutU32(b, 12, WireProtocol.FrameCrc(b)); StreamParser p; var a = Parse(Join(b, next), 1, out p); Equal(a.Count, 2); Equal(a[0].FirstIndex, 0U); Equal(p.CrcErrors, 0L);
            });
            Test("CRC-32/ISO-HDLC standard vector and skipped CRC field", delegate {
                var bytes = Encoding.ASCII.GetBytes("123456789"); Equal(WireProtocol.UpdateCrc(0xFFFFFFFFU, bytes, 0, bytes.Length) ^ 0xFFFFFFFFU, 0xCBF43926U);
                var frame = Frame(0); uint crc = WireProtocol.FrameCrc(frame); frame[12] ^= 7; Equal(WireProtocol.FrameCrc(frame), crc);
            });
            Test("every single-byte change in header, CRC or payload is rejected and recovery is exact", delegate {
                for (int offset = 0; offset < 400; offset++) {
                    var frame = Frame(0); frame[offset] ^= 1; StreamParser p; var blocks = Parse(Join(frame, Frame(32)), 17, out p);
                    Equal(blocks.Count, 1); Equal(blocks[0].FirstIndex, 32U);
                    if (offset >= 12 || offset >= 4 && offset <= 7) Equal(p.CrcErrors, 1L);
                }
            });
            Test("NaN/Inf remain data anomalies, not rejected frames", delegate {
                var b = WireProtocol.EncodeLegacy(0, delegate(int i, int c) { return i == 0 ? float.NaN : i == 1 ? float.PositiveInfinity : 0; }); StreamParser p; Equal(Parse(b, 13, out p).Count, 1); Equal(p.NonfiniteSamples, 2L);
            });
            Test("two deleted payload bytes: CRC failure counted and following intact blocks retained", delegate {
                var b = new List<byte>(Frame(0)); b.RemoveRange(241, 2); b.AddRange(Frame(32)); b.AddRange(Frame(64));
                foreach (int chunk in new int[] { 1, 240, 394, 396, 4096 }) { StreamParser p; var a = Parse(b.ToArray(), chunk, out p); Equal(a.Count, 2); Equal(a[0].FirstIndex, 32U); Equal(a[1].FirstIndex, 64U); Equal(p.CrcErrors, 1L); }
            });
            Test("inserted byte eventually recovers later headers without buffer growth", delegate {
                var b = new List<byte>(Frame(0)); b.Insert(99, 87); b.AddRange(Frame(32)); b.AddRange(Frame(64)); StreamParser p; var a = Parse(b.ToArray(), 7, out p); Equal(a[a.Count - 1].FirstIndex, 64U); Check(a.Exists(delegate(CurrentBlock block) { return block.FirstIndex == 32; }), "lost intact following frame");
            });
            Test("old v2 recording is rejected and never shifted into the v3 payload", delegate {
                byte[] fixture = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "v2-real-gap.bin"));
                foreach (int chunk in new int[] { 1, 17, 240, 400, 16384 }) {
                    StreamParser p; var blocks = Parse(Join(fixture, Frame(96)), chunk, out p); Equal(blocks.Count, 1); Equal(blocks[0].FirstIndex, 96U); Check(p.UnknownVersions > 0, "old v2 not reported");
                }
            });
            Test("CRC-rejected middle block creates a 5 kHz time gap, without interpolation", delegate {
                var bad = Frame(32); bad[241] ^= 1; StreamParser p; var blocks = Parse(Join(Frame(0), bad, Frame(64)), 11, out p);
                Equal(blocks.Count, 2); Equal(p.CrcErrors, 1L); var tracker = new SequenceTracker(5000); var first = tracker.Decode(blocks[0]); var next = tracker.Decode(blocks[1]);
                Equal(tracker.MissingSamples, 32L); Equal(next[0].Seconds, .0128); Check(next[0].BreakBefore && next[0].Seconds - first[31].Seconds > .0064, "loss hidden");
                Check(new ReceiverStats { Bytes = 1200, Blocks = 2, CrcErrors = 1 }.Diagnosis.Contains("已丢弃 1 个 CRC 错误候选块"), "CRC error omitted from status");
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
                var old = CultureInfo.CurrentCulture; try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE"); var w = new StringWriter(); CsvData.Header(w); CsvData.Write(w, s); Check(w.ToString().Contains("numeric_finite") && w.ToString().Contains("2,4294967295,0.25000000,0.12500000,PCUR,0,3,1,0,1.5,NaN,-Infinity"), "CSV format"); } finally { CultureInfo.CurrentCulture = old; }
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
            Test("raw recording and full BIN to CSV include final 400-byte block", delegate {
                string root = Path.Combine(Path.GetTempPath(), "USART_V3_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
                try {
                    string bin = Path.Combine(root, "test.bin"), csv = Path.Combine(root, "test.csv"); var bytes = Join(new byte[] { 0, 1 }, Frame(0), Frame(64));
                    using (var r = new RawRecorder(bin, "protocol=PCUR v3 CRC32/ISO-HDLC")) { r.Add(bytes, bytes.Length); r.Finish(""); Equal(r.Written, (long)bytes.Length); Equal(r.Dropped, 0L); }
                    var p = CsvData.ConvertBin(bin, csv, 5000); Equal(p.Blocks, 2L); Equal(File.ReadAllLines(csv).Length, 65); Check(File.ReadAllLines(csv)[33].Contains(",0.01280000,0.01280000,"), "CSV did not use 5k time"); bool rejected = false; try { CsvData.ConvertBin(bin, csv, 5000); } catch (IOException) { rejected = true; } Check(rejected, "overwrote existing evidence");
                } finally { foreach (string path in Directory.GetFiles(root)) File.Delete(path); Directory.Delete(root); }
            });
            Test("diagnostic log declares v4/legacy v3 CRC32 and caps raw capture at one MiB", delegate {
                string root = Path.Combine(Path.GetTempPath(), "USART_V3Log_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
                try {
                    string log, raw; var s = new ReceiverStats { State = "test", Bytes = 398, CrcErrors = 1, ProtocolFailure = "CRC test", HeaderHex = "50 43 55 52" };
                    using (var d = new ReceiveDiagnostics(root, "TEST NOT HARDWARE", 5000)) { log = d.PathName; raw = d.RawPath; var bytes = new byte[1100000]; d.Capture(bytes, bytes.Length); d.Observe(s, 0, "RAW test"); d.Finish(s); Check(d.Error == null, "log failure"); }
                    Equal(new FileInfo(raw).Length, (long)ReceiveDiagnostics.CaptureLimit); string text = File.ReadAllText(log); Check(text.Contains(WireProtocol.Description) && text.Contains("CRC test") && text.Contains("crc_errors=1"), "incorrect protocol log");
                } finally { foreach (string path in Directory.GetFiles(root)) File.Delete(path); Directory.Delete(root); }
            });
            Test("bounded recording queue explicitly accounts for overflow", delegate {
                string bin = Path.Combine(Path.GetTempPath(), "USART_V3Queue_" + Guid.NewGuid().ToString("N") + ".bin");
                try { using (var r = new RawRecorder(bin, "test=true", 1)) { var bytes = new byte[16 * 1024 * 1024]; r.Add(bytes, bytes.Length); r.Finish(""); Equal(r.Written + r.Dropped, (long)bytes.Length); Check(r.Dropped > 0, "overflow not exercised"); } }
                finally { if (File.Exists(bin)) File.Delete(bin); if (File.Exists(bin + ".meta.txt")) File.Delete(bin + ".meta.txt"); }
            });
            Test("60-second equivalent v3 byte stream parses above nominal throughput", delegate {
                var parser = new StreamParser(); var frame = Frame(0); long samples = 0; var sw = Stopwatch.StartNew(); Action<CurrentBlock> accept = delegate { samples += 32; };
                for (uint index = 0; index < 300000; index += 32) { WireProtocol.PutU32(frame, 4, index); WireProtocol.PutU32(frame, 12, WireProtocol.FrameCrc(frame)); parser.Feed(frame, 0, frame.Length, accept); } parser.Flush(accept); Equal(samples, 300000L); Equal(parser.BufferedBytes, 0); Check(sw.Elapsed.TotalSeconds < 60, "parser too slow"); Console.WriteLine("  virtual 60s parsed in " + sw.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + "s");
            });
            Test("display viewport preserves separate X/Y scale controls", delegate { var v = new PlotViewport(); double x = v.X.Span, y = v.Y.Span; v.Zoom(PlotZoomRegion.XAxis, 120, .5, .5); Check(v.X.Span < x && v.Y.Span == y, "X isolation"); x = v.X.Span; v.Zoom(PlotZoomRegion.YAxis, 120, .5, .5); Equal(v.X.Span, x); Check(v.Y.Span < y, "Y isolation"); });

            Test("v4 exact integer centiampere range and rounding boundaries", delegate {
                for (int q = -10000; q <= 10000; q++) Equal(WireProtocol.Quantize(q / 100f), q);
                Equal(WireProtocol.Quantize(.005f), 1); Equal(WireProtocol.Quantize(-.005f), -1);
                Equal(WireProtocol.Quantize(100.001f), -32768); Equal(WireProtocol.Quantize(float.NaN), -32768);
                Equal(WireProtocol.Quantize(float.PositiveInfinity), -32768); Equal(WireProtocol.Quantize(float.NegativeInfinity), -32768);
            });
            Test("legacy v4/64 native C golden remains readable and byte-identical", delegate { VerifyCompactVectors("c-v4", WireProtocol.LegacyCompactSamplesPerBlock, 44); });
            Test("actual debug.c 256-group C encoder is byte-identical to C#", delegate { VerifyCompactVectors("c-v4-256", PacketSamples, 172); });
            Test("v4 first absolute, signed delta edges, escape and worst-size bounds", delegate {
                var min = WireProtocol.Encode(0, delegate { return 0; }); Equal(min.Length, 530); Equal(min[8], (byte)0); Equal(min[9], (byte)1);
                var max = WireProtocol.Encode(PacketSamples, delegate(int i, int c) { return (i % 2 == 0 ? 100f : -100f) * (c == 1 ? 1 : -1); }); Equal(max.Length, 1550);
                StreamParser p; var blocks = Parse(Join(min, max), 1, out p); Equal(blocks.Count, 2); Equal(p.Samples, 2L * PacketSamples); Equal(blocks[1].SampleCount, PacketSamples); Equal(p.LastVersion, 4);
            });
            Test("v4 every two-part split of minimum and maximum frames", delegate {
                foreach (var frame in new byte[][] { WireProtocol.Encode(0, delegate { return 0; }), WireProtocol.Encode(0, delegate(int i, int c) { return i % 2 == 0 ? 100 : -100; }) })
                    for (int split = 0; split <= frame.Length; split++) { int n = 0; var p = new StreamParser(); Action<CurrentBlock> accept = delegate { n++; }; p.Feed(frame, 0, split, accept); p.Feed(frame, split, frame.Length - split, accept); p.Flush(accept); Equal(n, 1); Equal(p.BufferedBytes, 0); }
            });
            Test("v4 quantization adds at most 0.005A per measured phase and 0.01A for U", delegate {
                var rng = new Random(44);
                for (int k = 0; k < 100; k++) {
                    var a = new float[PacketSamples, 2]; for (int i = 0; i < PacketSamples; i++) for (int c = 0; c < 2; c++) a[i,c] = (float)(rng.NextDouble() * 200 - 100);
                    StreamParser p; var block = Parse(WireProtocol.Encode(0, delegate(int i, int c) { return a[i,c - 1]; }), 1, out p)[0];
                    for (int i = 0; i < PacketSamples; i++) { Check(Math.Abs(block.Values[i*3+1] - a[i,0]) <= .00502 && Math.Abs(block.Values[i*3+2] - a[i,1]) <= .00502, "V/W quantization error"); Check(Math.Abs(block.Values[i*3] + a[i,0] + a[i,1]) <= .01004, "U quantization error"); }
                }
            });
            Test("v4 corrupted bytes never create accepted samples and intact successors survive", delegate {
                foreach (var source in new byte[][] { WireProtocol.Encode(0, delegate { return 0; }), WireProtocol.Encode(0, delegate(int i, int c) { return i % 2 == 0 ? 100 : -100; }) })
                    for (int offset = 0; offset < source.Length; offset++) {
                        var frame = (byte[])source.Clone(); frame[offset] ^= 1; StreamParser p;
                        var blocks = Parse(Join(frame, WireProtocol.Encode(PacketSamples, delegate { return 0; }), WireProtocol.Encode(2 * PacketSamples, delegate { return 0; })), 7, out p);
                        Equal(blocks.Count, 2); Equal(blocks[0].FirstIndex, (uint)PacketSamples); Equal(blocks[1].FirstIndex, (uint)(2 * PacketSamples));
                    }
            });
            Test("v4 two deleted bytes at every position and inserted bytes resynchronize", delegate {
                var source = WireProtocol.Encode(0, delegate(int i, int c) { return i % 2 == 0 ? 100 : -100; });
                for (int offset = 0; offset < source.Length - 1; offset++) {
                    var frame = new List<byte>(source); frame.RemoveRange(offset, 2); StreamParser p;
                    var blocks = Parse(Join(frame.ToArray(), WireProtocol.Encode(PacketSamples, delegate { return 0; }), WireProtocol.Encode(2 * PacketSamples, delegate { return 0; })), 11, out p);
                    Equal(blocks.Count, 2); Equal(blocks[0].FirstIndex, (uint)PacketSamples);
                }
                for (int offset = 16; offset < source.Length; offset++) {
                    var frame = new List<byte>(source); frame.Insert(offset, 128); StreamParser p;
                    var blocks = Parse(Join(frame.ToArray(), WireProtocol.Encode(PacketSamples, delegate { return 0; }), WireProtocol.Encode(2 * PacketSamples, delegate { return 0; })), 17, out p);
                    Equal(blocks.Count, 2); Equal(blocks[1].FirstIndex, (uint)(2 * PacketSamples));
                }
            });
            Test("v4 CRC-valid illegal absolute value and delta after invalid are rejected", delegate {
                foreach (int bad in new int[] { 10001, -32768 }) {
                    var frame = WireProtocol.Encode(0, delegate { return 0; }); frame[16] = (byte)bad; frame[17] = (byte)(bad >> 8); WireProtocol.PutU32(frame, 12, WireProtocol.FrameCrc(frame));
                    StreamParser p; var blocks = Parse(Join(frame, WireProtocol.Encode(PacketSamples, delegate { return 0; })), 1, out p); Equal(blocks.Count, 1); Check(p.InvalidPayloads > 0, "invalid encoding not reported");
                }
            });
            Test("v4 uint32 wrap, missing samples and 50us time interval", delegate {
                StreamParser p; var blocks = Parse(Join(WireProtocol.Encode(unchecked(0U - PacketSamples), delegate { return 0; }), WireProtocol.Encode(0, delegate { return 0; }), WireProtocol.Encode(2 * PacketSamples, delegate { return 0; })), 1, out p);
                var seq = new SequenceTracker(20000); var a = seq.Decode(blocks[0]); var b = seq.Decode(blocks[1]); var c = seq.Decode(blocks[2]);
                Check(!b[0].BreakBefore && c[0].BreakBefore, "wrap/gap handling"); Equal(seq.MissingSamples, (long)PacketSamples); Check(Math.Abs(a[1].Seconds - .00005) < 1e-12 && Math.Abs(c[0].Seconds - 3 * PacketSamples / 20000.0) < 1e-12, "wrong nominal timing");
            });
            Test("impossible line settings are rejected before any serial port is opened", delegate {
                foreach (int baud in new int[] { 115200, 230400, 400000 }) { bool bad = false; using (var r = new Receiver()) { try { r.Start("NOT_A_PORT", baud, 20000, false, null); } catch (ArgumentException) { bad = true; } Check(!r.Stats().Running && bad, "impossible baud accepted"); } }
                WireProtocol.ValidateLink(700000, 20000); bool mismatch = false; try { WireProtocol.ValidateLink(700000, 5000); } catch (ArgumentException) { mismatch = true; } Check(mismatch, "UI rate mistaken for device control");
            });
            Test("v4 measured encoding bandwidth includes escapes, rather than blocks times 32", delegate {
                var s = new ReceiverStats { Baud = 700000, Rate = 20000, Blocks = 10, Samples = 2560, ValidBytes = 15500, DurationSeconds = .128 };
                Equal(s.AverageSamplesPerSecond, 20000.0); Equal(s.ExpectedBytesPerSecond, 121093.75); Check(s.LineUsagePercent > 100, "overload hidden");
            });
            Test("v4 BIN to CSV has 256 rows per block, 50us spacing and preserved centiamps", delegate {
                string root = Path.Combine(Path.GetTempPath(), "USART_V4_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
                try {
                    string bin = Path.Combine(root, "test.bin"), csv = Path.Combine(root, "test.csv"); File.WriteAllBytes(bin, WireProtocol.Encode(0, delegate(int i, int c) { return c == 1 ? 1.23f : -2.34f; }));
                    var p = CsvData.ConvertBin(bin, csv, 20000); Equal(p.Samples, (long)PacketSamples); var lines = File.ReadAllLines(csv); Equal(lines.Length, PacketSamples + 1); Check(lines[2].Contains(",0.00005000,0.00005000,PCUR,4,3,1,1,1.11,1.23,-2.34"), "CSV quantization/time");
                    bool bad = false; try { CsvData.ConvertBin(bin, Path.Combine(root, "wrong.csv"), 5000); } catch (ArgumentException) { bad = true; } Check(bad, "v4 wrong time base silently accepted");
                } finally { foreach (string path in Directory.GetFiles(root)) File.Delete(path); Directory.Delete(root); }
            });
            Test("64-second equivalent 20k v4 stream parses above full control rate", delegate {
                var parser = new StreamParser(); var seq = new SequenceTracker(20000); var frame = WireProtocol.Encode(0, delegate { return 0; }); var sw = Stopwatch.StartNew();
                for (uint index = 0; index < 1280000; index += PacketSamples) { WireProtocol.PutU32(frame, 4, index); WireProtocol.PutU32(frame, 12, WireProtocol.FrameCrc(frame)); parser.Feed(frame, 0, frame.Length, delegate(CurrentBlock b) { seq.Decode(b); }); }
                Equal(parser.Samples, 1280000L); Equal(parser.BufferedBytes, 0); Equal(parser.CrcErrors, 0L); Equal(seq.MissingSamples, 0L); Check(sw.Elapsed.TotalSeconds < 60, "v4 parser cannot keep up"); Console.WriteLine("  virtual 64s v4 parsed in " + sw.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + "s");
            });

            Test("mixed legacy 64 and current 256 v4 blocks remain continuous", delegate {
                var bytes = Join(WireProtocol.Encode(0, delegate { return 0; }, 64), WireProtocol.Encode(64, delegate { return 0; }), WireProtocol.Encode(320, delegate { return 0; }, 64));
                StreamParser p; var blocks = Parse(bytes, 1, out p); Equal(blocks.Count, 3); Equal(blocks[0].SampleCount, 64); Equal(blocks[1].SampleCount, 256); Equal(blocks[2].SampleCount, 64);
                var seq = new SequenceTracker(20000); foreach (var block in blocks) seq.Decode(block); Equal(seq.MissingSamples, 0L); Equal(p.Samples, 384L); Equal(p.CrcErrors, 0L);
            });
            Test("256-group frame throughput boundary rejects insufficient baud before opening a port", delegate {
                bool rejected = false; try { WireProtocol.ValidateLink(414062, 20000); } catch (ArgumentException) { rejected = true; } Check(rejected, "baud below physical minimum accepted"); WireProtocol.ValidateLink(414063, 20000);
            });
            DynamicChannelTests.Run(Test);
            TimerTimeTests.Run(Test);
            LoggingTests.RunUsart(Test);
            ScopePlotTests.Run(Test);
            Sensor9Tests.Run(Test);
            MultirateTests.Run(Test);
            passed += DslogicTests.Run();
            if (failures.Count > 0) { Console.Error.WriteLine("FAILED: " + failures.Count + " tests"); return 1; }
            Console.WriteLine("PASS: " + passed + " offline tests (v3/v4 plus DSLogic UART/DSL). No physical serial port or USB capture opened."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }
}

// 新协议向量由 Python struct/zlib 独立生成，避免只验证编码器自己的输出。
public static class MultirateTests
{
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static byte[] Golden { get { return File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "layered-float32-v1.bin")); } }
    static byte[] Part(byte[] bytes, int offset, int size) { var a = new byte[size]; Buffer.BlockCopy(bytes, offset, a, 0, size); return a; }
    static byte[] Join(params byte[][] parts) { var list = new List<byte>(); foreach (var p in parts) list.AddRange(p); return list.ToArray(); }
    static List<CurrentBlock> Parse(byte[] bytes, int chunk, out StreamParser parser)
    {
        parser = new StreamParser(); var blocks = new List<CurrentBlock>();
        for (int p = 0; p < bytes.Length; p += chunk) { parser.Feed(bytes, p, Math.Min(chunk, bytes.Length - p), blocks.Add); Check(parser.BufferedBytes <= WireProtocol.MaxFrameBytes, "unbounded mixed parser"); }
        parser.Flush(blocks.Add, true); return blocks;
    }
    static void Feed(Receiver receiver, byte[] bytes)
    { typeof(Receiver).GetMethod("Feed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(receiver, new object[] { bytes, bytes.Length }); }
    static byte[] Index(byte[] frame, uint first)
    { byte[] copy = (byte[])frame.Clone(); WireProtocol.PutU32(copy, 4, first); WireProtocol.PutU32(copy, 12, WireProtocol.FrameCrc(copy)); return copy; }
    static CurrentBlock Block(FrameKind kind, uint first)
    { return new CurrentBlock(kind == FrameKind.Slow ? 1 : 32, kind == FrameKind.Medium ? 5 : 3, kind) { FirstIndex = first }; }
    public static void Run(Action<string, Action> test)
    {
        test("independent mixed golden preserves all channel values, endian, CRC and frame kinds", delegate {
            StreamParser p; var blocks = Parse(Golden, 1, out p);
            int[] channels = { 3, 5, 6, 3, 5, 6, 3 }; float[] bases = { -5, 100, -10, 48, 200, -15, 49 };
            FrameKind[] kinds = { FrameKind.Fast, FrameKind.Medium, FrameKind.Fast, FrameKind.Slow, FrameKind.Medium, FrameKind.Fast, FrameKind.Slow };
            Check(blocks.Count == 7 && p.Samples == 162 && p.ValidBytes == 3336 && p.CrcErrors == 0, "golden counts");
            for (int b = 0; b < blocks.Count; b++) {
                Check(blocks[b].Kind == kinds[b] && blocks[b].ChannelCount == channels[b], "kind/channel mapping");
                for (int i = 0; i < blocks[b].SampleCount; i++) for (int c = 0; c < channels[b]; c++)
                    Check(blocks[b].Values[i * channels[b] + c] == bases[b] + i * .25f + c, "float mapping");
            }
            Check(p.StreamSamples[0] == 96 && p.StreamSamples[1] == 64 && p.StreamSamples[2] == 2, "per-stream counts");
        });
        test("mixed frames survive every possible two-read split and ordinary receive chunks", delegate {
            byte[] bytes = Golden;
            for (int split = 0; split <= bytes.Length; split++) {
                var p = new StreamParser(); int blocks = 0; Action<CurrentBlock> accept = delegate { blocks++; };
                p.Feed(bytes, 0, split, accept); p.Feed(bytes, split, bytes.Length - split, accept);
                Check(blocks == 7 && p.CrcErrors == 0 && p.BufferedBytes == 0, "split " + split);
            }
            foreach (int chunk in new[] { 2, 7, 13, 27, 400, 656, 784, 4096 }) { StreamParser p; Check(Parse(bytes, chunk, out p).Count == 7 && p.NoiseBytes == 0, "chunk " + chunk); }
        });
        test("bad CRC, inserted/deleted bytes recover later frames of other kinds", delegate {
            foreach (int offset in new[] { 20, 420, 1076, 1860, 1888, 2544, 3320 }) {
                byte[] bytes = Golden; bytes[offset] ^= 1;
                StreamParser p; Check(Parse(bytes, 11, out p).Count == 6 && p.CrcErrors >= 1, "bad CRC " + offset);
            }
            foreach (bool insert in new[] { false, true }) {
                var bytes = new List<byte>(Golden); if (insert) bytes.Insert(510, 123); else bytes.RemoveAt(510);
                StreamParser p; var blocks = Parse(bytes.ToArray(), 17, out p);
                Check(blocks.Count == 6 && blocks[blocks.Count - 1].Kind == FrameKind.Slow && p.CrcErrors > 0, "resync across kinds");
            }
        });
        test("unknown versions, counts and channel layouts are rejected instead of guessed", delegate {
            foreach (int start in new[] { 0, 400, 1056, 1840 }) foreach (int field in new[] { 8, 9, 10, 11 }) {
                byte[] bytes = Golden; bytes[start + field] = 77;
                StreamParser p; Check(Parse(bytes, 1, out p).Count == 6 && (p.InvalidHeaders > 0 || p.CrcErrors > 0 || p.TruncatedCandidates > 0), "invalid header layout");
                if (field == 10) Check(p.UnknownVersions > 0, "unknown version not counted");
            }
        });
        test("all float channels retain NaN/Inf as numeric anomalies, never CRC failures", delegate {
            byte[] fast = Part(Golden, 1056, 784); Buffer.BlockCopy(BitConverter.GetBytes(float.NaN), 0, fast, 16 + 5 * 4, 4);
            WireProtocol.PutU32(fast, 12, WireProtocol.FrameCrc(fast));
            StreamParser p; var block = Parse(fast, 9, out p)[0];
            Check(float.IsNaN(block.Values[5]) && p.NonfiniteSamples == 1 && p.CrcErrors == 0, "sixth-channel anomaly");
            var h = new CurrentHistory(); var samples = new CurrentSample[2000];
            for (int i = 0; i < samples.Length; i++) samples[i] = new CurrentSample { Seconds = i / 20000.0, U = 1, V = 2, W = 3, ChannelCount = 6, Extra2 = float.NaN };
            h.Add(samples); foreach (var value in h.PlotSnapshot(0, .1, 100)) Check(value.PhaseFinite, "invalid angle erased valid phase plot");
        });
        test("independent sequence trackers use global indices with 1/2/200 strides", delegate {
            var sequence = new StreamSequenceTracker(20000); StreamParser p; var blocks = Parse(Golden, 7, out p);
            var decoded = new List<CurrentSample[]>(); foreach (var b in blocks) decoded.Add(sequence.Decode(b));
            Check(sequence.MissingSamples == 0 && sequence.Discontinuities == 0, "interleaving mistaken for loss");
            Check(decoded[1][1].Index == 3 && Math.Abs(decoded[1][0].Seconds - .00005) < 1e-12 && Math.Abs(decoded[1][1].Seconds - .00015) < 1e-12, "medium global time");
            Check(decoded[3][0].Index == 199 && decoded[3][0].Seconds == .00995, "slow global time");
            Check(Math.Abs(decoded[6][0].Seconds - decoded[3][0].Seconds - .01) < 1e-12, "slow period");
        });
        test("missing counts are samples of the affected stream and never contaminate Fast", delegate {
            var s = new StreamSequenceTracker(20000);
            s.Decode(Block(FrameKind.Fast, 0)); s.Decode(Block(FrameKind.Medium, 1)); s.Decode(Block(FrameKind.Slow, 199));
            var med = s.Decode(Block(FrameKind.Medium, 129)); var slow = s.Decode(Block(FrameKind.Slow, 799)); s.Decode(Block(FrameKind.Fast, 32));
            Check(s.Missing(FrameKind.Fast) == 0 && s.Missing(FrameKind.Medium) == 32 && s.Missing(FrameKind.Slow) == 2, "missing sample units");
            Check(med[0].BreakBefore && slow[0].BreakBefore && s.Discontinuities == 2, "gap marks");
        });
        test("decimated streams remain continuous across uint32 wrap and split on reset", delegate {
            var s = new StreamSequenceTracker(20000);
            s.Decode(Block(FrameKind.Medium, unchecked(1U - 64U))); var med = s.Decode(Block(FrameKind.Medium, 1));
            s.Decode(Block(FrameKind.Slow, unchecked(0U - 200U))); var slow = s.Decode(Block(FrameKind.Slow, 0));
            Check(s.MissingSamples == 0 && !med[0].BreakBefore && !slow[0].BreakBefore, "decimated wrap");
            var reset = s.Decode(Block(FrameKind.Medium, 0)); Check(reset[0].BreakBefore && reset[0].Segment == 2 && s.MissingSamples == 0, "medium reset");
        });
        test("receiver routes Medium/Slow away from phase plots and retains Fast channels 4..6", delegate {
            using (var r = new Receiver()) {
                Feed(r, Golden); var stats = r.Stats();
                Check(stats.Blocks == 7 && stats.Samples == 162 && stats.Cached == 96 && stats.FastChannels == 6 && stats.Missing == 0, "receiver totals");
                Check(r.CacheSnapshot().Length == 96 && r.AllCacheSnapshot().Length == 162, "cache separation");
                Check(r.RecentFrame(FrameKind.Medium, 1)[0].Value(4) == 211.75f, "medium fifth channel");
                Check(r.RecentFrame(FrameKind.Fast, 1)[0].Value(5) == -2.25f, "Fast sixth channel lost");
                Check(stats.Summary().Contains("medium_samples=64") && stats.Summary().Contains("slow_missing_samples=0"), "per-stream metadata");
                r.ClearHistory(); Check(r.AllCacheSnapshot().Length == 0, "clear did not clear all caches");
            }
        });
        test("line budget sums actual decimated frame rates, not mixed sample averages", delegate {
            byte[] bytes = Golden;
            using (var r = new Receiver()) {
                Feed(r, Join(Part(bytes, 1056, 784), Part(bytes, 400, 656), Part(bytes, 1840, 28)));
                var s = r.Stats(); Check(s.ExpectedBytesPerSecond == 697800 && Math.Abs(s.LineUsagePercent - 58.15) < 1e-10, "mixed bandwidth");
            }
            using (var r = new Receiver()) {
                Feed(r, Part(bytes, 0, 400)); Check(Math.Abs(r.Stats().LineUsagePercent - 20.8333333333333) < 1e-9, "current three-phase bandwidth");
            }
        });
        test("mixed CSV uses CH columns and preserves missing channels as empty", delegate {
            string directory = Path.Combine(Path.GetTempPath(), "LayeredCsv_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
            try {
                string bin = Path.Combine(directory, "mixed.bin"), csv = Path.Combine(directory, "mixed.csv"); File.WriteAllBytes(bin, Golden);
                var parsed = CsvData.ConvertBin(bin, csv, 20000); string[] rows = File.ReadAllLines(csv);
                Check(parsed.Blocks == 7 && rows.Length == 163, "mixed CSV rows");
                Check(rows[0].Split(',').Length == 15 && rows[0].EndsWith("CH0,CH1,CH2,CH3,CH4,CH5"), "CSV headers");
                string[] fast3 = rows[1].Split(','), med = rows[33].Split(','), fast6 = rows[65].Split(','), slow = rows[97].Split(',');
                Check(fast3[4] == "PCUR" && fast3[12] == "" && fast3[14] == "", "unsent CH values fabricated");
                Check(med[4] == "PCMD" && med[9] == "100" && med[13] == "104" && med[7] == "2", "medium CH mapping");
                Check(fast6[12] == "-7" && fast6[13] == "-6" && fast6[14] == "-5", "six-channel mapping");
                Check(slow[4] == "PCSL" && slow[9] == "48" && slow[10] == "49" && slow[11] == "50", "slow CH mapping");
                bool rejected = false; try { CsvData.ConvertBin(bin, Path.Combine(directory, "wrong-rate.csv"), 5000); } catch (ArgumentException) { rejected = true; }
                Check(rejected, "decimated format accepted wrong control timebase");
            } finally { Directory.Delete(directory, true); }
        });
        test("data table selects each schema and shows no values for unsent Medium/Slow", delegate {
            using (var form = new UsartView()) {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var select = (System.Windows.Forms.ComboBox)typeof(UsartView).GetField("tableFrame", flags).GetValue(form);
                var table = (System.Windows.Forms.DataGridView)typeof(UsartView).GetField("table", flags).GetValue(form);
                select.SelectedIndex = 1; Check(table.Columns.Count == 4 && table.RowCount == 0, "unsent frame invented channels");
                Feed(form.Receiver, Golden); select.SelectedIndex = 2;
                Check(table.Columns[3].HeaderText == "CH0" && table.Columns.Count == 7, "slow CH table");
                select.SelectedIndex = 0; Check(table.Columns[6].HeaderText == "CH3" && table.Columns.Count == 10, "Fast six-channel table");
                Check(form.HasFirmwareDefaultSettings && new DslogicSettings().Baud == 12000000, "12M UI/default mismatch");
            }
        });
        test("historical compact v4 and all float layouts coexist in one stream", delegate {
            byte[] legacy = WireProtocol.Encode(96, delegate { return 0; }, 64); StreamParser p;
            var blocks = Parse(Join(Golden, legacy), 7, out p); Check(blocks.Count == 8 && blocks[7].Version == 4 && p.CrcErrors == 0, "legacy coexistence");
        });
        test("synthetic mixed UART at 12M decodes at noninteger samples per bit", delegate {
            byte[] bytes = Golden; long valid;
            byte[] wave = DslogicTests.Wave(bytes, 100000000, 12000000, false, -1, out valid);
            var decoder = new LogicUartDecoder(100000000, 12000000, false); var p = new StreamParser(); long groups = 0;
            for (int i = 0; i < wave.Length; i += 37) {
                int n = Math.Min(37, wave.Length - i); byte[] part = Part(wave, i, n); long bits = Math.Min(n * 8L, valid - i * 8L);
                decoder.Feed(part, n, bits, delegate(byte[] data, int length) { p.Feed(data, 0, length, delegate(CurrentBlock b) { groups += b.SampleCount; }); });
            }
            Check(groups == 162 && p.Blocks == 7 && p.CrcErrors == 0 && decoder.FramingErrors == 0, "12M fractional UART decode");
        });
        test("two-second equivalent full layered stream parses faster than real time", delegate {
            byte[] bytes = Golden, fast = Part(bytes, 1056, 784), med = Part(bytes, 400, 656), slow = Part(bytes, 1840, 28);
            var parser = new StreamParser(); var seq = new StreamSequenceTracker(20000); var watch = Stopwatch.StartNew();
            Action<CurrentBlock> accept = delegate(CurrentBlock b) { seq.Decode(b); };
            for (uint first = 0; first < 40000; first += 32) {
                byte[] frame = Index(fast, first); parser.Feed(frame, 0, frame.Length, accept);
                if (first % 64 == 0) { frame = Index(med, first + 1); parser.Feed(frame, 0, frame.Length, accept); }
                // Slow 单独按全局 199+200n 序号发送；实际线序可以与 Fast/Medium 交错。
            }
            for (uint first = 199; first < 40000; first += 200) { byte[] frame = Index(slow, first); parser.Feed(frame, 0, frame.Length, accept); }
            Check(parser.StreamSamples[0] == 40000 && parser.StreamSamples[1] == 20000 && parser.StreamSamples[2] == 200, "layered throughput counts");
            Check(seq.MissingSamples == 0 && parser.CrcErrors == 0 && watch.Elapsed.TotalSeconds < 2, "layered parser below real time");
            Console.WriteLine("  layered 2s decoded in " + watch.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + "s");
        });
    }
}

public static class Sensor9Tests
{
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static byte[] Golden { get { return File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "v4-sensor9-golden.bin")); } }
    static byte[] Join(params byte[][] parts) { var list = new List<byte>(); foreach (var p in parts) list.AddRange(p); return list.ToArray(); }
    static byte[] First() { byte[] b = new byte[1168]; Buffer.BlockCopy(Golden, 0, b, 0, b.Length); return b; }
    static List<CurrentBlock> Parse(byte[] bytes, int chunk, out StreamParser parser)
    {
        parser = new StreamParser(); var blocks = new List<CurrentBlock>();
        for (int i = 0; i < bytes.Length; i += chunk) { parser.Feed(bytes, i, Math.Min(chunk, bytes.Length - i), blocks.Add); Check(parser.BufferedBytes <= WireProtocol.MaxFrameBytes, "unbounded sensor9 parser"); }
        parser.Flush(blocks.Add, true); return blocks;
    }
    static void Feed(Receiver r, byte[] b) { typeof(Receiver).GetMethod("Feed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(r, new object[] { b, b.Length }); }
    static byte[] Index(byte[] b, uint first) { b = (byte[])b.Clone(); WireProtocol.PutU32(b, 4, first); WireProtocol.PutU32(b, 12, WireProtocol.FrameCrc(b)); return b; }
    public static void Run(Action<string, Action> test)
    {
        test("sensor9 independent golden matches float encoder and preserves all nine wire fields", delegate {
            StreamParser p; var blocks = Parse(Golden, 1, out p);
            Check(blocks.Count == 2 && p.CrcErrors == 0 && p.ValidBytes == 2336 && p.StreamChannels[0] == 9, "sensor9 golden header");
            byte[] encoded = WireProtocol.EncodeSensor(0, delegate(int i, int c) {
                float[] row = { -1.25f + i / 16f, .5f - i / 32f, 48 + i / 8f, 25.5f + i / 16f, 35.25f + i / 32f, (350 + i / 2f) % 360, 10 + i / 4f, 200 + i / 8f, 1000 + i };
                return row[c];
            });
            byte[] expected = First(); Check(encoded.Length == expected.Length, "sensor frame size");
            for (int i = 0; i < expected.Length; i++) Check(encoded[i] == expected[i], "independent golden byte " + i);
            Check(blocks[0].IsSensorFrame && blocks[0].Values[0] == -1.25f && blocks[0].Values[2] == 48 && blocks[1].Values[31 * 9 + 8] == 1063, "wire values lost");
        });
        test("sensor9 every read split and coalesced reads emit the last complete frame immediately", delegate {
            byte[] bytes = Golden;
            for (int split = 0; split <= bytes.Length; split++) {
                var p = new StreamParser(); int count = 0; Action<CurrentBlock> accept = delegate { count++; };
                p.Feed(bytes, 0, split, accept); p.Feed(bytes, split, bytes.Length - split, accept);
                Check(count == 2 && p.BufferedBytes == 0 && p.CrcErrors == 0, "sensor split " + split);
            }
        });
        test("sensor9 partial packets wait and every corrupted byte is rejected with successor recovery", delegate {
            byte[] frame = First(); var p = new StreamParser(); int count = 0;
            p.Feed(frame, 0, 1167, delegate { count++; }); Check(count == 0 && p.BufferedBytes == 1167, "early partial emit");
            p.Feed(frame, 1167, 1, delegate { count++; }); Check(count == 1, "complete packet held");
            for (int i = 0; i < frame.Length; i++) {
                byte[] bad = (byte[])frame.Clone(); bad[i] ^= 1; StreamParser q;
                var blocks = Parse(Join(bad, Index(frame, 32), Index(frame, 64)), 37, out q);
                Check(blocks.Count == 2 && blocks[0].FirstIndex == 32, "corruption accepted " + i);
            }
        });
        test("sensor9 inserted/deleted bytes and payload PCUR magic never shift current channels", delegate {
            foreach (bool insert in new[] { false, true }) {
                var bytes = new List<byte>(First()); if (insert) bytes.Insert(333, 123); else bytes.RemoveAt(333);
                StreamParser p; var blocks = Parse(Join(bytes.ToArray(), Index(First(), 32), Index(First(), 64)), 29, out p);
                Check(blocks.Count == 2 && p.CrcErrors > 0 && blocks[1].FirstIndex == 64, "insert/delete resync");
            }
            byte[] magic = First(); Buffer.BlockCopy(System.Text.Encoding.ASCII.GetBytes("PCUR"), 0, magic, 100, 4); WireProtocol.PutU32(magic, 12, WireProtocol.FrameCrc(magic));
            StreamParser parser; Check(Parse(magic, 1, out parser).Count == 1 && parser.CrcErrors == 0, "payload magic hijacked packet");
        });
        test("sensor9 CH0..CH8 preserve wire order without reconstruction or filtering", delegate {
            using (var r = new Receiver()) {
                Feed(r, Golden); var a = r.CacheSnapshot();
                Check(a.Length == 64 && a[0].Value(0) == -1.25f && a[0].Value(1) == .5f && a[0].Value(2) == 48, "CH wire mapping");
                Check(a[63].Value(0) == 2.6875f && a[63].Value(1) == -1.46875f, "waveform values changed");
                for (int i = 0; i < a.Length; i++) Check(a[i].Value(0) == -1.25f + i / 16f && a[i].Value(1) == .5f - i / 32f, "extra filtering or wrong row stride");
                Check(a[0].WireValue(2) == 48 && a[63].WireValue(8) == 1063 && a[0].Value(2) == 48, "wire versus curve values confused");
                var s = r.Stats(); Check(s.ExpectedBytesPerSecond == 730000 && Math.Abs(s.LineUsagePercent - 60.8333333333333) < 1e-9, "sensor9 wire budget");
            }
        });
        test("sensor9 nominal time uses sequence at 20k, never periodic TIMER1 CNT", delegate {
            byte[] frame = WireProtocol.EncodeSensor(0, delegate(int i, int c) { return c == 8 ? i % 2 == 0 ? 4999 : 0 : 1; });
            StreamParser p; var sequence = new StreamSequenceTracker(20000); var a = sequence.Decode(Parse(frame, 11, out p)[0]);
            Check(a[0].WireValue(8) == 4999 && a[1].WireValue(8) == 0 && Math.Abs(a[1].Seconds - a[0].Seconds - .00005) < 1e-12, "CNT changed time axis");
            var next = sequence.Decode(Parse(Index(frame, 64), 13, out p)[0]); Check(sequence.MissingSamples == 32 && next[0].BreakBefore, "missing sensor frame hidden");
            var wrap = new StreamSequenceTracker(20000); wrap.Decode(Parse(Index(frame, unchecked(0U - 32U)), 19, out p)[0]); var b = wrap.Decode(Parse(frame, 31, out p)[0]);
            Check(wrap.MissingSamples == 0 && !b[0].BreakBefore, "sensor9 uint32 wrap");
        });
        test("sensor9 and legacy v4 delta frames are distinguished by count and channels", delegate {
            byte[] compact = WireProtocol.Encode(32, delegate { return 0; }, 64);
            StreamParser p; var blocks = Parse(Join(First(), compact, Index(First(), 96)), 1, out p);
            Check(blocks.Count == 3 && blocks[0].IsSensorFrame && !blocks[1].IsSensorFrame && blocks[1].SampleCount == 64 && blocks[2].IsSensorFrame, "v4 format collision");
            var sequence = new StreamSequenceTracker(20000); foreach (var block in blocks) sequence.Decode(block); Check(sequence.MissingSamples == 0, "cross-format sequence");
        });
        test("sensor9 numeric anomalies retain good CRC and do not erase valid phases", delegate {
            byte[] frame = WireProtocol.EncodeSensor(0, delegate(int i, int c) { return c == 2 && i == 0 ? float.NaN : c == 0 ? 2 : c == 1 ? -3 : 10; });
            StreamParser p; var blocks = Parse(frame, 17, out p); var a = new SequenceTracker(20000).Decode(blocks[0]);
            Check(p.CrcErrors == 0 && p.NonfiniteSamples == 1 && !a[0].PhaseFinite && !a[0].Finite && a[0].Value(0) == 2, "numeric/CRC/phase distinction");
        });
        test("sensor9 CSV preserves CH wire fields and format identity", delegate {
            string dir = Path.Combine(Path.GetTempPath(), "Sensor9Csv_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try {
                string bin = Path.Combine(dir, "sensor.bin"), csv = Path.Combine(dir, "sensor.csv"); File.WriteAllBytes(bin, Golden); var p = CsvData.ConvertBin(bin, csv, 20000);
                string[] rows = File.ReadAllLines(csv); string[] a = rows[1].Split(','), z = rows[64].Split(',');
                Check(p.Samples == 64 && rows.Length == 65 && a.Length == 18 && a[9] == "-1.25" && a[10] == "0.5" && a[11] == "48", "raw CH CSV");
                Check(rows[0].EndsWith("CH0,CH1,CH2,CH3,CH4,CH5,CH6,CH7,CH8"), "CH-only header");
                Check(a[12] == "25.5" && a[13] == "35.25" && a[14] == "350" && a[15] == "10" && a[16] == "200" && a[17] == "1000" && a[5] == "4", "source CH field CSV");
                Check(z[17] == "1063" && z[2] == "0.00315000", "last row/time lost");
            } finally { Directory.Delete(dir, true); }
        });
        test("sensor9 table labels every wire column CH0..CH8", delegate {
            using (var form = new UsartView()) {
                Feed(form.Receiver, Golden);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(UsartView).GetField("tableChannels", flags).SetValue(form, -1);
                typeof(UsartView).GetMethod("UpdateTableColumns", flags).Invoke(form, new object[] { form.Receiver.Stats() });
                var grid = (System.Windows.Forms.DataGridView)typeof(UsartView).GetField("table", flags).GetValue(form);
                Check(grid.Columns[3].HeaderText == "CH0" && grid.Columns[5].HeaderText == "CH2" && grid.Columns[11].HeaderText == "CH8" && grid.Columns[11].Visible, "sensor table mapping");
            }
        });
        test("sensor9 raw CH decoding sustains the current 730kB/s stream", delegate {
            byte[] frame = First(); var p = new StreamParser(); var seq = new StreamSequenceTracker(20000); var watch = Stopwatch.StartNew();
            for (uint first = 0; first < 40000; first += 32) { byte[] b = Index(frame, first); p.Feed(b, 0, b.Length, delegate(CurrentBlock block) { seq.Decode(block); }); }
            Check(p.Samples == 40000 && p.ValidBytes == 1460000 && p.CrcErrors == 0 && seq.MissingSamples == 0 && watch.Elapsed.TotalSeconds < 2, "sensor9 throughput");
            Console.WriteLine("  sensor9 2s decoded in " + watch.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + "s");
        });
    }
}
