using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PhaseCurrentHost
{
    public sealed class RawBytePreview
    {
        readonly byte[] ring = new byte[512];
        int next, count;
        public void Add(byte[] bytes, int length)
        { for (int i = Math.Max(0, length - ring.Length); i < length; i++) { ring[next] = bytes[i]; next = (next + 1) % ring.Length; count = Math.Min(ring.Length, count + 1); } }
        public string Text()
        {
            var s = new StringBuilder(); int first = (next - count + ring.Length) % ring.Length;
            for (int i = 0; i < count; i += 16)
            {
                var ascii = new StringBuilder(); s.Append(i.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
                for (int j = 0; j < 16; j++)
                {
                    if (i + j >= count) { s.Append("   "); continue; }
                    byte b = ring[(first + i + j) % ring.Length]; s.Append(b.ToString("X2", CultureInfo.InvariantCulture)).Append(' '); ascii.Append(b >= 32 && b <= 126 ? (char)b : '.');
                }
                s.Append(" | ").Append(ascii).AppendLine();
            }
            return s.ToString();
        }
    }

    public sealed class ReceiveDiagnostics : IDisposable
    {
        public const int CaptureLimit = 1048576;
        readonly RawRecorder raw;
        readonly BlockingCollection<string> messages = new BlockingCollection<string>(64);
        readonly Thread writer;
        readonly StreamWriter log;
        int captured;
        double nextLog;
        public string PathName { get; private set; }
        public string RawPath { get; private set; }
        volatile string error;
        public string Error { get { return error ?? raw.Error; } }
        public ReceiveDiagnostics(string directory, string source, double rate, TimerTimeSettings timer = null)
        {
            Directory.CreateDirectory(directory);
            string stem = "USART_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            PathName = Path.Combine(directory, stem + ".log"); RawPath = Path.Combine(directory, stem + ".rx.bin");
            log = new StreamWriter(new FileStream(PathName, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(true)) { AutoFlush = true };
            try { raw = new RawRecorder(RawPath, "protocol=" + WireProtocol.Description + "\r\ndiagnostic_capture_limit=" + CaptureLimit + "\r\nsource=" + source + "\r\nnominal_sample_rate=" + rate.ToString("R", CultureInfo.InvariantCulture) + "\r\n" + (timer ?? new TimerTimeSettings()).Summary()); }
            catch { log.Dispose(); throw; }
            writer = new Thread(WriteLog) { IsBackground = true, Name = "USART diagnostic log" }; writer.Start();
            Note("OPEN " + source + " | 8N1 Handshake=None DTR=false RTS=false | " + WireProtocol.Description);
        }
        void WriteLog()
        {
            try { foreach (string line in messages.GetConsumingEnumerable()) log.WriteLine(line); }
            catch (Exception ex) { error = ex.Message; }
            finally { try { log.Dispose(); } catch (Exception ex) { error = ex.Message; } }
        }
        void Note(string text)
        { if (!messages.TryAdd(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text)) error = "诊断日志队列已满"; }
        public void Capture(byte[] bytes, int n)
        { int keep = Math.Min(n, CaptureLimit - captured); if (keep > 0) { raw.Add(bytes, keep); captured += keep; } }
        public void Observe(ReceiverStats stats, double now, string preview)
        {
            if (now < nextLog) return; nextLog = now + 1;
            Note("RX bytes=" + stats.Bytes + " crc_valid_blocks=" + stats.Blocks + " crc_errors=" + stats.CrcErrors + " invalid_headers=" + stats.Headers + " discarded=" + stats.Discarded + " | " + stats.Diagnosis);
            if (!string.IsNullOrEmpty(stats.ProtocolFailure)) Note(stats.ProtocolFailure + " | header=" + stats.HeaderHex);
            if (stats.Blocks == 0 && stats.Bytes > 0) Note("RAW TAIL\r\n" + preview);
        }
        public void Finish(ReceiverStats stats)
        {
            Note("CLOSE state=" + stats.State + " error=" + stats.Error + "\r\n" + stats.Summary());
            messages.CompleteAdding(); writer.Join(); raw.Finish(stats.Summary());
        }
        public void Dispose() { raw.Dispose(); messages.Dispose(); }
    }
}
