using System;

namespace MotorHost
{
    public enum SessionState { Disconnected, Configuring, Idle, PreStop, Preflight, Enabling, Running, Stopping, SettingPreStop, Servicing, UpgradingFirmware }

    // All state changes and serial writes are owned by one worker thread.
    // Tick accepts monotonic milliseconds so the complete enable/stop sequence is testable offline.
    public sealed class MotorSession : IDisposable
    {
        public SessionState State { get; private set; }
        public MotionCommand Active { get; private set; }
        public MotionCommand LastMotionSent { get; private set; }
        public Feedback LastFeedback { get; private set; }
        public long TxCount { get; private set; }
        public long RxCount { get; private set; }
        public long MotionTxCount { get; private set; }
        public double LastFeedbackAt { get; private set; }
        public event Action<string> Trace;
        public event Action<bool, CanFrame> FrameTraced;
        public event Action<MotionCommand> MotionSent;
        public event Action<string> Notice;
        public event Action<SessionState, string> StateChanged;
        public event Action<Feedback> FeedbackReceived;
        public event Action<TemperatureReading> TemperatureReceived;
        public event Action<int> IdReceived;
        public event Action<SettingResult> SettingReceived;
        public event Action<CanFrame> TestFrameReceived;
        internal event Action<string> FirmwareProgress;
        FirmwareUpgrade firmwareUpgrade;

        ICanTransport link;
        SlcanFramer framer = new SlcanFramer();
        int jointId = 1, configIndex, stopRemaining;
        byte sequence;
        const double EnableAckTimeoutMs = 60;
        const double FirstMotionDelayMs = 50;
        const int EnabledMode = 1;
        double enteredAt, nextAt, lastMotionAt, runUntil, enableAckAt;
        bool stopAck, closeAfterStop, awaitingMotionMode, waveFinished;
        double waveStartedAt;
        string stopReason;
        SettingCommand pendingSetting;
        bool settingResponded;
        bool verifyingClassicId;
        CanConnectionSettings connectionSettings = CanConnectionSettings.Default;
        string[] configuration = CanConnectionSettings.Default.ConfigurationCommands;
        readonly System.Collections.Generic.Queue<System.Collections.Generic.KeyValuePair<double, string>> classicSent =
            new System.Collections.Generic.Queue<System.Collections.Generic.KeyValuePair<double, string>>();

