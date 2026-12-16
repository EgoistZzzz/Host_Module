using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    public sealed partial class UsartView : UserControl
    {
        public readonly Receiver Receiver = new Receiver();
        public readonly CurveView Curves;
        readonly ComboBox source = new ComboBox(), ports = new SerialPortChoice(), baud = new ComboBox();
        readonly ComboBox logicRate = new ComboBox();
        enum InputSource { Serial, LogicUsb, Demo }
        InputSource SourceKind { get { return (InputSource)source.SelectedIndex; } }
        readonly FlowLayoutPanel serialOptions = new FlowLayoutPanel { AutoSize = false, Size = new Size(206, 34), WrapContents = false, Margin = Padding.Empty };
        readonly FlowLayoutPanel commonOptions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        internal int CommonOptionsWidth { get { return FieldGroupWidth(baudField) + FieldGroupWidth(sampleRateField); } }
        internal Rectangle BaudInputBounds { get {
            var field = baud.Parent;
            return new Rectangle(baudField.Left + field.Left, baudField.Top + field.Top, field.Width, field.Height);
        } }
        internal Rectangle CanIdInputBounds { get {
            if ((SourceKind == InputSource.LogicUsb) && !connectionSettingsCollapsed) {
                var field = sampleRate.Parent;
                return new Rectangle(sampleRateField.Left + field.Left - serialOptions.Width,
                    sampleRateField.Top + field.Top, field.Width, field.Height);
            }
            return BaudInputBounds;
        } }
        internal readonly MotorHost.MainForm.StatusDot ConnectionDot = new MotorHost.MainForm.StatusDot();
        Control baudField, sampleRateField, logicChannelField;
        readonly NumericUpDown logicChannel = new NumericUpDown { Minimum = 0, Maximum = 15, Value = 4, Width = 48 };
        readonly CheckBox logicInvert = new CheckBox { Text = "反相", AccessibleName = "UART 信号反相", AutoSize = true };
        readonly Label logicRateLabel = new Label(), logicChannelLabel = new Label();
        readonly FlowLayoutPanel logicOptions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(0) };
        readonly Label modeNote = new Label { AutoSize = true, MaximumSize = new Size(232, 0), ForeColor = Color.FromArgb(100, 115, 135), Margin = new Padding(0, 16, 0, 0) };
        readonly NumericUpDown sampleRate = new NumericUpDown { Minimum = 1, Maximum = 1000000, Value = (decimal)WireProtocol.DefaultSampleRate, Width = 92, ThousandsSeparator = true };
        readonly Button connect = new MotorHost.UiButton { Text = "连接", Name = "UsartConnect" }, record = new MotorHost.UiButton { Name = "UsartRecord", Text = "开始录波" }, refresh = new MotorHost.UiButton { Text = "查找" };
        internal ConnectionStrip ConnectionBar { get; private set; }
        readonly Label status = new Label(), recordStatus = new Label();
        readonly TextBox logs = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill };
        readonly TextBox rawBytes = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill };
        readonly TextBox diagnosis = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill };
        readonly DataGridView table = new DataGridView();
        readonly Label tableNote = new Label { AutoSize = true, Margin = new Padding(8, 4, 0, 0) };
        int tableChannels = -1;
        readonly TabControl tabs = new TabControl { Name = "UsartContentTabs", Dock = DockStyle.Fill };
        readonly CheckBox freezeTable = new CheckBox { Text = "冻结数据表", AutoSize = true };
        readonly Timer timer = new Timer { Interval = 33 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        SignalSample[] rows = new SignalSample[0];
        double lastStats, previousTime;
        long previousBytes, previousSamples;
        bool busy, closing;
        Task shutdown;
        Task receiverOperation = Task.FromResult(0);
        public Func<string, string> ValidateSerialPort;
        string previousState, previousRecordError;
        int previousSourceSelection = -1;
        public string ResultDirectory { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "records"); } }
        public UsartView()
        {
            Text = "扭矩酱"; Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleMode = AutoScaleMode.Inherit; Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(242, 245, 249);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(3) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); Controls.Add(root);
            var top = new ConnectionStrip { Name = "UsartConnectionBar",
                Dock = DockStyle.Fill, WrapContents = true, Padding = Padding.Empty, Margin = Padding.Empty, BackColor = Color.White };
            ConnectionBar = top;
            CurveView.AddButton(top, connect); connect.BackColor = MotorHost.UiTheme.Accent; connect.ForeColor = Color.White;
            SetupChoice(source, 160, new object[] { "实际串口", "DSLogic", "模拟演示" }); source.Name = "DataSource"; top.Controls.Add(ConnectionStrip.FlowChoice(source));
            ports.Name = "UsartPort"; baud.Name = "UsartBaud"; sampleRate.Name = "UsartSampleRate"; logicChannel.Name = "UsartLogicChannel";
            ports.Width = 112; ports.DropDownStyle = ComboBoxStyle.DropDown;
            var portField = MotorHost.MainForm.EditableChoice(ports); ConnectionStrip.SizeField(portField, 112); serialOptions.Controls.Add(portField); top.Controls.Add(serialOptions);
            CurveView.AddButton(serialOptions, refresh); refresh.Click += delegate {
                try {
                    RefreshPorts();
                    int speed;
                    if (!int.TryParse(baud.Text, out speed) || speed < 1200 || speed > WireProtocol.MaximumBaudRate)
                        throw new ArgumentException("请先填写有效波特率。");
                    SerialDiscovery.Show(this, ports, speed, ProbeKind.Usart, p => ValidateSerialPort != null && ValidateSerialPort(p) != null);
                } catch (Exception ex) { ShowError(ex); }
            };
            top.Controls.Add(commonOptions);
            SetupChoice(baud, 124, new object[] { "115200", "460800", "700000", "921600", "1000000", "1152000", "1200000", "2000000", "2500000", "3000000", "4000000", "6000000", "8000000", "10000000", "12000000", "15000000" }); baud.DropDownStyle = ComboBoxStyle.DropDown; baud.Text = WireProtocol.DefaultBaudRate.ToString(CultureInfo.InvariantCulture); baudField = AddField(commonOptions, "波特率", baud);
            sampleRate.AccessibleName = "采样率 (Hz)";
            sampleRate.Width = 124; sampleRateField = AddField(commonOptions, sampleRate.AccessibleName, sampleRate);
            logicChannelLabel.Text = "通道"; AlignConnectionLabel(logicChannelLabel, Font); logicChannelLabel.Margin = new Padding(2, 0, 2, 0); logicOptions.Controls.Add(logicChannelLabel);
            logicChannel.AccessibleName = "DSLogic 逻辑通道 D0～D15";
            logicChannel.Width = 64; logicChannelField = MotorHost.MainForm.NumberField(logicChannel); ConnectionStrip.SizeField(logicChannelField, 64); logicChannelField.Margin = new Padding(2, 2, 2, 2); logicOptions.Controls.Add(logicChannelField);
            logicRateLabel.Text = "逻辑采样率 (MS/s)"; AlignConnectionLabel(logicRateLabel, Font); logicRateLabel.Margin = new Padding(2, 0, 2, 0); logicOptions.Controls.Add(logicRateLabel);
            logicInvert.Margin = new Padding(3, 7, 2, 0);
            SetupChoice(logicRate, 72, new object[] { "100", "250", "500" }); logicRate.Name = "LogicSampleRate"; logicRate.AccessibleName = "DSLogic 逻辑采样率 MS/s";
            var rateField = ConnectionStrip.FlowChoice(logicRate); rateField.Margin = new Padding(2, 2, 2, 2); logicOptions.Controls.Add(rateField); logicOptions.Controls.Add(logicInvert); top.Controls.Add(logicOptions);
            source.SelectedIndexChanged += delegate { TickUi(); };
            connect.Click += async delegate {
                if (busy || closing) return;
                if (Receiver.Stats().Running) await DisconnectAsync(); else ConnectSelected();
            };
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); body.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.Controls.Add(body, 0, 0);
            record.Click += async delegate { await ToggleRecording(); };
            body.Controls.Add(tabs, 0, 0);
            Curves = new CurveView(Receiver, record);
            Curves.EnableSnapshotAction(async delegate { await StageCache(); }); var curveTab = new TabPage("通道曲线"); curveTab.Controls.Add(Curves); tabs.TabPages.Add(curveTab);
            var dataTab = new TabPage("数据打印"); var dataRoot = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            dataRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); dataRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize)); dataRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); dataTab.Controls.Add(dataRoot);
            var dataBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            dataBar.Controls.Add(freezeTable); dataBar.Controls.Add(tableNote); dataRoot.Controls.Add(dataBar, 0, 0);
            ConfigureTable(); dataRoot.Controls.Add(table, 0, 1); tabs.TabPages.Add(dataTab);
            var logTab = new TabPage("事件日志"); logs.BackColor = Color.White; logs.Font = new Font("Consolas", 10); logTab.Controls.Add(logs); tabs.TabPages.Add(logTab);
            var rawTab = new TabPage("原始接收 / 诊断");
            var rawRoot = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(8) };
            rawRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); rawRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 220)); rawRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            diagnosis.BackColor = Color.White; diagnosis.Font = Font; diagnosis.ScrollBars = ScrollBars.Vertical; rawRoot.Controls.Add(diagnosis, 0, 0);
            rawBytes.Font = new Font("Consolas", 10); rawBytes.BackColor = Color.White; rawRoot.Controls.Add(rawBytes, 0, 1); rawTab.Controls.Add(rawRoot); tabs.TabPages.Add(rawTab);
            status.Dock = DockStyle.Fill; status.AutoEllipsis = true; status.TextAlign = ContentAlignment.MiddleLeft; status.ForeColor = Color.FromArgb(80, 100, 124); root.Controls.Add(status, 0, 1);
            var recordTab = new TabPage("接收与记录") { BackColor = Color.White }; recordTab.Controls.Add(BuildRecordingPage()); tabs.TabPages.Add(recordTab);
            sampleRate.ValueChanged += delegate { lastStats = -1; TickUi(); };
            cacheSeconds.ValueChanged += delegate { lastStats = -1; TickUi(); };
            InitializeConnectionLayout();
            timer.Tick += delegate { TickUi(); }; timer.Start(); RefreshPorts();
            VisibleChanged += delegate { if (Visible) { lastStats = -1; TickUi(); } }; Log("JustFloat 就绪。选择实际串口、DSLogic 或模拟演示，再点击连接接收。仅接收，不发送电机指令。"); TickUi();
        }
        internal void SetSamplingHelp(ToolTip help)
        {
            const string hint = "按固件每秒发送的完整数据帧数填写。20,000 Hz 表示每帧间隔 50 μs。\n用于波形时间轴和录波时间，不改变固件发送速度。";
            help.SetToolTip(sampleRateField.Controls[0], hint);
            foreach (Control field in sampleRate.Parent.Controls)
                if (field is TextBox) { field.AccessibleName = sampleRate.AccessibleName; help.SetToolTip(field, hint); }
            help.SetToolTip(logicRateLabel, "DSLogic 每秒采集的电平点数，1 MS/s = 每秒 100 万点。");
        }
        static Control AddField(Control bar, string label, Control input)
        {
            var group = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            LabelAt(group, label);
            int width = input.Width;
            var combo = input as ComboBox; var number = input as NumericUpDown;
            Control field = combo != null ? MotorHost.MainForm.EditableChoice(combo) : number != null ? MotorHost.MainForm.NumberField(number) : input;
            ConnectionStrip.SizeField(field, width); group.Controls.Add(field); bar.Controls.Add(group); return group;
        }
        static void AlignConnectionLabel(Label label, Font font, int dpi = 96)
        {
            label.Font = font;
            label.AutoSize = false; label.Height = MotorHost.DisplayLayout.Pixels(34, dpi);
            label.Width = TextRenderer.MeasureText(label.Text, label.Font, Size.Empty, TextFormatFlags.NoPadding).Width +
                MotorHost.DisplayLayout.Pixels(2, dpi);
            label.Margin = new Padding(MotorHost.DisplayLayout.Pixels(6, dpi), 0, MotorHost.DisplayLayout.Pixels(3, dpi), 0);
            label.TextAlign = ContentAlignment.MiddleLeft;
        }
        static Label Heading(string text) { return new Label { Text = text, AutoSize = true, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), Margin = new Padding(0, 3, 0, 8) }; }
        static void SetupChoice(ComboBox box, int width, object[] values) { box.DropDownStyle = ComboBoxStyle.DropDownList; box.Width = width; box.Items.AddRange(values); box.SelectedIndex = 0; }
        static void LabelAt(Control bar, string text) { var label = new Label { Text = text }; AlignConnectionLabel(label, bar.Font); bar.Controls.Add(label); }
        void ConfigureTable()
        {
            table.Dock = DockStyle.Fill; table.VirtualMode = true; table.ReadOnly = true; table.AllowUserToAddRows = false; table.AllowUserToDeleteRows = false;
            table.AllowUserToResizeRows = false; table.RowHeadersVisible = false; table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            table.BackgroundColor = Color.White; table.BorderStyle = BorderStyle.None; table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            table.Font = new Font("Consolas", 10); table.ColumnHeadersDefaultCellStyle.Font = Font; table.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText;
            table.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            table.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            table.CellValueNeeded += delegate(object sender, DataGridViewCellValueEventArgs e) {
                if (e.RowIndex >= rows.Length) return; var sample = rows[e.RowIndex]; var culture = CultureInfo.InvariantCulture;
                if (e.ColumnIndex == 0) e.Value = sample.Segment;
                else if (e.ColumnIndex == 1) e.Value = sample.Index;
                else if (e.ColumnIndex == 2) e.Value = sample.Seconds.ToString("F6", culture);
                else if (e.ColumnIndex == 3 + tableChannels) e.Value = sample.Finite ? "有限" : "NaN/Inf";
                else e.Value = e.ColumnIndex - 3 < sample.Channels ? sample.Value(e.ColumnIndex - 3).ToString("G9", culture) : "—";
            };
            UpdateTableColumns(Receiver.Stats());
        }
        void UpdateTableColumns(ReceiverStats stats)
        {
            double rate = stats.Samples == 0 && !stats.Running ? (double)sampleRate.Value : stats.Rate;
            tableNote.Text = "JustFloat · 设定采样率 " + rate.ToString("N0", CultureInfo.InvariantCulture) + " Hz · " +
                (stats.Samples == 0 ? "尚无有效帧" : "已接收 " + stats.Samples.ToString("N0") + " 帧") + " · Ctrl+C 复制";
            int channels = stats.Channels;
            if (freezeTable.Checked && rows.Length > 0) channels = rows[rows.Length - 1].Channels;
            if (tableChannels == channels) return;
            tableChannels = channels; table.RowCount = 0; table.Columns.Clear();
            var names = new System.Collections.Generic.List<string>(new string[] { "数据段", "采样序号", "时间 (s)" });
            names.AddRange(FrameLayout.Columns(channels)); names.Add("数值状态");
            foreach (string name in names) {
                int index = table.Columns.Add(name, name); var column = table.Columns[index];
                column.SortMode = DataGridViewColumnSortMode.NotSortable; column.MinimumWidth = name.StartsWith("CH", StringComparison.Ordinal) ? 85 : 75;
            }

        }
        void RefreshPorts()
        {
            string selected = ports.Text;
            string[] list = SerialPort.GetPortNames(); Array.Sort(list, StringComparer.OrdinalIgnoreCase);
            ports.Items.Clear(); ports.Items.AddRange(list);
            ports.Text = selected;
        }
        void ConnectSelected()
        {
            if (busy || closing) return;
            try
            {
                int speed; if (!int.TryParse(baud.Text, out speed) || speed < 1200 || speed > WireProtocol.MaximumBaudRate) throw new ArgumentException("请填写 1200..15000000 的波特率，并与板端一致。");
                if (SourceKind == InputSource.LogicUsb) {
                    var settings = new DslogicSettings { Baud = speed, Channel = (int)logicChannel.Value, SampleRate = long.Parse(logicRate.Text, CultureInfo.InvariantCulture) * 1000000, Invert = logicInvert.Checked, BaudCorrection = SelectedBaudSettings.Copy() };
                    Receiver.StartDslogic(settings, (double)sampleRate.Value, timeSettings, (int)cacheSeconds.Value);
                }
                else {
                    bool demo = SourceKind == InputSource.Demo; if (!demo && string.IsNullOrWhiteSpace(ports.Text)) throw new ArgumentException("请选择实际 COM 口。");
                    if (!demo && ValidateSerialPort != null) {
                        string error = ValidateSerialPort(ports.Text.Trim()); if (error != null) throw new ArgumentException(error);
                    }
                    Receiver.Start(ports.Text.Trim(), speed, (double)sampleRate.Value, demo, null, demo ? null : timeSettings, (int)cacheSeconds.Value);
                }
                ResetSourceDisplay(); TickUi();
            }
            catch (Exception ex) { ShowError(ex); }
        }
        public void StartDemo() { source.SelectedIndex = (int)InputSource.Demo; ConnectSelected(); }
        public void StartDslogicFileTest(string file) {
            // 此入口仅用于仓库中的历史 10M 合成 DSL 冒烟样例；正常连接使用界面选择的 12M。
            source.SelectedIndex = (int)InputSource.LogicUsb; baud.Text = "10000000"; logicChannel.Value = 0; logicRate.SelectedIndex = 0;
            Receiver.StartDslogic(new DslogicSettings { CaptureFile = file, Baud = 10000000, Channel = 0 }, 20000, cacheSeconds: (int)cacheSeconds.Value); ResetSourceDisplay(); TickUi();
        }
        public void StartReplayFile(string path, TimerTimeSettings timer = null)
        {
            Receiver.Start("", WireProtocol.DefaultBaudRate, (double)sampleRate.Value, false, path, timer, (int)cacheSeconds.Value);
            ResetSourceDisplay(); TickUi();
        }
        public bool HasDslogicModes { get { return source.Items.Count == 3 && source.Items.Contains("DSLogic") && source.Items.Contains("实际串口"); } }
        public bool DslogicControlsInOrder { get {
            if (!(logicOptions.Visible || connectionSettingsCollapsed) || !logicOptions.ClientRectangle.Contains(logicChannelField.Bounds)) return false;
            if (logicChannelLabel.Right > logicChannelField.Left) return false;
            return logicChannelField.Right <= logicRateLabel.Left && logicRateLabel.Right <= logicRate.Parent.Left &&
                   logicRate.Parent.Right <= logicInvert.Left;
        } }
        public bool HasFirmwareDefaultSettings { get { return baud.Text == WireProtocol.DefaultBaudRate.ToString(CultureInfo.InvariantCulture) && baud.Items.Contains("12000000") && sampleRate.Value == (decimal)WireProtocol.DefaultSampleRate; } }
        void ResetSourceDisplay()
        {
            Curves.NewSource();
            rows = new SignalSample[0];
            table.RowCount = 0;
            previousBytes = previousSamples = 0;
            previousTime = clock.Elapsed.TotalSeconds;
            lastStats = -1;
            previousState = null;
        }
        async Task DisconnectAsync()
        { if (busy || closing) return; busy = true; TickUi(); try { await RunReceiverOperation(delegate { Receiver.Stop(); }); } catch (Exception ex) { ShowError(ex); } finally { busy = false; TickUi(); } }
        Task RunReceiverOperation(Action action)
        { receiverOperation = Task.Run(action); return receiverOperation; }
        async Task ToggleRecording()
        {
            if (busy || closing) return;
            try
            {
                if (Receiver.Stats().Recording)
                { busy = true; TickUi(); await RunReceiverOperation(delegate { Receiver.StopRecording(); }); var result = Receiver.Stats(); ReloadStagedCaptures(result.RecordingPath); Log(result.RecordingError ?? "录波已结束，已按来源暂存。"); }
                else
                {
                    string path = StagedUsartCapture.NewPath(StagingDirectory, true);
                    Receiver.StartRecording(path, SelectedSources()); Log("开始录波，结束后按来源加入暂存。");
                }
            }
            catch (Exception ex) { ShowError(ex); }
            finally { busy = false; TickUi(); }
        }
        async Task ConvertRecording()
        {
            string input, output; double rate = (double)sampleRate.Value; TimerTimeSettings timing;
            using (var dlg = new OpenFileDialog { Filter = "USART 录波|*.csv;*.bin|USART CSV|*.csv|原始二进制录波|*.bin" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                input = dlg.FileName;
            }
            if (Receiver.Stats().Recording && string.Equals(input, Receiver.Stats().RecordingPath, StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "请先结束该文件的记录。"); return; }
            if (!StagedUsartCapture.IsBinary(input)) { await SaveCsvCapture(input, true); return; }
            try { timing = SelectRecordingTime(input); if (timing == null) return; } catch (Exception ex) { ShowError(ex); return; }
            using (var dlg = new SaveFileDialog { Filter = "CSV 数据|*.csv", FileName = Path.GetFileNameWithoutExtension(input) + ".csv" }) { if (dlg.ShowDialog(this) != DialogResult.OK) return; output = dlg.FileName; }
            // CreateNew protects existing evidence; choose a new output name.
            try { var parsed = await Task.Run(delegate { return CsvData.ConvertBin(input, output, rate, timing); }); Log("BIN 转换完成：" + parsed.Samples + " 帧，无效或不完整帧 " + parsed.InvalidPayloads + "，设定采样率 " + rate.ToString("N0") + " Hz，TIMER 校正" + (timing.Enabled ? "开启。" : "关闭。")); }
            catch (Exception ex) { ShowError(ex); }
        }
        public void SaveVerificationReport(string path)
        { File.WriteAllText(path, Receiver.Stats().VerificationReport(), new UTF8Encoding(true)); }
        void ExportVerificationReport()
        {
            using (var dlg = new SaveFileDialog { Filter = "接收验证报告|*.txt", FileName = "USART_verify_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt" })
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    try { SaveVerificationReport(dlg.FileName); Log("接收验证报告已保存：" + dlg.FileName); } catch (Exception ex) { ShowError(ex); }
        }
        public void TickUi()
        {
            if (closing) return;
            ReceiverStats s;
            if (!Receiver.TryStats(out s)) return;
            bool locked = s.Running || busy;
            UpdateBaudSettingsNote();
            if (previousSourceSelection != source.SelectedIndex) {
                if (SourceKind == InputSource.LogicUsb) baud.Text = WireProtocol.DefaultBaudRate.ToString(CultureInfo.InvariantCulture);
                previousSourceSelection = source.SelectedIndex;
            }
            source.Enabled = baud.Enabled = sampleRate.Enabled = cacheSeconds.Enabled = !locked;
            connect.Enabled = !busy && !closing && (s.Running || !s.Recording);
            connect.Text = busy ? "处理中…" : s.Running ? "断开连接" : "连接";
            bool logic = SourceKind == InputSource.LogicUsb;
            serialOptions.Visible = !logic;
            ports.Parent.Visible = refresh.Visible = true;
            ports.Enabled = refresh.Enabled = !locked && SourceKind == InputSource.Serial;
            logicOptions.Visible = logic;
            logicChannel.Enabled = logicInvert.Enabled = !locked;
            logicRate.Enabled = !locked && SourceKind == InputSource.LogicUsb;
            logicRate.Parent.Visible = logicRateLabel.Visible = SourceKind == InputSource.LogicUsb;
            UpdateConnectionLayout();
            modeNote.Text = (logic
                ? "DSLogic D0..D15 接板端 TX，共地。\n采集时关闭占用设备的 DSView。\n门限 " + DslogicSettings.ThresholdText + "，UART 8N1。\n\n"
                : "板端 TX 接串口 RX，共地。\nUART 8N1，无校验、无流控。\n连接前关闭占用 COM 的软件。\n\n") +
                "按 JustFloat 帧长识别通道数。\n通道顺序对应固件数组下标。\n采样率决定时间轴和缓存时长。\n录波开关在通道曲线工具栏。";
            foreach (var box in captureSources) box.Enabled = !s.Recording && !busy;
            record.Enabled = !busy; record.Text = s.Recording ? "结束录波" : "开始录波";
            bool opening = s.State == "正在连接…" || s.State == "DSLogic USB 连接中";
            ConnectionDot.DotColor = s.Error != null ? MotorHost.UiTheme.Danger : !s.Running ? MotorHost.UiTheme.Muted
                : opening || busy ? MotorHost.UiTheme.Warning : MotorHost.UiTheme.Success;
            ConnectionDot.Pulse = s.Running && !opening && !busy && s.Error == null;
            ConnectionDot.AccessibleName = s.Error != null ? "USART 接收失败" : !s.Running ? "USART 未连接" : opening ? "USART 正在连接" : "USART 已连接";
            CheckStagedRecording(s);
            if (previousState != s.State) { Log(s.State + (s.Error == null ? "" : "：" + s.Error)); previousState = s.State; }
            if (s.RecordingError != null && s.RecordingError != previousRecordError) { Log("记录错误：" + s.RecordingError); previousRecordError = s.RecordingError; }
            if (!Visible) return;
            if (Curves.Visible) Curves.RequestRefreshData();
            double now = clock.Elapsed.TotalSeconds;
            if (now - lastStats < .25) return; lastStats = now;
            if (Curves.Visible) Curves.UpdateTiming(s, (double)sampleRate.Value, (int)cacheSeconds.Value);
            if (tabs.SelectedIndex == 1) UpdateTableColumns(s);
            if (tabs.SelectedIndex == 3) {
                string text = s.Diagnosis + "\r\n" + s.ProtocolFailure + "\r\n诊断日志：" + s.DiagnosticPath +
                    "\r\n设定采样率 " + s.Rate.ToString("N0") + " Hz，平均接收频率 " + s.AverageSamplesPerSecond.ToString("N0") + " Hz，平均接收速度 " + (s.AverageBytesPerSecond / 1000).ToString("F1") + " kB/s" +
                    "\r\n按当前编码估算 " + (s.ExpectedBytesPerSecond / 1000).ToString("F1") + " kB/s，线路占用 " + (s.LogicInput ? s.DecodeLineUsagePercent : s.LineUsagePercent).ToString("F1") + "%" +
                    "\r\n" + (s.DiagnosticError == null ? "下方为最近 512 字节 HEX / ASCII。" : s.DiagnosticError);
                if (s.LogicInput) text += "\r\nDSLogic " + s.LogicSampleRate / 1000000 + " MS/s，D" + s.LogicChannel +
                    "，实际解码 " + s.LogicDecodeBaud.ToString("0.###", CultureInfo.InvariantCulture) + " bit/s，逻辑样本 " + s.LogicSamples.ToString("N0") + "，停止位错 " + s.UartFramingErrors + "\r\n" + s.LogicTransport;
                diagnosis.Text = text; rawBytes.Text = Receiver.RawPreview();
            }
            if (tabs.SelectedIndex == 4) receiveStatistics.UpdateStatus(s);
            recordStatus.Text = (s.Recording ? "● 正在记录" : "记录已停止") + " · " + (s.RecordWritten / 1048576.0).ToString("F2") + " MiB" +
                (s.RecordingPath == null ? "\n尚未创建记录" : "\n" + Path.GetFileName(s.RecordingPath)) + (s.RecordDropped > 0 ? "\n存在记录丢弃，请核查元数据" : "") + (s.RecordingError != null ? "\n" + s.RecordingError : "");
            recordStatus.ForeColor = s.RecordDropped > 0 || s.RecordingError != null ? Color.Firebrick : Color.FromArgb(90, 110, 130);
            double elapsed = Math.Max(.001, now - previousTime), kb = (s.Bytes - previousBytes) / elapsed / 1000, hz = (s.Samples - previousSamples) / elapsed;
            previousTime = now; previousBytes = s.Bytes; previousSamples = s.Samples;
            string age = double.IsInfinity(s.LastValidAge) ? "尚无有效帧" : "距上次有效帧 " + s.LastValidAge.ToString("F2") + " s";
            status.Text = s.Bytes > 0 && s.Blocks == 0 ? s.Diagnosis + "  |  " + kb.ToString("F1") + " kB/s  |  请查看“原始接收 / 诊断”" :
                s.State + "  |  实收 " + Math.Max(0, hz).ToString("N0") + " Hz · " + Math.Max(0, kb).ToString("F1") + " kB/s  |  " + age + "  |  无效帧 " + s.InvalidPayloads + (s.Recording ? "  |  ● 录波中" : "") + " · 只接收";
            status.AccessibleDescription = status.Text;
            if (tabs.SelectedIndex == 1 && !freezeTable.Checked)
            {
                rows = Receiver.Recent(512);
                table.RowCount = rows.Length;
                table.Invalidate();
                if (rows.Length > 0)
                    table.FirstDisplayedScrollingRowIndex = Math.Max(0, rows.Length - Math.Max(1, table.DisplayedRowCount(false)));
            }
        }
        public void ShowCurveTab() { tabs.SelectedIndex = 0; }
        void Log(string message)
        { if (logs.TextLength > 60000) logs.Text = logs.Text.Substring(logs.TextLength - 30000); logs.AppendText(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine); }
        void ShowError(Exception ex) { Log("错误：" + ex.Message); MessageBox.Show(FindForm(), ex.Message, "USART 上位机"); }
        public async Task SetAutomaticLoggingAsync(bool enabled)
        {
            if (closing) return;
            if (busy) throw new InvalidOperationException("USART 正在处理连接或录波，请稍后切换日志。");
            busy = true; TickUi();
            try { await RunReceiverOperation(delegate { Receiver.SetAutomaticLogging(enabled); }); }
            finally { busy = false; TickUi(); }
        }
        public Task ShutdownAsync()
        {
            if (shutdown != null) return shutdown;
            closing = true; timer.Stop(); Enabled = false;
            Task pending = receiverOperation;
            Task pendingSnapshot = snapshotOperation;
            Task stopReceiver = Task.Run(async delegate {
                try { await pending.ConfigureAwait(false); }
                finally { Receiver.Stop(); }
            });
            shutdown = Task.WhenAll(stopReceiver, pendingSnapshot);
            return shutdown;
        }
        public bool UsesSerialPort(string port)
        { return Receiver.Stats().Running && SourceKind == InputSource.Serial && string.Equals(ports.Text.Trim(), port.Trim(), StringComparison.OrdinalIgnoreCase); }
        public void ShowRecordingTab() { tabs.SelectedIndex = 4; lastStats = -1; TickUi(); }
        protected override void Dispose(bool disposing)
        { if (disposing) { timer.Dispose(); Receiver.Dispose(); captureSettingsPopup.Dispose(); if (ConnectionBar != null && !ConnectionBar.IsDisposed) ConnectionBar.Dispose(); } base.Dispose(disposing); }
    }
}
