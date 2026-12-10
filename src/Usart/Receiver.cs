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
        public string ProtocolFailure, DiagnosticPath, DiagnosticError;
        public long Bytes, Blocks, Discarded, Nonfinite, Missing, Discontinuities, RecordWritten, RecordDropped, Evicted, SerialErrors, SerialOverruns;
        public long SerialFrameErrors, SerialParityErrors;
        public int Segment, Cached, Buffered, CacheSeconds;
        public int Baud;
        public int FastChannels, MediumChannels, SlowChannels;
        public long FastBlocks, MediumBlocks, SlowBlocks, FastSamples, MediumSamples, SlowSamples;
        public long FastMissing, MediumMissing, SlowMissing;
        public double ProtocolByteRate;
        public long Samples, ValidBytes, InvalidPayloads;
        public double Rate, LastValidAge, DurationSeconds, RecordingSeconds;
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
                if (InvalidPayloads > 0 || SerialErrors > 0 || SerialOverruns > 0) return "检测到帧长异常或串口错误";
                if (DecodeLineUsagePercent > 100) return "所填名义组率超过当前串口容量，请按固件实际发送频率填写";
                if (Nonfinite > 0) return "收到 JustFloat 数据，含非有限数值";
                if (LastValidAge > 1) return "此前已收到 JustFloat 数据，当前无新帧";
                return "正在接收 JustFloat";
            }
        }
        public string VerificationReport()
        {
            var c = CultureInfo.InvariantCulture;
            return "USART 接收验证报告\r\n报告时间=" + DateTime.Now.ToString("o", c) + "\r\n数据源=" + Source + "\r\n状态=" + State +
                "\r\n验证结论=" + ValidationStatus + "\r\n检查范围=帧尾、帧长、有限浮点；JustFloat 不提供 CRC 或发送序号\r\n" + Summary() +
                "\r\n最后有效帧距今秒=" + (double.IsInfinity(LastValidAge) ? "尚无有效帧" : LastValidAge.ToString("F3", c)) +
                "\r\n最后协议诊断=" + ProtocolFailure + "\r\n诊断日志=" + DiagnosticPath +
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
                if (Blocks > 0) return "JustFloat 已接收 " + Samples + " 组 / " + FastChannels + " 通道。" +
                    (InvalidPayloads > 0 ? "检测到 " + InvalidPayloads + " 个无效或不完整帧。" : "") +
                    (LastValidAge > 1 ? "最近无新帧。" : "");
                if (SerialFrameErrors > 0 || SerialParityErrors > 0)
                    return "串口帧错误 " + SerialFrameErrors + "、奇偶校验错误 " + SerialParityErrors + "，请核对两端实际波特率及 8N1。";
                return Bytes >= 4096 ? "持续收到字节但无有效 JustFloat 帧，请核对波特率和固件调试输出。" :
                    "已收到字节，等待 JustFloat 帧尾 00 00 80 7F。";
            }
        }
        public string Summary()
        {
            var c = CultureInfo.InvariantCulture;
            return "automatic_usart_log_enabled=" + AutomaticLogging + "\r\ntime_axis=" + TimeAxis + "\r\ntimer_corrected_samples=" + TimerCorrected + "\r\ntimer_fallback_samples=" + TimerFallback +
                "\r\nprotocol=JustFloat\r\npayload_checksum=none\r\nwire_sequence=none\r\nselected_baud=" + Baud +
                "\r\nnominal_sample_rate=" + Rate.ToString("R", c) + "\r\nchannels=" + FastChannels +
                "\r\nreceive_duration_s=" + DurationSeconds.ToString("F3", c) + "\r\nexpected_bytes_per_second=" + ExpectedBytesPerSecond.ToString("F1", c) +
                "\r\nnominal_line_usage_percent=" + LineUsagePercent.ToString("F2", c) + "\r\naverage_bytes_per_second=" + AverageBytesPerSecond.ToString("F1", c) +
                "\r\naverage_samples_per_second=" + AverageSamplesPerSecond.ToString("F1", c) +
                "\r\nreceived_bytes=" + Bytes + "\r\nvalid_frames=" + Blocks + "\r\nvalid_samples=" + Samples +
                "\r\ninvalid_frames=" + InvalidPayloads + "\r\ndiscarded_bytes=" + Discarded +
                "\r\nnonfinite_samples=" + Nonfinite + "\r\nparser_tail_bytes=" + Buffered +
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
        CurrentHistory history = new CurrentHistory();
        // 当前固件不发中低频帧；等第一帧到达后再分配对应缓存。
        CurrentHistory mediumHistory, slowHistory;
        StreamParser parser = new StreamParser();
        StreamSequenceTracker sequence = new StreamSequenceTracker(WireProtocol.DefaultSampleRate);
        TimerTimeSettings timerSettings = new TimerTimeSettings();
        internal TimerTimeSettings ActiveTimerSettings { get { lock (gate) return timerSettings.Copy(); } }
        readonly Stopwatch watch = Stopwatch.StartNew();
        double lastValid = double.NegativeInfinity, rate = WireProtocol.DefaultSampleRate;
        double started, duration, recordingStarted, recordingDuration;
        int selectedBaud = WireProtocol.DefaultBaudRate;
        Thread thread;
        volatile bool stop;
        bool running, replaying;
        string state = "未连接", source = "", error;
        IUsartRecorder recorder;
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
        public void Start(string port, int baud, double nominalRate, bool demo, string replayPath, TimerTimeSettings timer = null,
            int cacheSeconds = CurrentHistory.DefaultRetentionSeconds)
        { StartCore(port, baud, nominalRate, demo, replayPath, null, timer ?? (replayPath == null ? null : TimerTimeSettings.ReadRecording(replayPath)), cacheSeconds); }
        public void StartDslogic(DslogicSettings settings, double nominalRate, TimerTimeSettings timer = null,
            int cacheSeconds = CurrentHistory.DefaultRetentionSeconds)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            var copy = settings.Copy();
            if (copy.CaptureFile != null) copy.SampleRate = DslogicInput.DslSampleRate(copy.CaptureFile);
            copy.Validate();
            StartCore("", copy.Baud, nominalRate, false, null, copy, timer, cacheSeconds);
        }
        internal void StartCapturePreview(string path, double nominalRate, int cacheSeconds = CurrentHistory.DefaultRetentionSeconds)
        {
            StartCore("", WireProtocol.DefaultBaudRate, nominalRate, false, path, null,
                TimerTimeSettings.ReadRecording(path), cacheSeconds, true);
        }

        void StartCore(string port, int baud, double nominalRate, bool demo, string replayPath, DslogicSettings logic,
            TimerTimeSettings timer, int cacheSeconds, bool fastReplay = false)
        {
            if (replayPath != null) WireProtocol.CheckRecordingProtocol(replayPath);
            if (replayPath == null && (logic == null || logic.CaptureFile == null)) WireProtocol.ValidateLink(baud, nominalRate);
            lock (gate)
            {
                if (running || thread != null && thread.IsAlive) throw new InvalidOperationException("接收线程尚未结束。");
                if (recorder != null) throw new InvalidOperationException("请先结束当前记录。");
                var configuredTime = (timer ?? new TimerTimeSettings()).Copy();
                var configuredSequence = new StreamSequenceTracker(nominalRate, configuredTime);
                var configuredHistory = CurrentHistory.ForDuration(cacheSeconds);
                timerSettings = configuredTime; sequence = configuredSequence; rate = nominalRate; parser = new StreamParser();
                history = configuredHistory; mediumHistory = slowHistory = null;
                selectedBaud = baud; started = watch.Elapsed.TotalSeconds; duration = 0;
                lastValid = double.NegativeInfinity; error = null; stop = false; running = true; state = "正在连接…";
                serialErrors = serialOverruns = serialFrameErrors = serialParityErrors = 0;
                preview = new RawBytePreview(); diagnosticPath = diagnosticError = null;
                logicSettings = logic; logicSamples = logicPackedBytes = uartFramingErrors = uartFalseStarts = 0; logicTransport = null; logicLevel = "尚无样本";
                diagnosticsEligible = logic != null || !demo && replayPath == null;
                replaying = replayPath != null || logic != null && logic.CaptureFile != null;
                displayTime = new MotorHost.ScopeTimeAnchor(replaying);
                source = logic != null ? logic.Description : replayPath != null ? "BIN 回放：" + replayPath : demo ? "JustFloat 模拟流" : port + " · " + baud + " / 8N1";
                thread = new Thread(delegate() { Run(port, baud, demo, replayPath, logic, fastReplay); }) { IsBackground = true, Name = "USART receiver" }; thread.Start();
            }
        }
        void Feed(byte[] data, int n)
        {
            lock (gate)
            {
                var raw = recorder as RawRecorder;
                if (raw != null) raw.Add(data, n);
                preview.Add(data, n); if (diagnostics != null) diagnostics.Capture(data, n);
                parser.Feed(data, 0, n, AcceptBlock);
                if (diagnostics != null) diagnostics.Observe(StatsUnsafe(), watch.Elapsed.TotalSeconds, parser.Blocks == 0 ? preview.Text() : "");
            }
        }
        void AcceptBlock(CurrentBlock b)
        {
            if (b.Kind == FrameKind.Medium && mediumHistory == null) mediumHistory = new CurrentHistory(600000, history.Retention);
            if (b.Kind == FrameKind.Slow && slowHistory == null) slowHistory = new CurrentHistory(6000, history.Retention);
            CurrentHistory destination = b.Kind == FrameKind.Fast ? history : b.Kind == FrameKind.Medium ? mediumHistory : slowHistory;
            var values = sequence.Decode(b);
            destination.Add(values); lastValid = watch.Elapsed.TotalSeconds;
            var csv = recorder as CsvRecorder;
            if (csv != null) csv.Add(values);
            if (b.Kind == FrameKind.Fast && !displayTime.Anchored && values.Length > 0)
                displayTime = new MotorHost.ScopeTimeAnchor(replaying, MotorHost.HostTime.Now, values[values.Length - 1].Seconds);
        }
        void FlushPending(bool final = false) { lock (gate) parser.Flush(AcceptBlock, final); }
        void Run(string port, int baud, bool demo, string replay, DslogicSettings logic, bool fastReplay)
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
                        if (!stop && parser.Blocks == 0) throw new InvalidDataException("DSL 中没有完整 JustFloat 帧，请核对 UART 波特率和调试通道。");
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
                    if (Path.GetExtension(replay).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                        ReadSnapshotPreview(replay);
                    else
                    {
                        using (var f = File.OpenRead(replay))
                        {
                            SetState("BIN 回放中");
                            var bytes = new byte[fastReplay ? 65536 : 4000];
                            int count;
                            while (!stop && (count = f.Read(bytes, 0, bytes.Length)) > 0)
                            {
                                Feed(bytes, count);
                                if (!fastReplay) Thread.Sleep(64);
                            }
                        }
                        if (!stop && parser.Blocks == 0) throw new InvalidDataException("未从录波中读到完整 JustFloat 帧，请核对文件协议或 UART 设置。");
                    }
                    SetState(stop ? "已停止回放" : "回放完成");
                }
                else if (demo)
                {
                    SetState("模拟接收中"); uint index = 0; var clock = Stopwatch.StartNew();
                    while (!stop)
                    {
                        // 批量写入模拟数据；每组分别带 JustFloat 帧尾。
                        int burst = 0;
                        while (!stop && index / rate <= clock.Elapsed.TotalSeconds && burst++ < 32)
                        {
                            uint first = index;
                            var frame = WireProtocol.EncodeFrames(32, 9, delegate(int i, int c) {
                                double t = (first + i) / rate;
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
                IUsartRecorder ending; string stats;
                lock (gate) { duration = watch.Elapsed.TotalSeconds - started; running = false; ending = DetachRecording(); stats = StatsUnsafe().Summary(); }
                if (ending != null) FinishRecord(ending, stats);
                FinishDiagnostics();
            }
        }
        void ReadSnapshotPreview(string path)
        {
            SetState("正在载入 CSV 数据");
            var batch = new List<CurrentSample>(2048);
            int channels = 0;
            foreach (var sample in StagedUsartCapture.ReadSnapshot(path))
            {
                if (stop) return;
                channels = Math.Max(channels, sample.Channels);
                batch.Add(sample);
                if (batch.Count >= 2048) AppendPreviewSamples(batch, channels);
            }
            if (!stop && channels == 0) throw new InvalidDataException("缓存快照里没有可预览的数据。");
            if (batch.Count != 0) AppendPreviewSamples(batch, channels);
        }

        void AppendPreviewSamples(List<CurrentSample> batch, int channels)
        {
            lock (gate)
            {
                history.Add(batch.ToArray());
                parser.StreamChannels[0] = channels;
                parser.StreamSamples[0] += batch.Count;
                parser.Samples += batch.Count;
                lastValid = watch.Elapsed.TotalSeconds;
            }
            batch.Clear();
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
        public bool ContainsSample(FrameKind kind, CurrentSample sample, double displayOrigin = 0)
        {
            lock (gate) { var cache = FrameHistory(kind); return cache != null && cache.Contains(sample, displayOrigin); }
        }
        public double FrameLatest(FrameKind kind) { lock (gate) { var h = FrameHistory(kind); return h == null ? 0 : h.Latest; } }
        public CurrentSample[][] FrameSnapshots()
        {
            lock (gate) { var data = new CurrentSample[3][]; for (int i = 0; i < 3; i++) { var h = FrameHistory((FrameKind)i); data[i] = h == null ? new CurrentSample[0] : h.Snapshot(); } return data; }
        }
        public CurrentSample[] Recent(int count) { lock (gate) return history.Recent(count); }
        public CurrentSample[] RecentFrame(FrameKind kind, int count)
        { lock (gate) { CurrentHistory h = kind == FrameKind.Fast ? history : kind == FrameKind.Medium ? mediumHistory : slowHistory; return h == null ? new CurrentSample[0] : h.Recent(count); } }
        internal CurrentSample[] RestartDisplay(out long sampleCount)
        {
            lock (gate)
            {
                sampleCount = parser.StreamSamples[0];
                return history.Recent(1);
            }
        }
        public CurrentSample[] CacheSnapshot() { lock (gate) return history.Snapshot(); }
        public CurrentSample[] AllCacheSnapshot()
        {
            List<CurrentSample> values;
            lock (gate) {
                if (mediumHistory == null && slowHistory == null) return history.Snapshot();
                values = new List<CurrentSample>(history.Count + (mediumHistory == null ? 0 : mediumHistory.Count) + (slowHistory == null ? 0 : slowHistory.Count));
                values.AddRange(history.Snapshot()); if (mediumHistory != null) values.AddRange(mediumHistory.Snapshot()); if (slowHistory != null) values.AddRange(slowHistory.Snapshot());
            }
            // 复制后在接收锁之外排序，避免全量 CSV 导出长时间阻塞串口解析。
            values.Sort(delegate(CurrentSample a, CurrentSample b) { int n = a.Seconds.CompareTo(b.Seconds); return n != 0 ? n : a.Kind.CompareTo(b.Kind); });
            return values.ToArray();
        }
        public string RawPreview() { lock (gate) return preview.Text(); }
        public double Latest { get { lock (gate) return history.Latest; } }
        internal double FirstCachedTime { get { lock (gate) return history.Count == 0 ? 0 : history.At(0).Seconds; } }
        public void StartRecording(string path)
        {
            lock (gate)
            {
                if (!running || recorder != null) throw new InvalidOperationException("请先连接数据源，并结束已有记录。");
                string context = "source=" + source + "\r\nnominal_sample_rate=" + rate.ToString("R", CultureInfo.InvariantCulture) +
                    "\r\n" + timerSettings.Summary() + "\r\nprotocol=" + WireProtocol.Description +
                    "\r\nwire_sequence=none\r\nstatistics_scope=whole_connection\r\nstart_received_bytes=" + parser.Bytes +
                    (logicSettings == null ? "" : "\r\n" + logicSettings.BaudMetadata);
                if (Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                    recorder = new CsvRecorder(path, context + "\r\nrecord=decoded_usart_samples", timerSettings.Enabled);
                else
                    recorder = new RawRecorder(path, context + "\r\nrecord=raw_received_bytes_including_noise\r\nrecord_layer=" +
                        (logicSettings == null ? "serial_bytes" : "uart_decoded_bytes_not_logic_samples"));
                recordingStarted = watch.Elapsed.TotalSeconds; recordingDuration = 0;
                lastRecordPath = path; lastRecordError = null; lastRecordDropped = lastRecordWritten = 0;
            }
        }
        public void StopRecording()
        { IUsartRecorder ending; string stats; lock (gate) { ending = DetachRecording(); stats = StatsUnsafe().Summary(); } if (ending != null) FinishRecord(ending, stats); }
        IUsartRecorder DetachRecording()
        {
            IUsartRecorder ending = recorder;
            if (ending != null) recordingDuration = watch.Elapsed.TotalSeconds - recordingStarted;
            recorder = null;
            return ending;
        }

        void FinishRecord(IUsartRecorder ending, string stats)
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
            double now = watch.Elapsed.TotalSeconds;
            return new ReceiverStats { State = state, Source = source, Error = error, Running = running, Rate = rate, Baud = selectedBaud,
                AutomaticLogging = automaticLogging,
                TimeAxis = timerSettings.Enabled ? "TIMER CH" + timerSettings.Channel + " · " + (timerSettings.CountDown ? "固定下数段" : "固定上数段") : "名义采样序号",
                TimerCorrected = sequence.TimerCorrected, TimerFallback = sequence.TimerFallback,
                LogicInput = logicSettings != null, LogicSampleRate = logicSettings == null ? 0 : logicSettings.SampleRate, LogicChannel = logicSettings == null ? 0 : logicSettings.Channel,
                LogicDecodeBaud = logicSettings == null ? 0 : logicSettings.DecodeBaud, LogicBaudDetails = logicSettings == null ? null : logicSettings.BaudMetadata,
                LogicSamples = logicSamples, LogicPackedBytes = logicPackedBytes, UartFramingErrors = uartFramingErrors, UartFalseStarts = uartFalseStarts, LogicTransport = logicTransport, LogicLevel = logicLevel,
                DurationSeconds = running ? now - started : duration,
                RecordingSeconds = recorder != null ? now - recordingStarted : recordingDuration,
                Bytes = parser.Bytes, Blocks = parser.Blocks, Samples = parser.Samples, ValidBytes = parser.ValidBytes,
                FastChannels = parser.StreamChannels[0], MediumChannels = parser.StreamChannels[1], SlowChannels = parser.StreamChannels[2], FastBlocks = parser.StreamBlocks[0], MediumBlocks = parser.StreamBlocks[1], SlowBlocks = parser.StreamBlocks[2],
                FastSamples = parser.StreamSamples[0], MediumSamples = parser.StreamSamples[1], SlowSamples = parser.StreamSamples[2],
                FastMissing = sequence.Missing(FrameKind.Fast), MediumMissing = sequence.Missing(FrameKind.Medium), SlowMissing = sequence.Missing(FrameKind.Slow),
                ProtocolByteRate = parser.ExpectedBytesPerSecond(rate), InvalidPayloads = parser.InvalidPayloads,
                Discarded = parser.NoiseBytes, Nonfinite = parser.NonfiniteSamples, Missing = sequence.MissingSamples, Discontinuities = sequence.Discontinuities,
                Segment = sequence.Segment, Cached = history.Count, CacheSeconds = history.Retention, Evicted = history.Evicted + (mediumHistory == null ? 0 : mediumHistory.Evicted) + (slowHistory == null ? 0 : slowHistory.Evicted), LastValidAge = now - lastValid,
                Buffered = parser.BufferedBytes, Recording = recorder != null, RecordingPath = recorder != null ? recorder.PathName : lastRecordPath,
                SerialErrors = serialErrors, SerialOverruns = serialOverruns, SerialFrameErrors = serialFrameErrors, SerialParityErrors = serialParityErrors,
                ProtocolFailure = parser.LastFailure, DiagnosticPath = diagnosticPath, DiagnosticError = diagnostics != null ? diagnostics.Error : diagnosticError,
                RecordWritten = recorder != null ? recorder.Written : lastRecordWritten, RecordDropped = recorder != null ? recorder.Dropped : lastRecordDropped,
                RecordingError = recorder != null ? recorder.Error : lastRecordError };
        }
        public void Dispose() { Stop(); }
    }
}
