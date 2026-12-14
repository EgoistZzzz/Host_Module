using System;

namespace MotorHost
{
    // CiH408 V1.6 application-side CAN upgrade. Owned by the CAN worker.
    internal sealed class FirmwareUpgrade
    {
        enum Step { Stop, ReadVersion, Start, Erase, Block, Commit, Reboot, ClearFlag, CheckStatus }
        readonly int jointId, upgradeId;
        readonly FirmwareImage image;
        readonly byte[] version;
        readonly Action<CanFrame> send;
        readonly Action<string> report;
        readonly Action<bool, string, double> finish;
        Step step;
        double deadline, nextProbe;
        double nextErasePoll = double.PositiveInfinity;
        byte[] request;
        bool probeSent, commitAcknowledged;
        string lastRebootVersion;
        int block, percent = -1, erasePercent = -1;

        internal bool InstallationRequested { get; private set; }

        internal FirmwareUpgrade(int jointId, FirmwareImage image, byte[] version, Action<CanFrame> send,
            Action<string> report, Action<bool, string, double> finish)
        {
            this.jointId = jointId;
            upgradeId = SettingCommand.VersionIdBase + jointId;
            this.image = image;
            this.version = (byte[])version.Clone();
            this.send = send;
            this.report = report;
            this.finish = finish;
        }

        internal void Begin(double now)
        {
            step = Step.Stop;
            deadline = now + 1000;
            send(Protocol.Enable(jointId, false));
        }

        void Request(Step next, double now, int timeout, params byte[] data)
        {
            step = next;
            deadline = now + timeout;
            request = data;
            send(new CanFrame(upgradeId, data, true, false));
        }

        void BeginVersionCheck(double now, bool acknowledged)
        {
            step = Step.Reboot;
            commitAcknowledged = acknowledged;
            deadline = now + 16000;
            nextProbe = now + 1500;
            report(acknowledged ? "固件升级 · 数据校验已确认，等待复位后读回目标版本" :
                "固件升级 · 未收到数据校验应答，正在只读核对复位后的版本");
        }

        static string FormatVersion(byte[] data, int offset)
        {
            return BitConverter.ToString(data, offset, 4).Replace('-', '.');
        }

        void SendBlock(double now)
        {
            var data = new byte[16];
            data[0] = 0x04;
            data[1] = (byte)(block >> 8);
            data[2] = (byte)block;
            image.FillBlock(block, data);
            Request(Step.Block, now, 1500, data);
        }

        internal void Tick(double now)
        {
            if (now >= deadline)
            {
                if (step == Step.Commit) { BeginVersionCheck(now, false); return; }
                if (step == Step.ClearFlag)
                {
                    // The one-time Flash operation may have succeeded even if its ACK was lost.
                    Request(Step.CheckStatus, now, 1600, 0x07);
                    return;
                }
                switch (step)
                {
                    case Step.Stop: finish(false, "固件升级未开始：未收到禁能应答。", now); return;
                    case Step.ReadVersion: finish(false, "固件升级未开始：设备未应答版本查询。", now); return;
                    case Step.Start: finish(false, "固件升级未开始：设备未确认目标版本。", now); return;
                    case Step.Erase:
                        finish(false, erasePercent < 0 ? "固件升级中止：没有收到暂存区擦除应答。" :
                            "固件升级中止：暂存区擦除停在 " + erasePercent + "%。", now);
                        return;
                    case Step.Block: finish(false, "固件升级中止：数据包 " + block + " 应答超时，未重发。", now); return;
                    case Step.Reboot:
                        string progress = commitAcknowledged ? "传输校验通过" : "未收到传输校验应答";
                        string observed = lastRebootVersion == null ? "设备未应答版本查询" : "设备仍报告 " + lastRebootVersion;
                        finish(false, "固件升级结果未知：" + progress + "，" + observed +
                            "，未确认安装目标版本 " + FormatVersion(version, 0) + "。", now);
                        return;
                    default:
                        finish(false, "已读回目标版本 " + FormatVersion(version, 0) + "，但未确认升级标志已清除。", now);
                        return;
                }
            }
            if (step == Step.Erase && now >= nextErasePoll)
            {
                nextErasePoll = double.PositiveInfinity;
                send(new CanFrame(upgradeId, request, true, false));
            }

            if (step == Step.Reboot && now >= nextProbe)
            {
                nextProbe = now + 1000;
                probeSent = true;
                send(new CanFrame(upgradeId, new byte[] { 0x01 }, true, false));
            }
        }

