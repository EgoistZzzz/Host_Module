using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using MotorHost;
using MotorHost.Usart;

public static class LoggingTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Wait(Func<bool> predicate)
    { var watch = Stopwatch.StartNew(); while (!predicate()) { if (watch.ElapsedMilliseconds > 4000) throw new Exception("Logging test timed out"); Thread.Sleep(10); } }
    static string Temporary() { string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "results", "logging-fixture-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
    static bool State(HostWorker worker, ref SessionState current, SessionState target)
    { HostEvent item; while (worker.Events.TryDequeue(out item)) if (item.Kind == "state") current = item.State; return current == target; }
    public static void RunCan(Action<string, Action> test)
    {
        test("logging preferences persist independent CAN/USART switches atomically", delegate {
            string dir = Temporary(); try {
                string path = Path.Combine(dir, "config", "logging.ini"); var settings = new LoggingPreferences(path);
                Check(settings.Can && settings.Usart && !File.Exists(path), "defaults wrote a file");
                settings.Save(false, true); var loaded = new LoggingPreferences(path); Check(!loaded.Can && loaded.Usart, "CAN off not remembered");
                loaded.Save(true, false); loaded = new LoggingPreferences(path); Check(loaded.Can && !loaded.Usart, "USART off not remembered");
                Check(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "temporary settings left behind");
                new LoggingPreferences(null).Save(false, false); Check(new LoggingPreferences(path).Can, "isolated smoke overwrote user settings");
            } finally { Directory.Delete(dir, true); }
        });
        test("CAN automatic logging off creates no log directory while simulation and control work", delegate {
            string dir = Temporary(); try {
                string logs = Path.Combine(dir, "logs"); using (var worker = new HostWorker(logs, false)) {
                    SessionState state = SessionState.Disconnected; worker.Connect(true, "", 1); Wait(delegate { return State(worker, ref state, SessionState.Idle); });
                    worker.Start(new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 0)); Wait(delegate { return State(worker, ref state, SessionState.Running); });
                    Thread.Sleep(100); Check(!Directory.Exists(logs) && worker.LogPath == null, "disabled logging wrote disk");
                    worker.Stop(1); Wait(delegate { return State(worker, ref state, SessionState.Idle); });
                }
            } finally { Directory.Delete(dir, true); }
        });
        test("CAN log creation error is visible and does not report success", delegate {
            string dir = Temporary();
            try {
                string file = Path.Combine(dir, "occupied");
                File.WriteAllText(file, "fixture");
                using (var worker = new HostWorker(file, false)) {
                    SessionState state = SessionState.Disconnected;
                    worker.Connect(true, "", 1);
                    Wait(delegate { return State(worker, ref state, SessionState.Idle); });
                    worker.SetAutomaticLogging(true);
                    bool failed = false;
                    Wait(delegate {
                        HostEvent item;
                        while (worker.Events.TryDequeue(out item)) {
                            if (item.Kind != "notice") continue;
                            Check(!item.Text.Contains("自动日志已开启"), "false logging success");
                            if (item.Text.Contains("日志文件不可写")) failed = true;
                            if (item.Text.Contains("自动日志已关闭")) return failed;
                        }
                        if (failed) worker.SetAutomaticLogging(false);
                        return false;
                    });
                    Check(worker.LogPath == null, "unwritable log published");
                }
            } finally { Directory.Delete(dir, true); }
        });
        test("CAN logging can close and reopen during motion without restarting control", delegate {
            string dir = Temporary(); try {
                using (var worker = new HostWorker(dir)) {
                    SessionState state = SessionState.Disconnected; worker.Connect(true, "", 1); Wait(delegate { return State(worker, ref state, SessionState.Idle) && worker.LogPath != null; });
                    worker.Start(new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 0)); Wait(delegate { return State(worker, ref state, SessionState.Running); });
                    string first = worker.LogPath; worker.SetAutomaticLogging(false); Wait(delegate { return worker.LogPath == null; }); Thread.Sleep(20);
                    long length = new FileInfo(first).Length; Thread.Sleep(120); Check(length > 0 && new FileInfo(first).Length == length, "closed CAN log still grows");
                    Check(State(worker, ref state, SessionState.Running), "logging off stopped motion");
                    worker.SetAutomaticLogging(true); Wait(delegate { return worker.LogPath != null; }); Check(worker.LogPath != first && State(worker, ref state, SessionState.Running), "logging on restarted motion or overwrote log");
                    worker.Stop(1); Wait(delegate { return State(worker, ref state, SessionState.Idle); });
                }
            } finally { Directory.Delete(dir, true); }
        });
    }
    public static void RunUsart(Action<string, Action> test)
    {
        test("USART logging off before DSL connection skips all automatic diagnostics", delegate {
            using (var receiver = new Receiver()) {
                receiver.SetAutomaticLogging(false);
                receiver.StartDslogic(new DslogicSettings { CaptureFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "dslogic-justfloat-10m-d0.dsl"), Channel = 0, Baud = 10000000 }, 20000);
                Wait(delegate { return !receiver.Stats().Running; }); receiver.Stop(); var stats = receiver.Stats();
                Check(stats.Samples > 0 && stats.DiagnosticPath == null && stats.DiagnosticError == null && !stats.AutomaticLogging, "disabled automatic diagnostics wrote files or broke decoding");
            }
        });
        test("USART automatic log toggle preserves acquisition and independent manual recording", delegate {
            string dir = Temporary(); try {
                using (var receiver = new Receiver()) {
                    receiver.SetAutomaticLogging(false); receiver.Start("", 12000000, 20000, true, null); Wait(delegate { return receiver.Stats().Samples > 32; });
                    receiver.StartRecording(Path.Combine(dir, "manual.bin"));
                    // Synthetic source enables only the diagnostics lifecycle under test; no hardware port is opened.
                    typeof(Receiver).GetField("diagnosticsEligible", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(receiver, true);
                    receiver.SetAutomaticLogging(true); string firstLog = receiver.Stats().DiagnosticPath; Check(File.Exists(firstLog), "logging on did not open file");
                    Thread.Sleep(50); receiver.SetAutomaticLogging(false); string raw = Path.ChangeExtension(firstLog, ".rx.bin"); long length = new FileInfo(raw).Length;
                    long samples = receiver.Stats().Samples; Thread.Sleep(80);
                    Check(receiver.Stats().Samples > samples && receiver.Stats().Recording && new FileInfo(raw).Length == length, "auto off affected reception/manual recording or kept writing");
                    receiver.SetAutomaticLogging(true); Check(receiver.Stats().DiagnosticPath != firstLog, "logging reused previous file");
                    receiver.Stop(); Check(new FileInfo(Path.Combine(dir, "manual.bin")).Length > 0 && receiver.Stats().RecordDropped == 0, "manual recording damaged");
                }
            } finally { Directory.Delete(dir, true); }
        });
    }
}
