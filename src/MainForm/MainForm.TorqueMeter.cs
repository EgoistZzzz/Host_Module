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
        readonly ComboBox meterMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox torquePlaces = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox speedPlaces = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox powerPlaces = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label meterValues = LabelFor(""), meterQuality = LabelFor("");
        bool StreamMode { get { return meterMode.SelectedIndex != 1; } }
        readonly string[] meterSpeeds = { "115200", "19200", "115200", "115200" };
        readonly int[] torqueDigitsByMode = { 1, 1, 1, 1 }, rpmDigitsByMode = { 3, 0, 0, 0 }, powerDigitsByMode = { 3, 1, 3, 3 };
        int lastMeterMode = 3;
        bool loadingMeter;
        readonly TextBox meterBaud = new TextBox();
        readonly Button meterConnect = new UiButton { Text = "连接仪表" };
        readonly Button meterRecord = new UiButton { Text = "开始录波", Dock = DockStyle.Fill, Enabled = false };
        Usart.CsvRecorder meterCsv;
        double recordStart, recordOrigin, recordLast;
        uint recordIndex;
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
            meterGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 11, Margin = Padding.Empty };
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            meterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            for (int i = 0; i < meterGrid.RowCount; i++) meterGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            card.Controls.Add(meterGrid);
            meterPort.Text = "COM7";
            meterFind.Click += delegate { FindMeter(); };
            help.SetToolTip(meterFind, "自动匹配串口、通信模式和常用波特率。");
            AddMeterRow("仪表串口", EditableChoice(meterPort), 0, meterFind);
            AddMeterRow("波特率", Edit(meterBaud, "115200"), 1);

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
            meterMode.Items.AddRange(new object[] { "模式 0 · HEX", "模式 1 · Modbus", "模式 2 · ASCII", "模式 3 · 高速" });
            torquePlaces.Items.AddRange(new object[] { "0 位", "1 位" });
            speedPlaces.Items.AddRange(new object[] { "0 位", "1 位", "2 位", "3 位" });
            powerPlaces.Items.AddRange(new object[] { "0 位", "1 位", "2 位", "3 位" });
            powerPlaces.SelectedIndex = 3;
            meterMode.SelectedIndex = 3; torquePlaces.SelectedIndex = 1; speedPlaces.SelectedIndex = 0;
            AddMeterRow("通信模式", Choice(meterMode), 2);
            AddMeterRow("目标频率", rateField, 3, meterApply);
            AddMeterRow("扭矩小数", Choice(torquePlaces), 4);
            AddMeterRow("转速小数", Choice(speedPlaces), 5);
            AddMeterRow("功率小数", Choice(powerPlaces), 6);
            help.SetToolTip(powerPlaces, "仅控制显示精度，曲线保留原始计算值。");
            meterMode.SelectedIndexChanged += delegate {
                if (loadingMeter || meterMode.SelectedIndex < 0) return;
                RememberMeterMode();
                ShowMeterMode();
            };

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            for (int i = 0; i < 3; i++) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var plot = new UiButton { Text = "测量曲线", Name = "ShowMeterCurves", Dock = DockStyle.Fill };
            plot.Click += delegate { monitorTabs.SelectedIndex = 2; usart.ShowCurveTab(); usart.Curves.ShowMeterCurves(meterMode.SelectedIndex == 2); };
            ButtonStyle(meterConnect, "连接仪表", UiTheme.Accent);
            meterConnect.Click += delegate { ToggleMeter(); };
            actions.Controls.Add(meterConnect, 0, 0); actions.Controls.Add(plot, 1, 0);
            meterRecord.Click += delegate {
                if (meterCsv != null) { DrainMeter(); FinishMeterCsv(); return; }
                try {
                    meterCsv = usart.StartMeterCsv(meterMode.SelectedIndex);
                    recordIndex = 0; recordStart = HostTime.Now;
                    meterRecord.Text = "结束录波";
                } catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法开始仪表录波"); }
            };
            help.SetToolTip(meterRecord, "单独录制仪表 CSV，结束后在 USART「接收与记录」中回放或另存。");
            actions.Controls.Add(meterRecord, 2, 0);
            meterGrid.Controls.Add(actions, 0, 7); meterGrid.SetColumnSpan(actions, 3);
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
            meterGrid.Controls.Add(summary, 0, 8); meterGrid.SetColumnSpan(summary, 3);
            meterQuality.AutoEllipsis = meterValues.AutoEllipsis = false;
            meterGrid.Controls.Add(meterValues, 0, 9); meterGrid.SetColumnSpan(meterValues, 3);
            meterGrid.Controls.Add(meterQuality, 0, 10); meterGrid.SetColumnSpan(meterQuality, 3);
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
            meterGrid.ColumnStyles[0].Width = Math.Max(px(78), TextRenderer.MeasureText("扭矩小数", meterGrid.Font).Width + px(4));
            meterGrid.ColumnStyles[2].Width = px(58);
            for (int row = 0; row < meterGrid.RowCount; row++)
            {
                bool show = row == 3 ? !StreamMode : row == 5 || row == 6 ? meterMode.SelectedIndex != 2 : true;
                meterGrid.RowStyles[row].Height = !show ? 0 : row == 7 ? height + px(6) : row >= 9 ? 0 : height;
                foreach (Control field in meterGrid.Controls)
                {
                    if (meterGrid.GetRow(field) != row) continue;
                    field.Visible = show;
                    if (row == 7) {
                        field.Margin = new Padding(0, px(5), 0, px(5));
                        foreach (Control button in field.Controls)
                            button.Margin = button == meterConnect ? new Padding(0, 0, margin, 0) : new Padding(margin, 0, 0, 0);
                    }
                    else if (row == 8) {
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
            if (!int.TryParse(meterBaud.Text, out baud) || baud <= 0) baud = 115200;
            try {
                RefreshMeterPorts();
                if (SerialDiscovery.Show(this, meterPort, baud, ProbeKind.MeterAuto,
                    p => usart.UsesSerialPort(p) || ((state != SessionState.Disconnected || detectingCan) && connectionType.SelectedIndex == SerialAdapter &&
                        string.Equals(ports.Text, p, StringComparison.OrdinalIgnoreCase)), match => {
                            meterMode.SelectedIndex = match.Mode;
                            meterBaud.Text = match.Baud.ToString();
                        }, !StreamMode))
                    SetMeterStatus("已找到 " + meterPort.Text + " · 模式 " + meterMode.SelectedIndex + " · " + meterBaud.Text + "，请点击连接仪表");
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
                if (!StreamMode && !ApplyMeterRate()) return;
                var rate = serialRate;
                Action<Action<TorqueReading>, Action<MeterState>, CancellationToken> read;
                RefreshMeterPorts();
                string port = meterPort.Text.Trim();
                int baud;
                if (port.Length == 0 || !int.TryParse(meterBaud.Text, out baud) || baud <= 0)
                    throw new ArgumentException("请输入仪表 COM 口和有效波特率。");
                if (usart.UsesSerialPort(port) || (state != SessionState.Disconnected || detectingCan) && connectionType.SelectedIndex == SerialAdapter &&
                    string.Equals(ports.Text.Trim(), port, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("该 COM 口已用于 CAN 或 USART，请为仪表选择独立端口。");
                int mode = meterMode.SelectedIndex;
                int torqueDigits = torquePlaces.SelectedIndex, speedDigits = speedPlaces.SelectedIndex, powerDigits = powerPlaces.SelectedIndex;
                var quality = new MeterQuality();
                usart.Curves.Browser.MeterDigits = new[] { torqueDigits, speedDigits, powerDigits };
                if (StreamMode)
                    read = (sample, status, stop) => TorqueMeter.ReadStream(port, baud, torqueDigits, speedDigits, sample, status, stop, mode, quality);
                else read = (sample, status, stop) => TorqueMeter.ReadSerial(port, baud, sample, status, stop, rate, quality);
                meterActivePort = port;
                usart.Curves.Browser.EnableMeter(mode == 2);
                meterHistory.Break();
                SetMeterStatus("正在连接…");
                SetMeterConnectionControls(true);
                meterCancellation = new CancellationTokenSource();
                var cancellation = meterCancellation.Token;
                meterTask = Task.Run(delegate
                {
                    try
                    {
                        double start = 0, nextDisplay = 0;
                        int frames = 0;
                        read(value => {
                            var capture = joint; if (capture != null) capture.Meter(value);
                            meterUpdates.Enqueue(() => AcceptMeterSample(value));
                            if (frames == 0 || value.Seconds >= nextDisplay) {
                                string values = value.TorqueNm.ToString("F" + torqueDigits) + " N·m";
                                if (mode != 2) values += "   " + value.SpeedRpm.ToString("F" + speedDigits) + " rpm   " +
                                    value.PowerKw.ToString("F" + powerDigits) + " kW";
                                string summary = quality.Summary();
                                meterUpdates.Enqueue(() => {
                                    int width = Math.Max(1, meterValues.Width);
                                    var bounds = new Size(width, 0);
                                    int oldHeight = meterValues.GetPreferredSize(bounds).Height + meterQuality.GetPreferredSize(bounds).Height;
                                    bool first = meterValues.Text.Length == 0;
                                    meterValues.Text = values; meterQuality.Text = summary;
                                    if (first || oldHeight != meterValues.GetPreferredSize(bounds).Height + meterQuality.GetPreferredSize(bounds).Height) {
                                        leftLayoutKey = null; ResizeLeftPanels();
                                    }
                                });
                                nextDisplay = value.Seconds + .2;
                            }
                            if (frames++ == 0) start = value.Seconds;
                            double elapsed = value.Seconds - start;
                            if (elapsed >= 1) {
                                string text = "实测  " + ((frames - 1) / elapsed).ToString("F1") + " Hz";
                                meterUpdates.Enqueue(() => { meterMeasured.Text = text; meterMeasured.ForeColor = UiTheme.Accent; });
                                frames = 1; start = value.Seconds;
                            }
                        }, phase => {
                            frames = 0;
                            string summary = quality.Summary();
                            meterUpdates.Enqueue(() => {
                                if (phase == MeterState.TimedOut) meterQuality.Text = summary;
                                UpdateMeterState(phase);
                            });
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
                    SetMeterStatus(StreamMode ? "未收到有效帧，请核对模式、波特率和串口。" : "仪表回包超时，继续等待…", error: true);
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
            if (meterGrid.RowStyles[8].Height != height) meterGrid.RowStyles[8].Height = height;
            foreach (var label in new[] { meterValues, meterQuality }) {
                int h = label.Text.Length == 0 ? 0 : label.GetPreferredSize(new Size(width, 0)).Height + DisplayLayout.Pixels(6, dpi);
                var row = meterGrid.RowStyles[meterGrid.GetRow(label)];
                if (row.Height != h) row.Height = h;
            }
        }

        void SetMeterStatus(string text, bool receiving = false, bool error = false)
        {
            if (!receiving) meterValues.Text = "";
            if (meterTask == null || text == "未连接") meterQuality.Text = "";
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
            meterRecord.Enabled = running;
            meterMode.Enabled = powerPlaces.Enabled = torquePlaces.Enabled = speedPlaces.Enabled = !running;
            meterFind.Enabled = meterPort.Enabled = meterBaud.Enabled = !running;
            meterConnect.Enabled = true;
            meterConnect.Text = running ? "断开仪表" : "连接仪表";
            meterConnect.BackColor = running ? UiTheme.NeutralDark : UiTheme.Accent;
        }

        void AcceptMeterSample(TorqueReading value)
        {
            meterHistory.Add(value);
            if (meterCsv == null || value.Seconds < recordStart) return;
            if (recordIndex == 0) recordOrigin = value.Seconds;
            float[] data = meterMode.SelectedIndex == 2 ? new[] { (float)value.TorqueNm } :
                new[] { (float)value.TorqueNm, (float)value.SpeedRpm, (float)value.PowerKw };
            meterCsv.Add(new[] { new Usart.SignalSample {
                Index = recordIndex++, Seconds = value.Seconds, SegmentSeconds = value.Seconds - recordOrigin,
                RawValues = data, ChannelCount = data.Length, BreakBefore = value.Seconds - recordLast > .65
            } });
            recordLast = value.Seconds;
        }

        void FinishMeterCsv()
        {
            var writer = meterCsv;
            if (writer == null) return;
            meterCsv = null;
            meterRecord.Text = "开始录波";
            using (writer) {
                double duration = recordLast - recordOrigin;
                string rate = recordIndex > 1 && duration > 0 ?
                    "\r\nnominal_sample_rate=" + ((recordIndex - 1) / duration).ToString("R", CultureInfo.InvariantCulture) : "";
                writer.Finish("samples=" + recordIndex + rate);
                usart.ShowMeterCsv(writer.PathName);
                if (writer.Error != null || writer.Dropped != 0)
                    MessageBox.Show(this, (writer.Error ?? "") + " 丢弃数据 " + writer.Dropped + " 条", "仪表录波异常");
            }
        }

        void DrainMeter()
        {
            Action update;
            while (meterUpdates.TryDequeue(out update)) update();
            if (meterCsv != null && meterCsv.Error != null) FinishMeterCsv();
            if (meterTask == null || !meterTask.IsCompleted || !meterUpdates.IsEmpty) return;
            FinishMeterCsv();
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

        void RememberMeterMode()
        {
            meterSpeeds[lastMeterMode] = meterBaud.Text;
            torqueDigitsByMode[lastMeterMode] = torquePlaces.SelectedIndex;
            rpmDigitsByMode[lastMeterMode] = speedPlaces.SelectedIndex;
            powerDigitsByMode[lastMeterMode] = powerPlaces.SelectedIndex;
        }

        void ShowMeterMode()
        {
            int mode = lastMeterMode = meterMode.SelectedIndex;
            meterBaud.Text = meterSpeeds[mode];
            torquePlaces.SelectedIndex = torqueDigitsByMode[mode];
            speedPlaces.SelectedIndex = rpmDigitsByMode[mode];
            powerPlaces.SelectedIndex = powerDigitsByMode[mode];
            SetMeterStatus(mode == 2 ? "ASCII 仅上传扭矩。" : mode == 1 ?
                "自动读取扭矩小数位。" : "扭矩和转速小数位须与仪表一致。");
            UpdateMeterRows();
        }

        void SaveMeterSettings(SessionSettings settings)
        {
            RememberMeterMode();
            settings.Set("meter.port", meterPort.Text);
            settings.Set("meter.mode", lastMeterMode);
            for (int i = 0; i < 4; i++) {
                string key = "meter." + i + ".";
                settings.Set(key + "baud", meterSpeeds[i]);
                settings.Set(key + "torque", torqueDigitsByMode[i]);
                settings.Set(key + "rpm", rpmDigitsByMode[i]);
                settings.Set(key + "power", powerDigitsByMode[i]);
            }
            settings.Set("meter.serialHz", serialRate.Hz);
        }

        void LoadMeterSettings(SessionSettings settings)
        {
            meterPort.Text = settings.Text("meter.port", meterPort.Text);
            for (int i = 0; i < 4; i++) {
                string key = "meter." + i + ".";
                string old = i == 1 ? settings.Text("meter.baud", "19200") :
                    i == 3 ? settings.Text("meter.streamBaud", "115200") : "115200";
                meterSpeeds[i] = settings.Text(key + "baud", old);
                torqueDigitsByMode[i] = settings.Int(key + "torque", i == 3 ? settings.Int("meter.torquePlaces", 1, 0, 1) : 1, 0, 1);
                rpmDigitsByMode[i] = settings.Int(key + "rpm", i == 0 ? 3 : i == 3 ? settings.Int("meter.speedPlaces", 0, 0, 3) : 0, 0, 3);
                powerDigitsByMode[i] = settings.Int(key + "power", i == 1 ? 1 : 3, 0, 3);
            }
            loadingMeter = true;
            try { meterMode.SelectedIndex = settings.Int("meter.mode", settings.Has("meter.baud") ? 1 : 3, 0, 3); }
            finally { loadingMeter = false; }
            ShowMeterMode();
            serialRate.Hz = settings.Int("meter.serialHz", 0, 0, MeterRate.Maximum);
            ShowMeterRate();
        }
    }
}
