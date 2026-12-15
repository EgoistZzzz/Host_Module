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
                    Title = "选择电机应用固件",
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
                Font = connectionHub.Font, AutoScaleMode = AutoScaleMode.None,
                BackColor = UiTheme.Surface, ShowIcon = false
            })
            {
                var area = Screen.FromControl(this).WorkingArea;
                Func<int,int> px = value => DisplayLayout.Pixels(value, LayoutDpi);
                int width = Math.Min(px(448), area.Width - px(32));
                int pad = px(16), gap = px(8), line = dialog.Font.Height;
                int labelWidth = TextRenderer.MeasureText("目标版本号", dialog.Font).Width + gap;
                int valueWidth = width - 2 * pad - labelWidth;
                var body = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
                int y = pad;
                Action<string,string> addRow = (key, value) =>
                {
                    int height = Math.Max(line, TextRenderer.MeasureText(value, dialog.Font,
                        new Size(valueWidth - gap, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height);
                    var caption = new Label { Text = key, ForeColor = UiTheme.Muted, TextAlign = ContentAlignment.MiddleLeft };
                    caption.SetBounds(pad, y, labelWidth, line + 2);
                    var content = new Label { Text = value, UseMnemonic = false, ForeColor = UiTheme.Ink };
                    content.SetBounds(pad + labelWidth, y, valueWidth, height + 2);
                    body.Controls.Add(caption); body.Controls.Add(content);
                    y += height + gap;
                };
                addRow("目标关节", "ID " + targetId + "   ·   CANFD");
                // A continuous filename may have no legal word break. Wrap only the displayed copy.
                var lines = new System.Text.StringBuilder();
                var elements = System.Globalization.StringInfo.GetTextElementEnumerator(file);
                string current = "";
                while (elements.MoveNext())
                {
                    string element = elements.GetTextElement();
                    if (current.Length > 0 && TextRenderer.MeasureText(current + element, dialog.Font,
                        Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width > valueWidth - gap)
                    {
                        lines.AppendLine(current);
                        current = "";
                    }
                    current += element;
                }
                addRow("固件文件", lines.Append(current).ToString());
                addRow("传输信息", image.Length.ToString("N0") + " 字节    ·    CRC16  0x" + image.Crc.ToString("X4"));
                y += gap;
                var versionInput = new TextBox { Name = "FirmwareTargetVersion",
                    ReadOnly = detected != null, MaxLength = 11, TabStop = detected == null };
                var field = Edit(versionInput, detected ?? nameVersion);
                field.Dock = DockStyle.None;
                int fieldHeight = Math.Max(px(32), line + gap);
                field.SetBounds(pad + labelWidth, y, valueWidth, fieldHeight);
                var target = new Label { Text = "目标版本号", ForeColor = UiTheme.Ink, TextAlign = ContentAlignment.MiddleLeft };
                target.SetBounds(pad, y, labelWidth, fieldHeight);
                body.Controls.Add(target); body.Controls.Add(field);
                y += fieldHeight + gap;
                Action<string,bool> note = (message, warning) =>
                {
                    int inset = warning ? gap : 0;
                    var label = new Label { Text = message, UseMnemonic = false, Padding = new Padding(inset),
                        ForeColor = warning ? Color.FromArgb(133, 77, 14) : UiTheme.Muted,
                        BackColor = warning ? Color.FromArgb(255, 248, 230) : UiTheme.Surface };
                    int height = TextRenderer.MeasureText(message, dialog.Font,
                        new Size(width - pad * 2 - inset * 2 - gap, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2 * inset + 2;
                    label.SetBounds(pad, y, width - 2 * pad, height);
                    body.Controls.Add(label);
                    y += height + gap;
                };
                note(source, detected != null && nameVersion.Length > 0 && nameVersion != detected);
                bool demo = connectionType.SelectedIndex == DemoAdapter;
                note(demo ? "模拟演示，不会写入实际设备。" :
                    "请确认目标已停机，总线仅连接该关节。升级期间请保持供电。", !demo);
                int buttonHeight = Math.Max(px(34), line + gap);
                var buttons = new Panel { Dock = DockStyle.Bottom, Height = buttonHeight + pad + gap };
                var cancel = new UiButton { DialogResult = DialogResult.Cancel };
                var confirm = new UiButton();
                ButtonStyle(cancel, "取消", UiTheme.Surface);
                cancel.ForeColor = UiTheme.Ink; cancel.FlatAppearance.BorderColor = UiTheme.Border;
                cancel.FlatAppearance.BorderSize = 1;
                ButtonStyle(confirm, "开始升级", UiTheme.Accent);
                cancel.Dock = confirm.Dock = DockStyle.None;
                confirm.SetBounds(width - pad - px(100), gap, px(100), buttonHeight);
                cancel.SetBounds(confirm.Left - gap - px(80), gap, px(80), buttonHeight);
                buttons.Controls.Add(cancel); buttons.Controls.Add(confirm);
                int maxHeight = area.Height - px(80);
                dialog.ClientSize = new Size(width + (y + buttons.Height > maxHeight ? SystemInformation.VerticalScrollBarWidth : 0),
                    Math.Min(maxHeight, y + buttons.Height));
                dialog.Controls.Add(body); dialog.Controls.Add(buttons); dialog.CancelButton = cancel;
                dialog.ActiveControl = detected == null ? (Control)versionInput : cancel;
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
    }
}
