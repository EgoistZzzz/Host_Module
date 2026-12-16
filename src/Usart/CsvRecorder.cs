using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace MotorHost.Usart
{
    internal sealed class CsvRecorder : IUsartRecorder
    {
        const int BatchSize = 256;
        readonly BlockingCollection<SignalSample[]> queue = new BlockingCollection<SignalSample[]>(512);
        readonly FileStream stream;
        readonly Thread thread;
        readonly string context;
        readonly bool timer;
        readonly string jointSource;
        readonly int columns;
        readonly DateTime started = DateTime.Now;
        SignalSample[] pending = new SignalSample[BatchSize];
        int pendingCount;
        long written, dropped;
        volatile string error;

        public string PathName { get; private set; }
        public string Error { get { return error; } }
        public long Written { get { return Interlocked.Read(ref written); } }
        public long Dropped { get { return Interlocked.Read(ref dropped); } }

        internal CsvRecorder(string path, string description, bool useTimer, int channels = WireProtocol.MaxChannels, string jointName = null)
        {
            if (channels < 1 || channels > WireProtocol.MaxChannels) throw new ArgumentOutOfRangeException("channels");
            columns = channels;
            PathName = path;
            context = description;
            timer = useTimer; jointSource = jointName;
            stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            try { File.WriteAllText(path + ".meta.txt", "recording_in_progress=true\r\n" + context, Encoding.UTF8); }
            catch { stream.Dispose(); throw; }
            thread = new Thread(WriteRows) { IsBackground = true, Name = "USART CSV recording" };
            thread.Start();
        }

        // The receiver owns the current batch until it detaches this recorder.
        internal void Add(SignalSample[] samples)
        {
            if (error != null) { Interlocked.Add(ref dropped, samples.Length); return; }
            foreach (SignalSample sample in samples)
            {
                pending[pendingCount++] = sample;
                if (pendingCount != BatchSize) continue;
                if (!queue.TryAdd(pending)) Interlocked.Add(ref dropped, pendingCount);
                else pending = new SignalSample[BatchSize];
                pendingCount = 0;
            }
        }

        void WriteRows()
        {
            long rows = 0;
            double origin = 0;
            uint firstIndex = 0, previous = 0;
            try
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true), 65536))
                {
                    CsvData.Header(writer, columns, timer, true);
                    foreach (SignalSample[] batch in queue.GetConsumingEnumerable())
                    {
                        int i = 0;
                        try
                        {
                            for (; i < batch.Length; i++)
                            {
                                SignalSample sample = batch[i];
                                if (rows == 0)
                                {
                                    origin = jointSource != null ? 0 : sample.Seconds - sample.TimeCorrection;
                                    firstIndex = sample.Index;
                                }
                                sample.BreakBefore |= rows == 0 || unchecked(previous + 1) != sample.Index;
                                previous = sample.Index;
                                sample.Seconds -= origin;
                                sample.Index = unchecked(sample.Index - firstIndex);
                                CsvData.Write(writer, sample, columns, timer, true, jointSource ?? "JustFloat");
                                rows++;
                            }
                            Interlocked.Exchange(ref written, stream.Position);
                        }
                        catch { Interlocked.Add(ref dropped, batch.Length - i); throw; }
                    }
                    writer.Flush();
                    Interlocked.Exchange(ref written, stream.Position);
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                SignalSample[] batch;
                while (queue.TryTake(out batch)) Interlocked.Add(ref dropped, batch.Length);
            }
        }

        public void Finish(string statistics)
        {
            if (pendingCount != 0)
            {
                Array.Resize(ref pending, pendingCount);
                if (error == null) queue.Add(pending);
                else Interlocked.Add(ref dropped, pendingCount);
                pendingCount = 0;
            }
            queue.CompleteAdding();
            thread.Join();
            SignalSample[] batch;
            while (queue.TryTake(out batch)) Interlocked.Add(ref dropped, batch.Length);

            string metadata = PathName + ".meta.txt", temporary = metadata + ".partial";
            try
            {
                File.WriteAllText(temporary, "recording_in_progress=false\r\nstarted=" + started.ToString("o") +
                    "\r\nended=" + DateTime.Now.ToString("o") + "\r\n" + context +
                    "\r\nwritten_bytes=" + Written.ToString(CultureInfo.InvariantCulture) +
                    "\r\ndropped_recording_samples=" + Dropped + "\r\nrecording_error=" + (error ?? "none") + "\r\n" + statistics, Encoding.UTF8);
                File.Replace(temporary, metadata, null);
            }
            catch (Exception ex) { error = "元数据保存失败：" + ex.Message; }
        }

        public void Dispose()
        {
            if (!queue.IsAddingCompleted) Finish("");
            queue.Dispose();
        }
    }
}
