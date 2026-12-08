using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly ComboBox canNominal = new ComboBox(), canData = new ComboBox(), canSerial = new ComboBox(), canBrs = new ComboBox();
        readonly ComboBox classicFeedback = new ComboBox();
        readonly TextBox softwareSpeed = new TextBox(), softwareCurrent = new TextBox();
        readonly Button canDefaults = new MotorHost.UiButton();
        readonly Label canSettingsHint = new Label();
        bool resettingCanSettings;
        TableLayoutPanel canSettingsGrid;
        readonly Label canFrameFormat = LabelFor("");
        CanConnectionSettings ReadCanSettings()
        {
            return new CanConnectionSettings(SelectedProtocol.Fd ? CanConnectionSettings.NominalRates[canNominal.SelectedIndex] : 1000000,
                CanConnectionSettings.DataRates[canData.SelectedIndex], CanConnectionSettings.SerialRates[canSerial.SelectedIndex],
                SelectedProtocol.Fd && canBrs.SelectedIndex == 1, SelectedProtocol);
        }
        void ResetCanSettings()
        {
            if (state != SessionState.Disconnected) return;
            resettingCanSettings = true;
            canNominal.SelectedIndex = Array.IndexOf(CanConnectionSettings.NominalRates, 1000000);
            canData.SelectedIndex = Array.IndexOf(CanConnectionSettings.DataRates, 5000000);
            canSerial.SelectedIndex = Array.IndexOf(CanConnectionSettings.SerialRates, 1000000); canBrs.SelectedIndex = 0;
            softwareSpeed.Text = SelectedProtocol.Fd ? "100" : "61.1";
            softwareCurrent.Text = SelectedProtocol.Fd ? "19" : "2.8";
            resettingCanSettings = false; UpdatePreview();
        }
        void BuildCanSettingsTab()
        {
            var tab = new TabPage("CAN 设置") { BackColor = UiTheme.AppBackground, Padding = Padding.Empty }; tabs.TabPages.Add(tab);
            var card = Card("CAN 通信设置"); card.Margin = Padding.Empty; tab.Controls.Add(card);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 11, Margin = Padding.Empty };
            canSettingsGrid = grid;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 8; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (ComboBox box in new ComboBox[] { canNominal, canData, canSerial, canBrs }) box.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (int rate in CanConnectionSettings.NominalRates) canNominal.Items.Add(CanConnectionSettings.RateText(rate));
            foreach (int rate in CanConnectionSettings.DataRates) canData.Items.Add(CanConnectionSettings.RateText(rate));
            foreach (int rate in CanConnectionSettings.SerialRates) canSerial.Items.Add(rate.ToString());
            canBrs.Items.AddRange(new object[] { "关闭", "开启" });
            classicFeedback.DropDownStyle = ComboBoxStyle.DropDownList;
            classicFeedback.Items.AddRange(new object[] { "谐波 24/16/16 位", "行星 16/12/12 位" });
            classicFeedback.SelectedIndex = 0;
            grid.Controls.Add(LabelFor("帧格式"), 0, 0); grid.Controls.Add(canFrameFormat, 1, 0);
            grid.Controls.Add(LabelFor("仲裁域速率"), 0, 1); grid.Controls.Add(Choice(canNominal), 1, 1);
            grid.Controls.Add(LabelFor("数据域速率"), 0, 2); grid.Controls.Add(Choice(canData), 1, 2);
            grid.Controls.Add(LabelFor("BRS 速率切换"), 0, 3); grid.Controls.Add(Choice(canBrs), 1, 3);
            grid.Controls.Add(LabelFor("串口波特率"), 0, 4); grid.Controls.Add(Choice(canSerial), 1, 4);
            grid.Controls.Add(LabelFor("经典反馈布局"), 0, 5); grid.Controls.Add(Choice(classicFeedback), 1, 5);
            grid.Controls.Add(LabelFor("软件限速 (rpm)"), 0, 6); grid.Controls.Add(Edit(softwareSpeed, "100"), 1, 6);
            grid.Controls.Add(LabelFor("软件限流 (A)"), 0, 7); grid.Controls.Add(Edit(softwareCurrent, "19"), 1, 7);
            canDefaults.Text = "恢复默认设置"; canDefaults.Dock = DockStyle.Fill; canDefaults.FlatStyle = FlatStyle.Flat;
            canDefaults.FlatAppearance.BorderColor = UiTheme.Border; canDefaults.Margin = new Padding(2, 5, 2, 3);
            canDefaults.Click += delegate { ResetCanSettings(); }; grid.Controls.Add(canDefaults, 0, 8); grid.SetColumnSpan(canDefaults, 2);
            canSettingsHint.Dock = DockStyle.Fill; canSettingsHint.ForeColor = UiTheme.Muted; canSettingsHint.Padding = new Padding(0, 8, 0, 0);
            grid.Controls.Add(canSettingsHint, 0, 9); grid.SetColumnSpan(canSettingsHint, 2); card.Controls.Add(grid);
            ResetCanSettings();
            foreach (ComboBox box in new ComboBox[] { canNominal, canData, canSerial, canBrs })
                box.SelectedIndexChanged += delegate { if (!resettingCanSettings) UpdatePreview(); };
            classicFeedback.SelectedIndexChanged += delegate
            {
                if (state == SessionState.Disconnected && !SelectedProtocol.Fd) { ClearFeedback(); curves.SetProfile(SelectedProtocol); UpdatePreview(); }
            };
            softwareSpeed.TextChanged += delegate { if (!resettingCanSettings) UpdatePreview(); };
            softwareCurrent.TextChanged += delegate { if (!resettingCanSettings) UpdatePreview(); };
            help.SetToolTip(canSerial, "适配器串口速率；8 数据位、无校验、1 停止位、无流控。默认 1000000。");
            help.SetToolTip(canBrs, "开启后，CAN FD 数据段切换到所选数据域速率；关闭时不切换速率。");
        }
        void UpdateCanSettingsControls(bool offline)
        {
            canSerial.Enabled = canDefaults.Enabled = softwareSpeed.Enabled = softwareCurrent.Enabled = offline;
            canNominal.Enabled = canData.Enabled = canBrs.Enabled = offline && SelectedProtocol.Fd;
            classicFeedback.Enabled = offline && !SelectedProtocol.Fd;
            ShowCanSettingRow(2, SelectedProtocol.Fd);
            ShowCanSettingRow(3, SelectedProtocol.Fd);
            ShowCanSettingRow(5, !SelectedProtocol.Fd);
            canFrameFormat.Text = (SelectedProtocol.Fd ? "CAN FD" : "经典 CAN 2.0B") + "\r\n标准帧 (11 位)";
            canSettingsHint.Text = (offline ? "下次连接时生效；连接后锁定参数。" : "连接参数已锁定，断开后可修改。") +
                "\r\n目标关节需与所选速率一致。" + (SelectedProtocol.Fd ? "\r\nBRS 关闭时，数据段不切换速率。" : "\r\nE V1.2 固定 1 Mbit/s。反馈布局按设备说明选择。");
        }
        void ShowCanSettingRow(int row, bool visible)
        {
            if (canSettingsGrid == null) return;
            canSettingsGrid.RowStyles[row].Height = visible ? 36 * DeviceDpi / 96f : 0;
            foreach (Control child in canSettingsGrid.Controls)
                if (canSettingsGrid.GetRow(child) == row) child.Visible = visible;
        }

        void PopulateSettingChoices()
        {
            settings.Items.Clear();
            foreach (SettingKind kind in ProtocolSettings)
                settings.Items.Add(new SettingCommand(kind, 1, 2, SelectedProtocol).Name);
            settings.SelectedIndex = 0;
        }
        static float ReadSoftwareLimit(TextBox field, float maximum, string label)
        {
            float value = ReadFloat(field, label);
            if (!Protocol.IsFinite(value) || value < .1f || value > maximum)
                throw new ArgumentException(label + "须在 0.1～" + maximum.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 范围内。");
            return value;
        }

        void ChangeCanProtocol()
        {
            if (state != SessionState.Disconnected) return;
            ClearFeedback(); lastSubmitted = null;
            curves.SetProfile(SelectedProtocol);
            PopulateSettingChoices();
            modes.SelectedIndex = 0; hybridKp.Text = hybridKd.Text = hybridSpeed.Text = hybridFeed.Text = "0"; target.Text = "1"; speedLimit.Text = "1"; currentLimit.Text = "1"; duration.Text = "0";
            frequencies.SelectedIndex = Array.IndexOf(new int[] { 20, 25, 50, 100, 200 }, SelectedProtocol.DefaultFrequency);
            ResetCanSettings(); UpdateControls(); UpdatePreview();
            status.Text = SelectedProtocol.Name + " 未连接 · 编辑不会发送"; age.Text = "等待数据";
            feedbackRate.Text = remaining.Text = "—"; counts.Text = "TX 0    RX 0";
            settingResult.Text = "已选择 " + SelectedProtocol + "；连接后不会自动启动。";
        }
        void ChooseCustomCanSettingsForSmoke()
        {
            SelectForSmoke(canNominal, Array.IndexOf(CanConnectionSettings.NominalRates, 500000));
            SelectForSmoke(canData, Array.IndexOf(CanConnectionSettings.DataRates, 2000000));
            SelectForSmoke(canSerial, Array.IndexOf(CanConnectionSettings.SerialRates, 921600)); SelectForSmoke(canBrs, 1);
        }
        void VerifyCanSettingsOfflineForSmoke(string outputDirectory)
        {
            CanConnectionSettings options = ReadCanSettings();
            if (options.NominalBitRate != 1000000 || options.DataBitRate != 5000000 || options.SerialBaudRate != 1000000 || options.Brs)
                throw new Exception("CAN 初始设置与原程序不一致");
            if (!preview.Text.Contains("Byte2-5") || !preview.Text.Contains("Byte11-12") || !preview.Text.Contains("有效 10"))
                throw new Exception("发送预览缺少字节位置或补齐说明");
            tabs.SelectedIndex = 2; SaveScreenshot(Path.Combine(outputDirectory, "can-settings-default.png"));
            ChooseCustomCanSettingsForSmoke(); options = ReadCanSettings();
            if (options.NominalBitRate != 500000 || options.DataBitRate != 2000000 || options.SerialBaudRate != 921600 || !options.Brs ||
                !preview.Text.Contains("BRS 开启") || state != SessionState.Disconnected || lastSentMotion != null)
                throw new Exception("离线修改 CAN 设置产生发送或未更新预览");
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-custom.png")); canDefaults.PerformClick();
            options = ReadCanSettings();
            if (options.NominalBitRate != 1000000 || options.DataBitRate != 5000000 || options.SerialBaudRate != 1000000 || options.Brs)
                throw new Exception("恢复默认 CAN 设置失败");
            Size original = ClientSize; ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-small.png")); ClientSize = original;
            tabs.SelectedIndex = 0;
        }
        async Task VerifyCustomConnectionForSmoke(string outputDirectory)
        {
            int originalId = (int)jointId.Value, originalMode = modes.SelectedIndex;
            jointId.Value = 1; ChooseCustomCanSettingsForSmoke(); tabs.SelectedIndex = 2;
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Idle; }, "自定义 CAN 设置模拟连接失败");
            if (canNominal.Enabled || canBrs.Enabled || canDefaults.Enabled) throw new Exception("自定义连接后 CAN 参数未锁定");
            SelectForSmoke(modes, 0); target.Text = "1"; duration.Text = "0"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running && StatusCount >= 3; }, "自定义 CAN 设置未发送运动帧");
            bool brsMotion = false, brsEnable = false;
            foreach (DataGridViewRow row in logGrid.Rows)
            {
                if (Convert.ToString(row.Cells[1].Value) != "TX" || !row.Cells[4].ToolTipText.StartsWith("FD+B |")) continue;
                string data = Convert.ToString(row.Cells[4].Value);
                if (data.StartsWith("0x13 ")) brsMotion = true;
                if (data == "0x10 0x01") brsEnable = true;
            }
            ResetCanSettings();
            if (!brsMotion || !brsEnable || !ReadCanSettings().Brs || state != SessionState.Running)
                throw new Exception("BRS 未作用于实际发送或运行中恢复默认改变了连接快照");
            SaveScreenshot(Path.Combine(outputDirectory, "can-settings-connected.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "自定义 CAN 模拟停止失败");
            if (canNominal.Enabled || canDefaults.Enabled) throw new Exception("已连接空闲状态允许修改连接参数");
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "自定义 CAN 模拟断开失败");
            if (!canNominal.Enabled || !canData.Enabled || !canSerial.Enabled || !canBrs.Enabled || !canDefaults.Enabled)
                throw new Exception("断开后 CAN 设置未恢复可编辑");
            ResetCanSettings(); jointId.Value = originalId; SelectForSmoke(modes, originalMode); target.Text = "0"; tabs.SelectedIndex = 0;
            File.WriteAllText(Path.Combine(outputDirectory, "can-settings-wire-check.txt"),
                "PASS: simulation custom nominal 500000 / data 2000000 / serial 921600 / BRS on; traced motion and enable frames are FD+B; parameters locked until disconnect; reset during connection ignored; original defaults restored. No physical port opened.");
        }
    }
}
