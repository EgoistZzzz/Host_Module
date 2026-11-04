using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using PhaseCurrentHost;

public static class DslogicTests
{
    static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    static byte[] Frames(int count)
    {
        var bytes = new List<byte>();
        for (int j = 0; j < count; j++) bytes.AddRange(WireProtocol.EncodeLegacy((uint)(j * 32), delegate(int i, int c) { return (float)(i * .25 + c * 2 - 5); }));
        return bytes.ToArray();
    }
    static byte[] CurrentSevenFrames(int count)
    {
        var stream = new List<byte>();
        for (int block = 0; block < count; block++) {
            var frame = new byte[911]; frame[0] = 80; frame[1] = 67; frame[2] = 85; frame[3] = 82;
            WireProtocol.PutU32(frame, 4, (uint)(block * 32)); frame[8] = 32; frame[10] = 7;
            for (int row = 0; row < 32; row++) for (int channel = 0; channel < 7; channel++)
                Buffer.BlockCopy(BitConverter.GetBytes((float)(channel * 10 + row * .25 - 5)), 0, frame, 15 + (row * 7 + channel) * 4, 4);
            WireProtocol.PutU32(frame, 11, WireProtocol.CurrentFrameCrc(frame, frame.Length)); stream.AddRange(frame);
        }
        return stream.ToArray();
    }
    // Independent waveform generator: map every physical sample to the source bit.
    public static byte[] Wave(byte[] bytes, long sampleRate, double baud, bool invert, int badStop, out long valid)
    {
        var bits = new List<bool>(); for (int i = 0; i < 5; i++) bits.Add(true);
        for (int j = 0; j < bytes.Length; j++) {
            bits.Add(false); for (int b = 0; b < 8; b++) bits.Add((bytes[j] & 1 << b) != 0);
            bits.Add(j != badStop);
        }
        for (int i = 0; i < 5; i++) bits.Add(true);
        valid = (long)Math.Ceiling(bits.Count * (double)sampleRate / baud);
        byte[] packed = new byte[(valid + 7) / 8];
        for (long n = 0; n < valid; n++) {
            int bit = (int)Math.Min(bits.Count - 1, n * (double)baud / sampleRate);
            if (bits[bit] != invert) packed[n >> 3] |= (byte)(1 << (int)(n & 7));
        }
        return packed;
    }
    static byte[] Decode(byte[] packed, long valid, int chunk, long rate, int baud, bool invert, out LogicUartDecoder decoder)
    {
        decoder = new LogicUartDecoder(rate, baud, invert); var bytes = new List<byte>();
        for (int offset = 0; offset < packed.Length; offset += chunk) {
            int count = Math.Min(chunk, packed.Length - offset); byte[] part = new byte[count]; Buffer.BlockCopy(packed, offset, part, 0, count);
            long samples = Math.Min(count * 8L, valid - offset * 8L);
            decoder.Feed(part, count, samples, delegate(byte[] b, int n) { for (int i = 0; i < n; i++) bytes.Add(b[i]); });
        }
        return bytes.ToArray();
    }
    public static void WriteDsl(string path, byte[] packed, long valid, string rate, int channel)
    {
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create)) {
            using (var writer = new StreamWriter(archive.CreateEntry("header").Open(), new UTF8Encoding(false)))
                writer.Write("[header]\nsamplerate = " + rate + "\ntotal samples = " + valid + "\ntotal blocks = 2\ntotal probes = 1\n");
            int split = packed.Length / 2;
            using (var stream = archive.CreateEntry("L-" + channel + "/0").Open()) stream.Write(packed, 0, split);
            using (var stream = archive.CreateEntry("L-" + channel + "/1").Open()) stream.Write(packed, split, packed.Length - split);
        }
    }
    public static int Run()
    {
        int passed = 0; Action<string, Action> test = delegate(string name, Action run) { run(); passed++; Console.WriteLine("PASS DSLogic " + name); };
        test("UART 10M decodes all 256 byte values across every small chunk size", delegate {
            byte[] bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(); long valid;
            byte[] wave = Wave(bytes, 100000000, 10000000, false, -1, out valid);
            for (int chunk = 1; chunk < 40; chunk++) { LogicUartDecoder decoder; var decoded = Decode(wave, valid, chunk, 100000000, 10000000, false, out decoder);
                Check(bytes.SequenceEqual(decoded) && decoder.FramingErrors == 0 && decoder.Samples == valid, "UART chunk boundary " + chunk); }
        });
        test("fractional samples/bit at 3M and independent 15M/250MS clock decode exactly", delegate {
            foreach (int baud in new[] { 3000000, 10000000, 15000000 }) {
                long rate = baud == 15000000 ? 250000000 : 100000000, valid; byte[] bytes = Frames(2);
                var wave = Wave(bytes, rate, baud, false, -1, out valid); LogicUartDecoder decoder;
                Check(bytes.SequenceEqual(Decode(wave, valid, 17, rate, baud, false, out decoder)), "fractional baud " + baud);
            }
        });
        test("inverted line is explicitly selected and trailing padded bits are excluded", delegate {
            byte[] bytes = Frames(1); long valid; var wave = Wave(bytes, 100000000, 10000000, true, -1, out valid); LogicUartDecoder decoder;
            Check(bytes.SequenceEqual(Decode(wave, valid, 3, 100000000, 10000000, true, out decoder)), "inversion");
            Check(decoder.Samples == valid, "padding treated as samples");
        });
        test("constant input reports actual levels without inventing UART bytes", delegate {
            foreach (byte level in new byte[] { 0, 255 }) { LogicUartDecoder decoder;
                byte[] bytes = Decode(Enumerable.Repeat(level, 10000).ToArray(), 80000, 777, 100000000, 10000000, false, out decoder);
                Check(bytes.Length == 0 && decoder.SawHigh == (level == 255) && decoder.SawLow == (level == 0), "static line"); }
        });
        test("bad stop bits are rejected and glitches are counted", delegate {
            long valid; byte[] bytes = { 0x55, 0xAA, 0x12, 0x34 }; var wave = Wave(bytes, 100000000, 10000000, false, 0, out valid); LogicUartDecoder decoder;
            Decode(wave, valid, 1, 100000000, 10000000, false, out decoder); Check(decoder.FramingErrors > 0, "invalid stop accepted");
            byte[] glitch = Enumerable.Repeat((byte)255, 80).ToArray(); glitch[10] &= 254;
            var decoded = Decode(glitch, glitch.Length * 8, 1, 100000000, 10000000, false, out decoder);
            Check(decoded.Length == 0 && decoder.FalseStarts > 0, "short glitch emitted byte");
        });
        test("undersampling and invalid channels/rates fail before opening USB", delegate {
            foreach (long rate in new[] { 0L, 1000000L, 79999999L }) { bool bad = false; try { new LogicUartDecoder(rate, 10000000, false); } catch (ArgumentException) { bad = true; } Check(bad, "undersampling accepted"); }
            bool rejected = false; using (var receiver = new Receiver()) { try { receiver.StartDslogic(new DslogicSettings { Channel = 16 }, 20000); } catch (ArgumentException) { rejected = true; } }
            Check(rejected, "invalid channel");
        });
        test("logic waveform feeds real PCUR CRC parser with exact float values", delegate {
            long valid; var bytes = Frames(4); var wave = Wave(bytes, 100000000, 10000000, false, -1, out valid); LogicUartDecoder decoder;
            var decoded = Decode(wave, valid, 131, 100000000, 10000000, false, out decoder);
            var parser = new StreamParser(); var blocks = new List<CurrentBlock>(); parser.Feed(decoded, 0, decoded.Length, blocks.Add);
            Check(parser.Blocks == 4 && parser.Samples == 128 && parser.CrcErrors == 0 && blocks[0].Values[1] == -3, "PCUR values/CRC");
        });
        test("bad CRC from a logic trace is discarded and later frames recover", delegate {
            byte[] bytes = Frames(3); bytes[416] ^= 1; long valid; var wave = Wave(bytes, 100000000, 10000000, false, -1, out valid); LogicUartDecoder decoder;
            var decoded = Decode(wave, valid, 113, 100000000, 10000000, false, out decoder);
            var parser = new StreamParser(); parser.Feed(decoded, 0, decoded.Length, delegate { });
            Check(parser.Blocks == 2 && parser.CrcErrors == 1 && parser.Samples == 64, "CRC was relaxed");
        });
        test("baud correction uses current GD32 divider rounding for 16x and 8x", delegate {
            var correction = UartBaudSettings.Current125P();
            Check(Math.Abs(correction.Resolve(12000000) - 200000000.0 / 17) < .000001, "16x 12M divider");
            correction.Oversampling = 8;
            Check(correction.Resolve(12000000) == 12500000, "8x 12M library rounding");
            Check(Math.Abs(correction.Resolve(15000000) - 200000000.0 / 13) < .000001, "8x 15M divider");
            Check(new UartBaudSettings().Resolve(12000000) == 12000000, "generic/old traces must remain nominal");
        });
        test("invalid MCU divider and manual baud are rejected before capture", delegate {
            foreach (var options in new[] {
                UartBaudSettings.Current125P(),
                new UartBaudSettings { Mode = UartBaudMode.Gd32Divider, Oversampling = 12 },
                new UartBaudSettings { Mode = UartBaudMode.Gd32Divider, ClockHz = 0 },
                new UartBaudSettings { Mode = UartBaudMode.Manual, ManualBaud = double.NaN },
                new UartBaudSettings { Mode = UartBaudMode.Manual, ManualBaud = double.PositiveInfinity },
                new UartBaudSettings { Mode = UartBaudMode.Manual, ManualBaud = 50000001 } }) {
                bool bad = false; try { options.Resolve(15000000); } catch (ArgumentException) { bad = true; }
                Check(bad, "invalid correction accepted");
            }
            bool overflow = false; try { UartBaudSettings.Current125P().Resolve(1200); } catch (ArgumentException) { overflow = true; }
            Check(overflow, "divider field overflow accepted");
        });
        test("DSLogic actual baud controls sampling guard and settings copy is independent", delegate {
            var settings = new DslogicSettings { BaudCorrection = UartBaudSettings.Current125P() }; settings.Validate();
            var copy = settings.Copy(); settings.BaudCorrection.ClockHz = 100000000;
            Check(copy.BaudCorrection.ClockHz == 200000000, "session uses mutable UI settings");
            copy.BaudCorrection.Mode = UartBaudMode.Manual; copy.BaudCorrection.ManualBaud = 12600000;
            bool bad = false; try { copy.Validate(); } catch (ArgumentException) { bad = true; }
            Check(bad, "actual baud bypassed 8-sample guard");
            copy.BaudCorrection.ManualBaud = 12500000; copy.Validate();
            copy.Baud = 15000000; copy.SampleRate = 250000000; copy.BaudCorrection = UartBaudSettings.Current125P();
            copy.BaudCorrection.Oversampling = 8; copy.Validate();
            Check(copy.DecodeBaud > WireProtocol.MaximumBaudRate, "actual rate incorrectly clamped to nominal UI ceiling");
        });
        foreach (int mode in new[] { 16, 8, 0 }) {
            int oversampling = mode;
            test("physical divider waveform decodes exact bytes and CRC at mode " + mode, delegate {
                int nominal = oversampling == 0 ? 15000000 : 12000000;
                long rate = oversampling == 0 ? 250000000 : 100000000;
                // Transmitter clock / integer ticks: independent of the production correction calculation.
                double physicalBaud = 200000000.0 / (oversampling == 16 ? 17 : oversampling == 8 ? 16 : 13);
                var correction = UartBaudSettings.Current125P(); correction.Oversampling = oversampling == 16 ? 16 : 8;
                if (oversampling == 0) { correction.Mode = UartBaudMode.Manual; correction.ManualBaud = physicalBaud; }
                byte[] bytes = CurrentSevenFrames(3); long valid; byte[] wave = Wave(bytes, rate, physicalBaud, false, -1, out valid);
                foreach (int chunk in new[] { 1, 17, 131 }) {
                    var decoded = new List<byte>(); var decoder = new LogicUartDecoder(rate, correction.Resolve(nominal), false);
                    for (int offset = 0; offset < wave.Length; offset += chunk) {
                        int count = Math.Min(chunk, wave.Length - offset); byte[] part = new byte[count]; Buffer.BlockCopy(wave, offset, part, 0, count);
                        decoder.Feed(part, count, Math.Min(count * 8L, valid - offset * 8L), delegate(byte[] d, int n) { decoded.AddRange(d.Take(n)); });
                    }
                    Check(bytes.SequenceEqual(decoded) && decoder.FramingErrors == 0 && decoder.FalseStarts == 0, "physical byte/stop mismatch");
                    var parser = new StreamParser(); parser.Feed(decoded.ToArray(), 0, decoded.Count, delegate { }); parser.Flush(delegate { }, true);
                    Check(parser.Blocks == 3 && parser.CrcErrors == 0 && parser.Samples == 96, "physical CRC/frames");
                }
            });
        }
        test("fractional compensated decoder still rejects a bad stop bit", delegate {
            long valid; var wave = Wave(new byte[] { 0x55, 0xAA, 0x12 }, 100000000, 200000000.0 / 17, false, 0, out valid);
            var decoder = new LogicUartDecoder(100000000, UartBaudSettings.Current125P().Resolve(12000000), false);
            decoder.Feed(wave, wave.Length, valid, delegate { }); Check(decoder.FramingErrors > 0, "correction bypassed framing check");
        });
        test("baud correction dialog previews actual speed and keeps DSL/USB profiles separate", delegate {
            using (var view = new UsartView()) {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var live = (UartBaudSettings)typeof(UsartView).GetField("liveBaudSettings", flags).GetValue(view);
                var file = (UartBaudSettings)typeof(UsartView).GetField("fileBaudSettings", flags).GetValue(view);
                Check(live.Mode == UartBaudMode.Gd32Divider && live.Oversampling == 16 && file.Mode == UartBaudMode.Nominal, "UI defaults leaked across sources");
                using (var dialog = view.CreateBaudCorrectionDialog(live, 12000000, false, delegate { })) {
                    var mode = (System.Windows.Forms.ComboBox)dialog.Controls.Find("BaudCorrectionMode", true)[0];
                    var preview = (System.Windows.Forms.Label)dialog.Controls.Find("BaudCorrectionPreview", true)[0];
                    Check(preview.Text.Contains("11764705.882"), "current 125P preview"); mode.SelectedIndex = 0;
                    Check(preview.Text.Contains("解码 12000000 bit/s"), "off mode preview"); mode.SelectedIndex = 1;
                    var over = (System.Windows.Forms.ComboBox)dialog.Controls.Find("BaudCorrectionOversampling", true)[0]; over.SelectedIndex = 0;
                    Check(preview.Text.Contains("解码 12500000 bit/s"), "8x preview");
                    over.SelectedIndex = 1; dialog.ShowInTaskbar = false; dialog.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                    dialog.Location = new System.Drawing.Point(-10000, -10000); dialog.Show(); System.Windows.Forms.Application.DoEvents();
                    using (var bitmap = new System.Drawing.Bitmap(dialog.Width, dialog.Height)) {
                        dialog.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        string evidence = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "results", "baud-correction"); Directory.CreateDirectory(evidence);
                        bitmap.Save(Path.Combine(evidence, "baud-dialog.png"));
                    }
                }
                using (var dialog = view.CreateBaudCorrectionDialog(live, 12000000, true, delegate { }))
                    Check(!dialog.Controls.Find("BaudCorrectionApply", true)[0].Enabled, "running profile remains editable");
            }
        });
        string directory = Path.Combine(Path.GetTempPath(), "DSLogicTests_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try {
            long valid; byte[] bytes = Frames(6); var wave = Wave(bytes, 100000000, 10000000, false, -1, out valid);
            string file = Path.Combine(directory, "fixture.dsl"); WriteDsl(file, wave, valid, "100 MHz", 4);
            test("DSView ZIP bit plane and physical channel are decoded over block boundaries", delegate {
                var options = new DslogicSettings { CaptureFile = file, Channel = 4, Baud = 10000000 };
                var decoder = new LogicUartDecoder(DslogicInput.DslSampleRate(file), options.Baud, false); var decoded = new List<byte>();
                DslogicInput.ReadDsl(options, delegate { return false; }, delegate(byte[] b, int n, long count) { decoder.Feed(b, n, count, delegate(byte[] data, int length) { decoded.AddRange(data.Take(length)); }); });
                Check(bytes.SequenceEqual(decoded) && decoder.Samples == valid, "DSL order/header");
            });
            test("Receiver applies compensated clock to DSL and records target versus decode metadata", delegate {
                long count; byte[] physicalBytes = CurrentSevenFrames(5); var physical = Wave(physicalBytes, 100000000, 200000000.0 / 17, false, -1, out count);
                string compensated = Path.Combine(directory, "compensated.dsl"); WriteDsl(compensated, physical, count, "100 MHz", 4);
                using (var receiver = new Receiver()) {
                    receiver.StartDslogic(new DslogicSettings { CaptureFile = compensated, Channel = 4, Baud = 12000000,
                        BaudCorrection = UartBaudSettings.Current125P() }, 20000);
                    var watch = Stopwatch.StartNew(); while (receiver.Stats().Running && watch.ElapsedMilliseconds < 4000) Thread.Sleep(5); receiver.Stop();
                    var stats = receiver.Stats();
                    Check(stats.Error == null && stats.FastChannels == 7 && stats.Blocks == 5 && stats.CrcErrors == 0 && stats.UartFramingErrors == 0 && stats.Missing == 0, "receiver did not use actual baud");
                    Check(stats.Baud == 12000000 && Math.Abs(stats.LogicDecodeBaud - 200000000.0 / 17) < .000001, "nominal/actual conflated");
                    Check(receiver.CacheSnapshot()[1].Value(3) == 25.25f, "current 7-channel CH3 value changed");
                    string meta = stats.Summary();
                    Check(meta.Contains("selected_baud=12000000") && meta.Contains("uart_decode_baud=11764705.") && meta.Contains("uart_baud_correction=Gd32Divider") &&
                        meta.Contains("uart_mcu_clock_hz=200000000") && meta.Contains("uart_mcu_oversampling=16"), "missing reproducible correction metadata");
                    Check(Math.Abs(receiver.CacheSnapshot()[1].Seconds - receiver.CacheSnapshot()[0].Seconds - .00005) < 1e-12, "correction changed sample timeline");
                }
            });
            test("missing DSL channel and truncated sample counts produce errors", delegate {
                bool bad = false; try { DslogicInput.ReadDsl(new DslogicSettings { CaptureFile = file, Channel = 0 }, delegate { return false; }, delegate { }); } catch (InvalidDataException) { bad = true; }
                Check(bad, "missing channel ignored");
                string truncated = Path.Combine(directory, "truncated.dsl"); WriteDsl(truncated, wave, valid + 100000, "100000000 Hz", 4); bad = false;
                try { DslogicInput.ReadDsl(new DslogicSettings { CaptureFile = truncated, Channel = 4 }, delegate { return false; }, delegate { }); } catch (InvalidDataException) { bad = true; }
                Check(bad, "truncated DSL accepted");
            });
            test("Receiver DSL mode populates normal curves and reports capture versus UART rates", delegate {
                using (var receiver = new Receiver()) {
                    receiver.StartDslogic(new DslogicSettings { CaptureFile = file, Channel = 4, Baud = 10000000 }, 20000);
                    var watch = Stopwatch.StartNew(); while (receiver.Stats().Running && watch.ElapsedMilliseconds < 4000) Thread.Sleep(5); receiver.Stop();
                    var s = receiver.Stats(); Check(s.Error == null && s.Blocks == 6 && s.Cached == 192 && s.LogicSamples == valid && s.Bytes == bytes.Length, "receiver DSL pipeline");
                    Check(s.Summary().Contains("logic_sample_rate_hz=100000000") && s.Summary().Contains("uart_decoded_bytes_not_logic_samples"), "metadata layers");
                    var samples = receiver.CacheSnapshot(); Check(Math.Abs(samples[1].Seconds - samples[0].Seconds - .00005) < 1e-12, "group timebase");
                }
            });
        } finally { foreach (var f in Directory.GetFiles(directory)) File.Delete(f); Directory.Delete(directory); }
        test("100MS logic UART processing has headroom at the current 25 percent line usage", delegate {
            byte[] bytes = Frames(125); long valid; byte[] wave = Wave(bytes, 100000000, 10000000, false, -1, out valid);
            // Four copies simulate 200 ms of fully occupied 10 Mbps UART.
            var decoder = new LogicUartDecoder(100000000, 10000000, false); long decoded = 0; var watch = Stopwatch.StartNew();
            for (int i = 0; i < 4; i++) decoder.Feed(wave, wave.Length, valid, delegate(byte[] b, int n) { decoded += n; });
            Check(decoded == bytes.Length * 4L, "throughput changed bytes");
            Console.WriteLine("  decoded " + decoded + " UART bytes / " + decoder.Samples + " logic samples in " + watch.Elapsed.TotalSeconds.ToString("F3") + "s");
            Check(watch.Elapsed.TotalSeconds < 2, "decoder too slow even for current UART duty cycle");
        });
        return passed;
    }
}
