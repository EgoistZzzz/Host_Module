using System;
using System.Globalization;
using System.IO;

namespace MotorHost
{
    internal sealed class FirmwareImage
    {
        internal const uint StartAddress = 0x08040000;
        // The firmware appends whole 12-byte blocks to a 100000-byte RAM buffer.
        // Align the declared length to 8 bytes for the E518 Flash writer.
        internal const int MaxLength = 99992;
        internal const int BlockLength = 12;
        readonly byte[] data;
        internal int Length { get { return data.Length; } }
        internal int Blocks { get { return (Length + BlockLength - 1) / BlockLength; } }
        internal readonly ushort Crc;
        internal readonly string DetectedVersion;

        internal FirmwareImage(byte[] image)
        {
            if (image == null || image.Length < 8 || image.Length > MaxLength)
                throw new InvalidDataException("应用固件大小必须在 8～99992 字节内。");
            uint stack = ReadWord(image, 0), reset = ReadWord(image, 4);
            // The delivered H757 builds place the initial stack in ITCM at address zero.
            bool inItcm = stack > 0 && stack <= 0x10000;
            bool inSram = stack > 0x20000000 && stack < 0x40000000;
            if ((!inItcm && !inSram) || (stack & 3) != 0 ||
                (reset & 1) == 0 || reset < StartAddress + 8 || (reset & ~1u) >= StartAddress + image.Length)
                throw new InvalidDataException("向量表无效。请选择链接到 0x08040000 的电机应用固件。");
            data = new byte[(image.Length + 7) & ~7];
            Buffer.BlockCopy(image, 0, data, 0, image.Length);
            for (int i = image.Length; i < data.Length; i++) data[i] = 0xFF;
            Crc = Crc16(data);
            DetectedVersion = FirmwareVersionDetector.Detect(image);
        }

        static uint ReadWord(byte[] bytes, int offset)
        {
            return bytes[offset] | (uint)bytes[offset + 1] << 8 |
                (uint)bytes[offset + 2] << 16 | (uint)bytes[offset + 3] << 24;
        }

        internal static FirmwareImage Load(string path)
        {
            string extension = Path.GetExtension(path);
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (extension.Equals(".hex", StringComparison.OrdinalIgnoreCase))
                {
                    if (stream.Length > 1024 * 1024) throw new InvalidDataException("HEX 文件过大。");
                    using (var reader = new StreamReader(stream)) return LoadHex(reader);
                }
                if (!extension.Equals(".bin", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("请选择 BIN 或 Intel HEX 应用固件。");
                if (stream.Length < 8 || stream.Length > MaxLength)
                    throw new InvalidDataException("BIN 固件大小必须在 8～99992 字节内。");
                using (var reader = new BinaryReader(stream))
                    return new FirmwareImage(reader.ReadBytes((int)stream.Length));
            }
        }

        internal static FirmwareImage LoadHex(TextReader reader)
        {
            var data = new byte[MaxLength];
            var used = new bool[MaxLength];
            for (int i = 0; i < data.Length; i++) data[i] = 0xFF;
            uint addressBase = 0;
            int length = 0, number = 0;
            bool eof = false;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                number++;
                line = line.Trim();
                if (line.Length == 0) continue;
                if (eof || line[0] != ':' || line.Length < 11 || line.Length > 521 || (line.Length & 1) == 0)
                    throw InvalidHex(number);
                var record = new byte[(line.Length - 1) / 2];
                int sum = 0;
                for (int i = 0; i < record.Length; i++)
                {
                    if (!byte.TryParse(line.Substring(1 + i * 2, 2), NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture, out record[i])) throw InvalidHex(number);
                    sum += record[i];
                }
                int count = record[0], offset = record[1] * 256 + record[2];
                if (count + 5 != record.Length || (sum & 255) != 0) throw InvalidHex(number);
                switch (record[3])
                {
                    case 0:
                        long index = (long)addressBase + offset - StartAddress;
                        if (offset + count > 0x10000 || index < 0 || index + count > data.Length)
                            throw new InvalidDataException("HEX 含有应用区以外或超过传输限制的数据。");
                        for (int i = 0; i < count; i++)
                        {
                            int destination = (int)index + i;
                            if (used[destination]) throw InvalidHex(number);
                            used[destination] = true;
                            data[destination] = record[i + 4];
                        }
                        length = Math.Max(length, (int)index + count);
                        break;
                    case 1:
                        if (count != 0 || offset != 0) throw InvalidHex(number);
                        eof = true;
                        break;
                    case 2:
                    case 4:
                        if (count != 2 || offset != 0) throw InvalidHex(number);
                        addressBase = (uint)(record[4] * 256 + record[5]) << (record[3] == 2 ? 4 : 16);
                        break;
                    case 3:
                    case 5:
                        if (count != 4 || offset != 0) throw InvalidHex(number);
                        break;
                    default:
                        throw InvalidHex(number);
                }
            }
            if (!eof) throw new InvalidDataException("HEX 缺少结束记录。");
            for (int i = 0; i < 8; i++)
                if (!used[i]) throw new InvalidDataException("HEX 缺少位于 0x08040000 的应用向量表。");
            Array.Resize(ref data, length);
            return new FirmwareImage(data);
        }

        static InvalidDataException InvalidHex(int line)
        {
            return new InvalidDataException("无效的 Intel HEX 记录，第 " + line + " 行。");
        }

        internal void FillBlock(int block, byte[] payload)
        {
            int offset = block * BlockLength;
            for (int i = 0; i < BlockLength; i++)
                payload[i + 3] = offset + i < data.Length ? data[offset + i] : (byte)0xFF;
        }

        internal static ushort Crc16(byte[] bytes)
        {
            ushort crc = 0xFFFF;
            foreach (byte value in bytes)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                    crc = (ushort)((crc >> 1) ^ ((crc & 1) != 0 ? 0xA001 : 0));
            }
            return crc;
        }

        internal static byte[] ParseVersion(string text)
        {
            var parts = text.Trim().Split('.');
            var version = new byte[4];
            if (parts.Length != 4) throw new FormatException("版本格式示例为 7D.0E.0A.96。");
            for (int i = 0; i < version.Length; i++)
                if (parts[i].Length != 2 || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out version[i])) throw new FormatException("版本必须是四段两位十六进制。");
            return version;
        }
    }
}
