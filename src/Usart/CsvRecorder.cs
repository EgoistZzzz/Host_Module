using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace PhaseCurrentHost
{
    internal sealed class CsvRecorder : IUsartRecorder
    {
        const int BatchSize = 256;
        readonly BlockingCollection<CurrentSample[]> queue = new BlockingCollection<CurrentSample[]>(512);
        readonly FileStream stream;
        readonly Thread thread;
        readonly string context;
        readonly bool timer;
        readonly DateTime started = DateTime.Now;
        CurrentSample[] pending = new CurrentSample[BatchSize];
        int pendingCount;
        long written, dropped;
        volatile string error;

        public string PathName { get; private set; }
        public string Error { get { return error; } }
        public long Written { get { return Interlocked.Read(ref written); } }
        public long Dropped { get { return Interlocked.Read(ref dropped); } }

        internal CsvRecorder(string path, string description, bool useTimer)
        {
            PathName = path;
            context = description;
            timer = useTimer;
            stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
            try { File.WriteAllText(path + ".meta.txt", "recording_in_progress=true\r\n" + context, Encoding.UTF8); }
            catch { stream.Dispose(); throw; }
            thread = new Thread(WriteRows) { IsBackground = true, Name = "USART CSV recording" };
            thread.Start();
        }

        // The receiver owns the current batch until it detaches this recorder.
        internal void Add(CurrentSample[] samples)
        {
            if (error != null) { Interlocked.Add(ref dropped, samples.Length); return; }
            foreach (CurrentSample sample in samples)
            {
                pending[pendingCount++] = sample;
                if (pendingCount != BatchSize) continue;
                if (!queue.TryAdd(pending)) Interlocked.Add(ref dropped, pendingCount);
                else pending = new CurrentSample[BatchSize];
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
                    CsvData.Header(writer, WireProtocol.MaxChannels, timer, true);
                    foreach (CurrentSample[] batch in queue.GetConsumingEnumerable())
                    {
                        int i = 0;
                        try
                        {
                            for (; i < batch.Length; i++)
                            {
                                CurrentSample sample = batch[i];
                                if (rows == 0)
                                {
                                    origin = sample.Seconds - sample.TimeCorrection;
                                    firstIndex = sample.Index;
                                }
                                sample.BreakBefore |= rows == 0 || unchecked(previous + 1) != sample.Index;
                                previous = sample.Index;
                                sample.Seconds -= origin;
                                sample.Index = unchecked(sample.Index - firstIndex);
                                CsvData.Write(writer, sample, WireProtocol.MaxChannels, timer, true);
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
                CurrentSample[] batch;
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
            CurrentSample[] batch;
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
