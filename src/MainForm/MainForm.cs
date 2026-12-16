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
        readonly Color muted = UiTheme.Muted;
        const int CanFdAdapter = 0, SerialAdapter = 1, DemoAdapter = 2;
        readonly ComboBox connectionType = new ComboBox(), ports = new SerialPortChoice(), modes = new ComboBox();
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
        readonly MotorHost.Usart.UsartView usart = new MotorHost.Usart.UsartView();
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
            Text = "扭矩酱";
            var appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (appIcon != null)
            {
                Icon = appIcon;
                Disposed += delegate { appIcon.Dispose(); };
            }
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
                return (state != SessionState.Disconnected || detectingCan) && connectionType.SelectedIndex == SerialAdapter &&
                    string.Equals(ports.Text.Trim(), port.Trim(), StringComparison.OrdinalIgnoreCase) ?
                    "该 COM 口正用于 CAN 适配器，请为 USART 选择独立端口。" : null;
            };
            SetupJoint();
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
            if (detectingCan) return;
            if (connectionType.SelectedIndex == SerialAdapter && string.IsNullOrWhiteSpace(ports.Text))
            { MessageBox.Show(this, "没有可用串口。插入适配器后点击刷新，或选择模拟演示。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (connectionType.SelectedIndex == SerialAdapter && usart.UsesSerialPort(ports.Text))
            { MessageBox.Show(this, "该 COM 口正用于 USART 接收，请为 CAN 适配器选择独立端口。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (connectionType.SelectedIndex == SerialAdapter && MeterUsesPort(ports.Text))
            { MessageBox.Show(this, "该 COM 口正用于扭矩功率仪，请为 CAN 适配器选择独立端口。", "连接", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            ClearFeedback(); StatusCount = 0;
            connect.Enabled = false; state = SessionState.Configuring; UpdateControls();
            worker.Connect(connectionType.SelectedIndex == DemoAdapter, ports.Text, (int)jointId.Value, ReadCanSettings());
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
            UpdateCanSettingsControls(offline && !detectingCan);
            canProtocols.Enabled = offline && !detectingCan;
            stop.Text = SelectedProtocol.Fd ? "停止并禁能" : "停止发送";
            globalStop.Text = SelectedProtocol.Fd ? "停止并禁能\r\nEsc" : "停止发送\r\nEsc";
            start.Text = SelectedProtocol.Fd ? "开始发送 · 自动使能" : "开始发送 · 控制帧使能";
            usbChoice.Enabled = connectionType.Enabled = offline && !detectingCan; ports.Enabled = offline && !detectingCan && connectionType.SelectedIndex == SerialAdapter; refresh.Enabled = offline && !detectingCan && connectionType.SelectedIndex != DemoAdapter;
            jointId.Enabled = !detectingCan && (offline || idle); modes.Enabled = offline || idle;
            connect.Text = offline ? "连接" : "断开连接"; connect.Enabled = !detectingCan;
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

        async Task WaitFor(Func<bool> condition, string reason)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(4);
            while (!condition()) { if (DateTime.UtcNow > deadline) throw new Exception(reason); await Task.Delay(25); }
        }
        static void SelectMenuItem(ComboBox box, int index)
        {
            using (ContextMenuStrip menu = ChoiceMenu(box, 300)) ((ToolStripMenuItem)menu.Items[index]).PerformClick();
            if (box.SelectedIndex != index) throw new Exception("菜单选项未生效");
        }
    }
}