        public MotorSession() { State = SessionState.Disconnected; LastFeedbackAt = double.NegativeInfinity; }
        void Log(string text) { if (Notice != null) Notice(text); }
        void SetState(SessionState state, string text, double now)
        {
            State = state; enteredAt = now;
            if (StateChanged != null) StateChanged(state, text);
            Log(text);
        }
        void Write(string line)
        {
            link.WriteLine(line);
            CanFrame frame;
            if (Protocol.TryParse(line, out frame))
            {
                if (Trace != null) Trace("TX " + frame.LogDescription);
                if (FrameTraced != null) FrameTraced(true, frame);
            }
            else if (Trace != null) Trace("适配器设置: " + (line == "C" ? "关闭 CAN 通道" : line.StartsWith("S") ?
                "仲裁速率 " + CanConnectionSettings.RateText(connectionSettings.NominalBitRate) : line.StartsWith("Y") ?
                "数据域速率 " + CanConnectionSettings.RateText(connectionSettings.DataBitRate) : line == "O" ? "打开 CAN 通道" : line));
        }
        void Send(CanFrame frame) { Write(connectionSettings.FormatFrame(frame).ToSlcan()); TxCount++; }
        void SendMotion(double now)
        {
            if (double.IsNaN(waveStartedAt)) waveStartedAt = now;
            double elapsed = (now - waveStartedAt) / 1000;
            float target = Active.Waveform.ValueAt(Active.Target, elapsed);
            if (!Active.Profile.Fd && Active.Mode == MotionMode.Speed)
            {
                float previous = LastMotionSent == null ? 0 : LastMotionSent.Target;
                double step = LastMotionSent == null ? 0 : MotorProfile.ClassicSpeedSlew * Math.Max(0, Math.Min(75, now - lastMotionAt)) / 1000;
                target = (float)(previous + Math.Max(-step, Math.Min(step, target - previous)));
            }
            MotionCommand wire = Active.Waveform.Kind != MotionWaveKind.None || target != Active.Target ? Active.AtTarget(target) : Active;
            CanFrame frame = wire.Frame(sequence++);
            Send(frame); MotionTxCount++; lastMotionAt = now; nextAt = now + Active.PeriodMs;
            if (!Active.Profile.Fd)
            {
                classicSent.Enqueue(new System.Collections.Generic.KeyValuePair<double, string>(now, frame.ToSlcan()));
                while (classicSent.Count > 64) classicSent.Dequeue();
            }
            LastMotionSent = wire;
            waveFinished = Active.Waveform.IsComplete(elapsed) && wire.Target == 0;
            if (MotionSent != null) MotionSent(wire);
        }
        public void Connect(ICanTransport transport, int selectedId, double now)
        { Connect(transport, selectedId, now, CanConnectionSettings.Default); }
        public void Connect(ICanTransport transport, int selectedId, double now, CanConnectionSettings settings)
        {
            if (State != SessionState.Disconnected) { transport.Dispose(); throw new InvalidOperationException("请先断开当前连接。"); }
            if (selectedId < 1 || selectedId > 255) { transport.Dispose(); throw new ArgumentException("无效关节 ID。"); }
            if (settings == null) { transport.Dispose(); throw new ArgumentNullException("settings"); }
            connectionSettings = settings; configuration = settings.ConfigurationCommands;
            link = transport; jointId = selectedId; Active = null; LastMotionSent = null; LastFeedback = null;
            LastFeedbackAt = double.NegativeInfinity; TxCount = RxCount = MotionTxCount = 0;
            framer = new SlcanFramer(); closeAfterStop = false; pendingSetting = null; verifyingClassicId = false;
            classicSent.Clear();
            try
            {
                link.Open(); link.Advance(now);
                if (link is ChuangXinTransport)
                {
                    SetState(SessionState.Idle, "已连接 · " + settings.Summary + " · 等待设备应答", now);
                    return;
                }
                configIndex = 0; SetState(SessionState.Configuring, "正在配置适配器…", now);
                Write(configuration[configIndex]); nextAt = now + 40;
            }
            catch (Exception ex) { BreakLink("连接失败：" + ex.Message, now); }
        }
        public void Start(MotionCommand command, double now)
        {
            if (State != SessionState.Idle) throw new InvalidOperationException("请等待连接完成或先停止当前运行。");
            if (command.Profile != connectionSettings.Profile) throw new InvalidOperationException("电机配置与连接不一致，请断开后选择。");
            Active = command; jointId = command.JointId; sequence = 0;
            waveStartedAt = double.NaN; waveFinished = false;
            stopAck = false; closeAfterStop = false;
            if (!connectionSettings.Profile.Fd)
            {
                LastMotionSent = null;
                SetState(SessionState.PreStop, "CAN 2.0B 启动准备：静默 150 ms，随后控制帧直接使能；无禁能状态回读", now);
                return;
            }
            SetState(SessionState.PreStop, "启动准备：发送停止，等待设备确认", now);
            Send(Protocol.Enable(jointId, false));
        }
        public void Apply(MotionCommand command)
        {
            if (State != SessionState.Running) throw new InvalidOperationException("当前没有运行中的发送任务。");
            if (command.Profile != Active.Profile || command.Mode != Active.Mode || command.JointId != jointId || command.FrequencyHz != Active.FrequencyHz)
                throw new InvalidOperationException("切换模式、ID 或发送频率前请先停止。");
            if (command.SameReferences(Active)) return;
            if (!command.Waveform.Equals(Active.Waveform)) { waveStartedAt = double.NaN; waveFinished = false; }
            Active = command;
            Log("已更新发送参考：" + command.ReferenceText + "；下个周期生效，运行结束时间不变。");
        }
        public void ExecuteSetting(SettingCommand command, double now)
        {
            if (State != SessionState.Idle) throw new InvalidOperationException("请先停止并等待空闲，再执行查询或关节设置。");
            if (!command.Supported) throw new InvalidOperationException("当前固件未实现此指令，仅允许预览。");
            if (command.Profile != connectionSettings.Profile) throw new InvalidOperationException("设置与连接的电机配置不一致。");
            if (!command.Profile.Fd && command.WritesFlash && !command.ManualStopConfirmed)
                throw new InvalidOperationException("CAN 2.0B 没有禁能状态回读；请先人工确认停机，再执行单次 Flash 设置。");
            pendingSetting = command; settingResponded = false; jointId = command.JointId;
            verifyingClassicId = false;
            if (command.WritesFlash)
            {
                stopAck = false;
                if (!command.Profile.Fd) { SetState(SessionState.SettingPreStop, "CAN 2.0B：已人工确认停机，保持静默后执行一次设置", now); return; }
                SetState(SessionState.SettingPreStop, "关节设置：先停止并等待确认", now);
                Send(Protocol.Enable(jointId, false));
            }
            else BeginSetting(now);
        }
        void BeginSetting(double now)
        {
            SetState(SessionState.Servicing, pendingSetting.Name + "：已发送，等待应答", now);
            Send(pendingSetting.Frame());
        }
        internal void UpgradeFirmware(int id, FirmwareImage image, byte[] version, double now)
        {
            if (State != SessionState.Idle || !connectionSettings.Profile.Fd)
                throw new InvalidOperationException("请在 CAN FD 连接空闲时开始固件升级。");
            if (id < 1 || id > 255 || image == null || version == null || version.Length != 4)
                throw new ArgumentException("固件、目标版本或关节 ID 无效。");
            jointId = id;
            firmwareUpgrade = new FirmwareUpgrade(id, image, version, Send, ReportFirmware,
                FinishFirmware);
            SetState(SessionState.UpgradingFirmware, "固件升级 · 等待禁能应答", now);
            ReportFirmware("固件升级 · 等待禁能应答");
            try { firmwareUpgrade.Begin(now); }
            catch (Exception ex) { BreakLink("固件升级 · 通信中断：" + ex.Message, now); }
        }

