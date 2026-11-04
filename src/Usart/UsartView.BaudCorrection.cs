using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    public sealed partial class UsartView
    {
        UartBaudSettings liveBaudSettings = UartBaudSettings.Current125P();
        UartBaudSettings fileBaudSettings = new UartBaudSettings();
        readonly Label baudSettingsNote = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        UartBaudSettings SelectedBaudSettings { get { return SourceKind == InputSource.LogicFile ? fileBaudSettings : liveBaudSettings; } }

        void UpdateBaudSettingsNote()
        {
            int requested;
            try {
                if (!int.TryParse(baud.Text, out requested)) throw new ArgumentException();
                baudSettingsNote.Text = "DSLogic 解码 " + (SelectedBaudSettings.Resolve(requested) / 1000000).ToString("0.######", CultureInfo.InvariantCulture) +
                    "M · " + SelectedBaudSettings.Description;
            } catch (ArgumentException) { baudSettingsNote.Text = "请核对目标波特率和校正配置"; }
        }

        internal Form CreateBaudCorrectionDialog(UartBaudSettings initial, int requested, bool readOnly, Action<UartBaudSettings> accept)
        {
            var dialog = new Form { Text = "DSLogic 波特率校正", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(560, 390), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, Font = Font, AutoScaleMode = AutoScaleMode.Dpi,
                AutoScaleDimensions = new SizeF(96, 96), BackColor = Color.White };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); dialog.Controls.Add(layout);
            var mode = new ComboBox { Name = "BaudCorrectionMode" };
            SetupChoice(mode, 300, new object[] { "按填写值（不修正）", "GD32 分频修正", "手动实际波特率" }); mode.SelectedIndex = (int)initial.Mode;
            var clockMHz = new NumericUpDown { Name = "BaudCorrectionClockMHz", Minimum = 1, Maximum = 600, DecimalPlaces = 3, Value = (decimal)initial.ClockHz / 1000000, Width = 250 };
            var oversampling = new ComboBox { Name = "BaudCorrectionOversampling" };
            SetupChoice(oversampling, 250, new object[] { "8 倍", "16 倍" }); oversampling.SelectedIndex = initial.Oversampling == 8 ? 0 : 1;
            var manual = new NumericUpDown { Name = "BaudCorrectionManualBaud", Minimum = 1200, Maximum = (decimal)UartBaudSettings.MaximumDecodeBaud,
                DecimalPlaces = 3, Value = (decimal)initial.ManualBaud, Width = 250 };
            Control[] fields = { mode, clockMHz, oversampling, manual };
            string[] labels = { "修正方式", "MCU USART 时钟 (MHz)", "MCU 过采样模式", "实际波特率 (bit/s)" };
            for (int i = 0; i < fields.Length; i++) {
                layout.Controls.Add(new Label { Text = labels[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, i);
                Control wrapped = fields[i] is NumericUpDown ? MotorHost.MainForm.NumberField((NumericUpDown)fields[i]) : MotorHost.MainForm.EditableChoice((ComboBox)fields[i]);
                wrapped.Dock = DockStyle.Fill; layout.Controls.Add(wrapped, 1, i);
            }
            var preview = new Label { Name = "BaudCorrectionPreview", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            layout.Controls.Add(preview, 0, 4); layout.SetColumnSpan(preview, 2);
            Func<UartBaudSettings> value = delegate { return new UartBaudSettings { Mode = (UartBaudMode)mode.SelectedIndex,
                ClockHz = (long)(clockMHz.Value * 1000000), Oversampling = oversampling.SelectedIndex == 0 ? 8 : 16, ManualBaud = (double)manual.Value }; };
            Action update = delegate {
                mode.Parent.Enabled = !readOnly; clockMHz.Parent.Enabled = oversampling.Parent.Enabled = !readOnly && mode.SelectedIndex == 1;
                manual.Parent.Enabled = !readOnly && mode.SelectedIndex == 2;
                string result;
                try { double actual = value().Resolve(requested); result = "目标 " + requested + " → 解码 " + actual.ToString("0.###", CultureInfo.InvariantCulture) +
                    " bit/s；偏差 " + ((actual / requested - 1) * 100).ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) + "%"; }
                catch (ArgumentException ex) { result = ex.Message; }
                preview.Text = result + "\n\n实时默认当前 125P：USART 时钟 200 MHz、16 倍。\n分频修正依据库函数计算，并非自动测量；其他板子请核对参数。\nDSL 文件默认不修正，可按采集时的固件配置单独设置。\n仅影响 DSLogic 位解码；设置在本次会话有效。\nCOM、BIN 数据值和采样组率保持原有含义。" +
                    (readOnly ? "\n请断开接收后修改。" : "");
            };
            mode.SelectedIndexChanged += delegate { update(); }; clockMHz.ValueChanged += delegate { update(); };
            oversampling.SelectedIndexChanged += delegate { update(); }; manual.ValueChanged += delegate { update(); };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var ok = new MotorHost.UiButton { Name = "BaudCorrectionApply", Text = "应用", Width = 80, Height = 30, Enabled = !readOnly };
            var cancel = new MotorHost.UiButton { Text = readOnly ? "关闭" : "取消", Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
            actions.Controls.Add(ok); actions.Controls.Add(cancel); layout.Controls.Add(actions, 0, 5); layout.SetColumnSpan(actions, 2);
            dialog.AcceptButton = ok; dialog.CancelButton = cancel;
            ok.Click += delegate {
                try { UartBaudSettings selected = value(); selected.Resolve(requested); accept(selected); dialog.DialogResult = DialogResult.OK; dialog.Close(); }
                catch (ArgumentException ex) { MessageBox.Show(dialog, ex.Message, "波特率参数"); }
            };
            update(); return dialog;
        }

        void EditBaudCorrection()
        {
            int requested; if (!int.TryParse(baud.Text, out requested)) requested = WireProtocol.DefaultBaudRate;
            bool readOnly = Receiver.Stats().Running || busy;
            using (var dialog = CreateBaudCorrectionDialog(SelectedBaudSettings.Copy(), requested, readOnly, delegate(UartBaudSettings value) {
                if (SourceKind == InputSource.LogicFile) fileBaudSettings = value; else liveBaudSettings = value;
                UpdateBaudSettingsNote();
            })) dialog.ShowDialog(FindForm());
        }
    }
}
