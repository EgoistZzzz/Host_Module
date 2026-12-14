using System;
using System.Drawing;
using System.Windows.Forms;
using PhaseCurrentHost;
using MotorHost;

public static class ScopePlotTests
{
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static CurrentSample Sample(double time, uint index, float value)
    {
        return new CurrentSample { Seconds = time, Index = index, Segment = 1,
            ChannelCount = 1, RawValues = new[] { value }, RawOffset = 0 };
    }
    static bool HasColor(Bitmap bitmap, Point location, Color expected)
    {
        for (int y = Math.Max(0, location.Y - 3); y <= Math.Min(bitmap.Height - 1, location.Y + 3); y++)
            for (int x = Math.Max(0, location.X - 3); x <= Math.Min(bitmap.Width - 1, location.X + 3); x++) {
                Color actual = bitmap.GetPixel(x, y);
                if (Math.Abs(actual.R - expected.R) < 45 && Math.Abs(actual.G - expected.G) < 45 && Math.Abs(actual.B - expected.B) < 45) return true;
            }
        return false;
    }
    public static void Run(Action<string, Action> test)
    {
        test("unopened scope pages rescale pending scroll positions without accumulating rounding", delegate {
            var settings = new SessionSettings();
            settings.Set("scope.dpi", 144);
            settings.Set("scope.pages", 2);
            settings.Set("scope.p0.scrollX", 150);
            settings.Set("scope.p0.scrollY", 75);
            settings.Set("scope.selected", 1);
            using (var receiver = new Receiver())
            using (var view = new CurveView(receiver))
            {
                view.LoadLayout(settings);
                var saved = new SessionSettings();
                view.SaveLayout(saved);
                int dpi = saved.Int("scope.dpi", 0, 48, 768);
                Check(saved.Int("scope.p0.scrollX", 0, 0, 10000) == DisplayLayout.Scale(150, 144, dpi) &&
                    saved.Int("scope.p0.scrollY", 0, 0, 10000) == DisplayLayout.Scale(75, 144, dpi), "scroll lost on hidden page");
            }
        });
        test("session restores disconnected device settings and multi-page plots before channels arrive", delegate {
            string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(ScopePlotTests).Assembly.Location), "motorhost-session-" + Guid.NewGuid().ToString("N") + ".ini");
            try {
                var input = new SessionSettings();
                input.Set("can.motor", 1); input.Set("can.connection", 0); input.Set("can.port", "COM87"); input.Set("can.mode", 1);
                input.Set("can.target", "3.5"); input.Set("can.mixedKp", "10"); input.Set("can.mixedKd", "0.1");
                input.Set("can.mixedSpeed", "5"); input.Set("can.mixedFeed", "2");
                input.Set("can.speed", "3"); input.Set("can.current", "2"); input.Set("can.duration", "0");
                input.Set("canPlot.window", 60);
                input.Set("usart.source", 1); input.Set("usart.port", "COM89"); input.Set("usart.baud", 12000000); input.Set("usart.sample", 20000);
                input.Set("usart.cacheSeconds", 120);
                input.Set("usart.logicChannel", 7); input.Set("usart.invert", true); input.Set("timer.channel", 3); input.Set("timer.clock", 200000000);
                input.Set("timer.max", 4999); input.Set("timer.enabled", true); input.Set("baud.live.mode", 2); input.Set("baud.live.manual", 11800000);
                input.Set("scope.pages", 2); input.Set("scope.selected", 1); input.Set("scope.p0.name", "电流"); input.Set("scope.p1.name", "反馈");
                input.Set("scope.p0.windows", 1); input.Set("scope.p0.w0.series", 2); input.Set("scope.p0.w0.stacked", true);
                input.Set("scope.p0.w0.s0.index", 19); input.Set("scope.p0.w0.s0.lane", 0); input.Set("scope.p0.w0.s0.color", Color.Red.ToArgb());
                input.Set("scope.p0.w0.s0.autoY", false); input.Set("scope.p0.w0.s0.y0", -10); input.Set("scope.p0.w0.s0.y1", 10);
                input.Set("scope.p0.w0.s1.source", 2); input.Set("scope.p0.w0.s1.index", 1); input.Set("scope.p0.w0.s1.lane", 1);
                input.Set("scope.p0.w0.follow", false); input.Set("scope.p0.w0.x0", 2); input.Set("scope.p0.w0.x1", 3);
                input.Save(path); var loaded = SessionSettings.Load(path);
                using (var form = new MainForm(true)) {
                    form.RestoreSession(loaded); var actual = new SessionSettings(); form.CaptureSession(actual);
                    Check(actual.Text("can.port", "") == "COM87" && actual.Text("can.speed", "") == "3" &&
                        actual.Text("can.current", "") == "2", "CAN port or limits lost");
                    var read = typeof(MainForm).GetMethod("ReadCommand", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var command = (MotionCommand)read.Invoke(form, null);
                    Check(command.Mode == MotionMode.Position && command.Target == 0, "restore reused a previous position reference");
                    loaded.Set("can.mode", 3); form.RestoreSession(loaded);
                    command = (MotionCommand)read.Invoke(form, null);
                    Check(command.Mode == MotionMode.Hybrid && command.Target == 0 && command.Kp == 0 && command.Kd == 0 &&
                        command.HybridSpeed == 0 && command.FeedForward == 0 && !actual.Has("can.target"), "restore reused a previous hybrid reference");
                    Check(actual.Int("usart.logicChannel", 0, 0, 15) == 7 && actual.Bool("usart.invert", false), "USART settings lost");
                    Check(actual.Int("timer.channel", 0, 0, 63) == 3 && actual.Number("baud.live.manual", 0, 0, 50000000) == 11800000, "calibration lost");
                    Check(actual.Int("scope.pages", 0, 0, 50) == 2 && actual.Text("scope.p1.name", "") == "反馈", "pages lost");
                    Check(actual.Int("scope.p0.w0.series", 0, 0, 64) == 2 && actual.Int("scope.p0.w0.s0.index", 0, 0, 63) == 19, "unknown CH binding lost");
                    Check(actual.Int("scope.p0.w0.s0.color", 0, int.MinValue, int.MaxValue) == Color.Red.ToArgb(), "color lost");
                    Check(!actual.Bool("scope.p0.w0.s0.autoY", true) && actual.Number("scope.p0.w0.s0.y0", 0, -100, 100) == -10, "manual Y lost");
                    Check(!actual.Bool("scope.p0.w0.follow", true) && actual.Number("scope.p0.w0.x0", 0, -100, 100) == 2, "manual X lost");
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var usart = (UsartView)typeof(MainForm).GetField("usart", flags).GetValue(form);
                    Check(!usart.Receiver.Stats().Running, "restore started acquisition");
                    usart.Curves.NewSource(); var after = new SessionSettings(); form.CaptureSession(after);
                    Check(after.Int("scope.p0.w0.series", 0, 0, 64) == 2, "connecting cleared restored layout");
                    typeof(MainForm).GetField("sessionSettingsPath", flags).SetValue(form, path);
                    form.ShowInTaskbar = false; form.Opacity = 0; form.Show(); form.Close();
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (!form.IsDisposed && DateTime.UtcNow < deadline) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    Check(form.IsDisposed, "window did not finish close");
                }
                using (var reopened = new MainForm(true)) {
                    reopened.RestoreSession(SessionSettings.Load(path)); var restored = new SessionSettings(); reopened.CaptureSession(restored);
                    Check(restored.Text("can.port", "") == "COM87" && restored.Int("scope.p0.w0.series", 0, 0, 64) == 2, "close/reopen settings lost");
                    var usart = (UsartView)typeof(MainForm).GetField("usart", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(reopened);
                    Check(!usart.Receiver.Stats().Running, "reopening started acquisition");
                    Check(restored.Int("usart.cacheSeconds", 0, 0, 600) == 120, "reopening lost cache duration");
                    Check((SessionState)typeof(MainForm).GetField("state", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(reopened) == SessionState.Disconnected, "reopening connected CAN");
                    usart.StartDemo();
                    Check(usart.Receiver.Stats().Running && usart.Receiver.Stats().CacheSeconds == 120, "simulated connection did not apply restored cache duration");
                    var connected = new SessionSettings(); reopened.CaptureSession(connected);
                    Check(connected.Int("scope.p0.w0.series", 0, 0, 128) == 2, "simulated connection discarded layout");
                    usart.ShutdownAsync().Wait(5000);
                }
            } finally { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        });
        test("CAN feedback identity, validated values, gaps, bounded history and independent scope source", delegate {
            var history = new CanFeedbackHistory();
            var value = new Feedback { Profile = MotorProfile.CiH408, Mode = 3, Position = 10, Speed = 2, Iq = -.5f };
            history.Add(100, value); history.Add(100.02, value);
            Check(history.Count == 2 && history.Last.Value.Value(0) == 10 && history.Last.Value.Value(2) == -.5f, "feedback mapping");
            value.Speed = float.NaN; history.Add(100.03, value); Check(history.Count == 2, "nonfinite feedback accepted");
            value.Speed = 3; history.Add(101, value); Check(history.Last.Value.BreakBefore, "feedback gap joined");
            Check(!ScopeChannel.Feedback(1).Equals(ScopeChannel.Reference(1)) &&
                !ScopeChannel.Feedback(1).Equals(new ScopeChannel(1)), "CAN/CH/reference collision");
            using (var receiver = new Receiver()) using (var view = new CurveView(receiver)) {
                view.AttachFeedback(history); view.RefreshData();
                var window = view.BindChannel(ScopeChannel.Feedback(1), null, new Point(10, 10));
                window.DefaultSeconds = 2; window.RestoreDefault(); view.RefreshData();
                Check(view.Browser.FeedbackCount == 3 && window.Chart.Series[0].Samples.Length == 3 &&
                    window.Chart.Series[0].Samples[2].Value(1) == 3, "feedback needs USART connection or mapping changed");
                view.SetPaused(true); view.RefreshData();
                value.Speed = 4; history.Add(101.02, value); view.RefreshData();
                Check(window.Chart.Series[0].Samples.Length == 3, "feedback pause did not freeze");
                view.SetPaused(false); view.RefreshData(); Check(window.Chart.Series[0].Samples.Length == 4, "feedback resume stale");
            }
            var old = history.Last.Value;
            for (int i = 0; i < CanFeedbackHistory.Capacity + 2; i++) history.Add(102 + i * .001, value);
            Check(history.Count == CanFeedbackHistory.Capacity && !history.Contains(old), "feedback retention unbounded");
        });
        test("successful CAN reference history separates signed targets from limits and stops with a gap", delegate {
            var history = new ReferenceHistory();
            history.Add(100, new MotionCommand(1, MotionMode.Speed, -2, 1, 1.5f, 0, 50));
            var speed = history.Last.Value;
            Check(speed.Value(1) == -2 && speed.Value(4) == 1.5f && float.IsNaN(speed.Value(0)) &&
                float.IsNaN(speed.Value(2)) && float.IsNaN(speed.Value(3)), "speed reference/limit mapping");
            history.End(100.2); Check(float.IsNaN(history.Last.Value.Value(1)), "stop invented a zero target");
            history.Add(100.4, new MotionCommand(1, MotionMode.Position, 30, 3, .8f, 0, 50));
            var position = history.Last.Value;
            Check(position.BreakBefore && position.Value(0) == 30 && position.Value(3) == 3 &&
                position.Value(4) == .8f && float.IsNaN(position.Value(1)), "position mapping/segment gap");
            history.End(100.5);
            history.Add(100.6, new MotionCommand(1, MotionMode.Current, -.5f, 1, 1, 0, 50));
            Check(history.Last.Value.Value(2) == -.5f && float.IsNaN(history.Last.Value.Value(4)), "current target became a limit");
            int count = history.Count; history.Add(99, new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 0, 50));
            Check(history.Count == count, "accepted backward host time");
        });
        test("reference projections retain predecessor and stop boundaries without fabricating sample times", delegate {
            var history = new ReferenceHistory();
            var command = new MotionCommand(1, MotionMode.Speed, 2, 1, 1, 0, 50);
            history.Add(100, command); history.Add(101, command); history.End(102);
            var range = history.Range(.5, 1.5, 100);
            Check(range.Length == 3 && range[0].Seconds == 0 && range[1].Seconds == 1 &&
                range[2].Seconds == 2 && float.IsNaN(range[2].Value(1)), "lost boundary or invented .5 sample");
            Check(history.Contains(range[0]), "projected actual reference not retained");
            var frozen = history.Snapshot(100);
            history.Clear();
            Check(!history.Contains(range[0]) && ReferenceHistory.Slice(frozen, .5, 1.5).Length == 3, "clear altered frozen references");
            var anchor = new ScopeTimeAnchor(false, 100, .02);
            Check(anchor.Anchored && Math.Abs(anchor.Offset - 99.98) < 1e-10 && new ScopeTimeAnchor(true).Replay, "host/sample clock mapping");
        });
        test("reference history bounds full-rate storage and evicts old annotation identity", delegate {
            var history = new ReferenceHistory();
            var command = new MotionCommand(1, MotionMode.Speed, 2, 1, 1, 0, 200);
            history.Add(100, command); var first = history.Last.Value;
            for (int i = 1; i < 25000; i++) history.Add(100 + i * .005, command);
            Check(history.Count <= ReferenceHistory.Capacity && !history.Contains(first) &&
                history.Contains(history.Last.Value), "unbounded history or stale annotation");
            history.Add(300, command); Check(history.Range(0, 1000, 0)[0].Seconds >= 180, "retention was ignored");
        });
        test("reference steps hold actual sent values and leave stop gaps without interpolation markers", delegate {
            using (var plot = new CurrentPlot()) {
                plot.Size = new Size(900, 380);
                var series = new ScopeSeries(ScopeChannel.Reference(1), Color.Blue); plot.Series.Add(series);
                var history = new ReferenceHistory();
                history.Add(100, new MotionCommand(1, MotionMode.Speed, 1, 1, 1, 0, 50));
                history.Add(101, new MotionCommand(1, MotionMode.Speed, 3, 1, 1, 0, 50)); history.End(101.25);
                plot.SetSamples(series, history.Range(0, 1.5, 100));
                plot.View.X = new PhaseCurrentHost.PlotAxisRange(0, 1.5); plot.View.Y = new PhaseCurrentHost.PlotAxisRange(0, 4);
                Func<double, float, Point> point = delegate(double time, float value) {
                    Point location;
                    plot.TryGetSampleLocation(series, new CurrentSample { Seconds = time, ChannelCount = 5,
                        RawValues = new[] { float.NaN, value, float.NaN, float.NaN, float.NaN } }, out location);
                    return location;
                };
                using (var bitmap = new Bitmap(plot.Width, plot.Height))
                using (var graphics = Graphics.FromImage(bitmap)) {
                    plot.Render(graphics, plot.ClientRectangle);
                    Check(HasColor(bitmap, point(.5, 1), Color.Blue) && !HasColor(bitmap, point(.5, 2), Color.Blue) &&
                        !HasColor(bitmap, point(1.4, 3), Color.Blue), "reference was interpolated or continued past stop");
                }
                Check(!plot.SelectPointAt(point(.5, 1)) && plot.SelectPointAt(point(1, 3)) &&
                    plot.Annotations[0].Sample.Seconds == 1, "step line was treated as a transmitted sample");
                plot.View.X = new PhaseCurrentHost.PlotAxisRange(.2, .8);
                plot.UpdateYRanges(); Check(plot.View.Y.Minimum < 1 && plot.View.Y.Maximum > 1, "held predecessor missing from auto Y");
            }
        });
        test("reference scope works before USART connects and never overlays current CAN on historical replay", delegate {
            using (var receiver = new Receiver())
            using (var scope = new CurveView(receiver)) {
                var history = new ReferenceHistory(); scope.AttachReferences(history);
                var feedback = new CanFeedbackHistory(); scope.AttachFeedback(feedback);
                double now = HostTime.Now;
                history.Add(now, new MotionCommand(1, MotionMode.Speed, 2, 1, 1, 0, 50));
                feedback.Add(now + .001, new Feedback { Profile = MotorProfile.CiH408, Mode = 4, Position = 1, Speed = 2, Iq = 3 });
                var window = scope.BindChannel(ScopeChannel.Reference(1), null, Point.Empty);
                var feedbackWindow = scope.BindChannel(ScopeChannel.Feedback(1), null, Point.Empty);
                Check(window != null && window.Chart.Series[0].Samples.Length == 1 && scope.Browser.Count == 0,
                    "reference requires a physical USART connection");
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(Receiver).GetField("replaying", flags).SetValue(receiver, true);
                var frame = WireProtocol.EncodeFrames(32, 9, delegate(int row, int channel) { return channel + row; });
                double before = HostTime.Now;
                typeof(Receiver).GetMethod("Feed", flags).Invoke(receiver, new object[] { frame, frame.Length });
                var anchor = receiver.DisplayTime;
                Check(anchor.Replay && anchor.Anchored && anchor.HostSeconds >= before && anchor.HostSeconds <= HostTime.Now &&
                    Math.Abs(anchor.SampleSeconds) < 1e-9, "first-packet arrival anchor");
                frame = WireProtocol.EncodeFrames(32, 9, delegate(int row, int channel) { return channel + row; });
                typeof(Receiver).GetMethod("Feed", flags).Invoke(receiver, new object[] { frame, frame.Length });
                Check(object.ReferenceEquals(anchor, receiver.DisplayTime), "later packet shifted all reference timestamps");
                scope.RefreshData();
                Check(window.Chart.Series[0].Samples.Length == 0 && !window.Chart.Series[0].Available &&
                    scope.Browser.Count == 9 && history.Count == 1, "replay mixed live references or erased their history");
                Check(feedbackWindow.Chart.Series[0].Samples.Length == 0 && !feedbackWindow.Chart.Series[0].Available && feedback.Count == 1,
                    "replay mixed current CAN feedback or erased its history");
                scope.BindChannel(new ScopeChannel(0), window, Point.Empty);
                Check(window.Chart.Series[1].Samples.Length > 0 && window.Chart.Series[1].Samples[0].Value(0) == 0,
                    "reference replay isolation erased real channels");
            }
        });
        test("reference catalog drag keeps CH identities and supports name or value without duplicate drag", delegate {
            using (var browser = new ChannelBrowser()) {
                browser.Size = new Size(190, 500); browser.EnableReferences(); browser.CreateControl();
                browser.UpdateGroup(2, null); browser.PerformLayout();
                var tree = (TreeView)browser.Controls.Find("CanReferenceSignals", true)[0];
                Check(tree.Nodes.Count == 5 && browser.Count == 2 &&
                    !((ScopeChannel)tree.Nodes[1].Tag).Equals(new ScopeChannel(1)), "reference/CH identity collision");
                int drags = 0; ScopeChannel received = new ScopeChannel();
                browser.DragSignal += delegate(ScopeChannel key, Control source) { drags++; received = key; Check(source == tree, "wrong source"); };
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var node = tree.Nodes[1]; int y = node.Bounds.Top + node.Bounds.Height / 2;
                typeof(Control).GetMethod("OnMouseDown", flags).Invoke(tree, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 10, y, 0) });
                typeof(TreeView).GetMethod("OnItemDrag", flags).Invoke(tree, new object[] { new ItemDragEventArgs(MouseButtons.Left, node) });
                typeof(TreeView).GetMethod("OnItemDrag", flags).Invoke(tree, new object[] { new ItemDragEventArgs(MouseButtons.Left, node) });
                Check(drags == 1 && received.Equals(ScopeChannel.Reference(1)), "duplicate or wrong reference drag");
                typeof(Control).GetMethod("OnMouseDown", flags).Invoke(tree, new object[] { new MouseEventArgs(MouseButtons.Left, 1, tree.Width - 8, y, 0) });
                typeof(Control).GetMethod("OnMouseMove", flags).Invoke(tree, new object[] { new MouseEventArgs(MouseButtons.Left, 0, tree.Width - 40, y, 0) });
                Check(drags == 2 && received.IsReference, "value side cannot drag");
            }
        });
        test("nominal cache retention respects time, group and scalar limits", delegate {
            Check(CurrentHistory.NominalRetention(1000, 1) == 60, "sixty-second hard ceiling");
            Check(CurrentHistory.NominalRetention(40000, 1) == 30, "sample group limit");
            Check(CurrentHistory.NominalRetention(20000, 7) == 1142857 / 20000.0, "seven-channel scalar limit");
            Check(CurrentHistory.NominalRetention(20000, 64) == 6.25, "64-channel scalar limit");
            Check(CurrentHistory.NominalRetention(20000, 7, 10) == 10, "short configured duration");
            Check(CurrentHistory.NominalRetention(20000, 7, 120) == 120, "extended configured duration");
            Check(CurrentHistory.NominalRetention(20000, 7, 600) == 150, "extended group limit");
            Check(CurrentHistory.NominalRetention(20000, 64, 600) == 18.75, "extended scalar limit");
        });
        test("selectable duration retains older samples and a chunked history wraps in order", delegate {
            var extended = CurrentHistory.ForDuration(120);
            extended.Add(new[] { Sample(0, 0, 0), Sample(60, 1, 1), Sample(119, 2, 2) });
            Check(extended.Count == 3, "extended cache evicted default-duration history");
            extended.Add(new[] { Sample(121, 3, 3) });
            Check(extended.Count == 3 && extended.At(0).Index == 1 && extended.Evicted == 1, "extended time limit not applied");

            const int capacity = 4103, total = 13987;
            var wrapped = new CurrentHistory(capacity, 120);
            var samples = new CurrentSample[total];
            for (int i = 0; i < total; i++) samples[i] = Sample(i * .001, (uint)i, i);
            wrapped.Add(samples);
            var snapshot = wrapped.Snapshot();
            Check(snapshot.Length == capacity && wrapped.Evicted == total - capacity, "chunked group limit");
            for (int i = 0; i < snapshot.Length; i++)
                Check(snapshot[i].Index == i + total - capacity && wrapped.Contains(snapshot[i]), "chunk order at wrap or annotation identity changed");

            var shortWindow = new CurrentHistory(10007, 1);
            shortWindow.Add(samples);
            Check(shortWindow.Count >= 1000 && shortWindow.Count <= 1001 && shortWindow.Latest == samples[total - 1].Seconds &&
                shortWindow.At(0).Seconds >= shortWindow.Latest - 1.000000001, "recycled chunks lost short-window samples");
            shortWindow.Clear();
            shortWindow.Add(new[] { Sample(0, 0, 0) });
            Check(shortWindow.Count == 1 && shortWindow.Evicted == 0, "cleared cache retained stale samples");
        });
        test("continuing display restarts the chart and retains the whole acquisition buffer", delegate {
            using (var receiver = new Receiver())
            using (var scope = new CurveView(receiver)) {
                var feed = typeof(Receiver).GetMethod("Feed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                byte[] old = WireProtocol.EncodeFrames(4, 1, delegate { return 2; });
                feed.Invoke(receiver, new object[] { old, old.Length });
                var window = scope.BindChannel(new ScopeChannel(0), null, Point.Empty);
                scope.SetPaused(true);
                feed.Invoke(receiver, new object[] { old, old.Length });
                scope.ResumeDisplay();
                scope.RefreshData(true);
                Check(!scope.Paused && window.Chart.StartSeconds == 0 &&
                    window.Chart.Series[0].Samples.Length == 0 && receiver.CacheSnapshot().Length == 8,
                    "resume retained old plot points or cleared capture buffer");
                byte[] next = WireProtocol.EncodeFrames(2, 1, delegate { return 7; });
                feed.Invoke(receiver, new object[] { next, next.Length }); scope.RefreshData(true);
                var shown = window.Chart.Series[0].Samples;
                Check(shown.Length == 2 && shown[0].Index == 8 && shown[0].Value(0) == 7 &&
                    Math.Abs(shown[0].Seconds - .00005) < 1e-10, "new samples were not rebased near zero");
                Check(receiver.ContainsSample(shown[0], receiver.CacheSnapshot()[7].Seconds), "rebased point lost its sample identity");
                Check(receiver.Stats().Samples == 10 && receiver.CacheSnapshot().Length == 10, "display restart changed receive statistics or buffer");
            }
        });
        test("CAN catalog redraws only changed values and retains selection during periodic refresh", delegate {
            using (var browser = new ChannelBrowser()) {
                browser.Size = new Size(220, 550);
                browser.EnableReferences(); browser.EnableFeedback(); browser.CreateControl(); browser.PerformLayout();
                var reference = (TreeView)browser.Controls.Find("CanReferenceSignals", true)[0];
                var feedback = (TreeView)browser.Controls.Find("CanFeedbackSignals", true)[0];
                Check(reference.Handle != IntPtr.Zero && feedback.Handle != IntPtr.Zero, "native controls unavailable");
                reference.SelectedNode = reference.Nodes[2];
                feedback.SelectedNode = feedback.Nodes[1];
                var referenceAreas = new System.Collections.Generic.List<Rectangle>();
                var feedbackAreas = new System.Collections.Generic.List<Rectangle>();
                reference.Invalidated += delegate(object sender, InvalidateEventArgs e) { referenceAreas.Add(e.InvalidRect); };
                feedback.Invalidated += delegate(object sender, InvalidateEventArgs e) { feedbackAreas.Add(e.InvalidRect); };
                for (int i = 0; i < 10; i++) { browser.UpdateReferences(null); browser.UpdateFeedback(null); }
                Check(referenceAreas.Count == 0 && feedbackAreas.Count == 0, "idle refresh redraws unchanged CAN lists");
                var sample = new CurrentSample { ChannelCount = 3, RawValues = new[] { float.NaN, 1.234561f, float.NaN } };
                browser.UpdateFeedback(sample);
                Rectangle row = feedback.Nodes[1].Bounds;
                Check(referenceAreas.Count == 0 && feedbackAreas.Count == 1 &&
                    feedbackAreas[0].Top == row.Top && feedbackAreas[0].Height == row.Height && feedbackAreas[0].Left > row.Right,
                    "feedback refresh redraws more than the changed value cell");
                feedbackAreas.Clear();
                sample.RawValues = new[] { float.NaN, 1.234562f, float.NaN }; sample.Seconds = 1;
                browser.UpdateFeedback(sample);
                Check(feedbackAreas.Count == 0, "display-equivalent values redraw");
                browser.UpdateFeedback(null);
                Check(feedbackAreas.Count == 1 && feedback.SelectedNode == feedback.Nodes[1] && reference.SelectedNode == reference.Nodes[2],
                    "clearing the value did not repaint or reset selection");
            }
        });
        test("scope sub-millisecond line and markers use one transform at normal and enlarged sizes", delegate {
            using (var plot = new CurrentPlot()) {
                var series = new ScopeSeries(new ScopeChannel(0), Color.FromArgb(38, 101, 212));
                plot.Series.Add(series);
                var samples = new[] { Sample(97.34705, 1, 0), Sample(97.3473, 2, 1), Sample(97.34755, 3, 0) };
                plot.SetSamples(series, samples);
                plot.View.X = new PhaseCurrentHost.PlotAxisRange(97.347, 97.3476);
                plot.View.Y = new PhaseCurrentHost.PlotAxisRange(-.2, 1.2);
                foreach (Size size in new[] { new Size(500, 270), new Size(1100, 570) }) {
                    plot.Size = size; Point a = Point.Empty, b = Point.Empty, c = Point.Empty;
                    Check(plot.TryGetSampleLocation(series, samples[0], out a) && plot.TryGetSampleLocation(series, samples[1], out b) &&
                        plot.TryGetSampleLocation(series, samples[2], out c), "sample projection missing");
                    using (var bitmap = new Bitmap(size.Width, size.Height))
                    using (Graphics g = Graphics.FromImage(bitmap)) {
                        plot.Render(g, plot.ClientRectangle);
                        Check(HasColor(bitmap, new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), series.Color) &&
                            HasColor(bitmap, new Point((b.X + c.X) / 2, (b.Y + c.Y) / 2), series.Color), "line diverges from sample positions under 1 ms");
                    }
                }
            }
        });
        test("scope multi-point cards toggle independently and retain an exact data corner through four drag quadrants and resize", delegate {
            using (var plot = new CurrentPlot()) {
                plot.Size = new Size(960, 480);
                var series = new ScopeSeries(new ScopeChannel(0), Color.Blue); plot.Series.Add(series);
                var samples = new[] { Sample(.25, 1, .1f), Sample(.5, 2, 0), Sample(.75, 3, -.1f) };
                plot.SetSamples(series, samples); plot.View.X = new PhaseCurrentHost.PlotAxisRange(0, 1); plot.View.Y = new PhaseCurrentHost.PlotAxisRange(-1, 1);
                Point first = Point.Empty, middle = Point.Empty;
                Check(plot.TryGetSampleLocation(series, samples[0], out first) && plot.TryGetSampleLocation(series, samples[1], out middle), "missing point");
                Check(plot.SelectPointAt(first) && plot.SelectPointAt(middle) && plot.Annotations.Length == 2, "multi-select replaced a card");
                plot.SelectPointAt(first); Check(plot.Annotations.Length == 1, "toggle removed another card");
                foreach (Size offset in new[] { new Size(65, -60), new Size(65, 60), new Size(-65, -60), new Size(-65, 60) }) {
                    RectangleF box = plot.AnnotationBounds(0);
                    Point hit = Point.Round(new PointF(box.Left + box.Width / 2, box.Top + box.Height / 2));
                    Check(plot.BeginAnnotationDrag(hit) && plot.DragAnnotationTo(middle + offset), "card drag did not start");
                    plot.EndPan();
                    var selected = plot.Annotations[0];
                    Check(selected.Sample.Equals(samples[1]) && selected.Quadrant == PlotAnnotation.Direction(middle, middle + offset), "drag changed data or quadrant");
                    box = plot.AnnotationBounds(0);
                    Check(Math.Min(Math.Abs(box.Left - middle.X), Math.Abs(box.Right - middle.X)) <= 1 &&
                        Math.Min(Math.Abs(box.Top - middle.Y), Math.Abs(box.Bottom - middle.Y)) <= 1, "card corner detached");
                }
                plot.Size = new Size(1100, 620);
                plot.TryGetSampleLocation(series, samples[1], out middle);
                RectangleF resized = plot.AnnotationBounds(0);
                Check(Math.Min(Math.Abs(resized.Left - middle.X), Math.Abs(resized.Right - middle.X)) <= 1 &&
                    Math.Min(Math.Abs(resized.Top - middle.Y), Math.Abs(resized.Bottom - middle.Y)) <= 1 && !plot.IsDraggingAnnotation, "resize detached card");
                plot.ClearSelections(); Check(plot.Annotations.Length == 0 && !plot.Capture && series.Samples.Length == 3, "clear changed samples or capture");
            }
        });
        test("scope annotations survive display decimation and expire when source history evicts the sample", delegate {
            using (var plot = new CurrentPlot()) {
                plot.Size = new Size(800, 400);
                var series = new ScopeSeries(new ScopeChannel(0), Color.Blue); plot.Series.Add(series);
                var sample = Sample(.5, 1, .2f); plot.SetSamples(series, new[] { sample });
                plot.View.X = new PhaseCurrentHost.PlotAxisRange(0, 1);
                Point at; plot.TryGetSampleLocation(series, sample, out at); plot.SelectPointAt(at);
                bool retained = true; plot.IsSampleRetained = delegate { return retained; };
                plot.SetSamples(series, new CurrentSample[0]);
                Check(plot.Annotations.Length == 1, "display decimation deleted a retained point");
                retained = false; plot.SetSamples(series, new CurrentSample[0]);
                Check(plot.Annotations.Length == 0, "evicted point remained");
            }
        });
        test("scope stacked lanes have independent Y ranges, colors, and one X axis and default span per window", delegate {
            using (var window = new PlotWindow(1))
            using (var other = new PlotWindow(2)) {
                window.Size = new Size(800, 600);
                var a = window.Bind(new ScopeChannel(0));
                var b = window.Bind(new ScopeChannel(1));
                var left = new CurrentSample { Seconds = .05, Index = 1, Segment = 1, ChannelCount = 2, RawValues = new float[] { 1, 1000 } };
                window.Chart.SetSamples(a, new[] { left }); window.Chart.SetSamples(b, new[] { left });
                window.ApplySettings(.1, true, false, new PhaseCurrentHost.PlotAxisRange(0, .1),
                    new[] { new PhaseCurrentHost.PlotAxisRange(-2, 2), new PhaseCurrentHost.PlotAxisRange(900, 1100) }, new[] { false, false });
                var first = window.Chart.LaneBounds(0); var last = window.Chart.LaneBounds(1);
                Check(first.Left == last.Left && first.Width == last.Width && first.Bottom < last.Top && window.Chart.LaneCount == 2, "stacked X bounds mismatch");
                Point ap, bp; Check(window.Chart.TryGetSampleLocation(a, left, out ap) && window.Chart.TryGetSampleLocation(b, left, out bp) && ap.X == bp.X && ap.Y < bp.Y, "lane projection");
                window.SetSeriesColor(a, Color.Red);
                Check(a.Color == Color.Red && window.Legend.Items[0].ForeColor == Color.Red && b.Color != Color.Red, "per-series color changed another curve");
                window.RestoreDefault();
                Check(window.Chart.FollowTime && window.Chart.FitValues && Math.Abs(window.Chart.View.X.Span - .1) < 1e-12 &&
                    other.DefaultSeconds == .5, "default restore changed another window");
                bool rejected = false;
                try { window.ApplySettings(double.NaN, false, false, window.Chart.View.X, new[] { window.Chart.View.Y }, new[] { true }); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected && window.DefaultSeconds == .1 && window.Chart.Stacked, "invalid settings partially applied");
            }
        });
        test("scope grouped lanes overlay on one Y axis, share manual ranges and compact empty lanes", delegate {
            using (var window = new PlotWindow(1)) {
                window.Size = new Size(900, 550);
                var a = window.Bind(new ScopeChannel(0));
                var b = window.Bind(new ScopeChannel(1));
                var c = window.Bind(new ScopeChannel(2), 0);
                var sample = new CurrentSample { Seconds = .2, Index = 4, Segment = 1, ChannelCount = 3, RawValues = new float[] { -2, 80, 5 } };
                foreach (var series in window.Chart.Series) window.Chart.SetSamples(series, new[] { sample });
                window.Chart.Stacked = true; window.Chart.UpdateYRanges();
                Check(window.Chart.GroupCount == 2 && c.Lane == a.Lane && b.Lane == 1, "wrong grouping");
                Check(a.Y.Minimum < -2 && a.Y.Maximum > 5 && c.Y.Minimum == a.Y.Minimum && b.Y.Minimum > 70, "auto Y does not union lane members");
                window.Chart.SetYRange(a, new PhaseCurrentHost.PlotAxisRange(-10, 10), false);
                Check(c.Y.Minimum == -10 && !c.AutoY && b.AutoY, "manual Y not shared within lane");
                Point ap, cp;
                Check(window.Chart.TryGetSampleLocation(a, sample, out ap) && window.Chart.TryGetSampleLocation(c, sample, out cp) && ap.X == cp.X && ap.Y > cp.Y, "shared lane projection");
                Check(window.Bind(c.Signal, 1) == c && c.Lane == 0 && window.Chart.Series.Count == 3, "duplicate moved or copied");
                window.Chart.RemoveSeries(a);
                Check(window.Chart.GroupCount == 2 && c.Lane == 0, "nonempty lane was removed");
                window.Chart.RemoveSeries(c);
                Check(window.Chart.GroupCount == 1 && b.Lane == 0 && b.AutoY, "empty lane not compacted");
            }
        });
        test("UI statistics and plot catalog never wait for a busy acquisition cache", delegate {
            using (var receiver = new Receiver())
            using (var ready = new System.Threading.ManualResetEventSlim())
            using (var release = new System.Threading.ManualResetEventSlim()) {
                var gate = typeof(Receiver).GetField("gate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(receiver);
                var thread = new System.Threading.Thread(delegate() {
                    lock (gate) { ready.Set(); release.Wait(3000); }
                }) { IsBackground = true };
                thread.Start(); Check(ready.Wait(2000), "lock worker did not start");
                try {
                    ReceiverStats stats; int channels; CurrentSample? last;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    Check(!receiver.TryStats(out stats) && !receiver.TryPlotCatalog(out channels, out last), "UI waited for a busy cache");
                    Check(watch.ElapsedMilliseconds < 200, "nonblocking reads stalled");
                } finally { release.Set(); thread.Join(); }
                ReceiverStats after; Check(receiver.TryStats(out after) && after.Samples == 0, "cache not readable after release");
            }
        });
        test("recording statistics repaint serial and DSLogic counters without resizing or relaying out the page", delegate {
            using (var parent = new TableLayoutPanel { Size = new Size(800, 600), RowCount = 1, ColumnCount = 1 })
            using (var stats = new ReceiveStatistics()) {
                parent.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                parent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                parent.Controls.Add(stats, 0, 0); parent.CreateControl(); parent.PerformLayout();
                Rectangle bounds = stats.Bounds; int layouts = 0;
                parent.Layout += delegate { layouts++; };
                for (int i = 0; i < 12; i++) {
                    stats.UpdateStatus(new ReceiverStats { Source = "DSLogic simulation", State = "接收中", LogicInput = i % 2 == 0,
                        Channels = 9, Rate = 20000, Samples = 10000 + i * 20000, Bytes = 100000 + i * 730000,
                        LogicSamples = 1000000 + i * 1000000, UartFalseStarts = i, UartFramingErrors = i });
                    using (var image = new Bitmap(stats.Width, stats.Height)) stats.DrawToBitmap(image, stats.ClientRectangle);
                }
                Check(layouts == 0 && stats.Bounds == bounds, "counter updates caused a layout or height oscillation");
            }
        });
    }
}