        void ReportFirmware(string message)
        {
            if (FirmwareProgress != null) FirmwareProgress(message);
        }

        void FinishFirmware(bool success, string summary, double now)
        {
            bool reconnect = !success && firmwareUpgrade.InstallationRequested;
            firmwareUpgrade = null;
            ReportFirmware(summary);
            if (reconnect) CloseLink(summary + " 已断开 CAN，请重新连接后查询版本。", now);
            else SetState(SessionState.Idle, summary, now);
        }

        public void Stop(int selectedId, string reason, double now, bool disconnect)
        {
            if (State == SessionState.Disconnected) return;
            if (State == SessionState.Configuring) { CloseLink("配置已取消，连接已断开", now); return; }
            if (State == SessionState.Stopping) { closeAfterStop |= disconnect; return; }
            if (pendingSetting != null && State == SessionState.Servicing && pendingSetting.WritesFlash)
                Log("已发送的 Flash 设置不可撤回；若未收到确认，请重新查询 ID 或核对零点，不自动重发。");
            pendingSetting = null;
            verifyingClassicId = false;
            if (firmwareUpgrade != null)
            {
                bool installing = firmwareUpgrade.InstallationRequested;
                firmwareUpgrade = null;
                reason = installing ? reason + "；安装请求已发出，升级结果未知" : reason + "；已取消固件升级";
                disconnect |= installing;
                ReportFirmware(reason);
            }
            if (Active == null && selectedId >= 1 && selectedId <= 255) jointId = selectedId;
            closeAfterStop = disconnect; stopReason = reason; stopAck = false;
            if (!connectionSettings.Profile.Fd)
            {
                stopRemaining = 0;
                SetState(SessionState.Stopping, reason + "；已取消全部发送，等待设备通信超时，禁能未确认", now);
                return;
            }
            stopRemaining = 2;
            SetState(SessionState.Stopping, reason + "；已取消周期发送，正在禁能", now);
            Send(Protocol.Enable(jointId, false)); nextAt = now + 20;
        }
        public double RemainingSeconds(double now)
        { return State != SessionState.Running || double.IsInfinity(runUntil) ? -1 : Math.Max(0, (runUntil - now) / 1000); }

