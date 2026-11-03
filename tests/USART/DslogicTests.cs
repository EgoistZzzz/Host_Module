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
    // Independent waveform generator: map every physical sample to the source bit.
    public static byte[] Wave(byte[] bytes, long sampleRate, int baud, bool invert, int badStop, out long valid)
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
