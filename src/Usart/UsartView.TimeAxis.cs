using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    public sealed partial class UsartView
    {
        TimerTimeSettings timeSettings = TimerTimeSettings.Current125P();
        readonly Label timeSettingsNote = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        void UpdateTimeSettingsNote()
        {
            timeSettingsNote.Text = timeSettings.Enabled ? "接收：CH" + timeSettings.Channel + " · " +
                (timeSettings.ClockHz / 1000000).ToString("0.###", CultureInfo.InvariantCulture) + " MHz · " + (timeSettings.CountDown ? "下数" : "上数") : "名义时间";
        }
        internal Form CreateTimeAxisDialog(TimerTimeSettings initial, bool readOnly, Action<TimerTimeSettings> accept)
        {
            var dialog = new Form { Text = "USART 时间轴设置", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(480, 365), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, Font = Font, AutoScaleMode = AutoScaleMode.Dpi,
                AutoScaleDimensions = new SizeF(96, 96), BackColor = Color.White };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 7 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); dialog.Controls.Add(layout);
            var enabled = new CheckBox { Text = "使用 TIMER_CNT 相位校正", Checked = initial.Enabled, AutoSize = true, Dock = DockStyle.Fill };
            layout.Controls.Add(enabled, 0, 0); layout.SetColumnSpan(enabled, 2);
            var channel = new NumericUpDown { Minimum = 0, Maximum = 63, Value = initial.Channel, Width = 150 };
            var clockMHz = new NumericUpDown { Minimum = 0.001m, Maximum = 2000, DecimalPlaces = 3, Value = (decimal)(initial.ClockHz / 1000000), Width = 150 };
            var maxCount = new NumericUpDown { Minimum = 1, Maximum = 16777215, Value = initial.MaxCount, Width = 150 };
            var branch = new ComboBox(); SetupChoice(branch, 200, new object[] { "固定上数段", "固定下数段" }); branch.SelectedIndex = initial.CountDown ? 1 : 0;
            Control[] inputs = { channel, clockMHz, maxCount, branch };
            string[] names = { "TIMER 通道 (CH)", "计数时钟 (MHz)", "计数上限", "读取时的计数方向" };
            for (int i = 0; i < inputs.Length; i++) {
                layout.Controls.Add(new Label { Text = names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, i + 1);
                Control field = inputs[i] is NumericUpDown ? MotorHost.MainForm.NumberField((NumericUpDown)inputs[i]) : MotorHost.MainForm.EditableChoice((ComboBox)inputs[i]);
                field.Dock = DockStyle.Fill; field.Margin = new Padding(3); layout.Controls.Add(field, 1, i + 1);
            }
            var note = new Label { Text = "当前 125P 源码：CH0，200 MHz，0～4999；默认假定读取时处于上数段。\n仅作用于无版本 PCUR；通道换位请修改此处。异常值回退名义时间，原始数据不变。\n未发送方向位，不能跨上下数段还原时间，也不能实现 CAN 硬件同步。" +
                (readOnly ? "\n请断开接收后修改。" : ""), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(80, 102, 126) };
            layout.Controls.Add(note, 0, 5); layout.SetColumnSpan(note, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var ok = new MotorHost.UiButton { Text = "应用", Width = 80, Height = 30, Enabled = !readOnly };
            var cancel = new MotorHost.UiButton { Text = readOnly ? "关闭" : "取消", Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
            actions.Controls.Add(ok); actions.Controls.Add(cancel); layout.Controls.Add(actions, 0, 6); layout.SetColumnSpan(actions, 2);
            dialog.AcceptButton = ok; dialog.CancelButton = cancel;
            Action update = delegate { foreach (Control input in inputs) input.Parent.Enabled = enabled.Checked && !readOnly; enabled.Enabled = !readOnly; };
            enabled.CheckedChanged += delegate { update(); }; update();
            ok.Click += delegate {
                try {
                    var value = new TimerTimeSettings { Enabled = enabled.Checked, Channel = (int)channel.Value,
                        ClockHz = (double)clockMHz.Value * 1000000, MaxCount = (int)maxCount.Value, CountDown = branch.SelectedIndex == 1 };
                    if (value.Enabled) value.Validate((double)sampleRate.Value);
                    accept(value); dialog.DialogResult = DialogResult.OK; dialog.Close();
                } catch (ArgumentException ex) { MessageBox.Show(dialog, ex.Message, "时间轴参数"); }
            };
            return dialog;
        }
        void EditTimeAxis()
        {
            bool readOnly = Receiver.Stats().Running || busy;
            using (var dialog = CreateTimeAxisDialog(readOnly ? Receiver.ActiveTimerSettings : timeSettings, readOnly, delegate(TimerTimeSettings value) { timeSettings = value; UpdateTimeSettingsNote(); })) dialog.ShowDialog(FindForm());
        }
        TimerTimeSettings SelectRecordingTime(string input)
        {
            TimerTimeSettings saved = TimerTimeSettings.ReadRecording(input);
            if (saved != null) return saved;
            using (var dialog = CreateTimeAxisDialog(new TimerTimeSettings(), false, delegate(TimerTimeSettings value) { saved = value; })) {
                dialog.Text = "录波无时间轴元数据 · 请选择解释方式";
                return dialog.ShowDialog(FindForm()) == DialogResult.OK ? saved : null;
            }
        }
    }
}