        public void Tick(double now)
        {
            if (link == null) return;
            try
            {
                link.Advance(now);
                foreach (string line in framer.Feed(link.ReadAvailable())) Receive(line, now);
                switch (State)
                {
                    case SessionState.Configuring:
                        if (now >= nextAt)
                        {
                            configIndex++;
                            if (configIndex < configuration.Length) { Write(configuration[configIndex]); nextAt = now + 40; }
                            else SetState(SessionState.Idle, "已连接 · " + connectionSettings.Summary + " · 等待设备应答", now);
                        }
                        break;
                    case SessionState.PreStop:
                        if (!connectionSettings.Profile.Fd)
                        {
                            if (now - enteredAt >= 150)
                            {
                                LastFeedback = null; LastFeedbackAt = now;
                                runUntil = Active.DurationSeconds == 0 ? double.PositiveInfinity : now + Active.DurationSeconds * 1000;
                                SetState(SessionState.Running, "CAN 2.0B 正在发送控制 · " + Active.FrequencyHz + " Hz；使能/模式状态未知", now);
                                SendMotion(now);
                            }
                            break;
                        }
                        if (stopAck && now - enteredAt >= 20)
                        {
                            LastFeedback = null;
                            SetState(SessionState.Preflight, "启动准备：读取设备状态", now);
                            Send(Protocol.QueryStatus(jointId));
                        }
                        else if (now - enteredAt > 500) Stop(jointId, "未收到停止确认，未发送使能", now, false);
                        break;
                    case SessionState.Preflight:
                        if (LastFeedback != null)
                        {
                            if (!LastFeedback.Finite || LastFeedback.Errors != 0)
                                Stop(jointId, "反馈异常或设备有故障，未发送使能", now, false);
                            else
                            {
                                enableAckAt = double.PositiveInfinity;
                                SetState(SessionState.Enabling, "使能命令已发送，等待确认", now);
                                Send(Protocol.Enable(jointId, true));
                            }
                        }
                        else if (now - enteredAt > 500) Stop(jointId, "未收到预检状态，未发送使能", now, false);
                        break;
                    case SessionState.Enabling:
                        if (now - enableAckAt >= FirstMotionDelayMs)
                        {
                            runUntil = Active.DurationSeconds == 0 ? double.PositiveInfinity : now + Active.DurationSeconds * 1000;
                            LastFeedbackAt = now;
                            awaitingMotionMode = true;
                            SetState(SessionState.Running, "正在发送控制 · " + Active.FrequencyHz + " Hz / " + Active.PeriodMs.ToString("0.##") + " ms", now);
                            SendMotion(now);
                        }
                        else if (double.IsPositiveInfinity(enableAckAt) && now - enteredAt > EnableAckTimeoutMs)
                            Stop(jointId, "使能应答超时，已取消启动", now, false);
                        break;
                    case SessionState.SettingPreStop:
                        if (!connectionSettings.Profile.Fd) { if (now - enteredAt >= 150) BeginSetting(now); break; }
                        if (stopAck && now - enteredAt >= 20) BeginSetting(now);
                        else if (now - enteredAt > 500)
                        { pendingSetting = null; SetState(SessionState.Idle, "没有停止应答，未执行 Flash 设置", now); }
                        break;
                    case SessionState.UpgradingFirmware:
                        firmwareUpgrade.Tick(now);
                        break;
                    case SessionState.Servicing:
                        if (now - enteredAt >= 1000)
                        {
                            string result = verifyingClassicId ? "改 ID 应答后未收到新 ID 查询确认；请核对设备，不自动重写 Flash" :
                                settingResponded ? "ID 查询完成" :
                                pendingSetting != null && pendingSetting.Kind == SettingKind.QueryVersion ? "版本查询超时；请检查目标 ID、CAN 设置及固件是否支持查询。" :
                                "查询/设置应答超时；未自动重发，请检查目标 ID 与连接";
                            verifyingClassicId = false;
                            pendingSetting = null; SetState(SessionState.Idle, result, now);
                        }
                        break;
                    case SessionState.Running:
                        if (now >= runUntil) Stop(jointId, "设定运行时间已到", now, false);
                        else if (waveFinished) Stop(jointId, "梯形波已完成", now, false);
                        else if (now - lastMotionAt > 75) Stop(jointId, "发送调度延迟超过 75 ms", now, false);
                        else if (now - LastFeedbackAt > 80) Stop(jointId, "80 ms 内没有新状态反馈", now, false);
                        else if (now >= nextAt) SendMotion(now);
                        break;
                    case SessionState.Stopping:
                        if (!connectionSettings.Profile.Fd)
                        {
                            if (now - enteredAt >= (Active != null && Active.Mode == MotionMode.Speed ? 550 : 150))
                            {
                                string result = stopReason + " · 已停发；设备依赖通信超时停机，禁能状态未知";
                                if (closeAfterStop) CloseLink(result + "，连接已断开", now);
                                else { Active = null; SetState(SessionState.Idle, result, now); }
                            }
                            break;
                        }
                        if (stopRemaining > 0 && now >= nextAt)
                        {
                            Send(Protocol.Enable(jointId, false)); stopRemaining--; nextAt = now + 20;
                        }
                        if (stopRemaining == 0 && ((stopAck && now >= nextAt) || now - enteredAt >= 500))
                        {
                            string text = stopReason + (stopAck ? " · 已收到停止应答" : " · 未收到停止应答，请检查设备");
                            if (closeAfterStop) CloseLink(text + "，连接已断开", now);
                            else { Active = null; SetState(SessionState.Idle, text, now); }
                        }
                        break;
                }
            }
            catch (Exception ex) { BreakLink("通信中断：" + ex.Message, now); }
        }

