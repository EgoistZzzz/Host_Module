using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MotorHost.Usart
{
    internal static class StagedUsartCapture
    {
        internal static string NewPath(string directory, bool recording)
        {
            Directory.CreateDirectory(directory);
            string name = (recording ? "录波_" : "缓存_") + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) +
                "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            return Path.Combine(directory, name + ".csv");
        }

        internal static bool IsSupported(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".bin" || ext == ".csv" || ext == ".mat";
        }

        internal static bool IsBinary(string path)
        { return Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase); }

        internal static bool IsCompleteRecording(string path)
        {
            string metadata = path + ".meta.txt";
            if (!File.Exists(path) || !File.Exists(metadata)) return false;
            try
            {
                using (var file = new FileStream(metadata, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(file))
                    return reader.ReadLine() == "recording_in_progress=false";
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Delete(string directory, string path)
        {
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetDirectoryName(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("只能删除暂存目录中的文件。");

            string name = Path.GetFileName(path);
            bool csv = Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase);
            bool snapshot = csv && name.StartsWith("缓存_", StringComparison.Ordinal);
            bool recording = (csv || IsBinary(path)) && name.StartsWith("录波_", StringComparison.Ordinal);
            if (!snapshot && !recording && !(name.StartsWith("导入_", StringComparison.Ordinal) && IsSupported(path))) throw new ArgumentException("该文件不属于暂存列表。");
            if (!File.Exists(path)) return;
            if (recording && !IsCompleteRecording(path)) throw new IOException("请先结束这份录波。");

            File.Delete(path);
            File.Delete(path + ".meta.txt");
        }

        internal static void SaveSnapshot(string path, SignalSample[] samples, int source = 0)
        {
            string partial = path + ".partial";
            try
            {
                using (var writer = new StreamWriter(new FileStream(partial, FileMode.CreateNew), new UTF8Encoding(true)))
                    CsvData.WriteSnapshot(writer, samples, true, source);
                File.Move(partial, path);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        internal static double NominalRate(string path, double fallback = WireProtocol.DefaultSampleRate)
        {
            if (File.Exists(path + ".meta.txt"))
                foreach (string line in File.ReadLines(path + ".meta.txt"))
                {
                    const string key = "nominal_sample_rate=";
                    if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
                    double rate;
                    if (double.TryParse(line.Substring(key.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out rate) &&
                        rate >= 1 && rate <= 1000000) return rate;
                }
            return fallback;
        }

        internal static void ExportCopy(string input, string output)
        {
            bool withMetadata = File.Exists(input + ".meta.txt");
            if (File.Exists(output) || withMetadata && File.Exists(output + ".meta.txt"))
                throw new IOException("目标文件或配套元数据已存在，请换一个文件名。");
            File.Copy(input, output);
            try { if (withMetadata) File.Copy(input + ".meta.txt", output + ".meta.txt"); }
            catch { File.Delete(output); throw; }
        }

        internal static IEnumerable<SignalSample> ReadSnapshot(string path, bool rebase = true)
        {
            if (Path.GetExtension(path).Equals(".mat", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var sample in CaptureConversion.ReadMat(path, rebase)) yield return sample;
                yield break;
            }
            using (var reader = File.OpenText(path))
            {
                string firstLine = reader.ReadLine();
                if (firstLine == null) yield break;
                string[] header = firstLine.Split(',');
                int timeColumn = Array.IndexOf(header, "elapsed_s");
                if (timeColumn < 0) timeColumn = Array.IndexOf(header, "nominal_elapsed_s");
                int firstChannel = Array.IndexOf(header, "CH0"), countColumn = Array.IndexOf(header, "channel_count");
                int gapColumn = Array.IndexOf(header, "break_before");
                for (int i = 1; i < CaptureGroup.Columns.Length && firstChannel < 0; i++)
                    firstChannel = Array.IndexOf(header, CaptureGroup.Columns[i][0]);
                if (timeColumn < 0 || firstChannel < 0 || countColumn < 0)
                    throw new InvalidDataException("USART CSV列不完整。");
                var culture = CultureInfo.InvariantCulture;
                uint index = 0;
                double start = 0, previous = double.NegativeInfinity;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] row = line.Split(',');
                    int count;
                    double time;
                    if (row.Length != header.Length || !int.TryParse(row[countColumn], out count) ||
                        count < 1 || count > WireProtocol.MaxChannels || count > row.Length - firstChannel ||
                        !double.TryParse(row[timeColumn], NumberStyles.Float, culture, out time) ||
                        double.IsNaN(time) || double.IsInfinity(time) || time < previous)
                        throw new InvalidDataException("USART CSV含无效采样行。");
                    if (index == 0 && rebase) start = time;
                    previous = time;
                    var values = new float[count];
                    for (int i = 0; i < count; i++)
                        if (!float.TryParse(row[firstChannel + i], NumberStyles.Float, culture, out values[i]))
                            throw new InvalidDataException("USART CSV含无效通道值。");
                    yield return new SignalSample { Seconds = time - start, SegmentSeconds = time - start,
                        Index = index++,
                        ChannelCount = count, RawValues = values, BreakBefore = gapColumn >= 0 && row[gapColumn] == "1" };
                }
            }
        }
    }
}
