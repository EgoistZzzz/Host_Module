using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm : Form
    {
        readonly Color ink   = UiTheme.Ink;
        readonly Color muted = UiTheme.Muted;        readonly ComboBox connectionType = new ComboBox(), ports = new ComboBox(), modes = new ComboBox();
        readonly ComboBox frequencies = new ComboBox(), settings = new ComboBox();
        readonly ComboBox canProtocols = new ComboBox();
        MotorProfile SelectedProtocol
        {
            get
            {
                if (canProtocols.SelectedIndex != 1) return MotorProfile.CiH408;
                return classicFeedback.SelectedIndex == 1 ? MotorProfile.Can20BPlanetary : MotorProfile.Can20B;
            }
        }
        static readonly SettingKind[] FdSettings = { SettingKind.QueryId, SettingKind.QueryMcuId, SettingKind.ChangeId, SettingKind.SetZero, SettingKind.QueryVersion, SettingKind.QueryStatus };
        static readonly SettingKind[] ClassicSettings = { SettingKind.QueryId, SettingKind.ChangeId, SettingKind.SetZero, SettingKind.QueryVersion, SettingKind.QueryPosition };
        SettingKind[] ProtocolSettings { get { return SelectedProtocol.Fd ? FdSettings : ClassicSettings; } }
        SettingKind SelectedSettingKind
        { get { return ProtocolSettings[Math.Max(0, settings.SelectedIndex)]; } }
        readonly FlatIdNumber jointId = new FlatIdNumber(), newId = new FlatIdNumber();
        readonly Label settingHint = new Label();
        readonly TextBox settingResult = new TextBox();
        readonly Button executeSetting = new MotorHost.UiButton();
        readonly TabControl tabs = new TabControl();
        readonly TabControl monitorTabs = new TabControl();
        readonly FeedbackCurveView curves = new FeedbackCurveView();
        readonly ReferenceHistory sentReferences = new ReferenceHistory();
        readonly CanFeedbackHistory canFeedback = new CanFeedbackHistory();
        readonly PhaseCurrentHost.UsartView usart = new PhaseCurrentHost.UsartView();
        readonly ReferenceTextBox target = new ReferenceTextBox(), speedLimit = new ReferenceTextBox(), currentLimit = new ReferenceTextBox();
        readonly ReferenceTextBox hybridKp = new ReferenceTextBox(), hybridKd = new ReferenceTextBox(),
            hybridSpeed = new ReferenceTextBox(), hybridFeed = new ReferenceTextBox();
        readonly TextBox duration = new TextBox();
        readonly TextBox preview = new TextBox();
        readonly DataGridView logGrid = new DataGridView();
        readonly Label targetLabel = new Label(), feedbackPosition = new Label(), feedbackSpeed = new Label(), feedbackIq = new Label();
        readonly Label feedbackMode = new Label(), feedbackFault = new Label(), feedbackTemperature = new Label();
        readonly Label status = new Label(), counts = new Label(), inputHint = new Label();
        readonly Label positionError = new Label(), referenceStatus = new Label();
        MotionCommand lastSubmitted, lastSentMotion;
        bool awaitingReferenceSend;
        readonly Button connect = new MotorHost.UiButton(), refresh = new MotorHost.UiButton(), start = new MotorHost.UiButton(), apply = new MotorHost.UiButton(), stop = new MotorHost.UiButton();
        readonly Button query = new MotorHost.UiButton(), copy = new MotorHost.UiButton(), usePosition = new MotorHost.UiButton(), globalStop = new MotorHost.UiButton();
        readonly Timer timer = new Timer();
        readonly HostWorker worker;
        SessionState state = SessionState.Disconnected;
        Feedback lastFeedback;
        double feedbackAge = double.PositiveInfinity;
        bool closing;
        int preferredSidebarWidth = 300;
        public int StatusCount { get; private set; }

        public MainForm() : this(false) { }
        internal MainForm(bool isolatedLoggingPreferences)
        {
            Text = "电机调试上位机 · CAN / USART";
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
            BackColor = UiTheme.AppBackground;
            ClientSize = new Size(1440, 960); MinimumSize = new Size(780, 475);
            StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
            loggingPreferences = new LoggingPreferences(isolatedLoggingPreferences ? null : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config", "logging.ini"));
            worker = new HostWorker(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"), loggingPreferences.Can);
            BuildLayout(); usart.Curves.AttachReferences(sentReferences); usart.Curves.AttachFeedback(canFeedback); usart.Curves.AttachMeter(meterHistory); RefreshPorts(); UpdatePreview(); UpdateControls();
            InitializeLoggingSwitches();
            ShowSentReference();
            if (!isolatedLoggingPreferences) InitializeSessionSettings();
            timer.Interval = 80; timer.Tick += delegate { DrainEvents(); DrainMeter(); }; timer.Start();
            KeyDown += delegate(object sender, KeyEventArgs e)
            { if (e.KeyCode == Keys.Escape) { RequestStop(); e.Handled = true; } };
            usart.ValidateSerialPort = delegate(string port) {
                if (MeterUsesPort(port)) return "该 COM 口正用于扭矩功率仪，请为 USART 选择独立端口。";
                return state != SessionState.Disconnected && connectionType.SelectedIndex == 0 &&
                    string.Equals(ports.Text.Trim(), port.Trim(), StringComparison.OrdinalIgnoreCase) ?
                    "该 COM 口正用于 CAN 适配器，请为 USART 选择独立端口。" : null;
            };
            FormClosing += CloseModule;

        }

        void EnterReference()
        {
            if (!closing && state == SessionState.Running) ApplyClick(true);
            else ReferenceStatus("尚未运行，请点击开始发送");
        }

        SettingCommand ReadSetting() { return new SettingCommand(SelectedSettingKind, (int)jointId.Value, (int)newId.Value, SelectedProtocol); }
        void ExecuteSettingClick()
        {
            try
            {
                SettingCommand command = ReadSetting();
                if (!command.Supported) throw new ArgumentException("当前固件未实现此指令，仅允许预览。");
                if (!command.Profile.Fd && command.WritesFlash)
                {
                    if (MessageBox.Show(this, "请确认仅连接单个 CAN 2.0B 关节，且已按现场流程人工停机。设备没有禁能状态回读；零点/ID 写入不可撤回，超时不会自动重试。\r\n已确认停机并继续？",
                        "CAN 2.0B 单次设置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    command = new SettingCommand(command.Kind, command.JointId, command.NewId, command.Profile, true);
                }
                settingResult.Text = command.Name + "：等待设备应答…\r\n";
                executeSetting.Enabled = false; worker.ExecuteSetting(command);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "查询 / 设置", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        }
        void RefreshPorts()
        {
            string previous = ports.Text; ports.Items.Clear();
            try
            {
                string[] names = SerialPort.GetPortNames(); Array.Sort(names, StringComparer.OrdinalIgnoreCase);
                foreach (string name in names) ports.Items.Add(name);
                if (ports.Items.Contains(previous)) ports.SelectedItem = previous;
                else if (ports.Items.Contains("COM8")) ports.SelectedItem = "COM8";
                else if (ports.Items.Count > 0) ports.SelectedIndex = 0;
            }
            catch (Exception ex) { AddLog("读取串口列表失败：" + ex.Message); }
        }
        static float ReadFloat(TextBox input, string name)
        {
            float result;
            if (!float.TryParse(input.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                throw new ArgumentException("请输入有效的" + name + "，小数点使用 . 。");
            return result;
        }
        MotionCommand ReadCommand()
        {
            MotionMode mode = (MotionMode)modes.SelectedIndex;
            var profile = SelectedProtocol;
            double seconds;
            if (!double.TryParse(duration.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) throw new ArgumentException("请输入有效运行时长。");
            float reference = ReadFloat(target, "参考值");
            float speed = mode == MotionMode.Position ? ReadFloat(speedLimit, "速度上限") : 1;
            float current = mode == MotionMode.Speed || mode == MotionMode.Position ? ReadFloat(currentLimit, "电流参考限幅") : 1;
            bool mixed = mode == MotionMode.Hybrid;
            float mixedSpeed = mixed ? ReadFloat(hybridSpeed, "速度参考") : 0;
            float maxSpeed = ReadSoftwareLimit(softwareSpeed, profile.MaxSpeed, "软件限速");
            float maxCurrent = ReadSoftwareLimit(softwareCurrent, profile.MaxCurrent, "软件限流");
            if ((mode == MotionMode.Speed && Math.Abs(reference) > maxSpeed) ||
                (mode == MotionMode.Position && speed > maxSpeed) || (mixed && Math.Abs(mixedSpeed) > maxSpeed))
                throw new ArgumentException("目标或限速超过 CAN 设置中的软件限速。");
            if ((mode == MotionMode.Current && Math.Abs(reference) > maxCurrent) ||
                ((mode == MotionMode.Speed || mode == MotionMode.Position) && current > maxCurrent))
                throw new ArgumentException("目标或限流超过 CAN 设置中的软件限流。");
            return new MotionCommand((int)jointId.Value, mode, reference, speed, current, seconds,
                profile.Fd ? new int[] { 20, 25, 50, 100, 200 }[frequencies.SelectedIndex] : 200, profile,
                mixed ? ReadFloat(hybridKp, "KP") : 0, mixed ? ReadFloat(hybridKd, "KD") : 0,
                mixedSpeed, mixed ? ReadFloat(hybridFeed, "前馈") : 0, ReadWaveform());
        }
        void ResetMotionReferences()
        { target.Text = hybridKp.Text = hybridKd.Text = hybridSpeed.Text = hybridFeed.Text = "0"; }

        void UpdatePreview()
        {
            UpdateModeRows();
            targetLabel.Text = SelectedWave != MotionWaveKind.None
                ? (modes.SelectedIndex == (int)MotionMode.Speed ? "转速幅值 (rpm)" : "角度幅值 (°)")
                : modes.SelectedIndex == 0 ? "输出轴转速 (rpm)" : modes.SelectedIndex == 2 ? "目标 Iq 电流 (A)" : "输出轴角度 (°)";
            MotorProfile profile = SelectedProtocol;
            inputHint.Text = modes.SelectedIndex == 3
                ? (profile.Fd ? "混合输出由位置误差、速度误差和前馈共同决定。KP/KD 步进 0.1，前馈为整数。" : "位置和转速会换算为 rad 与 rad/s，前馈单位 Nm。")
                : modes.SelectedIndex == 1 ? "角度相对零点，范围 ±" + profile.MaxPosition.ToString(CultureInfo.InvariantCulture) + "°。"
                : modes.SelectedIndex == 2 ? "Iq 目标受软件限流约束。" : "转速和 Iq 上限可在 CAN 设置调整。";
            if (SelectedWave == MotionWaveKind.Trapezoid) inputHint.Text = "从 0 升至目标，保持后降至 0，完成后停止。";
            else if (SelectedWave != MotionWaveKind.None) inputHint.Text = "以 0 为中心，在正负幅值间变化。";
            if (!profile.Fd) inputHint.Text += "\r\n5 ms 发送一次；停发后禁能状态未知。";
            inputHint.ForeColor = muted;
            try
            {
                if (tabs.SelectedIndex == 1)
                {
                    SettingCommand setting = ReadSetting(); settingHint.Text = setting.Hint;
                    CanFrame frame = ReadCanSettings().FormatFrame(setting.Frame());
                    preview.Text = setting.Name + "\r\n" + FramePreview(frame) + "\r\n" + SendPreview.CompleteLine(frame);
                }
                else
                {
                    MotionCommand command = ReadCommand();
                    bool varying = command.Waveform.Kind != MotionWaveKind.None;
                    var first = varying ? command.AtTarget(command.Waveform.ValueAt(command.Target, 0)) : command;
                    CanFrame frame = ReadCanSettings().FormatFrame(first.Frame(0));
                    preview.Text = (varying ? WaveNames[(int)command.Waveform.Kind] + " · 首点示例\r\n" : "") +
                        command.FrequencyHz + " Hz · " + FramePreview(frame) + (profile.Fd ?
                        "\r\n启停 Byte1：0x10\r\nByte2：使能 0x01 / 禁能 0x00\r\n" : "\r\n控制帧直接使能；停止=取消发送\r\n") + SendPreview.CompleteLine(frame);
                }
                preview.ForeColor = ink;
            }
            catch (Exception ex)
            {
                preview.Text = "参数错误：" + ex.Message; preview.ForeColor = UiTheme.Danger;
                if (tabs.SelectedIndex == 1) settingHint.Text = ex.Message;
                else { inputHint.Text = ex.Message; inputHint.ForeColor = UiTheme.Danger; }
            }
            ResizeLeftPanels();
        }
        static string FramePreview(CanFrame frame)
        {
            return SendPreview.Describe(frame);
        }
        void CopyFeedbackAngle()
        {
            if (lastFeedback != null && lastFeedback.Finite && feedbackAge < 500)
            {
                awaitingReferenceSend = false;
                target.Text = lastFeedback.Position.ToString("0.######", CultureInfo.InvariantCulture);
                ReferenceStatus("已填入角度，按 Enter 或点击应用");
            }
        }
        void ReferenceStatus(string text) { referenceStatus.Text = text; help.SetToolTip(referenceStatus, text); }
        void ReferenceEdited()
        {
            UpdatePreview();
            awaitingReferenceSend = false;
            if (state != SessionState.Running) return;
            try
            {
                MotionCommand command = ReadCommand();
                ReferenceStatus(command.SameReferences(lastSubmitted) ? "参考值未变化" : "已编辑，按 Enter 应用新目标");
            }
            catch (ArgumentException)
            { ReferenceStatus("输入无效，继续发送上次参考"); }
        }
        void SubmitReference(MotionCommand command)
        {
            if (state != SessionState.Running) return;
            if (command.SameReferences(lastSubmitted)) { ReferenceStatus("参考值未变化，继续发送"); return; }
            lastSubmitted = command; awaitingReferenceSend = true;
            ReferenceStatus("等待下一帧发送新参考"); worker.Apply(command);
        }
        void ShowSentReference()
        {
            ShowFeedbackReferences();
            if (lastSentMotion == null || lastSentMotion.JointId != (int)jointId.Value)
            { positionError.Text = "—"; return; }
            if ((lastSentMotion.Mode == MotionMode.Position || lastSentMotion.Mode == MotionMode.Hybrid) && lastFeedback != null &&
                (lastFeedback.Mode == lastSentMotion.FirmwareMode || !lastFeedback.Profile.Fd) && lastFeedback.Finite)
            {
                positionError.Text = feedbackAge < 500 ? ((double)lastSentMotion.Target - lastFeedback.Position).ToString("0.###", CultureInfo.InvariantCulture) + " °" : "反馈已过期";
                help.SetToolTip(positionError, "最近发送的位置目标 − 输出轴累计角度反馈。");
            }
            else positionError.Text = "—";
        }
        void ShowFeedbackReferences()
        {
            MotionCommand sent = lastSentMotion != null && lastSentMotion.JointId == (int)jointId.Value &&
                lastSentMotion.Mode == (MotionMode)modes.SelectedIndex ? lastSentMotion : null;
            string angle = "—", speed = "—", current = "—";
            if (sent != null)
            {
                if (sent.Mode == MotionMode.Position || sent.Mode == MotionMode.Hybrid) angle = sent.Target.ToString("G7", CultureInfo.InvariantCulture);
                if (sent.Mode == MotionMode.Speed) speed = sent.Target.ToString("G7", CultureInfo.InvariantCulture);
                else if (sent.Mode == MotionMode.Position) speed = "±" + sent.SpeedLimit.ToString("G7", CultureInfo.InvariantCulture);
                else if (sent.Mode == MotionMode.Hybrid) speed = sent.HybridSpeed.ToString("G7", CultureInfo.InvariantCulture);
                if (sent.Mode == MotionMode.Current) current = sent.Target.ToString("G7", CultureInfo.InvariantCulture);
                else if (sent.Mode != MotionMode.Hybrid) current = "±" + sent.CurrentLimit.ToString("G7", CultureInfo.InvariantCulture);
            }
            feedbackPosition.Text = (lastFeedback == null ? "—" : lastFeedback.Position.ToString("0.000", CultureInfo.InvariantCulture)) + " / " + angle;
            feedbackSpeed.Text = (lastFeedback == null ? "—" : lastFeedback.Speed.ToString("0.000", CultureInfo.InvariantCulture)) + " / " + speed;
            feedbackIq.Text = (lastFeedback == null ? "—" : lastFeedback.Iq.ToString("0.00", CultureInfo.InvariantCulture)) + " / " + current;
            string source = state == SessionState.Running ? "斜杠右侧为最近成功发送的" : "当前未运行；斜杠右侧保留最近成功发送的";
            help.SetToolTip(feedbackPosition, feedbackPosition.Text + " °\r\n左侧为反馈；" + source + "位置目标，无对应目标时为 —。不是设备内部目标读回。");
            help.SetToolTip(feedbackSpeed, feedbackSpeed.Text + " rpm\r\n左侧为反馈；" + source + "速度参考，位置模式的 ± 数值为轴速度上限，无对应参考时为 —。");
            help.SetToolTip(feedbackIq, feedbackIq.Text + " A\r\n左侧为反馈；" + source + "Iq 目标，速度/位置模式的 ± 数值为 Iq 参考限幅。");
        }
        void ClearFeedback(bool clearCurves = true)
        {
            if (clearCurves) { curves.Clear(); sentReferences.Clear(); canFeedback.Clear(); }
            lastFeedback = null; feedbackAge = double.PositiveInfinity;
            lastSentMotion = lastSubmitted = null; awaitingReferenceSend = false;
            positionError.Text = "—";
            foreach (Label label in new Label[] { feedbackMode, feedbackFault, feedbackTemperature }) label.Text = "—";
            ShowFeedbackReferences();
        }
        void ConnectClick()
        {
            if (state != SessionState.Disconnected) { connect.Enabled = false; worker.Disconnect((int)jointId.Value); return; }
            if (connectionType.SelectedIndex == 0 && string.IsNullOrWhiteSpace(ports.Text))
            { MessageBox.Show(this, "没有可用串口。插入适配器后点击刷新，或选择模拟演示。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (connectionType.SelectedIndex == 0 && usart.UsesSerialPort(ports.Text))
            { MessageBox.Show(this, "该 COM 口正用于 USART 接收，请为 CAN 适配器选择独立端口。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (connectionType.SelectedIndex == 0 && MeterUsesPort(ports.Text))
            { MessageBox.Show(this, "该 COM 口正用于扭矩功率仪，请为 CAN 适配器选择独立端口。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            ClearFeedback(); StatusCount = 0;
            connect.Enabled = false; state = SessionState.Configuring; UpdateControls();
            worker.Connect(connectionType.SelectedIndex == 1, ports.Text, (int)jointId.Value, ReadCanSettings());
        }
        void StartClick()
        {
            try { MotionCommand command = ReadCommand(); lastSubmitted = command; start.Enabled = false; worker.Start(command); }
            catch (CiH408GainPrecisionException) { UpdatePreview(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "参数检查", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        }
        void ApplyClick(bool fromKeyboard = false)
        {
            try { SubmitReference(ReadCommand()); }
            catch (CiH408GainPrecisionException ex)
            {
                UpdatePreview();
                ReferenceStatus("增益未应用，继续发送上次参考");
                AddLog("新目标未应用：" + ex.Message);
            }
            catch (Exception ex)
            {
                if (fromKeyboard) { ReferenceStatus("参数无效，请检查输入"); AddLog("新目标未应用：" + ex.Message); }
                else MessageBox.Show(this, ex.Message, "参数检查", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        void RequestStop()
        {
            awaitingReferenceSend = false;
            if (!closing && state != SessionState.Disconnected) worker.Stop((int)jointId.Value);
        }

        void UpdateControls()
        {
            bool idle = state == SessionState.Idle, offline = state == SessionState.Disconnected, running = state == SessionState.Running;
            // Status dot: grey=disconnected, amber=connecting, green=running, blue=idle
            Color dotColor = offline ? UiTheme.Muted :
                             running ? UiTheme.Success :
                             (state == SessionState.Configuring || state == SessionState.Enabling) ? UiTheme.Warning :
                             UiTheme.Accent;
            UpdateCanDot(dotColor, running);
            UpdateCanSettingsControls(offline);
            canProtocols.Enabled = offline;
            stop.Text = SelectedProtocol.Fd ? "停止并禁能" : "停止发送";
            globalStop.Text = SelectedProtocol.Fd ? "停止并禁能\r\nEsc" : "停止发送\r\nEsc";
            start.Text = SelectedProtocol.Fd ? "开始发送 · 自动使能" : "开始发送 · 控制帧使能";
            connectionType.Enabled = offline; ports.Enabled = offline && connectionType.SelectedIndex == 0; refresh.Enabled = offline;
            jointId.Enabled = offline || idle; modes.Enabled = offline || idle;
            connect.Text = offline ? "连接" : "断开连接"; connect.Enabled = true;
            query.Enabled = idle; start.Enabled = idle && modes.SelectedIndex >= 0; apply.Enabled = running; stop.Enabled = globalStop.Enabled = !offline;
            waveChoice.Enabled = offline || idle || running;
            waveFrequency.Enabled = waveRise.Enabled = waveHold.Enabled = waveFall.Enabled = waveChoice.Enabled;
            duration.Enabled = offline || idle;
            frequencies.Enabled = (offline || idle) && SelectedProtocol.Fd;
            target.Enabled = (offline || idle || running) && modes.SelectedIndex >= 0;
            hybridKp.Enabled = hybridKd.Enabled = hybridSpeed.Enabled = hybridFeed.Enabled = target.Enabled && modes.SelectedIndex == 3;
            currentLimit.Enabled = (offline || idle || running) && modes.SelectedIndex < 2;
            speedLimit.Enabled = (offline || idle || running) && modes.SelectedIndex == 1;
            firmwareUpgradeButton.Visible = SelectedProtocol.Fd;
            firmwareUpgradeButton.Enabled = idle && SelectedProtocol.Fd;
            settings.Enabled = offline || idle; newId.Enabled = (offline || idle) && SelectedSettingKind == SettingKind.ChangeId;
            executeSetting.Enabled = idle && settings.SelectedIndex >= 0 &&
                (SelectedSettingKind != SettingKind.ChangeId || newId.Value != jointId.Value);
            usePosition.Enabled = modes.SelectedIndex == 1 && lastFeedback != null && lastFeedback.Finite && feedbackAge < 500 && (idle || running);
        }
        void AddLog(string text) { AddLog(DateTime.Now, text); }
        void AddLog(DateTime time, string text)
        {
            foreach (string line in text.Replace("\r", "").Split('\n'))
                if (line.Length > 0) AddLogRow(time, "信息", "", "", "", line, muted);
        }
        void AddFrame(HostEvent item)
        {
            CanFrame f = item.Frame;
            string data = Protocol.Hex(f.Data, true);
            if (f.Data.Length > measuredPayloadBytes) {
                measuredPayloadBytes = f.Data.Length;
                int needed = TextRenderer.MeasureText(data, logGrid.DefaultCellStyle.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 18;
                if (needed > logGrid.Columns[4].MinimumWidth) logGrid.Columns[4].MinimumWidth = needed;
            }
            AddLogRow(item.Timestamp, item.IsTx ? "TX" : "RX", "0x" + f.Id.ToString("X3"), f.Fd ? (f.Brs ? "FD+B" : "FD") : "CAN",
                f.Data.Length.ToString(CultureInfo.InvariantCulture), data, item.IsTx ? UiTheme.Accent : UiTheme.Success);
        }
        void AddLogRow(DateTime time, string direction, string id, string format, string length, string data, Color color)
        {
            var entry = new LogEntry { Cells = new[] { time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), direction, id, length, data },
                Color = color, Tooltip = (format.Length == 0 ? "" : format + " | ") + data };
            if (logCount < logEntries.Length) {
                logEntries[(logHead + logCount) % logEntries.Length] = entry; logCount++;
                logGrid.RowCount = logCount;
            } else { logEntries[logHead] = entry; logHead = (logHead + 1) % logEntries.Length; }
            logDirty = true;
        }
        void DrainEvents()
        {
            HostEvent item; int limit = 1200;
            while (limit-- > 0 && worker.Events.TryDequeue(out item))
            {
                if (item.Kind == "frame") AddFrame(item);
                else if (item.Kind == "sent")
                {
                    if (item.Motion.JointId != (int)jointId.Value) continue;
                    lastSentMotion = item.Motion;
                    sentReferences.Add(item.HostSeconds, item.Motion);
                    if (awaitingReferenceSend && item.MotionReference.SameReferences(lastSubmitted))
                    { awaitingReferenceSend = false; ReferenceStatus("新参考已发送"); }
                    ShowSentReference();
                }
                else if (item.Kind == "notice") AddLog(item.Timestamp, item.Text);
                else if (item.Kind == "firmware")
                {
                    settingResult.Text = item.Text;
                    status.Text = item.Text;
                    help.SetToolTip(status, item.Text);
                }
                else if (item.Kind == "state")
                {
                    if ((state == SessionState.Servicing || state == SessionState.SettingPreStop) && item.State == SessionState.Idle &&
                        (item.Text.Contains("超时") || item.Text.Contains("未执行") || item.Text == "ID 查询完成")) settingResult.AppendText(item.Text + "\r\n");
                    state = item.State;
                    if (state != SessionState.Running) sentReferences.End(item.HostSeconds);
                    if (state == SessionState.PreStop) curves.Clear();
                    if (state != SessionState.Running)
                    {
                        awaitingReferenceSend = false;
                        ReferenceStatus(state == SessionState.Idle || state == SessionState.Disconnected ? "未运行，编辑不会发送" : "启停处理中");
                    }
                    else awaitingReferenceSend = true;
                    status.Text = item.Text; help.SetToolTip(status, item.Text); UpdateControls(); ShowSentReference();
                }
                else if (item.Kind == "id") settingResult.AppendText("关节 ID：" + item.Id + "（0x" + item.Id.ToString("X3") + "）\r\n");
                else if (item.Kind == "setting")
                {
                    settingResult.Text = item.Setting.Text;
                    if (item.Setting.Kind != SettingKind.QueryVersion)
                        ClearFeedback(item.Setting.Kind == SettingKind.ChangeId || item.Setting.Kind == SettingKind.SetZero);
                    if (item.Setting.Success && item.Setting.NewId != 0) jointId.Value = item.Setting.NewId;
                }
                else if (item.Kind == "feedback")
                {
                    if (item.Feedback.JointId != (int)jointId.Value) continue;
                    lastFeedback = item.Feedback; StatusCount++;
                    curves.AddFeedback(item.ReceivedSeconds, lastFeedback);
                    canFeedback.Add(item.HostSeconds, lastFeedback);
                    feedbackMode.Text = lastFeedback.ModeName;
                    feedbackFault.Text = lastFeedback.ErrorText; help.SetToolTip(feedbackFault, feedbackFault.Text);
                    feedbackFault.ForeColor = lastFeedback.Errors == 0 ? UiTheme.Success : UiTheme.Danger;
                    if (lastFeedback.HasTemperature) feedbackTemperature.Text = lastFeedback.MotorTemperature + " / " + lastFeedback.MosTemperature + " °C";
                    ShowSentReference();
                }
                else if (item.Kind == "temperature" && item.Temperature.JointId == (int)jointId.Value)
                {
                    feedbackTemperature.Text = item.Temperature.Motor.ToString("0.#") + " / " + item.Temperature.Mos.ToString("0.#") + " °C";
                    help.SetToolTip(feedbackTemperature, "独立温度帧，接收于 " + item.Timestamp.ToString("HH:mm:ss.fff") + "；不刷新运动反馈时间。");
                    if (item.Temperature.Error != 0) feedbackFault.Text = ClassicProtocol.ErrorText(item.Temperature.Error);
                }
                else if (item.Kind == "stats")
                {
                    counts.Text = "TX " + item.Tx + "    RX " + item.Rx;
                    feedbackAge = lastFeedback == null ? double.PositiveInfinity : item.FeedbackAge;
                    foreach (Label value in new Label[] { feedbackPosition, feedbackSpeed, feedbackIq }) value.ForeColor = feedbackAge < 500 ? UiTheme.Accent : UiTheme.Muted;
                    UpdateControls();
                    ShowSentReference();
                }
            }
            if (curves.Visible) curves.RefreshPlots();
            if (logDirty && logGrid.Visible) {
                logGrid.Invalidate();
                if (followLog.Checked && logGrid.RowCount > 0) logGrid.FirstDisplayedScrollingRowIndex = logGrid.RowCount - 1;
                logDirty = false;
            }
        }

        public void SaveScreenshot(string filename)
        {
            using (var bitmap = new Bitmap(Width, Height))
            { DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height)); bitmap.Save(filename, System.Drawing.Imaging.ImageFormat.Png); }
        }
        async Task WaitFor(Func<bool> condition, string reason)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(4);
            while (!condition()) { if (DateTime.UtcNow > deadline) throw new Exception(reason); await Task.Delay(25); }
        }
        static void SelectForSmoke(ComboBox box, int index)
        {
            using (ContextMenuStrip menu = ChoiceMenu(box, 300)) ((ToolStripMenuItem)menu.Items[index]).PerformClick();
            if (box.SelectedIndex != index) throw new Exception("菜单选项未生效");
        }
        static void PressEnterForSmoke(TextBox input)
        {
            Message message = Message.Create(input.Handle, 0x0100, (IntPtr)Keys.Enter, IntPtr.Zero);
            if (!input.PreProcessMessage(ref message)) throw new Exception("输入框的回车消息未被处理：" +
                input.GetType().Name + " / enabled=" + input.Enabled + " / visible=" + input.Visible + " / modifiers=" + Control.ModifierKeys);
        }
        void WheelForSmoke(FeedbackPlot plot, PlotZoomRegion region, int delta)
        {
            float scale = plot.DeviceDpi / 96f;
            Point local = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            Point screen = plot.PointToScreen(local);
            target.Focus();
            bool hadFocus = target.Focused; Control activeBefore = ActiveControl;
            Message message = Message.Create(target.Handle, 0x020A, (IntPtr)(delta << 16),
                (IntPtr)unchecked((int)(((uint)(ushort)screen.Y << 16) | (ushort)screen.X)));
            if (!curves.PreFilterMessage(ref message)) throw new Exception("鼠标所在轴的滚轮消息未被处理：" + region +
                "; hit=" + plot.HitTest(local) + "; formFocus=" + ContainsFocus + "; inputFocus=" + target.Focused +
                "; visible=" + plot.Visible + "; size=" + plot.Size + "; point=" + screen + "; curve=" + curves.RectangleToScreen(curves.ClientRectangle));
            if (target.Focused != hadFocus || ActiveControl != activeBefore) throw new Exception("缩放曲线改变了参考输入框焦点");
        }
        static void DragForSmoke(FeedbackPlot plot, PlotZoomRegion region, int dx, int dy)
        {
            float scale = plot.DeviceDpi / 96f;
            Point start = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            if (plot.HitTest(start) != region || !plot.BeginPan(start)) throw new Exception("左键拖动未命中指定坐标区");
            if (!plot.PanTo(new Point(start.X + dx, start.Y + dy))) throw new Exception("拖动未更新坐标范围");
            plot.EndPan();
            if (plot.IsPanning || plot.Capture) throw new Exception("松开左键后仍在捕获拖动");
        }
        static void ClickPointForSmoke(FeedbackPlot plot, Point point, int dragX)
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(FeedbackPlot).GetMethod("OnMouseDown", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0) });
            if (dragX != 0)
                typeof(FeedbackPlot).GetMethod("OnMouseMove", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 0, point.X + dragX, point.Y, 0) });
            typeof(FeedbackPlot).GetMethod("OnMouseUp", flags).Invoke(plot, new object[] { new MouseEventArgs(MouseButtons.Left, 1, point.X + dragX, point.Y, 0) });
            if (plot.Capture || plot.IsPanning) throw new Exception("数据点操作未释放鼠标捕获");
        }
        void DoubleClickAxisForSmoke(FeedbackPlot plot, PlotZoomRegion region)
        {
            float scale = plot.DeviceDpi / 96f;
            Point point = region == PlotZoomRegion.XAxis ? new Point(plot.Width / 2, plot.Height - (int)(10 * scale)) :
                region == PlotZoomRegion.YAxis ? new Point((int)(35 * scale), plot.Height / 2) : new Point(plot.Width / 2, plot.Height / 2);
            if (plot.HitTest(point) != region) throw new Exception("双击未命中指定坐标区");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            bool hadFocus = target.Focused; Control activeBefore = ActiveControl;
            ClickPointForSmoke(plot, point, 0);
            var args = new object[] { new MouseEventArgs(MouseButtons.Left, 2, point.X, point.Y, 0) };
            typeof(FeedbackPlot).GetMethod("OnMouseDown", flags).Invoke(plot, args);
            typeof(FeedbackPlot).GetMethod("OnMouseDoubleClick", flags).Invoke(plot, args);
            typeof(FeedbackPlot).GetMethod("OnMouseUp", flags).Invoke(plot, args);
            if (plot.Capture || plot.IsPanning || target.Focused != hadFocus || ActiveControl != activeBefore)
                throw new Exception("双击轴后捕获未释放或改变了输入焦点");
        }
        void VerifyPlotDetailsForSmoke(string outputDirectory)
        {
            FeedbackPlot angle = curves.GetPlot(0), speed = curves.GetPlot(1), iq = curves.GetPlot(2);
            curves.SetPaused(true);
            if (angle.VisibleMarkerCount != 0) throw new Exception("稠密总览显示了重叠采样点");
            for (int i = 0; i < 24; i++) WheelForSmoke(angle, PlotZoomRegion.XAxis, 120);
            int visible = 0;
            foreach (FeedbackSample sample in angle.Samples)
                if (sample.Seconds >= angle.StartSeconds && sample.Seconds <= angle.EndSeconds) visible++;
            if (visible < 2 || angle.VisibleMarkerCount != visible || speed.VisibleMarkerCount != 0)
                throw new Exception("细节放大后未显示全部实际采样点或错误地影响了其他图");
            curves.SyncXAxes = true;
            foreach (FeedbackPlot plot in new FeedbackPlot[] { angle, speed, iq })
            {
                plot.View.Y = plot.AutomaticYRange();
                if (plot.VisibleMarkerCount < 2) throw new Exception("分图细节采样点不可见");
            }
            curves.SaveImage(Path.Combine(outputDirectory, "detail-sample-markers.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "detail-sample-markers-expanded.png"));
            Size detailSize = ClientSize; ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "detail-sample-markers-small.png")); ClientSize = detailSize;
            PlotAxisRange x = angle.View.X, otherY = speed.View.Y;
            PlotAxisRange expectedY = angle.AutomaticYRange(); angle.View.Y = new PlotAxisRange(-.001, .001);
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.YAxis);
            if (angle.View.Y.Minimum != expectedY.Minimum || angle.View.Y.Maximum != expectedY.Maximum ||
                angle.View.X.Minimum != x.Minimum || angle.View.X.Maximum != x.Maximum || speed.View.Y.Minimum != otherY.Minimum ||
                speed.View.Y.Maximum != otherY.Maximum || !angle.View.AutoY || angle.View.AutoX)
                throw new Exception("双击 Y 轴未单独恢复自动缩放");
            curves.SyncXAxes = false;
            PlotAxisRange y = angle.View.Y, otherX = speed.View.X;
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            double latest = angle.Samples[angle.Samples.Length - 1].Seconds;
            if (angle.EndSeconds != latest || angle.View.X.Span != curves.WindowSeconds || !angle.View.AutoX || !angle.View.AutoY ||
                speed.StartSeconds != otherX.Minimum || speed.EndSeconds != otherX.Maximum)
                throw new Exception("双击 X 轴未独立恢复自动时间窗口");
            if (angle.VisibleMarkerCount != 0) throw new Exception("恢复总览后仍显示密集点标记");
            curves.SyncXAxes = true; WheelForSmoke(angle, PlotZoomRegion.XAxis, 120);
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            if (speed.StartSeconds != angle.StartSeconds || iq.EndSeconds != angle.EndSeconds || speed.View.Y.Minimum != otherY.Minimum)
                throw new Exception("双击 X 轴未遵循同步设置");
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.PlotArea);
            if (curves.ManualScaling || !angle.View.AutoX || !angle.View.AutoY || !speed.View.AutoX || !speed.View.AutoY || !iq.View.AutoY)
                throw new Exception("双击绘图区未恢复全部坐标轴自动缩放");
            curves.SetManualScaling(true); curves.SyncXAxes = false; curves.FitAxes(); curves.SetPaused(false);
        }
        void CheckLayout(bool requireFullFrame)
        {
            monitorTabs.SelectedIndex = 1;
            if (Text != "电机调试上位机 · CAN / USART" || modes.Items.Count != 4 || settings.Items.Count != ProtocolSettings.Length || tabs.TabPages.Count != 4 || tabs.TabPages[3].Text != "扭矩仪" ||
                monitorTabs.TabPages.Count != 3 || monitorTabs.TabPages[2].Text != "USART 数据")
                throw new Exception("标题或可用功能列表错误");
            if (workspace.SplitterDistance > workspace.Width * .30) throw new Exception("左侧比例过大");
            foreach (Control control in new Control[] { logGrid, globalStop })
            {
                Point location = PointToClient(control.PointToScreen(Point.Empty));
                if (location.X < 0 || location.Y < 0 || location.X + control.Width > ClientSize.Width || location.Y + control.Height > ClientSize.Height)
                    throw new Exception("日志或停止按钮超出窗口范围");
            }
            if (requireFullFrame && logGrid.Columns.GetColumnsWidth(DataGridViewElementStates.Visible) > logGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth)
                throw new Exception("16 字节返回帧不能完整显示在一行");
            foreach (DataGridViewColumn column in logGrid.Columns) if (column.DefaultCellStyle.WrapMode == DataGridViewTriState.True)
                throw new Exception("通信日志发生换行");
            monitorTabs.SelectedIndex = 0;
            if (!curves.AllPlotsVisible) throw new Exception("曲线未全部同屏显示或存在滚动条");
            CheckPreviewLayoutForSmoke(false);
        }
        void CheckPreviewLayoutForSmoke(bool requireReachable)
        {
            if (!previewExpanded) SetPreviewExpanded(true);
            ResizeLeftPanels();
            CanFrame previewFrame = ReadCanSettings().FormatFrame(tabs.SelectedIndex == 1 ? ReadSetting().Frame() : ReadCommand().Frame(0));
            if (!preview.Text.EndsWith(SendPreview.CompleteLine(previewFrame)) ||
                !preview.Text.EndsWith(Protocol.Hex(previewFrame.Data, true))) throw new Exception("预览底部完整报文缺少字节或帧信息");
            Point last = preview.GetPositionFromCharIndex(Math.Max(0, preview.TextLength - 1));
            if (preview.ScrollBars != ScrollBars.None || last.Y < 0 || last.Y + preview.Font.Height > preview.ClientSize.Height)
                throw new Exception("发送预览文本被截断：mode=" + modes.SelectedIndex + "; window=" + ClientSize +
                    "; last=" + last + "; box=" + preview.ClientSize + "; lines=" + preview.GetLineFromCharIndex(preview.TextLength));
            int buttonPreferredHeight = copy.GetPreferredSize(new Size(copy.Width, 0)).Height;
            if (copy.Height < buttonPreferredHeight || preview.Bounds.Bottom + preview.Margin.Bottom > copy.Bounds.Top - copy.Margin.Top)
                throw new Exception("复制按钮文字高度不足或与预览重叠：actual=" + copy.Height + "; preferred=" + buttonPreferredHeight);
            if (requireReachable)
            {
                var panel = workspace.Panel1;
                Point originalScroll = panel.AutoScrollPosition;
                Control card = preview.Parent.Parent;
                Rectangle area = panel.RectangleToScreen(panel.ClientRectangle);
                panel.ScrollControlIntoView(card);
                try
                {
                    if (!area.Contains(card.RectangleToScreen(card.ClientRectangle)))
                        throw new Exception("无法滚动到完整发送预览：mode=" + modes.SelectedIndex + "; window=" + ClientSize +
                            "; preview=" + card.Bounds + "; available=" + area);
                }
                finally { panel.AutoScrollPosition = new Point(-originalScroll.X, -originalScroll.Y); }
            }
            if (tabs.SelectedIndex == 0)
            {
                Control card = tabs.SelectedTab.Controls[0]; Rectangle area = card.RectangleToScreen(card.ClientRectangle);
                foreach (Control control in new Control[] { target, start, stop, inputHint })
                    if (!area.Contains(control.RectangleToScreen(control.ClientRectangle))) throw new Exception("参数区压缩后控件被截断");
            }
            CheckChoiceCaptionLayoutForSmoke(this);
            foreach (FlatIdNumber input in new FlatIdNumber[] { jointId, newId })
            {
                if (!input.Visible) continue;
                var panel = input.Parent as IdInputPanel;
                int textWidth = TextRenderer.MeasureText("255", input.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
                if (panel == null || input.BorderStyle != BorderStyle.None || input.ClientSize.Height < input.Font.Height ||
                    input.ClientSize.Width < textWidth + 3 || input.Right > panel.Increase.Left)
                    throw new Exception("ID 输入框字形被裁切或箭头重叠：input=" + input.ClientSize + "; font=" + input.Font.Height +
                        "; text=" + textWidth + "; inputRight=" + input.Right + "; arrowLeft=" + (panel == null ? -1 : panel.Increase.Left));
            }
        }
        static void CheckChoiceCaptionLayoutForSmoke(Control parent)
        {
            foreach (Control control in parent.Controls)
            {
                var button = control as ChoiceDisplayButton;
                if (button != null && button.Visible)
                {
                    int glyphHeight = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
                    if (button.CaptionBounds.Height < glyphHeight || button.Height < button.PreferredSize.Height)
                        throw new Exception("下拉框文字高度不足：" + button.Text + "; text=" + glyphHeight +
                            "; caption=" + button.CaptionBounds + "; size=" + button.Size + "; preferred=" + button.PreferredSize);
                }
                CheckChoiceCaptionLayoutForSmoke(control);
            }
        }
        void VerifyCompactPreviewForSmoke(string outputDirectory)
        {
            Size original = ClientSize; int originalMode = modes.SelectedIndex;
            var evidence = new System.Text.StringBuilder();
            foreach (Size size in new Size[] { original, new Size(1280, 800), new Size(1100, 700) })
            {
                ClientSize = size;
                foreach (int mode in new int[] { 0, 1, 2 })
                {
                    SelectForSmoke(modes, mode); workspace.Panel1.AutoScrollPosition = Point.Empty;
                    SaveScreenshot(Path.Combine(outputDirectory, "preview-" + mode + "-" + size.Width + "x" + size.Height + ".png"));
                    CheckPreviewLayoutForSmoke(size.Height >= 900);
                    evidence.Append(size).Append(" mode=").Append(mode).Append(" top=").Append(leftContent.RowStyles[0].Height)
                        .Append(" total=").Append(leftContent.Height).Append(" preview=").Append(preview.Size)
                        .Append(" copy=").Append(copy.Size).Append(" preferred=").Append(copy.PreferredSize).AppendLine(" PASS");
                    SaveScreenshot(Path.Combine(outputDirectory, "preview-" + mode + "-" + size.Width + "x" + size.Height + ".png"));
                }
            }
            ClientSize = original; SelectForSmoke(modes, originalMode); workspace.Panel1.AutoScrollPosition = Point.Empty;
            File.WriteAllText(Path.Combine(outputDirectory, "preview-layout-check.txt"), evidence.ToString());
        }
        public async Task RunUiSmoke(string outputDirectory)
        {
            await Task.Delay(120);
            VerifyIdInputStyleForSmoke(outputDirectory);
            VerifyCompactPreviewForSmoke(outputDirectory);
            VerifyCanSettingsOfflineForSmoke(outputDirectory);
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Disconnected) throw new Exception("断开时回车触发了连接");
            if (feedbackPosition.Text != "— / —" || feedbackSpeed.Text != "— / —" || feedbackIq.Text != "— / —")
                throw new Exception("未发送时的反馈/参考显示错误");
            SelectForSmoke(connectionType, 1); ConnectClick(); await WaitFor(delegate { return state == SessionState.Idle; }, "模拟连接失败");
            if (canNominal.Enabled || canData.Enabled || canSerial.Enabled || canBrs.Enabled || canDefaults.Enabled)
                throw new Exception("连接后 CAN 设置未锁定");
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Idle || lastSentMotion != null) throw new Exception("空闲时回车启动了运动");
            curves.WindowSeconds = 10;
            duration.Text = "0"; StartClick(); await WaitFor(delegate { return state == SessionState.Running && StatusCount >= 3; }, "速度模式未运行");
            await Task.Delay(1200); CheckLayout(true);
            monitorTabs.SelectedIndex = 1; SaveScreenshot(Path.Combine(outputDirectory, "log-header-alignment.png")); monitorTabs.SelectedIndex = 0;
            if (curves.VisiblePlotCount != 2 || curves.History.Count < 20) throw new Exception("速度/电流曲线没有采集反馈");
            target.Text = "-1"; ApplyClick(); await Task.Delay(100);
            target.Text = "-0.5"; await Task.Delay(350);
            if (lastSentMotion.Target != -1) throw new Exception("编辑速度后自动发送了新值");
            if (!feedbackSpeed.Text.EndsWith(" / -1")) throw new Exception("未发送的编辑值提前显示为速度参考");
            PressEnterForSmoke(target);
            if (lastSubmitted.Target != -.5f) throw new Exception("速度回车未立即提交新参考");
            await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == -.5f; }, "速度回车参考未发送");
            if (!feedbackPosition.Text.EndsWith(" / —") || !feedbackSpeed.Text.EndsWith(" / -0.5") || !feedbackIq.Text.EndsWith(" / ±1"))
                throw new Exception("速度模式的反馈/参考或 Iq 限幅显示错误");
            curves.SetManualScaling(true); int beforeZoomSamples = curves.History.Count;
            WheelForSmoke(curves.GetPlot(1), PlotZoomRegion.XAxis, 120);
            DragForSmoke(curves.GetPlot(1), PlotZoomRegion.PlotArea, 12, 4);
            await Task.Delay(120);
            if (state != SessionState.Running || lastSentMotion.Target != -.5f || curves.History.Count <= beforeZoomSamples)
                throw new Exception("手动缩放影响了采集或控制发送");
            curves.SetManualScaling(false);
            curves.SetPaused(true); int frozenCount = curves.DisplayCount, collected = curves.History.Count;
            await Task.Delay(350);
            if (curves.DisplayCount != frozenCount || curves.History.Count <= collected || state != SessionState.Running)
                throw new Exception("暂停显示影响了采集或电机运行");
            curves.SaveImage(Path.Combine(outputDirectory, "speed-paused.png"));
            curves.SetPaused(false);
            if (curves.DisplayCount <= frozenCount) throw new Exception("继续显示没有恢复实时数据");
            SaveScreenshot(Path.Combine(outputDirectory, "speed-mode.png"));
            curves.SaveCsv(Path.Combine(outputDirectory, "speed-feedback.csv")); curves.SaveImage(Path.Combine(outputDirectory, "speed-feedback.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "速度停止失败");
            if (curves.History.Count < 20) throw new Exception("停止丢失了曲线记录");
            SelectForSmoke(modes, 1);
            if (!feedbackSpeed.Text.EndsWith(" / —")) throw new Exception("切换模式后仍显示旧模式发送参考");
            target.Text = "-18"; speedLimit.Text = "5"; duration.Text = "0"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running; }, "位置模式未运行"); await Task.Delay(160);
            if (curves.VisiblePlotCount != 3 || curves.History.Count == 0 || curves.History.At(0).Mode != 3)
                throw new Exception("位置模式曲线未切换或混入旧速度数据");
            double beforePosition = lastFeedback.Position; target.Text = "30"; ApplyClick();
            await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == 30 && lastFeedback.Position > beforePosition + .01; }, "位置模式手动应用未更新或未跟随");
            target.Text = "3"; target.Text = "12"; target.Text = "15";
            await Task.Delay(350);
            if (lastSentMotion.Target != 30) throw new Exception("位置未按回车就自动应用");
            PressEnterForSmoke(target);
            if (lastSubmitted.Target != 15) throw new Exception("位置回车未立即提交新参考");
            await WaitFor(delegate { return lastSentMotion.Target == 15; }, "位置回车参考未发送");
            target.Text = "-"; PressEnterForSmoke(target); await Task.Delay(120);
            if (lastSentMotion.Target != 15 || state != SessionState.Running) throw new Exception("无效输入改变了参考或停止运行");
            target.Text = "361"; PressEnterForSmoke(target); await Task.Delay(120);
            if (lastSentMotion.Target != 15 || state != SessionState.Running) throw new Exception("超范围角度通过回车发送");
            target.Text = "20"; target.Text = "-"; await Task.Delay(350);
            if (lastSentMotion.Target != 15) throw new Exception("无效输入没有取消旧的待更新目标");
            target.Text = "90"; usePosition.PerformClick(); await Task.Delay(400);
            if (lastSentMotion.Target != 15) throw new Exception("填入反馈角度触发了自动发送");
            target.Text = "-5"; speedLimit.Text = "2"; currentLimit.Text = "0.5";
            PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == -5 && lastSentMotion.SpeedLimit == 2 && lastSentMotion.CurrentLimit == .5f; }, "位置目标或限幅未同时更新");
            speedLimit.Text = "1.5"; PressEnterForSmoke(speedLimit);
            await WaitFor(delegate { return lastSentMotion.SpeedLimit == 1.5f; }, "速度上限回车未应用");
            speedLimit.Text = "2"; PressEnterForSmoke(currentLimit);
            await WaitFor(delegate { return lastSentMotion.SpeedLimit == 2; }, "限幅输入框回车未应用整组参数");
            if (!feedbackPosition.Text.EndsWith(" / -5") || !feedbackSpeed.Text.EndsWith(" / ±2") || !feedbackIq.Text.EndsWith(" / ±0.5"))
                throw new Exception("位置模式的反馈/目标及发送限幅显示错误");
            await Task.Delay(160);
            string expectedError = ((double)lastSentMotion.Target - lastFeedback.Position).ToString("0.###", CultureInfo.InvariantCulture) + " °";
            if (positionError.Text != expectedError) throw new Exception("位置误差未跟随最新反馈刷新");
            SaveScreenshot(Path.Combine(outputDirectory, "position-mode.png"));
            curves.SaveCsv(Path.Combine(outputDirectory, "position-feedback.csv")); curves.SaveImage(Path.Combine(outputDirectory, "position-feedback.png"));
            Size runningSize = ClientSize;
            ClientSize = new Size(1280, 800); await Task.Delay(160); CheckLayout(true); SaveScreenshot(Path.Combine(outputDirectory, "position-compact.png"));
            ClientSize = new Size(1100, 700); await Task.Delay(160); CheckLayout(false); SaveScreenshot(Path.Combine(outputDirectory, "position-small.png"));
            ClientSize = runningSize;
            target.Text = "40";
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "位置停止失败");
            if (!feedbackPosition.Text.EndsWith(" / -5")) throw new Exception("停止后丢失最近发送参考");
            await Task.Delay(200); if (lastSentMotion.Target == 40) throw new Exception("停止后发送了未提交的位置");
            PressEnterForSmoke(target); await Task.Delay(100);
            if (state != SessionState.Idle || lastSentMotion.Target == 40) throw new Exception("停止后回车重新启动了运动");
            target.Text = "90"; int rowsBeforeCopy = logGrid.RowCount; usePosition.PerformClick();
            if (Math.Abs(ReadFloat(target, "角度") - lastFeedback.Position) > .00001 || state != SessionState.Idle || logGrid.RowCount != rowsBeforeCopy)
                throw new Exception("反馈角度复制未生效或产生了发送");
            SelectForSmoke(modes, 2); target.Text = "-0.5"; SelectForSmoke(frequencies, 3); StartClick();
            await WaitFor(delegate { return state == SessionState.Running && lastFeedback != null && lastFeedback.Mode == 5; }, "电流模式未运行");
            if (!feedbackIq.Text.EndsWith(" / -0.5")) throw new Exception("电流模式丢失有符号发送目标");
            target.Text = "0.25";
            PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion.Target == .25f && lastFeedback.Iq == .25f; }, "电流回车参考未更新");
            if (!feedbackPosition.Text.EndsWith(" / —") || !feedbackSpeed.Text.EndsWith(" / —") || feedbackIq.Text != "0.25 / 0.25")
                throw new Exception("电流模式的反馈/参考显示错误");
            if (curves.VisiblePlotCount != 1 || curves.History.Count == 0 || curves.History.At(0).Mode != 5)
                throw new Exception("电流曲线未切换或混入旧位置数据");
            curves.WindowSeconds = 60; curves.RefreshPlots(); if (curves.DisplayEnd != 60) throw new Exception("60 秒时间窗口未生效");
            curves.WindowSeconds = 10;
            await Task.Delay(160); SaveScreenshot(Path.Combine(outputDirectory, "current-mode.png"));
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "电流停止失败");
            int historyBeforeQuery = curves.History.Count;
            tabs.SelectedIndex = 1; SelectForSmoke(settings, 1); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("0x0C") && state == SessionState.Idle; }, "MCUID 查询失败");
            if (curves.History.Count != historyBeforeQuery) throw new Exception("只读查询清除了曲线记录");
            SelectForSmoke(settings, settings.Items.IndexOf("查询版本号"));
            if (!preview.Text.Contains("0x401") || !preview.Text.Contains("Byte1") || !preview.Text.Contains("0x01") || !executeSetting.Enabled)
                throw new Exception("固件版本查询预览错误或按钮不可用");
            executeSetting.PerformClick();
            await WaitFor(delegate { return state == SessionState.Idle && settingResult.Text.Contains("7D.0E.0A.96"); }, "125P 固件版本查询失败");
            SaveScreenshot(Path.Combine(outputDirectory, "firmware-version-query.png"));
            curves.Clear(); if (curves.History.Count != 0 || state != SessionState.Idle) throw new Exception("清空曲线影响了设备状态");
            SaveScreenshot(Path.Combine(outputDirectory, "joint-query.png"));
            SelectForSmoke(settings, 2); newId.Value = 2; ExecuteSettingClick();
            await WaitFor(delegate { return jointId.Value == 2 && state == SessionState.Idle; }, "ID 修改确认失败");
            if (feedbackPosition.Text != "— / —" || feedbackSpeed.Text != "— / —" || feedbackIq.Text != "— / —")
                throw new Exception("修改 ID 后仍显示旧目标的反馈/参考");
            SelectForSmoke(settings, 3); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("零点设置成功") && state == SessionState.Idle; }, "零点设置失败");
            SelectForSmoke(settings, 0); ExecuteSettingClick();
            await WaitFor(delegate { return settingResult.Text.Contains("ID 查询完成") && state == SessionState.Idle; }, "ID 查询失败");
            SelectForSmoke(settings, 2);
            if (!preview.Text.Contains("新 ID 与当前 ID 相同") || executeSetting.Enabled) throw new Exception("相同 ID 检查失败");
            newId.Value = 3; SaveScreenshot(Path.Combine(outputDirectory, "joint-settings.png"));
            Size original = ClientSize; ClientSize = new Size(1280, 800); await Task.Delay(120); CheckLayout(true);
            tabs.SelectedIndex = 0; SelectForSmoke(modes, 1); SaveScreenshot(Path.Combine(outputDirectory, "compact-layout.png"));
            ClientSize = new Size(1100, 700); await Task.Delay(120); CheckLayout(false); SaveScreenshot(Path.Combine(outputDirectory, "small-layout.png"));
            monitorTabs.SelectedIndex = 1; SaveScreenshot(Path.Combine(outputDirectory, "log-header-small.png")); monitorTabs.SelectedIndex = 0;
            ClientSize = original;
            foreach (DataGridViewRow row in logGrid.Rows)
            {
                if (Convert.ToString(row.Cells[4].Value).Contains("d001") || Convert.ToString(row.Cells[4].Value).Contains("\\r")) throw new Exception("通信日志包含串口编码串");
            }
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "模拟断开失败");
            await VerifyCustomConnectionForSmoke(outputDirectory);
            curves.SetMode(MotionMode.Position); curves.WindowSeconds = 60;
            var synthetic = new Feedback { Mode = 3, Profile = SelectedProtocol };
            for (int i = 0; i < 26000; i++)
            {
                synthetic.Position = (float)(Math.Sin(i * .003) * 20);
                synthetic.Speed = (float)(Math.Cos(i * .003) * 2);
                synthetic.Iq = i == 20000 ? -5 : (float)(Math.Sin(i * .01) * .5);
                curves.AddFeedback(i * .005, synthetic);
            }
            curves.RefreshPlots();
            if (curves.History.Count > FeedbackHistory.Capacity || curves.DisplayCount < 11990) throw new Exception("200 Hz 曲线缓存或窗口异常");
            curves.SaveImage(Path.Combine(outputDirectory, "dense-synthetic-feedback.png"));
            curves.SetExpanded(true); await Task.Delay(100);
            FeedbackPlot anglePlot = curves.GetPlot(0), speedPlot = curves.GetPlot(1), iqPlot = curves.GetPlot(2);
            curves.SetPaused(true);
            for (int channel = 0; channel < 3; channel++)
            {
                FeedbackPlot plot = curves.GetPlot(channel); Point point;
                FeedbackSample sample = plot.Samples[plot.Samples.Length - 1000];
                if (!plot.TryGetSampleLocation(sample, out point)) throw new Exception("有效数据点不在绘图区");
                ClickPointForSmoke(plot, point, 0);
                if (!plot.SelectedSample.HasValue || !plot.SelectedPointText.Contains(" s\n") ||
                    !plot.SelectedPointText.EndsWith(new string[] { "°", "rpm", "A" }[channel]))
                    throw new Exception("自动模式点击数据点未显示带单位坐标");
                double selectedTime = plot.SelectedSample.Value.Seconds;
                curves.RefreshPlots();
                if (plot.SelectedSample.Value.Seconds != selectedTime) throw new Exception("暂停时坐标标记发生变化");
            }
            curves.SaveImage(Path.Combine(outputDirectory, "point-coordinates-all-units.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "point-coordinates-expanded.png"));
            Size pointLayoutSize = ClientSize;
            ClientSize = new Size(1100, 700); CheckLayout(false);
            SaveScreenshot(Path.Combine(outputDirectory, "point-coordinates-small.png"));
            ClientSize = pointLayoutSize;
            curves.SetPaused(false);
            curves.SetManualScaling(true); curves.SyncXAxes = false;
            VerifyPlotDetailsForSmoke(outputDirectory);
            anglePlot.ClearSelections();
            Point clickPoint;
            FeedbackSample clickSample = anglePlot.Samples[anglePlot.Samples.Length - 1000];
            if (!anglePlot.TryGetSampleLocation(clickSample, out clickPoint)) throw new Exception("手动点击样本不可见");
            double clickX = anglePlot.StartSeconds, clickY = anglePlot.View.Y.Minimum;
            ClickPointForSmoke(anglePlot, clickPoint, 0);
            if (!anglePlot.SelectedSample.HasValue || anglePlot.StartSeconds != clickX || anglePlot.View.Y.Minimum != clickY)
                throw new Exception("手动单击选点改变了坐标范围");
            FeedbackSample selection = anglePlot.SelectedSample.Value;
            ClickPointForSmoke(anglePlot, clickPoint, 20);
            if (!anglePlot.SelectedSample.Value.Equals(selection) || anglePlot.StartSeconds == clickX)
                throw new Exception("拖动被误判为数据点点击");
            curves.FitAxes();
            double originalX = anglePlot.View.X.Span, originalY = anglePlot.View.Y.Span, otherY = speedPlot.View.Y.Span;
            WheelForSmoke(anglePlot, PlotZoomRegion.XAxis, 120);
            if (anglePlot.View.X.Span >= originalX || speedPlot.View.X.Span != originalX || anglePlot.View.Y.Span != originalY)
                throw new Exception("X 轴未独立缩放或错误地改变了 Y 轴");
            WheelForSmoke(anglePlot, PlotZoomRegion.YAxis, 120);
            if (anglePlot.View.Y.Span >= originalY || speedPlot.View.Y.Span != otherY)
                throw new Exception("Y 轴缩放影响了其他曲线");
            double ratio = anglePlot.View.Y.Span / anglePlot.View.X.Span;
            WheelForSmoke(anglePlot, PlotZoomRegion.PlotArea, 120);
            if (Math.Abs(anglePlot.View.Y.Span / anglePlot.View.X.Span - ratio) > 1e-10)
                throw new Exception("绘图区滚轮没有同比缩放 XY 轴");
            double angleX = anglePlot.StartSeconds, angleY = anglePlot.View.Y.Minimum, xSpan = anglePlot.View.X.Span, ySpan = anglePlot.View.Y.Span;
            double speedX = speedPlot.StartSeconds;
            DragForSmoke(anglePlot, PlotZoomRegion.XAxis, 25, 15);
            if (anglePlot.StartSeconds == angleX || anglePlot.View.X.Span != xSpan || anglePlot.View.Y.Minimum != angleY || speedPlot.StartSeconds != speedX)
                throw new Exception("X 拖动未独立平移或改变了缩放范围");
            angleX = anglePlot.StartSeconds;
            DragForSmoke(anglePlot, PlotZoomRegion.YAxis, 25, 10);
            if (anglePlot.StartSeconds != angleX || anglePlot.View.Y.Minimum == angleY || Math.Abs(anglePlot.View.Y.Span - ySpan) > 1e-10 || speedPlot.View.Y.Span != otherY)
                throw new Exception("Y 拖动未独立平移");
            angleY = anglePlot.View.Y.Minimum;
            DragForSmoke(anglePlot, PlotZoomRegion.PlotArea, -20, -10);
            if (anglePlot.StartSeconds == angleX || anglePlot.View.Y.Minimum == angleY || Math.Abs(anglePlot.View.X.Span - xSpan) > 1e-10 || Math.Abs(anglePlot.View.Y.Span - ySpan) > 1e-10)
                throw new Exception("XY 拖动错误或改变了缩放比例");
            curves.AlignXAxes();
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds || speedPlot.View.Y.Span != otherY)
                throw new Exception("一键对齐 X 轴错误或改变了 Y 轴");
            curves.SyncXAxes = true; WheelForSmoke(anglePlot, PlotZoomRegion.XAxis, -120);
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds)
                throw new Exception("同步 X 轴未联动");
            DragForSmoke(anglePlot, PlotZoomRegion.XAxis, 15, 0);
            if (speedPlot.StartSeconds != anglePlot.StartSeconds || iqPlot.EndSeconds != anglePlot.EndSeconds)
                throw new Exception("X 轴拖动未同步");
            if (!curves.AllPlotsVisible) throw new Exception("放大后曲线仍有滚动条或裁切");
            curves.SaveImage(Path.Combine(outputDirectory, "manual-zoom-feedback.png"));
            SaveScreenshot(Path.Combine(outputDirectory, "manual-zoom-expanded.png"));
            for (int i = 0; i < 160; i++) anglePlot.ZoomAt(new Point(anglePlot.Width / 2, anglePlot.Height / 2), 120);
            curves.SaveImage(Path.Combine(outputDirectory, "extreme-zoom-feedback.png"));
            curves.SetPaused(true); int pausedCount = curves.DisplayCount; double pausedEnd = anglePlot.EndSeconds;
            curves.AddFeedback(131, synthetic); curves.RefreshPlots();
            if (curves.DisplayCount != pausedCount || anglePlot.EndSeconds != pausedEnd) throw new Exception("手动暂停画面发生变化");
            DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.XAxis);
            if (anglePlot.EndSeconds != 129.995) throw new Exception("暂停时双击 X 轴使用了冻结画面以外的数据");
            curves.SetManualScaling(false);
            if (!curves.Paused || anglePlot.EndSeconds != 129.995) throw new Exception("暂停时切回自动使用了尚未显示的数据");
            curves.SetPaused(false);
            if (anglePlot.EndSeconds != 131 || speedPlot.EndSeconds != 131 || iqPlot.EndSeconds != 131)
                throw new Exception("恢复自动模式未重新跟随最新反馈");
            if (!anglePlot.BeginPan(new Point(anglePlot.Width / 2, anglePlot.Height / 2)) || !anglePlot.View.AutoX || !anglePlot.View.AutoY)
                throw new Exception("自动状态无法直接开始拖动，或仅按下就改变了自动状态");
            anglePlot.EndPan();
            curves.SetManualScaling(true);
            if (!anglePlot.BeginPan(new Point(anglePlot.Width / 2, anglePlot.Height / 2))) throw new Exception("手动拖动未开始");
            curves.SetManualScaling(false);
            if (anglePlot.IsPanning || anglePlot.Capture) throw new Exception("切回自动没有结束拖动捕获");
            curves.SetExpanded(false); SaveScreenshot(Path.Combine(outputDirectory, "auto-zoom-restored.png"));
            curves.Clear();
            foreach (FeedbackPlot plot in new FeedbackPlot[] { anglePlot, speedPlot, iqPlot })
                if (plot.SelectedSample.HasValue || plot.SelectedPointText.Length != 0) throw new Exception("清空曲线后仍保留旧数据坐标");
            curves.SetManualScaling(true);
            synthetic.Position = 0; curves.AddFeedback(200, synthetic);
            synthetic.Position = 2; curves.AddFeedback(200.2, synthetic); curves.RefreshPlots();
            anglePlot.View.X = new PlotAxisRange(0, 1); anglePlot.View.Y = new PlotAxisRange(-1, 3);
            synthetic.Position = 1; Point interpolated;
            if (!anglePlot.TryGetSampleLocation(new FeedbackSample(.1, synthetic), out interpolated)) throw new Exception("选点空白位置不可见");
            ClickPointForSmoke(anglePlot, interpolated, 0);
            if (anglePlot.SelectedSample.HasValue) throw new Exception("将连线插值误当作实际采样点");
            Point actualPoint;
            if (!anglePlot.TryGetSampleLocation(anglePlot.Samples[1], out actualPoint)) throw new Exception("稀疏采样点不可见");
            ClickPointForSmoke(anglePlot, actualPoint, 0);
            if (!anglePlot.SelectedSample.HasValue || anglePlot.SelectedSample.Value.Position != 2) throw new Exception("实际采样坐标错误");
            Point axis = new Point((int)(35 * anglePlot.DeviceDpi / 96f), anglePlot.Height / 2);
            ClickPointForSmoke(anglePlot, axis, 0);
            if (!anglePlot.SelectedSample.HasValue) throw new Exception("点击轴刻度错误地清除了数据点");
            curves.AddFeedback(321, synthetic); curves.RefreshPlots();
            if (anglePlot.SelectedSample.HasValue) throw new Exception("缓存过期后保留了旧数据点坐标");
            curves.Clear(); curves.SetManualScaling(false);
            DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.XAxis); DoubleClickAxisForSmoke(anglePlot, PlotZoomRegion.YAxis);
            if (anglePlot.StartSeconds != 0 || anglePlot.EndSeconds != curves.WindowSeconds || anglePlot.VisibleMarkerCount != 0 || curves.ManualScaling)
                throw new Exception("空数据/自动模式双击轴异常");
            using (ContextMenuStrip menu = ChoiceMenu(frequencies, target.Parent.Width))
            using (var image = new Bitmap(menu.Width, menu.Height))
            {
                menu.PerformLayout(); menu.Items[frequencies.SelectedIndex].Select();
                menu.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(outputDirectory, "frequency-menu.png"));
            }
            VerifyMultiPlotInteractionForSmoke(outputDirectory);
            await VerifyProtocolChoicesForSmoke(outputDirectory);
            await VerifyFirmwareUpgradeForSmoke(outputDirectory);
        }
    }
}
