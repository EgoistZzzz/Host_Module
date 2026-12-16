using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Windows.Forms;

namespace MotorHost.Usart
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
            string[] names = { "接收字节", "有效帧", "有效采样数", "通道数", "无效帧", "丢弃字节", "非有限数值",
                "串口异常", "串口溢出", "帧错误", "奇偶校验错误", "缓存帧数", s.RecordingPath != null && StagedUsartCapture.IsBinary(s.RecordingPath) ? "录波丢弃字节" : "录波丢帧数",
                "TIMER 校正帧数", "TIMER 回退帧数", "逻辑采样数", "UART 停止位错误", "UART 假起始" };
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
            Maximum = SignalHistory.MaximumRetentionSeconds, Value = SignalHistory.DefaultRetentionSeconds, Width = 78
        };
        readonly CheckBox[] captureSources = new CheckBox[CaptureGroup.Names.Length];
        bool[] SelectedSources()
        { return Array.ConvertAll(captureSources, box => box.Checked); }

        Control BuildRecordingPage()
        {
            recordingLayout.Name = "RecordingLayout"; recordingLayout.Dock = DockStyle.Fill; recordingLayout.ColumnCount = 2; recordingLayout.RowCount = 2;
            recordingLayout.Padding = new Padding(8); recordingLayout.BackColor = Color.FromArgb(244, 247, 251);
            recordingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57)); recordingLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            recordingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
            recordingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
            recordingLayout.Controls.Add(receiveStatistics, 0, 0);
            recordingLayout.Controls.Add(BuildStagingPanel(), 0, 1);
            var files = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, BackColor = Color.White,
                Padding = new Padding(16), Margin = new Padding(10, 0, 0, 0) };
            files.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 28, 54, 30, 64, 124, 42, 42, 42 }) files.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            files.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            files.Controls.Add(Heading("录波与文件"), 0, 2);
            recordStatus.Dock = DockStyle.Fill; recordStatus.AutoSize = false; recordStatus.AutoEllipsis = true; recordStatus.Margin = Padding.Empty;
            recordStatus.ForeColor = Color.FromArgb(80, 102, 126); files.Controls.Add(recordStatus, 0, 3);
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
            files.Controls.Add(actions, 0, 4);
            var timeBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            timeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132)); timeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var timeButton = new MotorHost.UiButton { Text = "时间轴设置", Dock = DockStyle.Fill, Margin = new Padding(3) };
            timeButton.Click += delegate { EditTimeAxis(); }; timeBar.Controls.Add(timeButton, 0, 0); timeBar.Controls.Add(timeSettingsNote, 1, 0);
            UpdateTimeSettingsNote(); files.Controls.Add(timeBar, 0, 5);
            var baudBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            baudBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130)); baudBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var baudButton = new MotorHost.UiButton { Text = "波特率校正", Name = "BaudCorrectionSettings", Dock = DockStyle.Fill, Margin = new Padding(3) };
            baudButton.Click += delegate { EditBaudCorrection(); }; baudBar.Controls.Add(baudButton, 0, 0); baudBar.Controls.Add(baudSettingsNote, 1, 0);
            UpdateBaudSettingsNote(); files.Controls.Add(baudBar, 0, 6);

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
            files.Controls.Add(cacheBar, 0, 7);
            files.Controls.Add(Heading("暂存与录波来源（按来源分文件）"), 0, 0);
            var choices = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            for (int i = 0; i < 2; i++) {
                choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                choices.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            }
            for (int i = 0; i < captureSources.Length; i++) {
                captureSources[i] = new CheckBox { Name = "CaptureSource" + i, Text = CaptureGroup.Names[i],
                    Checked = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
                choices.Controls.Add(captureSources[i], i % 2, i / 2);
            }
            files.Controls.Add(choices, 0, 1);
            files.Controls.Add(BuildConnectionNotes(), 0, 8); recordingLayout.Controls.Add(files, 1, 0);
            recordingLayout.SetRowSpan(files, 2);
            return recordingLayout;
        }
        Control BuildConnectionNotes()
        {
            var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
            var assembly = typeof(UsartView).Assembly;
            var logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "扭矩酱" };
            // Read the original PNG frame directly. Framework Icon.ToBitmap can misread compressed ICO entries.
            using (var reader = new BinaryReader(assembly.GetManifestResourceStream("MotorHost.Torque.ico"))) {
                reader.BaseStream.Position = 4;
                int count = reader.ReadUInt16();
                for (int i = 0; i < count; i++) {
                    reader.BaseStream.Position = 6 + 16 * i;
                    if (reader.ReadUInt16() != 0) continue; // ICO encodes 256 x 256 as two zero bytes.
                    reader.BaseStream.Position += 6;
                    int length = reader.ReadInt32();
                    reader.BaseStream.Position = reader.ReadUInt32();
                    using (var png = new MemoryStream(reader.ReadBytes(length)))
                    using (var original = Image.FromStream(png))
                        logo.Image = new Bitmap(original);
                    break;
                }
            }
            if (logo.Image == null) throw new InvalidDataException("Torque.ico 缺少 256 像素图标");
            logo.Disposed += delegate { logo.Image.Dispose(); };
            var version = new Label { Text = "扭矩酱  v" + assembly.GetName().Version.ToString(3),
                ForeColor = Color.FromArgb(42, 61, 84), TextAlign = ContentAlignment.MiddleCenter };
            var date = new Label { Text = "最后更新  " + MotorHost.Program.LastUpdated,
                ForeColor = modeNote.ForeColor, TextAlign = ContentAlignment.MiddleCenter };
            panel.Controls.AddRange(new Control[] { modeNote, logo, version, date });
            EventHandler arrange = delegate {
                float scale = MotorHost.DisplayLayout.DpiFor(panel) / 96f;
                int gap = (int)(10 * scale), width = panel.Width;
                int side = Math.Max(version.PreferredWidth, date.PreferredWidth) + gap;
                bool stack = width < side + gap + (int)(218 * scale);
                if (stack || panel.VerticalScroll.Visible) width = Math.Max(1, width - SystemInformation.VerticalScrollBarWidth);
                int column = stack ? width : Math.Max(side, width * 43 / 100);
                modeNote.MaximumSize = new Size(Math.Max(1, stack ? width : width - column - gap), 0);
                var origin = panel.AutoScrollPosition;
                modeNote.Location = origin;
                int x = origin.X + width - column, y = origin.Y + (stack ? modeNote.PreferredHeight + gap : 0);
                int line = Math.Max(version.PreferredHeight, date.PreferredHeight) + gap / 3;
                int size = Math.Min(column, Math.Min((int)(168 * scale),
                    Math.Max((int)(96 * scale), panel.Height - 2 * line - gap)));
                logo.SetBounds(x + (column - size) / 2, y, size, size);
                version.SetBounds(x, y + size + gap / 2, column, line);
                date.SetBounds(x, version.Bottom, column, line);
            };
            panel.SizeChanged += delegate { arrange(panel, EventArgs.Empty); panel.PerformLayout(); };
            modeNote.TextChanged += arrange;
            panel.FontChanged += arrange;
            return panel;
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
