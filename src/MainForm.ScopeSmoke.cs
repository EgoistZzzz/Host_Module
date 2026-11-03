using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using PhaseCurrentHost;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        static T ScopeControl<T>(Control root, string name) where T : Control
        { return (T)root.Controls.Find(name, true)[0]; }

        async Task VerifyConnectionStyles(string output)
        {
            Size original = ClientSize;
            var source = ScopeControl<ComboBox>(usart.ConnectionBar, "DataSource");
            ModuleCheck(!usart.Receiver.Stats().Running, "连接栏排版测试前接收仍在运行");
            foreach (int width in new[] { 1440, 1100 }) {
                ClientSize = new Size(width, width == 1100 ? 720 : 960);
                foreach (int kind in new[] { 0, 1, 2 }) {
                    SelectForSmoke(source, kind); await Task.Delay(110); CheckUsartLayout();
                    CheckChoiceCaptionLayoutForSmoke(this);
                    if (kind == 1 || kind == 2) ModuleCheck(usart.DslogicControlsInOrder, "DSLogic 控件顺序错误");
                    SaveScreenshot(Path.Combine(output, "connection-" + kind + "-" + width + ".png"));
                }
            }
            ClientSize = original;
        }

        async Task VerifyRecordingPageStable(string output)
        {
            usart.ShowRecordingTab(); await Task.Delay(180);
            var layout = ScopeControl<TableLayoutPanel>(usart, "RecordingLayout");
            var stats = ScopeControl<Control>(usart, "ReceiveStatistics");
            Rectangle original = stats.Bounds; int changes = 0;
            LayoutEventHandler countLayouts = delegate { changes++; };
            layout.Layout += countLayouts;
            long count = usart.Receiver.Stats().Samples;
            try { await Task.Delay(850); } finally { layout.Layout -= countLayouts; }
            ModuleCheck(changes == 0 && stats.Bounds == original && usart.Receiver.Stats().Samples > count, "统计刷新改变记录页布局");
            SaveScreenshot(Path.Combine(output, "06-recording-stable.png"));
            File.WriteAllText(Path.Combine(output, "recording-layout.txt"), "PASS: 850 ms live updates, zero recording-layout passes, stable statistics bounds, sampling continues.");
            usart.ShowCurveTab();
        }

        async Task VerifyScopePolishUi(string output)
        {
            var view = usart.Curves; var canvas = view.Canvas;
            ModuleCheck(view.Windows.Count == 0 && !workspace.Panel1Collapsed, "USART未保留参考输入或上次布局未清空");
            DropForSmoke(0, canvas, new Point(10, 10));
            var window = view.Windows[0]; var chart = window.Chart;
            DropForSmoke(1, chart, new Point(110, 70)); DropForSmoke(8, chart, new Point(110, 70));
            canvas.Place(window, new Rectangle(8, 8, canvas.Width - 16, canvas.Height - 16));
            // Change colors through the normal per-series legend menus.
            for (int i = 0; i < 3; i++) {
                var colors = (ToolStripMenuItem)((ToolStripDropDownButton)window.Legend.Items[i]).DropDownItems[1];
                colors.DropDownItems[new[] { 5, 1, 0 }[i]].PerformClick();
            }
            ModuleCheck(chart.Series[0].Color != chart.Series[1].Color && chart.Series[1].Color != chart.Series[2].Color, "曲线颜色未独立修改");
            using (var dialog = new PlotSettingsDialog(window)) {
                dialog.Show(this); await Task.Delay(70);
                ScopeControl<ComboBox>(dialog, "PlotLayout").SelectedIndex = 1;
                ScopeControl<NumericUpDown>(dialog, "DefaultSeconds").Value = .1m;
                using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.Size));
                    bitmap.Save(Path.Combine(output, "plot-settings.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                ScopeControl<Button>(dialog, "ApplySettings").PerformClick();
                ModuleCheck(dialog.DialogResult == DialogResult.OK && chart.Stacked && window.DefaultSeconds == .1, "分栏设置未应用");
            }
            window.ResetButton.PerformClick(); await Task.Delay(180);
            ModuleCheck(chart.LaneCount == 3 && Math.Abs(chart.View.X.Span - .1) < 1e-9, "默认窗口或三分栏未生效");
            SaveScreenshot(Path.Combine(output, "03-shared-x-overview.png"));

            // A stacked drop offers a new lane or any existing lane; cancel adds nothing.
            DropForSmoke(2, chart, new Point(130, 80));
            ModuleCheck(view.LaneMenu != null && view.LaneMenu.Items.Count == 5, "缺少分栏放置菜单");
            using (var bitmap = new Bitmap(view.LaneMenu.Width, view.LaneMenu.Height)) {
                view.LaneMenu.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(output, "lane-drop-menu.png"));
            }
            view.LaneMenu.Close();
            ModuleCheck(chart.Series.Count == 3, "取消分栏选择仍然添加了曲线");
            DropForSmoke(2, chart, new Point(130, 80));
            var laneMenu = view.LaneMenu;
            laneMenu.Items[2].PerformClick(); laneMenu.Close();
            ModuleCheck(chart.Series.Count == 4 && chart.LaneCount == 3 && chart.Series[3].Lane == 0, "加入已有栏失败");
            DropForSmoke(3, chart, new Point(130, 80));
            laneMenu = view.LaneMenu; laneMenu.Items[0].PerformClick(); laneMenu.Close();
            ModuleCheck(chart.Series.Count == 5 && chart.LaneCount == 4 && chart.Series[4].Lane == 3, "新开一栏失败");
            DropForSmoke(3, chart, new Point(130, 80));
            ModuleCheck(view.LaneMenu == null && chart.Series.Count == 5, "重复通道打开菜单或重复添加");
            await Task.Delay(140); view.RefreshData();
            SaveScreenshot(Path.Combine(output, "shared-x-mixed-lanes.png"));
            var lastLane = chart.LaneBounds(chart.LaneCount - 1);
            var xAxis = new Point((int)(lastLane.Left + lastLane.Width / 2), chart.Height - 5);
            double originalSpan = chart.View.X.Span, latestEnd = chart.EndSeconds;
            ModuleCheck(chart.ZoomAt(xAxis, 120) && chart.FollowTime && chart.View.X.Span < originalSpan, "滚轮缩放错误地停止跟随");
            await Task.Delay(120); view.RefreshData();
            ModuleCheck(chart.EndSeconds >= latestEnd, "滚轮缩放后未继续追随新数据");
            ModuleCheck(chart.BeginPan(xAxis) && chart.PanTo(new Point(xAxis.X + 35, xAxis.Y)), "X 拖动失败");
            chart.EndPan(); view.RefreshData();
            double fixedEnd = chart.EndSeconds;
            ModuleCheck(!chart.FollowTime, "X 拖动未固定当前位置");
            await Task.Delay(130); view.RefreshData();
            ModuleCheck(chart.EndSeconds == fixedEnd && chart.ZoomAt(xAxis, -120) && !chart.FollowTime, "固定后自动移动或滚轮意外恢复跟随");
            chart.AutoScaleAt(xAxis); view.RefreshData();
            ModuleCheck(chart.FollowTime && chart.EndSeconds > fixedEnd, "双击 X 未恢复跟随");
            window.ResetButton.PerformClick(); await Task.Delay(100);
            File.WriteAllText(Path.Combine(output, "new-scope-interactions.txt"), "PASS: cancel/new/existing lane menu, duplicate channel, shared lane, wheel follows latest, X drag freezes, wheel preserves freeze, double-click resumes.");

            view.SetPaused(true);
            long received = usart.Receiver.Stats().Samples, written = usart.Receiver.Stats().RecordWritten;
            double end = chart.EndSeconds;
            var beforeX = chart.View.X;
            using (var dialog = new PlotSettingsDialog(window)) {
                dialog.Show(this);
                ScopeControl<ComboBox>(dialog, "AxisMode").SelectedIndex = 1;
                ScopeControl<TextBox>(dialog, "XMinimum").Text = "10";
                ScopeControl<TextBox>(dialog, "XMaximum").Text = "5";
                ScopeControl<Button>(dialog, "ApplySettings").PerformClick();
                ModuleCheck(dialog.Visible && chart.View.X.Minimum == beforeX.Minimum && chart.View.X.Maximum == beforeX.Maximum,
                    "非法坐标部分修改了图窗");
                ScopeControl<TextBox>(dialog, "XMinimum").Text = (end - .00065).ToString("G15", CultureInfo.InvariantCulture);
                ScopeControl<TextBox>(dialog, "XMaximum").Text = (end - .00005).ToString("G15", CultureInfo.InvariantCulture);
                ScopeControl<Button>(dialog, "ApplySettings").PerformClick();
                ModuleCheck(dialog.DialogResult == DialogResult.OK && !chart.FollowTime && Math.Abs(chart.View.X.Span - .0006) < 1e-9, "手动 X 范围未应用");
            }
            await Task.Delay(100); view.RefreshData();
            for (int i = 0; i < 3; i++) {
                var series = chart.Series[i == 2 ? 1 : 0];
                int sampleIndex = i == 0 ? series.Samples.Length / 4 : series.Samples.Length * 2 / 3;
                Point point;
                ModuleCheck(chart.TryGetSampleLocation(series, series.Samples[sampleIndex], out point), "选点未落在原始采样上");
                RaiseGesture(chart, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
                RaiseGesture(chart, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
            }
            ModuleCheck(chart.Annotations.Length == 3, "连续点击未保留多个数据标签");
            var item = chart.Annotations[0]; Point anchor;
            ModuleCheck(chart.TryGetSampleLocation(item.Series, item.Sample, out anchor), "标签锚点无效");
            RectangleF box = chart.AnnotationBounds(0);
            Point card = Point.Round(new PointF(box.Left + box.Width / 2, box.Top + box.Height / 2));
            ModuleCheck(chart.BeginAnnotationDrag(card) && chart.DragAnnotationTo(new Point(anchor.X + 60, anchor.Y + 50)), "标签卡片拖动失败");
            chart.EndPan();
            SaveScreenshot(Path.Combine(output, "04-multiple-point-labels.png"));
            canvas.Place(window, new Rectangle(8, 8, canvas.Width - 100, canvas.Height - 65));
            await Task.Delay(90); view.RefreshData();
            foreach (var annotation in chart.Annotations) {
                Point position; chart.TryGetSampleLocation(annotation.Series, annotation.Sample, out position);
                int index = Array.IndexOf(chart.Annotations, annotation);
                var bounds = chart.AnnotationBounds(index);
                ModuleCheck(Math.Min(Math.Abs(bounds.Left - position.X), Math.Abs(bounds.Right - position.X)) <= 1 &&
                    Math.Min(Math.Abs(bounds.Top - position.Y), Math.Abs(bounds.Bottom - position.Y)) <= 1, "图窗缩放后标签脱离真实采样点");
            }
            SaveScreenshot(Path.Combine(output, "05-point-labels-after-resize.png"));
            double span = chart.View.X.Span;
            var bottom = chart.LaneBounds(chart.LaneCount - 1);
            RaiseGesture(chart, "OnMouseDoubleClick", new MouseEventArgs(MouseButtons.Left, 2, (int)(bottom.Left + bottom.Width / 2), chart.Height - 5, 0));
            ModuleCheck(chart.FollowTime && Math.Abs(chart.View.X.Span - span) < 1e-9, "双击 X 恢复了固定跨度");
            view.SetPaused(false); await Task.Delay(120);
            var live = usart.Receiver.Stats();
            ModuleCheck(chart.EndSeconds >= end && Math.Abs(chart.View.X.Span - span) < 1e-9 &&
                live.Samples > received && live.RecordWritten > written && state == SessionState.Running, "追上最新影响采集、录波或跨度");
            window.ResetButton.PerformClick();
            ModuleCheck(Math.Abs(chart.View.X.Span - .1) < 1e-9 && chart.FitValues, "默认按钮没有恢复本图默认");
            await VerifyRecordingPageStable(output);
            monitorTabs.SelectedIndex = 0; SetPreviewExpanded(false); await Task.Delay(80);
            SaveScreenshot(Path.Combine(output, "07-compact-can-panel.png"));
            controlPanelButton.PerformClick(); await Task.Delay(80);
            SaveScreenshot(Path.Combine(output, "08-can-full-width.png"));
            ModuleCheck(workspace.Panel1Collapsed && globalStop.Visible, "控制面板收起影响顶部停止按钮");
            monitorTabs.SelectedIndex = 2;
            File.WriteAllText(Path.Combine(output, "scope-polish-ui.txt"), "PASS: flat CH list, independent per-series color menus, shared-X stacked lanes, default span per window, validated manual axes, sub-ms zoom, multiple corner-anchored point cards and resize, double-click X preserves span and follows latest, isolated live recording, stable recording dashboard, collapsible compact CAN panel.");
        }
    }
}
