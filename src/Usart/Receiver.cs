using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Threading;

namespace PhaseCurrentHost
{
    public sealed class ReceiverStats
    {
        public string State, Source, Error, RecordingPath, RecordingError;
        public string TimeAxis;
        public bool AutomaticLogging;
        public long TimerCorrected, TimerFallback;
        public string ProtocolFailure, HeaderHex, DiagnosticPath, DiagnosticError;
        public long Bytes, Blocks, CrcErrors, Headers, UnknownVersions, Discarded, Nonfinite, Missing, Discontinuities, RecordWritten, RecordDropped, Evicted, SerialErrors, SerialOverruns;
        public long SerialFrameErrors, SerialParityErrors;
        public int Segment, Cached, Buffered;
        public int Baud, ProtocolVersion;
        public FrameKind ProtocolKind;
        public int FastChannels, MediumChannels, SlowChannels;
        public long FastBlocks, MediumBlocks, SlowBlocks, FastSamples, MediumSamples, SlowSamples;
        public long FastMissing, MediumMissing, SlowMissing;
        public double ProtocolByteRate;
        public long Samples, ValidBytes, InvalidPayloads;
        public double Rate, LastValidAge, DurationSeconds;
        public bool Running, Recording;
        public bool LogicInput;
        public long LogicSampleRate, LogicSamples, LogicPackedBytes, UartFramingErrors, UartFalseStarts;
        public int LogicChannel;
        public string LogicTransport;
        public string LogicLevel;
        public double LogicDecodeBaud;
        public string LogicBaudDetails;
        public double ExpectedBytesPerSecond { get { return ProtocolByteRate > 0 ? ProtocolByteRate : Samples > 0 ? Rate * ValidBytes / Samples : WireProtocol.MinimumBytesPerSecond(Rate); } }
        public double AverageBytesPerSecond { get { return DurationSeconds > 0 ? Bytes / DurationSeconds : 0; } }
        public double AverageSamplesPerSecond { get { return DurationSeconds > 0 ? Samples / DurationSeconds : 0; } }
        public double LineUsagePercent { get { return Baud > 0 ? ExpectedBytesPerSecond * 10 / Baud * 100 : 0; } }
        public double DecodeLineUsagePercent { get { double actual = LogicInput ? LogicDecodeBaud : Baud; return actual > 0 ? ExpectedBytesPerSecond * 1000 / actual : 0; } }
        public string ValidationStatus
        {
            get
            {
                if (Error != null) return "接收失败";
                if (Blocks == 0 && (SerialFrameErrors > 0 || SerialParityErrors > 0))
                    return "串口帧/奇偶校验错误，核对两端波特率和 8N1";
                if (Blocks == 0) return Bytes == 0 ? LogicInput && LogicSamples > 0 ? "已采集电平，尚无 UART 字节" : "等待接收" : "有字节但未识别数据帧，核对 COM / 波特率 / 固件模式";
                if (LogicInput && UartFramingErrors > 0) return "DSLogic UART 停止位错误，检查波特率、采样率、阈值和接地";
                if (CrcErrors > 0 || InvalidPayloads > 0 || Headers > 0 || UnknownVersions > 0 || Missing > 0 || Discontinuities > 0 || SerialErrors > 0 || SerialOverruns > 0)
                    return "接收存在 CRC 错误、序号缺口或串口异常";
                if (LineUsagePercent >= 100) return "数据量超过串口容量；核对两端波特率、通道数和板端采样频率";
                if (Nonfinite > 0) return "CRC 通过且序号连续，存在非有限样本";
                if (LastValidAge > 1) return "此前 CRC 通过且序号连续，当前已无新块";
                return "当前 CRC 通过且序号连续";
            }
        }
        public string VerificationReport()
        {
            var c = CultureInfo.InvariantCulture;
            return "USART 接收验证报告\r\n报告时间=" + DateTime.Now.ToString("o", c) + "\r\n数据源=" + Source + "\r\n状态=" + State +
                "\r\n验证结论=" + ValidationStatus + "\r\n检查范围=帧头、CRC32、序号、有限浮点；不证明变量的物理含义或传感器标定正确\r\n" + Summary() +
                "\r\n最后 CRC 通过块距今秒=" + (double.IsInfinity(LastValidAge) ? "尚无 CRC 通过块" : LastValidAge.ToString("F3", c)) +
                "\r\n最后协议诊断=" + ProtocolFailure + "\r\n候选头=" + HeaderHex + "\r\n诊断日志=" + DiagnosticPath +
                "\r\n记录文件=" + RecordingPath + "\r\n记录写入字节=" + RecordWritten + "\r\n记录丢弃字节=" + RecordDropped +
                "\r\n记录错误=" + RecordingError + "\r\n日志错误=" + DiagnosticError + "\r\n";
        }
        public string Diagnosis
        {
            get
            {
                if (Error != null) return "连接/接收失败：" + Error;
                if (LogicInput && Bytes == 0) return "DSLogic 已采集 " + LogicSamples + " 点（" + LogicLevel + "），尚无 UART 字节；检查 D" + LogicChannel + "、PB6、共地、反相和两端波特率。";
                if (Bytes == 0) return Running ? "尚未收到字节。" : "尚未接收数据。";
                if (Blocks > 0) return FrameLayout.Magic(ProtocolKind) + (ProtocolVersion == WireProtocol.NoWireVersion ? "（无版本字段）" : " v" + ProtocolVersion) + " CRC32：已接收 " + Samples + " 组 CRC 通过数据" +
                    (CrcErrors > 0 ? "；已丢弃 " + CrcErrors + " 个 CRC 错误候选块，曲线缺口保留。" : "。") +
                    (Nonfinite > 0 ? "包含非有限样本。" : "") + (LastValidAge > 1 ? "最近无新块。" : "");
                if (SerialFrameErrors > 0 || SerialParityErrors > 0)
                    return "串口帧错误 " + SerialFrameErrors + "、奇偶校验错误 " + SerialParityErrors +
                        "；尚无有效通道帧。核对电脑/板端实际波特率（当前电脑 " + Baud + "）及 8N1。";
                if (Headers > 0) return "已收到字节，但头字段不符；当前PCUR为15字节头、无版本字段；兼容历史PCUR v3/v4、PCMD/PCSL v1的float32通道；旧v4/64或256/3按压缩解码，均需CRC32。";
                if (CrcErrors > 0) return "已检测到 CRC32 错误，正在重新同步。";
                if (SerialErrors > 0) return "已收到字节但串口报告异常，尚无有效通道帧；请核对两端实际波特率及 8N1。";
                if (Bytes >= 4096) return "持续收到字节但未找到 PCUR / PCMD / PCSL 帧头；核对电脑/板端实际波特率和固件输出模式，尚不能绘制通道。";
                return "已收到字节，等待完整CRC32帧；长度按帧头组数和通道数识别，旧压缩格式单独解码。";
            }
        }
        public string Summary()
        {
            var c = CultureInfo.InvariantCulture;
            return "automatic_usart_log_enabled=" + AutomaticLogging + "\r\ntime_axis=" + TimeAxis + "\r\ntimer_corrected_samples=" + TimerCorrected + "\r\ntimer_fallback_samples=" + TimerFallback +
                "\r\nprotocol_magic=" + FrameLayout.Magic(ProtocolKind) + "\r\nprotocol_version=" + (ProtocolVersion == WireProtocol.NoWireVersion ? "none" : ProtocolVersion.ToString(c)) + "\r\npayload_checksum=CRC32/ISO-HDLC\r\nselected_baud=" + Baud + "\r\nnominal_sample_rate=" + Rate.ToString("R", c) +
                "\r\nfast_channels=" + FastChannels + "\r\nfast_blocks=" + FastBlocks + "\r\nmedium_blocks=" + MediumBlocks + "\r\nslow_blocks=" + SlowBlocks +
                "\r\nfast_samples=" + FastSamples + "\r\nmedium_samples=" + MediumSamples + "\r\nslow_samples=" + SlowSamples +
                "\r\nfast_missing_samples=" + FastMissing + "\r\nmedium_missing_samples=" + MediumMissing + "\r\nslow_missing_samples=" + SlowMissing +
                "\r\nreceive_duration_s=" + DurationSeconds.ToString("F3", c) + "\r\nexpected_bytes_per_second=" + ExpectedBytesPerSecond.ToString("F1", c) +
                "\r\nnominal_line_usage_percent=" + LineUsagePercent.ToString("F2", c) + "\r\naverage_bytes_per_second=" + AverageBytesPerSecond.ToString("F1", c) +
                "\r\naverage_crc_valid_samples_per_second=" + AverageSamplesPerSecond.ToString("F1", c) +
                "\r\nreceived_bytes=" + Bytes + "\r\ncrc_valid_blocks=" + Blocks + "\r\ncrc_valid_samples=" + Samples + "\r\ncrc_errors=" + CrcErrors +
                "\r\ninvalid_payloads=" + InvalidPayloads + "\r\ninvalid_headers=" + Headers + "\r\nunknown_versions=" + UnknownVersions + "\r\ndiscarded_bytes=" + Discarded + "\r\nestimated_missing_samples=" + Missing +
                "\r\nsequence_discontinuities=" + Discontinuities + "\r\nnonfinite_samples=" + Nonfinite + "\r\nparser_tail_bytes=" + Buffered +
                "\r\nhost_acquisition_queue=" + (LogicInput ? "dslogic_native_bounded_32_blocks_then_synchronous_uart_parser" : "none_synchronous_parser") +
                "\r\nhost_queue_overflow=0\r\nserial_error_events=" + SerialErrors + "\r\nserial_overrun_events=" + SerialOverruns + "\r\nserial_frame_error_events=" + SerialFrameErrors + "\r\nserial_parity_error_events=" + SerialParityErrors + "\r\ncache_evicted_samples=" + Evicted +
                "\r\nlogic_input=" + LogicInput + "\r\nlogic_sample_rate_hz=" + LogicSampleRate + "\r\nlogic_channel=" + LogicChannel +
                "\r\nlogic_samples=" + LogicSamples + "\r\nlogic_packed_bytes=" + LogicPackedBytes + "\r\nuart_stop_bit_errors=" + UartFramingErrors +
                "\r\nuart_false_starts=" + UartFalseStarts + "\r\nlogic_transport=" + LogicTransport +
                "\r\nlogic_level=" + LogicLevel +
                "\r\nrecord_layer=" + (LogicInput ? "uart_decoded_bytes_not_logic_samples" : "received_bytes") +
                (LogicInput ? "\r\n" + LogicBaudDetails + "\r\nactual_line_usage_percent=" + DecodeLineUsagePercent.ToString("F2", c) : "");
        }
    }