        internal void Receive(CanFrame frame, double now)
        {
            if (!frame.Fd || now >= deadline) return;
            byte[] data = frame.Data;
            if (step == Step.Stop)
            {
                if (frame.Id == jointId && data.Length == 2 && data[0] == 0x90 && data[1] == 0)
                {
                    report("固件升级 · 读取当前版本");
                    Request(Step.ReadVersion, now, 1000, 0x01);
                }
                return;
            }
            if (frame.Id != upgradeId || data.Length == 0) return;
            switch (step)
            {
                case Step.ReadVersion:
                    if (!SettingCommand.IsVersionReply(frame)) return;
                    if (!Equal(data, 1, version, 0, 3))
                    {
                        finish(false, "固件升级未开始：设备 " + FormatVersion(data, 1) +
                            " 与目标版本的前三段不同。", now);
                        return;
                    }
                    if (data[4] == version[3])
                    {
                        finish(false, "设备已运行目标版本，本次未重复写入。", now);
                        return;
                    }
                    report("固件升级 · 确认目标版本");
                    Request(Step.Start, now, 2000, 0x02, version[0], version[1], version[2], version[3]);
                    return;
                case Step.Start:
                    if (data.Length == 2 && data[0] == 0x80 && data[1] == 0x80)
                    { finish(false, "固件升级未开始：设备拒绝目标版本。", now); return; }
                    if (data.Length != 5 || data[0] != 0x82 || !Equal(data, 1, version, 0, 4)) return;
                    report("固件升级 · 擦除暂存区");
                    Request(Step.Erase, now, 20000, 0x03, (byte)(image.Crc >> 8), (byte)image.Crc,
                        (byte)(image.Length >> 16), (byte)(image.Length >> 8), (byte)image.Length);
                    return;
                case Step.Erase:
                    if (data.Length != 7 || data[0] != 0x83 || !Equal(data, 1, request, 1, 5) || data[6] > 100) return;
                    if (data[6] < 100)
                    {
                        if (data[6] > erasePercent)
                        {
                            erasePercent = data[6];
                            report("固件升级 · 擦除暂存区 " + erasePercent + "%");
                        }
                        if (double.IsInfinity(nextErasePoll)) nextErasePoll = now + 150;
                        return;
                    }
                    report("固件升级 · 传输 0%");
                    SendBlock(now);
                    return;
                case Step.Block:
                    // One outstanding block. Verify both the sequence and all twelve data bytes.
                    if (data.Length != 16 || data[0] != 0x84 || !Equal(data, 1, request, 1, 14)) return;
                    block++;
                    int progress = block * 100 / image.Blocks;
                    if (percent != progress)
                    {
                        percent = progress;
                        report("固件升级 · 传输 " + progress + "%");
                    }
                    if (block < image.Blocks) { SendBlock(now); return; }
                    InstallationRequested = true;
                    report("固件升级 · 校验并请求安装");
                    Request(Step.Commit, now, 2200, 0x05);
                    return;
                case Step.Commit:
                    if (data.Length != 7 || data[0] != 0x85) return;
                    if (data[1] * 256 + data[2] != image.Crc || !Equal(data, 3, version, 0, 4))
                    {
                        finish(false, "固件升级结果未知：传输校验应答的 CRC 或版本不匹配。", now);
                        return;
                    }
                    BeginVersionCheck(now, true);
                    return;
                case Step.Reboot:
                    if (!probeSent || !SettingCommand.IsVersionReply(frame)) return;
                    string observed = FormatVersion(data, 1);
                    if (!Equal(data, 1, version, 0, 4))
                    {
                        if (lastRebootVersion != observed)
                            report("固件升级 · 设备当前版本 " + observed + "，等待 " + FormatVersion(version, 0));
                        lastRebootVersion = observed;
                        return;
                    }
                    // 0x06 clears the upgrade flag. First prove that the new application is responding.
                    report("固件升级 · 已读回目标版本，确认重启并清除升级标志");
                    Request(Step.ClearFlag, now, 1800, 0x06);
                    return;
                case Step.ClearFlag:
                    if (data.Length != 5 || data[0] != 0x86 || !Equal(data, 1, version, 0, 4)) return;
                    Request(Step.CheckStatus, now, 1600, 0x07);
                    return;
                case Step.CheckStatus:
                    if (data.Length != 6 || data[0] != 0x87 || !Equal(data, 1, version, 0, 4) || data[5] != 1) return;
                    finish(true, "固件升级完成 · 关节 " + jointId + " · " + FormatVersion(version, 0), now);
                    return;
            }
        }

        internal static bool Equal(byte[] left, int offset, byte[] right, int otherOffset, int count)
        {
            for (int i = 0; i < count; i++)
                if (left[offset + i] != right[otherOffset + i]) return false;
            return true;
        }
    }
}
