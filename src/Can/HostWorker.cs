using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace MotorHost
{
    public sealed class HostEvent
    {
        public string Kind, Text;
        public SessionState State;
        public Feedback Feedback;
        public SettingResult Setting;
        public CanFrame Frame;
        public MotionCommand Motion, MotionReference;
        public TemperatureReading Temperature;
        public bool IsTx;
        public DateTime Timestamp;
        public int Id;
        public double FeedbackAge, Remaining;
        public double ReceivedSeconds;
        public double HostSeconds;
        public double Frequency;
        public int TargetFrequency;
        public long Tx, Rx;
    }

    public sealed class HostWorker : IDisposable
    {
        internal Action<double,Feedback> JointFeedback;
        readonly ConcurrentQueue<Action<double>> commands = new ConcurrentQueue<Action<double>>();
        public readonly ConcurrentQueue<HostEvent> Events = new ConcurrentQueue<HostEvent>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Thread thread;
        readonly MotorSession session = new MotorSession();
        readonly Stopwatch clock = Stopwatch.StartNew();
        int urgentStop, urgentDisconnect, selectedId = 1, quit;
        readonly string logDirectory;
        StreamWriter log;
        volatile bool automaticLogging;
        bool appliedLogging, simulationSession;
        MotorProfile profile = MotorProfile.CiH408;
        public string LogPath { get; private set; }

        public HostWorker(string directory, bool enableAutomaticLogging = true)
        {
            logDirectory = directory;
            automaticLogging = appliedLogging = enableAutomaticLogging;
            session.Trace += delegate(string text) { Publish("trace", text); };
            session.FrameTraced += delegate(bool isTx, CanFrame frame)
            { Events.Enqueue(new HostEvent { Kind = "frame", Frame = frame, IsTx = isTx, Timestamp = DateTime.Now }); };
            session.MotionSent += delegate(MotionCommand command)
            { Events.Enqueue(new HostEvent { Kind = "sent", Motion = command, MotionReference = session.Active, HostSeconds = HostTime.Now }); };
            session.Notice += delegate(string text) { Publish("notice", text); };
            session.StateChanged += delegate(SessionState state, string text)
            { Events.Enqueue(new HostEvent { Kind = "state", State = state, Text = text, HostSeconds = HostTime.Now }); };
            session.FeedbackReceived += delegate(Feedback value)
            { double t=HostTime.Now; Events.Enqueue(new HostEvent { Kind = "feedback", Feedback = value, ReceivedSeconds = clock.Elapsed.TotalSeconds, HostSeconds = t });
              if(JointFeedback!=null) JointFeedback(t,value); };
            session.TemperatureReceived += delegate(TemperatureReading value)
            { Events.Enqueue(new HostEvent { Kind = "temperature", Temperature = value, Timestamp = DateTime.Now }); };
            session.IdReceived += delegate(int id)
            { Events.Enqueue(new HostEvent { Kind = "id", Id = id }); };
            session.SettingReceived += delegate(SettingResult result)
            {
                if (result.Success && result.NewId != 0) selectedId = result.NewId;
                Events.Enqueue(new HostEvent { Kind = "setting", Setting = result });
            };
            session.FirmwareProgress += delegate(string text) { Publish("firmware", text); };
            session.TestFrameReceived += delegate(CanFrame frame)
            { Events.Enqueue(new HostEvent { Kind = "test", Frame = frame }); };
            thread = new Thread(Run); thread.IsBackground = true; thread.Name = "Motor CAN worker"; thread.Start();
        }
        void Publish(string kind, string text)
        {
            DateTime now = DateTime.Now;
            if (kind != "trace") Events.Enqueue(new HostEvent { Kind = kind, Text = text, Timestamp = now });
            if (log == null) return;
            try { log.WriteLine(now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + text); }
            catch (IOException ex) { LogFailed(ex); }
        }
        void LogFailed(IOException error)
        {
            CloseLog();
            Publish("notice", "CAN 日志写入失败，已停止记录。" + error.Message);
        }
        void Post(Action<double> action) { if (Volatile.Read(ref quit) == 0) { commands.Enqueue(action); wake.Set(); } }
        public bool AutomaticLogging { get { return automaticLogging; } }
        public void SetAutomaticLogging(bool enabled) { automaticLogging = enabled; if (Volatile.Read(ref quit) == 0) wake.Set(); }
        void CloseLog()
        {
            var ending = log; log = null; LogPath = null;
            try { if (ending != null) ending.Dispose(); } catch (Exception ex) { Publish("notice", "日志收尾失败：" + ex.Message); }
        }
        void OpenLog()
        {
            try {
                Directory.CreateDirectory(logDirectory);
                string path = Path.Combine(logDirectory, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + (simulationSession ? "_simulation.log" : "_serial.log"));
                log = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new System.Text.UTF8Encoding(true)); LogPath = path;
            } catch (Exception ex) { Publish("notice", "日志文件不可写：" + ex.Message); }
        }
        void UpdateLogging()
        {
            bool enabled = automaticLogging;
            if (!enabled || session.State == SessionState.Disconnected) { if (log != null) CloseLog(); }
            if (enabled != appliedLogging) {
                appliedLogging = enabled;
                if (enabled && session.State != SessionState.Disconnected) { OpenLog(); if (log != null) Publish("notice", "CAN 自动日志已开启。"); }
                else if (!enabled) Publish("notice", "CAN 自动日志已关闭；界面日志继续显示。");
            }
        }
        public void Connect(bool simulation, string port, int id)
        { Connect(simulation, port, id, CanConnectionSettings.Default); }
        public void Connect(bool simulation, string port, int id, CanConnectionSettings settings)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            selectedId = id;
            Post(delegate(double now)
            {
                if (session.State != SessionState.Disconnected) return;
                profile = settings.Profile;
                simulationSession = simulation; CloseLog(); appliedLogging = automaticLogging;
                if (appliedLogging) OpenLog();
                Publish("notice", (simulation ? "模拟演示：不会打开串口。" : settings.IsChuangXin ? "连接 " : "连接 " + port + "；") + settings.Summary);
                session.Connect(simulation ? (ICanTransport)new SimulatedTransport(settings.Profile) :
                    settings.IsChuangXin ? (ICanTransport)new ChuangXinTransport(settings) : new SerialTransport(port, settings.SerialBaudRate), id, now, settings);
            });
        }
        public void Start(MotionCommand command) { selectedId = command.JointId; Post(delegate(double now) { session.Start(command, now); }); }
        public void Apply(MotionCommand command) { Post(delegate(double now) { session.Apply(command); }); }
        public void QueryId() { ExecuteSetting(new SettingCommand(SettingKind.QueryId, selectedId, 1, profile)); }
        public void ExecuteSetting(SettingCommand command)
        { selectedId = command.JointId; Post(delegate(double now) { session.ExecuteSetting(command, now); }); }
        internal void UpgradeFirmware(int id, FirmwareImage image, byte[] version)
        {
            selectedId = id;
            Post(delegate(double now) { session.UpgradeFirmware(id, image, version, now); });
        }
        public void Stop(int id) { selectedId = id; Interlocked.Exchange(ref urgentStop, 1); wake.Set(); }
        public void Disconnect(int id) { selectedId = id; Interlocked.Exchange(ref urgentDisconnect, 1); wake.Set(); }

        void Run()
        {
            double nextStats = 0, nextFlush = 0, quitAt = -1;
            double rateAt = 0, rate = 0;
            long rateCount = 0;
            try
            {
                while (true)
                {
                    double now = clock.Elapsed.TotalMilliseconds;
                    bool disconnect = Interlocked.Exchange(ref urgentDisconnect, 0) != 0;
                    bool stop = Interlocked.Exchange(ref urgentStop, 0) != 0;
                    if (Volatile.Read(ref quit) != 0 && quitAt < 0) { quitAt = now; disconnect = true; }
                    if (disconnect || stop)
                    {
                        Action<double> ignored;
                        while (commands.TryDequeue(out ignored)) { }
                        try { session.Stop(selectedId, disconnect ? "断开连接" : "用户停止", now, disconnect); }
                        catch (Exception ex) { Publish("notice", "停止发送失败：" + ex.Message); session.Dispose(); }
                    }
                    UpdateLogging();
                    Action<double> command;
                    while (commands.TryDequeue(out command))
                    {
                        if (Volatile.Read(ref urgentStop) != 0 || Volatile.Read(ref urgentDisconnect) != 0) break;
                        try { command(now); }
                        catch (Exception ex)
                        {
                            Publish("notice", "操作未执行：" + ex.Message);
                            Events.Enqueue(new HostEvent { Kind = "state", State = session.State, Text = "操作未执行：" + ex.Message });
                        }
                    }
                    session.Tick(now);
                    if (now >= nextStats)
                    {
                        if (session.State != SessionState.Running) { rateAt = now; rateCount = session.MotionTxCount; rate = 0; }
                        else if (now - rateAt >= 1000) { rate = (session.MotionTxCount - rateCount) * 1000.0 / (now - rateAt); rateAt = now; rateCount = session.MotionTxCount; }
                        Events.Enqueue(new HostEvent { Kind = "stats", Tx = session.TxCount, Rx = session.RxCount,
                            FeedbackAge = now - session.LastFeedbackAt, Remaining = session.RemainingSeconds(now), Frequency = rate,
                            TargetFrequency = session.Active == null ? 0 : session.Active.FrequencyHz });
                        nextStats = now + 100;
                    }
                    if (now >= nextFlush) {
                        nextFlush = now + 1000;
                        try { if (log != null) log.Flush(); }
                        catch (IOException ex) { LogFailed(ex); }
                    }
                    if (quitAt >= 0 && (session.State == SessionState.Disconnected || now - quitAt > 900)) break;
                    wake.WaitOne(2);
                }
            }
            catch (Exception ex) { Publish("notice", "工作线程异常：" + ex.Message); }
            finally
            {
                session.Dispose();
                CloseLog();
            }
        }
        public void Dispose()
        {
            Interlocked.Exchange(ref quit, 1); wake.Set();
            if (thread.Join(1400)) wake.Dispose();
        }
    }
}
