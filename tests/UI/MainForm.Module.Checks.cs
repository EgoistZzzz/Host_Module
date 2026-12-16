using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using MotorHost.Usart;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        static void ModuleCheck(bool value, string reason)
        { if (!value) throw new Exception(reason); }

        void CheckUsartLayout()
        {
            var bar = usart.ConnectionBar;
            ModuleCheck(bar.Visible && bar.Parent.Name == "ConnectionHub" && Contains(bar) && !usart.Contains(bar), "USART 连接栏未全局显示");
            foreach (Control item in bar.Controls)
                ModuleCheck(!item.Visible || bar.ClientRectangle.Contains(item.Bounds), "顶部 USART 控件被裁切：" + item.Text +
                    item.Bounds + " / " + bar.ClientSize + " / " + ((TableLayoutPanel)bar.Parent.Parent).RowStyles[0].Height);
            ModuleCheck(globalStop.Visible && globalStop.Parent.ClientRectangle.Contains(globalStop.Bounds) &&
                bar.PointToScreen(new Point(0, bar.Height)).Y <= workspace.PointToScreen(Point.Empty).Y, "顶部停止或连接控件超出连接区");
            foreach (var window in usart.Curves.Windows)
                ModuleCheck(usart.Curves.Canvas.ClientRectangle.Contains(window.Bounds) && window.Chart.Height >= 70 &&
                    window.Chart.Width >= 235, "USART 图窗被裁切：" + window.Bounds);
        }

        static void RaiseGesture(Control surface, string method, EventArgs args)
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(Control).GetMethod(method, flags).Invoke(surface, new object[] { args });
        }

        void DropForSmoke(int channel, Control targetSurface, Point where)
        { DropSignalForSmoke(new ScopeChannel(channel), targetSurface, where); }

        void DropSignalForSmoke(ScopeChannel key, Control targetSurface, Point where)
        {
            var data = usart.Curves.BeginChannelDrag(key);
            var screen = targetSurface.PointToScreen(where);
            var args = new DragEventArgs(data, 1, screen.X, screen.Y, DragDropEffects.Copy, DragDropEffects.None);
            ModuleCheck(targetSurface.AllowDrop && data != null, "未识别的拖放源或目标");
            RaiseGesture(targetSurface, "OnDragEnter", args);
            RaiseGesture(targetSurface, "OnDragOver", args);
            ModuleCheck(args.Effect == DragDropEffects.Copy, "未接受拖放预览");
            RaiseGesture(targetSurface, "OnDragDrop", args);
            ModuleCheck(args.Effect == DragDropEffects.Copy, "通道落点未接受");
        }

        static void MoveForSmoke(Control surface, Point startPoint, Size movement)
        {
            var end = startPoint + movement;
            RaiseGesture(surface, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, startPoint.X, startPoint.Y, 0));
            RaiseGesture(surface, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, end.X, end.Y, 0));
            RaiseGesture(surface, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, end.X, end.Y, 0));
        }

        async Task VerifyDragLayout(string output)
        {
            var view = usart.Curves; var canvas = view.Canvas;
            ModuleCheck(view.Browser.Count == 9 && view.Windows.Count == 0, "识别出 9 个 CH 后应保持空画布");
            SaveScreenshot(Path.Combine(output, "01-empty-canvas.png"));
            DropForSmoke(0, canvas, new Point(10, 10));
            var first = view.Windows[0];
            first.DefaultSeconds = .1; first.RestoreDefault();
            var center = new Point(first.Chart.Width / 2, first.Chart.Height / 2);
            DropForSmoke(1, first.Chart, center); DropForSmoke(1, first.Chart, center);
            ModuleCheck(view.Windows.Count == 1 && first.Chart.Series.Count == 2 && first.Chart.Series[1].Signal.Index == 1 &&
                first.Chart.Series[0].Color != first.Chart.Series[1].Color, "图例重复或叠加失败");
            DropForSmoke(8, canvas, new Point(first.Left, first.Bottom + 12));
            view.Windows[1].DefaultSeconds = .1; view.Windows[1].RestoreDefault();
            await Task.Delay(800); view.RefreshData();
            ModuleCheck(view.Windows.Count == 2 && view.Windows[1].Chart.Series[0].Signal.Index == 8 &&
                first.Chart.Series[0].Samples.Length > 0 && first.Chart.Series[1].Samples.Length > 0 &&
                view.Windows[1].Chart.Series[0].Samples.Length > 0, "双图绑定或绘图数据缺失");
            CheckUsartLayout(); SaveScreenshot(Path.Combine(output, "02-overlay-and-second-plot.png"));
        }

        async Task VerifyLayoutEditing()
        {
            var view = usart.Curves;
            var first = view.Windows[0]; var second = view.Windows[1];
            Rectangle previous = first.Bounds;
            MoveForSmoke(first.TitleBar, new Point(12, 10), new Size(16, 7));
            ModuleCheck(first.Location == previous.Location + new Size(16, 7), "标题拖动未移动图窗");
            MoveForSmoke(first, new Point(first.Width - 2, first.Height - 2), new Size(-25, -12));
            ModuleCheck(first.Width == previous.Width - 25 && first.Height == previous.Height - 12 && !first.Capture, "边角缩放失败");
            DropForSmoke(0, second.Chart, new Point(second.Chart.Width / 2, second.Chart.Height / 2));
            ModuleCheck(second.Chart.Series.Count == 2 && first.Chart.Series.Count == 2, "同一 CH 未能绑定到多个图窗");
            ((ToolStripDropDownButton)first.Legend.Items[1]).DropDownItems[0].PerformClick();
            ModuleCheck(first.Chart.Series.Count == 1 && first.Chart.Series[0].Signal.Index == 0, "移除图例时误删通道");
            second.CloseButton.PerformClick(); ModuleCheck(view.Windows.Count == 1, "关闭图窗失败");
            var before = usart.Receiver.Stats(); int can = StatusCount;
            view.ClearLayout(); await Task.Delay(200);
            var after = usart.Receiver.Stats();
            ModuleCheck(view.Windows.Count == 0 && view.Browser.Count == 9 && after.Cached >= before.Cached &&
                after.Samples > before.Samples && after.Recording && after.RecordWritten > before.RecordWritten &&
                state == SessionState.Running && StatusCount > can, "编辑布局中断了采集、缓存、录波或 CAN");
        }

        async Task VerifyDynamicChannelsUi(string output)
        {
            usart.ShowCurveTab();
            usart.Curves.ClearLayout();
            usart.StartReplayFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests", "data", "justfloat-dynamic-channels.bin"));
            await WaitFor(delegate { return !usart.Receiver.Stats().Running; }, "动态通道文件回放未结束");
            await Task.Delay(300); usart.TickUi(); var view = usart.Curves;
            ModuleCheck(usart.Receiver.Stats().Blocks == 213 && usart.Receiver.Stats().Samples == 213 && view.Browser.Count == 64 &&
                view.Windows.Count == 0, "动态通道计数或初始布局错误");
            DropForSmoke(63, view.Canvas, new Point(10, 10));
            var first = view.Windows[0]; DropForSmoke(0, first.Chart, new Point(100, 50));
            DropForSmoke(8, view.Canvas, new Point(12, first.Bottom + 12)); view.Fit(); view.RefreshData(true);
            var high = first.Chart.Series[0];
            ModuleCheck(high.Signal.Index == 63 && high.Samples[high.Samples.Length - 1].Value(63) == 64633.875f, "高编号通道值错误");
            SaveScreenshot(Path.Combine(output, "channels-0-8-63.png")); usart.Curves.SaveImage(Path.Combine(output, "channels-0-8-63-curves.png"));
            usart.ShowDataTab(); await Task.Delay(300); usart.TickUi();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var table = (DataGridView)typeof(UsartView).GetField("table", flags).GetValue(usart);
            ModuleCheck(table.Columns.Count == 68 && table.Columns[66].HeaderText == "CH63", "动态数据表列数错误");
            table.FirstDisplayedScrollingColumnIndex = 59;
            SaveScreenshot(Path.Combine(output, "channels-table-high.png"));
            using (var writer = new StreamWriter(Path.Combine(output, "channels-cache.csv"))) CsvData.WriteSnapshot(writer, usart.Receiver.CacheSnapshot());
            await Task.Run(delegate { usart.Receiver.Stop(); });
            byte[] golden = File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests", "data", "justfloat-dynamic-channels.bin"));
            int length = 8;
            byte[] single = new byte[length]; Buffer.BlockCopy(golden, 0, single, 0, length);
            string singlePath = Path.Combine(output, "single-channel.bin"); File.WriteAllBytes(singlePath, single);
            var freeze = (CheckBox)typeof(UsartView).GetField("freezeTable", flags).GetValue(usart);
            freeze.Checked = true;
            usart.StartReplayFile(singlePath); await WaitFor(delegate { return !usart.Receiver.Stats().Running; }, "单通道回放未结束");
            await Task.Delay(300); usart.TickUi();
            ModuleCheck(table.RowCount == 0 && table.Columns.Count == 5, "冻结表格保留了上一数据源的样本或列");
            freeze.Checked = false;
            await Task.Delay(300); usart.TickUi();
            ModuleCheck(table.RowCount == 1, "解除冻结后未显示当前数据源");
            usart.ShowCurveTab(); usart.TickUi();
            ModuleCheck(view.Browser.Count == 1 && view.Windows.Count == 2 &&
                view.Windows[0].Chart.Series[0].Signal.Index == 63 && !view.Windows[0].Chart.Series[0].Available,
                "切换数据源时未保留布局或缺失通道未标记暂无");
            view.ClearLayout();
            DropForSmoke(0, view.Canvas, new Point(10, 10));
            ModuleCheck(view.Windows.Count == 1 && view.Windows[0].Chart.Series[0].Signal.Index == 0, "单通道拖放失败");
            SaveScreenshot(Path.Combine(output, "channels-single.png"));
            ((ToolStripDropDownButton)view.Windows[0].Legend.Items[0]).DropDownItems[0].PerformClick();
            ModuleCheck(view.Windows.Count == 0 && view.Browser.Count == 1, "移除最后一条曲线后应回到空画布");
            await Task.Run(delegate { usart.Receiver.Stop(); });
            File.WriteAllText(Path.Combine(output, "dynamic-channels-ui.txt"), "PASS: 9 layouts/213 samples, catalog with 64 channels, drag CH0/CH8/CH63, exact CH63 raw value, 64-channel table and cache CSV, single-channel replay retains bindings and marks missing CH63 unavailable, final legend removal. Offline fixtures only.");
        }

        public async Task RunModuleUiSmoke(string output)
        {
            Directory.CreateDirectory(output);
            Size initialSize = ClientSize;
            await ShowModuleDemo();
            await Task.Delay(500); CheckUsartLayout();
            ModuleCheck(usart.HasFirmwareDefaultSettings && usart.HasDslogicModes, "USART 默认配置/数据源缺失");
            string bin = Path.Combine(output, "usart-simulated.bin");
            usart.Receiver.StartRecording(bin);
            long samples = usart.Receiver.Stats().Samples; int canSamples = StatusCount;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(2500);
            double rate = (usart.Receiver.Stats().Samples - samples) / watch.Elapsed.TotalSeconds;
            ModuleCheck(rate > 18000 && rate < 22000, "USART 模拟吞吐异常：" + rate);
            ModuleCheck(state == SessionState.Running && StatusCount > canSamples, "USART 页面影响 CAN 周期发送");
            ModuleCheck(usart.Receiver.Stats().Channels == 9, "未收到九通道 JustFloat");
            await VerifyDragLayout(output);
            usart.Curves.SaveImage(Path.Combine(output, "usart-curves.png"));

            usart.Curves.SetPaused(true);
            // Settle the frozen display before comparing its X range; the UI
            // normally publishes this through the asynchronous display task.
            usart.Curves.RefreshData();
            var p = usart.Curves.Windows[0].Chart;
            double frozen = p.EndSeconds;
            long count = usart.Receiver.Stats().Samples;
            await Task.Delay(300); usart.TickUi();
            ModuleCheck(usart.Receiver.Stats().Samples > count && p.EndSeconds == frozen &&
                usart.Receiver.Stats().Recording && state == SessionState.Running, "暂停 USART 影响接收、录波或 CAN");
            var center = new Point(p.Width / 2, p.Height / 2);
            double span = p.View.X.Span;
            ModuleCheck(p.ZoomAt(center, 120) && p.View.X.Span < span, "USART 滚轮缩放失败");
            ModuleCheck(p.BeginPan(center), "USART 平移未开始");
            p.PanTo(new Point(center.X + 30, center.Y + 8)); p.EndPan();
            ModuleCheck(!p.IsPanning && !p.Capture, "USART 平移未释放");
            usart.Curves.Fit(); usart.Curves.SetPaused(false);

            foreach (int page in new int[] { 0, 1, 2, 0, 2 })
            {
                count = usart.Receiver.Stats().Samples; canSamples = StatusCount;
                monitorTabs.SelectedIndex = page; await Task.Delay(250);
                ModuleCheck(usart.ConnectionBar.Visible && usart.Receiver.Stats().Samples > count && StatusCount > canSamples && state == SessionState.Running,
                    "切换页面中断了 CAN 或 USART");
            }
            // A CAN target update still uses the normal Enter path with USART active.
            ModuleCheck(!workspace.Panel1Collapsed && target.Visible, "切到USART后参考输入面板未保留");
            target.Text = "-0.5"; PressEnterForSmoke(target);
            await WaitFor(delegate { return lastSentMotion != null && lastSentMotion.Target == -.5f; }, "USART 接收中 CAN Enter 失效");
            monitorTabs.SelectedIndex = 0; SaveScreenshot(Path.Combine(output, "module-can-default.png"));
            monitorTabs.SelectedIndex = 2; usart.ShowDataTab(); await Task.Delay(300);
            SaveScreenshot(Path.Combine(output, "module-usart-data.png"));
            usart.ShowRecordingTab(); await Task.Delay(100);
            SaveScreenshot(Path.Combine(output, "module-usart-recording.png"));
            usart.ShowCurveTab();
            ClientSize = new Size(1280, 800); await Task.Delay(150); CheckUsartLayout();
            SaveScreenshot(Path.Combine(output, "module-usart-1280.png"));
            ClientSize = new Size(1100, 720); await Task.Delay(150); CheckUsartLayout();
            SaveScreenshot(Path.Combine(output, "module-usart-small.png"));
            ClientSize = initialSize;

            await VerifyLayoutEditing();
            await VerifyReferenceScopeUi(output);
            await VerifyCanFeedbackScopeUi(output);
            await VerifyTimerTimeAxisUi(output);
            await VerifyAutomaticLoggingUi(output);
            await VerifyScopePolishUi(output);
            await VerifyWorkspacePages(output);
            count = usart.Receiver.Stats().Samples;
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "CAN 停止失败");
            ModuleCheck(usart.Receiver.Stats().Running && usart.Receiver.Stats().Samples > count, "CAN 停止影响 USART");
            // CAN clear and profile changes cannot clear or remap USART data.
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "CAN 断开失败");
            count = usart.Receiver.Stats().Samples;
            SelectMenuItem(canProtocols, 1); curves.Clear(); await Task.Delay(100);
            ModuleCheck(usart.Receiver.Stats().Samples > count && usart.Receiver.Stats().Channels == 9, "CAN 切换配置清除了 USART");
            SelectMenuItem(canProtocols, 0);
            await Task.Run(delegate { usart.Receiver.StopRecording(); });
            var stats = usart.Receiver.Stats();
            ModuleCheck(stats.RecordWritten > 0 && stats.RecordDropped == 0 && stats.InvalidPayloads == 0 && stats.Missing == 0, "USART 录波错误或模拟缺口");
            var converted = await Task.Run(delegate { return CsvData.ConvertBin(bin, Path.Combine(output, "usart-simulated.csv"), WireProtocol.DefaultSampleRate); });
            ModuleCheck(converted.ValidBytes == new FileInfo(bin).Length && converted.InvalidPayloads == 0, "USART BIN/CSV 转换不一致");
            usart.SaveVerificationReport(Path.Combine(output, "usart-verification.txt"));

            // Disconnect USART while CAN keeps running, then replay the deterministic DSL fixture.
            SelectMenuItem(connectionType, DemoAdapter); ConnectClick();
            await WaitFor(delegate { return state == SessionState.Idle; }, "CAN 重连失败");
            StartClick(); await WaitFor(delegate { return state == SessionState.Running; }, "CAN 重启失败");
            await Task.Run(delegate { usart.Receiver.Stop(); });
            canSamples = StatusCount; await Task.Delay(200);
            ModuleCheck(state == SessionState.Running && StatusCount > canSamples && !usart.Receiver.Stats().Running, "USART 断开影响 CAN");
            usart.StartDslogicFileTest(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests", "data", "dslogic-justfloat-10m-d0.dsl"));
            await WaitFor(delegate { return usart.Receiver.Stats().Blocks == 4000 || usart.Receiver.Stats().Error != null; }, "DSL 文件解码超时");
            ModuleCheck(usart.Receiver.Stats().Error == null && usart.Receiver.Stats().Samples == 4000 && usart.Receiver.Stats().InvalidPayloads == 0,
                "合成 DSL 解码结果异常");
            await Task.Run(delegate { usart.Receiver.Stop(); });
            await Task.Delay(300); usart.TickUi(); usart.Curves.Fit();
            ModuleCheck(usart.DslogicControlsInOrder, "DSL 通道和速率布局错误");
            SaveScreenshot(Path.Combine(output, "module-usart-dsl-file.png"));
            ClientSize = new Size(1100, 720); await Task.Delay(150);
            CheckUsartLayout(); ModuleCheck(usart.DslogicControlsInOrder, "小窗口 DSL 控件被裁切");
            SaveScreenshot(Path.Combine(output, "module-usart-dsl-small.png"));
            ClientSize = initialSize;
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "最终 CAN 停止失败");
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "最终 CAN 断开失败");

            await VerifyDynamicChannelsUi(output);
            await VerifyConnectionStyles(output);
            await VerifyUsartConnectionToggle(output);
            await VerifyStagedCaptures(output);
            await VerifyCacheDurationUi(output);
            await VerifyWaveAndMeterUi(output);

            // Closing the outer window also drains an active USART recording.
            usart.StartDemo(); await Task.Delay(180);
            string closingCsv = Path.Combine(output, "close-flush.csv");
            usart.Receiver.StartRecording(closingCsv); await Task.Delay(180);
            await usart.ShutdownAsync();
            ModuleCheck(!usart.Receiver.Stats().Running && !usart.Receiver.Stats().Recording &&
                usart.Receiver.Stats().RecordWritten > 0 && usart.Receiver.Stats().RecordDropped == 0 &&
                StagedUsartCapture.IsCompleteRecording(closingCsv), "关闭未完成 USART CSV 录波");
            File.WriteAllText(Path.Combine(output, "module-ui-smoke.txt"),
                "PASS: concurrent CAN and JustFloat nine-channel simulation; 12M/20k defaults; throughput=" + rate.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                " samples/s; independent page switches, pause/acquisition/recording, zoom/pan, CAN Enter update, stop/disconnect/profile isolation; " +
                "global connection rows at default/1280/1100; blank detected-channel canvas; drag to create, overlay, duplicate, share, move, resize, remove and clear while recording; dynamic 1..64 channels; table/CSV; BIN recording; synthetic DSL 4000 one-sample frames; shutdown flush. No physical serial port or USB device opened.");
        }

        async Task VerifyStagedCaptures(string output)
        {
            monitorTabs.SelectedIndex = 2;
            usart.ShowCurveTab();
            usart.StartDemo();
            await WaitFor(delegate { return usart.Receiver.Stats().Cached > 50; }, "暂存测试未收到模拟数据");
            var list = ScopeControl<ListBox>(usart, "StagedUsartCaptures");
            int original = list.Items.Count;
            for (int i = 0; i < 4; i++)
                ModuleCheck(ScopeControl<CheckBox>(usart, "CaptureSource" + i).Checked, "应默认选中全部来源");
            meterHistory.Add(new TorqueReading(HostTime.Now, 1.25, 300, .04));
            ScopeControl<Button>(usart.Curves, "UsartStageCache").PerformClick();
            await WaitFor(delegate { return list.Items.Count > original && list.Visible; }, "缓存未加入暂存列表");
            string fileName = list.SelectedItem.ToString();
            int snapshotCount = list.Items.Count;
            string staged = Path.Combine(usart.ResultDirectory, "staged");
            string meterCsv = Path.Combine(staged, fileName.Replace("_USART.csv", "_扭矩仪.csv"));
            ModuleCheck(fileName.EndsWith("_USART.csv") && File.Exists(meterCsv) &&
                File.ReadAllText(meterCsv).Contains("1.25,300,0.04"), "未同步暂存仪表三通道");
            ModuleCheck(fileName.EndsWith(".csv"), "缓存快照未以 CSV 暂存");

            var pages = ScopeControl<TabControl>(usart, "UsartContentTabs");
            Rectangle header = pages.GetTabRect(0);
            Point point = pages.PointToScreen(new Point(header.Left + header.Width / 2, header.Top + header.Height / 2));
            var data = new DataObject();
            data.SetData(UsartView.CaptureDragFormat, false, Path.Combine(usart.ResultDirectory, "staged", fileName));
            typeof(Control).GetMethod("OnDragDrop", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(pages, new object[] { new DragEventArgs(data, 0, point.X, point.Y, DragDropEffects.Copy, DragDropEffects.Copy) });
            await WaitFor(delegate { return Array.Exists(OwnedForms, f => f.Text.StartsWith("文件回放")); }, "拖放没有打开独立预览");
            var previewForm = Array.Find(OwnedForms, f => f.Text.StartsWith("文件回放"));
            var previewScope = (CurveView)previewForm.Controls[0];
            await WaitFor(delegate { return previewScope.Windows.Count > 0; }, "缓存预览没有曲线");
            long before = usart.Receiver.Stats().Samples;
            await Task.Delay(150);
            ModuleCheck(usart.Receiver.Stats().Running && usart.Receiver.Stats().Samples > before, "独立预览中断实时采集");
            previewForm.Close();

            usart.ShowCurveTab();
            var button = ScopeControl<Button>(usart.Curves, "UsartRecord");
            var snapshot = ScopeControl<Button>(usart.Curves, "UsartStageCache");
            ModuleCheck(button.Parent == snapshot.Parent && button.TabIndex == snapshot.TabIndex + 1 &&
                usart.ConnectionBar.Controls.Find("UsartRecord", true).Length == 0, "录波按钮未移动到暂存缓存右侧");
            var pause = ScopeControl<Button>(usart.Curves, "UsartPause");
            var totalTime = ScopeControl<Label>(usart.Curves, "UsartTotalTime");
            var segmentTime = ScopeControl<Label>(usart.Curves, "UsartSegmentTime");
            var recordingTime = ScopeControl<Label>(usart.Curves, "UsartRecordingTime");
            var cacheLimit = ScopeControl<Label>(usart.Curves, "UsartCacheLimit");
            const string zeroSegment = "本段接收 00:00:00.0";
            if (usart.Curves.Paused) pause.PerformClick();
            await WaitFor(delegate { return cacheLimit.Text == "缓存上限 44.44 秒" && segmentTime.Text != zeroSegment; },
                "九通道缓存上限或本段接收时间未更新");
            button.PerformClick();
            await WaitFor(delegate {
                var stats = usart.Receiver.Stats();
                return stats.Recording && stats.RecordWritten > 0 && recordingTime.Text.StartsWith("录波中 ") && stats.RecordingSeconds > .2;
            }, "未开始暂存录波或录波计时");
            string totalBeforePause = totalTime.Text, recordingBeforePause = recordingTime.Text;
            pause.PerformClick();
            string pausedTiming = segmentTime.Text;
            ModuleCheck(pausedTiming != zeroSegment && usart.Curves.Paused, "暂停未保留本段接收时长");
            await WaitFor(delegate { return totalTime.Text != totalBeforePause && recordingTime.Text != recordingBeforePause; },
                "暂停中接收总时长或录波时长停止");
            ModuleCheck(segmentTime.Text == pausedTiming, "暂停中本段接收计时发生变化");
            pause.PerformClick();
            ModuleCheck(segmentTime.Text == zeroSegment, "继续显示未将本段接收时长归零");
            await WaitFor(delegate { return !usart.Curves.Paused && segmentTime.Text != zeroSegment; }, "继续显示后本段接收计时未重启");
            SaveScreenshot(Path.Combine(output, "usart-acquisition-timing.png"));

            button.PerformClick();
            await WaitFor(delegate { return list.Items.Count == snapshotCount + 1 && !usart.Receiver.Stats().Recording &&
                recordingTime.Text.StartsWith("录波时长 "); }, "已完成录波未加入暂存或录波时长未冻结");
            string stoppedTiming = recordingTime.Text;
            await Task.Delay(350);
            ModuleCheck(stoppedTiming == recordingTime.Text && usart.Receiver.Stats().RecordingSeconds > .2, "结束录波后时长丢失或继续累加");
            usart.ShowRecordingTab();
            string recorded = list.SelectedItem.ToString();
            ModuleCheck(recorded.StartsWith("录波_") && recorded.EndsWith(".csv"), "录波未直接暂存为 CSV");
            string csv = Path.Combine(usart.ResultDirectory, "staged", recorded);
            await Task.Run(delegate {
                CaptureConversion.ConvertCsv(csv, Path.Combine(output, "usart-recorded.mat"), WireProtocol.DefaultSampleRate);
                CaptureConversion.ConvertCsv(csv, Path.Combine(output, "usart-recorded.bin"), WireProtocol.DefaultSampleRate);
            });
            var delete = ScopeControl<Button>(usart, "DeleteStagedUsartCapture");
            ModuleCheck(delete.Visible && delete.Enabled, "选中暂存文件后无法删除");
            SaveScreenshot(Path.Combine(output, "staged-captures.png"));
            long beforeDelete = usart.Receiver.Stats().Samples;
            await usart.DeleteStagedCapture(csv);
            ModuleCheck(list.Items.Count == snapshotCount && !File.Exists(csv) && !File.Exists(csv + ".meta.txt") &&
                File.Exists(Path.Combine(usart.ResultDirectory, "staged", fileName)), "删除暂存未更新列表或影响其他文件");
            await WaitFor(delegate { return usart.Receiver.Stats().Samples > beforeDelete; }, "删除暂存后采集中断");
            await Task.Run(delegate { usart.Receiver.Stop(); });
            var meterOnly = ScopeControl<CheckBox>(usart, "CaptureSource3");
            for (int i = 0; i < 3; i++) ScopeControl<CheckBox>(usart, "CaptureSource" + i).Checked = false;
            usart.ShowCurveTab();
            button.PerformClick();
            await WaitFor(delegate { return usart.Receiver.Stats().Recording && !meterOnly.Enabled; }, "仪表独立录波未启动");
            meterHistory.Add(new TorqueReading(HostTime.Now, 2.5, 123, .03));
            button.PerformClick();
            await WaitFor(delegate { return list.Items.Count == snapshotCount + 1 && meterOnly.Enabled; }, "仪表独立录波未收尾");
            string meterFile = Path.Combine(staged, list.SelectedItem.ToString());
            ModuleCheck(meterFile.EndsWith("_扭矩仪.csv") && File.ReadAllText(meterFile).Contains("2.5,123,0.03"), "仪表录波数据不符");
            await usart.DeleteStagedCapture(meterFile);
            meterHistory.Clear();
            for (int i = 0; i < 3; i++) ScopeControl<CheckBox>(usart, "CaptureSource" + i).Checked = true;
            File.WriteAllText(Path.Combine(output, "staged-captures.txt"),
                "PASS: snapshot toolbar to staging, drag to the scope tab, independent preview during live acquisition, recording on scope toolbar, independent total/segment/recording counters, cache limit, staged CSV, MAT/BIN conversion and deletion during acquisition.");
        }

        async Task VerifyCacheDurationUi(string output)
        {
            usart.ShowRecordingTab();
            var setting = ScopeControl<NumericUpDown>(usart, "UsartCacheSeconds");
            var editor = ScopeControl<TextBox>(usart, "UsartCacheSecondsEditor");
            await WaitFor(delegate { return editor.Enabled && editor.Visible; }, "断开后无法设置 USART 缓存时长");
            ModuleCheck(setting.Value == 60 && setting.Minimum == 1 && setting.Maximum == 600, "USART 缓存设置范围错误");
            editor.Text = "120";
            ModuleCheck(setting.Value == 120, "缓存输入未应用");
            SaveScreenshot(Path.Combine(output, "usart-cache-duration.png"));

            usart.ShowCurveTab();
            usart.StartDemo();
            var limit = ScopeControl<Label>(usart.Curves, "UsartCacheLimit");
            await WaitFor(delegate { return usart.Receiver.Stats().CacheSeconds == 120 && !setting.Enabled &&
                usart.Receiver.Stats().Channels == 9 && limit.Text == "缓存上限 120 秒"; }, "重连未应用扩展缓存或估算未更新");
            await Task.Run(delegate { usart.Receiver.Stop(); });
            usart.ShowRecordingTab();
            await WaitFor(delegate { return editor.Enabled; }, "断开后缓存输入仍锁定");
            setting.Value = 60;
            File.WriteAllText(Path.Combine(output, "usart-cache-duration.txt"),
                "PASS: editable 1 to 600 second target, applied on next acquisition, locked while connected, curve shows the extended 120 second cap at 20,000 groups/s and 9 channels.");
        }

        async Task VerifyUsartConnectionToggle(string output)
        {
            var button = ScopeControl<Button>(usart.ConnectionBar, "UsartConnect");
            var source = ScopeControl<ComboBox>(usart.ConnectionBar, "DataSource");
            SelectMenuItem(connectionType, DemoAdapter); ConnectClick();
            await WaitFor(delegate { return state == SessionState.Idle; }, "按钮测试 CAN 模拟连接失败");
            duration.Text = "0"; StartClick();
            await WaitFor(delegate { return state == SessionState.Running; }, "按钮测试 CAN 模拟运行失败");
            source.SelectedItem = "模拟演示"; usart.TickUi();
            ModuleCheck(!usart.Receiver.Stats().Running && button.Enabled && button.Text == "连接", "USART 空闲按钮状态错误");
            button.PerformClick();
            await WaitFor(delegate { return usart.Receiver.Stats().Samples > 0 && button.Enabled && button.Text == "断开连接"; },
                "USART 单按钮连接失败");
            string file = Path.Combine(output, "toggle-stop-flush.bin");
            usart.Receiver.StartRecording(file); await Task.Delay(180);
            int can = StatusCount;
            SaveScreenshot(Path.Combine(output, "connection-toggle-connected.png"));
            button.PerformClick(); button.PerformClick();
            await WaitFor(delegate { return !usart.Receiver.Stats().Running && button.Enabled && button.Text == "连接"; },
                "USART 单按钮断开失败");
            await Task.Delay(100); usart.TickUi();
            var stats = usart.Receiver.Stats();
            ModuleCheck(!stats.Running && !stats.Recording && stats.RecordWritten > 0 && stats.RecordDropped == 0 &&
                new FileInfo(file).Length == stats.RecordWritten && usart.ConnectionDot.DotColor == UiTheme.Muted &&
                state == SessionState.Running && StatusCount > can, "连续点击断开造成重连、录波未收尾或影响 CAN");
            SaveScreenshot(Path.Combine(output, "connection-toggle-disconnected.png"));
            button.PerformClick();
            await WaitFor(delegate { return usart.Receiver.Stats().Samples > 0 && button.Text == "断开连接"; }, "USART 单按钮重连失败");
            button.PerformClick();
            await WaitFor(delegate { return !usart.Receiver.Stats().Running && button.Enabled; }, "USART 再次断开失败");
            RequestStop(); await WaitFor(delegate { return state == SessionState.Idle; }, "按钮测试 CAN 停止失败");
            ConnectClick(); await WaitFor(delegate { return state == SessionState.Disconnected; }, "按钮测试 CAN 断开失败");
            File.WriteAllText(Path.Combine(output, "connection-toggle.txt"),
                "PASS: one USART button connects, disconnects and reconnects; duplicate click during async stop cannot reconnect; active recording flushes completely on disconnect; source controls restore; connection lamp returns gray; concurrent CAN remains running; no physical serial port or USB opened.");
        }
    }
}
