using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace PhaseCurrentHost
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
            var batch = new CurrentSample[2048];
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

        static void WriteMatBatch(BinaryWriter writer, MatLayout layout, CurrentSample[] batch, int channels, int offset, int count)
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
