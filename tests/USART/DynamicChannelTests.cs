using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using PhaseCurrentHost;

public static class DynamicChannelTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public static byte[] Golden { get { return File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "dynamic-channels-float32.bin")); } }
    static byte[] Frame(int channels, int groups, uint index = 0)
    {
        var b = new byte[16 + channels * groups * 4]; b[0] = 80; b[1] = 67; b[2] = 85; b[3] = 82;
        WireProtocol.PutU32(b, 4, index); b[8] = (byte)groups; b[9] = (byte)(groups >> 8); b[10] = 4; b[11] = (byte)channels;
        for (int i = 0; i < groups; i++) for (int c = 0; c < channels; c++) Buffer.BlockCopy(BitConverter.GetBytes(c * 1000 + i / 8f), 0, b, 16 + (i * channels + c) * 4, 4);
        WireProtocol.PutU32(b, 12, WireProtocol.FrameCrc(b)); return b;
    }
    static byte[] Join(params byte[][] blocks) { return blocks.SelectMany(delegate(byte[] b) { return b; }).ToArray(); }
    static byte[] CurrentFrame(int channels = 9, int groups = 32, uint index = 0)
    {
        byte[] legacy = Frame(channels, groups, index), b = new byte[legacy.Length - 1];
        Buffer.BlockCopy(legacy, 0, b, 0, 10); Buffer.BlockCopy(legacy, 11, b, 10, legacy.Length - 11);
        WireProtocol.PutU32(b, 11, WireProtocol.CurrentFrameCrc(b, b.Length)); return b;
    }
    static List<CurrentBlock> Parse(byte[] bytes, int chunk, out StreamParser parser)
    {
        parser = new StreamParser(); var blocks = new List<CurrentBlock>();
        for (int i = 0; i < bytes.Length; i += chunk) { parser.Feed(bytes, i, Math.Min(chunk, bytes.Length - i), blocks.Add); Check(parser.BufferedBytes <= WireProtocol.MaxFrameBytes, "unbounded parser"); }
        parser.Flush(blocks.Add, true); return blocks;
    }
    static void Feed(Receiver receiver, byte[] bytes)
    {
        typeof(Receiver).GetField("replaying", Hidden).SetValue(receiver, true);
        typeof(Receiver).GetMethod("Feed", Hidden).Invoke(receiver, new object[] { bytes, bytes.Length });
    }
    public static void Run(Action<string, Action> test)
    {
        test("current PCUR: independent no-version vectors preserve raw floats across arbitrary chunks", delegate {
            byte[] bytes = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "pcur-no-version.bin"));
            foreach (int chunk in new[] { 1, 7, 15, 31, 1167, 4096, 65536 }) {
                StreamParser parser; var blocks = Parse(bytes, chunk, out parser); int[] channels = { 1, 2, 3, 4, 9, 12, 64 };
                Check(blocks.Count == 7 && parser.Samples == 448 && parser.CrcErrors == 0 && parser.NoiseBytes == 0, "golden totals");
                for (int k = 0; k < blocks.Count; k++) {
                    Check(blocks[k].Version == WireProtocol.NoWireVersion && blocks[k].ChannelCount == channels[k], "version fabricated or CH count wrong");
                    for (int i = 0; i < blocks[k].SampleCount; i++) for (int c = 0; c < channels[k]; c++)
                        Check(blocks[k].Values[i * channels[k] + c] == channels[k] * 1000 + c * 10 + i * .125f, "float offset/order changed");
                }
            }
        });
        test("current PCUR: three/four channels cannot be mistaken for legacy version bytes", delegate {
            foreach (int channels in new[] { 3, 4 }) {
                byte[] frame = null;
                for (uint index = 0; index < 10000; index++) {
                    byte[] b = CurrentFrame(channels, 32, index);
                    if (b[11] >= 1 && b[11] <= 64) { frame = b; break; }
                }
                Check(frame != null, "ambiguous header not generated"); StreamParser parser; var blocks = Parse(frame, 1, out parser);
                Check(blocks.Count == 1 && blocks[0].ChannelCount == channels && blocks[0].Version == WireProtocol.NoWireVersion && parser.CrcErrors == 0, "legacy branch consumed current frame");
            }
        });
        test("current PCUR: timeout keeps a split frame and corrupted/truncated frames recover", delegate {
            byte[] frame = CurrentFrame(); var parser = new StreamParser(); var blocks = new List<CurrentBlock>();
            parser.Feed(frame, 0, 700, blocks.Add); parser.Flush(blocks.Add);
            Check(blocks.Count == 0 && parser.BufferedBytes == 700, "timeout discarded a valid prefix");
            parser.Feed(frame, 700, frame.Length - 700, blocks.Add); Check(blocks.Count == 1, "split frame lost");
            byte[] bad = (byte[])frame.Clone(); bad[100] ^= 1;
            foreach (byte[] broken in new[] { bad, frame.Take(600).ToArray() }) {
                StreamParser p; var recovered = Parse(Join(broken, CurrentFrame(9, 32, 64)), 13, out p);
                Check(recovered.Count == 1 && recovered[0].FirstIndex == 64 && p.CrcErrors > 0, "bad CRC accepted or next frame lost");
            }
        });
        test("current PCUR: receiver reports 1167-byte bandwidth and CSV has no fabricated version", delegate {
            byte[] frame = CurrentFrame();
            using (var receiver = new Receiver()) {
                Feed(receiver, frame); var stats = receiver.Stats();
                Check(stats.Blocks == 1 && stats.ExpectedBytesPerSecond == 729375 && stats.Diagnosis.Contains("无版本字段") && stats.Summary().Contains("protocol_version=none"), "current diagnostic/budget mismatch");
            }
            string directory = Path.Combine(Path.GetTempPath(), "NoVersion_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
            try {
                string bin = Path.Combine(directory, "current.bin"), csv = Path.Combine(directory, "current.csv"); File.WriteAllBytes(bin, frame);
                var parsed = CsvData.ConvertBin(bin, csv, 20000); var rows = File.ReadAllLines(csv); var row = rows[1].Split(',');
                Check(parsed.Samples == 32 && rows.Length == 33 && row[5] == "" && row[6] == "9" && row[9] == "0" && row[17] == "8000", "CSV metadata/raw CH mismatch");
            } finally { Directory.Delete(directory, true); }
        });
        test("current PCUR: 12M fractional UART decode accepts the no-version frame", delegate {
            byte[] frame = CurrentFrame(); long bits; byte[] wave = DslogicTests.Wave(frame, 100000000, 12000000, false, -1, out bits);
            var uart = new LogicUartDecoder(100000000, 12000000, false); var parser = new StreamParser(); long groups = 0;
            uart.Feed(wave, wave.Length, bits, delegate(byte[] bytes, int count) {
                parser.Feed(bytes, 0, count, delegate(CurrentBlock block) { groups += block.SampleCount; });
            });
            Check(groups == 32 && parser.CrcErrors == 0 && uart.FramingErrors == 0, "synthetic 12M decode failed");
        });
        test("current PCUR: default simulator emits 15-byte headers without a version field", delegate {
            byte[] frame = WireProtocol.EncodeCurrent(64, delegate(int i, int c) { return i * 10 + c; }); StreamParser parser; var blocks = Parse(frame, 1, out parser);
            Check(frame.Length == 1167 && frame[10] == 9 && blocks.Count == 1 && blocks[0].FirstIndex == 64 && blocks[0].Version == WireProtocol.NoWireVersion && blocks[0].Values[287] == 318, "default simulator format");
            bool rejected = false; try { new SequenceTracker(5000).Decode(Parse(CurrentFrame(3), 7, out parser)[0]); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "current 3-CH stream inherited the historical 5k time base");
        });
        test("CH golden: independent 1/2/3/4/9/12/16/32/64 layouts survive arbitrary chunks", delegate {
            foreach (int chunk in new[] { 1, 7, 16, 31, 400, 1168, 4096, 65536 }) {
                StreamParser parser; var blocks = Parse(Golden, chunk, out parser); int[] counts = { 1, 2, 3, 4, 9, 12, 16, 32, 64 };
                Check(blocks.Count == counts.Length && parser.Samples == 213 && parser.CrcErrors == 0, "golden totals");
                for (int k = 0; k < blocks.Count; k++) for (int i = 0; i < blocks[k].SampleCount; i++) for (int c = 0; c < counts[k]; c++)
                    Check(blocks[k].ChannelCount == counts[k] && blocks[k].Values[i * counts[k] + c] == counts[k] * 1000 + c * 10 + i * .125f, "wire order mismatch");
            }
        });
        test("CH header limits reject 0/65 channels, 0/257 groups and unknown versions", delegate {
            foreach (int[] change in new[] { new[] { 8, 0 }, new[] { 9, 1 }, new[] { 10, 0 }, new[] { 10, 255 }, new[] { 11, 0 }, new[] { 11, 65 } }) {
                byte[] b = Frame(4, 32); b[change[0]] = (byte)change[1]; StreamParser parser;
                var blocks = Parse(Join(b, Frame(2, 7, 32)), 13, out parser);
                Check(blocks.Count == 1 && blocks[0].FirstIndex == 32 && parser.InvalidHeaders + parser.CrcErrors + parser.TruncatedCandidates > 0, "invalid header accepted");
            }
        });
        test("CH CRC, insertion and deletion recover intact next layouts", delegate {
            byte[] a = Frame(12, 32); a[100] ^= 1;
            foreach (byte[] bad in new[] { a, Frame(12, 32).Take(500).Concat(Frame(12, 32).Skip(501)).ToArray(), Frame(12, 32).Take(500).Concat(new byte[] { 77 }).Concat(Frame(12, 32).Skip(500)).ToArray() }) {
                StreamParser parser; var blocks = Parse(Join(bad, Frame(1, 32, 32), Frame(32, 32, 64)), 17, out parser);
                Check(blocks.Count == 2 && blocks[0].ChannelCount == 1 && blocks[1].ChannelCount == 32 && parser.CrcErrors > 0, "recovery lost valid frame");
            }
        });
        test("CH timeout flush preserves a genuine split frame until its remaining bytes arrive", delegate {
            var b = Frame(64, 32); var parser = new StreamParser(); var blocks = new List<CurrentBlock>();
            parser.Feed(b, 0, 800, blocks.Add); parser.Flush(blocks.Add); Check(parser.BufferedBytes == 800 && blocks.Count == 0, "partial frame lost on timeout");
            parser.Feed(b, 800, b.Length - 800, blocks.Add); Check(blocks.Count == 1 && parser.CrcErrors == 0, "split frame rejected");
        });
        test("CH max frame fits bounded parser and payload magic cannot hijack its boundary", delegate {
            var b = Frame(64, 256); var inner = Frame(1, 7); Buffer.BlockCopy(inner, 0, b, 100, inner.Length); WireProtocol.PutU32(b, 12, WireProtocol.FrameCrc(b));
            StreamParser parser; var blocks = Parse(b, 31, out parser);
            Check(b.Length == WireProtocol.MaxFrameBytes && blocks.Count == 1 && blocks[0].ChannelCount == 64 && parser.CrcErrors == 0, "max frame/payload header");
        });
        test("CH raw storage includes high indexes and layout changes break curves without inventing gaps", delegate {
            StreamParser parser; var blocks = Parse(Golden, 23, out parser); var sequence = new StreamSequenceTracker(20000); int previous = 0, segment = 0;
            foreach (var block in blocks) {
                var values = sequence.Decode(block); Check(values[0].Channels == block.ChannelCount && values[0].BreakBefore && values[0].Segment > segment, "layout segment missing");
                segment = values[0].Segment; previous += values.Length;
                for (int i = 0; i < values.Length; i++) for (int c = 0; c < block.ChannelCount; c++) Check(values[i].Value(c) == block.Values[i * block.ChannelCount + c], "raw sample remapped");
                Check(float.IsNaN(values[0].Value(block.ChannelCount)), "missing CH fabricated");
            }
            Check(previous == 213 && sequence.MissingSamples == 0, "contiguous layout changes reported as lost samples");
        });
        test("CH generic CSV exports all fields, pads absent channels and retains layout identity", delegate {
            string directory = Path.Combine(Path.GetTempPath(), "DynamicCH_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
            try {
                string bin = Path.Combine(directory, "wire.bin"), csv = Path.Combine(directory, "wire.csv"); File.WriteAllBytes(bin, Golden);
                var parser = CsvData.ConvertBin(bin, csv, 20000); var lines = File.ReadAllLines(csv); string[] first = lines[1].Split(','), last = lines[213].Split(',');
                Check(parser.Samples == 213 && lines.Length == 214 && lines[0].Split(',').Length == 73 && lines[0].EndsWith(",CH63"), "dynamic header/rows");
                Check(first[9] == "1000" && first[10] == "" && first[72] == "" && last[6] == "64" && last[72] == "64633.875", "dynamic CSV values");
            } finally { Directory.Delete(directory, true); }
        });
        test("CH selected-channel decimation keeps a high-index impulse without NaN from another channel", delegate {
            var block = new CurrentBlock(2000, 12, FrameKind.Fast) { Version = 4 };
            for (int i = 0; i < 2000; i++) block.Values[i * 12] = float.NaN;
            block.Values[1000 * 12 + 11] = 999;
            var history = new CurrentHistory(3000); history.Add(new SequenceTracker(20000).Decode(block));
            Check(history.PlotSnapshot(0, .1, 100, 11).Any(delegate(CurrentSample s) { return s.Value(11) == 999; }), "high CH peak lost");
        });
        test("CH table detects count changes and never retains physical labels", delegate {
            using (var view = new UsartView()) {
                Feed(view.Receiver, Frame(12, 32)); typeof(UsartView).GetMethod("UpdateTableColumns", Hidden).Invoke(view, new object[] { view.Receiver.Stats() });
                var grid = (DataGridView)typeof(UsartView).GetField("table", Hidden).GetValue(view);
                Check(grid.Columns.Count == 16 && grid.Columns[14].HeaderText == "CH11", "12-channel table");
                Feed(view.Receiver, Frame(1, 32, 32)); typeof(UsartView).GetMethod("UpdateTableColumns", Hidden).Invoke(view, new object[] { view.Receiver.Stats() });
                Check(grid.Columns.Count == 5 && grid.Columns[3].HeaderText == "CH0", "one-channel shrink");
            }
        });
        test("CH catalog starts blank, supports high indexes and preserves frozen bindings across a smaller layout", delegate {
            using (var view = new UsartView()) {
                var scope = view.Curves; var signal = new ScopeChannel(FrameKind.Fast, 11);
                Check(scope.Windows.Count == 0 && scope.BeginChannelDrag(signal) == null, "unseen signal present");
                Feed(view.Receiver, Frame(12, 32)); scope.RefreshData();
                Check(scope.Browser.Count(FrameKind.Fast) == 12 && scope.Windows.Count == 0, "auto-created charts");
                var first = scope.BindChannel(signal, null, Point.Empty);
                scope.BindChannel(signal, first, Point.Empty);
                Check(first.Chart.Series.Count == 1 && first.Chart.Series[0].Samples.Last().Value(11) == 11003.875f, "duplicate or remapped CH11");
                scope.SetPaused(true); Feed(view.Receiver, Frame(1, 32, 32)); scope.RefreshData();
                Check(scope.Browser.Count(FrameKind.Fast) == 12 && first.Chart.Series[0].Available, "pause mixed in live schema");
                scope.SetPaused(false);
                Check(scope.Browser.Count(FrameKind.Fast) == 1 && scope.Windows.Count == 1 && !first.Chart.Series[0].Available &&
                    scope.BeginChannelDrag(signal) == null, "missing live channel was rebound");
                Feed(view.Receiver, Frame(12, 32, 64)); scope.RefreshData();
                Check(first.Chart.Series[0].Available && first.Chart.Series[0].Samples.Last().Value(11) == 11003.875f, "returning channel failed");
                scope.ClearLayout();
                Check(scope.Windows.Count == 0 && scope.Browser.Count(FrameKind.Fast) == 12 && view.Receiver.AllCacheSnapshot().Length == 96, "layout clear erased data");
            }
        });
        test("CH flat list starts one drag from the signal label or value and ignores right-click", delegate {
            using (var browser = new ChannelBrowser()) {
                browser.Size = new Size(180, 480); browser.CreateControl();
                browser.UpdateGroup(FrameKind.Fast, 9, null);
                var tree = (TreeView)browser.Controls.Find("UsartSignals", true)[0];
                var sent = new List<ScopeChannel>();
                browser.DragSignal += delegate(ScopeChannel key, Control source) { Check(source == tree, "wrong drag origin"); sent.Add(key); };
                Check(tree.Nodes.Count == 9 && tree.Nodes[0].Tag is ScopeChannel && tree.Nodes[0].Nodes.Count == 0, "PCUR group remains");
                var node = tree.Nodes[8];
                var nativeDrag = typeof(TreeView).GetMethod("OnItemDrag", Hidden);
                nativeDrag.Invoke(tree, new object[] { new ItemDragEventArgs(MouseButtons.Right, node) });
                Check(sent.Count == 0, "right-click produced a drag");
                var bounds = node.Bounds; int y = bounds.Top + bounds.Height / 2;
                var down = typeof(Control).GetMethod("OnMouseDown", Hidden);
                down.Invoke(tree, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bounds.Left + 2, y, 0) });
                nativeDrag.Invoke(tree, new object[] { new ItemDragEventArgs(MouseButtons.Left, node) });
                nativeDrag.Invoke(tree, new object[] { new ItemDragEventArgs(MouseButtons.Left, node) });
                int valueX = tree.ClientSize.Width - 12;
                down.Invoke(tree, new object[] { new MouseEventArgs(MouseButtons.Left, 1, valueX, y, 0) });
                typeof(Control).GetMethod("OnMouseMove", Hidden).Invoke(tree, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 0, valueX - SystemInformation.DragSize.Width - 2, y, 0) });
                Check(sent.Count == 2 && sent.All(key => key.Equals(new ScopeChannel(FrameKind.Fast, 8))), "label/value resolved the wrong channel");
            }
        });
        test("CH scope exposes a flat PCUR catalog and preserves legacy frame data for table and recording", delegate {
            using (var view = new UsartView()) {
                Feed(view.Receiver, File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "layered-float32-v1.bin")));
                var scope = view.Curves; scope.RefreshData();
                Check(scope.Browser.Count(FrameKind.Fast) == 6 && scope.Browser.Count(FrameKind.Medium) == 0 &&
                    scope.Browser.Count(FrameKind.Slow) == 0 && scope.BeginChannelDrag(new ScopeChannel(FrameKind.Medium, 0)) == null, "legacy groups remain in CH scope");
                Check(view.Receiver.RecentFrame(FrameKind.Medium, 1)[0].Value(4) == 211.75f, "legacy data lost");
                var fast = new ScopeChannel(FrameKind.Fast, 0);
                var first = scope.BindChannel(fast, null, Point.Empty);
                scope.BindChannel(new ScopeChannel(FrameKind.Fast, 1), first, Point.Empty);
                scope.BindChannel(new ScopeChannel(FrameKind.Fast, 5), first, Point.Empty);
                first.Chart.FollowTime = false; first.Chart.View.X = new PlotAxisRange(.002, .006);
                var other = scope.BindChannel(fast, null, Point.Empty);
                Check(other.Chart.FollowTime && other.Chart.View.X.Span == other.DefaultSeconds, "new chart lost its independent default");
                first.RestoreDefault();
                scope.Fit(); var lines = first.Chart.Series;
                Check(lines.Count == 3 && other.Chart.Series.Count == 1 && lines[0].Samples.Last().Value(0) == -7.25f &&
                    lines[1].Samples.Last().Value(1) == -6.25f && lines[2].Samples.Last().Value(5) == -2.25f, "cross-channel sample mixup");
                Check(first.Chart.View.Y.Minimum <= -15 && first.Chart.View.Y.Maximum >= -2.25 &&
                    other.Chart.View.Y.Maximum < 10, "auto Y fit must span all and only the plot's bindings");
            }
        });
        test("CH active-layout bandwidth uses latest frame rather than an old smaller average", delegate {
            StreamParser parser; Parse(Join(Frame(1, 32), Frame(12, 32, 32)), 31, out parser);
            Check(parser.ExpectedBytesPerSecond(20000) == (16 + 12 * 32 * 4) * 625, "layout bandwidth lagged behind");
        });
        test("CH 64-channel parser has capacity above equivalent real-time throughput", delegate {
            var frame = Frame(64, 32); var parser = new StreamParser(); var sequence = new StreamSequenceTracker(20000); var watch = Stopwatch.StartNew();
            for (uint index = 0; index < 40000; index += 32) { WireProtocol.PutU32(frame, 4, index); WireProtocol.PutU32(frame, 12, WireProtocol.FrameCrc(frame)); parser.Feed(frame, 0, frame.Length, delegate(CurrentBlock b) { sequence.Decode(b); }); }
            Check(parser.Samples == 40000 && parser.CrcErrors == 0 && sequence.MissingSamples == 0 && watch.Elapsed.TotalSeconds < 2, "generic parser cannot keep up");
            Console.WriteLine("  generic64 equivalent 2s parsed in " + watch.Elapsed.TotalSeconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "s; hardware line capacity not implied");
        });
    }
}
