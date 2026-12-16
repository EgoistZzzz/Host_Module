using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MotorHost.Usart
{
    public sealed partial class UsartView
    {
        internal const string CaptureDragFormat = "MotorHost.StagedUsartCapture";
        readonly ListBox stagedCaptures = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false,
            Name = "StagedUsartCaptures", BorderStyle = BorderStyle.FixedSingle };
        bool savingSnapshot;
        Task snapshotOperation = Task.FromResult(0);
        string lastStagedRecording;
        Form stagedPreview;
        Task previewShutdown = Task.FromResult(0);
        Button deleteCapture;
        bool deletingCapture;

        string StagingDirectory { get { return Path.Combine(ResultDirectory, "staged"); } }
        internal CsvRecorder StartMeterCsv(int mode)
        {
            var name = Path.GetFileNameWithoutExtension(StagedUsartCapture.NewPath(StagingDirectory, true));
            string channels = mode == 2 ? "CH0=Nm" : "CH0=Nm\r\nCH1=rpm\r\nCH2=kW";
            return new CsvRecorder(Path.Combine(StagingDirectory, name + "_扭矩仪" + mode + ".csv"),
                "source=torque_meter\r\nmode=" + mode + "\r\n" + channels, false, mode == 2 ? 1 : 3);
        }

        internal void ShowMeterCsv(string path)
        {
            if (!closing && !IsDisposed) ReloadStagedCaptures(path);
        }

        sealed class CaptureItem
        {
            internal readonly string FilePath;
            internal CaptureItem(string path) { FilePath = path; }
            public override string ToString() { return Path.GetFileName(FilePath); }
        }

        Control BuildStagingPanel()
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 4, 12, 6),
                RowCount = 4, ColumnCount = 1, Margin = new Padding(0, 6, 0, 0) };
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
            var heading = Heading("暂存文件");
            heading.Dock = DockStyle.Fill; heading.Margin = new Padding(0, 2, 0, 1);
            heading.TextAlign = ContentAlignment.MiddleLeft;
            pane.Controls.Add(heading, 0, 0);
            pane.Controls.Add(new Label { Text = "拖入 BIN / CSV / MAT，选中后点回放", Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 0, 1);
            pane.Controls.Add(stagedCaptures, 0, 2);
            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            for (int i = 0; i < 3; i++) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            AddRecordAction(actions, 0, "回放", delegate { PreviewStagedCapture(stagedCaptures.SelectedItem as CaptureItem); });
            AddRecordAction(actions, 1, "另存到本机", async delegate { await ExportStagedCapture(stagedCaptures.SelectedItem as CaptureItem); });
            deleteCapture = AddRecordAction(actions, 2, "删除暂存", async delegate {
                var item = stagedCaptures.SelectedItem as CaptureItem;
                if (item == null || deletingCapture || closing) return;
                if (MessageBox.Show(FindForm(), "删除选中的暂存文件？\n\n" + item, "删除暂存",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    await DeleteStagedCapture(item.FilePath);
            });
            deleteCapture.Name = "DeleteStagedUsartCapture";
            deleteCapture.Enabled = false;
            stagedCaptures.SelectedIndexChanged += delegate { deleteCapture.Enabled = !deletingCapture && stagedCaptures.SelectedIndex >= 0; };
            pane.Controls.Add(actions, 0, 3);
            foreach (Control target in pane.Controls.Cast<Control>().Concat(new Control[] { pane }))
            {
                target.AllowDrop = true;
                target.DragEnter += delegate(object sender, DragEventArgs e) {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    e.Effect = files != null && files.Length > 0 && files.All(StagedUsartCapture.IsSupported)
                        ? DragDropEffects.Copy : DragDropEffects.None;
                };
                target.DragDrop += async delegate(object sender, DragEventArgs e) {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null || !files.All(StagedUsartCapture.IsSupported)) return;
                    string first = null;
                    try
                    {
                        Directory.CreateDirectory(StagingDirectory);
                        foreach (string file in files)
                        {
                            string copy = Path.Combine(StagingDirectory, "导入_" + Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + Path.GetFileName(file));
                            await Task.Run(() => StagedUsartCapture.ExportCopy(file, copy));
                            if (first == null) first = copy;
                        }
                    }
                    catch (Exception ex) { if (!closing) ShowError(ex); }
                    finally { if (!closing && !IsDisposed) ReloadStagedCaptures(first); }
                };
            }
            stagedCaptures.DoubleClick += delegate { PreviewStagedCapture(stagedCaptures.SelectedItem as CaptureItem); };
            Point dragStart = Point.Empty;
            CaptureItem dragItem = null;
            stagedCaptures.MouseDown += delegate(object sender, MouseEventArgs e) {
                int row = stagedCaptures.IndexFromPoint(e.Location);
                dragItem = e.Button == MouseButtons.Left && row != ListBox.NoMatches ? (CaptureItem)stagedCaptures.Items[row] : null;
                dragStart = e.Location;
            };
            stagedCaptures.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (dragItem == null || e.Button != MouseButtons.Left) return;
                Size size = SystemInformation.DragSize;
                if (Math.Abs(e.X - dragStart.X) < size.Width / 2 && Math.Abs(e.Y - dragStart.Y) < size.Height / 2) return;
                var data = new DataObject();
                data.SetData(CaptureDragFormat, false, dragItem.FilePath);
                dragItem = null;
                stagedCaptures.DoDragDrop(data, DragDropEffects.Copy);
            };
            stagedCaptures.MouseUp += delegate { dragItem = null; };
            tabs.AllowDrop = true;
            tabs.DragOver += delegate(object sender, DragEventArgs e) {
                e.Effect = MatchStagedDrop(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
            };
            tabs.DragDrop += delegate(object sender, DragEventArgs e) { PreviewStagedCapture(MatchStagedDrop(e)); };
            ReloadStagedCaptures(null);
            return pane;
        }

        CaptureItem MatchStagedDrop(DragEventArgs e)
        {
            if (!tabs.IsHandleCreated || tabs.TabCount == 0 || !tabs.GetTabRect(0).Contains(tabs.PointToClient(new Point(e.X, e.Y))))
                return null;
            string path = e.Data.GetData(CaptureDragFormat, false) as string;
            return path == null ? null : stagedCaptures.Items.Cast<CaptureItem>().FirstOrDefault(x =>
                string.Equals(x.FilePath, path, StringComparison.OrdinalIgnoreCase));
        }

        void ReloadStagedCaptures(string selectedPath)
        {
            try
            {
                if (!Directory.Exists(StagingDirectory)) return;
                var previous = stagedCaptures.SelectedItem as CaptureItem;
                if (selectedPath == null && previous != null) selectedPath = previous.FilePath;
                var paths = Directory.EnumerateFiles(StagingDirectory, "缓存_*.csv")
                    .Concat(Directory.EnumerateFiles(StagingDirectory, "录波_*.*")
                        .Where(path => (StagedUsartCapture.IsBinary(path) || Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)) &&
                            StagedUsartCapture.IsCompleteRecording(path)))
                    .Concat(Directory.EnumerateFiles(StagingDirectory, "导入_*.*").Where(StagedUsartCapture.IsSupported))
                    .OrderByDescending(File.GetCreationTimeUtc).ToArray();
                stagedCaptures.BeginUpdate();
                try
                {
                    stagedCaptures.Items.Clear();
                    foreach (string path in paths)
                    {
                        int index = stagedCaptures.Items.Add(new CaptureItem(path));
                        if (string.Equals(path, selectedPath, StringComparison.OrdinalIgnoreCase)) stagedCaptures.SelectedIndex = index;
                    }
                    if (stagedCaptures.SelectedIndex < 0 && stagedCaptures.Items.Count > 0) stagedCaptures.SelectedIndex = 0;
                }
                finally { stagedCaptures.EndUpdate(); }
            }
            catch (IOException ex) { Log("暂存目录读取失败：" + ex.Message); }
            catch (UnauthorizedAccessException ex) { Log("暂存目录读取失败：" + ex.Message); }
        }

        void CheckStagedRecording(ReceiverStats stats)
        {
            string path = stats.RecordingPath;
            if (stats.Recording || string.IsNullOrEmpty(path) || path == lastStagedRecording ||
                !string.Equals(Path.GetDirectoryName(path), StagingDirectory, StringComparison.OrdinalIgnoreCase) ||
                !StagedUsartCapture.IsCompleteRecording(path)) return;
            lastStagedRecording = path;
            ReloadStagedCaptures(path);
        }

        internal async Task DeleteStagedCapture(string path)
        {
            if (deletingCapture || closing) return;
            deletingCapture = true;
            deleteCapture.Enabled = false;
            try
            {
                if (stagedPreview != null && string.Equals(stagedPreview.Tag as string, path, StringComparison.OrdinalIgnoreCase))
                    stagedPreview.Close();
                await previewShutdown;
                await Task.Run(delegate { StagedUsartCapture.Delete(StagingDirectory, path); });
                if (!closing && !IsDisposed) Log("已删除暂存：" + Path.GetFileName(path));
            }
            catch (Exception ex) { if (!closing && !IsDisposed) ShowError(ex); }
            finally
            {
                deletingCapture = false;
                if (!closing && !IsDisposed)
                {
                    ReloadStagedCaptures(null);
                    deleteCapture.Enabled = stagedCaptures.SelectedIndex >= 0;
                }
            }
        }

        async Task StageCache()
        {
            if (closing || savingSnapshot) return;
            savingSnapshot = true;
            try
            {
                var selected = SelectedSources();
                if (!Array.Exists(selected, x => x)) { MessageBox.Show(FindForm(), "请在接收与记录中选择至少一个来源。"); return; }
                var data = Curves.CaptureHost(selected);
                Task<string> save = Task.Run(delegate {
                    double offset = 0;
                    if (selected[0]) Receiver.CaptureSerial(data, out offset);
                    return CaptureGroup.Save(StagedUsartCapture.NewPath(StagingDirectory, false), data, offset);
                });
                snapshotOperation = save;
                string path = await save;
                if (closing || IsDisposed) return;
                if (path == null) { MessageBox.Show(FindForm(), "采样缓存为空。"); return; }
                ReloadStagedCaptures(path);
                ShowRecordingTab();
                Log("已暂存缓存：" + Path.GetFileName(path));
            }
            catch (Exception ex) { if (!closing && !IsDisposed) ShowError(ex); }
            finally { savingSnapshot = false; }
        }

        async Task ExportStagedCapture(CaptureItem item)
        {
            if (item == null) return;
            bool mat = Path.GetExtension(item.FilePath).Equals(".mat", StringComparison.OrdinalIgnoreCase);
            if (!mat && !StagedUsartCapture.IsBinary(item.FilePath)) { await SaveCsvCapture(item.FilePath, false); return; }
            using (var dialog = new SaveFileDialog {
                FileName = Path.GetFileName(item.FilePath), DefaultExt = mat ? "mat" : "bin",
                Filter = mat ? "MATLAB 数据|*.mat" : "原始录波|*.bin", OverwritePrompt = false
            })
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    string destination = dialog.FileName;
                    await Task.Run(delegate { StagedUsartCapture.ExportCopy(item.FilePath, destination); });
                    if (!IsDisposed) Log("已保存：" + destination);
                }
                catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            }
        }

        async Task SaveCsvCapture(string input, bool convertOnly)
        {
            const string formats = "MATLAB 数据|*.mat|JustFloat 二进制|*.bin";
            using (var dialog = new SaveFileDialog {
                FileName = Path.GetFileNameWithoutExtension(input),
                Filter = convertOnly ? formats : "采样 CSV|*.csv|" + formats,
                OverwritePrompt = false
            })
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                double configuredRate = (double)sampleRate.Value;
                try
                {
                    string output = dialog.FileName;
                    await Task.Run(delegate
                    {
                        if (Path.GetExtension(output).Equals(".csv", StringComparison.OrdinalIgnoreCase) && !convertOnly)
                            StagedUsartCapture.ExportCopy(input, output);
                        else CaptureConversion.ConvertCsv(input, output, configuredRate);
                    });
                    if (!IsDisposed) Log("已保存：" + output);
                }
                catch (Exception ex) { if (!IsDisposed) ShowError(ex); }
            }
        }

        void PreviewStagedCapture(CaptureItem item)
        {
            if (item == null || closing) return;
            if (stagedPreview != null) stagedPreview.Close();
            var previewReceiver = new Receiver();
            var scope = new CurveView(previewReceiver);
            var form = new Form { Text = "文件回放 · " + item, Tag = item.FilePath, Size = new Size(1040, 650), StartPosition = FormStartPosition.CenterParent,
                Font = Font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96), ShowInTaskbar = false };
            var note = new Label { Text = "正在读取暂存文件…", Dock = DockStyle.Bottom, Height = 28,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true };
            form.Controls.Add(scope);
            form.Controls.Add(note);
            var refresh = new Timer { Interval = 100 };
            refresh.Tick += delegate {
                ReceiverStats stats;
                if (!previewReceiver.TryStats(out stats) || stats.Running) return;
                refresh.Stop();
                if (stats.Error != null || stats.Channels == 0)
                {
                    note.Text = stats.Error ?? "暂存文件里没有可显示的采样。";
                    return;
                }
                PlotWindow plot = scope.BindChannel(new ScopeChannel(0), null, new Point(12, 12));
                for (int i = 1; i < Math.Min(3, stats.Channels); i++)
                    scope.BindChannel(new ScopeChannel(i), plot, Point.Empty);
                double start = previewReceiver.FirstCachedTime, end = previewReceiver.Latest;
                plot.Chart.View.X = new PlotAxisRange(start, Math.Max(start + .000001, end));
                plot.Chart.FollowTime = false;
                plot.Chart.FitValues = true;
                scope.RefreshData(true);
                string legend = "";
                for (int i = 1; i < CaptureGroup.Names.Length; i++)
                    if (item.FilePath.EndsWith("_" + CaptureGroup.Names[i] + ".csv")) {
                        var names = CaptureGroup.Columns[i];
                        for (int j = 0; j < names.Length; j++) legend += "CH" + j + " " + names[j] + "   ";
                    }
                note.Text = legend + stats.Cached.ToString("N0") + " 组 · 可拖入其他通道" +
                    (stats.Evicted > 0 ? " · 当前显示录波末尾，完整文件可另存" : "");
            };
            form.FormClosed += delegate {
                refresh.Dispose();
                if (stagedPreview == form) stagedPreview = null;
                previewShutdown = Task.Run(delegate { previewReceiver.Dispose(); });
            };
            try
            {
                previewReceiver.StartCapturePreview(item.FilePath, StagedUsartCapture.NominalRate(item.FilePath, (double)sampleRate.Value), (int)cacheSeconds.Value);
                form.Show(FindForm());
                stagedPreview = form;
                refresh.Start();
            }
            catch (Exception ex) { refresh.Dispose(); form.Dispose(); previewReceiver.Dispose(); ShowError(ex); }
        }
    }
}
