using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Windows.Forms;

namespace PhaseCurrentHost
{
    internal sealed class ReceiveStatistics : Control
    {
        ReceiverStats stats;
        readonly Font heading = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        internal ReceiveStatistics()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill; BackColor = Color.White; Name = "ReceiveStatistics";
        }
        internal void UpdateStatus(ReceiverStats value) { stats = value; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (stats == null) return;
            float scale = MotorHost.DisplayLayout.DpiFor(this) / 96f; int pad = (int)(16 * scale), rowHeight = (int)(29 * scale);
            var s = stats; var g = e.Graphics;
            TextRenderer.DrawText(g, "接收统计 · " + s.TimeAxis, heading, new Rectangle(pad, pad, Width - pad * 2, (int)(28 * scale)), Color.FromArgb(42, 61, 84), TextFormatFlags.EndEllipsis);
            var sourceBounds = new Rectangle(pad, pad + (int)(33 * scale), Width - pad * 2, (int)(57 * scale));
            TextRenderer.DrawText(g, s.State + "\n" + s.Source + "\n" + s.ValidationStatus, Font, sourceBounds,
                s.Error == null ? Color.FromArgb(83, 104, 126) : Color.Firebrick,
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            string[] names = { "接收字节", "有效帧", "有效采样组", "已识别通道", "无效帧", "丢弃字节", "非有限数值",
                "串口异常", "串口溢出", "帧错误", "奇偶校验错", "缓存采样组", s.RecordingPath != null && StagedUsartCapture.IsBinary(s.RecordingPath) ? "录波丢弃字节" : "录波丢弃组",
                "TIMER 校正组", "TIMER 回退组", "逻辑采样数", "UART 停止位错", "UART 假起始" };
            long[] values = { s.Bytes, s.Blocks, s.Samples, s.Channels, s.InvalidPayloads, s.Discarded, s.Nonfinite,
                s.SerialErrors, s.SerialOverruns, s.SerialFrameErrors, s.SerialParityErrors, s.Cached, s.RecordDropped,
                s.TimerCorrected, s.TimerFallback, s.LogicSamples, s.UartFramingErrors, s.UartFalseStarts };
            int count = s.LogicInput ? names.Length : 15, rows = (count + 1) / 2;
            int columnWidth = (Width - pad * 2 - (int)(20 * scale)) / 2, top = pad + (int)(100 * scale);
            rowHeight = Math.Max((int)(14 * scale), Math.Min(rowHeight, (Height - top - pad / 2) / rows));
            for (int i = 0; i < count; i++) {
                int column = i / rows, y = top + (i % rows) * rowHeight, x = pad + column * (columnWidth + (int)(20 * scale));
                var bounds = new Rectangle(x, y, columnWidth, rowHeight);
                using (var edge = new Pen(Color.FromArgb(235, 240, 246))) g.DrawLine(edge, bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom);
                TextRenderer.DrawText(g, names[i], Font, bounds, Color.FromArgb(104, 119, 139), TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                TextRenderer.DrawText(g, values[i].ToString("N0", CultureInfo.InvariantCulture), Font, bounds,
                    Color.FromArgb(41, 65, 91), TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            }
        }
        protected override void Dispose(bool disposing) { if (disposing) heading.Dispose(); base.Dispose(disposing); }
    }

    public sealed partial class UsartView
    {
        readonly ReceiveStatistics receiveStatistics = new ReceiveStatistics();
        readonly TableLayoutPanel recordingLayout = new TableLayoutPanel();
        readonly NumericUpDown cacheSeconds = new NumericUpDown {
            Name = "UsartCacheSeconds", AccessibleName = "缓存时长（秒）", Minimum = 1,
            Maximum = CurrentHistory.MaximumRetentionSeconds, Value = CurrentHistory.DefaultRetentionSeconds, Width = 78
        };
        Control BuildRecordingPage()
        {
            recordingLayout.Name = "RecordingLayout"; recordingLayout.Dock = DockStyle.Fill; recordingLayout.ColumnCount = 2; recordingLayout.RowCount = 2;
            recordingLayout.Padding = new Padding(8); recordingLayout.BackColor = Color.FromArgb(244, 247, 251);
            recordingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57)); recordingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            recordingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
            recordingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
            recordingLayout.Controls.Add(receiveStatistics, 0, 0);
            recordingLayout.Controls.Add(BuildStagingPanel(), 0, 1);
            var files = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, BackColor = Color.White,
                Padding = new Padding(16), Margin = new Padding(10, 0, 0, 0) };
            files.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 30, 64, 124, 42, 42, 42, 33 }) files.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            files.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            files.Controls.Add(Heading("录波与文件"), 0, 0);
            recordStatus.Dock = DockStyle.Fill; recordStatus.AutoSize = false; recordStatus.AutoEllipsis = true; recordStatus.Margin = Padding.Empty;
            recordStatus.ForeColor = Color.FromArgb(80, 102, 126); files.Controls.Add(recordStatus, 0, 1);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 2, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            for (int i = 0; i < 3; i++) actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            AddRecordAction(actions, 0, "打开记录目录", delegate { Directory.CreateDirectory(ResultDirectory); Process.Start("explorer.exe", ResultDirectory); });
            AddRecordAction(actions, 1, "打开日志目录", delegate {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"); Directory.CreateDirectory(dir); Process.Start("explorer.exe", dir);
            });
            AddRecordAction(actions, 2, "录波格式转换…", async delegate { await ConvertRecording(); });
            AddRecordAction(actions, 3, "暂存缓存 CSV", async delegate { await StageCache(); });
            AddRecordAction(actions, 4, "接收验证报告", delegate { ExportVerificationReport(); });
            AddRecordAction(actions, 5, "清空采样缓存", delegate { Curves.Clear(); });
            files.Controls.Add(actions, 0, 2);
            var timeBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            timeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132)); timeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var timeButton = new MotorHost.UiButton { Text = "时间轴设置", Dock = DockStyle.Fill, Margin = new Padding(3) };
            timeButton.Click += delegate { EditTimeAxis(); }; timeBar.Controls.Add(timeButton, 0, 0); timeBar.Controls.Add(timeSettingsNote, 1, 0);
            UpdateTimeSettingsNote(); files.Controls.Add(timeBar, 0, 3);
            var baudBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            baudBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130)); baudBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var baudButton = new MotorHost.UiButton { Text = "波特率校正", Name = "BaudCorrectionSettings", Dock = DockStyle.Fill, Margin = new Padding(3) };
            baudButton.Click += delegate { EditBaudCorrection(); }; baudBar.Controls.Add(baudButton, 0, 0); baudBar.Controls.Add(baudSettingsNote, 1, 0);
            UpdateBaudSettingsNote(); files.Controls.Add(baudBar, 0, 4);

            var cacheBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            cacheBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            cacheBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            cacheBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            cacheBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            cacheBar.Controls.Add(new Label { Text = "缓存时长 (s)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            var cacheField = MotorHost.MainForm.NumberField(cacheSeconds);
            cacheField.Dock = DockStyle.Fill; cacheField.Margin = new Padding(3, 6, 3, 6);
            cacheBar.Controls.Add(cacheField, 1, 0);
            cacheBar.Controls.Add(new Label { Text = "下次连接生效", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = MotorHost.UiTheme.Muted }, 2, 0);
            files.Controls.Add(cacheBar, 0, 5);
            files.Controls.Add(Heading("连接说明"), 0, 6);
            modeNote.AutoSize = false; modeNote.MaximumSize = Size.Empty; modeNote.Margin = Padding.Empty; modeNote.Dock = DockStyle.Fill;
            files.Controls.Add(modeNote, 0, 7); recordingLayout.Controls.Add(files, 1, 0);
            recordingLayout.SetRowSpan(files, 2);
            return recordingLayout;
        }
        static Button AddRecordAction(TableLayoutPanel root, int index, string text, EventHandler action)
        {
            var button = new MotorHost.UiButton { Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(247, 249, 253), ForeColor = Color.FromArgb(57, 79, 106), Margin = new Padding(3) };
            button.FlatAppearance.BorderColor = Color.FromArgb(218, 227, 238); button.Click += action;
            root.Controls.Add(button, index % root.ColumnCount, index / root.ColumnCount);
            return button;
        }
    }
}