        void Receive(string line, double now)
        {
            if (line.Length == 0) return; // Adapter command acknowledgement, not a motor acknowledgement.
            if (line == "\a")
            {
                if (Trace != null) Trace("RX 适配器报错：发送被拒绝");
                if (State == SessionState.Configuring) { BreakLink("适配器拒绝配置，请检查 SLCAN 固件", now); return; }
                if (State != SessionState.Stopping) Stop(jointId, "适配器返回发送错误", now, false);
                return;
            }
            CanFrame frame;
            if (!Protocol.TryParse(line, out frame))
            { if (Trace != null) Trace("RX 无法识别的串口数据（ASCII 字节）: " + Protocol.Hex(System.Text.Encoding.ASCII.GetBytes(line), true)); return; }
            if (Trace != null) Trace("RX " + frame.LogDescription);
            if (FrameTraced != null) FrameTraced(false, frame);
            RxCount++;
            if (firmwareUpgrade != null) { firmwareUpgrade.Receive(frame, now); return; }
            if (!connectionSettings.Profile.Fd) { ReceiveClassic(frame, now); return; }
            if (!frame.Fd) return;
            string decoded = ReplyText.Describe(frame);
            if (frame.Data.Length == 16 && frame.Data[0] == 0x85 && EmptyMcuId(frame.Data))
                decoded += "（MCUID 全零，设备可能未实现唯一标识）";
            if (decoded.Length > 0) Log(decoded.Replace("\r\n", " | "));
            if (frame.Id == jointId && frame.Data.Length > 0 && frame.Data[0] >= 0xA1 && frame.Data[0] <= 0xA5 && decoded.Length > 0 && TestFrameReceived != null)
                TestFrameReceived(frame);
            if (State == SessionState.Servicing && pendingSetting != null && pendingSetting.Matches(frame))
            {
                settingResponded = true;
                if (pendingSetting.Kind != SettingKind.QueryId)
                {
                    if (pendingSetting.Kind == SettingKind.QueryStatus)
                    {
                        Feedback measured = Feedback.Decode(frame, connectionSettings.Profile);
                        decoded = "当前状态：" + measured.ModeName + " · " + measured.ErrorText;
                    }
                    var result = new SettingResult { Kind = pendingSetting.Kind,
                        Success = pendingSetting.Kind != SettingKind.SetZero || frame.Data[1] == 1,
                        NewId = pendingSetting.Kind == SettingKind.ChangeId ? pendingSetting.NewId : 0, Text = decoded };
                    if (result.NewId != 0) jointId = result.NewId;
                    if (result.Kind == SettingKind.ChangeId || result.Kind == SettingKind.SetZero)
                    { LastFeedback = null; LastFeedbackAt = double.NegativeInfinity; }
                    pendingSetting = null;
                    if (SettingReceived != null) SettingReceived(result);
                    SetState(SessionState.Idle, decoded, now);
                }
            }
            if (frame.Id == 0 && frame.Data.Length == 2 && frame.Data[0] == 0x80)
            {
                int found = frame.Data[1];
                if (found >= 1 && found <= 255 && IdReceived != null) IdReceived(found);
                return;
            }
            if (frame.Id != jointId) return;
            if (frame.Data.Length == 2 && frame.Data[0] == 0x90)
            {
                if (frame.Data[1] == 0 && (State == SessionState.PreStop || State == SessionState.Stopping || State == SessionState.SettingPreStop)) stopAck = true;
                if (frame.Data[1] == 1 && State == SessionState.Enabling &&
                    double.IsPositiveInfinity(enableAckAt) && now - enteredAt <= EnableAckTimeoutMs)
                {
                    enableAckAt = now;
                    Log("已确认使能，等待 " + FirstMotionDelayMs + " ms 后发送首条控制帧");
                }
                return;
            }
            Feedback value = Feedback.Decode(frame, connectionSettings.Profile);
            if (value == null) return;
            // The first control reply can still report enabled mode while the firmware enters the requested mode.
            bool enteringMotionMode = State == SessionState.Running && awaitingMotionMode && value.Mode == EnabledMode;
            LastFeedback = value;
            if (!enteringMotionMode) LastFeedbackAt = now;
            if (FeedbackReceived != null) FeedbackReceived(value);
            if (State == SessionState.Running || State == SessionState.Enabling)
            {
                if (!value.Finite || value.Errors != 0) Stop(jointId, "检测到故障或非有限反馈值", now, false);
                else if (State == SessionState.Running)
                {
                    if (value.Mode == Active.FirmwareMode) awaitingMotionMode = false;
                    else if (!enteringMotionMode) Stop(jointId, "反馈模式发生变化", now, false);
                }
            }
        }

