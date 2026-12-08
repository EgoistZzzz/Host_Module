using System;

namespace MotorHost
{
    internal sealed class SimulatedFirmware
    {
        byte[] current, target, received;
        double readyAt;
        int length, position, sequence;
        ushort crc;
        bool updated;
        int erasePolls;

        internal bool DropCommitAck { get; set; }
        internal bool KeepOldVersion { get; set; }
        internal bool DropBlockAck { get; set; }
        internal bool ProgressiveErase { get; set; }
        internal bool DropStatusAck { get; set; }
        internal SimulatedFirmware()
        {
            current = FirmwareImage.ParseVersion("7D.0E.0A.96");
        }

        internal byte[] Reply(byte[] data, double now, bool dropVersionReply)
        {
            if (data.Length == 0 || now < readyAt) return null;
            switch (data[0])
            {
                case 0x01:
                    return data.Length == 1 && !dropVersionReply ? VersionReply(0x81, false) : null;
                case 0x02:
                    if (data.Length != 5) return null;
                    if (!FirmwareUpgrade.Equal(data, 1, current, 0, 3)) return new byte[] { 0x80, 0x80 };
                    target = new byte[4];
                    Array.Copy(data, 1, target, 0, 4);
                    received = null;
                    updated = false;
                    erasePolls = 0;
                    return Echo(data, 0x82);
                case 0x03:
                    if (data.Length != 6 || target == null) return null;
                    crc = (ushort)(data[1] * 256 + data[2]);
                    length = (data[3] << 16) | (data[4] << 8) | data[5];
                    if (length < 8 || length > FirmwareImage.MaxLength || (length & 7) != 0) return null;
                    received = new byte[length];
                    position = sequence = 0;
                    var erased = Echo(data, 0x83);
                    Array.Resize(ref erased, 7);
                    erased[6] = ProgressiveErase ? (byte)Math.Min(100, 25 * ++erasePolls) : (byte)100;
                    return erased;
                case 0x04:
                    if (data.Length != 16 || received == null || position >= length ||
                        data[1] * 256 + data[2] != sequence) return null;
                    int size = Math.Min(FirmwareImage.BlockLength, length - position);
                    Array.Copy(data, 3, received, position, size);
                    sequence++;
                    position += size;
                    return DropBlockAck ? null : Echo(data, 0x84);
                case 0x05:
                    if (data.Length != 1 || received == null || position != length || FirmwareImage.Crc16(received) != crc)
                        return null;
                    var ack = new byte[] { 0x85, (byte)(crc >> 8), (byte)crc, target[0], target[1], target[2], target[3] };
                    if (!KeepOldVersion) current = target;
                    target = received = null;
                    readyAt = now + 450;
                    return DropCommitAck ? null : ack;
                case 0x06:
                    if (data.Length != 1) return null;
                    updated = true;
                    return VersionReply(0x86, false);
                case 0x07:
                    return data.Length == 1 && !DropStatusAck ? VersionReply(0x87, true) : null;
                default:
                    return null;
            }
        }

        byte[] VersionReply(byte opcode, bool includeStatus)
        {
            var data = new byte[includeStatus ? 6 : 5];
            data[0] = opcode;
            Array.Copy(current, 0, data, 1, current.Length);
            if (includeStatus) data[5] = updated ? (byte)1 : (byte)0;
            return data;
        }

        static byte[] Echo(byte[] request, byte opcode)
        {
            var data = (byte[])request.Clone();
            data[0] = opcode;
            return data;
        }
    }
}
