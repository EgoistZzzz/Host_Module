using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly Button firmwareUpgradeButton = new MotorHost.UiButton();

        void FirmwareUpgradeClick()
        {
            if (state != SessionState.Idle || !SelectedProtocol.Fd) return;
            try
            {
                string path;
                using (var picker = new OpenFileDialog
                {
                    Title = "选择 TienKung_3 电机应用固件",
                    Filter = "应用固件 (*.bin;*.hex)|*.bin;*.hex"
                })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    path = picker.FileName;
                }
                FirmwareImage image = FirmwareImage.Load(path);
                int targetId = (int)jointId.Value;
                byte[] version = ConfirmFirmwareUpgrade(path, image, targetId);
                if (version != null) BeginFirmwareUpgrade(targetId, image, version);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "固件升级", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        byte[] ConfirmFirmwareUpgrade(string path, FirmwareImage image, int targetId)
        {
            string file = Path.GetFileName(path);
            string nameVersion = Regex.Match(Path.GetFileNameWithoutExtension(file),
                @"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{2}\.){3}[0-9A-Fa-f]{2}(?![0-9A-Fa-f])").Value.ToUpperInvariant();
            string detected = image.DetectedVersion;
            string source = detected != null ? (nameVersion.Length > 0 && nameVersion != detected
                ? "已从固件识别。文件名版本 " + nameVersion + " 与固件不一致。"
                : "已从固件内容识别版本号。")
                : nameVersion.Length > 0 ? "已从文件名预填，请核对固件版本。" : "未能从固件识别版本，请手动填写四段版本号。";
            using (var dialog = new Form
            {
                Text = "确认 CAN 固件升级",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                ClientSize = new Size(480, 245),
                Font = Font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96)
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2 };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                foreach (int height in new[] { 64, 34, 40, 46, 36 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
                var summary = LabelFor("关节 " + targetId + " · " + SelectedProtocol.Name + "\r\n" + file +
                    "\r\n传输 " + image.Length + " 字节 · CRC16 0x" + image.Crc.ToString("X4"));
                grid.Controls.Add(summary, 0, 0); grid.SetColumnSpan(summary, 2);
                grid.Controls.Add(LabelFor("目标版本号"), 0, 1);
                var versionInput = new TextBox { Name = "FirmwareTargetVersion", Text = detected ?? nameVersion,
                    ReadOnly = detected != null, Dock = DockStyle.Fill, MaxLength = 11 };
                grid.Controls.Add(versionInput, 1, 1);
                var versionSource = LabelFor(source);
                grid.Controls.Add(versionSource, 0, 2); grid.SetColumnSpan(versionSource, 2);
                var instruction = LabelFor(connectionType.SelectedIndex == 1
                    ? "当前是模拟演示。"
                    : "请确认目标已停机、总线仅连接该关节，升级期间保持供电。");
                grid.Controls.Add(instruction, 0, 3); grid.SetColumnSpan(instruction, 2);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
                var confirm = new Button { Text = "开始升级", AutoSize = true };
                buttons.Controls.Add(confirm); buttons.Controls.Add(cancel);
                grid.Controls.Add(buttons, 0, 4); grid.SetColumnSpan(buttons, 2);
                dialog.Controls.Add(grid); dialog.CancelButton = cancel;
                byte[] version = null;
                confirm.Click += delegate
                {
                    try { version = FirmwareImage.ParseVersion(versionInput.Text); dialog.DialogResult = DialogResult.OK; }
                    catch (FormatException ex) { MessageBox.Show(dialog, ex.Message, "目标版本号"); versionInput.Focus(); }
                };
                return dialog.ShowDialog(this) == DialogResult.OK ? version : null;
            }
        }

        void BeginFirmwareUpgrade(int targetId, FirmwareImage image, byte[] version)
        {
            settingResult.Text = "正在启动固件升级…";
            firmwareUpgradeButton.Enabled = false;
            worker.UpgradeFirmware(targetId, image, version);
        }

        async Task VerifyFirmwareUpgradeForSmoke(string outputDirectory)
        {
            tabs.SelectedIndex = 1;
            if (firmwareUpgradeButton.Enabled) throw new Exception("断开时升级按钮仍可用");
            jointId.Value = 1;
            SelectForSmoke(connectionType, 1);
            ConnectClick();
            await WaitFor(delegate { return state == SessionState.Idle && firmwareUpgradeButton.Enabled; }, "升级模拟连接失败");
            var bytes = new byte[] { 0x00, 0x20, 0x00, 0x20, 0x09, 0x00, 0x04, 0x08, 0x00, 0xBF, 0x70, 0x47 };
            BeginFirmwareUpgrade(1, new FirmwareImage(bytes), FirmwareImage.ParseVersion("7D.0E.0A.97"));
            await WaitFor(delegate { return state == SessionState.UpgradingFirmware; }, "未进入升级状态");
            if (start.Enabled || executeSetting.Enabled || firmwareUpgradeButton.Enabled)
                throw new Exception("升级中仍可发送运动或设置指令");
            await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("固件升级完成"); }, "模拟升级未完成");
            if (!settingResult.Text.Contains("7D.0E.0A.97")) throw new Exception("升级结果缺少目标版本");
            SaveScreenshot(Path.Combine(outputDirectory, "firmware-upgrade.png"));
            ConnectClick();
            await WaitFor(delegate { return state == SessionState.Disconnected; }, "升级模拟断开失败");
            tabs.SelectedIndex = 0;
        }
    }
}