        void ReceiveClassic(CanFrame frame, double now)
        {
            if (frame.Fd || frame.Data.Length != 8) return;
            while (classicSent.Count > 0 && now - classicSent.Peek().Key > 100) classicSent.Dequeue();
            foreach (var sent in classicSent)
                if (sent.Value == frame.ToSlcan()) { Log("忽略与近期控制 TX 完全相同的 RX（疑似适配器本地回显）"); return; }
            byte[] d = frame.Data;
            if (State == SessionState.Servicing && pendingSetting != null &&
                (pendingSetting.Kind == SettingKind.QueryVersion || pendingSetting.Kind == SettingKind.QueryPosition) &&
                pendingSetting.Matches(frame))
            {
                string decoded = ReplyText.Describe(frame);
                var result = new SettingResult { Kind = pendingSetting.Kind, Success = true, Text = decoded };
                pendingSetting = null;
                if (SettingReceived != null) SettingReceived(result);
                SetState(SessionState.Idle, decoded, now);
                return;
            }
            if (frame.Id == 0x7FF)
            {
                bool discovered = d[0] == 0xFF && d[1] == 0xFF && d[2] == 1 && d[3] == 0 && d[4] > 0;
                if (discovered && IdReceived != null) IdReceived(d[4]);
                if (State != SessionState.Servicing || pendingSetting == null) return;
                if (verifyingClassicId)
                {
                    if (!discovered || d[4] != pendingSetting.NewId) return;
                    int old = pendingSetting.JointId, next = pendingSetting.NewId;
                    jointId = next; verifyingClassicId = false; pendingSetting = null;
                    LastFeedback = null; LastFeedbackAt = double.NegativeInfinity;
                    string text = "ID 修改应答及单次查询确认：" + old + " → " + next + "；未验证重上电持久化";
                    if (SettingReceived != null) SettingReceived(new SettingResult { Kind = SettingKind.ChangeId, Success = true, NewId = next, Text = text });
                    SetState(SessionState.Idle, text, now); return;
                }
                if (!pendingSetting.Matches(frame)) return;
                settingResponded = true;
                if (pendingSetting.Kind == SettingKind.QueryId) return;
                if (pendingSetting.Kind == SettingKind.ChangeId)
                {
                    verifyingClassicId = true; enteredAt = now;
                    Log("收到改 ID 成功候选，正在单次查询新 ID；不重写 Flash");
                    Send(new SettingCommand(SettingKind.QueryId, jointId, 1, connectionSettings.Profile).Frame()); return;
                }
                bool zeroAccepted = d[3] == 1 || d[3] == 3;
                string result = zeroAccepted ? "零点设置返回 " + d[3].ToString("X2") + "（成功候选，Flash 未校验）" : "零点设置返回 00；零点仍可能已被改写，请核对设备";
                pendingSetting = null; LastFeedback = null; LastFeedbackAt = double.NegativeInfinity;
                if (SettingReceived != null) SettingReceived(new SettingResult { Kind = SettingKind.SetZero, Success = zeroAccepted, Text = result });
                SetState(SessionState.Idle, result, now); return;
            }
            if (frame.Id != jointId) return;
            Feedback value = Feedback.Decode(frame, connectionSettings.Profile);
            if (value != null)
            {
                LastFeedback = value; LastFeedbackAt = now;
                if (FeedbackReceived != null) FeedbackReceived(value);
            }
            else
            {
                TemperatureReading temp = connectionSettings.Profile.PlanetaryFeedback ? null : ClassicProtocol.DecodeTemperature(frame);
                if (temp != null && TemperatureReceived != null) TemperatureReceived(temp);
                else if (d[0] >> 5 == 2 || d[0] >> 5 == 4) Log("CAN 2.0B 简略反馈：无有效位置/速度/电流字段；" + ClassicProtocol.ErrorText(d[0] & 31));
            }
            int type = d[0] >> 5;
            if ((type == 1 || type == 2 || type == 4 || type == 5) && (d[0] & 31) != 0 && State == SessionState.Running)
                Stop(jointId, "CAN 2.0B " + ClassicProtocol.ErrorText(d[0] & 31), now, false);
        }