    public sealed class Receiver : IDisposable
    {
        readonly object gate = new object();
        readonly object diagnosticGate = new object();
        bool automaticLogging = true, diagnosticsEligible;
        volatile MotorHost.ScopeTimeAnchor displayTime = new MotorHost.ScopeTimeAnchor(false);
        internal MotorHost.ScopeTimeAnchor DisplayTime { get { return displayTime; } }
        readonly CurrentHistory history = new CurrentHistory();
        // 当前固件不发中低频帧；等第一帧到达后再分配对应缓存。
        CurrentHistory mediumHistory, slowHistory;
        StreamParser parser = new StreamParser();
        StreamSequenceTracker sequence = new StreamSequenceTracker(WireProtocol.DefaultSampleRate);
        TimerTimeSettings timerSettings = new TimerTimeSettings();
        internal TimerTimeSettings ActiveTimerSettings { get { lock (gate) return timerSettings.Copy(); } }
        readonly Stopwatch watch = Stopwatch.StartNew();
        double lastValid = double.NegativeInfinity, rate = WireProtocol.DefaultSampleRate;
        double started, duration;
        int selectedBaud = WireProtocol.DefaultBaudRate;
        Thread thread;
        volatile bool stop;
        bool running, replaying;
        string state = "未连接", source = "", error;
        RawRecorder recorder;
        string lastRecordPath, lastRecordError;
        long lastRecordWritten, lastRecordDropped;
        long serialErrors, serialOverruns, serialFrameErrors, serialParityErrors;
        RawBytePreview preview = new RawBytePreview();
        ReceiveDiagnostics diagnostics;
        string diagnosticPath, diagnosticError;
        DslogicSettings logicSettings;
        long logicSamples, logicPackedBytes, uartFramingErrors, uartFalseStarts;
        string logicTransport;
        string logicLevel;
        public void Start(string port, int baud, double nominalRate, bool demo, string replayPath, TimerTimeSettings timer = null)
        { StartCore(port, baud, nominalRate, demo, replayPath, null, timer ?? (replayPath == null ? null : TimerTimeSettings.ReadRecording(replayPath))); }
        public void StartDslogic(DslogicSettings settings, double nominalRate, TimerTimeSettings timer = null)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            var copy = settings.Copy();
            if (copy.CaptureFile != null) copy.SampleRate = DslogicInput.DslSampleRate(copy.CaptureFile);
            copy.Validate();
            StartCore("", copy.Baud, nominalRate, false, null, copy, timer);
        }
        void StartCore(string port, int baud, double nominalRate, bool demo, string replayPath, DslogicSettings logic, TimerTimeSettings timer)
        {
            if (replayPath == null && (logic == null || logic.CaptureFile == null)) WireProtocol.ValidateLink(baud, nominalRate);
            lock (gate)
            {
                if (running || thread != null && thread.IsAlive) throw new InvalidOperationException("接收线程尚未结束。");
                if (recorder != null) throw new InvalidOperationException("请先结束当前记录。");
                var configuredTime = (timer ?? new TimerTimeSettings()).Copy();
                var configuredSequence = new StreamSequenceTracker(nominalRate, configuredTime);
                timerSettings = configuredTime; sequence = configuredSequence; rate = nominalRate; parser = new StreamParser(); history.Clear(); mediumHistory = slowHistory = null;
                selectedBaud = baud; started = watch.Elapsed.TotalSeconds; duration = 0;
                lastValid = double.NegativeInfinity; error = null; stop = false; running = true; state = "正在连接…";
                serialErrors = serialOverruns = serialFrameErrors = serialParityErrors = 0;
                preview = new RawBytePreview(); diagnosticPath = diagnosticError = null;
                logicSettings = logic; logicSamples = logicPackedBytes = uartFramingErrors = uartFalseStarts = 0; logicTransport = null; logicLevel = "尚无样本";
                diagnosticsEligible = logic != null || !demo && replayPath == null;
                replaying = replayPath != null || logic != null && logic.CaptureFile != null;
                displayTime = new MotorHost.ScopeTimeAnchor(replaying);
                source = logic != null ? logic.Description : replayPath != null ? "BIN 回放：" + replayPath : demo ? "模拟流 · 20,000 组/s" : port + " · " + baud + " / 8N1";
                thread = new Thread(delegate() { Run(port, baud, demo, replayPath, logic); }) { IsBackground = true, Name = "USART receiver" }; thread.Start();
            }
        }
        void Feed(byte[] data, int n)
        {
            lock (gate)
            {
                if (recorder != null) recorder.Add(data, n);
                preview.Add(data, n); if (diagnostics != null) diagnostics.Capture(data, n);
                parser.Feed(data, 0, n, AcceptBlock);
                if (diagnostics != null) diagnostics.Observe(StatsUnsafe(), watch.Elapsed.TotalSeconds, parser.Blocks == 0 ? preview.Text() : "");
            }
        }
        void AcceptBlock(CurrentBlock b)
        {
            // 分层帧分别按 1/2/200 个控制周期解算；温度和角度不能流入三相电流曲线。
            if (!replaying && (logicSettings == null ? selectedBaud : logicSettings.DecodeBaud) < parser.ExpectedBytesPerSecond(rate) * 10)
                throw new InvalidDataException(logicSettings == null ? "实际帧格式的总数据量超过所选波特率容量；当前固件请使用 12000000 / 8N1。" : "实际帧格式的总数据量超过当前接收速率容量；请核对板端波特率及 DSLogic 校正参数。");
            if (b.Kind == FrameKind.Medium && mediumHistory == null) mediumHistory = new CurrentHistory(600000);
            if (b.Kind == FrameKind.Slow && slowHistory == null) slowHistory = new CurrentHistory(6000);
            CurrentHistory destination = b.Kind == FrameKind.Fast ? history : b.Kind == FrameKind.Medium ? mediumHistory : slowHistory;
            var values = sequence.Decode(b);
            destination.Add(values); lastValid = watch.Elapsed.TotalSeconds;
            if (b.Kind == FrameKind.Fast && !displayTime.Anchored && values.Length > 0)
                displayTime = new MotorHost.ScopeTimeAnchor(replaying, MotorHost.HostTime.Now, values[values.Length - 1].Seconds);
        }
        void FlushPending(bool final = false) { lock (gate) parser.Flush(AcceptBlock, final); }
        void Run(string port, int baud, bool demo, string replay, DslogicSettings logic)
        {
            try
            {
                if (logic != null)
                {
                    InitDiagnostics();
                    var decoder = new LogicUartDecoder(logic.SampleRate, logic.DecodeBaud, logic.Invert);
                    Action<byte[], int, long> receive = delegate(byte[] packed, int length, long valid) {
                        decoder.Feed(packed, length, valid, Feed);
                        lock (gate) { logicSamples = decoder.Samples; logicPackedBytes += length; uartFramingErrors = decoder.FramingErrors; uartFalseStarts = decoder.FalseStarts;
                            logicLevel = decoder.SawHigh && decoder.SawLow ? "出现高低电平" : decoder.SawHigh ? "仅高电平" : decoder.SawLow ? "仅低电平" : "尚无样本"; }
                    };
                    if (logic.CaptureFile != null) {
                        SetState("DSLogic .dsl 解码中"); DslogicInput.ReadDsl(logic, delegate { return stop; }, receive);
                        SetState(stop ? "已停止 .dsl 解码" : ".dsl 解码完成");
                    }
                    else {
                        SetState("DSLogic USB 连接中");
                        DslogicInput.ReadBridge(logic, delegate { return stop; }, receive, delegate(string text) {
                            lock (gate) { logicTransport = text.Length > 1000 ? text.Substring(0, 1000) : text; }
                            if (text.StartsWith("USB ", StringComparison.Ordinal)) SetState("DSLogic USB 采集中");
                        });
                        SetState("DSLogic 已断开");
                    }
                }
                else if (replay != null)
                {
                    using (var f = File.OpenRead(replay))
                    { SetState("BIN 回放中"); var b = new byte[4000]; int n; while (!stop && (n = f.Read(b, 0, b.Length)) > 0) { Feed(b, n); Thread.Sleep(64); } }
                    SetState(stop ? "已停止回放" : "回放完成");
                }
                else if (demo)
                {
                    SetState("模拟接收中"); uint index = 0; var clock = Stopwatch.StartNew();
                    while (!stop)
                    {
                        // 当前九通道固件：32 组/1167 字节、无版本字段，每秒约 625 块；只模拟数据，不控制硬件。
                        int burst = 0;
                        while (!stop && index / WireProtocol.DefaultSampleRate <= clock.Elapsed.TotalSeconds && burst++ < 32)
                        {
                            uint first = index;
                            var frame = WireProtocol.EncodeCurrent(first, delegate(int i, int c) {
                                double t = (first + i) / WireProtocol.DefaultSampleRate;
                                if (c < 2) { int phase = c + 1; return (float)(2.4 * Math.Sin(2 * Math.PI * 50 * t - phase * 2 * Math.PI / 3) + .10 * Math.Sin(2 * Math.PI * 350 * t - phase * 2 * Math.PI / 3)); }
                                return c == 2 ? 48f : c == 3 ? 30f : c == 4 ? 35f : c == 5 ? (float)(t * 3600 % 360) : c == 6 ? (float)(t * 120 % 360) : c == 7 ? (float)(t * 4.8 % 360) : 1000f;
                            });
                            Feed(frame, frame.Length); index = unchecked(index + 32U);
                        }
                        Thread.Sleep(1);
                    }
                    SetState("模拟已断开");
                }
                else
                {
                    using (var serial = new SerialPort(port, baud, Parity.None, 8, StopBits.One))
                    {
                        serial.Handshake = Handshake.None; serial.DtrEnable = false; serial.RtsEnable = false;
                        SerialErrorReceivedEventHandler onError = delegate(object sender, SerialErrorReceivedEventArgs e) {
                            RecordSerialError(e.EventType);
                        };
                        serial.ErrorReceived += onError;
                        serial.ReadBufferSize = 1024 * 1024; serial.ReadTimeout = 100; serial.Open();
                        InitDiagnostics();
                        SetState("串口接收中"); var b = new byte[16384];
                        try { while (!stop) { try { int n = serial.Read(b, 0, b.Length); if (n > 0) Feed(b, n); } catch (TimeoutException) { FlushPending(); } } }
                        finally { serial.ErrorReceived -= onError; }
                    }
                    SetState("已断开");
                }
            }
            catch (Exception ex) { lock (gate) { error = ex.Message; state = "接收失败"; } }
            finally
            {
                FlushPending(true);
                RawRecorder ending; string stats;
                lock (gate) { duration = watch.Elapsed.TotalSeconds - started; running = false; ending = recorder; recorder = null; stats = StatsUnsafe().Summary(); }
                if (ending != null) FinishRecord(ending, stats);
                FinishDiagnostics();
            }
        }
        void RecordSerialError(SerialError eventType)
        {
            lock (gate)
            {
                serialErrors++;
                if ((eventType & (SerialError.Overrun | SerialError.RXOver)) != 0) serialOverruns++;
                if ((eventType & SerialError.Frame) != 0) serialFrameErrors++;
                if ((eventType & SerialError.RXParity) != 0) serialParityErrors++;
            }
        }
        void InitDiagnostics()
        {
            lock (diagnosticGate) {
                lock (gate) { if (!automaticLogging || !running || !diagnosticsEligible || diagnostics != null) return; }
                try {
                    var trace = new ReceiveDiagnostics(Path.Combine(Path.GetDirectoryName(typeof(Receiver).Assembly.Location), "logs"), source, rate, timerSettings);
                    lock (gate) { diagnostics = trace; diagnosticPath = trace.PathName; diagnosticError = null; }
                } catch (Exception ex) { lock (gate) diagnosticError = ex.Message; }
            }
        }
        void FinishDiagnostics()
        {
            lock (diagnosticGate) {
                ReceiveDiagnostics trace; ReceiverStats final;
                lock (gate) { trace = diagnostics; diagnostics = null; final = StatsUnsafe(); }
                if (trace == null) return;
                try { trace.Finish(final); lock (gate) diagnosticError = trace.Error; }
                catch (Exception ex) { lock (gate) diagnosticError = ex.Message; }
                finally { trace.Dispose(); }
            }
        }
        public void SetAutomaticLogging(bool enabled)
        {
            // UI calls this on its existing operation worker. Detach under the receive
            // lock, then flush outside it so data acquisition can keep running.
            lock (diagnosticGate) {
                lock (gate) automaticLogging = enabled;
                if (enabled) InitDiagnostics(); else FinishDiagnostics();
            }
        }
        void SetState(string value) { lock (gate) state = value; }
        public void Stop()
        { stop = true; Thread t; lock (gate) t = thread; if (t != null && t != Thread.CurrentThread) t.Join(); StopRecording(); }
        public void ClearHistory() { lock (gate) { history.Clear(); if (mediumHistory != null) mediumHistory.Clear(); if (slowHistory != null) slowHistory.Clear(); } }
        public CurrentSample[] PlotSnapshot(double start, double end, int pixels, int channel = -1, FrameKind kind = FrameKind.Fast)
        { lock (gate) { var h = FrameHistory(kind); return h == null ? new CurrentSample[0] : h.PlotSnapshot(start, end, pixels, channel); } }
        CurrentHistory FrameHistory(FrameKind kind) { return kind == FrameKind.Fast ? history : kind == FrameKind.Medium ? mediumHistory : slowHistory; }
        public int FrameChannels(FrameKind kind) { lock (gate) return parser.StreamChannels[(int)kind]; }
        public bool ContainsSample(FrameKind kind, CurrentSample sample)
        {
            lock (gate) { var cache = FrameHistory(kind); return cache != null && cache.Contains(sample); }
        }
        public double FrameLatest(FrameKind kind) { lock (gate) { var h = FrameHistory(kind); return h == null ? 0 : h.Latest; } }
        public CurrentSample[][] FrameSnapshots()
        {
            lock (gate) { var data = new CurrentSample[3][]; for (int i = 0; i < 3; i++) { var h = FrameHistory((FrameKind)i); data[i] = h == null ? new CurrentSample[0] : h.Snapshot(); } return data; }
        }
        public CurrentSample[] Recent(int count) { lock (gate) return history.Recent(count); }
        public CurrentSample[] RecentFrame(FrameKind kind, int count)
        { lock (gate) { CurrentHistory h = kind == FrameKind.Fast ? history : kind == FrameKind.Medium ? mediumHistory : slowHistory; return h == null ? new CurrentSample[0] : h.Recent(count); } }
        public CurrentSample[] CacheSnapshot() { lock (gate) return history.Snapshot(); }
        public CurrentSample[] AllCacheSnapshot()
        {
            List<CurrentSample> values;
            lock (gate) {
                values = new List<CurrentSample>(history.Count + (mediumHistory == null ? 0 : mediumHistory.Count) + (slowHistory == null ? 0 : slowHistory.Count));
                values.AddRange(history.Snapshot()); if (mediumHistory != null) values.AddRange(mediumHistory.Snapshot()); if (slowHistory != null) values.AddRange(slowHistory.Snapshot());
            }
            // 复制后在接收锁之外排序，避免全量 CSV 导出长时间阻塞串口解析。
            values.Sort(delegate(CurrentSample a, CurrentSample b) { int n = a.Seconds.CompareTo(b.Seconds); return n != 0 ? n : a.Kind.CompareTo(b.Kind); });
            return values.ToArray();
        }
        public string RawPreview() { lock (gate) return preview.Text(); }
        public double Latest { get { lock (gate) return history.Latest; } }
        public void StartRecording(string path)
        {
            lock (gate)
            {
                if (!running || recorder != null) throw new InvalidOperationException("请先连接数据源，并结束已有记录。");
                recorder = new RawRecorder(path, "source=" + source + "\r\nnominal_sample_rate=" + rate.ToString("R", CultureInfo.InvariantCulture) +
                    "\r\n" + timerSettings.Summary() +
                    "\r\nprotocol=" + WireProtocol.Description + "\r\nrecord=raw_received_bytes_including_noise\r\nrecord_layer=" + (logicSettings == null ? "serial_bytes" : "uart_decoded_bytes_not_logic_samples") +
                    "\r\nsequence_forward_gap_limit_seconds=10\r\nstatistics_scope=whole_connection\r\nstart_received_bytes=" + parser.Bytes + (logicSettings == null ? "" : "\r\n" + logicSettings.BaudMetadata));
                lastRecordPath = path; lastRecordError = null; lastRecordDropped = lastRecordWritten = 0;
            }
        }
        public void StopRecording()
        { RawRecorder ending; string stats; lock (gate) { ending = recorder; recorder = null; stats = StatsUnsafe().Summary(); } if (ending != null) FinishRecord(ending, stats); }
        void FinishRecord(RawRecorder ending, string stats)
        {
            ending.Finish(stats);
            lock (gate) { lastRecordWritten = ending.Written; lastRecordDropped = ending.Dropped; lastRecordError = ending.Error; lastRecordPath = ending.PathName; }
            ending.Dispose();
        }
        public ReceiverStats Stats() { lock (gate) return StatsUnsafe(); }
        // UI timers can keep the last rendered state while a large display
        // reduction is reading history; they must not wait for the receiver lock.
        public bool TryStats(out ReceiverStats value)
        {
            value = null;
            if (!Monitor.TryEnter(gate)) return false;
            try { value = StatsUnsafe(); return true; } finally { Monitor.Exit(gate); }
        }
        internal bool TryPlotCatalog(out int[] channels, out double[] latest, out CurrentSample[][] rows)
        {
            channels = null; latest = null; rows = null;
            if (!Monitor.TryEnter(gate)) return false;
            try {
                channels = (int[])parser.StreamChannels.Clone(); latest = new double[3]; rows = new CurrentSample[3][];
                for (int i = 0; i < 3; i++) {
                    var cache = FrameHistory((FrameKind)i);
                    latest[i] = cache == null ? 0 : cache.Latest;
                    rows[i] = cache == null ? new CurrentSample[0] : cache.Recent(1);
                }
                return true;
            } finally { Monitor.Exit(gate); }
        }
        ReceiverStats StatsUnsafe()
        {
            return new ReceiverStats { State = state, Source = source, Error = error, Running = running, Rate = rate, Baud = selectedBaud,
                AutomaticLogging = automaticLogging,
                TimeAxis = timerSettings.Enabled ? "TIMER CH" + timerSettings.Channel + " · " + (timerSettings.CountDown ? "固定下数段" : "固定上数段") : "名义采样序号",
                TimerCorrected = sequence.TimerCorrected, TimerFallback = sequence.TimerFallback,
                LogicInput = logicSettings != null, LogicSampleRate = logicSettings == null ? 0 : logicSettings.SampleRate, LogicChannel = logicSettings == null ? 0 : logicSettings.Channel,
                LogicDecodeBaud = logicSettings == null ? 0 : logicSettings.DecodeBaud, LogicBaudDetails = logicSettings == null ? null : logicSettings.BaudMetadata,
                LogicSamples = logicSamples, LogicPackedBytes = logicPackedBytes, UartFramingErrors = uartFramingErrors, UartFalseStarts = uartFalseStarts, LogicTransport = logicTransport, LogicLevel = logicLevel,
                DurationSeconds = running ? watch.Elapsed.TotalSeconds - started : duration,
                Bytes = parser.Bytes, Blocks = parser.Blocks, Samples = parser.Samples, ValidBytes = parser.ValidBytes, ProtocolVersion = parser.LastVersion, ProtocolKind = parser.LastKind,
                FastChannels = parser.StreamChannels[0], MediumChannels = parser.StreamChannels[1], SlowChannels = parser.StreamChannels[2], FastBlocks = parser.StreamBlocks[0], MediumBlocks = parser.StreamBlocks[1], SlowBlocks = parser.StreamBlocks[2],
                FastSamples = parser.StreamSamples[0], MediumSamples = parser.StreamSamples[1], SlowSamples = parser.StreamSamples[2],
                FastMissing = sequence.Missing(FrameKind.Fast), MediumMissing = sequence.Missing(FrameKind.Medium), SlowMissing = sequence.Missing(FrameKind.Slow),
                ProtocolByteRate = parser.ExpectedBytesPerSecond(rate), InvalidPayloads = parser.InvalidPayloads, CrcErrors = parser.CrcErrors, Headers = parser.InvalidHeaders, UnknownVersions = parser.UnknownVersions,
                Discarded = parser.NoiseBytes, Nonfinite = parser.NonfiniteSamples, Missing = sequence.MissingSamples, Discontinuities = sequence.Discontinuities,
                Segment = sequence.Segment, Cached = history.Count, Evicted = history.Evicted + (mediumHistory == null ? 0 : mediumHistory.Evicted) + (slowHistory == null ? 0 : slowHistory.Evicted), LastValidAge = watch.Elapsed.TotalSeconds - lastValid,
                Buffered = parser.BufferedBytes, Recording = recorder != null, RecordingPath = recorder != null ? recorder.PathName : lastRecordPath,
                SerialErrors = serialErrors, SerialOverruns = serialOverruns, SerialFrameErrors = serialFrameErrors, SerialParityErrors = serialParityErrors,
                ProtocolFailure = parser.LastFailure, HeaderHex = parser.LastHeaderHex, DiagnosticPath = diagnosticPath, DiagnosticError = diagnostics != null ? diagnostics.Error : diagnosticError,
                RecordWritten = recorder != null ? recorder.Written : lastRecordWritten, RecordDropped = recorder != null ? recorder.Dropped : lastRecordDropped,
                RecordingError = recorder != null ? recorder.Error : lastRecordError };
        }
        public void Dispose() { Stop(); }
    }
}
