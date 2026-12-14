using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace MotorHost.Usart
{
    internal static class CaptureConversion
    {
        internal static void ConvertCsv(string input, string output, double nominalRate)
        {
            string extension = Path.GetExtension(output);
            bool binary = extension.Equals(".bin", StringComparison.OrdinalIgnoreCase);
            if (!binary && !extension.Equals(".mat", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择 MAT 或 BIN 格式。");
            string metadata = output + ".meta.txt";
            if (File.Exists(output) || binary && File.Exists(metadata))
                throw new IOException("目标文件或配套元数据已存在，请换一个文件名。");

            string partial = output + "." + Guid.NewGuid().ToString("N") + ".partial";
            string partialMetadata = partial + ".meta.txt";
            bool publishedMetadata = false;
            try
            {
                using (var writer = new BinaryWriter(new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536)))
                {
                    if (binary) WriteBin(input, writer);
                    else WriteMat(input, writer);
                }
                if (binary)
                {
                    double rate = StagedUsartCapture.NominalRate(input, nominalRate);
                    var timing = TimerTimeSettings.ReadRecording(input) ?? new TimerTimeSettings();
                    File.WriteAllText(partialMetadata, "recording_in_progress=false\r\nprotocol=" + WireProtocol.Description +
                        "\r\nrecord=justfloat_frames_rebuilt_from_csv\r\nnominal_sample_rate=" +
                        rate.ToString("R", CultureInfo.InvariantCulture) + "\r\n" + timing.Summary(), Encoding.UTF8);
                    File.Move(partialMetadata, metadata);
                    publishedMetadata = true;
                }
                File.Move(partial, output);
            }
            catch
            {
                if (publishedMetadata) File.Delete(metadata);
                throw;
            }
            finally
            {
                if (File.Exists(partial)) File.Delete(partial);
                if (File.Exists(partialMetadata)) File.Delete(partialMetadata);
            }
        }

        static void WriteBin(string input, BinaryWriter writer)
        {
            bool any = false;
            foreach (var sample in StagedUsartCapture.ReadSnapshot(input, false))
            {
                WireProtocol.WriteFrame(writer, sample);
                any = true;
            }
            if (!any) throw new InvalidDataException("CSV 文件中没有采样数据。");
        }

        static void WriteMat(string input, BinaryWriter writer)
        {
            int samples = 0, channels = 0;
            foreach (var sample in StagedUsartCapture.ReadSnapshot(input, false))
            {
                samples = checked(samples + 1);
                channels = Math.Max(channels, sample.Channels);
            }
            if (samples == 0) throw new InvalidDataException("CSV 文件中没有采样数据。");

            var layout = WriteMatLayout(writer, samples, channels);
            var batch = new SignalSample[2048];
            int count = 0, offset = 0;
            foreach (var sample in StagedUsartCapture.ReadSnapshot(input, false))
            {
                if (offset + count == samples || sample.Channels > channels)
                    throw new IOException("转换时 CSV 内容发生了变化。");
                batch[count++] = sample;
                if (count != batch.Length) continue;
                WriteMatBatch(writer, layout, batch, channels, offset, count);
                offset += count;
                count = 0;
            }
            if (offset + count != samples) throw new IOException("转换时 CSV 内容发生了变化。");
            if (count != 0) WriteMatBatch(writer, layout, batch, channels, offset, count);
        }

        // Read the uncompressed Level 5 matrices emitted by WriteMatLayout.
        static long Matrix(BinaryReader r, string name, int columns, out int rows)
        {
            bool single = name == "data";
            var invalid = new InvalidDataException("请使用 MotorHost 导出的 MAT 文件，矩阵不匹配：" + name);
            if (r.ReadInt32() != 14) throw invalid;
            long end = r.ReadInt32() + r.BaseStream.Position;
            foreach (int tag in new[] { 6, 8, single ? 7 : 6, 0, 5, 8 })
                if (r.ReadInt32() != tag) throw invalid;
            rows = r.ReadInt32();
            if (rows < 1 || (single && rows > WireProtocol.MaxChannels) || r.ReadInt32() != columns ||
                r.ReadInt32() != 1 || r.ReadInt32() != name.Length ||
                Encoding.ASCII.GetString(r.ReadBytes(name.Length)) != name) throw invalid;
            r.BaseStream.Position += (8 - name.Length % 8) % 8;
            long bytes = (long)rows * columns * (single ? 4 : 8);
            if (r.ReadInt32() != (single ? 7 : 9) || r.ReadInt32() != bytes) throw invalid;
            long start = r.BaseStream.Position;
            if (end != start + bytes + (8 - bytes % 8) % 8 || end > r.BaseStream.Length) throw invalid;
            r.BaseStream.Position = end;
            return start;
        }

        internal static System.Collections.Generic.IEnumerable<SignalSample> ReadMat(string path, bool rebase)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                var stream = r.BaseStream;
                stream.Position = 126;
                if (r.ReadUInt16() != 0x4d49) throw new InvalidDataException("需要 MotorHost 导出的 MAT 文件。");
                int n, channels, gaps, counts;
                long time = Matrix(r, "time_s", 1, out n);
                long data = Matrix(r, "data", n, out channels);
                long gap = Matrix(r, "break_before", 1, out gaps);
                long count = Matrix(r, "channel_count", 1, out counts);
                if (gaps != n || counts != n) throw new InvalidDataException("MAT 帧数不一致。");
                double origin = 0, previous = double.NegativeInfinity;
                var values = new double[3, 2048];
                for (int offset = 0; offset < n; offset += 2048)
                {
                    int length = Math.Min(2048, n - offset);
                    int k = 0;
                    foreach (long position in new[] { time, gap, count })
                    {
                        stream.Position = position + offset * 8L;
                        for (int i = 0; i < length; i++) values[k, i] = r.ReadDouble();
                        k++;
                    }
                    stream.Position = data + offset * channels * 4L;
                    for (int i = 0; i < length; i++)
                    {
                        double t = values[0, i];
                        int c = (int)values[2, i];
                        if (double.IsNaN(t) || double.IsInfinity(t) || t < previous || c < 1 || c > channels || c != values[2, i])
                            throw new InvalidDataException("MAT 时间或通道数无效。");
                        if (rebase && offset + i == 0) origin = t;
                        previous = t;
                        var frame = new float[c];
                        for (int j = 0; j < c; j++) frame[j] = r.ReadSingle();
                        for (int j = c; j < channels; j++) r.ReadSingle();
                        yield return new SignalSample { Index = (uint)(offset + i), Seconds = t - origin,
                            SegmentSeconds = t - origin, ChannelCount = c, RawValues = frame, BreakBefore = values[1, i] != 0 };
                    }
                }
            }
        }

        sealed class MatLayout
        {
            public long Time, Data, Breaks, Counts;
        }

        static MatLayout WriteMatLayout(BinaryWriter writer, int samples, int channels)
        {
            byte[] description = Encoding.ASCII.GetBytes("MATLAB 5.0 MAT-file, MotorHost USART capture".PadRight(116));
            writer.Write(description);
            writer.Write(0L);
            writer.Write((ushort)0x0100);
            writer.Write((byte)'I');
            writer.Write((byte)'M');
            var layout = new MatLayout {
                Time = BeginMatrix(writer, "time_s", samples, 1, false),
                Data = BeginMatrix(writer, "data", channels, samples, true),
                Breaks = BeginMatrix(writer, "break_before", samples, 1, false),
                Counts = BeginMatrix(writer, "channel_count", samples, 1, false)
            };
            writer.BaseStream.SetLength(writer.BaseStream.Position);
            return layout;
        }

        // MAT Level 5 stores matrix values in column-major order.
        static long BeginMatrix(BinaryWriter writer, string name, int rows, int columns, bool single)
        {
            const int miInt8 = 1, miInt32 = 5, miUInt32 = 6, miSingle = 7, miDouble = 9, miMatrix = 14;
            const int mxDouble = 6, mxSingle = 7;
            byte[] arrayName = Encoding.ASCII.GetBytes(name);
            int namePadding = (8 - arrayName.Length % 8) % 8;
            long bytes = (long)rows * columns * (single ? 4 : 8);
            int dataPadding = (int)((8 - bytes % 8) % 8);
            long size = 48 + arrayName.Length + namePadding + bytes + dataPadding;
            if (size > int.MaxValue) throw new InvalidDataException("单个 MAT 数组超过 2 GiB，请将 CSV 分段后转换。");

            writer.Write(miMatrix); writer.Write((int)size);
            writer.Write(miUInt32); writer.Write(8); writer.Write(single ? mxSingle : mxDouble); writer.Write(0);
            writer.Write(miInt32); writer.Write(8); writer.Write(rows); writer.Write(columns);
            writer.Write(miInt8); writer.Write(arrayName.Length); writer.Write(arrayName); writer.Write(new byte[namePadding]);
            writer.Write(single ? miSingle : miDouble); writer.Write((int)bytes);
            long data = writer.BaseStream.Position;
            writer.BaseStream.Position = data + bytes + dataPadding;
            return data;
        }

        static void WriteMatBatch(BinaryWriter writer, MatLayout layout, SignalSample[] batch, int channels, int offset, int count)
        {
            writer.BaseStream.Position = layout.Time + 8L * offset;
            for (int i = 0; i < count; i++) writer.Write(batch[i].Seconds);
            writer.BaseStream.Position = layout.Breaks + 8L * offset;
            for (int i = 0; i < count; i++) writer.Write(batch[i].BreakBefore ? 1D : 0D);
            writer.BaseStream.Position = layout.Counts + 8L * offset;
            for (int i = 0; i < count; i++) writer.Write((double)batch[i].Channels);
            writer.BaseStream.Position = layout.Data + 4L * offset * channels;
            for (int i = 0; i < count; i++)
                for (int channel = 0; channel < channels; channel++)
                    writer.Write(batch[i].Value(channel));
        }
    }
}
