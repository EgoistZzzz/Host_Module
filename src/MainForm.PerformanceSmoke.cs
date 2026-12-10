using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using PhaseCurrentHost;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        readonly StringBuilder performanceReport = new StringBuilder("scenario,operation,milliseconds\r\n");
        void RecordPerformance(string scenario, string operation, double milliseconds)
        {
            performanceReport.Append(scenario).Append(',').Append(operation).Append(',')
                .Append(milliseconds.ToString("F3", CultureInfo.InvariantCulture)).AppendLine();
        }
        async Task MeasurePageSwitches(string stage)
        {
            for (int repeat = 0; repeat < 3; repeat++)
                foreach (int page in new[] { 2, 0, 1, 0 }) {
                    var watch = Stopwatch.StartNew();
                    monitorTabs.SelectedIndex = page; Update();
                    RecordPerformance(stage, "monitor-" + page, watch.Elapsed.TotalMilliseconds);
                    await Task.Delay(30);
                    if (page == 2)
                        foreach (int subpage in new[] { 4, 1, 0 }) {
                            watch.Restart();
                            if (subpage == 4) usart.ShowRecordingTab();
                            else if (subpage == 1) usart.ShowDataTab();
                            else usart.ShowCurveTab();
                            Update();
                            RecordPerformance(stage, "usart-" + subpage, watch.Elapsed.TotalMilliseconds);
                            await Task.Delay(30);
                        }
                }
        }
        public async Task RunPerformanceSmoke(string output)
        {
            Directory.CreateDirectory(output);
            SetPreviewExpanded(true);
            await Task.Delay(150);
            await MeasurePageSwitches("idle");
            // Populate a real receiver cache by replaying a deterministic 30-second stream.
            string fixture = Path.Combine(output, "performance-input.bin");
            await Task.Run(delegate {
                using (var stream = new FileStream(fixture, FileMode.CreateNew, FileAccess.Write))
                    for (uint index = 0; index < 600000; index += 32) {
                        uint first = index;
                        byte[] bytes = WireProtocol.EncodeFrames(32, 9, delegate(int row, int channel) {
                            return (float)((channel + 1) * Math.Sin((first + row) * .002 + channel));
                        });
                        stream.Write(bytes, 0, bytes.Length);
                    }
            });
            // Normal replay deliberately waits between reads. Feed this offline
            // stress fixture through the same parser without wall-clock pacing.
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(Receiver).GetField("replaying", flags).SetValue(usart.Receiver, true);
            var feed = typeof(Receiver).GetMethod("Feed", flags);
            await Task.Run(delegate {
                using (var stream = File.OpenRead(fixture)) {
                    var buffer = new byte[65536]; int length;
                    while ((length = stream.Read(buffer, 0, buffer.Length)) > 0) feed.Invoke(usart.Receiver, new object[] { buffer, length });
                }
            });
            monitorTabs.SelectedIndex = 2;
            ModuleCheck(usart.Receiver.Stats().Samples == 600000 && usart.Receiver.Stats().InvalidPayloads == 0, "性能样例接收不完整");
            usart.TickUi();
            var scope = usart.Curves;
            var window = scope.BindChannel(new ScopeChannel(FrameKind.Fast, 0), null, new Point(10, 10));
            window.DefaultSeconds = 30; window.RestoreDefault();
            scope.Canvas.Place(window, new Rectangle(8, 8, scope.Canvas.Width - 16, scope.Canvas.Height - 16));
            for (int channel = 1; channel < 6; channel++) {
                var watch = Stopwatch.StartNew();
                scope.BindChannel(new ScopeChannel(FrameKind.Fast, channel), window, Point.Empty);
                RecordPerformance("cache-600k", "bind-" + channel, watch.Elapsed.TotalMilliseconds);
            }
            window.Chart.Stacked = true; scope.RefreshData(true);
            for (int repeat = 0; repeat < 5; repeat++) {
                var watch = Stopwatch.StartNew();
                using (var bitmap = new Bitmap(window.Chart.Width, window.Chart.Height))
                using (var graphics = Graphics.FromImage(bitmap)) window.Chart.Render(graphics, window.Chart.ClientRectangle);
                RecordPerformance("six-lanes", "render", watch.Elapsed.TotalMilliseconds);
            }
            await MeasurePageSwitches("cache-600k");
            // Exercise the bounded CAN event/log path at its rollover threshold.
            for (int index = 0; index < 1999; index++) AddLogRow(DateTime.Now, "RX", "0x001", "FD", "16", Protocol.Hex(new byte[16], true), UiTheme.Success);
            for (int repeat = 0; repeat < 4; repeat++) {
                var watch = Stopwatch.StartNew();
                for (int index = 0; index < 205; index++) AddLogRow(DateTime.Now, "RX", "0x001", "FD", "16", Protocol.Hex(new byte[16], true), UiTheme.Success);
                RecordPerformance("can-log", "append-205", watch.Elapsed.TotalMilliseconds);
            }
            await MeasurePageSwitches("full-log");
            monitorTabs.SelectedIndex = 2; usart.ShowCurveTab();
            SaveScreenshot(Path.Combine(output, "performance-workspace.png"));
            // A delayed display frame may not overwrite a newer zoom or recreate
            // windows after layout clear. Exercise this on the full 600k cache.
            window.RestoreDefault();
            var bottom = window.Chart.LaneBounds(window.Chart.LaneCount - 1);
            var axis = new Point((int)(bottom.Left + bottom.Width / 2), window.Chart.Height - 5);
            window.Chart.ZoomAt(axis, 120);
            await WaitFor(delegate { return scope.FrameReady; }, "异步缩放未完成");
            foreach (var series in window.Chart.Series)
                ModuleCheck(series.Samples.Length > 0 && series.Samples[0].Seconds >= window.Chart.StartSeconds &&
                    window.Chart.FollowTime, "异步旧帧覆盖新坐标范围");
            window.RestoreDefault();
            ModuleCheck(scope.HasPendingFrame, "未启动异步显示刷新");
            scope.ClearLayout();
            await WaitFor(delegate { return !scope.HasPendingFrame; }, "清空布局后异步刷新未结束");
            ModuleCheck(scope.Windows.Count == 0 && usart.Receiver.Stats().Cached == 600000, "旧帧重建图窗或清空了采样缓存");
            ClearLog();
            for (int index = 0; index < 2013; index++)
                AddLogRow(DateTime.Now, "RX", "0x001", "FD+B", "16", index.ToString(CultureInfo.InvariantCulture), UiTheme.Success);
            ModuleCheck(logGrid.RowCount == 2000 && Convert.ToString(logGrid.Rows[0].Cells[4].Value) == "13" &&
                Convert.ToString(logGrid.Rows[1999].Cells[4].Value) == "2012" &&
                logGrid.Rows[0].Cells[4].ToolTipText == "FD+B | 13", "环形日志顺序、容量或提示错误");
            ClearLog(); ModuleCheck(logGrid.RowCount == 0 && logCount == 0, "日志清空未复位");
            File.WriteAllText(Path.Combine(output, "async-and-log.txt"), "PASS: obsolete async frame discarded after zoom/clear; acquisition cache preserved; virtual CAN log keeps latest 2000 rows in order, retains FD+B tooltip, clears correctly.");
            File.WriteAllText(Path.Combine(output, "performance.csv"), performanceReport.ToString(), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(output, "performance.txt"), "PASS: idle, 600000-sample JustFloat replay, six-lane rendering, full CAN log and page switching. Offline only.");
        }
    }
}
