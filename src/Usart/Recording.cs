using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PhaseCurrentHost
{
    internal interface IUsartRecorder : IDisposable
    {
        string PathName { get; }
        string Error { get; }
        long Written { get; }
        long Dropped { get; }
        void Finish(string statistics);
    }

    public sealed class RawRecorder : IUsartRecorder
    {
        readonly BlockingCollection<byte[]> queue;
        readonly FileStream stream;
        readonly Thread thread;
        readonly string description;
        readonly DateTime started = DateTime.Now;
        long written, dropped;
        volatile string recordingError;
        public string PathName { get; private set; }
        public string Error { get { return recordingError; } private set { recordingError = value; } }
        public long Written { get { return Interlocked.Read(ref written); } }
        public long Dropped { get { return Interlocked.Read(ref dropped); } }
        public RawRecorder(string path, string context) : this(path, context, 512) { }
        public RawRecorder(string path, string context, int queueCapacity)
        {
            PathName = path; description = context;
            queue = new BlockingCollection<byte[]>(queueCapacity);
            stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            try { File.WriteAllText(path + ".meta.txt", "recording_in_progress=true\r\n" + context, Encoding.UTF8); }
            catch { stream.Dispose(); throw; }
            thread = new Thread(Run) { IsBackground = true, Name = "USART raw recording" }; thread.Start();
        }
        // Caller serializes Add/Complete. Each queue item is <=16 KiB: <=8 MiB by default.
        public void Add(byte[] bytes, int n)
        {
            for (int p = 0; p < n; p += 16384)
            {
                int size = Math.Min(16384, n - p);
                if (Error != null || queue.IsAddingCompleted) { Interlocked.Add(ref dropped, size); continue; }
                var copy = new byte[size]; Buffer.BlockCopy(bytes, p, copy, 0, size);
                if (!queue.TryAdd(copy)) Interlocked.Add(ref dropped, size);
            }
        }
        void Run()
        {
            try
            {
                foreach (byte[] bytes in queue.GetConsumingEnumerable())
                {
                    try { stream.Write(bytes, 0, bytes.Length); Interlocked.Add(ref written, bytes.Length); }
                    catch (Exception ex) { Error = ex.Message; Interlocked.Add(ref dropped, bytes.Length); break; }
                }
                stream.Flush();
            }
            catch (Exception ex) { Error = ex.Message; }
            finally
            {
                byte[] pending; while (queue.TryTake(out pending)) Interlocked.Add(ref dropped, pending.Length);
                try { stream.Dispose(); } catch (Exception ex) { Error = ex.Message; }
            }
        }
        public void Finish(string statistics)
        {
            queue.CompleteAdding(); thread.Join();
            byte[] pending; while (queue.TryTake(out pending)) Interlocked.Add(ref dropped, pending.Length);
            string text = "recording_in_progress=false\r\nstarted=" + started.ToString("o") + "\r\nended=" + DateTime.Now.ToString("o") + "\r\n" + description +
                "\r\nwritten_bytes=" + Written.ToString(CultureInfo.InvariantCulture) + "\r\ndropped_recording_bytes=" + Dropped + "\r\nrecording_error=" + (Error ?? "none") + "\r\n" + statistics;
            string metadata = PathName + ".meta.txt";
            string pendingMetadata = metadata + ".partial";
            try
            {
                File.WriteAllText(pendingMetadata, text, new UTF8Encoding(true));
                File.Replace(pendingMetadata, metadata, null);
            }
            catch (Exception ex) { Error = "元数据保存失败：" + ex.Message; }
        }
        public void Dispose() { if (!queue.IsAddingCompleted) Finish(""); queue.Dispose(); }
    }
}
