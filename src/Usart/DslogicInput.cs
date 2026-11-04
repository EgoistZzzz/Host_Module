using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace PhaseCurrentHost
{
    public sealed class DslogicSettings
    {
        // 与 native/dslogic-usb 的 VTH_VOLTAGE 保持一致；当前接线已作实测对照。
        public const string ThresholdText = "2.4 V";
        public int Channel, Baud = WireProtocol.DefaultBaudRate;
        public long SampleRate = 100000000;
        public bool Invert;
        public string CaptureFile;
        public UartBaudSettings BaudCorrection = new UartBaudSettings();
        public double DecodeBaud { get { return BaudCorrection.Resolve(Baud); } }
        public DslogicSettings Copy()
        {
            var copy = (DslogicSettings)MemberwiseClone(); copy.BaudCorrection = BaudCorrection.Copy(); return copy;
        }
        public string BaudMetadata
        {
            get {
                var c = CultureInfo.InvariantCulture;
                return "uart_decode_baud=" + DecodeBaud.ToString("R", c) + "\r\nuart_baud_correction=" + BaudCorrection.Mode +
                    "\r\nuart_baud_error_percent=" + ((DecodeBaud / Baud - 1) * 100).ToString("R", c) +
                    "\r\nuart_mcu_clock_hz=" + (BaudCorrection.Mode == UartBaudMode.Gd32Divider ? BaudCorrection.ClockHz : 0) +
                    "\r\nuart_mcu_oversampling=" + (BaudCorrection.Mode == UartBaudMode.Gd32Divider ? BaudCorrection.Oversampling : 0);
            }
        }
        public void Validate()
        {
            if (Channel < 0 || Channel > 15) throw new ArgumentException("DSLogic 通道为 D0..D15。");
            if (CaptureFile == null && SampleRate != 100000000 && SampleRate != 250000000 && SampleRate != 500000000)
                throw new ArgumentException("初版实时模式支持 100 / 250 / 500 MS/s。");
            double actual = DecodeBaud;
            if (SampleRate < actual * 8 || SampleRate > 1000000000L)
                throw new ArgumentException("逻辑采样率须至少为实际解码波特率的 8 倍。当前目标 " + Baud + "，解码 " + actual.ToString("0.###", CultureInfo.InvariantCulture) + " bit/s；请调整采样率或核对波特率校正参数。");
        }
        public string Description
        {
            get { return (CaptureFile == null ? "DSLogic USB" : "DSLogic .dsl：" + Path.GetFileName(CaptureFile)) +
                " · D" + Channel + " · " + (SampleRate / 1000000.0).ToString("0.###", CultureInfo.InvariantCulture) + " MS/s · UART " + Baud + " / 8N1" +
                (BaudCorrection.Mode == UartBaudMode.Nominal ? "" : " · 解码 " + DecodeBaud.ToString("0.###", CultureInfo.InvariantCulture) + " · " + BaudCorrection.Description) + (Invert ? " · 反相" : "") +
                (CaptureFile == null ? " · 门限 " + ThresholdText : ""); }
        }
    }

    public static class DslogicInput
    {
        public static void ReadBridge(DslogicSettings settings, Func<bool> stopping, Action<byte[], int, long> samples, Action<string> message)
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "DSLogicBridge.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("缺少 tools/DSLogicBridge.exe；请使用完整交付目录。", exe);
            var start = new ProcessStartInfo(exe, "--channel " + settings.Channel + " --samplerate " + settings.SampleRate) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory };
            var errors = new StringBuilder(); object errorGate = new object();
            using (var process = new Process { StartInfo = start })
            {
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    if (e.Data == null) return;
                    lock (errorGate) { if (errors.Length > 12000) errors.Remove(0, errors.Length - 6000); errors.AppendLine(e.Data); }
                    message(e.Data);
                };
                process.Start(); process.BeginErrorReadLine();
                var clock = Stopwatch.StartNew(); long stopAt = -1; bool headerReceived = false;
                // Also interrupts a stalled startup/read. Only our own child is stopped.
                using (var timer = new Timer(delegate {
                    try {
                        if (stopping() && Interlocked.CompareExchange(ref stopAt, clock.ElapsedMilliseconds, -1) == -1) {
                            process.StandardInput.WriteLine("stop"); process.StandardInput.Flush();
                        }
                        long stopTime = Interlocked.Read(ref stopAt);
                        if ((!Volatile.Read(ref headerReceived) && clock.ElapsedMilliseconds > 25000 || stopTime >= 0 && clock.ElapsedMilliseconds - stopTime > 5000) && !process.HasExited)
                            process.Kill();
                    } catch (InvalidOperationException) { } catch (IOException) { } catch (System.ComponentModel.Win32Exception) { }
                }, null, 100, 100))
                {
                    try
                    {
                        using (var reader = new BinaryReader(process.StandardOutput.BaseStream))
                        {
                            byte[] header = ReadExact(reader, 24);
                            if (header == null || Encoding.ASCII.GetString(header, 0, 4) != "DSLP" || BitConverter.ToUInt32(header, 4) != 1 ||
                                BitConverter.ToUInt64(header, 8) != (ulong)settings.SampleRate || BitConverter.ToUInt32(header, 16) != (uint)settings.Channel)
                                throw new InvalidDataException("DSLogic 采集启动失败或桥接头不符。");
                            Volatile.Write(ref headerReceived, true);
                            message(((BitConverter.ToUInt32(header, 20) & 1) != 0 ? "USB SuperSpeed，" : "USB HighSpeed，") + DslogicSettings.ThresholdText + " 阈值");
                            while (true)
                            {
                                byte[] prefix = ReadExact(reader, 8); if (prefix == null) break;
                                uint length = BitConverter.ToUInt32(prefix, 0), count = BitConverter.ToUInt32(prefix, 4);
                                if (length == 0 || length > 4194304 || (length & 7) != 0 || count != length * 8)
                                    throw new InvalidDataException("DSLogic 样本块长度不符。");
                                byte[] packed = ReadExact(reader, (int)length);
                                if (packed == null) throw new EndOfStreamException("DSLogic 样本块被截断。");
                                if (!stopping()) samples(packed, packed.Length, count);
                            }
                        }
                        if (!process.WaitForExit(3000)) throw new IOException("DSLogic 采集进程未按时退出。");
                        process.WaitForExit(); // Also drain asynchronous stderr before publishing final state.
                        if (!stopping() && process.ExitCode != 0) throw new IOException("DSLogic USB 采集结束，退出码 " + process.ExitCode);
                    }
                    catch (Exception e)
                    {
                        if (!stopping()) {
                            string detail; lock (errorGate) detail = errors.ToString();
                            throw new IOException(e.Message + "\r\n" + detail + "\r\n关闭 DSView 后重试；首次上电可先用 DSView 完成设备初始化，退出后再连接。", e);
                        }
                    }
                    finally
                    {
                        try {
                            if (!process.HasExited) {
                                process.StandardInput.WriteLine("stop"); process.StandardInput.Flush();
                                if (!process.WaitForExit(4000)) { process.Kill(); process.WaitForExit(1000); }
                            }
                        } catch (InvalidOperationException) { } catch (IOException) { } catch (System.ComponentModel.Win32Exception) { }
                    }
                }
            }
        }
        static byte[] ReadExact(BinaryReader reader, int count)
        {
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length == 0) return null;
            if (bytes.Length != count) throw new EndOfStreamException("DSLogic 传输被截断。");
            return bytes;
        }

        public static long DslSampleRate(string file)
        {
            using (var archive = ZipFile.OpenRead(file)) return ReadDslHeader(archive).Rate;
        }
        sealed class DslHeader { public long Rate, Samples; public int Blocks; }
        static DslHeader ReadDslHeader(ZipArchive archive)
        {
            var entry = archive.GetEntry("header");
            if (entry == null || entry.Length > 1048576) throw new InvalidDataException("缺少有效 DSView header。");
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8, true)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    int equals = line.IndexOf('='); if (equals > 0) fields[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                }
            }
            string rate, samples, blocks;
            if (!fields.TryGetValue("samplerate", out rate) || !fields.TryGetValue("total samples", out samples) || !fields.TryGetValue("total blocks", out blocks))
                throw new InvalidDataException(".dsl 缺少采样率、样本数或块数。");
            double scale = 1;
            foreach (var suffix in new[] { "GHz", "MHz", "kHz", "Hz" }) {
                if (!rate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                scale = suffix == "GHz" ? 1e9 : suffix == "MHz" ? 1e6 : suffix == "kHz" ? 1e3 : 1;
                rate = rate.Substring(0, rate.Length - suffix.Length).Trim(); break;
            }
            long rateHz, total; int count; double value;
            if (!double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || double.IsInfinity(value) || value <= 0 || value * scale > 1000000000 ||
                !long.TryParse(samples, out total) || total <= 0 || !int.TryParse(blocks, out count) || count <= 0 || count > 10000000)
                throw new InvalidDataException(".dsl 元数据超出支持范围。");
            rateHz = (long)Math.Round(value * scale);
            return new DslHeader { Rate = rateHz, Samples = total, Blocks = count };
        }
        public static void ReadDsl(DslogicSettings settings, Func<bool> stopping, Action<byte[], int, long> samples)
        {
            using (var archive = ZipFile.OpenRead(settings.CaptureFile))
            {
                var header = ReadDslHeader(archive);
                if (header.Rate != settings.SampleRate) throw new InvalidDataException(".dsl 文件采样率已变化，请重新选择文件。");
                long remaining = header.Samples; byte[] buffer = new byte[16384];
                for (int block = 0; block < header.Blocks && remaining > 0 && !stopping(); block++)
                {
                    string name = "L-" + settings.Channel + "/" + block;
                    var entry = archive.GetEntry(name);
                    if (entry == null) throw new InvalidDataException(".dsl 不含 " + name + "；请选择已启用的逻辑通道。初版要求普通 LOGIC 位平面文件。");
                    using (var stream = entry.Open()) {
                        int n;
                        while (remaining > 0 && !stopping() && (n = stream.Read(buffer, 0, buffer.Length)) > 0) {
                            long valid = Math.Min(remaining, n * 8L); samples(buffer, n, valid); remaining -= valid;
                        }
                    }
                }
                if (!stopping() && remaining != 0) throw new InvalidDataException(".dsl 样本数量不足，文件可能截断。");
            }
        }
    }
}
