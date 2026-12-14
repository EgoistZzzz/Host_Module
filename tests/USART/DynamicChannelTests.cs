using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using MotorHost.Usart;

public static class DynamicChannelTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static byte[] Frame(int channels, int rows)
    { return WireProtocol.EncodeFrames(rows, channels, delegate(int row, int channel) { return channel * 1000 + row * .125f; }); }

    static void Feed(Receiver receiver, byte[] bytes)
    { typeof(Receiver).GetMethod("Feed", Hidden).Invoke(receiver, new object[] { bytes, bytes.Length }); }

    public static void Run(Action<string, Action> test)
    {
        test("JustFloat independent byte vectors preserve sign, little endian and channel count across every read split", delegate {
            byte[] data = { 0,0,0x80,0x3f, 0,0,0x20,0xc0, 0,0,0x80,0x7f,
                            0,0,0x80,0x40, 0,0,0x80,0x7f };
            for (int split = 0; split <= data.Length; split++)
            {
                var p = new StreamParser(); var blocks = new List<SampleBlock>();
                p.Feed(data, 0, split, blocks.Add); p.Feed(data, split, data.Length - split, blocks.Add);
                Check(blocks.Count == 2 && blocks[0].Values.SequenceEqual(new[] { 1f, -2.5f }) &&
                    blocks[1].ChannelCount == 1 && blocks[1].FirstIndex == 1 && blocks[1].Values[0] == 4, "wrong frame");
                Check(p.ValidBytes == data.Length && p.NoiseBytes == 0 && p.Samples == 2, "wrong stats");
            }
        });
        test("JustFloat keeps a split frame and recovers after oversized, misaligned and truncated data", delegate {
            var p = new StreamParser(); var blocks = new List<SampleBlock>();
            byte[] good = Frame(7, 1), tail = { 0, 0, 0x80, 0x7f };
            byte[] bad = Enumerable.Repeat((byte)0x55, 10000).Concat(tail).Concat(new byte[] { 0x01 }).Concat(tail).ToArray();
            p.Feed(bad, 0, bad.Length, blocks.Add);
            p.Feed(good, 0, good.Length - 1, blocks.Add);
            Check(p.BufferedBytes == good.Length - 1 && blocks.Count == 0, "incomplete frame emitted");
            p.Feed(good, good.Length - 1, 1, blocks.Add);
            p.Feed(good, 0, good.Length - 1, blocks.Add); p.Complete();
            Check(blocks.Count == 1 && blocks[0].BreakBefore && p.InvalidPayloads == 3 && p.NoiseBytes == bad.Length + good.Length - 1, "recovery");
        });
        test("JustFloat firmware layouts use 32/60 bytes, with nominal sample time independent of baud", delegate {
            using (var r = new Receiver())
            {
                Feed(r, Frame(7, 2));
                Feed(r, Frame(14, 2));
                Check(r.Stats().Samples == 4 && r.Stats().Channels == 14 && r.Stats().ValidBytes == 184, "layout or stats");
                var cache = r.CacheSnapshot();
                Check(cache[2].BreakBefore && Math.Abs(cache[1].Seconds - cache[0].Seconds - .00005) < 1e-12, "nominal time or gap");
                Check(r.Stats().Summary().Contains("wire_sequence=none"), "device sequence invented");
            }
        });
        test("JustFloat recording converts all rows to CSV without fabricating unavailable columns", delegate {
            string dir = Path.Combine(Path.GetTempPath(), "JustFloat_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try {
                string bin = Path.Combine(dir, "test.bin"), csv = Path.Combine(dir, "test.csv");
                byte[] bytes = Frame(1, 1).Concat(Frame(14, 2)).ToArray();
                using (var recorder = new RawRecorder(bin, "protocol=JustFloat")) { recorder.Add(bytes, bytes.Length); recorder.Finish(""); }
                Check(File.ReadAllBytes(bin).SequenceEqual(bytes), "raw data differs");
                var result = CsvData.ConvertBin(bin, csv, 3000);
                string[] rows = File.ReadAllLines(csv);
                Check(result.Samples == 3 && rows.Length == 4 && rows[0].EndsWith("CH13") && rows[1].EndsWith(",") &&
                    rows[3].EndsWith("13000.125") && rows[2].Contains(",0.00033333,"), "CSV or timing");
            } finally { File.Delete(Path.Combine(dir, "test.bin")); File.Delete(Path.Combine(dir, "test.bin.meta.txt")); File.Delete(Path.Combine(dir, "test.csv")); Directory.Delete(dir); }
        });
        test("previous protocol captures are rejected without replacing recordings", delegate {
            string input = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "pcur-no-version.bin");
            string output = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
            bool rejected = false;
            try { CsvData.ConvertBin(input, output, 20000); }
            catch (InvalidDataException) { rejected = true; }
            finally { if (File.Exists(output)) File.Delete(output); }
            Check(rejected, "legacy recording was accepted as JustFloat");
        });
        test("CSV recording drains short batches and converts dynamic channels to MAT and JustFloat BIN", delegate {
            string directory = Path.Combine(Path.GetTempPath(), "HostCsv_" + Guid.NewGuid().ToString("N"));
            try
            {
                string csv = StagedUsartCapture.NewPath(directory, true);
                using (var recording = new CsvRecorder(csv, "nominal_sample_rate=100", false))
                {
                    recording.Add(new[] {
                        new SignalSample { Index = 20, Seconds = 1.25, ChannelCount = 2, RawValues = new[] { 2.5f, -3f } },
                        new SignalSample { Index = 22, Seconds = 1.27, ChannelCount = 1, RawValues = new[] { -8f } }
                    });
                    Check(!StagedUsartCapture.IsCompleteRecording(csv), "active CSV listed as complete");
                    recording.Finish("");
                    Check(recording.Error == null && recording.Dropped == 0 && recording.Written == new FileInfo(csv).Length, "short CSV batch not flushed");
                }
                var samples = StagedUsartCapture.ReadSnapshot(csv).ToArray();
                Check(StagedUsartCapture.IsCompleteRecording(csv) && samples.Length == 2 && samples[1].BreakBefore &&
                    samples[1].Channels == 1 && Math.Abs(samples[1].Seconds - .02) < 1e-9 && samples[0].Value(1) == -3, "recorded CSV samples changed");

                string bin = Path.Combine(directory, "capture.bin"), mat = Path.Combine(directory, "capture.mat");
                CaptureConversion.ConvertCsv(csv, bin, 20000);
                var expected = WireProtocol.EncodeFrames(1, 2, delegate(int i, int c) { return c == 0 ? 2.5f : -3f; })
                    .Concat(WireProtocol.EncodeFrames(1, 1, delegate { return -8f; }));
                Check(File.ReadAllBytes(bin).SequenceEqual(expected) && StagedUsartCapture.NominalRate(bin) == 100,
                    "rebuilt BIN or nominal rate changed");
                CaptureConversion.ConvertCsv(csv, mat, 20000);
                var replay = StagedUsartCapture.ReadSnapshot(mat).ToArray();
                Check(replay.Length == 2 && replay[1].BreakBefore && replay[1].Channels == 1 &&
                    Math.Abs(replay[1].Seconds - .02) < 1e-9 && replay[0].Value(1) == -3 && replay[1].Value(0) == -8, "MAT replay changed");
                using (var reader = new BinaryReader(File.OpenRead(mat)))
                {
                    reader.BaseStream.Position = 126;
                    Check(reader.ReadByte() == 'I' && reader.ReadByte() == 'M' && reader.ReadInt32() == 14, "MAT header invalid");
                }

                string invalid = Path.Combine(directory, "invalid.csv"), rejected = Path.Combine(directory, "invalid.mat");
                File.WriteAllText(invalid, "nominal_elapsed_s,channel_count,CH0\n0,1,1\n1,1,bad\n");
                bool threw = false;
                try { CaptureConversion.ConvertCsv(invalid, rejected, 100); } catch (InvalidDataException) { threw = true; }
                Check(threw && !File.Exists(rejected) && Directory.GetFiles(directory, "*.partial").Length == 0, "invalid conversion left a partial export");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                    Directory.Delete(directory);
                }
            }
        });
        test("deleting a staged capture removes only the completed source and its metadata", delegate {
            string directory = Path.Combine(Path.GetTempPath(), "HostDelete_" + Guid.NewGuid().ToString("N"));
            string staging = Path.Combine(directory, "staged");
            try
            {
                string input = StagedUsartCapture.NewPath(staging, true);
                using (var recorder = new CsvRecorder(input, "nominal_sample_rate=100", false))
                {
                    bool protectedRecording = false;
                    try { StagedUsartCapture.Delete(staging, input); } catch (IOException) { protectedRecording = true; }
                    Check(protectedRecording && File.Exists(input) && File.Exists(input + ".meta.txt"), "deletion reached an active recording");
                    recorder.Finish("");
                }
                string export = Path.Combine(directory, Path.GetFileName(input));
                StagedUsartCapture.ExportCopy(input, export);
                bool protectedExport = false;
                try { StagedUsartCapture.Delete(staging, export); } catch (ArgumentException) { protectedExport = true; }
                var neighbor = StagedUsartCapture.NewPath(staging, false);
                File.WriteAllText(neighbor, "keep");
                StagedUsartCapture.Delete(staging, input);
                Check(protectedExport && File.Exists(export) && File.Exists(export + ".meta.txt") && File.Exists(neighbor),
                    "deletion reached an export or neighboring file");
                Check(!File.Exists(input) && !File.Exists(input + ".meta.txt"), "staged capture or metadata remained");
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    foreach (string file in Directory.GetFiles(staging)) File.Delete(file);
                    Directory.Delete(staging);
                }
                if (Directory.Exists(directory))
                {
                    foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                    Directory.Delete(directory);
                }
            }
        });
        test("staged snapshot and recording remain independently previewable and export their original contents", delegate {
            string directory = Path.Combine(Path.GetTempPath(), "HostStage_" + Guid.NewGuid().ToString("N"));
            try
            {
                string csv = StagedUsartCapture.NewPath(directory, false);
                StagedUsartCapture.SaveSnapshot(csv, new[] {
                    new SignalSample { Seconds = 4, Index = 80, ChannelCount = 2, RawValues = new[] { 1.25f, float.NaN } },
                    new SignalSample { Seconds = 4.125, Index = 81, ChannelCount = 2, RawValues = new[] { -3f, 7f }, BreakBefore = true }
                });
                using (var view = new Receiver())
                {
                    view.StartCapturePreview(csv, 8);
                    Check(System.Threading.SpinWait.SpinUntil(delegate { return !view.Stats().Running; }, 4000), "snapshot preview stalled");
                    var data = view.CacheSnapshot();
                    Check(view.Stats().Error == null && data.Length == 2 && data[0].Seconds == 0 && data[1].Seconds == .125 &&
                        data[1].BreakBefore && float.IsNaN(data[0].Value(1)) && data[1].Value(1) == 7f, "snapshot data changed after reading");
                }

                string raw = Path.ChangeExtension(StagedUsartCapture.NewPath(directory, true), ".bin");
                byte[] bytes = WireProtocol.EncodeFrames(4, 2, delegate(int i, int c) { return i + c; });
                using (var recording = new RawRecorder(raw, "protocol=JustFloat\r\nnominal_sample_rate=100"))
                {
                    recording.Add(bytes, bytes.Length);
                    Check(!StagedUsartCapture.IsCompleteRecording(raw), "incomplete recording appeared in the staged list");
                    using (var metadataReader = new FileStream(raw + ".meta.txt", FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        recording.Finish("");
                        Check(recording.Error == null, "publishing completed metadata raced with a staging-list read");
                    }
                }
                Check(StagedUsartCapture.IsCompleteRecording(raw) && StagedUsartCapture.NominalRate(raw) == 100, "completed recording metadata was not recognized");
                string copy = Path.Combine(directory, "export.bin");
                StagedUsartCapture.ExportCopy(raw, copy);
                Check(File.ReadAllBytes(copy).SequenceEqual(bytes) && File.ReadAllBytes(raw).SequenceEqual(bytes) &&
                    File.ReadAllText(copy + ".meta.txt") == File.ReadAllText(raw + ".meta.txt"), "export lost recording or metadata");
                using (var view = new Receiver())
                {
                    view.StartCapturePreview(raw, StagedUsartCapture.NominalRate(raw));
                    Check(System.Threading.SpinWait.SpinUntil(delegate { return !view.Stats().Running; }, 4000), "raw preview stalled");
                    var data = view.CacheSnapshot();
                    Check(view.Stats().Error == null && data.Length == 4 && data[3].Value(1) == 4 &&
                        Math.Abs(data[3].Seconds - .03) < 1e-12, "raw preview did not use recorded sample timing");
                }
            }
            finally
            {
                foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
                Directory.Delete(directory);
            }
        });
        test("JustFloat max-channel decoder and sample cache sustain full-rate input", delegate {
            var watch = Stopwatch.StartNew(); var parser = new StreamParser(); var sequence = new SampleTimeline(20000);
            var history = new SignalHistory(); var bytes = Frame(64, 32);
            for (int group = 0; group < 1250; group++)
                parser.Feed(bytes, 0, bytes.Length, delegate(SampleBlock b) { history.Add(sequence.Decode(b)); });
            Check(parser.Samples == 40000 && parser.BufferedBytes == 0 && watch.Elapsed.TotalSeconds < 2, "cannot sustain 20k rows/s");
        });
        test("CH selected-channel decimation keeps a high-index impulse without NaN from another channel", delegate {
            var block = new SampleBlock(2000, 12);
            for (int i = 0; i < 2000; i++) block.Values[i * 12] = float.NaN;
            block.Values[1000 * 12 + 11] = 999;
            var history = new SignalHistory(3000); history.Add(new SampleTimeline(20000).Decode(block));
            Check(history.PlotSnapshot(0, .1, 100, 11).Any(delegate(SignalSample s) { return s.Value(11) == 999; }), "high CH peak lost");
        });
        test("CH table detects count changes and never retains physical labels", delegate {
            using (var view = new UsartView()) {
                Feed(view.Receiver, Frame(12, 32)); typeof(UsartView).GetMethod("UpdateTableColumns", Hidden).Invoke(view, new object[] { view.Receiver.Stats() });
                var grid = (DataGridView)typeof(UsartView).GetField("table", Hidden).GetValue(view);
                Check(grid.Columns.Count == 16 && grid.Columns[14].HeaderText == "CH11", "12-channel table");
                Feed(view.Receiver, Frame(1, 32)); typeof(UsartView).GetMethod("UpdateTableColumns", Hidden).Invoke(view, new object[] { view.Receiver.Stats() });
                Check(grid.Columns.Count == 5 && grid.Columns[3].HeaderText == "CH0", "one-channel shrink");
            }
        });
        test("CH catalog starts blank, supports high indexes and preserves frozen bindings across a smaller layout", delegate {
            using (var view = new UsartView()) {
                var scope = view.Curves; var signal = new ScopeChannel(11);
                Check(scope.Windows.Count == 0 && scope.BeginChannelDrag(signal) == null, "unseen signal present");
                Feed(view.Receiver, Frame(12, 32)); scope.RefreshData();
                Check(scope.Browser.Count == 12 && scope.Windows.Count == 0, "auto-created charts");
                var first = scope.BindChannel(signal, null, Point.Empty);
                scope.BindChannel(signal, first, Point.Empty);
                Check(first.Chart.Series.Count == 1 && first.Chart.Series[0].Samples.Last().Value(11) == 11003.875f, "duplicate or remapped CH11");
                scope.SetPaused(true); Feed(view.Receiver, Frame(1, 32)); scope.RefreshData();
                Check(scope.Browser.Count == 12 && first.Chart.Series[0].Available, "pause mixed in live schema");
                scope.SetPaused(false);
                Check(scope.Browser.Count == 1 && scope.Windows.Count == 1 && !first.Chart.Series[0].Available &&
                    scope.BeginChannelDrag(signal) == null, "missing live channel was rebound");
                Feed(view.Receiver, Frame(12, 32)); scope.RefreshData();
                Check(first.Chart.Series[0].Available && first.Chart.Series[0].Samples.Last().Value(11) == 11003.875f, "returning channel failed");
                scope.ClearLayout();
                Check(scope.Windows.Count == 0 && scope.Browser.Count == 12 && view.Receiver.CacheSnapshot().Length == 96, "layout clear erased data");
            }
        });
        test("CH refresh redraws changed numeric cells only and preserves the selected channel", delegate {
            using (var browser = new ChannelBrowser()) {
                browser.Size = new Size(220, 430);
                browser.CreateControl();
                var tree = (TreeView)browser.Controls.Find("UsartSignals", true)[0];
                Check(tree.Handle != IntPtr.Zero, "native channel tree unavailable");
                var sample = new SignalSample { ChannelCount = 7, RawValues = new float[7] };
                browser.UpdateGroup(7, sample);
                tree.SelectedNode = tree.Nodes[6];
                var selected = tree.SelectedNode;
                var areas = new List<Rectangle>();
                tree.Invalidated += delegate(object sender, InvalidateEventArgs e) { areas.Add(e.InvalidRect); };
                for (int refresh = 0; refresh < 12; refresh++) browser.UpdateGroup(7, sample);
                Check(areas.Count == 0, "unchanged or paused USART data redraws the channel list");

                sample.RawValues = new[] { 0f, 0f, 0f, 0f, 0f, 0f, 1.234561f };
                browser.UpdateGroup(7, sample);
                Rectangle row = selected.Bounds;
                Check(areas.Count == 1 && areas[0].Top == row.Top && areas[0].Height == row.Height && areas[0].Left > row.Right,
                    "changed sample redraws outside its numeric cell");

                areas.Clear();
                sample.RawValues = new[] { 0f, 0f, 0f, 0f, 0f, 0f, 1.234562f };
                browser.UpdateGroup(7, sample);
                Check(areas.Count == 0 && tree.SelectedNode == selected, "equivalent text repaints or loses selection");
                browser.UpdateGroup(2, null);
                Check(tree.Nodes.Count == 2, "channel count changes no longer update the list");
            }
        });
        test("CH flat list starts one drag from the signal label or value and ignores right-click", delegate {
            using (var browser = new ChannelBrowser()) {
                browser.Size = new Size(180, 480); browser.CreateControl();
                browser.UpdateGroup(9, null);
                var tree = (TreeView)browser.Controls.Find("UsartSignals", true)[0];
                var sent = new List<ScopeChannel>();
                browser.DragSignal += delegate(ScopeChannel key, Control source) { Check(source == tree, "wrong drag origin"); sent.Add(key); };
                Check(tree.Nodes.Count == 9 && tree.Nodes[0].Tag is ScopeChannel && tree.Nodes[0].Nodes.Count == 0, "unexpected protocol group");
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
                Check(sent.Count == 2 && sent.All(key => key.Equals(new ScopeChannel(8))), "label/value resolved the wrong channel");
            }
        });
    }
}