        static bool EmptyMcuId(byte[] payload)
        {
            for (int i = 1; i <= 12; i++) if (payload[i] != 0) return false;
            return true;
        }

        void BreakLink(string reason, double now)
        {
            if (firmwareUpgrade != null)
            {
                string prefix = firmwareUpgrade.InstallationRequested ? "固件升级结果未知：" : "固件升级中断：";
                firmwareUpgrade = null;
                ReportFirmware(prefix + reason);
            }
            // Best effort only: never claim a stop was confirmed after an I/O failure.
            if (link != null && State != SessionState.Configuring && connectionSettings.Profile.Fd)
            {
                try { Send(Protocol.Enable(jointId, false)); }
                catch (Exception ex) { reason += "，禁能发送失败，" + ex.Message; }
            }
            CloseLink(reason + "；停止未确认", now);
        }
        void CloseLink(string reason, double now)
        {
            try { if (link != null) { try { if (!(link is ChuangXinTransport)) Write("C"); } finally { link.Dispose(); } } }
            catch (Exception ex) { Log("释放串口：" + ex.Message); }
            finally { link = null; Active = null; pendingSetting = null; firmwareUpgrade = null; SetState(SessionState.Disconnected, reason, now); }
        }
        public void Dispose() { CloseLink("连接已释放", 0); }
    }
}
