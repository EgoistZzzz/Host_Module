using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    public sealed partial class CurveView : UserControl, IMessageFilter
    {
        readonly Receiver receiver;
        internal PlotCanvas Canvas { get { return CurrentPage.Canvas; } }
        internal readonly ChannelBrowser Browser = new ChannelBrowser();
        List<PlotWindow> windows { get { return CurrentPage.Windows; } }
        readonly CheckBox sync = new CheckBox { Text = "联动各图 X", AutoSize = true };
        readonly FlowLayoutPanel actionBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty };
        readonly Button pause = new MotorHost.UiButton(), clearLayout = new MotorHost.UiButton();
        readonly Button stageCache = new MotorHost.UiButton { Name = "UsartStageCache", Text = "暂存缓存", Visible = false };
        readonly Label summary = new Label();
        readonly Label receivedTotal = TimingLabel("UsartTotalTime");
        readonly Label recordingTime = TimingLabel("UsartRecordingTime");
        readonly Label receivedSegment = TimingLabel("UsartSegmentTime");
        readonly Label cacheLimit = TimingLabel("UsartCacheLimit");
        long segmentFirstCount, pausedSegmentCount;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly string dragFormat = "MotorHost.UsartChannel." + Guid.NewGuid().ToString("N");
        double lastTime;
        int lastChannels = -1;
        ScopeChannel? dragged;
        SignalHistory frozen;
        readonly MotorHost.HostSignalHistory[] hostHistory = new MotorHost.HostSignalHistory[4];
        readonly SignalSample[][] frozenHost = new SignalSample[4][];
        readonly long[] hostRevisions = new long[4];
        bool frozenHostAllowed;
        SignalPlot active;
        bool installed, dirty = true, restoringLayout;
        int nextNumber = 1;
        double nextCatalog;
        double displayOrigin;
        bool displayRestarted;
        int frameRevision;
        bool preparing;
        sealed class SeriesFrame
        {
            internal SignalPlot Chart;
            internal ScopeSeries Series;
            internal double Start, End, DisplayOrigin;
            internal bool DisplayRestarted;
            internal int Pixels;
            internal SignalHistory Frozen;
            internal SignalSample[] Values;
        }
        internal ContextMenuStrip LaneMenu { get; private set; }

        internal IList<PlotWindow> Windows { get { return windows.AsReadOnly(); } }
        internal bool FrameReady { get { return !preparing && !dirty; } }
        internal bool HasPendingFrame { get { return preparing; } }
        public bool Paused { get { return frozen != null; } }
        internal void EnableSnapshotAction(EventHandler handler)
        { stageCache.Click += handler; stageCache.Visible = true; }
        internal SignalSample[][] CaptureHost(bool[] selected)
        {
            var result = new SignalSample[hostHistory.Length][];
            for (int i = 1; i < result.Length; i++)
                if (selected[i] && hostHistory[i] != null) result[i] = hostHistory[i].Snapshot(0);
            return result;
        }
        void AttachSource(ScopeSource key, MotorHost.HostSignalHistory history)
        {
            int i = (int)key;
            hostHistory[i] = history;
            history.SampleAdded += sample => receiver.RecordHost(i, sample);
        }
        internal void AttachReferences(MotorHost.ReferenceHistory source)
        {
            AttachSource(ScopeSource.CanReference, source); Browser.EnableReferences(); RefreshNow();
        }
        internal void AttachFeedback(MotorHost.CanFeedbackHistory source)
        { AttachSource(ScopeSource.CanFeedback, source); Browser.EnableFeedback(); RefreshNow(); }
        internal void AttachMeter(MotorHost.TorqueMeterHistory source)
        { AttachSource(ScopeSource.Meter, source); }
        internal void ShowMeterCurves(bool torqueOnly = false)
        {
            Browser.EnableMeter(torqueOnly);
            PlotWindow created = null;
            int top = 8;
            foreach (var window in windows) top = Math.Max(top, window.Bottom + 8);
            for (int i = 0; i < (torqueOnly ? 1 : MotorHost.TorqueMeterHistory.Names.Length); i++)
            {
                var key = ScopeChannel.Meter(i);
                if (!windows.Exists(w => w.Chart.Series.Exists(line => line.Signal.Equals(key))))
                {
                    created = BindChannel(key, created, new Point(8, top));
                    created.Chart.Stacked = true;
                }
            }
            if (created != null)
            {
                created.DefaultSeconds = 10;
                created.RestoreDefault();
                int height = Math.Max(MotorHost.DisplayLayout.Pixels(210, MotorHost.DisplayLayout.DpiFor(this)),
                    Canvas.Parent.ClientSize.Height - MotorHost.DisplayLayout.Pixels(16, MotorHost.DisplayLayout.DpiFor(this)));
                Canvas.Place(created, new Rectangle(created.Left, created.Top, created.Width, height));
                ((Panel)Canvas.Parent).ScrollControlIntoView(created);
            }
            RefreshNow();
        }

        double HostSignalOffset
        {
            get {
                var time = receiver.DisplayTime;
                if (time.Anchored) return time.Offset;
                double origin = double.PositiveInfinity;
                foreach (var history in hostHistory)
                    if (history != null && history.Count > 0) origin = Math.Min(origin, history.Origin);
                return double.IsPositiveInfinity(origin) ? 0 : origin;
            }
        }

        public CurveView(Receiver source, Button recording = null)
        {
            receiver = source; Dock = DockStyle.Fill; BackColor = Color.White;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty, Padding = new Padding(3) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            Controls.Add(root);

            var bar = actionBar;
            pause.Name = "UsartPause"; pause.Text = "暂停显示"; pause.Click += delegate { if (Paused) ResumeDisplay(); else SetPaused(true); }; AddButton(bar, pause);
            AddButton(bar, "追上最新", delegate { FollowLatest(); });
            AddButton(bar, "清除标签", delegate { foreach (var item in windows) item.Chart.ClearSelections(); });
            AddButton(bar, stageCache);
            if (recording != null) AddButton(bar, recording);
            sync.Margin = new Padding(6, 7, 4, 0); bar.Controls.Add(sync);
            sync.CheckedChanged += delegate { if (sync.Checked) Align(); };
            AddButton(bar, "保存图片", delegate {
                using (var dialog = new SaveFileDialog { Filter = "PNG 图片|*.png", FileName = "USART_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png" })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        try { SaveImage(dialog.FileName); } catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            });
            clearLayout.Text = "清空本页"; clearLayout.Click += delegate { ClearLayout(); }; AddButton(bar, clearLayout);
            AddButton(bar, "新建页面", delegate { AddPage(null); });
            AddButton(bar, "页面名称", delegate { RenameCurrentPage(); });
            root.Controls.Add(bar, 0, 0);
            if (recording != null)
            {
                var timings = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
                    Padding = new Padding(3, 2, 3, 2), Margin = new Padding(0, 0, 0, 4),
                    BackColor = Color.FromArgb(242, 247, 252) };
                timings.Controls.AddRange(new Control[] { receivedTotal, recordingTime, receivedSegment, cacheLimit });
                root.Controls.Add(timings, 0, 1);
                UpdateTiming(source.Stats(), WireProtocol.DefaultSampleRate, SignalHistory.DefaultRetentionSeconds);
            }

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, RowCount = 1, ColumnCount = 2 };
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.Controls.Add(Browser, 0, 0); body.Controls.Add(pageTabs, 1, 0);
            InitializePages();
            root.Controls.Add(body, 0, 2);
            summary.Dock = DockStyle.Fill; summary.TextAlign = ContentAlignment.MiddleLeft;
            summary.AutoEllipsis = true; summary.ForeColor = Color.FromArgb(95, 112, 133);
            root.Controls.Add(summary, 0, 3);

            Browser.DragSignal += delegate(ScopeChannel key, Control origin) {
                var data = BeginChannelDrag(key);
                if (data == null) return;
                try { origin.DoDragDrop(data, DragDropEffects.Copy); }
                finally { EndDrag(); }
            };
            VisibleChanged += delegate {
                if (Visible) RefreshActionBar();
                dirty = true; QueueRestoreScroll();
            };
            FontChanged += delegate { if (Visible) RefreshActionBar(); };
            RefreshActionBar();
            HandleCreated += delegate { QueueRestoreScroll(); };
            RefreshData();
        }

        void RefreshActionBar()
        {
            ApplyDisplayScale(MotorHost.DisplayLayout.DpiFor(this));
        }

        internal void ApplyDisplayScale(int dpi)
        {
            int height = MotorHost.DisplayLayout.Pixels(30, dpi);
            int outer = MotorHost.DisplayLayout.Pixels(2, dpi);
            var body = (TableLayoutPanel)Browser.Parent;
            body.ColumnStyles[0].Width = MotorHost.DisplayLayout.Pixels(148, dpi);
            ((TableLayoutPanel)summary.Parent).RowStyles[3].Height = MotorHost.DisplayLayout.Pixels(23, dpi);
            Browser.ApplyDisplayScale(dpi);
            foreach (var page in pages) page.Canvas.UpdateExtent();
            actionBar.SuspendLayout();
            try
            {
                actionBar.Padding = new Padding(MotorHost.DisplayLayout.Pixels(1, dpi), outer,
                    0, MotorHost.DisplayLayout.Pixels(3, dpi));
                foreach (Control control in actionBar.Controls)
                {
                    var button = control as Button;
                    if (button == null) continue;
                    MotorHost.UiButton.ResizeToolbar(button, dpi);
                }
                int center = Math.Max(0, (height - sync.GetPreferredSize(Size.Empty).Height) / 2);
                sync.Margin = new Padding(MotorHost.DisplayLayout.Pixels(6, dpi), outer + center,
                    MotorHost.DisplayLayout.Pixels(4, dpi), outer);
            }
            finally { actionBar.ResumeLayout(); }
        }

        static Label TimingLabel(string name)
        {
            return new Label { Name = name, AutoSize = true, ForeColor = Color.FromArgb(67, 90, 117),
                Margin = new Padding(6, 3, 14, 3) };
        }

        static string FormatElapsed(double seconds)
        {
            TimeSpan time = TimeSpan.FromSeconds(seconds);
            return ((long)time.TotalHours).ToString("00", CultureInfo.InvariantCulture) +
                time.ToString(@"\:mm\:ss\.f", CultureInfo.InvariantCulture);
        }

        static void SetTiming(Label label, string text)
        {
            if (label.Text != text) label.Text = text;
        }

        internal void UpdateTiming(ReceiverStats stats, double configuredRate, int configuredCacheSeconds)
        {
            SetTiming(receivedTotal, "数据总时长 " + FormatElapsed(stats.Samples / stats.Rate));
            SetTiming(recordingTime, (stats.Recording ? "录波中 " : "录波时长 ") +
                (stats.RecordingPath == null ? "—" : FormatElapsed(stats.RecordingSeconds)));
            double segment = Math.Max(0, (Paused ? pausedSegmentCount : stats.Samples) - segmentFirstCount) / stats.Rate;
            SetTiming(receivedSegment, "本段接收 " + FormatElapsed(segment));
            double limit = SignalHistory.NominalRetention(stats.Running ? stats.Rate : configuredRate, stats.Channels,
                stats.Running ? stats.CacheSeconds : configuredCacheSeconds);
            string seconds = limit.ToString("0.##", CultureInfo.InvariantCulture) + " 秒";
            SetTiming(cacheLimit, stats.Channels == 0 ? "缓存上限 ≤" + seconds + "（待识别通道）" : "缓存上限 " + seconds);
        }

        public static void AddButton(Control bar, string text, EventHandler action)
        {
            var button = new MotorHost.UiButton { Text = text }; button.Click += action; AddButton(bar, button);
        }
        public static void AddButton(Control bar, Button button)
        {
            MotorHost.UiButton.ToolbarSize(button);
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(206, 218, 230);
            bar.Controls.Add(button);
        }

        bool Recognized(ScopeChannel key)
        {
            if (key.IsHostSignal) return hostHistory[(int)key.Source] != null &&
                key.Index >= 0 && key.Index < ScopeChannel.HostNames(key.Source).Length;
            int channels = Paused ? frozen.LatestChannels : receiver.Channels;
            return key.Index >= 0 && key.Index < channels;
        }
        internal IDataObject BeginChannelDrag(ScopeChannel key)
        {
            EndDrag();
            if (!Recognized(key)) return null;
            dragged = key;
            var data = new DataObject();
            data.SetData(dragFormat, false, key.ToString());
            return data;
        }

        void EndDrag() { dragged = null; Canvas.EndPreview(); }

        void RegisterDropSurface(Control control)
        {
            control.AllowDrop = true;
            control.DragEnter += TrackDrop;
            control.DragOver += TrackDrop;
            control.DragLeave += delegate { Canvas.EndPreview(); };
            control.DragDrop += CommitDrop;
            foreach (Control child in control.Controls) RegisterDropSurface(child);
        }

        bool CanDrop(DragEventArgs e, Point at)
        {
            return dragged.HasValue && Canvas.ClientRectangle.Contains(at) && (e.AllowedEffect & DragDropEffects.Copy) != 0 &&
                   e.Data != null && e.Data.GetDataPresent(dragFormat, false) && Recognized(dragged.Value);
        }
        void TrackDrop(object sender, DragEventArgs e)
        {
            var at = Canvas.PointToClient(new Point(e.X, e.Y));
            if (CanDrop(e, at)) {
                e.Effect = DragDropEffects.Copy;
                Canvas.Preview(at, Canvas.WindowAt(at));
            } else {
                e.Effect = DragDropEffects.None; Canvas.EndPreview();
            }
        }
        void CommitDrop(object sender, DragEventArgs e)
        {
            var at = Canvas.PointToClient(new Point(e.X, e.Y));
            try {
                if (!CanDrop(e, at)) { e.Effect = DragDropEffects.None; return; }
                e.Effect = DragDropEffects.Copy;
                var key = dragged.Value;
                var target = Canvas.WindowAt(at);
                if (target != null && target.Chart.Stacked && !target.Chart.Series.Exists(delegate(ScopeSeries s) { return s.Signal.Equals(key); }))
                    ChooseLane(key, target, at);
                else BindChannel(key, target, at);
            } finally { EndDrag(); }
        }

        void ChooseLane(ScopeChannel key, PlotWindow target, Point at)
        {
            if (LaneMenu != null) LaneMenu.Close();
            var menu = new ContextMenuStrip();
            LaneMenu = menu;
            Action<int> add = delegate(int lane) {
                if (!target.IsDisposed && windows.Contains(target)) BindChannel(key, target, at, lane);
            };
            menu.Items.Add("新开一栏", null, delegate { add(-1); });
            menu.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < target.Chart.GroupCount; i++) {
                int lane = i;
                menu.Items.Add("加入第 " + (i + 1) + " 栏 · " + target.Chart.LaneTitle(i), null, delegate { add(lane); });
            }
            menu.Closed += delegate {
                if (LaneMenu == menu) LaneMenu = null;
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(menu.Dispose)); else menu.Dispose();
            };
            menu.Show(Canvas, at);
        }

        internal PlotWindow BindChannel(ScopeChannel key, PlotWindow target, Point at, int lane = -1, bool restoring = false)
        {
            if (!restoring && !Recognized(key)) return null;
            if (target == null) {
                target = new PlotWindow(nextNumber++);
                if (sync.Checked && windows.Count > 0) {
                    target.Chart.FollowTime = windows[0].Chart.FollowTime;
                    target.Chart.View.X = windows[0].Chart.View.X;
                }
                windows.Add(target); Canvas.Controls.Add(target);
                Canvas.Place(target, Canvas.NewBounds(at));
                target.CloseRequested += CloseWindow;
                target.BindingsChanged += RefreshNow;
                target.Chart.ViewChanged += ViewChanged;
                target.Chart.AutoScaleRequested += RestoreAxis;
                target.Chart.IsSampleRetained = delegate(ScopeSeries series, SignalSample sample) {
                    if (series.Signal.IsHostSignal)
                    {
                        int source = (int)series.Signal.Source;
                        return Paused ? Array.IndexOf(frozenHost[source], sample) >= 0 :
                            hostHistory[source] != null && hostHistory[source].Contains(sample);
                    }
                    return Paused ? frozen.Contains(sample, displayOrigin) :
                        receiver.ContainsSample(sample, displayOrigin);
                };
                target.Chart.SizeChanged += delegate { dirty = true; frameRevision++; };
                RegisterDropSurface(target);
            }
            target.Bind(key, lane); active = target.Chart;
            RefreshNow();
            return target;
        }

        void CloseWindow(PlotWindow item)
        {
            Canvas.EndPreview();
            windows.Remove(item);
            if (active == item.Chart) active = null;
            Canvas.Controls.Remove(item); item.Dispose(); Canvas.UpdateExtent(); Canvas.Invalidate();
            RefreshNow();
        }

        internal void ClearLayout()
        {
            if (LaneMenu != null) LaneMenu.Close();
            EndDrag();
            foreach (var w in windows) { Canvas.Controls.Remove(w); w.Dispose(); }
            windows.Clear(); active = null;
            Canvas.UpdateExtent(); Canvas.Invalidate(); RefreshNow();
        }

        public void NewSource()
        {
            bool wasPaused = Paused;
            displayOrigin = 0; displayRestarted = false; segmentFirstCount = pausedSegmentCount = 0;
            frozen = null; Array.Clear(frozenHost, 0, frozenHost.Length); pause.Text = "暂停显示"; nextCatalog = 0;
            frameRevision++; dirty = true;
            foreach (var page in pages) foreach (var window in page.Windows) {
                window.Chart.ClearSelections();
                foreach (var series in window.Chart.Series) window.Chart.SetSamples(series, new SignalSample[0]);
            }
            if (wasPaused) { FreezeCurrentData(); pause.Text = "继续显示"; }
            RefreshNow();
        }

        public void Clear()
        {
            receiver.ClearHistory();
            if (Paused) FreezeCurrentData();
            RefreshNow();
        }

        void FreezeCurrentData()
        {
            frozen = new SignalHistory(receiver.CacheSnapshot());
            frozenHostAllowed = !receiver.DisplayTime.Replay;
            double offset = HostSignalOffset + displayOrigin;
            for (int i = 1; i < hostHistory.Length; i++)
                frozenHost[i] = hostHistory[i] == null || !frozenHostAllowed ? new SignalSample[0] : hostHistory[i].Snapshot(offset);
        }

        public void SetPaused(bool value)
        {
            if (Paused == value) return;
            if (value)
            {
                ReceiverStats stats = receiver.Stats();
                pausedSegmentCount = stats.Samples;
                SetTiming(receivedSegment, "本段接收 " + FormatElapsed(Math.Max(0, pausedSegmentCount - segmentFirstCount) / stats.Rate));
                FreezeCurrentData();
            }
            else { frozen = null; Array.Clear(frozenHost, 0, frozenHost.Length); }
            pause.Text = value ? "继续显示" : "暂停显示"; nextCatalog = 0;
            RefreshNow();
        }

        internal void ResumeDisplay()
        {
            SignalSample[] latest = receiver.RestartDisplay(out segmentFirstCount);
            SetTiming(receivedSegment, "本段接收 " + FormatElapsed(0));
            double hostOrigin = HostSignalOffset;
            displayOrigin = latest.Length > 0 ? latest[0].Seconds : hostOrigin > 0 ? MotorHost.HostTime.Now - hostOrigin : 0;
            displayRestarted = latest.Length > 0 || hostOrigin > 0;
            foreach (var page in pages) foreach (var window in page.Windows)
            {
                SignalPlot chart = window.Chart;
                chart.ClearSelections(); chart.EndPan(); chart.FollowTime = true;
                chart.View.X = new PlotAxisRange(0, chart.View.X.Span);
                foreach (var series in chart.Series) chart.SetSamples(series, new SignalSample[0]);
            }
            SetPaused(false);
        }

        static SignalSample[] ProjectDisplaySamples(SignalSample[] values, double origin, bool afterRestart)
        {
            if (!afterRestart) return values;
            int first = 0;
            while (first < values.Length && values[first].Seconds <= origin) first++;
            if (first > 0)
            {
                var displayed = new SignalSample[values.Length - first];
                Array.Copy(values, first, displayed, 0, displayed.Length);
                values = displayed;
            }
            for (int i = 0; i < values.Length; i++) values[i].Seconds -= origin;
            return values;
        }

        void ViewChanged(SignalPlot plot, PlotZoomRegion region)
        {
            active = plot;
            if (region != PlotZoomRegion.YAxis) {
                if (plot.IsPanning) plot.FollowTime = false;
                if (sync.Checked) CopyTimeAxis(plot);
            }
            RefreshNow();
        }

        void RestoreAxis(SignalPlot plot, PlotZoomRegion region)
        {
            active = plot;
            if (region != PlotZoomRegion.YAxis) {
                plot.FollowTime = true;
                if (sync.Checked) CopyTimeAxis(plot);
            }
            RefreshNow();
        }

        void CopyTimeAxis(SignalPlot plot)
        {
            foreach (var item in windows) {
                item.Chart.View.X = plot.View.X;
                item.Chart.FollowTime = plot.FollowTime;
            }
        }
        void Align()
        {
            if (windows.Count == 0) return;
            CopyTimeAxis(active ?? windows[0].Chart); RefreshNow();
        }
        public void Fit()
        {
            foreach (var w in windows) {
                w.Chart.EndPan(); w.Chart.FollowTime = true; w.Chart.FitValues = true;
            }
            RefreshNow();
        }
        public void FollowLatest()
        {
            foreach (var item in windows) { item.Chart.EndPan(); item.Chart.FollowTime = true; }
            RefreshNow();
        }

        void RefreshNow()
        {
            dirty = true; frameRevision++;
            if (restoringLayout) return;
            if (!Application.MessageLoop) RefreshData(); else RequestRefreshData();
        }
        public void RequestRefreshData() { if (!preparing && !IsDisposed) RefreshDataCore(false, Application.MessageLoop); }
        public void RefreshData(bool allPlots = false)
        { frameRevision++; RefreshDataCore(allPlots, false); }
        void RefreshDataCore(bool allPlots, bool background)
        {
            int channels;
            SignalSample? last;
            if (Paused)
            {
                last = frozen.LastSample;
                channels = frozen.LatestChannels;
            }
            else if (!receiver.TryPlotCatalog(out channels, out last, !background)) return;
            double now = clock.Elapsed.TotalSeconds;
            bool updateList = now >= nextCatalog || dirty || allPlots;
            if (lastChannels != channels || updateList) Browser.UpdateGroup(channels, last);
            double latest = last.HasValue ? Math.Max(0, last.Value.Seconds - displayOrigin) : 0;
            bool changed = dirty || allPlots || lastTime != latest || lastChannels != channels;
            lastTime = latest;
            lastChannels = channels;
            if (updateList) nextCatalog = now + .25;
            bool hostAllowed = Paused ? frozenHostAllowed : !receiver.DisplayTime.Replay;
            double hostOffset = HostSignalOffset + displayOrigin;
            var hostLatest = new double[hostHistory.Length];
            for (int source = 1; source < hostHistory.Length; source++)
            {
                var history = hostHistory[source];
                if (history == null) continue;
                if (!Paused && hostAllowed && history.Revision != hostRevisions[source] &&
                    windows.Exists(w => w.Chart.Series.Exists(s => (int)s.Signal.Source == source))) changed = true;
                if (!Paused) hostRevisions[source] = history.Revision;
                SignalSample? row = null;
                if (hostAllowed)
                    row = !Paused ? history.Last : frozenHost[source].Length == 0 ? (SignalSample?)null :
                        frozenHost[source][frozenHost[source].Length - 1];
                if (row.HasValue) hostLatest[source] = row.Value.Seconds - (Paused ? 0 : hostOffset);
                if (!updateList) continue;
                if (source == (int)ScopeSource.CanReference) Browser.UpdateReferences(row);
                else if (source == (int)ScopeSource.CanFeedback) Browser.UpdateFeedback(row);
                else Browser.UpdateMeter(row);
            }
            if (!changed) return;
            double latestBound = 0;
            foreach (var w in windows) foreach (var series in w.Chart.Series)
                latestBound = Math.Max(latestBound, SeriesLatest(series.Signal, hostLatest));
            int lines = 0;
            bool hasReference = false;
            var frames = new List<SeriesFrame>();
            foreach (var w in windows) {
                var chart = w.Chart;
                lines += chart.Series.Count;
                if (!allPlots && IsHandleCreated && !Visible) continue;
                if (chart.FollowTime && !chart.IsPanning) {
                    double span = chart.View.X.Span, end = span;
                    if (sync.Checked) end = Math.Max(end, latestBound);
                    else foreach (var series in chart.Series) end = Math.Max(end, SeriesLatest(series.Signal, hostLatest));
                    chart.View.X = new PlotAxisRange(end - span, end);
                }
                int pixels = Math.Max(100, chart.Width - 75);
                foreach (var series in chart.Series) {
                    var key = series.Signal;
                    if (key.IsHostSignal) {
                        hasReference = true;
                        int source = (int)key.Source;
                        var history = hostHistory[source];
                        var referenceValues = !hostAllowed || history == null ? new SignalSample[0] : Paused
                            ? MotorHost.HostSignalHistory.Slice(frozenHost[source], chart.StartSeconds, chart.EndSeconds)
                            : history.Range(chart.StartSeconds, chart.EndSeconds, hostOffset);
                        referenceValues = ProjectDisplaySamples(referenceValues, 0, displayRestarted);
                        w.SetAvailability(series, hostAllowed && referenceValues.Length > 0);
                        if (background) frames.Add(new SeriesFrame { Chart = chart, Series = series, Values = referenceValues });
                        else chart.SetSamples(series, referenceValues);
                        continue;
                    }
                    w.SetAvailability(series, key.Index < lastChannels);
                    double start = displayRestarted ? Math.Max(0, chart.StartSeconds) + displayOrigin : chart.StartSeconds;
                    double end = chart.EndSeconds + displayOrigin;
                    if (background) {
                        frames.Add(new SeriesFrame { Chart = chart, Series = series, Start = start, End = end,
                            Pixels = pixels, Frozen = frozen,
                            DisplayOrigin = displayOrigin, DisplayRestarted = displayRestarted });
                        continue;
                    }
                    var values = Paused ? frozen.PlotSnapshot(start, end, pixels, key.Index)
                        : receiver.PlotSnapshot(start, end, pixels, key.Index);
                    chart.SetSamples(series, ProjectDisplaySamples(values, displayOrigin, displayRestarted));
                }
                if (!background) { chart.UpdateYRanges(); chart.Invalidate(); }
            }
            clearLayout.Enabled = windows.Count > 0;
            summary.Text = (Paused ? "显示已暂停" : "实时视图") + " · " + PageName + "    " + windows.Count + " 张图  ·  " + lines + " 条曲线    |    采样时间 (s)";
            if (hasReference) summary.Text += hostAllowed ? receiver.DisplayTime.Anchored
                ? " · CAN / 仪表信号按到达时刻近似对齐" : " · CAN / 仪表信号使用电脑收发时间" : " · 历史回放不叠加实时信号";
            dirty = false;
            if (background && frames.Count > 0) PrepareSeries(frames, frameRevision);
        }

        double SeriesLatest(ScopeChannel key, double[] hostLatest)
        { return key.IsHostSignal ? hostLatest[(int)key.Source] : lastTime; }

        async void PrepareSeries(List<SeriesFrame> frames, int revision)
        {
            preparing = true;
            try {
                await Task.Run(delegate {
                    foreach (var frame in frames) {
                        if (frame.Values != null) continue;
                        var key = frame.Series.Signal;
                        frame.Values = frame.Frozen != null ? frame.Frozen.PlotSnapshot(frame.Start, frame.End, frame.Pixels, key.Index)
                            : receiver.PlotSnapshot(frame.Start, frame.End, frame.Pixels, key.Index);
                        frame.Values = ProjectDisplaySamples(frame.Values, frame.DisplayOrigin, frame.DisplayRestarted);
                    }
                });
                if (IsDisposed || Disposing) return;
                if (revision != frameRevision) { dirty = true; return; }
                var charts = new HashSet<SignalPlot>();
                foreach (var frame in frames) {
                    if (frame.Chart.IsDisposed || !frame.Chart.Series.Contains(frame.Series)) continue;
                    frame.Chart.SetSamples(frame.Series, frame.Values); charts.Add(frame.Chart);
                }
                foreach (var chart in charts) { chart.UpdateYRanges(); chart.Invalidate(); }
            } catch (Exception ex) {
                if (!IsDisposed && !Disposing) { dirty = true; summary.Text = "曲线刷新失败：" + ex.Message; }
            } finally { preparing = false; }
        }

        public void SaveImage(string path)
        {
            RefreshData(true);
            using (var bitmap = new Bitmap(Math.Max(1, Canvas.Width), Math.Max(1, Canvas.Height))) {
                Canvas.DrawToBitmap(bitmap, Canvas.ClientRectangle);
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!installed) { Application.AddMessageFilter(this); installed = true; }
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (installed) { Application.RemoveMessageFilter(this); installed = false; }
            base.OnHandleDestroyed(e);
        }
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x020A || !Visible || !IsHandleCreated) return false;
            var form = FindForm(); var recipient = Control.FromChildHandle(m.HWnd);
            if (form == null || !form.Enabled || recipient == null || recipient.FindForm() != form) return false;
            long packed = m.LParam.ToInt64();
            var screen = new Point(unchecked((short)packed), unchecked((short)(packed >> 16)));
            var at = Canvas.PointToClient(screen);
            if (!Canvas.ClientRectangle.Contains(at) || !Canvas.IsVisiblePoint(screen)) return false;
            var target = Canvas.WindowAt(at);
            if (target == null) return false;
            return target.Chart.ZoomAt(target.Chart.PointToClient(screen), unchecked((short)(m.WParam.ToInt64() >> 16)));
        }
        protected override void Dispose(bool disposing)
        {
            if (installed) { Application.RemoveMessageFilter(this); installed = false; }
            base.Dispose(disposing);
        }
    }
}
