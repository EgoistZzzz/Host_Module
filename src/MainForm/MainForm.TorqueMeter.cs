using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly TorqueMeterHistory meterHistory = new TorqueMeterHistory();
        readonly ConcurrentQueue<Action> meterUpdates = new ConcurrentQueue<Action>();
        readonly ComboBox meterPort = new SerialPortChoice { Name = "MeterSerialPort", DropDownStyle = ComboBoxStyle.DropDown };
        readonly TextBox meterBaud = new TextBox();
        readonly Button meterConnect = new UiButton { Text = "连接仪表" };
        readonly Button meterFind = new UiButton { Text = "查找", Name = "FindMeter", Dock = DockStyle.Fill };
        readonly Button meterApply = new UiButton { Text = "应用", Name = "ApplyMeterRate", Dock = DockStyle.Fill };
        readonly ComboBox meterFrequency = new ComboBox { Name = "MeterFrequency", DropDownStyle = ComboBoxStyle.DropDown };
        readonly MeterRate serialRate = new MeterRate();
        readonly Label meterStatus = LabelFor("未连接");
        readonly Label meterMeasured = LabelFor("实测  — Hz");
        TableLayoutPanel meterGrid;
        Task meterTask;
        CancellationTokenSource meterCancellation;
        string meterActivePort;

        void BuildMeterTab()
        {
            var tab = new TabPage("扭矩仪") { BackColor = UiTheme.AppBackground, Padding = Padding.Empty };
            tabs.TabPages.Add(tab);
            var card = Card("扭矩功率仪");
            card.Padding = new Padding(12, 30, 12, 6);
            tab.Controls.Add(card);
            meterGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 5, Margin = Padding.Empty };
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            for (int i = 0; i < meterGrid.RowCount; i++) meterGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            card.Controls.Add(meterGrid);
            meterPort.Text = "COM7";
            meterFind.Click += delegate { FindMeter(); };
            help.SetToolTip(meterFind, "按当前波特率查找响应 Modbus 只读查询的仪表（地址 1）。");
            AddMeterRow("仪表串口", EditableChoice(meterPort), 0, meterFind);
            AddMeterRow("波特率", Edit(meterBaud, TorqueMeter.DefaultBaud.ToString()), 1);

            meterFrequency.Items.Add("最快");
            foreach (int hz in new[] { 1, 5, 10, 15, 20, 25, 30, 50, 100 }) meterFrequency.Items.Add(MeterRate.Caption(hz));
            var rateEditor = new ReferenceTextBox();
            var rateField = EditableChoice(meterFrequency, rateEditor);
            rateEditor.ApplyRequested += delegate { ApplyMeterRate(); };
            help.SetToolTip(rateEditor, "选择最快或输入 1–1000 Hz，按回车或点击应用。实际速率受通信链路限制。");
            meterApply.ForeColor = UiTheme.Accent;
            meterApply.BackColor = UiTheme.AccentSubtle;
            meterApply.Click += delegate { ApplyMeterRate(); };
            meterFrequency.TextChanged += delegate { UpdateRateButton(); };
            AddMeterRow("目标频率", rateField, 2, meterApply);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var plot = new UiButton { Text = "测量曲线", Name = "ShowMeterCurves", Dock = DockStyle.Fill };
            plot.Click += delegate { monitorTabs.SelectedIndex = 2; usart.ShowCurveTab(); usart.Curves.ShowMeterCurves(); };
            ButtonStyle(meterConnect, "连接仪表", UiTheme.Accent);
            meterConnect.Click += delegate { ToggleMeter(); };
            actions.Controls.Add(meterConnect, 0, 0); actions.Controls.Add(plot, 1, 0);
            meterGrid.Controls.Add(actions, 0, 3); meterGrid.SetColumnSpan(actions, 3);
            var summary = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = UiTheme.SurfaceDisabled, Margin = Padding.Empty };
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            summary.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            summary.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            meterStatus.AutoEllipsis = false;
            meterStatus.UseMnemonic = false;
            meterMeasured.Visible = false;
            meterMeasured.AutoSize = true;
            meterMeasured.TextAlign = ContentAlignment.MiddleRight;
            meterMeasured.ForeColor = UiTheme.Muted;
            summary.Controls.Add(meterStatus, 0, 0); summary.Controls.Add(meterMeasured, 1, 0);
            meterGrid.Controls.Add(summary, 0, 4); meterGrid.SetColumnSpan(summary, 3);
            ShowMeterRate(); UpdateMeterRows();
            RefreshMeterPorts();
        }

        void AddMeterRow(string caption, Control field, int row, Button action = null)
        {
            meterGrid.Controls.Add(LabelFor(caption), 0, row);
            meterGrid.Controls.Add(field, 1, row);
            if (action == null) meterGrid.SetColumnSpan(field, 2);
            else meterGrid.Controls.Add(action, 2, row);
        }

        void UpdateRateButton()
        {
            meterApply.Enabled = meterFrequency.Text != MeterRate.Caption(serialRate.Hz);
        }

        void ShowMeterRate()
        {
            meterFrequency.Text = MeterRate.Caption(serialRate.Hz);
            UpdateRateButton();
        }

        bool ApplyMeterRate()
        {
            int value;
            if (!MeterRate.TryParse(meterFrequency.Text, out value))
            {
                MessageBox.Show(this, "请选择“最快”或输入 1 至 1000 的整数，单位为 Hz。", "目标频率",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            serialRate.Hz = value;
            ShowMeterRate();
            return true;
        }

        void UpdateMeterRows()
        {
            int dpi = LayoutDpi;
            Func<int, int> px = value => DisplayLayout.Pixels(value, dpi);
            int margin = px(3);
            int height = Math.Max(px(34), meterGrid.Font.Height + px(12));
            meterGrid.SuspendLayout();
            meterGrid.Parent.Padding = new Padding(px(11), Math.Max(px(30), meterGrid.Font.Height + px(10)), px(11), px(9));
            meterGrid.ColumnStyles[0].Width = px(78);
            meterGrid.ColumnStyles[2].Width = px(58);
            for (int row = 0; row < meterGrid.RowCount; row++)
            {
                meterGrid.RowStyles[row].Height = row == 3 ? height + px(6) : height;
                foreach (Control field in meterGrid.Controls)
                {
                    if (meterGrid.GetRow(field) != row) continue;
                    if (row == 3) {
                        field.Margin = new Padding(0, px(5), 0, px(5));
                        foreach (Control button in field.Controls)
                            button.Margin = button == meterConnect ? new Padding(0, 0, margin, 0) : new Padding(margin, 0, 0, 0);
                    }
                    else if (row == 4) {
                        field.Margin = new Padding(0, margin, 0, 0);
                        field.Padding = new Padding(px(8), 0, px(8), 0);
                    }
                    else if (meterGrid.GetColumn(field) > 0)
                        field.Margin = new Padding(meterGrid.GetColumn(field) == 2 ? px(6) : 0, margin, 0, margin);
                }
            }
            meterGrid.ResumeLayout(true);
            leftLayoutKey = null;
            ResizeLeftPanels();
        }

        void RefreshMeterPorts()
        {
            string previous = meterPort.Text;
            string[] entries = SerialPort.GetPortNames(); Array.Sort(entries, StringComparer.OrdinalIgnoreCase);
            meterPort.Items.Clear(); meterPort.Items.AddRange(entries);
            meterPort.Text = previous;
        }

        bool MeterUsesPort(string port)
        {
            return meterActivePort != null && meterTask != null &&
                string.Equals(meterActivePort, port.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        void FindMeter()
        {
            if (meterTask != null) return;
            int baud;
            if (!int.TryParse(meterBaud.Text, out baud) || baud <= 0) { SetMeterStatus("请输入有效波特率", error: true); return; }
            try {
                RefreshMeterPorts();
                if (SerialDiscovery.Show(this, meterPort, baud, ProbeKind.Meter,
                    p => usart.UsesSerialPort(p) || (state != SessionState.Disconnected && connectionType.SelectedIndex == 0 &&
                        string.Equals(ports.Text, p, StringComparison.OrdinalIgnoreCase))))
                    SetMeterStatus("已找到 " + meterPort.Text + "，请点击连接仪表");
            } catch (Exception ex) { SetMeterStatus(ex.Message, error: true); }
        }

        void ToggleMeter()
        {
            if (meterTask != null)
            {
                meterConnect.Enabled = false;
                meterCancellation.Cancel();
                return;
            }
            try
            {
                if (!ApplyMeterRate()) return;
                var rate = serialRate;
                Action<Action<TorqueReading>, Action<MeterState>, CancellationToken> read;
                RefreshMeterPorts();
                string port = meterPort.Text.Trim();
                int baud;
                if (port.Length == 0 || !int.TryParse(meterBaud.Text, out baud) || baud <= 0)
                    throw new ArgumentException("请输入仪表 COM 口和有效波特率。");
                if (usart.UsesSerialPort(port) || state != SessionState.Disconnected && connectionType.SelectedIndex == 0 &&
                    string.Equals(ports.Text.Trim(), port, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("该 COM 口已用于 CAN 或 USART，请为仪表选择独立端口。");
                read = (sample, status, stop) => TorqueMeter.ReadSerial(port, baud, sample, status, stop, rate);
                meterActivePort = port;
                usart.Curves.Browser.EnableMeter();
                meterHistory.Break();
                SetMeterStatus("正在连接…");
                SetMeterConnectionControls(true);
                meterCancellation = new CancellationTokenSource();
                var cancellation = meterCancellation.Token;
                meterTask = Task.Run(delegate
                {
                    try
                    {
                        double start = 0;
                        int frames = 0;
                        read(value => {
                            meterUpdates.Enqueue(() => meterHistory.Add(value));
                            if (frames++ == 0) start = value.Seconds;
                            double elapsed = value.Seconds - start;
                            if (elapsed >= 1) {
                                string text = "实测  " + ((frames - 1) / elapsed).ToString("F1") + " Hz";
                                meterUpdates.Enqueue(() => { meterMeasured.Text = text; meterMeasured.ForeColor = UiTheme.Accent; });
                                frames = 1; start = value.Seconds;
                            }
                        }, phase => {
                            frames = 0;
                            meterUpdates.Enqueue(() => UpdateMeterState(phase));
                        }, cancellation);
                    }
                    catch (Exception ex)
                    {
                        if (!cancellation.IsCancellationRequested) meterUpdates.Enqueue(() => SetMeterStatus("连接失败：" + ex.Message, error: true));
                    }
                });
            }
            catch (Exception ex) { SetMeterStatus(ex.Message, error: true); }
        }

        void UpdateMeterState(MeterState phase)
        {
            switch (phase)
            {
                case MeterState.Waiting: SetMeterStatus("已连接，等待仪表回包…"); break;
                case MeterState.Receiving: SetMeterStatus("正在接收", receiving: true); break;
                case MeterState.TimedOut:
                    meterHistory.Break();
                    SetMeterStatus("仪表回包超时，继续等待…", error: true);
                    break;
            }
        }

        void FitMeterStatus(int gridWidth)
        {
            Control summary = meterStatus.Parent;
            int dpi = LayoutDpi;
            int width = Math.Max(1, gridWidth - summary.Padding.Horizontal - summary.Margin.Horizontal -
                DisplayLayout.Pixels(4, dpi));
            int linesHeight = meterStatus.GetPreferredSize(new Size(width, 0)).Height;
            int height = Math.Max(DisplayLayout.Pixels(34, dpi), linesHeight + DisplayLayout.Pixels(12, dpi));
            if (meterGrid.RowStyles[4].Height != height) meterGrid.RowStyles[4].Height = height;
        }

        void SetMeterStatus(string text, bool receiving = false, bool error = false)
        {
            meterStatus.Text = text;
            meterStatus.ForeColor = error ? UiTheme.Danger : receiving ? UiTheme.Success : UiTheme.InkSecondary;
            meterMeasured.Visible = receiving;
            meterMeasured.Text = "实测  — Hz";
            meterMeasured.ForeColor = UiTheme.Muted;
            help.SetToolTip(meterStatus, text);
            leftLayoutKey = null;
            ResizeLeftPanels();
        }

        void SetMeterConnectionControls(bool running)
        {
            meterFind.Enabled = meterPort.Enabled = meterBaud.Enabled = !running;
            meterConnect.Enabled = true;
            meterConnect.Text = running ? "断开仪表" : "连接仪表";
            meterConnect.BackColor = running ? UiTheme.NeutralDark : UiTheme.Accent;
        }

        void DrainMeter()
        {
            Action update;
            while (meterUpdates.TryDequeue(out update)) update();
            if (meterTask == null || !meterTask.IsCompleted) return;
            if (meterCancellation.IsCancellationRequested) SetMeterStatus("未连接");
            meterCancellation.Dispose(); meterCancellation = null;
            meterTask = null; meterActivePort = null;
            SetMeterConnectionControls(false);
        }

        async Task StopMeterAsync()
        {
            if (meterTask == null) return;
            meterCancellation.Cancel();
            await meterTask;
            DrainMeter();
        }

        void SaveMeterSettings(SessionSettings settings)
        {
            settings.Set("meter.port", meterPort.Text);
            settings.Set("meter.baud", meterBaud.Text);
            settings.Set("meter.serialHz", serialRate.Hz);
        }

        void LoadMeterSettings(SessionSettings settings)
        {
            meterPort.Text = settings.Text("meter.port", meterPort.Text);
            meterBaud.Text = settings.Text("meter.baud", meterBaud.Text);
            serialRate.Hz = settings.Int("meter.serialHz", 0, 0, MeterRate.Maximum);
            ShowMeterRate();
        }
    }
}
