using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed class FeedbackCurveView : UserControl, IMessageFilter
    {
        public readonly FeedbackHistory History = new FeedbackHistory();
        readonly FeedbackPlot[] plots = { new FeedbackPlot { Channel = 0 }, new FeedbackPlot { Channel = 1 }, new FeedbackPlot { Channel = 2 } };
        readonly TableLayoutPanel stack = new TableLayoutPanel();
        readonly Panel viewport = new Panel();
        readonly ComboBox windows = new ComboBox();
        readonly Label scalingState = new Label();
        readonly Button alignX = new MotorHost.UiButton(), fit = new MotorHost.UiButton(), expand = new MotorHost.UiButton();
        readonly CheckBox syncX = new CheckBox();
        readonly ToolTip help = new ToolTip();
        readonly Button pause = new MotorHost.UiButton(), clearLabels = new MotorHost.UiButton();
        readonly Label summary = new Label();
        readonly FlowLayoutPanel toolbar = new FlowLayoutPanel();
        readonly TableLayoutPanel root = new TableLayoutPanel();
        readonly Panel windowChoice;
        bool dirty = true;
        MotionMode mode;
        MotorProfile motorProfile = MotorProfile.CiH408;
        FeedbackPlot activePlot;
        bool filterInstalled, expanded;
        public bool ManualScaling
        { get { foreach (FeedbackPlot plot in plots) if (plot.Parent != null && (!plot.View.AutoX || !plot.View.AutoY)) return true; return false; } }
        public bool SyncXAxes { get { return syncX.Checked; } set { syncX.Checked = value; } }
        public event Action<bool> ExpandedChanged;
        public bool Paused { get; private set; }
        public int VisiblePlotCount { get { return mode == MotionMode.Hybrid || mode == MotionMode.Position ? 3 : mode == MotionMode.Speed ? 2 : 1; } }
        public double DisplayEnd { get; private set; }
        public int DisplayCount
        {
            get { int count = 0; foreach (FeedbackSample sample in plots[2].Samples)
                    if (sample.Seconds >= plots[2].StartSeconds && sample.Seconds <= plots[2].EndSeconds) count++;
                return count; }
        }
        public FeedbackPlot GetPlot(int channel) { return plots[channel]; }
        public bool AllPlotsVisible
        {
            get
            {
                if (viewport.AutoScroll || viewport.VerticalScroll.Visible || viewport.HorizontalScroll.Visible) return false;
                Rectangle area = viewport.RectangleToScreen(viewport.ClientRectangle);
                foreach (FeedbackPlot plot in plots)
                    if (plot.Parent != null && !area.Contains(plot.RectangleToScreen(plot.ClientRectangle))) return false;
                return true;
            }
        }
        public int WindowSeconds
        {
            get { return new int[] { 10, 30, 60 }[windows.SelectedIndex]; }
            set
            {
                int index = Array.IndexOf(new int[] { 10, 30, 60 }, value);
                if (index < 0) throw new ArgumentException("时间窗口请选择 10、30 或 60 秒。");
                windows.SelectedIndex = index;
            }
        }

        public FeedbackCurveView()
        {
            Dock = DockStyle.Fill; BackColor = Color.White; Margin = new Padding(0);
            root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
            root.Padding = new Padding(6); root.Margin = Padding.Empty;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            Controls.Add(root);
            toolbar.Name = "CanCurveToolbar";
            toolbar.Dock = DockStyle.Fill; toolbar.AutoSize = true; toolbar.WrapContents = true;
            toolbar.Margin = new Padding(0, 0, 0, 3);
            toolbar.Controls.Add(new Label { Text = "时间", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 4, 0) });
            windows.DropDownStyle = ComboBoxStyle.DropDownList; windows.Width = 78; windows.Margin = new Padding(0, 3, 8, 3);
            windows.Items.AddRange(new object[] { "10 秒", "30 秒", "60 秒" }); windows.SelectedIndex = 1;
            windows.SelectedIndexChanged += delegate { SetTimeRanges(); dirty = true; RefreshPlots(); };
            windowChoice = MainForm.Choice(windows); windowChoice.Dock = DockStyle.None; windowChoice.Size = new Size(86, 30);
            windowChoice.Margin = new Padding(0, 2, 4, 2); toolbar.Controls.Add(windowChoice);
            pause.Text = "暂停显示"; pause.Click += delegate { SetPaused(!Paused); }; ToolButton(toolbar, pause);
            var clear = new MotorHost.UiButton { Text = "清空曲线" }; clear.Click += delegate { Clear(); }; ToolButton(toolbar, clear);
            clearLabels.Name = "clearDataLabels"; clearLabels.Text = "清除标签";
            clearLabels.Click += delegate { ClearDataLabels(); }; ToolButton(toolbar, clearLabels);
            help.SetToolTip(clearLabels, "清除全部曲线的数据标签，保留采样数据、坐标范围和暂停状态。");
            var csv = new MotorHost.UiButton { Text = "导出 CSV" }; csv.Click += delegate { Export(false); }; ToolButton(toolbar, csv);
            var png = new MotorHost.UiButton { Text = "保存图片" }; png.Click += delegate { Export(true); }; ToolButton(toolbar, png);
            expand.Text = "放大绘图区"; expand.Click += delegate { SetExpanded(!expanded); }; ToolButton(toolbar, expand);
            root.Controls.Add(toolbar, 0, 0);
            FlowLayoutPanel zoomBar = toolbar;
            scalingState.AutoSize = true; scalingState.Anchor = AnchorStyles.Left; scalingState.Margin = new Padding(4, 0, 6, 0); zoomBar.Controls.Add(scalingState);
            var restore = new MotorHost.UiButton { Text = "恢复自动" }; restore.Click += delegate { SetManualScaling(false); }; ToolButton(zoomBar, restore);
            syncX.Text = "同步 X 轴"; syncX.AutoSize = true; syncX.Checked = true;
            syncX.Anchor = AnchorStyles.Left; syncX.Margin = new Padding(0, 0, 4, 0); syncX.CheckedChanged += delegate { if (syncX.Checked) AlignXAxes(); }; zoomBar.Controls.Add(syncX);
            alignX.Text = "对齐 X 轴"; alignX.Click += delegate { AlignXAxes(); }; ToolButton(zoomBar, alignX);
            fit.Text = "适配数据"; fit.Click += delegate { FitAxes(); }; ToolButton(zoomBar, fit);
            help.SetToolTip(syncX, "勾选后各图 X 轴联动；取消勾选可分别调整每张图的时间范围。");
            help.SetToolTip(alignX, "将各图 X 轴对齐到最近操作的曲线，保留各自的 Y 轴范围。");
            help.SetToolTip(fit, "一次适配当前显示数据，保留各轴的自动/自定义状态；恢复自动或双击绘图区可恢复持续跟随。");
            viewport.Dock = DockStyle.Fill; viewport.AutoScroll = false; viewport.Margin = new Padding(0);
            stack.Dock = DockStyle.Fill; stack.ColumnCount = 1; stack.Margin = new Padding(0);
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); viewport.Controls.Add(stack); root.Controls.Add(viewport, 0, 1);
            viewport.SizeChanged += delegate { ResizePlots(); viewport.Invalidate(); };
            viewport.Paint += delegate(object sender, PaintEventArgs e) {
                if (plots[2].Samples.Length != 0) return;
                int y = EmptyPlotArt.Can.Draw(e.Graphics, viewport);
                int dpi = DisplayLayout.DpiFor(viewport);
                using (var heading = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, Paused ? "已暂停显示" : "等待接收CAN信号中", heading,
                        new Rectangle(0, y - DisplayLayout.Pixels(8, dpi), viewport.Width, DisplayLayout.Pixels(30, dpi)),
                        Color.FromArgb(58, 80, 107), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            summary.Name = "CanCurveSummary";
            summary.Dock = DockStyle.Fill; summary.TextAlign = ContentAlignment.MiddleLeft; summary.AutoEllipsis = true;
            summary.ForeColor = Color.FromArgb(103, 118, 139); summary.Margin = new Padding(3, 0, 3, 0);
            root.Controls.Add(summary, 0, 2);
            foreach (FeedbackPlot plot in plots)
            {
                plot.ViewChanged += PlotViewChanged;
                plot.AutoScaleRequested += AutoScalePlotAxis;
            }
            SetMode(MotionMode.Speed);
        }
        static void ToolButton(Control parent, Button button)
        { UiButton.ToolbarSize(button, button.Text == "放大绘图区" ? 100 : 80); button.FlatAppearance.BorderColor = UiTheme.Border; parent.Controls.Add(button); }
        internal void ApplyDisplayScale(int dpi)
        {
            root.SuspendLayout(); toolbar.SuspendLayout();
            try
            {
                foreach (Control control in toolbar.Controls)
                {
                    var button = control as UiButton;
                    if (button != null) UiButton.ResizeToolbar(button, dpi, button == expand ? 100 : 80);
                }
                windowChoice.Size = new Size(DisplayLayout.Pixels(86, dpi), pause.Height);
                windowChoice.Margin = new Padding(0, pause.Margin.Top, DisplayLayout.Pixels(4, dpi), pause.Margin.Bottom);
                root.RowStyles[2].Height = Math.Max(DisplayLayout.Pixels(20, dpi),
                    summary.Font.Height + DisplayLayout.Pixels(4, dpi));
            }
            finally { toolbar.ResumeLayout(); root.ResumeLayout(); }
        }
        public void SetProfile(MotorProfile profile) { motorProfile = profile; SetMode(mode); }
        public void SetMode(MotionMode value)
        {
            mode = value; stack.SuspendLayout(); stack.Controls.Clear(); stack.RowStyles.Clear(); stack.RowCount = 0;
            foreach (FeedbackPlot plot in plots)
            {
                plot.FirmwareMode = motorProfile.Fd ? MotionCommand.DeviceMode(mode) : -1;
                bool visible = plot.Channel == 2 || (plot.Channel == 1 && mode != MotionMode.Current) || (plot.Channel == 0 && (mode == MotionMode.Position || mode == MotionMode.Hybrid));
                if (!visible) continue;
                int row = stack.RowCount++; stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / VisiblePlotCount));
                plot.Dock = DockStyle.Fill; stack.Controls.Add(plot, 0, row);
            }
            stack.ResumeLayout(); Clear(); ResizePlots();
        }
        void ResizePlots() { stack.PerformLayout(); }
        public void SetExpanded(bool value)
        {
            expanded = value; expand.Text = value ? "恢复反馈区" : "放大绘图区";
            if (ExpandedChanged != null) ExpandedChanged(value);
            ResizePlots();
        }
        public void SetManualScaling(bool value)
        {
            if (value) RefreshPlots();
            foreach (FeedbackPlot plot in plots) { plot.EndPan(); plot.ManualZoom = value; plot.Cursor = Cursors.Default; }
            if (!value) RefreshPlots();
            UpdateSummary();
        }
        void PlotViewChanged(FeedbackPlot source, PlotZoomRegion region)
        {
            activePlot = source; DisplayEnd = source.EndSeconds;
            if (syncX.Checked && region != PlotZoomRegion.YAxis) AlignXAxes();
            ApplyAutomaticRanges(); UpdateSummary();
        }
        void AutoScalePlotAxis(FeedbackPlot source, PlotZoomRegion region)
        {
            if (region == PlotZoomRegion.PlotArea) { SetManualScaling(false); return; }
            source.View.RestoreAutomatic(region);
            if (region == PlotZoomRegion.XAxis)
            {
                if (syncX.Checked) foreach (FeedbackPlot plot in plots) plot.View.AutoX = true;
            }
            activePlot = source; ApplyAutomaticRanges(); UpdateSummary();
        }
        public void AlignXAxes()
        {
            FeedbackPlot source = activePlot != null && activePlot.Parent != null ? activePlot : plots[mode == MotionMode.Position || mode == MotionMode.Hybrid ? 0 : mode == MotionMode.Speed ? 1 : 2];
            foreach (FeedbackPlot plot in plots) { plot.View.X = source.View.X; plot.View.AutoX = source.View.AutoX; if (plot.Parent != null) plot.Invalidate(); }
            DisplayEnd = source.EndSeconds;
            ApplyAutomaticRanges(); UpdateSummary();
        }
        void SetTimeRanges()
        {
            FeedbackSample[] samples = plots[2].Samples;
            double latest = samples.Length == 0 ? 0 : samples[samples.Length - 1].Seconds;
            DisplayEnd = Math.Max(WindowSeconds, latest);
            foreach (FeedbackPlot plot in plots) { plot.EndPan(); plot.View.X = new PlotAxisRange(DisplayEnd - WindowSeconds, DisplayEnd); }
        }
        public void FitAxes()
        {
            SetTimeRanges();
            foreach (FeedbackPlot plot in plots) { plot.View.Y = plot.AutomaticYRange(); if (plot.Parent != null) plot.Invalidate(); }
        }
        protected override void OnHandleCreated(EventArgs e)
        { base.OnHandleCreated(e); if (!filterInstalled) { Application.AddMessageFilter(this); filterInstalled = true; } }
        protected override void OnHandleDestroyed(EventArgs e)
        { if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled = false; } base.OnHandleDestroyed(e); }
        public bool PreFilterMessage(ref Message message)
        {
            // Route hover-wheel input without taking focus from a reference textbox.
            if (message.Msg != 0x020A || !Visible || !IsHandleCreated) return false;
            Form form = FindForm();
            Control recipient = Control.FromChildHandle(message.HWnd);
            if (form == null || !form.Enabled || recipient == null || recipient.FindForm() != form) return false;
            long location = message.LParam.ToInt64();
            var point = new Point(unchecked((short)(location & 0xFFFF)), unchecked((short)((location >> 16) & 0xFFFF)));
            if (!viewport.RectangleToScreen(viewport.ClientRectangle).Contains(point)) return false;
            int delta = unchecked((short)((message.WParam.ToInt64() >> 16) & 0xFFFF));
            foreach (FeedbackPlot plot in plots)
                if (plot.Parent != null && plot.Visible && plot.ZoomAt(plot.PointToClient(point), delta)) return true;
            return false;
        }
        public void AddFeedback(double receivedSeconds, Feedback feedback)
        {
            int expected = motorProfile.Fd ? MotionCommand.DeviceMode(mode) : -1;
            if (feedback.Profile == motorProfile && feedback.Mode == expected && History.Add(receivedSeconds, feedback)) dirty = true;
        }
        public void ClearDataLabels()
        { foreach (FeedbackPlot plot in plots) plot.ClearSelections(); }
        public void Clear()
        {
            History.Clear(); Paused = false; pause.Text = "暂停显示"; windows.Enabled = true; activePlot = null;
            foreach (FeedbackPlot plot in plots) { plot.EndPan(); plot.Samples = new FeedbackSample[0]; plot.View.X = new PlotAxisRange(0, WindowSeconds); }
            DisplayEnd = WindowSeconds; dirty = true; RefreshPlots();
        }
        public void SetPaused(bool value)
        {
            if (value == Paused) return;
            if (value) RefreshPlots();
            Paused = value; viewport.Invalidate(); pause.Text = value ? "继续显示" : "暂停显示"; windows.Enabled = !value;
            if (!value) { dirty = true; RefreshPlots(); } else UpdateSummary();
        }
        public void RefreshPlots()
        {
            if (!Paused && dirty)
            {
                FeedbackSample[] samples = History.Snapshot(0, History.LatestSeconds);
                foreach (FeedbackPlot plot in plots)
                {
                    plot.Samples = samples;
                    if (plot.Parent != null) plot.Invalidate();
                }
                stack.Visible = samples.Length > 0;
                if (samples.Length == 0) viewport.Invalidate();
                dirty = false;
            }
            ApplyAutomaticRanges();
            UpdateSummary();
        }
        void ApplyAutomaticRanges()
        {
            foreach (FeedbackPlot plot in plots)
            {
                if (plot.View.AutoX)
                {
                    double latest = 0;
                    foreach (FeedbackSample sample in plot.Samples) if (sample.Mode == plot.FirmwareMode) latest = Math.Max(latest, sample.Seconds);
                    double end = Math.Max(WindowSeconds, latest);
                    plot.View.X = new PlotAxisRange(end - WindowSeconds, end);
                }
                if (plot.View.AutoY) plot.View.Y = plot.AutomaticYRange();
                if (plot.Parent != null) plot.Invalidate();
            }
            DisplayEnd = activePlot != null ? activePlot.EndSeconds : plots[2].EndSeconds;
        }
        void UpdateSummary()
        {
            bool automatic = false, custom = false;
            foreach (FeedbackPlot plot in plots) if (plot.Parent != null)
            { automatic |= plot.View.AutoX || plot.View.AutoY; custom |= !plot.View.AutoX || !plot.View.AutoY; }
            scalingState.Text = !custom ? "自动缩放" : automatic ? "部分自动" : "自定义范围";
            summary.Text = (Paused ? "已暂停显示，仍在采集" : "实时反馈") + "  ·  " + scalingState.Text + "  ·  滚轮缩放 / 双击恢复自动  ·  缓存 " + History.Count + " 点 / 最多 120 秒";
        }
        public void SaveCsv(string path)
        { using (var writer = new StreamWriter(path, false, new UTF8Encoding(true))) History.WriteCsv(writer); }
        public void SaveImage(string path)
        {
            RefreshPlots();
            using (var bitmap = new Bitmap(1200, 44 + VisiblePlotCount * 260))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White);
                graphics.DrawString(motorProfile.Name + " · " + (mode == MotionMode.Hybrid ? "力位混合" : mode == MotionMode.Position ? "位置" : mode == MotionMode.Speed ? "速度" : "电流") + "模式反馈 · 时间 (s) · " + scalingState.Text + (Paused ? " · 暂停画面" : ""), Font, Brushes.Black, 18, 12);
                int row = 0;
                foreach (FeedbackPlot plot in plots) if (plot.Parent != null)
                    plot.Render(graphics, new Rectangle(0, 44 + row++ * 260, 1200, 260));
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        void Export(bool image)
        {
            if ((image ? DisplayCount : History.Count) == 0) { MessageBox.Show(this, "暂无可导出的反馈数据。", "反馈曲线"); return; }
            using (var dialog = new SaveFileDialog { Filter = image ? "PNG 图片|*.png" : "CSV 数据|*.csv", FileName = "CAN_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + (image ? ".png" : ".csv") })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { if (image) SaveImage(dialog.FileName); else SaveCsv(dialog.FileName); }
                catch (Exception ex) { MessageBox.Show(this, "导出失败：" + ex.Message, "反馈曲线"); }
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled = false; }
                help.Dispose(); foreach (FeedbackPlot plot in plots) if (plot.Parent == null) plot.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
