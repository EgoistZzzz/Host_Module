using System;
using System.IO;
using System.Linq;

namespace MotorHost.Usart
{
    // One batch, one file per native sample stream. ScopeSource defines the order.
    internal sealed class CaptureGroup : IUsartRecorder
    {
        internal static readonly string[] Names = { "USART", "CAN参考", "CAN反馈", "扭矩仪" };
        internal static readonly string[][] Columns = { null, ReferenceHistory.Names, CanFeedbackHistory.Names, TorqueMeterHistory.Names };
        readonly CsvRecorder[] files = new CsvRecorder[Names.Length];
        readonly bool[] received = new bool[Names.Length];
        readonly double origin = HostTime.Now;
        string finishError;
        internal static string FileFor(string path, int i)
        { return Path.ChangeExtension(path, null) + "_" + Names[i] + ".csv"; }

        internal CaptureGroup(string path, bool[] selected, string context, bool timer)
        {
            if (!selected.Any(x => x)) throw new InvalidOperationException("请先连接 USART 或选择 CAN、扭矩仪。");
            try {
                for (int i = 0; i < files.Length; i++) {
                    if (!selected[i]) continue;
                    files[i] = new CsvRecorder(FileFor(path, i), i == 0 ? context : "source=" + Names[i], i == 0 && timer, source: i);
                }
            }
            catch { Finish(""); Dispose(); throw; }
        }
        internal void AddHost(int source, SignalSample value)
        {
            if (files[source] == null || value.Seconds < origin) return;
            value.Seconds -= origin;
            value.SegmentSeconds = value.Seconds;
            files[source].Add(new[] { value });
            received[source] = true;
        }
        internal void AddSerial(SignalSample[] samples, ScopeTimeAnchor anchor)
        {
            if (files[0] == null || samples.Length == 0) return;
            if (!received[0]) files[0].TimeOffset = anchor.Offset - origin;
            files[0].Add(samples);
            received[0] = true;
        }
        public string PathName {
            get {
                int first = Array.IndexOf(received, true);
                return (first < 0 ? files.First(f => f != null) : files[first]).PathName;
            }
        }
        public long Written { get { return files.Where(f => f != null).Sum(f => f.Written); } }
        public long Dropped { get { return files.Where(f => f != null).Sum(f => f.Dropped); } }
        public string Error { get { return finishError ?? files.Where(f => f != null).Select(f => f.Error).FirstOrDefault(e => e != null); } }
        public void Finish(string statistics)
        {
            for (int i = 0; i < files.Length; i++) {
                var file = files[i];
                if (file == null) continue;
                file.Finish(i == 0 ? statistics : "");
                if (received[i] || file.Error != null) continue;
                try { File.Delete(file.PathName); File.Delete(file.PathName + ".meta.txt"); }
                catch (Exception ex) { finishError = ex.Message; }
            }
            if (!received.Any(x => x) && Error == null) finishError = "所选来源未收到数据，未生成录波文件。";
        }
        public void Dispose() { foreach (var file in files) if (file != null) file.Dispose(); }

        internal static string Save(string path, SignalSample[][] data, double serialOffset)
        {
            double start = double.PositiveInfinity;
            for (int i = 0; i < data.Length; i++)
                if (data[i] != null && data[i].Length > 0)
                    start = Math.Min(start, data[i][0].Seconds + (i == 0 ? serialOffset : 0));
            string first = null;
            for (int i = 0; i < data.Length; i++) {
                var rows = data[i];
                if (rows == null || rows.Length == 0) continue;
                for (int j = 0; j < rows.Length; j++) {
                    rows[j].Seconds += (i == 0 ? serialOffset : 0) - start;
                    if (i != 0) rows[j].SegmentSeconds = rows[j].Seconds;
                }
                string file = FileFor(path, i);
                StagedUsartCapture.SaveSnapshot(file, rows, i);
                if (first == null) first = file;
            }
            return first;
        }
    }
}
